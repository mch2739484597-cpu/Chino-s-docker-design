using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Threading.Tasks;
using Forms=System.Windows.Forms;

// A child of Explorer's desktop view shares its stacking order, including Win+D.
// Input is handled by this surface only. Applications have their own HWNDs.
internal sealed class TabletDesktop : TabletSurface {
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr window,ref System.Drawing.Point point);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,uint flags);
    readonly HwndSource source;
    readonly Grid root=new Grid(),area=new Grid();
    UniformGrid tiles;
    readonly Canvas strip=new Canvas();
    readonly Dictionary<int,UniformGrid> pageViews=new Dictionary<int,UniformGrid>();
    readonly TranslateTransform scroll=new TranslateTransform(),homeShift=new TranslateTransform();
    int columns,rows,settleRevision;
    double tileSize,dragOffset,lastX,velocity,dragExtreme;
    int dragDirection;
    long lastMove;
    bool dragging,leaving,pausedPage;
    readonly StackPanel dots=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
    readonly Action<string> launch;
    Image returning;
    internal override void AnimateReturn(WindowFrame frame){
        if(disposed||!Ready||!DockSettings.AnimationsEnabled)return;
        if(returning!=null)root.Children.Remove(returning);
        var rect=frame.Bounds;
        var at=root.PointFromScreen(new Point(rect.Left,rect.Top));
        var end=root.PointFromScreen(new Point(rect.Right,rect.Bottom));
        var scale=new ScaleTransform(1,1);
        var card=new Image{Source=frame.Preview(),Width=end.X-at.X,Height=end.Y-at.Y,Stretch=Stretch.Fill,
            HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,
            Margin=new Thickness(at.X,at.Y,0,0),RenderTransform=scale,RenderTransformOrigin=new Point(.5,.65),
            IsHitTestVisible=false};
        returning=card;Grid.SetRowSpan(card,4);root.Children.Add(card);
        TabletMotion.Move(scale,ScaleTransform.ScaleXProperty,1,.28,230);
        TabletMotion.Move(scale,ScaleTransform.ScaleYProperty,1,.28,230);
        TabletMotion.Move(card,UIElement.OpacityProperty,1,0,235,()=>{
            root.Children.Remove(card);if(returning==card)returning=null;
        });
    }
    readonly Action<bool> center;
    List<CatalogApp> items=new List<CatalogApp>();
    int page,pages=1,generation,iconPixels;
    double dpiScale=1;
    readonly Border loadingCover=new Border();
    bool disposed,loading,wallpaperReady,firstPageReady,revealing;
    internal override bool Ready {get{return !disposed&&loadingCover.Visibility==Visibility.Collapsed;}}
    string stamp;
    TouchDevice contact;
    int? lastTouch;
    Button tapTarget;
    bool moved;
    Point? start;
    System.Drawing.Rectangle bounds;
    internal static IntPtr Host {get{return GetParent(DesktopIcons.List());}}
    internal TabletDesktop(IntPtr host,Action<string> launch,Action<bool> center){
        if(host==IntPtr.Zero)throw new InvalidOperationException("未找到 Windows 桌面");
        this.launch=launch;this.center=center;
        var options=new HwndSourceParameters("Chino 平板桌面"){ParentWindow=host,WindowStyle=0x50000000,Width=1,Height=1};
        source=new HwndSource(options);
        try{
            source.CompositionTarget.BackgroundColor=Color.FromRgb(28,37,55);
            root.UseLayoutRounding=true;root.SnapsToDevicePixels=true;
            root.Background=new SolidColorBrush(Color.FromRgb(38,52,81));
            root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(52)});
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            root.RowDefinitions.Add(new RowDefinition{Height=new GridLength(85)});
            area.ClipToBounds=true;area.RenderTransform=homeShift;strip.RenderTransform=scroll;
            strip.SnapsToDevicePixels=false;
            Grid.SetRow(area,1);area.Children.Add(strip);root.Children.Add(area);
            Grid.SetRow(dots,2);root.Children.Add(dots);
            var loadingText=new TextBlock{Text="正在准备平板桌面",FontSize=19,FontWeight=FontWeights.Medium,Foreground=Brushes.White,
                Margin=new Thickness(0,0,0,15),HorizontalAlignment=HorizontalAlignment.Center};
            var progress=new ProgressBar{IsIndeterminate=true,Width=136,Height=3,BorderThickness=new Thickness(0)};
            loadingCover.Background=new LinearGradientBrush(Color.FromRgb(39,55,79),Color.FromRgb(21,28,44),90);
            loadingCover.Child=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Children={loadingText,progress}};
            Grid.SetRowSpan(loadingCover,4);root.Children.Add(loadingCover);
            source.RootVisual=root;Fit(host);
            root.SizeChanged+=(s,e)=>Layout();
            area.SizeChanged+=(s,e)=>{foreach(var grid in pageViews.Values)grid.Height=Math.Max(1,area.ActualHeight);};
            Stylus.SetIsPressAndHoldEnabled(root,false);
            root.PreviewTouchDown+=(s,e)=>{
                e.Handled=true;lastTouch=e.Timestamp;
                if(contact!=null||!Ready||leaving||!e.TouchDevice.Capture(root))return;
                contact=e.TouchDevice;
                var p=e.GetTouchPoint(root).Position;
                tapTarget=HitButton(p);BeginGesture(p,e.Timestamp);
            };
            root.PreviewTouchMove+=(s,e)=>{
                e.Handled=true;lastTouch=e.Timestamp;
                if(e.TouchDevice==contact)MoveGesture(e.GetTouchPoint(root).Position,e.Timestamp);
            };
            root.PreviewTouchUp+=(s,e)=>{
                e.Handled=true;lastTouch=e.Timestamp;
                if(e.TouchDevice!=contact)return;
                var p=e.GetTouchPoint(root).Position;
                var target=tapTarget;
                bool tap=start.HasValue&&!dragging&&!moved&&(p-start.Value).Length<12&&target!=null&&HitButton(p)==target;
                EndGesture(e.Timestamp);ReleaseContact();
                if(tap&&target.IsEnabled)target.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,target));
            };
            root.LostTouchCapture+=(s,e)=>{
                if(e.TouchDevice!=contact)return;
                contact=null;tapTarget=null;EndGesture(e.Timestamp);
            };
            // Some remote viewers send ordinary mouse drags; keep that input path too.
            root.PreviewMouseLeftButtonDown+=(s,e)=>{
                if(PromotedTouch(e,lastTouch)){e.Handled=true;return;}
                if(contact!=null||!Ready||leaving)return;
                BeginGesture(e.GetPosition(root),e.Timestamp);
                if(dragging){root.CaptureMouse();e.Handled=true;}
            };
            root.PreviewMouseMove+=(s,e)=>{
                if(contact==null&&!PromotedTouch(e,lastTouch)&&e.LeftButton==MouseButtonState.Pressed)
                    e.Handled=MoveGesture(e.GetPosition(root),e.Timestamp);
            };
            root.PreviewMouseLeftButtonUp+=(s,e)=>{
                if(PromotedTouch(e,lastTouch)){e.Handled=true;return;}
                if(contact!=null)return;
                bool dragged=dragging;EndGesture(e.Timestamp);
                if(dragged){root.ReleaseMouseCapture();e.Handled=true;}
            };
            root.LostMouseCapture+=(s,e)=>{
                if(contact==null&&dragging&&Mouse.Captured!=root)EndGesture(e.Timestamp);
            };
            root.MouseWheel+=(s,e)=>{if(!Ready)return;Turn(e.Delta<0?1:-1);e.Handled=true;};
            timer.Tick+=(s,e)=>{if(source.IsDisposed){timer.Stop();return;}Fit(host);if(dpiScale!=VisualTreeHelper.GetDpi(root).DpiScaleX)Layout();Refresh();};timer.Start();
            LoadWallpaper();Refresh();
        }catch{Dispose();throw;}
    }
    internal TabletDesktop(Action<string> launch,Action<bool> center):this(Host,launch,center){}
    internal override TabletEdgeWindow CreateEdge(Action reveal,Action home){return new TabletHomeEdge(reveal,home);}
    internal override TabletInputKeyboard CreateKeyboard(){return new TabletKeyboard();}
    internal override Window CreateCenter(bool controls,MessageBanners messages,ShellBars bar){
        var center=new TabletCenter(controls,messages);center.AttachDesktop(this,bar);return center;
    }
    internal static bool PromotedTouch(MouseEventArgs e,int? handledTouch){
        return TouchPromotion.IsPromoted(e,handledTouch);
    }
    Button HitButton(Point point){
        var hit=root.InputHitTest(point) as DependencyObject;
        while(hit!=null&&!(hit is Button))hit=VisualTreeHelper.GetParent(hit);
        return hit as Button;
    }
    void ReleaseContact(){
        var device=contact;contact=null;tapTarget=null;
        if(device!=null&&device.Captured==root)device.Capture(null);
    }
    void BeginGesture(Point p,int time){
        start=p;dragOffset=scroll.X;velocity=0;lastX=p.X;lastMove=time;moved=false;
        pausedPage=scroll.HasAnimatedProperties&&Math.Abs(scroll.X+page*root.ActualWidth)>1;
        if(pausedPage)InterruptScroll();
    }
    bool MoveGesture(Point p,int time){
        if(!start.HasValue)return false;
        var delta=p-start.Value;
        if(delta.Length>=12)moved=true;
        bool edge=StatusBarAtBottom?start.Value.Y>=root.ActualHeight-65:start.Value.Y<=65;
        double inward=StatusBarAtBottom?-delta.Y:delta.Y;
        if(!dragging&&edge&&inward>=34&&inward>Math.Abs(delta.X)){
            bool right=start.Value.X>root.ActualWidth/2;
            start=null;ReleaseContact();if(Mouse.Captured!=null)Mouse.Capture(null);
            center(right);return true;
        }
        if(!dragging){
            if(Math.Abs(delta.X)<9||Math.Abs(delta.X)<1.2*Math.Abs(delta.Y))return false;
            InterruptScroll();dragOffset=scroll.X;dragging=true;
            dragDirection=Math.Sign(delta.X);dragExtreme=start.Value.X;
            if(contact==null)root.CaptureMouse();
        }
        int dt=unchecked(time-(int)lastMove);
        if(dt>0){velocity=(p.X-lastX)/dt;lastMove=time;lastX=p.X;}
        // A resting finger can report one or two pixels back along a straight swipe.
        // Track absolute travel so a deliberate reversal never accumulates a lag.
        double reversal=(dragExtreme-p.X)*dragDirection;
        if(reversal>0&&reversal<2)return true;
        if(reversal>=2)dragDirection=-dragDirection;
        dragExtreme=p.X;
        DragTo(dragOffset+delta.X);return true;
    }
    void EndGesture(int time){
        start=null;
        if(!dragging){if(pausedPage)GoTo(page);pausedPage=false;return;}
        pausedPage=false;
        dragging=false;FinishDrag(unchecked(time-(int)lastMove)<100?velocity:0);
    }
    void Fit(IntPtr host){
        var rect=Forms.Screen.PrimaryScreen.Bounds;var point=rect.Location;
        ScreenToClient(host,ref point);rect.Location=point;
        if(rect==bounds)return;
        SetWindowPos(source.Handle,IntPtr.Zero,rect.X,rect.Y,rect.Width,rect.Height,0x10);bounds=rect;
    }
    internal Brush Wallpaper {get{return root.Background;}}
    async void LoadWallpaper(){
        string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"Microsoft\Windows\Themes\TranscodedWallpaper");
        try{
            var image=await Task.Run(()=>{
                using(var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                    var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.StreamSource=stream;bitmap.CacheOption=BitmapCacheOption.OnLoad;
                    bitmap.DecodePixelWidth=Math.Min(3840,Forms.Screen.PrimaryScreen.Bounds.Width);bitmap.EndInit();bitmap.Freeze();return bitmap;
                }
            });
            if(!disposed)root.Background=new ImageBrush(image){Stretch=Stretch.UniformToFill};
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(NotSupportedException){}catch(FileFormatException){}
        finally{wallpaperReady=true;Reveal();}
    }
    void Reveal(){
        if(disposed||revealing||!wallpaperReady||!firstPageReady||stamp==null)return;
        revealing=true;
        TabletMotion.Move(homeShift,TranslateTransform.YProperty,14,0,290);

        if(!DockSettings.AnimationsEnabled){
            loadingCover.Visibility=Visibility.Collapsed;KeepNeighbours();return;
        }
        var fade=new DoubleAnimation(1,0,TimeSpan.FromMilliseconds(180));
        fade.Completed+=(s,e)=>{if(!disposed){loadingCover.Visibility=Visibility.Collapsed;KeepNeighbours();}};
        loadingCover.AnimateAtDisplayRate(UIElement.OpacityProperty,fade);
    }
    static string[] Folders(){return new[]{Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)};}
    static List<CatalogApp> Entries(){
        var result=new List<CatalogApp>();
        foreach(var dir in Folders()){
            try{
                foreach(var f in new DirectoryInfo(dir).EnumerateFileSystemInfos()){
                    if((f.Attributes&(FileAttributes.Hidden|FileAttributes.System))!=0)continue;
                    bool link=f.Extension.Equals(".lnk",StringComparison.OrdinalIgnoreCase)||f.Extension.Equals(".url",StringComparison.OrdinalIgnoreCase);
                    result.Add(new CatalogApp{Name=link?Path.GetFileNameWithoutExtension(f.Name):f.Name,Target=f.FullName});
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        result.Add(new CatalogApp{Name="此电脑",Target="shell:MyComputerFolder"});
        result.Add(new CatalogApp{Name="回收站",Target="shell:RecycleBinFolder"});
        return result.OrderBy(i=>i.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    async void Refresh(){
        if(loading||disposed)return;
        loading=true;
        try{
            var revision=String.Join("/",Folders().Select(d=>Directory.GetLastWriteTimeUtc(d).Ticks.ToString()));
            if(stamp==revision)return;
            var list=await Task.Run(()=>Entries());if(disposed)return;
            stamp=revision;items=list;Layout();
        }catch(IOException){}catch(UnauthorizedAccessException){}finally{loading=false;}
    }
    void InterruptScroll(){
        ++settleRevision;
        double x=scroll.X;scroll.BeginAnimation(TranslateTransform.XProperty,null);scroll.X=x;
    }
    void DragTo(double x){
        double end=-(pages-1)*root.ActualWidth;
        if(x>0)x=50*(1-Math.Exp(-x/170));
        if(x<end)x=end-50*(1-Math.Exp((x-end)/170));
        scroll.X=x;
    }
    void FinishDrag(double speed){
        double width=Math.Max(1,root.ActualWidth);
        int origin=(int)Math.Round(-dragOffset/width);
        double travel=(scroll.X-dragOffset)/width;
        int target=(int)Math.Round(-scroll.X/width);
        if(Math.Abs(travel)>.18||(Math.Abs(travel)*width>16&&Math.Abs(speed)>.48))
            target=origin+(travel<0?1:-1);
        GoTo(target);
    }
    void Turn(int step){GoTo(page+step);}
    void GoTo(int index){
        if(disposed||leaving||tiles==null)return;
        int next=Math.Max(0,Math.Min(pages-1,index));
        double width=root.ActualWidth,from=scroll.X,to=-next*width;
        InterruptScroll();
        int visible=Math.Max(0,Math.Min(pages-1,(int)Math.Round(-from/Math.Max(1,width))));
        for(int n=Math.Min(visible,next);n<=Math.Max(visible,next);n++)EnsurePage(n);
        page=next;tiles=pageViews[page];UpdateDots();
        int revision=settleRevision;
        TabletMotion.Move(scroll,TranslateTransform.XProperty,from,to,Math.Min(340,155+135*Math.Abs(to-from)/Math.Max(1,width)),()=>{
            if(disposed||revision!=settleRevision)return;
            KeepNeighbours();
        });
    }
    void KeepNeighbours(){
        foreach(int n in pageViews.Keys.Where(i=>Math.Abs(i-page)>1).ToArray()){
            strip.Children.Remove(pageViews[n]);pageViews.Remove(n);
        }
        if(page>0)EnsurePage(page-1);
        if(page+1<pages)EnsurePage(page+1);
    }
    internal override void Leave(Action finished){
        if(!Ready){finished();return;}
        leaving=true;dragging=false;start=null;ReleaseContact();if(Mouse.Captured==root)root.ReleaseMouseCapture();
        area.IsHitTestVisible=dots.IsHitTestVisible=false;
        TabletMotion.Move(homeShift,TranslateTransform.YProperty,homeShift.Y,12,150);
        TabletMotion.Move(dots,UIElement.OpacityProperty,dots.Opacity,0,130);
        TabletMotion.Move(area,UIElement.OpacityProperty,area.Opacity,0,150,()=>{if(leaving&&!disposed)finished();});
    }
    internal override void CancelLeave(){
        leaving=false;area.IsHitTestVisible=dots.IsHitTestVisible=true;
        TabletMotion.Move(homeShift,TranslateTransform.YProperty,homeShift.Y,0,190);
        TabletMotion.Move(dots,UIElement.OpacityProperty,dots.Opacity,1,150);
        TabletMotion.Move(area,UIElement.OpacityProperty,area.Opacity,1,190);
    }
    static TextBlock Label(string name,double size){return new TextBlock{Text=name,FontSize=size,Foreground=Brushes.White,TextAlignment=TextAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis,
        Effect=new System.Windows.Media.Effects.DropShadowEffect{ShadowDepth=1,BlurRadius=4,Color=Colors.Black}};}
    internal static Button Button(string name,Action act){
        var b=QuickControls.ActionButton(name,act);b.Background=Brushes.Transparent;b.BorderThickness=new Thickness(0);b.Padding=new Thickness(4);
        b.Resources["PanelHover"]=new SolidColorBrush(Color.FromArgb(46,255,255,255));b.Foreground=Brushes.White;b.HorizontalContentAlignment=HorizontalAlignment.Center;
        var scale=new ScaleTransform();b.RenderTransformOrigin=new Point(.5,.5);b.RenderTransform=scale;
        Action<double,int> press=(to,ms)=>{
            if(!DockSettings.AnimationsEnabled)return;
            TabletMotion.Move(scale,ScaleTransform.ScaleXProperty,scale.ScaleX,to,ms);
            TabletMotion.Move(scale,ScaleTransform.ScaleYProperty,scale.ScaleY,to,ms);
        };
        b.PreviewMouseLeftButtonDown+=(s,e)=>press(.955,85);
        b.LostMouseCapture+=(s,e)=>press(1,155);
        b.PreviewMouseLeftButtonUp+=(s,e)=>press(1,155);
        return b;
    }
    void Layout(){
        if(disposed||root.ActualWidth<1)return;
        ++generation;firstPageReady=false;dragging=false;start=null;ReleaseContact();
        if(Mouse.Captured==root)root.ReleaseMouseCapture();InterruptScroll();
        columns=Math.Max(2,Math.Min(6,(int)(root.ActualWidth/175)));
        rows=Math.Max(1,Math.Min(5,(int)((root.ActualHeight-185)/102)));
        int count=columns*rows;pages=Math.Max(1,(items.Count+count-1)/count);page=Math.Min(page,pages-1);
        tileSize=Math.Max(44,Math.Min(91,Math.Min(root.ActualWidth*.57/columns,(root.ActualHeight-185)/rows*.58)));
        dpiScale=VisualTreeHelper.GetDpi(root).DpiScaleX;
        iconPixels=(int)Math.Ceiling((tileSize-6)*dpiScale);
        pageViews.Clear();strip.Children.Clear();scroll.X=-page*root.ActualWidth;
        tiles=EnsurePage(page);UpdateDots();
        if(Ready)KeepNeighbours();
    }
    UniformGrid EnsurePage(int index){
        UniformGrid grid;if(pageViews.TryGetValue(index,out grid))return grid;
        int count=columns*rows;double size=tileSize;
        grid=new UniformGrid{Rows=rows,Columns=columns,Width=root.ActualWidth*.89,Height=Math.Max(1,area.ActualHeight)};
        // Composite the icons and their captions as one page. Independent pixel
        // snapping at fractional offsets makes neighbours shimmer during a pan.
        grid.CacheMode=new BitmapCache{SnapsToDevicePixels=false};
        Canvas.SetLeft(grid,(index+.055)*root.ActualWidth);pageViews.Add(index,grid);strip.Children.Add(grid);
        var batch=new List<Tuple<CatalogApp,Image>>();
        foreach(var item in items.Skip(index*count).Take(count)){
            var data=item;
            Button b=null;
            b=Button(item.Name,()=>{
                var p=b.PointToScreen(new Point(b.ActualWidth/2,b.Padding.Top+size/2));
                LaunchOrigin=new System.Drawing.Point((int)Math.Round(p.X),(int)Math.Round(p.Y));
                try{launch(data.Target);}finally{LaunchOrigin=null;}
            });b.ToolTip=item.Name;
            b.HorizontalAlignment=HorizontalAlignment.Center;b.VerticalAlignment=VerticalAlignment.Center;
            b.MinWidth=size+12;b.Padding=new Thickness(6);
            var icon=new Image{Stretch=Stretch.Uniform,Margin=new Thickness(3),HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            RenderOptions.SetBitmapScalingMode(icon,BitmapScalingMode.HighQuality);
            var fallback=Label(item.Name.Substring(0,1),size*.49);fallback.VerticalAlignment=VerticalAlignment.Center;
            var tile=new Border{Width=size,Height=size,CornerRadius=new CornerRadius(size*.22),
                Background=new SolidColorBrush(Color.FromArgb(88,45,52,68)),Child=new Grid{Children={fallback,icon}}};
            batch.Add(Tuple.Create(item,icon));
            var name=Label(item.Name,15);name.Margin=new Thickness(0,5,0,0);name.FontWeight=FontWeights.Medium;
            TextOptions.SetTextFormattingMode(name,TextFormattingMode.Display);
            b.Content=new StackPanel{MaxWidth=Math.Max(70,root.ActualWidth*.86/columns-12),VerticalAlignment=VerticalAlignment.Center,Children={tile,name}};
            grid.Children.Add(b);
        }
        PreparePage(batch,generation,iconPixels,index==page,grid);
        return grid;
    }
    void UpdateDots(){
        dots.Children.Clear();
        if(pages>1){
            int first=Math.Max(0,Math.Min(page-2,pages-5));int last=Math.Min(pages,first+5);
            for(int n=first;n<last;n++){
                int index=n;var dot=Button("第 "+(n+1)+" 页",()=>GoTo(index));dot.Content=n==page?"●":"○";dot.MinWidth=40;dot.Height=42;dots.Children.Add(dot);
            }
        }

    }
    void ShowIcon(Image view,ImageSource image){
        var bitmap=(BitmapSource)image;
        view.MaxWidth=bitmap.PixelWidth/dpiScale;view.MaxHeight=bitmap.PixelHeight/dpiScale;
        view.Source=image;
    }
    async void PreparePage(List<Tuple<CatalogApp,Image>> batch,int ticket,int requested,bool first,UniformGrid owner){
        var pending=new Queue<Tuple<CatalogApp,Image>>(batch);
        var load=Task.WhenAll(LoadIcons(pending,ticket,requested,owner),LoadIcons(pending,ticket,requested,owner),LoadIcons(pending,ticket,requested,owner));
        // A disconnected shortcut may leave the shell provider waiting. Each tile
        // already has a vector label, so the desktop remains usable in that case.
        if(!load.IsCompleted)await Task.WhenAny(load,Task.Delay(3500));
        if(first&&!disposed&&ticket==generation){firstPageReady=true;Reveal();}
    }
    async Task LoadIcons(Queue<Tuple<CatalogApp,Image>> pending,int ticket,int requested,UniformGrid owner){
        while(pending.Count>0){
            var pair=pending.Dequeue();
            if(disposed||ticket!=generation||owner.Parent!=strip)return;
            ImageSource image=null;
            try{image=await Task.Run(()=>CatalogApp.DesktopIcon(pair.Item1.Target,Math.Max(256,requested)));}catch(Exception){}
            if(disposed||ticket!=generation||owner.Parent!=strip)return;
            if(image!=null){ShowIcon(pair.Item2,image);((Grid)pair.Item2.Parent).Children[0].Visibility=Visibility.Hidden;}
        }
    }
    internal override bool Alive{get{return !source.IsDisposed;}}
    public override void Dispose(){
        if(disposed)return;
        disposed=true;dragging=false;start=null;ReleaseContact();++generation;timer.Stop();
        pageViews.Clear();items.Clear();strip.Children.Clear();root.Background=null;root.Children.Clear();
        if(!source.IsDisposed)source.Dispose();
    }
}
