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
    readonly string backup,disabled;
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
        if(Enabled)Apply(DesktopIcons.List(),Operation.EdgeSnapshot);
    }
    internal void AfterBarChange(){
        if(!Enabled)return;
        if(edgePositions==null)Apply(DesktopIcons.List(),Operation.EdgeSnapshot);
        if(edgePositions==null)return;
        edgePasses=5;edgeTimer.Start();
    }
    void CancelBarChange(){edgeTimer.Stop();edgePositions=null;}

    enum Operation { Layout, Reconcile, Restore, Capture, MenuSnapshot, MenuApply, EdgeSnapshot, EdgeRestore }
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
        backup=Path.Combine(folder,"desktop-session.bin");disabled=Path.Combine(folder,"desktop-layout.off");
    }
    internal void BeginMenu(){
        CancelMenu();
        if(!Enabled)return;
        menuList=DesktopIcons.List();
        if(menuList!=IntPtr.Zero)Apply(menuList,Operation.MenuSnapshot);
    }
    internal void MenuSelected(){
        if(beforeMenu==null)return;
        remaining=16;menuTimer.Start();
    }
    internal void CancelMenu(){menuTimer.Stop();beforeMenu=null;menuList=IntPtr.Zero;}
    internal void CaptureBeforeDock(){
        if(Enabled&&!File.Exists(backup))Apply(DesktopIcons.List(),Operation.Capture);
    }
    internal void Refresh(bool force=false){
        if(!Enabled||Control.MouseButtons!=MouseButtons.None)return;
        if(!force&&signature!=null&&unchecked(Environment.TickCount-nextCheck)<0)return;
        nextCheck=unchecked(Environment.TickCount+2000);
        var list=DesktopIcons.List();
        if(list==IntPtr.Zero||!Desktop.IsWindowVisible(list))return;
        string key=list+"/"+Screen.PrimaryScreen.Bounds+"/"+Desktop.WindowDpi(list);
        IntPtr count;
        if(SendMessageTimeout(list,0x1004,IntPtr.Zero,IntPtr.Zero,2,30,out count)==IntPtr.Zero)return;
        if(!force&&key==signature&&!dropped&&lastCount==count.ToInt32())return;
        if(beforeMenu!=null||edgeTimer.Enabled)return;
        if(Apply(list,key==signature?Operation.Reconcile:Operation.Layout)){
            signature=key;lastCount=count.ToInt32();dropped=false;
        }
    }
    internal void Suspend(){
        CancelMenu();
        CancelBarChange();signature=null;
        if(Enabled&&File.Exists(backup)&&Apply(DesktopIcons.List(),Operation.Restore))File.Delete(backup);
    }
    internal static void RestoreSession(string folder){
        var layout=new DesktopLayout(folder);
        // Explorer can briefly reject its layout call as the appbar disappears.
        for(int attempt=0;attempt<4&&layout.Enabled&&File.Exists(layout.backup);attempt++){
            if(attempt!=0)System.Threading.Thread.Sleep(160*attempt);
            layout.Suspend();
        }
    }
    internal void Toggle(){
        CancelMenu();
        Directory.CreateDirectory(Path.GetDirectoryName(backup));
        if(Enabled){
            if(File.Exists(backup)&&!Apply(DesktopIcons.List(),Operation.Restore))throw new IOException("资源管理器未能还原图标位置。");
            File.WriteAllText(disabled,"");if(File.Exists(backup))File.Delete(backup);
        }else{File.Delete(disabled);Refresh(true);}
        signature=null;
    }
    bool Apply(IntPtr list,Operation operation){
        if(list==IntPtr.Zero)return false;
        var origin=new Point();if(!ClientToScreen(list,ref origin))return false;
        var area=Screen.PrimaryScreen.Bounds;area.Offset(-origin.X,-origin.Y);
        double scale=Math.Max(96u,Desktop.WindowDpi(list))/96.0;
        try{
            int hr=LayoutDesktop(delegate(IntPtr buffer,int count,uint flags,Point spacing){
                try{return Arrange(buffer,count,flags,spacing,area,scale,operation);}
                catch(IOException){return -1;}catch(UnauthorizedAccessException){return -1;}
            });
            return hr==0;
        }catch(ExternalException){return false;}
    }
    int Arrange(IntPtr buffer,int count,uint flags,Point spacing,Rectangle area,double scale,Operation operation){
        bool restore=operation==Operation.Restore;
        bool menu=operation==Operation.MenuApply;
        var items=new List<Tuple<IntPtr,string,Point>>();
        int size=Marshal.SizeOf(typeof(Item));
        for(int i=0;i<count;i++){
            var address=IntPtr.Add(buffer,i*size);
            var item=(Item)Marshal.PtrToStructure(address,typeof(Item));
            items.Add(Tuple.Create(address,Marshal.PtrToStringUni(item.Name),item.Position));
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
        var original=new Dictionary<string,Point>(StringComparer.OrdinalIgnoreCase);
        uint oldFlags=flags;
        if(File.Exists(backup)){
            using(var r=new BinaryReader(File.OpenRead(backup))){
                oldFlags=r.ReadUInt32();
                while(r.BaseStream.Position<r.BaseStream.Length)original.Add(r.ReadString(),new Point(r.ReadInt32(),r.ReadInt32()));
            }
        }
        var newcomers=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool save=false;
        foreach(var item in items){
            if(!restore&&!original.ContainsKey(item.Item2)){original.Add(item.Item2,item.Item3);newcomers.Add(item.Item2);save=true;}
        }
        if(!restore)items.RemoveAll(x=>!area.Contains(x.Item3));
        if(save){
            Directory.CreateDirectory(Path.GetDirectoryName(backup));
            string temp=backup+".tmp";
            using(var w=new BinaryWriter(File.Create(temp))){
                w.Write(oldFlags);foreach(var entry in original){w.Write(entry.Key);w.Write(entry.Value.X);w.Write(entry.Value.Y);}
            }
            if(File.Exists(backup))File.Replace(temp,backup,null);else File.Move(temp,backup);
        }
        if(operation==Operation.Capture)return (int)(flags&5u);
        if(items.Count==0)return -1;
        int top=area.Top+(int)Math.Ceiling(43*scale),bottom=area.Bottom-(int)Math.Ceiling(70*scale);
        int cellHeight=Math.Max(1,spacing.Y),cellWidth=Math.Max(1,spacing.X);
        int margin=(int)Math.Ceiling(14*scale);
        int labelInset=Math.Max(0,(cellWidth-(int)Math.Ceiling(24*scale))/2);
        int available=area.Width-margin*2;
        int height=bottom-top;
        int dx=Math.Max(cellWidth,(int)Math.Round(96*scale));
        int dy=Math.Max(cellHeight,(int)Math.Round(88*scale));
        int rows=1+Math.Max(0,height-cellHeight)/dy;
        int cols=1+Math.Max(0,available-cellWidth)/dx;
        if((long)rows*cols<items.Count){
            dx=cellWidth;dy=cellHeight;
            rows=Math.Max(1,height/dy);
            cols=Math.Max(1,available/dx);
        }
        if(!restore&&(height<cellHeight||available<cellWidth||(long)rows*cols<items.Count))return -1;
        if(rows>1)dy=Math.Max(dy,(height-cellHeight)/(rows-1));
        int index=0;
        Func<Tuple<IntPtr,string,Point>,Point> order=x=>menu||!original.ContainsKey(x.Item2)?x.Item3:original[x.Item2];
        bool reconcile=operation==Operation.Reconcile;
        bool snap=reconcile||menu&&(flags&5u)==4u;
        var used=new HashSet<int>();
        // Reserve exact existing cells first, so an installer or an off-grid drop cannot displace its neighbours.
        Func<Point,bool> aligned=p=>p.X>=area.Left+margin+labelInset&&p.Y>=top&&
            (p.X-area.Left-margin-labelInset)%dx==0&&(p.Y-top)%dy==0;
        foreach(var item in items.OrderBy(x=>reconcile&&!aligned(x.Item3)?1:0).ThenBy(x=>reconcile&&newcomers.Contains(x.Item2)?1:0).ThenBy(x=>order(x).X).ThenBy(x=>order(x).Y).ThenBy(x=>x.Item2,StringComparer.OrdinalIgnoreCase)){
            Point pos;
            if(restore){if(!original.TryGetValue(item.Item2,out pos))continue;}
            else if(snap){
                // Snap to the nearest available Dock cell, preserving gaps in a hand-arranged desktop.
                Point start=item.Item3;if(menu&&!beforeMenu.TryGetValue(item.Item2,out start))start=item.Item3;
                int col=(start.X-area.Left-margin-labelInset)/dx,row=(start.Y-top)/dy;
                int direct=col*rows+row;
                int slot=aligned(start)&&col<cols&&row<rows&&!used.Contains(direct)?direct:Enumerable.Range(0,rows*cols).Where(n=>!used.Contains(n)).OrderBy(n=>{
                    double x=area.Left+margin+labelInset+(n/rows)*dx-start.X,y=top+(n%rows)*dy-start.Y;
                    return x*x+y*y;
                }).First();
                used.Add(slot);pos=new Point(area.Left+margin+labelInset+(slot/rows)*dx,top+(slot%rows)*dy);
            }else pos=new Point(area.Left+margin+labelInset+(index/rows)*dx,top+(index%rows)*dy);
            Marshal.WriteInt32(item.Item1,IntPtr.Size,pos.X);Marshal.WriteInt32(item.Item1,IntPtr.Size+4,pos.Y);
            index++;
        }
        return restore?(int)(oldFlags&5u):0;
    }
}
