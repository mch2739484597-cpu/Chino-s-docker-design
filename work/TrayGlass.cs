using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing=System.Drawing;
using Imaging=System.Drawing.Imaging;

// Explorer keeps the real input surface. Its painted pixels are hidden while
// a transparent WPF window shows the complete icon grid on the shared glass.
internal sealed partial class TrayGlass : IDisposable {
    const int Layered=0x80000;
    const string Mark="LumaDock.TrayGlassLayer";
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr w,out uint key,out byte alpha,out uint flags);
    IntPtr tray;
    readonly Window owner;
    readonly Color tint;
    Border frame;
    Grid grid;
    Window window;
    Drawing.Rectangle bounds;
    readonly Image art=new Image{Stretch=Stretch.Fill,IsHitTestVisible=false};
    readonly Canvas cells=new Canvas{IsHitTestVisible=false};
    readonly Border hover=new Border{CornerRadius=new CornerRadius(8),Background=PanelGlass.ControlFill(false),Visibility=Visibility.Hidden};
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(32)};
    readonly Stopwatch age=Stopwatch.StartNew();
    double dpi;
    bool disposed,closing,busy,first=true,revealing;
    long nextScan,lastComplete;
    int layoutVersion;
    readonly TaskCompletionSource<bool> sampled=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    Frame last,pending;
    static Frame cache;
    static IntPtr cachedTray;
    static readonly System.Threading.SemaphoreSlim captureSlot=new System.Threading.SemaphoreSlim(1);
    static BitmapSource stored;
    static string storedKey;
    static string Key(IntPtr w,Drawing.Size size){
        int pid;Desktop.GetWindowThreadProcessId(w,out pid);
        return pid+"-"+w.ToInt64()+"-"+Desktop.WindowDpi(w)+"-"+size.Width+"x"+size.Height;
    }
    static readonly string store=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumaDock","tray-icons.png");
    internal static async void Warm(IntPtr w){
        if(w==IntPtr.Zero)return;
        Desktop.Rect b;if(!Desktop.GetWindowRect(w,out b))return;
        var bounds=Drawing.Rectangle.FromLTRB(b.Left,b.Top,b.Right,b.Bottom);
        if(!ValidSize(bounds))return;
        string key=Key(w,bounds.Size);
        try{
            var loaded=await Task.Run(()=>Load(key,bounds.Size));
            if(loaded!=null){stored=loaded;storedKey=key;return;}
        }catch(Exception){}
    }
    internal static bool ValidSize(Drawing.Rectangle b){return b.Width>=16&&b.Height>=16&&b.Width<=4096&&b.Height<=4096&&(long)b.Width*b.Height<=4194304;}
    static BitmapSource Load(string key,Drawing.Size size){
        if(!File.Exists(store))return null;
        using(var f=File.OpenRead(store)){
            if(f.Length>8388608)return null;
            var image=BitmapFrame.Create(f,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
            var meta=image.Metadata as BitmapMetadata;
            if(image.PixelWidth!=size.Width||image.PixelHeight!=size.Height||meta==null||
                (meta.GetQuery("/tEXt/{str=Tray}") as string)!=key)return null;
            image.Freeze();return image;
        }
    }
    static void Remember(IntPtr w,Frame next){
        bool save=cache==null||cachedTray!=w||next.Identity!=cache.Identity||!next.Boxes.SequenceEqual(cache.Boxes);
        cache=next;cachedTray=w;stored=next.Image;storedKey=Key(w,new Drawing.Size(stored.PixelWidth,stored.PixelHeight));
        if(!save)return;
        var key=storedKey;
        Task.Run(()=>{
            string temp=store+"."+Guid.NewGuid().ToString("N");
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(store));
                var meta=new BitmapMetadata("png");meta.SetQuery("/tEXt/{str=Tray}",key);
                var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(next.Image,null,meta,null));
                using(var f=File.Create(temp))png.Save(f);
                if(File.Exists(store))File.Replace(temp,store,null);else File.Move(temp,store);
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(NotSupportedException){}
            finally{try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
        });
    }
    internal IntPtr Handle{get{return window==null?IntPtr.Zero:new WindowInteropHelper(window).Handle;}}
    internal bool Active{get{return !closing&&!disposed;}}
    internal bool Attached{get{return tray!=IntPtr.Zero;}}
    internal bool Ready{get{return !first&&Active;}}
    internal static void Restore(IntPtr w){
        if(w==IntPtr.Zero)return;
        var kind=Desktop.GetProp(w,Mark).ToInt32();
        if(kind==1){
            Desktop.SetWindowLong(w,-20,Desktop.GetWindowLong(w,-20)&~Layered);
            if((Desktop.GetWindowLong(w,-20)&Layered)==0)Desktop.RemoveProp(w,Mark);
        }
        if(kind==2){
            uint key=(uint)Desktop.GetProp(w,Mark+"Key").ToInt64(),flags=(uint)Desktop.GetProp(w,Mark+"Flags").ToInt64();
            byte alpha=(byte)Desktop.GetProp(w,Mark+"Alpha").ToInt32();
            if(Desktop.SetLayeredWindowAttributes(w,key,alpha,flags))
                foreach(string suffix in new[]{"","Key","Flags","Alpha"})Desktop.RemoveProp(w,Mark+suffix);
        }
    }
    internal static bool Suppress(IntPtr w){
        if(w==IntPtr.Zero)return false;
        if(Desktop.GetProp(w,Mark)!=IntPtr.Zero)return Desktop.SetLayeredWindowAttributes(w,0,1,2);
        int style=Desktop.GetWindowLong(w,-20);bool added=(style&Layered)==0;
        if(!added){
            uint key,flags;byte alpha;
            if(!GetLayeredWindowAttributes(w,out key,out alpha,out flags))return false;
            Desktop.SetProp(w,Mark+"Key",new IntPtr(key));Desktop.SetProp(w,Mark+"Flags",new IntPtr(flags));Desktop.SetProp(w,Mark+"Alpha",new IntPtr(alpha));
        }
        if(!Desktop.SetProp(w,Mark,new IntPtr(added?1:2)))return false;
        if(added)Desktop.SetWindowLong(w,-20,style|Layered);
        if(Desktop.SetLayeredWindowAttributes(w,0,1,2))return true;
        Restore(w);return false;
    }
    internal static void AnimateIn(Border frame,long elapsed,bool fromBottom=false){
        var zoom=new ScaleTransform();var shift=new TranslateTransform();
        frame.RenderTransformOrigin=new Point(.85,fromBottom?1:0);
        frame.RenderTransform=new TransformGroup{Children={zoom,shift}};
        if(!DockSettings.AnimationsEnabled||elapsed>=160)return;
        double remainder=1-elapsed/160.0,offset=remainder*remainder;
        var duration=TimeSpan.FromMilliseconds(160-elapsed);
        var ease=new QuadraticEase{EasingMode=EasingMode.EaseOut};
        // The transparent HWND has no extra margin. Keep both edges inside it,
        // even for a one-row tray, while expanding away from the status bar.
        var inset=Math.Min(2,frame.ActualHeight*.01)*offset;
        zoom.AnimateAtDisplayRate(ScaleTransform.ScaleXProperty,new DoubleAnimation(1-.025*offset,1,duration){EasingFunction=ease,FillBehavior=FillBehavior.Stop});
        zoom.AnimateAtDisplayRate(ScaleTransform.ScaleYProperty,new DoubleAnimation(1-.04*offset,1,duration){EasingFunction=ease,FillBehavior=FillBehavior.Stop});
        shift.AnimateAtDisplayRate(TranslateTransform.YProperty,new DoubleAnimation(fromBottom?-inset:inset,0,duration){EasingFunction=ease,FillBehavior=FillBehavior.Stop});
    }
    internal TrayGlass(Window owner,Color tint){
        this.owner=owner;this.tint=tint;
        dpi=PresentationSource.FromVisual(HostWindow).CompositionTarget.TransformToDevice.M11;
        timer.Tick+=(s,e)=>Tick();
    }
    Window HostWindow {get{var bar=owner as ShellBars;return bar==null?owner:bar.HostWindow;}}
    internal Drawing.Rectangle Destination(int width,int height){
        return Destination(owner,width,height);
    }
    internal static Drawing.Rectangle Destination(Window owner,int width,int height){
        var bar=owner as ShellBars;
        if(bar!=null)return bar.PopupBounds(null,width,height);
        var p=owner.PointToScreen(new Point(owner.ActualWidth-6,owner.ActualHeight+5));
        var monitor=System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(owner).Handle).Bounds;
        int left=Math.Max(monitor.Left,Math.Min((int)p.X-width,monitor.Right-width));
        int top=Math.Max(monitor.Top,Math.Min((int)p.Y,monitor.Bottom-height));
        return new Drawing.Rectangle(left,top,width,height);
    }
    Drawing.Rectangle surface;
    PanelGlass.TrayMaterial material;
    Brush fallback;
    bool painting;
    void View(Drawing.Rectangle rect){
        bool resize=surface.Size!=rect.Size;
        surface=rect;
        if(window==null){
            window=new Window{Title="Chino Docker design 托盘",Owner=HostWindow,ShowActivated=false,ShowInTaskbar=false,Topmost=true,
                ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent};
            window.Closed+=(s,e)=>{disposed=true;timer.Stop();material=null;if(!closing)ReleaseNative();};
            window.DpiChanged+=(s,e)=>{
                if(!Active||dpi==e.NewDpi.DpiScaleX)return;
                dpi=e.NewDpi.DpiScaleX;
                window.Dispatcher.BeginInvoke(new Action(()=>{
                    if(Active){PlaceSurface();RefreshMaterial();}
                }),DispatcherPriority.Loaded);
            };
        }
        PlaceSurface();
        if(frame==null){
            fallback=new SolidColorBrush(Color.FromArgb(238,tint.R,tint.G,tint.B));
            frame=new Border{CornerRadius=new CornerRadius(PanelGlass.TrayMaterial.Radius),Background=fallback};
            cells.Children.Add(hover);
            frame.Child=grid=new Grid{Children={cells,art}};window.Content=new Grid{Children={frame}};
            RenderOptions.SetBitmapScalingMode(art,BitmapScalingMode.Linear);
            var h=new WindowInteropHelper(window).EnsureHandle();
            Desktop.SetWindowLong(h,-20,Desktop.GetWindowLong(h,-20)|0x08000080);
            HwndSource.FromHwnd(h).AddHook(ShellBars.NoActivateOnClick);
        }
        if(resize)RefreshMaterial();
    }
    void PlaceSurface(){
        window.Width=surface.Width/dpi;window.Height=surface.Height/dpi;
        window.Left=surface.X/dpi;window.Top=surface.Y/dpi;
    }
    async void RefreshMaterial(){
        // Use the vector border immediately. Never let Stretch.Fill deform
        // an old bitmap, including for a single frame while repainting.
        frame.Background=fallback;
        if(painting)return;
        painting=true;
        try{
            if(material==null){
                var initial=surface;double initialScale=dpi;
                var appearance=PanelAppearance.Read(GlassPanel.Tray);
                var sampledMaterial=await Task.Run(()=>PanelGlass.TrayMaterial.Sample(initial,tint,appearance,initialScale,()=>sampled.TrySetResult(true)));
                if(!Active)return;
                material=sampledMaterial;
            }
            // Coalesce repeated Explorer row/DPI changes into one worker.
            // Recheck after the await so late previews cannot win the race.
            while(Active){
                var size=surface.Size;double scale=dpi;bool light=false;
                var source=material;
                var image=await Task.Run(()=>source.Paint(size,scale,out light));
                if(!Active)return;
                if(size!=surface.Size||scale!=dpi)continue;
                frame.Background=source.BrushFor(window,image,scale,light);
                return;
            }
        }catch(ArgumentException){}catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
        catch(NotSupportedException){}catch(COMException){}
        finally{painting=false;sampled.TrySetResult(false);}
    }
    async void Reveal(){
        if(revealing||window.IsVisible||!Active)return;
        revealing=true;
        // Arm the first frame before the asynchronous backdrop can yield.
        frame.Opacity=0;
        window.ContentRendered+=FirstFrame;
        if(!sampled.Task.IsCompleted)await Task.WhenAny(sampled.Task,Task.Delay(48));
        sampled.TrySetResult(false);
        if(!Active)return;
        window.Show();revealing=false;
        // A stalled dispatcher can deliver this timeout before ContentRendered.
        // Both paths use the same single reveal, including its motion setting.
        await Task.Delay(240);
        if(Active&&frame.Opacity==0)FirstFrame(window,EventArgs.Empty);
    }
    void FirstFrame(object sender,EventArgs e){
        window.ContentRendered-=FirstFrame;
        if(!Active||frame.Opacity!=0)return;
        var bar=owner as ShellBars;
        AnimateIn(frame,0,bar!=null&&bar.AtBottom);
        frame.Opacity=1;
    }
    internal void Preview(IntPtr w){
        Desktop.Rect r;
        var size=new Drawing.Size((int)(165*dpi),(int)(52*dpi));
        if(w!=IntPtr.Zero&&Desktop.GetWindowRect(w,out r)){
            var rect=Drawing.Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
            if(ValidSize(rect))size=rect.Size;
        }
        View(Destination(size.Width,size.Height));
        ShowPlaceholder(w,size);
        Reveal();
    }
    void ShowPlaceholder(IntPtr w,Drawing.Size size){
        art.Source=w!=IntPtr.Zero&&stored!=null&&storedKey==Key(w,size)?stored:null;
        if(art.Source!=null)frame.Child=grid;
        else frame.Child=new TextBlock{Text="正在读取托盘图标…",HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
    }
    internal void Retry(Action retry){
        View(Destination((int)(165*dpi),(int)(52*dpi)));
        frame.Child=QuickControls.ActionButton("重新读取托盘图标",retry);Reveal();
    }
    internal void UpdateBounds(IntPtr native,Drawing.Rectangle rect){
        if(tray!=native||rect==bounds||!Active||!ValidSize(rect))return;
        bool resize=rect.Size!=bounds.Size;
        bounds=rect;layoutVersion++;pending=null;nextScan=0;
        hover.Visibility=Visibility.Hidden;
        View(rect);
        if(!resize)return;
        if(!first)lastComplete=age.ElapsedMilliseconds;
        last=null;first=true;
        ShowPlaceholder(native,rect.Size);
    }
    internal void Start(IntPtr native,Drawing.Rectangle rect){
        tray=native;age.Restart();lastComplete=0;UpdateBounds(native,rect);timer.Start();Tick();
    }
    internal void UseNative(){
        // A cached bitmap is only a preview. If Explorer cannot be sampled,
        // remove our mask and overlay together so its real icons remain usable.
        ReleaseNative();
        if(!Active)return;
        closing=true;timer.Stop();
        if(window!=null)window.Close();
    }
    internal void Retract(){
        if(disposed||closing)return;
        closing=true;timer.Stop();StopReader();
        if(window!=null){if(window.IsVisible)Frost.Retract(window);else window.Close();}
    }
    internal IntPtr DetachNative(){
        StopReader();
        var native=tray;tray=IntPtr.Zero;return native;
    }
    internal void ReleaseNative(){
        var native=DetachNative();Restore(native);ShellBars.UnmaskTray(native);
    }
    internal void FinishClosing(){
        if(closing&&!disposed&&window!=null)window.Close();
    }
    public void Dispose(){ReleaseNative();Retract();}
    sealed class Frame {
        internal string Identity;
        internal List<Drawing.Rectangle> Boxes;
        internal BitmapSource Image;
        internal int[] Heights;
        internal bool Agrees(Frame other){
            // Dynamic tooltips (e.g. transfer speed) can change between reads.
            // Stable geometry and icon heights determine paint readiness.
            if(other==null||!Boxes.SequenceEqual(other.Boxes))return false;
            int same=0;for(int i=0;i<Heights.Length;i++)if(Math.Abs(Heights[i]-other.Heights[i])<=2)same++;
            return same*10>=Heights.Length*9;
        }
    }
    static bool Matches(IntPtr tray,Drawing.Rectangle bounds){
        Desktop.Rect at;
        return Desktop.IsWindowVisible(tray)&&Desktop.GetWindowRect(tray,out at)&&at.Left==bounds.Left&&
            at.Top==bounds.Top&&at.Right==bounds.Right&&at.Bottom==bounds.Bottom;
    }
    static Frame Read(IntPtr tray,Drawing.Rectangle bounds,Frame reusable){
        if(!ValidSize(bounds)||!Matches(tray,bounds))return null;
        bool classic=ShellBars.IsClassicTray(tray);
        var boxes=new List<Drawing.Rectangle>();
        var identity=new System.Text.StringBuilder().Append(bounds.Size);
        var request=new CacheRequest();request.Add(AutomationElement.NameProperty);request.Add(AutomationElement.BoundingRectangleProperty);request.Add(AutomationElement.ControlTypeProperty);
        using(request.Activate()){
            var nodes=AutomationElement.FromHandle(tray).FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,classic?ControlType.Button:ControlType.Image));
            foreach(AutomationElement node in nodes){
                bool button=classic&&node.Cached.ControlType==ControlType.Button;

                identity.Append("|icon:").Append(node.Cached.Name);
                var b=node.Cached.BoundingRectangle;
                if(b.IsEmpty || b.Width<=0)continue;
                var r=Drawing.Rectangle.FromLTRB((int)Math.Floor(b.Left)-bounds.Left-1,(int)Math.Floor(b.Top)-bounds.Top-1,(int)Math.Ceiling(b.Right)-bounds.Left+1,(int)Math.Ceiling(b.Bottom)-bounds.Top+1);
                if(button){
                    // Classic toolbar accessibility exposes whole button cells.
                    int side=Math.Min(Math.Min(r.Width,r.Height),Math.Max(8,(int)Math.Round(20*Desktop.WindowDpi(tray)/96.0)));
                    r=new Drawing.Rectangle(r.X+(r.Width-side)/2,r.Y+(r.Height-side)/2,side,side);
                }
                // Accessibility rectangles may include a border pixel outside
                // the flyout, or an item Explorer has already scrolled away.
                var full=r.Size;
                r=Drawing.Rectangle.Intersect(r,new Drawing.Rectangle(Drawing.Point.Empty,bounds.Size));
                if(r.Width<2||r.Height<2)continue;
                if(full.Width-r.Width>2||full.Height-r.Height>2)return null;
                boxes.Add(r);
            }
        }
        var key=identity.ToString();
        if(reusable!=null && classic && reusable.Identity==key && System.Linq.Enumerable.SequenceEqual(reusable.Boxes,boxes))return reusable;
        if(boxes.Count==0)return null;
        int w=bounds.Width,h=bounds.Height;
        byte[] raw;
        using(var bitmap=new Drawing.Bitmap(w,h,Imaging.PixelFormat.Format32bppRgb)){
            using(var g=Drawing.Graphics.FromImage(bitmap)){
                var dc=g.GetHdc();try{if(!Desktop.PrintWindow(tray,dc,2))return null;}finally{g.ReleaseHdc(dc);}
            }
            raw=Rgb32.Read(bitmap);
        }
        var pixels=new byte[raw.Length];
        var heights=new int[boxes.Count];int shallow=0;
        for(int i=0;i<boxes.Count;i++){
            var r=boxes[i];int minY=r.Bottom,maxY=r.Top-1;int bg=(r.Top*w+r.Left)*4;
            for(int y=r.Top;y<r.Bottom;y++)for(int x=r.Left;x<r.Right;x++){
                int k=(y*w+x)*4;
                int delta=Math.Max(Math.Abs(raw[k]-raw[bg]),Math.Max(Math.Abs(raw[k+1]-raw[bg+1]),Math.Abs(raw[k+2]-raw[bg+2])));
                if(delta<=7)continue;
                int alpha=Math.Min(255,(delta-7)*16);if(alpha>=80){minY=Math.Min(minY,y);maxY=Math.Max(maxY,y);}
                for(int c=0;c<3;c++)pixels[k+c]=(byte)(raw[k+c]*alpha/255);
                pixels[k+3]=(byte)alpha;
            }
            if(maxY<minY)return null;
            heights[i]=maxY-minY+1;
            if(heights[i]*2<r.Height)shallow++;
        }
        if(shallow*2>=boxes.Count||!Matches(tray,bounds))return null;
        var image=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,w*4);image.Freeze();
        return new Frame{Identity=key,Boxes=boxes,Image=image,Heights=heights};
    }
    async void Tick(){
        if(closing||disposed)return;
        if(!Desktop.IsWindowVisible(tray)){ReleaseNative();Retract();return;}
        // This deadline also runs when UI Automation or PrintWindow is
        // blocked, or when the shared capture worker is still occupied.
        if(age.ElapsedMilliseconds-lastComplete>=(first?950:3000)){
            RunLog.Event("tray.capture.fallback",first?"first":"refresh");UseNative();return;
        }
        var p=System.Windows.Forms.Cursor.Position;p.Offset(-bounds.X,-bounds.Y);
        if(last!=null){
            var r=last.Boxes.Find(box=>Drawing.Rectangle.Inflate(box,box.Height/3,box.Height/3).Contains(p));
            hover.Visibility=r.IsEmpty?Visibility.Hidden:Visibility.Visible;
            if(!r.IsEmpty){
                r.Inflate(r.Height/3,r.Height/3);
                hover.Width=r.Width/dpi;hover.Height=r.Height/dpi;Canvas.SetTop(hover,r.Top/dpi);Canvas.SetLeft(hover,r.Left/dpi);
            }
        }
        if(busy||age.ElapsedMilliseconds<nextScan)return;
        bool local=reader==null&&captureSlot.Wait(0);
        if(!local&&reader==null){
            // Give an in-flight capture from a recent dismissal time to finish.
            // A stuck UIA/PrintWindow call must not disable every future open.
            if(age.ElapsedMilliseconds<120||ShellBars.TrayHandle()!=tray||!readerSlot.Wait(0))return;
            reader=new CaptureReader();
            RunLog.Event("tray.capture.isolated");
        }
        busy=true;
        try{
            var reusable=first&&cachedTray==tray?cache:null;
            var captureBounds=bounds;var native=tray;int ticket=layoutVersion;
            var isolated=reader;
            var candidate=await Task.Run(()=>local?Read(native,captureBounds,reusable):isolated.Capture(native,captureBounds));
            if(closing||disposed||native!=tray||ticket!=layoutVersion)return;
            if(candidate!=null&&!Matches(native,captureBounds))candidate=null;
            if(candidate!=null && (candidate==reusable||candidate.Agrees(pending))){
                last=candidate;lastComplete=age.ElapsedMilliseconds;Remember(tray,candidate);frame.Child=grid;art.Source=candidate.Image;
                if(first){Reveal();Desktop.SetWindowLong(Handle,-20,Desktop.GetWindowLong(Handle,-20)|0x20);}
                first=false;
            }
            pending=candidate;
            nextScan=age.ElapsedMilliseconds+(first||candidate!=null&&last!=candidate?32:680);
        }catch(Exception error){
            if(Active&&!local){RunLog.Error("tray.capture.worker",error);UseNative();}
            nextScan=age.ElapsedMilliseconds+120;
        }finally{busy=false;if(local)captureSlot.Release();}
    }
}
