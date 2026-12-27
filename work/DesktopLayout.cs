using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class DesktopLayout {
    [StructLayout(LayoutKind.Sequential)] struct Item { public IntPtr Name; public Point Position; }
    delegate int Plan(IntPtr buffer,int count,uint flags,Point spacing);
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]
    [DllImport("LumaGenie.dll",CallingConvention=CallingConvention.Cdecl)] static extern int LayoutDesktop(Plan plan);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr w,ref Point point);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    readonly string backup,disabled;
    Dictionary<string,Rectangle> screens;
    bool restored,initialCapture,captured;
    string signature;
    Dictionary<string,Point> beforeMenu;
    IntPtr menuList;
    readonly Timer menuTimer=new Timer {Interval=140};
    int remaining;
    readonly Timer edgeTimer=new Timer {Interval=160};
    Dictionary<string,Point> edgePositions;
    int edgePasses;
    internal void BeforeBarChange(){
        CancelBarChange();
        if(captured&&Enabled)Apply(DesktopIcons.List(),Operation.EdgeSnapshot);
    }
    internal void AfterBarChange(){
        if(!captured||!Enabled)return;
        if(edgePositions==null)Apply(DesktopIcons.List(),Operation.EdgeSnapshot);
        if(edgePositions==null)return;
        edgePasses=5;edgeTimer.Start();
    }
    void CancelBarChange(){edgeTimer.Stop();edgePositions=null;}

    enum Operation { Layout, Reconcile, Restore, Capture, MenuSnapshot, MenuApply, EdgeSnapshot, EdgeRestore, Verify }
    [DllImport("user32.dll")]static extern IntPtr SendMessageTimeout(IntPtr w,uint msg,IntPtr wp,IntPtr lp,uint flags,uint timeout,out IntPtr result);
    int nextCheck,lastCount=-1;
    bool dropped;
    internal void Dropped(){dropped=true;}
    internal bool Enabled {get{return !File.Exists(disabled);}}
    internal DesktopLayout(string folder){
        edgeTimer.Tick+=(s,e)=>{
            if(!Enabled||Control.MouseButtons!=MouseButtons.None){CancelBarChange();return;}
            Apply(DesktopIcons.List(),Operation.EdgeRestore);
            if(--edgePasses<=0){CancelBarChange();Dropped();}
        };
        menuTimer.Tick+=(s,e)=>{
            if(--remaining<=0||!Enabled||DesktopIcons.List()!=menuList){CancelMenu();return;}
            if(Control.MouseButtons==MouseButtons.None&&Apply(menuList,Operation.MenuApply))CancelMenu();
        };
        // Legacy desktop-session.bin contains unqualified list coordinates.
        // It cannot safely be interpreted after a monitor change.
        backup=Path.Combine(folder,"desktop-session-v2.bin");disabled=Path.Combine(folder,"desktop-layout.off");
    }
    internal void BeginMenu(){
        CancelMenu();
        if(!captured||!Enabled)return;
        menuList=DesktopIcons.List();
        if(menuList!=IntPtr.Zero)Apply(menuList,Operation.MenuSnapshot);
    }
    internal void MenuSelected(){
        if(beforeMenu==null)return;
        remaining=16;menuTimer.Start();
    }
    internal void CancelMenu(){menuTimer.Stop();beforeMenu=null;menuList=IntPtr.Zero;}
    internal void CaptureBeforeDock(){
        // Only the pre-appbar view is a valid baseline. A late Refresh must
        // never silently adopt a grid that Explorer has already rearranged.
        captured=false;
        DockRecovery.LayoutArmed=false;
        if(!Enabled)return;
        captured=Apply(DesktopIcons.List(),Operation.Capture);
        DockRecovery.LayoutArmed=captured;
        if(!captured)RunLog.Event("desktop.capture.skipped");
    }
    internal void Refresh(bool force=false){
        if(!captured||!Enabled||Control.MouseButtons!=MouseButtons.None)return;
        if(!force&&signature!=null&&unchecked(Environment.TickCount-nextCheck)<0)return;
        nextCheck=unchecked(Environment.TickCount+2000);
        var list=DesktopIcons.List();
        if(list==IntPtr.Zero||!Desktop.IsWindowVisible(list))return;
        Point origin=Point.Empty;
        if(!ClientToScreen(list,ref origin))return;
        string key=list+"/"+Screen.PrimaryScreen.Bounds+"/"+origin+"/"+Desktop.WindowDpi(list);
        IntPtr count;
        if(SendMessageTimeout(list,0x1004,IntPtr.Zero,IntPtr.Zero,2,30,out count)==IntPtr.Zero)return;
        if(!force&&key==signature&&!dropped&&lastCount==count.ToInt32())return;
        if(beforeMenu!=null||edgeTimer.Enabled)return;
        if(Apply(list,key==signature?Operation.Reconcile:Operation.Layout)){
            signature=key;lastCount=count.ToInt32();dropped=false;
        }
    }
    internal void StopTracking(){
        CancelMenu();
        CancelBarChange();signature=null;
    }
    internal void Suspend(bool exiting=false){
        StopTracking();
        if(!captured)return;
        captured=false;
        // On shutdown the recovery process verifies after Explorer has
        // restored its work area. A successful COM call alone is insufficient.
        if(Enabled&&File.Exists(backup)&&Apply(DesktopIcons.List(),Operation.Restore)&&
           !exiting&&Apply(DesktopIcons.List(),Operation.Verify)){
            DockRecovery.LayoutArmed=false;
            File.Delete(backup);
        }
    }
    internal static void RestoreSession(string folder){
        if(!DockRecovery.LayoutArmed)return;
        var layout=new DesktopLayout(folder);
        if(!layout.Enabled||!File.Exists(layout.backup))return;
        var clock=System.Diagnostics.Stopwatch.StartNew();
        if(Settle(()=>layout.Apply(DesktopIcons.List(),Operation.Verify),
                  ()=>layout.Apply(DesktopIcons.List(),Operation.Restore),System.Threading.Thread.Sleep,()=>clock.ElapsedMilliseconds)){
            File.Delete(layout.backup);
            RunLog.Event("desktop.restore.verified");
        }else RunLog.Event("desktop.restore.pending");
    }
    // Explorer may apply a second work-area change well after two early reads
    // agree. Keep the final two reads for verification, even after a late repair.
    static bool Settle(Func<bool> verify,Action restore,Action<int> wait,Func<long> elapsed){
        int matches=0;
        // Include time spent in COM in the budget. The next process waits up
        // to five seconds for the recovery helper's shell lease.
        foreach(int tick in new[]{120,360,720,1200,1800,2300,2700,3000,3300}){
            if(elapsed()>=4000)break;
            wait((int)Math.Max(80,tick-elapsed()));
            long sample=elapsed();
            if(verify()){
                if(++matches>=2&&sample>=1800)return true;
            }else{
                matches=0;
                if(tick<=2700&&elapsed()<3400)restore();
            }
        }
        return false;
    }
    internal void Toggle(){
        CancelMenu();
        Directory.CreateDirectory(Path.GetDirectoryName(backup));
        if(Enabled){
            CancelBarChange();
            if(captured&&(!Apply(DesktopIcons.List(),Operation.Restore)||!Apply(DesktopIcons.List(),Operation.Verify)))
                throw new IOException("资源管理器未能还原图标位置。");
            File.WriteAllText(disabled,"");
            DockRecovery.LayoutArmed=false;
            if(captured){captured=false;File.Delete(backup);}
        }else{File.Delete(disabled);CaptureBeforeDock();Refresh(true);}
        signature=null;
    }
    bool Apply(IntPtr list,Operation operation){
        if(list==IntPtr.Zero||!Enabled)return false;
        // Both the WPF owner and the headless recovery helper need the
        // physical list origin. Their default DPI contexts need not agree.
        IntPtr previous=IntPtr.Zero;
        var origin=Point.Empty;
        try{
            try{previous=SetThreadDpiAwarenessContext(new IntPtr(-3));}catch(EntryPointNotFoundException){}
            if(!ClientToScreen(list,ref origin))return false;
            screens=new Dictionary<string,Rectangle>(StringComparer.OrdinalIgnoreCase);
            foreach(var display in DisplaySpace.Read()){
                var rect=display.Physical;rect.Offset(-origin.X,-origin.Y);
                screens[display.Primary?"":display.DeviceName]=rect;
            }
            Point check=Point.Empty;
            if(!ClientToScreen(list,ref check)||check!=origin||!screens.ContainsKey(""))return false;
        }finally{if(previous!=IntPtr.Zero)SetThreadDpiAwarenessContext(previous);}
        var area=screens[""];
        double scale=Math.Max(96u,Desktop.WindowDpi(list))/96.0;
        restored=false;
        try{
            int hr=LayoutDesktop(delegate(IntPtr buffer,int count,uint flags,Point spacing){
                try{
                    // Enumerating the shell folder can take time while Explorer
                    // restarts. Reject a partial list or a changed coordinate origin.
                    IntPtr total;
                    if(SendMessageTimeout(list,0x1004,IntPtr.Zero,IntPtr.Zero,2,100,out total)==IntPtr.Zero||
                       total.ToInt32()!=count)return -1;
                    var check=Point.Empty;
                    IntPtr old=IntPtr.Zero;
                    try{
                        try{old=SetThreadDpiAwarenessContext(new IntPtr(-3));}catch(EntryPointNotFoundException){}
                        if(!ClientToScreen(list,ref check)||check!=origin)return -1;
                    }finally{if(old!=IntPtr.Zero)SetThreadDpiAwarenessContext(old);}
                    return Arrange(buffer,count,flags,spacing,area,scale,operation);
                }
                catch(IOException){return -1;}catch(UnauthorizedAccessException){return -1;}
                catch(InvalidDataException){return -1;}catch(FormatException){return -1;}
                catch(ArgumentException){return -1;}
            });
            return operation==Operation.Verify?hr==1&&restored:hr==0;
        }catch(ExternalException){return false;}
    }
    sealed class Grid {
        internal int Left,Top,Dx,Dy,Rows,Cols;
        internal Point At(int slot){return new Point(Left+(slot/Rows)*Dx,Top+(slot%Rows)*Dy);}
        internal bool Aligned(Point p){
            return p.X>=Left&&p.Y>=Top&&(p.X-Left)%Dx==0&&(p.Y-Top)%Dy==0;
        }
    }
    static Grid GridFor(Rectangle area,Point spacing,double scale,int count){
        int top=area.Top+(int)Math.Ceiling(43*scale),bottom=area.Bottom-(int)Math.Ceiling(70*scale);
        int cellHeight=spacing.Y,cellWidth=spacing.X;
        int margin=(int)Math.Ceiling(14*scale);
        int labelInset=Math.Max(0,(cellWidth-(int)Math.Ceiling(24*scale))/2);
        int available=area.Width-margin*2;
        int height=bottom-top;
        int dx=Math.Max(cellWidth,(int)Math.Round(96*scale));
        int dy=Math.Max(cellHeight,(int)Math.Round(88*scale));
        int rows=1+Math.Max(0,height-cellHeight)/dy;
        int cols=1+Math.Max(0,available-cellWidth)/dx;
        if((long)rows*cols<count){
            dx=cellWidth;dy=cellHeight;
            rows=Math.Max(1,height/dy);
            cols=Math.Max(1,available/dx);
        }
        if(height<cellHeight||available<cellWidth||(long)rows*cols<count)return null;
        if(rows>1)dy=Math.Max(dy,(height-cellHeight)/(rows-1));
        return new Grid{Left=area.Left+margin+labelInset,Top=top,Dx=dx,Dy=dy,Rows=rows,Cols=cols};
    }
    // A previous helper may have been stopped during logoff. Only carry its
    // snapshot forward if the live view still matches the entire Dock plan.
    // A manual move, different item set or restored Windows flags takes precedence.
    static bool InterruptedGrid(DesktopPositions previous,Dictionary<string,Point> live,
                                Dictionary<string,Rectangle> displays,Point spacing,double scale){
        if(!previous.SameItems(live.Keys))return false;
        var expected=previous.Restore(live,displays,spacing);
        if(expected==null)return false;
        var primary=displays[""];
        if(expected.Any(x=>!primary.Contains(x.Value)&&live[x.Key]!=x.Value))return false;
        var items=expected.Where(x=>primary.Contains(x.Value)).OrderBy(x=>x.Value.X).ThenBy(x=>x.Value.Y)
            .ThenBy(x=>x.Key,StringComparer.OrdinalIgnoreCase).ToArray();
        var grid=GridFor(primary,spacing,scale,items.Length);
        return items.Length>0&&grid!=null&&items.Select((x,i)=>live[x.Key]==grid.At(i)).All(match=>match);
    }
    int Arrange(IntPtr buffer,int count,uint flags,Point spacing,Rectangle area,double scale,Operation operation){
        if(operation==Operation.Verify)restored=false;
        if(count==0||!Enabled||(operation!=Operation.Capture&&!File.Exists(backup)))return -1;
        bool menu=operation==Operation.MenuApply;
        var items=new List<Tuple<IntPtr,string,Point>>();
        int size=Marshal.SizeOf(typeof(Item));
        for(int i=0;i<count;i++){
            var address=IntPtr.Add(buffer,i*size);
            var item=(Item)Marshal.PtrToStructure(address,typeof(Item));
            items.Add(Tuple.Create(address,Marshal.PtrToStringUni(item.Name),item.Position));
        }
        if(operation==Operation.Capture){
            // At logon, valid shell IDs can appear before their positions,
            // e.g. several items still occupying a single placeholder point.
            if(spacing.X<=0||spacing.Y<=0||items.Select(i=>i.Item3).Distinct().Count()!=count)return -1;
            var panels=screens??new Dictionary<string,Rectangle>{{"",area}};
            var snapshot=new DesktopPositions(flags);
            foreach(var item in items){
                if(String.IsNullOrEmpty(item.Item2)||!snapshot.Remember(item.Item2,item.Item3,panels,spacing,false))return -1;
            }
            initialCapture=true;
            if((flags&5)==0&&File.Exists(backup)){
                try{
                    var pending=new DesktopPositions(backup,flags);
                    var live=items.ToDictionary(x=>x.Item2,x=>x.Item3,StringComparer.OrdinalIgnoreCase);
                    if(InterruptedGrid(pending,live,panels,spacing,scale)){
                        initialCapture=false;
                        RunLog.Event("desktop.capture.resumed");
                        return 0;
                    }
                }catch(InvalidDataException){}catch(EndOfStreamException){}catch(FormatException){}
            }
            snapshot.Save(backup);
            return (int)(flags&5u);
        }
        if(operation==Operation.EdgeSnapshot){
            edgePositions=items.Where(x=>area.Contains(x.Item3)).ToDictionary(x=>x.Item2,
                x=>new Point(x.Item3.X-area.Left,x.Item3.Y-area.Top),StringComparer.OrdinalIgnoreCase);
            return -1;
        }
        if(operation==Operation.EdgeRestore){
            if(edgePositions==null)return -1;
            foreach(var item in items){
                Point point;if(!edgePositions.TryGetValue(item.Item2,out point))continue;
                Marshal.WriteInt32(item.Item1,IntPtr.Size,area.Left+point.X);
                Marshal.WriteInt32(item.Item1,IntPtr.Size+4,area.Top+point.Y);
            }
            return (int)(flags&5u);
        }
        if(operation==Operation.MenuSnapshot){
            beforeMenu=items.ToDictionary(x=>x.Item2,x=>x.Item3,StringComparer.OrdinalIgnoreCase);
            return -1; // Inspection only. Leave Explorer's view untouched.
        }
        if(menu){
            if(beforeMenu==null)return -1;
            bool moved=items.Any(x=>{Point p;return beforeMenu.TryGetValue(x.Item2,out p)&&p!=x.Item3;});
            if((flags&5u)==0&&!moved)return -1;
        }
        if(spacing.X<=0||spacing.Y<=0)return -1;
        var displays=screens??new Dictionary<string,Rectangle>{{"",area}};
        var original=new DesktopPositions(backup,flags);
        if(operation==Operation.Restore||operation==Operation.Verify){
            if(!File.Exists(backup))return -1;
            var targets=original.Restore(items.ToDictionary(i=>i.Item2,i=>i.Item3,StringComparer.OrdinalIgnoreCase),displays,spacing);
            // The Windows options must be returned even when a disconnected
            // screen has left too little room for the complete position plan.
            if(targets==null)return operation==Operation.Restore?(int)original.Flags:-1;
            if(operation==Operation.Verify){
                restored=(flags&5u)==original.Flags&&items.All(i=>i.Item3==targets[i.Item2]);
                return -1;
            }
            foreach(var item in items){
                var p=targets[item.Item2];
                Marshal.WriteInt32(item.Item1,IntPtr.Size,p.X);
                Marshal.WriteInt32(item.Item1,IntPtr.Size+4,p.Y);
            }
            return (int)original.Flags;
        }
        var newcomers=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool existing=File.Exists(backup);
        if(operation==Operation.Layout&&initialCapture){
            initialCapture=false;
            if(items.All(i=>area.Contains(i.Item3))&&original.AllMovedToPrimary(items.Select(i=>i.Item2))){
                original=new DesktopPositions(original.Flags);
                existing=false;
            }
        }
        foreach(var item in items){
            if(original.Remember(item.Item2,item.Item3,displays,spacing,existing))newcomers.Add(item.Item2);
        }
        if(newcomers.Count>0)original.Save(backup);
        if(!existing&&newcomers.Count==0)return -1;
        items.RemoveAll(x=>!area.Contains(x.Item3));
        if(items.Count==0)return -1;
        var grid=GridFor(area,spacing,scale,items.Count);
        if(grid==null)return -1;
        int index=0;
        Func<Tuple<IntPtr,string,Point>,Point> order=x=>menu?x.Item3:original.ForOrder(x.Item2,x.Item3,area);
        bool reconcile=operation==Operation.Reconcile;
        bool snap=reconcile||menu&&(flags&5u)==4u;
        var used=new HashSet<int>();
        // Reserve exact existing cells first, so an installer or an off-grid drop cannot displace its neighbours.
        foreach(var item in items.OrderBy(x=>reconcile&&!grid.Aligned(x.Item3)?1:0).ThenBy(x=>reconcile&&newcomers.Contains(x.Item2)?1:0).ThenBy(x=>order(x).X).ThenBy(x=>order(x).Y).ThenBy(x=>x.Item2,StringComparer.OrdinalIgnoreCase)){
            Point pos;
            if(snap){
                // Snap to the nearest available Dock cell, preserving gaps in a hand-arranged desktop.
                Point start=item.Item3;if(menu&&!beforeMenu.TryGetValue(item.Item2,out start))start=item.Item3;
                int col=(start.X-grid.Left)/grid.Dx,row=(start.Y-grid.Top)/grid.Dy;
                int direct=col*grid.Rows+row;
                int slot=grid.Aligned(start)&&col<grid.Cols&&row<grid.Rows&&!used.Contains(direct)?direct:Enumerable.Range(0,grid.Rows*grid.Cols).Where(n=>!used.Contains(n)).OrderBy(n=>{
                    var cell=grid.At(n);
                    double x=cell.X-start.X,y=cell.Y-start.Y;
                    return x*x+y*y;
                }).First();
                used.Add(slot);pos=grid.At(slot);
            }else pos=grid.At(index);
            Marshal.WriteInt32(item.Item1,IntPtr.Size,pos.X);Marshal.WriteInt32(item.Item1,IntPtr.Size+4,pos.Y);
            index++;
        }
        return 0;
    }
}
