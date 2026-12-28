using System;
using System.Runtime.InteropServices;
using System.Drawing.Imaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing=System.Drawing;

// Sample the background before the popup is visible so it never samples itself.
internal static class PanelGlass {
    static Color dockTint=Color.FromRgb(117,132,158);
    internal static event Action<Color> DockTintChanged;
    internal static Color DockTint{
        get{return dockTint;}
        set{
            if(value==dockTint)return;
            dockTint=value;
            var changed=DockTintChanged;
            if(changed!=null)changed(value);
        }
    }
    internal const double CardRadius=18;
    static readonly int[] kernel={1,6,15,20,15,6,1};
    static void Diffuse(Drawing.Bitmap bitmap){
        int w=bitmap.Width,h=bitmap.Height;
        var rect=new Drawing.Rectangle(0,0,w,h);
        var bits=bitmap.LockBits(rect,ImageLockMode.ReadWrite,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try{
            var src=new byte[bits.Stride*h];var tmp=new byte[src.Length];
            Marshal.Copy(bits.Scan0,src,0,src.Length);
            for(int pass=0;pass<2;pass++){
                for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                    int dst=y*bits.Stride+4*x;
                    for(int c=0;c<3;c++){
                        int sum=0;
                        for(int i=-3;i<=3;i++){
                            int u=pass==0?Math.Max(0,Math.Min(w-1,x+i)):x;
                            int v=pass==1?Math.Max(0,Math.Min(h-1,y+i)):y;
                            sum+=kernel[i+3]*src[v*bits.Stride+4*u+c];
                        }
                        tmp[dst+c]=(byte)((sum+32)/64);
                    }
                    tmp[dst+3]=255;
                }
                var swap=src;src=tmp;tmp=swap;
            }
            Marshal.Copy(src,0,bits.Scan0,src.Length);
        }finally{bitmap.UnlockBits(bits);}
    }
    static byte[] BackdropPixels(Drawing.Bitmap shot,int w,int h,int diffusion){
        using(var small=new Drawing.Bitmap(w,h,System.Drawing.Imaging.PixelFormat.Format32bppRgb)){
            if(diffusion==1){
                using(var g=Drawing.Graphics.FromImage(small))g.DrawImage(shot,new Drawing.Rectangle(0,0,w,h));
            }else using(var filtered=new Drawing.Bitmap(Math.Max(2,w/diffusion),Math.Max(2,h/diffusion))){
                using(var g=Drawing.Graphics.FromImage(filtered)){
                    g.InterpolationMode=Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(shot,new Drawing.Rectangle(Drawing.Point.Empty,filtered.Size));
                }
                Diffuse(filtered);
                using(var g=Drawing.Graphics.FromImage(small))
                using(var edges=new ImageAttributes()){
                    edges.SetWrapMode(Drawing.Drawing2D.WrapMode.TileFlipXY);
                    g.InterpolationMode=Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.DrawImage(filtered,new Drawing.Rectangle(0,0,w,h),0,0,filtered.Width,filtered.Height,Drawing.GraphicsUnit.Pixel,edges);
                }
            }
            return Rgb32.Read(small);
        }
    }
    internal static Brush Surface(Window window,Window reference,Color tint,bool frosted,bool nativeClip=false,double radius=23,bool dockMaterial=false,PanelAppearance appearance=null){
        int w=Math.Max(12,(int)Math.Round(window.Width)),h=Math.Max(12,(int)Math.Round(window.Height));
        var dpi=VisualTreeHelper.GetDpi(reference);
        var bounds=new Drawing.Rectangle((int)Math.Round(window.Left*dpi.DpiScaleX),(int)Math.Round(window.Top*dpi.DpiScaleY),
            Math.Max(1,(int)Math.Round(w*dpi.DpiScaleX)),Math.Max(1,(int)Math.Round(h*dpi.DpiScaleY)));
        return Render(window,bounds,w,h,tint,frosted,nativeClip,radius,dockMaterial,appearance);
    }
    internal static Brush MenuSurface(FrameworkElement root,PanelAppearance appearance=null){
        var at=root.PointToScreen(new Point());var end=root.PointToScreen(new Point(root.ActualWidth,root.ActualHeight));
        var bounds=Drawing.Rectangle.FromLTRB((int)Math.Round(at.X),(int)Math.Round(at.Y),(int)Math.Round(end.X),(int)Math.Round(end.Y));
        return Render(root,bounds,Math.Max(12,(int)Math.Round(root.ActualWidth)),Math.Max(12,(int)Math.Round(root.ActualHeight)),DockTint,true,false,13,true,appearance);
    }
    static Brush Render(FrameworkElement host,Drawing.Rectangle bounds,int w,int h,Color tint,bool frosted,bool nativeClip,double radius,bool dockMaterial,PanelAppearance appearance){
        using(var shot=Capture(bounds,appearance)){
            bool light;
            var image=Paint(shot,w,h,tint,frosted,nativeClip,radius,dockMaterial,appearance,out light);
            return Finish(host,image,w,h,tint,nativeClip,radius,appearance,light);
        }
    }
    static Drawing.Bitmap Capture(Drawing.Rectangle bounds,PanelAppearance appearance){
        if(bounds.Width<=0||bounds.Height<=0||appearance!=null&&appearance.BackdropFraction<=0)return null;
        try{return TransitionSurface.Capture(bounds);}
        catch(System.ComponentModel.Win32Exception){return null;}
        catch(ArgumentException){return null;}
    }
    // Only the unshaped backdrop may be resized. Keeping the rounded plate
    // from a 165 x 52 preview would stretch its bevel over every new row.
    internal sealed class TrayMaterial {
        internal const double Radius=23;
        readonly PanelAppearance appearance;
        readonly Color tint;
        readonly Drawing.Size original;
        readonly byte[] backdrop;
        RadialGradientBrush reflection;
        internal static TrayMaterial Sample(Drawing.Rectangle bounds,Color tint,PanelAppearance appearance,double scale,Func<bool> sampled){
            using(var shot=Capture(bounds,appearance)){
                // A late copy may contain the preview. Signal the UI before
                // starting the blur, and discard any copy made past its deadline.
                return new TrayMaterial(sampled()?shot:null,tint,appearance,scale);
            }
        }
        TrayMaterial(Drawing.Bitmap shot,Color tint,PanelAppearance appearance,double scale){
            this.tint=tint;this.appearance=appearance;
            if(shot==null)return;
            original=shot.Size;
            int diffusion=1+(int)Math.Round((appearance.Frost/5)*scale);
            backdrop=BackdropPixels(shot,original.Width,original.Height,diffusion);
        }
        internal BitmapSource Paint(Drawing.Size size,double scale,out bool light){
            var scene=backdrop;
            if(scene!=null&&size!=original){
                var source=BitmapSource.Create(original.Width,original.Height,96,96,PixelFormats.Bgr32,null,scene,original.Width*4);
                var scaled=new TransformedBitmap(source,new ScaleTransform((double)size.Width/original.Width,(double)size.Height/original.Height));
                scene=new byte[size.Width*size.Height*4];
                scaled.CopyPixels(scene,size.Width*4,0);
            }
            return Shade(scene,size.Width,size.Height,tint,true,false,Radius*scale,false,appearance,scale,out light);
        }
        internal Brush BrushFor(Window window,BitmapSource image,double scale,bool light){
            // All sizes share one pointer tracker for the lifetime of this flyout.
            if(reflection==null)reflection=Reflection(window,appearance.ClearBlend);
            return Finish(window,image,image.PixelWidth/scale,image.PixelHeight/scale,tint,false,Radius,appearance,light,reflection);
        }
    }
    static BitmapSource Paint(Drawing.Bitmap shot,int w,int h,Color tint,bool frosted,bool nativeClip,double radius,bool dockMaterial,PanelAppearance appearance,out bool light){
        int diffusion=appearance==null?(frosted?13:6):1+appearance.Frost/5;
        var scene=shot==null?null:BackdropPixels(shot,w,h,diffusion);
        return Shade(scene,w,h,tint,frosted,nativeClip,radius,dockMaterial,appearance,1,out light);
    }
    static BitmapSource Shade(byte[] scene,int w,int h,Color tint,bool frosted,bool nativeClip,double radius,bool dockMaterial,PanelAppearance appearance,double scale,out bool light){
        double clear=appearance==null?0:appearance.ClearBlend;
        double backdrop=appearance==null?1:appearance.BackdropFraction;
        double legacyDensity=nativeClip?1:dockMaterial?.958:frosted?.987:.94;
        double density=(1-(1-legacyDensity)*backdrop)*(1-clear)+LiquidGlass.BodyOpacity*clear;
        bool captured=scene!=null;
        if(!captured)scene=new byte[4];
        double bevel=1.8*scale;
        double inset=nativeClip?0:scale;
        radius=Math.Min(radius,Math.Min(w,h)*.5-inset);
        var pixels=new byte[w*h*4];
        double[] dye={tint.B,tint.G,tint.R},average=new double[3];
        int samples=0;
        if(captured)for(int y=0;y<h;y+=8)for(int x=0;x<w;x+=8){
            for(int c=0;c<3;c++)average[c]+=scene[(y*w+x)*4+c];
            samples++;
        }
        for(int c=0;c<3;c++)average[c]=captured?average[c]/samples:dye[c];
        double tintLuma=.0722*tint.B+.7152*tint.G+.2126*tint.R;
        double sceneLuma=.0722*average[0]+.7152*average[1]+.2126*average[2];
        light=dockMaterial?tintLuma*(1-clear)+sceneLuma*clear>=163*(1-clear)+130*clear:sceneLuma>=130;
        double transmission=captured?(dockMaterial?.32:frosted?.46:.60)*backdrop:0;
        for(int c=0;c<3;c++)dye[c]=dockMaterial
            ? dye[c]*(1-transmission-.06)+average[c]*.06
            : average[c]*(1-transmission-.24)+dye[c]*.17+(light?247:128)*.07;
        if(captured&&clear>0){
            for(int c=0;c<3;c++)dye[c]*=1-clear;
            transmission=transmission*(1-clear)+clear;
        }
        for(int y=0;y<h;y++){
            double dy=y+.5-Math.Max(inset+radius,Math.Min(h-inset-radius,y+.5));
            double wash=.037*Math.Exp(-y/(h*.28));
            for(int x=0;x<w;x++){
                int dest=(y*w+x)*4,src=captured?dest:0;
                double dx=x+.5-Math.Max(inset+radius,Math.Min(w-inset-radius,x+.5));
                double length=Math.Sqrt(dx*dx+dy*dy),depth=radius-length;
                if(depth<=-.5&&!nativeClip)continue;
                double coverage=nativeClip?1:Math.Min(1,depth+.5);
                double luma=.0722*(dye[0]+scene[src]*transmission)+.7152*(dye[1]+scene[src+1]*transmission)+.2126*(dye[2]+scene[src+2]*transmission);
                // Preserve legibility across a panel that straddles light and dark windows.
                double lift=dockMaterial
                    ? (light?Math.Max(0,151-luma)*.86-Math.Max(0,luma-185)*.75:Math.Min(0,89-luma)*.80)
                    : (light?Math.Max(0,153-luma):Math.Min(0,99-luma));
                double alpha=density;
                double glow=(lift+wash*(1-.65*x/w)*160)*(1-clear);
                if(depth>=bevel||length==0){
                    for(int c=0;c<3;c++)pixels[dest+c]=(byte)(Math.Max(0,Math.Min(255,dye[c]+scene[src+c]*transmission+glow))*alpha);
                    pixels[dest+3]=(byte)(255*alpha);
                    continue;
                }
                double nx=dx/length,ny=dy/length;
                double curve=1-Math.Max(0,depth)/bevel;
                double angle=curve*1.45,normal=Math.Sin(angle);
                double bend=(.4+normal*normal)*bevel*1.25;
                int u=(int)Math.Max(0,Math.Min(w-1,x-nx*bend)),v=(int)Math.Max(0,Math.Min(h-1,y-ny*bend));
                int sample=captured?(v*w+u)*4:0;
                // Two reflected area lights, strongest where the bevel normal
                // faces the light. Their falloff avoids an outline around the panel.
                double key=Math.Max(0,-nx*.57-ny*.82);
                double fill=Math.Max(0,nx*.68+ny*.73);
                double along=Math.Exp(-Math.Pow((x-.19*w)/(.21*w),2)-Math.Pow(y/(.34*h),2));
                double opposite=Math.Exp(-Math.Pow((x-.85*w)/(.24*w),2)-Math.Pow((y-h)/(.37*h),2));
                double spec=Math.Exp(-Math.Pow((depth/scale-.65)/.60,2))*(.09+key*(.23+along*.20)+fill*(.13+opposite*.12));
                double caustic=Math.Exp(-Math.Pow((depth/scale-1.45)/.75,2))*fill*.10;
                double mix=normal*normal*.14*backdrop;
                alpha=nativeClip?1:(density+(.95-density)*normal)*coverage;
                for(int c=0;c<3;c++){
                    double color=(dye[c]+scene[src+c]*transmission+glow)*(1-mix)+scene[sample+c]*mix;
                    color=color*(1-spec)+250*spec+caustic*85;
                    pixels[dest+c]=(byte)(Math.Max(0,Math.Min(255,color))*alpha);
                }
                pixels[dest+3]=(byte)(255*alpha);
            }
        }
        var image=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,w*4);image.Freeze();
        return image;
    }
    static Brush Finish(FrameworkElement host,BitmapSource image,double w,double h,Color tint,bool nativeClip,double radius,PanelAppearance appearance,bool light,RadialGradientBrush reflection=null){
        double clear=appearance==null?0:appearance.ClearBlend,inset=nativeClip?0:1;
        radius=Math.Min(radius,Math.Min(w,h)*.5-inset);
        var ink=light?new SolidColorBrush(Color.FromRgb(25,31,44)):Brushes.White;
        var window=host as Window;
        if(window!=null)window.Foreground=ink;
        host.Resources["PanelInk"]=ink;
        GlassScroll.Apply(host.Resources,light);
        host.Resources["PanelHover"]=light?new SolidColorBrush(Color.FromArgb(40,34,55,86)):ControlFill(true);
        var labels=new Style(typeof(TextBlock));labels.Setters.Add(new Setter(TextBlock.ForegroundProperty,ink));host.Resources[typeof(TextBlock)]=labels;
        var drawing=new DrawingGroup();var area=new Rect(0,0,w,h);
        var body=new RectangleGeometry(new Rect(inset,inset,w-2*inset,h-2*inset),radius,radius);
        if(reflection==null)reflection=Reflection(window,clear,w,h);
        using(var dc=drawing.Open()){
            if(clear>0){
                var baseGlass=LiquidGlass.BodyBrush();LiquidGlass.TintBody(baseGlass,tint);
                baseGlass.Opacity=clear;dc.DrawGeometry(baseGlass,null,body);
            }
            dc.DrawImage(image,area);
            dc.PushClip(body);dc.DrawRectangle(reflection,null,area);dc.Pop();
            if(clear>0){
                var rim=LiquidGlass.RimBrush();rim.Opacity=clear;
                dc.DrawGeometry(null,new Pen(rim,1.2),body);
            }
        }
        return new DrawingBrush(drawing){Stretch=Stretch.Fill};
    }
    static RadialGradientBrush Reflection(Window window,double clear,double fixedWidth=0,double fixedHeight=0){
        var reflection=new RadialGradientBrush(Color.FromArgb(14,230,241,255),Colors.Transparent);
        reflection.RadiusX=.46;reflection.RadiusY=.14;
        reflection.RelativeTransform=new RotateTransform(-13,.48,.24);
        reflection.Center=reflection.GradientOrigin=new Point(.26,.17);
        reflection.Opacity=1-clear;
        if(window==null||clear>=1)return reflection;
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(45)};
        timer.Tick+=(s,e)=>{
            double w=fixedWidth>0?fixedWidth:window.ActualWidth,h=fixedHeight>0?fixedHeight:window.ActualHeight;
            if(!window.IsVisible||w<=0||h<=0)return;
            var p=window.PointFromScreen(new Point(System.Windows.Forms.Cursor.Position.X,System.Windows.Forms.Cursor.Position.Y));
            var spot=new Point(.23+.28*Math.Max(0,Math.Min(1,p.X/w)),.14+.24*Math.Max(0,Math.Min(1,p.Y/h)));
            if((spot-reflection.Center).Length>.004)reflection.Center=reflection.GradientOrigin=spot;
        };
        if(window.IsLoaded)timer.Start();else window.Loaded+=(s,e)=>timer.Start();window.Closed+=(s,e)=>timer.Stop();
        return reflection;
    }

    internal static Brush ControlFill(bool accent){
        var brush=new LinearGradientBrush{StartPoint=new Point(.12,0),EndPoint=new Point(.35,1)};
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(accent?(byte)69:(byte)39,236,239,249),0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(accent?(byte)46:(byte)24,205,211,229),.30));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(accent?(byte)38:(byte)19,183,190,211),1));
        brush.Freeze();return brush;
    }
}
