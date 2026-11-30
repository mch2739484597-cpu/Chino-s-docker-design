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
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out Desktop.Rect rect);
    static string Class(IntPtr h){
        var s=new StringBuilder(96);Desktop.GetClassName(h,s,s.Capacity);return s.ToString();
    }
    internal static bool ClientWindow(IntPtr h){
        if(Desktop.GetWindow(h,4)!=IntPtr.Zero)return false;
        var title=new StringBuilder(160);Desktop.GetWindowText(h,title,title.Capacity);
        string cls=Class(h);
        return (cls.StartsWith("Qt",StringComparison.Ordinal)||cls=="WeChatMainWndForPC"||cls=="mmui::MainWindow")&&
            Regex.IsMatch(title.ToString(),@"^(微信|Weixin|WeChat)(?:\s*[（(]\d+\+?[)）])?$",RegexOptions.IgnoreCase);
    }
    internal static List<ChatActivation.Preview> Read(IntPtr h,out bool available){
        available=false;
        var result=new List<ChatActivation.Preview>();
        Desktop.Rect rect;
        if(!ClientWindow(h)||IsHungAppWindow(h)||!WindowFrame.Allowed(h)||!GetClientRect(h,out rect))return result;
        double scale=Desktop.WindowDpi(h)/96.0;
        int width=Math.Min(rect.Right,(int)(500*scale)),height=Math.Min(rect.Bottom,(int)(900*scale));
        if(width<240*scale||height<160*scale)return result;
        using(var bitmap=new Bitmap(width,height,PixelFormat.Format32bppRgb)){
            using(var graphics=Graphics.FromImage(bitmap)){
                var dc=graphics.GetHdc();
                try{if(!PrintWindow(h,dc,3))return result;}finally{graphics.ReleaseHdc(dc);}
            }
            if(!WindowFrame.Allowed(h))return result;
            var data=bitmap.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            var pixels=new byte[data.Stride*height];
            try{Marshal.Copy(data.Scan0,pixels,0,pixels.Length);}finally{bitmap.UnlockBits(data);}
            int stride=width*4,edge=0,top=(int)(58*scale);
            // The chat list ends at a continuous vertical divider. If the layout
            // cannot be identified, never sample the open conversation alongside it.
            for(int x=(int)(178*scale);x<width-1;x++){
                int different=0,total=0;
                for(int y=top;y<height;y+=4){
                    int i=y*stride+4*x;
                    if(pixels[i]!=pixels[i-4]||pixels[i+1]!=pixels[i-3]||pixels[i+2]!=pixels[i-2])different++;
                    total++;
                }
                if(different>total*.88){edge=x;break;}
            }
            if(edge==0)return result;
            var engine=OcrEngine.TryCreateFromLanguage(new Language("zh-Hans"))??OcrEngine.TryCreateFromUserProfileLanguages();
            if(engine==null)return result;
            available=true;
            int left=(int)(113*scale),right=edge-(int)(6*scale);
            for(int y=top;y<height&&result.Count<12;y++){
                if(!BadgeLine(pixels,stride,y,scale))continue;
                // Require a badge-sized run. An isolated red pixel in an avatar is not an unread badge.
                int start=y;
                while(y+1<height&&BadgeLine(pixels,stride,y+1,scale))y++;
                if(y-start<3*scale||y-start>18*scale)continue;
                int center=(y+start)/2,cutTop=Math.Max(0,center-(int)(8*scale)),cutBottom=Math.Min(height,center+(int)(44*scale));
                if(right-left<55*scale||cutBottom-cutTop<32*scale)continue;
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
                        var ocr=Desktop.Result<OcrResult>(engine.RecognizeAsync(sw)).GetAwaiter().GetResult();
                        var title=new List<string>();var body=new List<string>();
                        foreach(var line in ocr.Lines){
                            if(line.Words.Count==0)continue;
                            double mid=line.Words.Average(v=>v.BoundingRect.Y+v.BoundingRect.Height*.5);
                            string value=line.Text.Trim();
                            if(mid<pad+2*23*scale){
                                value=Regex.Replace(value,@"\s*(?:\d{1,2}\s*[:：]\s*\d{2}|昨天|星期[一二三四五六日天]|\d{1,2}/\d{1,2})\s*$","").Trim();
                                if(value.Length>0)title.Add(value);
                            }else body.Add(value);
                        }
                        if(title.Count==1&&body.Count>0){
                            result.Add(new ChatActivation.Preview{Sender=Join(title),Body=Join(body)});
                        }
                    }
                }
            }
        }
        return result;
    }
    static string Join(List<string> parts){
        return Regex.Replace(String.Join(" ",parts),@"(?<=[\u3000-\u9fff])\s+(?=[\u3000-\u9fff])","");
    }
    static bool BadgeLine(byte[] p,int stride,int y,double scale){
        int hits=0;
        for(int x=(int)(99*scale);x<(int)(111*scale);x++){
            int i=y*stride+4*x;
            if(Math.Abs(p[i+2]-248)<=14&&Math.Abs(p[i+1]-83)<=13&&Math.Abs(p[i]-82)<=13)hits++;
        }
        return hits>=3*scale;
    }
}