using System;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class DockGlassTests {
    const int Width=360,Height=140,Left=40,Top=50;
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static byte[] Frame(Canvas scene){
        scene.Measure(new Size(Width,Height));
        scene.Arrange(new Rect(0,0,Width,Height));
        scene.UpdateLayout();
        var bitmap=new RenderTargetBitmap(Width,Height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(scene);
        var pixels=new byte[Width*Height*4];
        bitmap.CopyPixels(pixels,Width*4,0);
        return pixels;
    }
    static Color Pixel(byte[] frame,int x,int y){
        int i=(y*Width+x)*4;
        return Color.FromArgb(frame[i+3],frame[i+2],frame[i+1],frame[i]);
    }
    static Border Patch(Canvas scene,Int32Rect rect){
        var patch=new Border{Width=rect.Width,Height=rect.Height,Background=new SolidColorBrush(Colors.Black)};
        Canvas.SetLeft(patch,rect.X);Canvas.SetTop(patch,rect.Y);
        scene.Children.Insert(0,patch);
        return patch;
    }
    static bool Contains(Int32Rect rect,int x,int y){
        return x>=rect.X&&x<rect.X+rect.Width&&y>=rect.Y&&y<rect.Y+rect.Height;
    }
    static void AnimatedContent(Canvas scene,Border shelf){
        var left=new Int32Rect(Left+26,Top+8,61,46);
        var right=new Int32Rect(Left+151,Top+5,64,53);
        var a=(SolidColorBrush)Patch(scene,left).Background;
        var b=(SolidColorBrush)Patch(scene,right).Background;
        var black=Frame(scene);
        a.Color=b.Color=Colors.White;
        var white=Frame(scene);
        const int count=60;
        int quietPixels=0,changingPixels=0,maxError=0;
        // Infer the actual material's transmission at each pixel, including gradient tint.
        // Then vary both patches independently and compare against that frame's input.
        for(int t=0;t<count;t++){
            a.Color=Color.FromRgb((byte)((43*t+11)&255),(byte)((71*t+89)&255),(byte)((107*t+63)&255));
            b.Color=Color.FromRgb((byte)((193*t+91)&255),(byte)((131*t+133)&255),(byte)((67*t+225)&255));
            var frame=Frame(scene);
            for(int y=Top;y<Top+shelf.Height;y++)for(int x=Left;x<Left+shelf.Width;x++){
                int i=(y*Width+x)*4;
                bool inLeft=Contains(left,x,y);
                if(!inLeft&&!Contains(right,x,y)){
                    for(int c=0;c<4;c++)Check(frame[i+c]==black[i+c],"Animation leaked outside the moving patches");
                    quietPixels++;
                    continue;
                }
                var color=inLeft?a.Color:b.Color;
                for(int c=0;c<3;c++){
                    Check(white[i+c]-black[i+c]>175,"Glass obscures the animated background");
                    int value=c==0?color.B:c==1?color.G:color.R;
                    int expected=black[i+c]+((white[i+c]-black[i+c])*value+127)/255;
                    maxError=Math.Max(maxError,Math.Abs(frame[i+c]-expected));
                }
                changingPixels++;
            }
            Check(maxError<=2,"Glass used stale or displaced frame pixels at frame "+t+" (max channel error "+maxError+")");
        }
        Console.WriteLine("PASS "+count+" consecutive compositor renders: "+changingPixels+" local pixels agree with their current frame, "+
            quietPixels+" surrounding pixels unchanged, worst channel difference "+maxError+"/255");
    }
    static void Test(string executable){
        var dock=(Window)Activator.CreateInstance(Assembly.LoadFrom(executable).GetType("Dock",true),new object[]{true});
        Check(dock.AllowsTransparency&&dock.Background==null,"Dock host would obscure the live backdrop");
        var shelf=(Border)dock.GetType().GetField("shelf",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(dock);
        ((Panel)shelf.Parent).Children.Remove(shelf);
        // Render the production shelf offscreen with one persistent background visual.
        // Never show the Dock, change focus, or touch the desktop taskbar.
        shelf.Width=200;
        var scene=new Canvas{Background=Brushes.Red};
        var marker=new TextBlock{Text="ABC",FontSize=23,Foreground=Brushes.Lime,Background=Brushes.Yellow};
        Canvas.SetLeft(marker,Left+80);Canvas.SetTop(marker,Top-33);
        scene.Children.Add(marker);
        Canvas.SetLeft(shelf,Left);Canvas.SetTop(shelf,Top);
        scene.Children.Add(shelf);
        var red=Frame(scene);
        var light=shelf.Child as Border;
        Check(light!=null&&!light.IsHitTestVisible&&light.Background is DrawingBrush,"Live rim missing or intercepts pointer input");
        var oldLight=light.Background;
        scene.Background=Brushes.Blue;
        var blue=Frame(scene);
        int x=Left+100,y=Top+32;
        Check(Pixel(red,x,y).R>210&&Pixel(blue,x,y).B>210&&Pixel(blue,x,y).R<55,"Same-page repaint left old pixels in glass");
        Check(oldLight==light.Background,"Page repaint rebuilt the glass decoration");
        Check(Pixel(blue,Left+1,Top+1)==Colors.Blue,"Rounded corner painted onto the surrounding desktop");
        int edgeRed=0;
        for(int row=Top;row<Top+5;row++)edgeRed=Math.Max(edgeRed,Pixel(blue,x,row).R);
        Check(edgeRed>Pixel(blue,x,y).R+25,"Missing top rim highlight: edge="+edgeRed+", body="+Pixel(blue,x,y));
        DependencyObject hit=null;
        VisualTreeHelper.HitTest(shelf,visual=>((UIElement)visual).IsHitTestVisible?
            HitTestFilterBehavior.Continue:HitTestFilterBehavior.ContinueSkipSelfAndChildren,
            result=>{hit=result.VisualHit;return HitTestResultBehavior.Stop;},new PointHitTestParameters(new Point(100,32)));
        Check(hit==shelf,"Rim intercepted the existing Dock hit surface");
        marker.Visibility=Visibility.Hidden;
        var cleared=Frame(scene);
        Check(Pixel(blue,Left+81,Top-32)!=Pixel(cleared,Left+81,Top-32),"Fixture did not repaint outside marker");
        for(int dy=0;dy<64;dy++)
            for(int dx=0;dx<200;dx++)
                Check(Pixel(blue,Left+dx,Top+dy)==Pixel(cleared,Left+dx,Top+dy),"Outside text altered pixels inside the shelf");
        marker.Visibility=Visibility.Visible;
        Canvas.SetTop(marker,Top+20);
        var covered=Frame(scene);
        Check(Pixel(covered,Left+81,Top+21).G>160&&Pixel(covered,Left+40,Top+21)==Pixel(cleared,Left+40,Top+21),
            "Overlapping marker did not show through locally");
        shelf.Width=260;
        var resized=Frame(scene);
        Check(light.Background!=oldLight&&Pixel(resized,Left+255,Top+32).R>0&&Pixel(resized,Left+261,Top+32)==Colors.Blue,
            "Resized glass material exceeded or missed the new bounds");
        marker.Visibility=Visibility.Hidden;
        AnimatedContent(scene,shelf);
        Console.WriteLine("PASS production Dock shelf: immediate red/blue content switch, outside text excluded, overlapping text local, rounded inset rim, input and resize");
    }
    [STAThread] static int Main(string[] args){
        try{Test(args[0]);return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
