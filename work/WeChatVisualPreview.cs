using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using Windows.Storage.Streams;
using System.Text;
using System.Text.RegularExpressions;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

// Weixin 4 can expose just a Qt drawing surface. Read the displayed unread
// summaries only, without opening a conversation or storing a screenshot.
internal static class WeChatVisualPreview {
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out Desktop.Rect rect);
    static string Class(IntPtr h){
        var s=new StringBuilder(96);Desktop.GetClassName(h,s,s.Capacity);return s.ToString();
    }
    internal static bool TraySurface(IntPtr h){
        return Class(h).EndsWith("WxTrayIconMessageWindowClass",StringComparison.Ordinal);
    }
    internal static bool ClientWindow(IntPtr h){
        if(Desktop.GetWindow(h,4)!=IntPtr.Zero)return false;
        var title=new StringBuilder(160);Desktop.GetWindowText(h,title,title.Capacity);
        string cls=Class(h);
        return cls=="mmui::MainWindow"||cls=="WeChatMainWndForPC"||cls.StartsWith("Qt",StringComparison.Ordinal)&&
            Regex.IsMatch(title.ToString(),@"^(?:[（(]\d+\+?[)）]\s*)?(微信|Weixin|WeChat)(?:\s*[（(]\d+\+?[)）])?$",RegexOptions.IgnoreCase);
    }
    internal static List<ChatActivation.Preview> Read(IntPtr h,out bool available){
        available=false;
        var result=new List<ChatActivation.Preview>();
        Desktop.Rect rect;
        if((!ClientWindow(h)&&!TraySurface(h))||Desktop.IsHungAppWindow(h)||!WindowFrame.Allowed(h)||!GetClientRect(h,out rect))return result;
        double scale=Desktop.WindowDpi(h)/96.0;
        int width=Math.Min(rect.Right,(int)(500*scale)),height=Math.Min(rect.Bottom,(int)(900*scale));
        if(width<240*scale||height<160*scale)return result;
        using(var bitmap=new Bitmap(width,height,PixelFormat.Format32bppRgb)){
            using(var graphics=Graphics.FromImage(bitmap)){
                var dc=graphics.GetHdc();
                try{if(!Desktop.PrintWindow(h,dc,3))return result;}finally{graphics.ReleaseHdc(dc);}
            }
            if(!WindowFrame.Allowed(h))return result;
            var data=bitmap.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            try{ReadRows(data,scale,result,out available);}finally{bitmap.UnlockBits(data);}
        }
        return result;
    }
    // Find a continuous divider before inspecting badges. Ignore the unused
    // alpha byte and stop as soon as a column cannot reach 88% contrast.
    static int ListEdge(BitmapData data,int top,double scale){
        int samples=(data.Height-top+3)/4,required=(int)(samples*.88)+1;
        for(int x=(int)(178*scale);x<data.Width-1;x++){
            int different=0,same=0;
            for(int y=top;y<data.Height;y+=4){
                int i=y*data.Stride+4*x;
                if(((Marshal.ReadInt32(data.Scan0,i)^Marshal.ReadInt32(data.Scan0,i-4))&0xffffff)!=0){
                    if(++different>=required)return x;
                }else if(++same>samples-required)break;
            }
        }
        return 0;
    }
    static void ReadRows(BitmapData data,double scale,List<ChatActivation.Preview> result,out bool available){
        int top=(int)(58*scale),edge=ListEdge(data,top,scale);
        available=edge>0;
        if(!available)return;
        int stride=data.Width*4,height=data.Height;
        // The language model is only needed if a complete unread row was found.
        var engine=new Lazy<OcrEngine>(()=>OcrEngine.TryCreateFromLanguage(new Language("zh-Hans"))??OcrEngine.TryCreateFromUserProfileLanguages());
        int left=(int)(110*scale),right=edge-(int)(6*scale);
        for(int y=top;y<height&&result.Count<12;y++){
            if(!BadgeLine(data,y,scale))continue;
            // Require a badge-sized run. An isolated red pixel in an avatar is not an unread badge.
            int start=y;
            while(y+1<height&&BadgeLine(data,y+1,scale))y++;
            if(y-start<3*scale||y-start>18*scale)continue;
            int center=(y+start)/2,cutTop=Math.Max(0,center-(int)(8*scale)),cutBottom=Math.Min(height,center+(int)(44*scale));
            if(right-left<55*scale||cutBottom-cutTop<32*scale)continue;
            // Only copy rows containing a complete badge. Include its top even at fractional DPI.
            int origin=Math.Min(start,cutTop);
            var pixels=Rgb32.Rows(data,origin,cutBottom-origin);
            cutTop-=origin;cutBottom-=origin;
            int rw=right-left,rh=cutBottom-cutTop;
            const int pad=8;
            int ow=rw*2+pad*2,oh=rh*2+pad*2;
            var bytes=new byte[ow*oh*4];
            // Larger glyphs with a margin also work at 100% Windows scaling.
            for(int y2=0;y2<oh;y2++){
                int srcY=cutTop+Math.Max(0,Math.Min(rh-1,(y2-pad)/2));
                for(int x2=0;x2<ow;x2++){
                    int src=srcY*stride+(left+Math.Max(0,Math.Min(rw-1,(x2-pad)/2)))*4;
                    int dst=(y2*ow+x2)*4;
                    bytes[dst]=pixels[src];bytes[dst+1]=pixels[src+1];bytes[dst+2]=pixels[src+2];bytes[dst+3]=255;
                }
            }
            using(var writer=new DataWriter()){
                writer.WriteBytes(bytes);
                using(var sw=SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(),BitmapPixelFormat.Bgra8,ow,oh,BitmapAlphaMode.Ignore)){
                    OcrResult ocr=null;
                    try{if(engine.Value!=null)ocr=Desktop.Result<OcrResult>(engine.Value.RecognizeAsync(sw)).GetAwaiter().GetResult();}catch(Exception){}
                    var title=new List<string>();var body=new List<string>();bool current=false;
                    int split=RowSplit(pixels,stride,left,cutTop,right-(int)(48*scale),cutBottom,scale);
                    if(ocr!=null)foreach(var line in ocr.Lines){
                        if(line.Words.Count==0)continue;
                        double mid=line.Words.Average(v=>v.BoundingRect.Y+v.BoundingRect.Height*.5);
                        string value=line.Text.Trim();
                        if(mid<pad+2*(split-cutTop)){
                            string stamp=value.Replace(" ","").Replace('：',':');
                            current|=stamp.EndsWith(DateTime.Now.ToString("HH:mm"),StringComparison.Ordinal);
                            value=Regex.Replace(value,@"\s*(?:\d{1,2}\s*[:：]\s*\d{2}|昨天|星期[一二三四五六日天]|\d{1,2}/\d{1,2})\s*$","").Trim();
                            if(value.Length>0)title.Add(value);
                        }else body.Add(value);
                    }
                    {
                        // Preserve the actual glyphs. OCR supplies an accessibility label,
                        // never the visible spelling of the sender or the message.
                        var sender=Glyphs(pixels,stride,left,cutTop,right-(int)(48*scale),split,scale);
                        var message=Glyphs(pixels,stride,left,split,right,cutBottom,scale);
                        if(sender!=null&&message!=null)
                            result.Add(new ChatActivation.Preview{Sender=title.Count>0?Join(title):"联系人",Body=body.Count>0?Join(body):"消息预览",
                                NumberedBadge=Numbered(pixels,stride,start-origin,y-origin,scale),VisualKey=Signature(sender)+Signature(message),SenderGlyphs=sender,BodyGlyphs=message,ThisMinute=current});
                    }
                }
            }
        }
    }
    static string Join(List<string> parts){
        return Regex.Replace(String.Join(" ",parts),@"(?<=[\u3000-\u9fff])\s+(?=[\u3000-\u9fff])","");
    }
    static int RowSplit(byte[] pixels,int stride,int left,int top,int right,int bottom,double scale){
        int middle=top+(int)(25*scale),split=Math.Min(middle,bottom-1),best=Int32.MaxValue;
        for(int y=top+(int)(18*scale);y<Math.Min(bottom,top+32*scale);y++){
            int ink=0;
            for(int x=left+1;x<right;x++){
                int i=y*stride+4*x;
                if(Math.Abs(pixels[i+1]-pixels[i-3])>12)ink++;
            }
            int score=ink*100+Math.Abs(y-middle);
            if(score<best){best=score;split=y;}
        }
        return split;
    }
    static string Signature(System.Windows.Media.Imaging.BitmapSource image){
        int stride=image.PixelWidth*4;var data=new byte[stride*image.PixelHeight];
        image.CopyPixels(data,stride,0);
        using(var hash=System.Security.Cryptography.SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(data));
    }
    // Use the row's own background to extract an alpha mask for either banner theme.
    static System.Windows.Media.Imaging.BitmapSource Glyphs(byte[] pixels,int stride,int left,int top,int right,int bottom,double scale){
        int width=right-left,height=bottom-top;if(width<2||height<2)return null;
        var alpha=new byte[width*height];int first=width,last=-1,upper=height,lower=-1;
        var levels=new int[256];
        for(int y=top;y<bottom;y++)for(int x=left;x<right;x++){
            int i=y*stride+4*x;levels[(pixels[i]+2*pixels[i+1]+pixels[i+2])/4]++;
        }
        int bg=Array.IndexOf(levels,levels.Max());
        for(int y=0;y<height;y++){
            int offset=(y+top)*stride+4*left;
            for(int x=0;x<width;x++){
                int i=offset+4*x,luma=(pixels[i]+2*pixels[i+1]+pixels[i+2])/4;
                int contrast=Math.Abs(luma-bg);if(contrast<15)continue;
                alpha[y*width+x]=(byte)Math.Min(255,contrast*255/Math.Max(64,Math.Max(bg,255-bg)));
                first=Math.Min(first,x);last=Math.Max(last,x);upper=Math.Min(upper,y);lower=Math.Max(lower,y);
            }
        }
        if(last<=first||lower<=upper)return null;
        int w=last-first+1,h=lower-upper+1;
        var rgba=new byte[w*h*4];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){int i=(y*w+x)*4;rgba[i+3]=alpha[(upper+y)*width+first+x];}
        var bmp=System.Windows.Media.Imaging.BitmapSource.Create(w,h,96*scale,96*scale,System.Windows.Media.PixelFormats.Bgra32,null,rgba,w*4);
        bmp.Freeze();return bmp;
    }
    // A muted conversation can have a solid red dot. Require light digit
    // strokes between red pixels on two lines of the badge before using its text.
    static bool Numbered(byte[] p,int stride,int top,int bottom,double scale){
        if(bottom-top<9*scale)return false;
        int left=(int)(90*scale),right=Math.Min(stride/4,(int)(122*scale)),lines=0;
        for(int y=top+2;y<bottom-1;y++){
            bool red=false,light=false;
            for(int x=left;x<right;x++){
                int i=y*stride+4*x;
                bool badge=p[i+2]>220&&p[i+1]<125&&p[i]<125;
                if(badge&&light){lines++;break;}
                if(badge)red=true;
                else if(red&&p[i]>170&&p[i+1]>170&&p[i+2]>210)light=true;
                else if(red){red=false;light=false;}
            }
        }
        return lines>=2;
    }
    static bool BadgeLine(BitmapData data,int y,double scale){
        int hits=0;
        for(int x=(int)(99*scale);x<(int)(111*scale);x++){
            int pixel=Marshal.ReadInt32(data.Scan0,y*data.Stride+4*x);
            if(Math.Abs(((pixel>>16)&255)-248)<=14&&Math.Abs(((pixel>>8)&255)-83)<=13&&Math.Abs((pixel&255)-82)<=13)hits++;
        }
        return hits>=3*scale;
    }
}
