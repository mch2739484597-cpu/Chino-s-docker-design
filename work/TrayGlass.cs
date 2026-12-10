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
internal sealed class TrayGlass : IDisposable {
    const int Layered=0x80000;
    const string Mark="LumaDock.TrayGlassLayer";
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr w,IntPtr dc,uint flags);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr w,int index,int style);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr w,uint key,byte alpha,uint flags);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr w,out uint key,out byte alpha,out uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool SetProp(IntPtr w,string name,IntPtr value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr w,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr w,string name);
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
    readonly double dpi;
    bool disposed,closing,busy,first=true;
    int nextScan;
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
    static bool ValidSize(Drawing.Rectangle b){return b.Width>0&&b.Height>0&&b.Width<=4096&&b.Height<=4096&&(long)b.Width*b.Height<=4194304;}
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
    internal bool Preparing{get{return first&&!disposed&&!closing;}}
    internal static void Restore(IntPtr w){
        if(w==IntPtr.Zero)return;
        var kind=RemoveProp(w,Mark).ToInt32();
        if(kind==1)SetWindowLong(w,-20,Desktop.GetWindowLong(w,-20)&~Layered);
        if(kind==2){
            uint key=(uint)RemoveProp(w,Mark+"Key").ToInt64(),flags=(uint)RemoveProp(w,Mark+"Flags").ToInt64();
            byte alpha=(byte)RemoveProp(w,Mark+"Alpha").ToInt32();
            SetLayeredWindowAttributes(w,key,alpha,flags);
        }
    }
    internal static bool Suppress(IntPtr w){
        if(w==IntPtr.Zero)return false;
        if(GetProp(w,Mark)!=IntPtr.Zero)return SetLayeredWindowAttributes(w,0,1,2);
        int style=Desktop.GetWindowLong(w,-20);bool added=(style&Layered)==0;
        if(!added){
            uint key,flags;byte alpha;
            if(!GetLayeredWindowAttributes(w,out key,out alpha,out flags))return false;
            SetProp(w,Mark+"Key",new IntPtr(key));SetProp(w,Mark+"Flags",new IntPtr(flags));SetProp(w,Mark+"Alpha",new IntPtr(alpha));
        }
        if(!SetProp(w,Mark,new IntPtr(added?1:2)))return false;
        if(added)SetWindowLong(w,-20,style|Layered);
        if(SetLayeredWindowAttributes(w,0,1,2))return true;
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
        zoom.AnimateAtDisplayRate(ScaleTransform.ScaleXProperty,new DoubleAnimation(1-.025*offset,1,duration){EasingFunction=ease});
        zoom.AnimateAtDisplayRate(ScaleTransform.ScaleYProperty,new DoubleAnimation(1-.025*offset,1,duration){EasingFunction=ease});
        shift.AnimateAtDisplayRate(TranslateTransform.YProperty,new DoubleAnimation((fromBottom?8:-8)*offset,0,duration){EasingFunction=ease});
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
    void View(Drawing.Rectangle rect){
        if(window==null){
            window=new Window{Title="Chino Docker design 托盘",Owner=HostWindow,ShowActivated=false,ShowInTaskbar=false,Topmost=true,
                ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent};
            window.Closed+=(s,e)=>{disposed=true;timer.Stop();};
        }
        window.Width=rect.Width/dpi;window.Height=rect.Height/dpi;window.Left=rect.X/dpi;window.Top=rect.Y/dpi;
        if(frame!=null)return;
        frame=new Border{CornerRadius=new CornerRadius(23),Background=new SolidColorBrush(Color.FromArgb(238,tint.R,tint.G,tint.B))};
        PrepareMaterial(rect);
        cells.Children.Add(hover);
        frame.Child=grid=new Grid{Children={cells,art}};window.Content=new Grid{Children={frame}};
        var h=new WindowInteropHelper(window).EnsureHandle();
        SetWindowLong(h,-20,Desktop.GetWindowLong(h,-20)|0x08000080);
        HwndSource.FromHwnd(h).AddHook(ShellBars.NoActivateOnClick);
    }
    async void PrepareMaterial(Drawing.Rectangle rect){
        try{
            var material=await PanelGlass.TraySurface(window,rect,tint,PanelAppearance.Read(GlassPanel.Tray));
            if(Active&&material!=null)frame.Background=material;
        }catch(ArgumentException){}catch(System.ComponentModel.Win32Exception){}
    }
    void Reveal(){
        if(window.IsVisible)return;
        // Start the motion when WPF has painted the new HWND. Creating the
        // glass surface on a cold open can take longer than the animation.
        frame.Opacity=0;
        window.ContentRendered+=(s,e)=>{
            if(!Active)return;
            var bar=owner as ShellBars;
            AnimateIn(frame,0,bar!=null&&bar.AtBottom);frame.Opacity=1;
        };
        window.Show();
    }
    internal void Preview(IntPtr w){
        Desktop.Rect r;
        var size=new Drawing.Size((int)(165*dpi),(int)(52*dpi));
        if(w!=IntPtr.Zero&&Desktop.GetWindowRect(w,out r)){
            var rect=Drawing.Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
            if(ValidSize(rect))size=rect.Size;
        }
        View(Destination(size.Width,size.Height));
        if(w!=IntPtr.Zero&&stored!=null&&storedKey==Key(w,size))art.Source=stored;
        else frame.Child=new TextBlock{Text="正在读取托盘图标…",HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        Reveal();
    }
    internal void Retry(Action retry){
        if(frame==null)View(Destination((int)(165*dpi),(int)(52*dpi)));
        frame.Child=QuickControls.ActionButton("重新读取托盘图标",retry);Reveal();
    }
    internal void OfferCaptureRetry(Action retry){
        if(art.Source==null)Retry(retry);
    }
    internal void UpdateClassicBounds(IntPtr native,Drawing.Rectangle rect){
        if(tray!=native||rect==bounds||!Active)return;
        bounds=rect;pending=null;last=null;nextScan=0;
        if(frame!=null)View(rect);
    }
    internal void Start(IntPtr native,Drawing.Rectangle rect){
        tray=native;bounds=rect;View(rect);age.Restart();timer.Start();Tick();
    }
    internal void Retract(){
        if(disposed||closing)return;
        closing=true;timer.Stop();
        if(window!=null){if(window.IsVisible)Frost.Retract(window);else window.Close();}
    }
    internal IntPtr DetachNative(){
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
            if(other==null||other.Identity!=Identity||!Boxes.SequenceEqual(other.Boxes))return false;
            int same=0;for(int i=0;i<Heights.Length;i++)if(Math.Abs(Heights[i]-other.Heights[i])<=2)same++;
            return same*10>=Heights.Length*9;
        }
    }
    static Frame Read(IntPtr tray,Drawing.Rectangle bounds,Frame reusable){
        Desktop.Rect at;if(!ValidSize(bounds)||!Desktop.GetWindowRect(tray,out at)||at.Left!=bounds.Left||at.Top!=bounds.Top)return null;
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
                r=Drawing.Rectangle.Intersect(r,new Drawing.Rectangle(Drawing.Point.Empty,bounds.Size));
                if(r.Width<2||r.Height<2)continue;
                boxes.Add(r);
            }
        }
        var key=identity.ToString();
        if(reusable!=null && classic && reusable.Identity==key && System.Linq.Enumerable.SequenceEqual(reusable.Boxes,boxes))return reusable;
        if(boxes.Count==0)return null;
        int w=bounds.Width,h=bounds.Height;
        var raw=new byte[w*h*4];var pixels=new byte[raw.Length];
        using(var bitmap=new Drawing.Bitmap(w,h,Imaging.PixelFormat.Format32bppRgb)){
            using(var g=Drawing.Graphics.FromImage(bitmap)){
                var dc=g.GetHdc();try{if(!PrintWindow(tray,dc,2))return null;}finally{g.ReleaseHdc(dc);}
            }
            var bits=bitmap.LockBits(new Drawing.Rectangle(0,0,w,h),Imaging.ImageLockMode.ReadOnly,Imaging.PixelFormat.Format32bppRgb);
            try{Marshal.Copy(bits.Scan0,raw,0,raw.Length);}finally{bitmap.UnlockBits(bits);}
        }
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
        if(shallow*2>=boxes.Count||!Desktop.GetWindowRect(tray,out at)||at.Left!=bounds.Left||at.Top!=bounds.Top)return null;
        var image=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,w*4);image.Freeze();
        return new Frame{Identity=key,Boxes=boxes,Image=image,Heights=heights};
    }
    async void Tick(){
        if(closing||disposed)return;
        if(!Desktop.IsWindowVisible(tray)){ReleaseNative();Retract();return;}
        var p=System.Windows.Forms.Cursor.Position;p.Offset(-bounds.X,-bounds.Y);
        if(last!=null){
            var r=last.Boxes.Find(box=>Drawing.Rectangle.Inflate(box,box.Height/3,box.Height/3).Contains(p));
            hover.Visibility=r.IsEmpty?Visibility.Hidden:Visibility.Visible;
            if(!r.IsEmpty){
                r.Inflate(r.Height/3,r.Height/3);
                hover.Width=r.Width/dpi;hover.Height=r.Height/dpi;Canvas.SetTop(hover,r.Top/dpi);Canvas.SetLeft(hover,r.Left/dpi);
            }
        }
        if(busy||age.ElapsedMilliseconds<nextScan||!captureSlot.Wait(0))return;
        busy=true;
        try{
            var reusable=first&&cachedTray==tray?cache:null;
            var captureBounds=bounds;
            var candidate=await Task.Run(()=>Read(tray,captureBounds,reusable));
            if(closing||disposed||bounds!=captureBounds)return;
            if(candidate!=null && (candidate==reusable||candidate.Agrees(pending))){
                last=candidate;Remember(tray,candidate);View(bounds);frame.Child=grid;art.Source=candidate.Image;
                if(first){Reveal();SetWindowLong(Handle,-20,Desktop.GetWindowLong(Handle,-20)|0x20);}
                first=false;
            }
            pending=candidate;
            nextScan=(int)age.ElapsedMilliseconds+(first||candidate!=null&&last!=candidate?32:680);
        }catch(Exception){nextScan=(int)age.ElapsedMilliseconds+120;}finally{busy=false;captureSlot.Release();}
    }
}
