using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Media.Effects;
using System.Threading.Tasks;
using Drawing=System.Drawing;

internal sealed class WindowOverview : Window {
    internal sealed class Item {internal IntPtr Handle;internal string Title;internal ImageSource Icon;}
    readonly List<Item> items;
    readonly Canvas canvas=new Canvas();
    readonly List<WindowPreview> previews=new List<WindowPreview>();
    readonly Action<IntPtr> focus;
    readonly Func<IntPtr,WindowFrame> snapshot;
    readonly Dictionary<IntPtr,ImageSource> images=new Dictionary<IntPtr,ImageSource>();
    readonly HashSet<IntPtr> attempted=new HashSet<IntPtr>();
    readonly System.Threading.SemaphoreSlim captureSlots=new System.Threading.SemaphoreSlim(2);
    bool ended, dismissOnBlur;
    int selected;
    bool ready;
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern bool SystemParametersInfo(uint action,uint size,StringBuilder path,uint flags);
    internal WindowOverview(List<Item> items,IntPtr front,Action<IntPtr> focus,Func<IntPtr,WindowFrame> snapshot){
        this.snapshot=snapshot;
        this.items=items;this.focus=focus;selected=Math.Max(0,items.FindIndex(x=>x.Handle==front));
        Title="Chino Docker design 窗口总览";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;Topmost=true;
        WindowStartupLocation=WindowStartupLocation.Manual;var area=SystemParameters.WorkArea;Top=area.Top;Left=area.Left;Width=area.Width;Height=area.Height;
        Background=new SolidColorBrush(Color.FromRgb(37,42,66));var path=new StringBuilder(1024);
        try{if(SystemParametersInfo(0x73,1024,path,0)&&System.IO.File.Exists(path.ToString())){
            var image=new BitmapImage();image.BeginInit();image.UriSource=new Uri(path.ToString());image.DecodePixelWidth=1600;image.CacheOption=BitmapCacheOption.OnLoad;image.EndInit();
            Background=new ImageBrush(image){Stretch=Stretch.UniformToFill};
        }}catch(Exception){}
        canvas.Background=new SolidColorBrush(Color.FromArgb(83,14,17,34));Content=canvas;
        Loaded+=(s,e)=>{ready=true;Render();};SizeChanged+=(s,e)=>{if(ready)Render();};
        Closed+=(s,e)=>{ended=true;Clear();images.Clear();};Deactivated+=(s,e)=>{
            if(!dismissOnBlur)return;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(()=>{
                if(!ended && !IsActive && IsVisible)Close();
            }));
        };
        MouseWheel+=(s,e)=>Cycle(e.Delta<0?1:-1);
        PreviewKeyDown+=(s,e)=>{
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            if(key==Key.Escape){Close();e.Handled=true;}
            else if(key==Key.Enter){Choose(selected);e.Handled=true;}
            else if(key==Key.Right||key==Key.Down||key==Key.Left||key==Key.Up||key==Key.Tab){Cycle(key==Key.Left||key==Key.Up||(key==Key.Tab&&Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))?-1:1);e.Handled=true;}
        };
    }
    internal void EnableDismiss(){dismissOnBlur=true;}
    void Clear(){foreach(var p in previews)p.Dispose();previews.Clear();canvas.Children.Clear();}
    internal void Cycle(int by){if(items.Count>0){selected=(selected+items.Count+by)%items.Count;Render();}}
    void Choose(int index){if(index<0||index>=items.Count)return;var h=items[index].Handle;Close();focus(h);}
    void Place(FrameworkElement e,double x,double y){Canvas.SetLeft(e,x);Canvas.SetTop(e,y);canvas.Children.Add(e);}
    static TextBlock Label(string name,double size){return new TextBlock{Text=name,FontSize=size,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};}
    async void LoadImage(Item item){
        if(!attempted.Add(item.Handle))return;
        await captureSlots.WaitAsync();
        try{
            if(ended)return;
            var cached=snapshot(item.Handle);
            var image=await Task.Run(()=>{
                var frame=cached??WindowFrame.Capture(item.Handle);
                return frame==null?null:frame.Preview();
            });
            if(!ended&&image!=null){images[item.Handle]=image;Render();}
        }catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex);}finally{captureSlots.Release();}
    }
    static LinearGradientBrush Glass(bool light){
        return new LinearGradientBrush(light?Color.FromArgb(231,73,81,101):Color.FromArgb(229,38,45,61),
            Color.FromArgb(244,19,23,34),80);
    }
    static DropShadowEffect Shadow(double blur,double depth){
        return new DropShadowEffect{Color=Colors.Black,Opacity=.56,BlurRadius=blur,ShadowDepth=depth,Direction=306};
    }
    // Project the thumbnail, rim and caption together into the same tilted plane.
    Viewport3D Plane(FrameworkElement face,double w,double h){
        double a=h/w;
        var mesh=new MeshGeometry3D{
            Positions=new Point3DCollection{new Point3D(-1,a,0),new Point3D(1,a,0),new Point3D(1,-a,0),new Point3D(-1,-a,0)},
            TextureCoordinates=new PointCollection{new Point(0,0),new Point(1,0),new Point(1,1),new Point(0,1)},
            TriangleIndices=new Int32Collection{0,2,1,0,3,2}
        };
        var material=new DiffuseMaterial(Brushes.White);
        Viewport2DVisual3D.SetIsVisualHostMaterial(material,true);
        var view=new Viewport3D{Width=w,Height=h,ClipToBounds=false,
            Camera=new PerspectiveCamera(new Point3D(0,0,3.25),new Vector3D(0,0,-1),new Vector3D(0,1,0),39)};
        view.Children.Add(new ModelVisual3D{Content=new AmbientLight(Colors.White)});
        view.Children.Add(new Viewport2DVisual3D{Geometry=mesh,Material=material,Visual=face,
            Transform=new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0,1,0),-28))});
        return view;
    }
    void Card(int index,double x,double y,double w,double h,bool create,bool hero){
        var face=new Border{Width=w,Height=h,CornerRadius=new CornerRadius(hero?13:10),Background=Glass(create),
            BorderThickness=new Thickness(1),BorderBrush=new LinearGradientBrush(Color.FromArgb(222,216,226,244),Color.FromArgb(108,115,130,156),55),
            Cursor=Cursors.Hand};
        var inside=new Grid{Margin=new Thickness(5)};face.Child=inside;
        if(create){
            var labels=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            var plus=Label("+",Math.Min(44,h*.33));plus.HorizontalAlignment=HorizontalAlignment.Center;
            labels.Children.Add(plus);labels.Children.Add(Label("新建桌面",14));inside.Children.Add(labels);
            AutomationProperties.SetName(face,"新建桌面");
        }else{
            var item=items[index];
            var title=new DockPanel{Height=24,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(5,0,4,0)};
            if(item.Icon!=null)title.Children.Add(new Image{Source=item.Icon,Width=19,Height=19,Margin=new Thickness(0,0,7,0)});
            title.Children.Add(Label(item.Title,13));inside.Children.Add(title);
            var body=new Grid{Margin=new Thickness(1,1,1,28),ClipToBounds=true};inside.Children.Add(body);
            if(item.Icon!=null)body.Children.Add(new Image{Source=item.Icon,Width=32,Height=32});
            ImageSource picture;
            if(!hero && images.TryGetValue(item.Handle,out picture)){
                body.Children.Add(new Image{Source=picture,Stretch=Stretch.Uniform});
            }else if(!hero)LoadImage(item);
            else{
                var p=new WindowPreview(new WindowInteropHelper(this).Handle,item.Handle);previews.Add(p);
                if(!p.Size.IsEmpty){
                    var scale=PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice;
                    double fit=Math.Min((w-14)/p.Size.Width,(h-41)/p.Size.Height);
                    double dw=fit*p.Size.Width,dh=fit*p.Size.Height;
                    p.Draw(new Drawing.Rectangle((int)((x+(w-dw)/2)*scale.M11),(int)((y+7+(h-41-dh)/2)*scale.M22),
                        (int)(dw*scale.M11),(int)(dh*scale.M22)),null);
                }
            }
            AutomationProperties.SetName(face,item.Title);
        }
        if(hero){
            Place(new Border{Width=w,Height=h,CornerRadius=new CornerRadius(14),Background=Glass(false),
                Opacity=.64,Effect=Shadow(24,12),IsHitTestVisible=false},x+10,y+15);
            face.MouseLeftButtonUp+=(s,e)=>Choose(index);Place(face,x,y);
        }else{
            var view=Plane(face,w,h);
            var hit=new Grid{Width=w,Height=h,Background=Brushes.Transparent,Cursor=Cursors.Hand};
            view.IsHitTestVisible=false;hit.Children.Add(view);
            string name=create?"新建桌面":items[index].Title;
            // A real button keeps the projected card keyboard and automation accessible.
            var button=new Button{Content=hit,Width=w,Height=h,Padding=new Thickness(0),BorderThickness=new Thickness(0),Background=Brushes.Transparent,Cursor=Cursors.Hand};
            var template=new ControlTemplate(typeof(Button));template.VisualTree=new FrameworkElementFactory(typeof(ContentPresenter));button.Template=template;
            AutomationProperties.SetName(button,name);button.Click+=(s,e)=>{if(create){Close();DesktopIcons.NewDesktop();}else Choose(index);};
            Place(button,x,y);
        }
    }
    void Render(){
        if(!ready||ended)return;Clear();
        double w=ActualWidth,h=ActualHeight,cy=h*.475;
        int count=Math.Max(0,Math.Min(3,items.Count-1)),slots=count+1;
        double side=Math.Min(w*.235,h*.84/(.625*(1+(slots-1)*.79))),sh=side*.625;
        double start=cy-sh*(1+(slots-1)*.79)/2;
        // Back to front, with a permanently reachable desktop card at the foot of the rail.
        for(int k=0;k<count;k++)Card((selected+1+k)%items.Count,w*.012+2*k,start+k*sh*.79,side,sh,false,false);
        Card(-1,w*.012+2*count,start+count*sh*.79,side,sh,true,false);
        if(items.Count>0){
            double middle=Math.Min(w*.558,h*.68/.625),height=middle*.625;
            Card(selected,w*.595-middle/2,cy-height/2,middle,height,false,true);
        }
    }
}
