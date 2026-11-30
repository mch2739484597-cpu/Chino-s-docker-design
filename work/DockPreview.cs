using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Drawing=System.Drawing;

// Both surfaces belong to the Dock. Hovering never changes the source window's state.
internal sealed class DockPreview {
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h,int index,int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,uint flags);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int key,ref int value,int size);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int left,int top,int right,int bottom,int width,int height);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h,IntPtr region,bool redraw);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    readonly Window dock;
    readonly Func<IntPtr,WindowFrame> snapshot;
    readonly Action<IntPtr> select;
    readonly Action<IntPtr,int> closeWindow;
    readonly Stopwatch dwell=new Stopwatch(),leave=new Stopwatch();
    internal sealed class Item {
        internal readonly IntPtr Handle;
        internal readonly int ProcessId;
        internal readonly string Title;
        internal Item(IntPtr handle,int pid,string title){Handle=handle;ProcessId=pid;Title=title;}
        internal bool Exists(){
            int pid;return Desktop.GetWindowThreadProcessId(Handle,out pid)!=0&&pid==ProcessId;
        }
    }
    internal static readonly Item[] NoItems=new Item[0];
    Item[] items=NoItems;
    Item hoveredItem,peekItem;
    IntPtr front;
    FrameworkElement blocked;
    int page;
    Window card,peek;
    FrameworkElement slot;
    ImageSource icon;
    readonly List<WindowPreview> thumbnails=new List<WindowPreview>();
    readonly Dictionary<IntPtr,TextBlock> titles=new Dictionary<IntPtr,TextBlock>();
    WindowPreview large;
    internal bool Open {get{return card!=null;}}
    internal bool HasCapture {get{return card!=null&&card.IsMouseCaptureWithin;}}
    internal bool Owns(IntPtr h){return card!=null&&new WindowInteropHelper(card).Handle==h;}
    internal DockPreview(Window dock,Func<IntPtr,WindowFrame> snapshot,Action<IntPtr> select,Action<IntPtr,int> closeWindow){
        this.dock=dock;this.snapshot=snapshot;this.select=select;this.closeWindow=closeWindow;
    }
    internal void Refresh(FrameworkElement tile,Item[] next){
        if(slot!=tile||items==next)return;
        bool regroup=items.Length!=next.Length || items.Where((m,i)=>m.Handle!=next[i].Handle||m.ProcessId!=next[i].ProcessId).Any();
        items=next;
        if(card==null)return;
        if(regroup){if(items.Length==0)Dismiss();else LayoutCard();return;}
        foreach(var item in items){
            TextBlock label;
            if(titles.TryGetValue(item.Handle,out label)&&label.Text!=item.Title)label.Text=item.Title;
        }
    }
    internal void ShowGroup(FrameworkElement tile,Item[] next,ImageSource image){
        Clear();blocked=null;slot=tile;items=next;icon=image;ShowCard();
    }
    internal void Tick(FrameworkElement tile,Item[] next,ImageSource image){
        if(card!=null&&(!slot.IsLoaded||GetAsyncKeyState(0x1b)<0||Desktop.GetForegroundWindow()!=front)){Dismiss();return;}
        if(card!=null&&card.IsMouseOver){
            leave.Reset();
            if(hoveredItem!=peekItem){EndPeek();peekItem=hoveredItem;if(peekItem!=null&&peekItem.Exists()&&WindowFrame.Allowed(peekItem.Handle))ShowPeek(peekItem.Handle);}
            return;
        }
        EndPeek();
        if(tile!=blocked)blocked=null;
        if(tile!=null&&tile!=blocked&&next.Length>0){
            if(tile!=slot){
                Clear();slot=tile;items=next;dwell.Restart();
            }
            icon=image;leave.Reset();
            if(card==null&&dwell.ElapsedMilliseconds>=1500)ShowCard();
        }else if(card!=null){
            if(!leave.IsRunning)leave.Restart();
            if(leave.ElapsedMilliseconds>=300)Clear();
        }else Clear();
    }
    internal void Dismiss(){blocked=slot;Clear();}
    void ReleaseThumbnails(){
        EndPeek();hoveredItem=null;
        foreach(var thumbnail in thumbnails)thumbnail.Dispose();
        thumbnails.Clear();titles.Clear();
    }
    void Clear(){
        ReleaseThumbnails();
        if(card!=null){var w=card;card=null;w.Close();}
        items=NoItems;page=0;dwell.Reset();leave.Reset();slot=null;icon=null;
    }
    void EndPeek(){
        peekItem=null;
        if(large!=null){large.Dispose();large=null;}
        if(peek!=null){peek.Close();peek=null;}
    }
    static Window Host(string title,bool transparentInput){
        var w=new Window{Title=title,ShowActivated=false,ShowInTaskbar=false,Topmost=true,
            ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,Focusable=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Background=new SolidColorBrush(Color.FromRgb(34,38,49))};
        w.SourceInitialized+=(s,e)=>{
            var h=new WindowInteropHelper(w).Handle;
            int flags=Desktop.GetWindowLong(h,-20)|0x08000080;
            if(transparentInput)flags|=0x80020;
            SetWindowLong(h,-20,flags);
            if(transparentInput)SetLayeredWindowAttributes(h,0,255,2);
            int corners=1;DwmSetWindowAttribute(h,33,ref corners,4);
            if(!transparentInput){
                int noBorder=unchecked((int)0xfffffffe);DwmSetWindowAttribute(h,34,ref noBorder,4);
                ClipCard(w);
                w.SizeChanged+=(sender,args)=>ClipCard(w);w.DpiChanged+=(sender,args)=>w.Dispatcher.BeginInvoke(new Action(()=>ClipCard(w)));
            }
            HwndSource.FromHwnd(h).AddHook(ShellBars.NoActivateOnClick);
        };
        return w;
    }
    static void ClipCard(Window w){
        var hwnd=new WindowInteropHelper(w).Handle;if(hwnd==IntPtr.Zero)return;
        var dpi=VisualTreeHelper.GetDpi(w);
        int width=(int)Math.Round(w.Width*dpi.DpiScaleX),height=(int)Math.Round(w.Height*dpi.DpiScaleY);
        int rx=(int)Math.Round(2*PanelGlass.CardRadius*dpi.DpiScaleX),ry=(int)Math.Round(2*PanelGlass.CardRadius*dpi.DpiScaleY);
        var region=CreateRoundRectRgn(0,0,width+1,height+1,rx,ry);
        if(region!=IntPtr.Zero&&SetWindowRgn(hwnd,region,true)==0)DeleteObject(region);
    }
    void ShowCard(){
        front=Desktop.GetForegroundWindow();
        card=Host("Chino Docker design 窗口缩略图",false);
        LayoutCard();
    }
    void LayoutCard(){
        ReleaseThumbnails();
        var dpi=VisualTreeHelper.GetDpi(dock);
        var anchor=slot.PointToScreen(new Point(slot.ActualWidth/2,0));
        var screen=System.Windows.Forms.Screen.FromPoint(new Drawing.Point((int)anchor.X,(int)anchor.Y)).Bounds;
        double available=screen.Width/dpi.DpiScaleX-12;
        bool paging=items.Length>Math.Max(1,(int)(available/160));
        double controls=paging?60:0;
        int perPage=Math.Max(1,(int)((available-controls)/160));
        page=Math.Min(page,(items.Length-1)/perPage);
        var shown=items.Skip(page*perPage).Take(perPage).ToArray();
        double width=Math.Min(252,(available-controls)/Math.Min(perPage,items.Length));
        int columns=Math.Min(perPage,items.Length);
        card.Width=width*columns+controls;card.Height=166;
        card.Left=Math.Max(screen.Left/dpi.DpiScaleX+4,Math.Min(screen.Right/dpi.DpiScaleX-card.Width-4,anchor.X/dpi.DpiScaleX-card.Width/2));
        card.Top=anchor.Y/dpi.DpiScaleY-card.Height-8;
        var root=new Grid{Background=PanelGlass.Surface(card,dock,PanelGlass.DockTint,true,true,PanelGlass.CardRadius)};
        var strip=new StackPanel{Orientation=Orientation.Horizontal};root.Children.Add(strip);
        if(paging)AddPageButton(strip,-1,page>0);
        var bodies=new List<Grid>();
        foreach(var item in shown){
            var cell=new Grid{Width=width,Background=Brushes.Transparent,Cursor=Cursors.Hand};
            cell.MouseEnter+=(s,e)=>hoveredItem=item;
            cell.MouseLeave+=(s,e)=>{if(hoveredItem==item)hoveredItem=null;};
            cell.MouseLeftButtonUp+=(s,e)=>{
                bool exists=item.Exists();Dismiss();if(exists)select(item.Handle);e.Handled=true;
            };
            strip.Children.Add(cell);
            bodies.Add(AddContents(cell,item));
        }
        if(paging){
            if(shown.Length<columns)strip.Children.Add(new Border{Width=(columns-shown.Length)*width});
            AddPageButton(strip,1,(page+1)*perPage<items.Length);
        }
        card.Content=root;
        if(!card.IsVisible)card.Show();
        card.UpdateLayout();
        for(int i=0;i<shown.Length;i++){
            if(!shown[i].Exists())continue;
            var preview=Attach(card,bodies[i],shown[i].Handle,false);
            if(preview!=null)thumbnails.Add(preview);
        }
    }
    void AddPageButton(Panel strip,int direction,bool enabled){
        var button=new Button{Width=30,Content=direction<0?"‹":"›",IsEnabled=enabled,Focusable=false,
            BorderThickness=new Thickness(0),Background=Brushes.Transparent,ToolTip=direction<0?"上一页":"下一页"};
        button.Click+=(s,e)=>{page+=direction;LayoutCard();};
        strip.Children.Add(button);
    }
    Grid AddContents(Grid cell,Item item){
        var content=new Grid{Margin=new Thickness(12,6,12,10)};
        content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(28)});
        content.RowDefinitions.Add(new RowDefinition());
        var header=new DockPanel{Margin=new Thickness(1,0,2,2)};
        if(icon!=null)header.Children.Add(new Image{Source=icon,Width=17,Height=17,Margin=new Thickness(0,0,7,0)});
        var label=new TextBlock{Text=item.Title,FontSize=13,
            VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        var close=new Button{Content="×",Width=26,Height=24,FontSize=17,Padding=new Thickness(0),
            Background=Brushes.Transparent,BorderThickness=new Thickness(0),ToolTip="关闭此窗口",Focusable=false};
        close.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty,
            new System.Windows.Data.Binding("Text"){Source=label,StringFormat="关闭 {0}"});
        System.Windows.Automation.AutomationProperties.SetAutomationId(close,"close/"+item.Handle.ToInt64());
        close.Click+=(s,e)=>{e.Handled=true;EndPeek();closeWindow(item.Handle,item.ProcessId);};
        DockPanel.SetDock(close,System.Windows.Controls.Dock.Right);header.Children.Add(close);
        titles[item.Handle]=label;header.Children.Add(label);
        System.Windows.Automation.AutomationProperties.SetLabeledBy(cell,label);
        content.Children.Add(header);
        var body=new Grid{ClipToBounds=true};
        if(icon!=null)body.Children.Add(new Image{Source=icon,Width=32,Height=32});
        Grid.SetRow(body,1);content.Children.Add(body);cell.Children.Add(content);
        return body;
    }
    WindowPreview Attach(Window host,Grid body,IntPtr target,bool full){
        if(!WindowFrame.Allowed(target))return null;
        var h=new WindowInteropHelper(host).Handle;
        var live=new WindowPreview(h,target);
        if(live.Size.Width>=32&&live.Size.Height>=32){
            var dpi=VisualTreeHelper.GetDpi(host);
            var start=body.TranslatePoint(new Point(),host);
            double w=body.ActualWidth*dpi.DpiScaleX,height=body.ActualHeight*dpi.DpiScaleY;
            double fit=Math.Min(w/live.Size.Width,height/live.Size.Height);
            int tw=(int)Math.Round(fit*live.Size.Width),th=(int)Math.Round(fit*live.Size.Height);
            live.Draw(new Drawing.Rectangle((int)Math.Round(start.X*dpi.DpiScaleX+(w-tw)/2),
                (int)Math.Round(start.Y*dpi.DpiScaleY+(height-th)/2),tw,th),null);
        }else{
            var cached=snapshot(target);
            if(cached!=null)body.Children.Add(new Image{Source=cached.Preview(),Stretch=Stretch.Uniform});
            else if(full){live.Dispose();return null;}
        }
        return live;
    }
    void ShowPeek(IntPtr target){
        var cached=snapshot(target);
        var bounds=WindowFrame.DisplayBounds(target);
        if(Desktop.IsIconic(target)&&cached!=null&&Math.Abs(bounds.Left-cached.Bounds.Left)<=16&&
            Math.Abs(bounds.Top-cached.Bounds.Top)<=16&&Math.Abs(bounds.Right-cached.Bounds.Right)<=16&&
            Math.Abs(bounds.Bottom-cached.Bounds.Bottom)<=16)bounds=cached.Bounds;
        if(bounds.Width<20||bounds.Height<20)return;
        var dpi=VisualTreeHelper.GetDpi(dock);
        peek=Host("Chino Docker design 窗口速览",true);peek.Left=bounds.Left/dpi.DpiScaleX;peek.Top=bounds.Top/dpi.DpiScaleY;
        peek.Width=bounds.Width/dpi.DpiScaleX;peek.Height=bounds.Height/dpi.DpiScaleY;
        var body=new Grid();peek.Content=body;
        // Keep the Dock and its card above the full-size preview.
        var h=new WindowInteropHelper(peek).EnsureHandle();
        var before=new WindowInteropHelper(dock).Handle;
        SetWindowPos(h,before,bounds.X,bounds.Y,bounds.Width,bounds.Height,0x10);
        peek.Show();SetWindowPos(h,before,bounds.X,bounds.Y,bounds.Width,bounds.Height,0x10);
        peek.UpdateLayout();large=Attach(peek,body,target,true);
        if(large==null&&body.Children.Count==0)EndPeek();
    }
}
