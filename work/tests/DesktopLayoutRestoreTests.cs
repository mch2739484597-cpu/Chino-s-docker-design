// Pass the built application path. Only the managed planner is exercised.
// The item buffers stand in for Explorer and all backups live in fresh temp folders.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

class DesktopLayoutRestoreTests {
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    static Type layoutType,operation;
    static MethodInfo arrange;
    static readonly Rectangle single=new Rectangle(0,0,1280,800);
    static readonly Rectangle shifted=new Rectangle(2560,367,1280,800);
    static readonly Point[] manual={new Point(34,12),new Point(34,397),new Point(437,125),new Point(953,612)};
    static readonly string[] ids={"alpha","bravo","charlie","delta"};
    static object Open(string folder){
        return Activator.CreateInstance(layoutType,Private,null,new object[]{folder},null);
    }
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
    static int Plan(object layout,string mode,uint flags,Rectangle area,Point[] points,string[] names=null,Point? spacing=null){
        names=names??ids;
        Check(names.Length==points.Length,"unmatched test input");
        int stride=IntPtr.Size+8;
        var strings=new IntPtr[points.Length];
        var data=Marshal.AllocHGlobal(stride*points.Length);
        try{
            for(int i=0;i<points.Length;i++){
                strings[i]=Marshal.StringToHGlobalUni(names[i]);
                Marshal.WriteIntPtr(data,i*stride,strings[i]);
                Marshal.WriteInt32(data,i*stride+IntPtr.Size,points[i].X);
                Marshal.WriteInt32(data,i*stride+IntPtr.Size+4,points[i].Y);
            }
            int result=(int)arrange.Invoke(layout,new object[]{data,points.Length,flags,spacing??new Point(80,72),area,1d,Enum.Parse(operation,mode)});
            for(int i=0;i<points.Length;i++){
                int offset=i*stride+IntPtr.Size;
                points[i]=new Point(Marshal.ReadInt32(data,offset),Marshal.ReadInt32(data,offset+4));
            }
            return result;
        }finally{
            foreach(var s in strings)if(s!=IntPtr.Zero)Marshal.FreeHGlobal(s);
            Marshal.FreeHGlobal(data);
        }
    }
    static void Isolated(Action<string> test){
        string folder=Path.Combine(Path.GetTempPath(),"Chino-Layout-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try{test(folder);}
        finally{
            foreach(var f in Directory.GetFiles(folder))File.Delete(f);
            Directory.Delete(folder);
        }
    }
    static Point[] At(Rectangle area){
        return manual.Select(p=>new Point(area.Left+p.X,area.Top+p.Y)).ToArray();
    }
    static void RoundTrip(string folder,Rectangle from,Rectangle to,uint flags){
        // A stale v1 file has absolute list-view coordinates but no monitor metadata.
        using(var w=new BinaryWriter(File.Create(Path.Combine(folder,"desktop-session.bin")))){
            w.Write(flags^5u);
            foreach(var name in ids){w.Write(name);w.Write(33);w.Write(12);}
        }
        var layout=Open(folder);
        var current=At(from);
        Plan(layout,"Capture",flags,from,current);
        Check(current.SequenceEqual(At(from)),"capture moved icons");
        Check(File.Exists(Path.Combine(folder,"desktop-session-v2.bin")),"no new snapshot");
        Check(Plan(layout,"Layout",flags,from,current)==0&&!current.SequenceEqual(At(from)),"Dock grid not applied");
        // Negative virtual origins put the primary at a positive list-view offset.
        // Explorer may shift the running grid and return items in another order.
        for(int i=0;i<current.Length;i++)current[i].Offset(to.Left-from.Left,to.Top-from.Top);
        Array.Reverse(current);
        var names=ids.Reverse().ToArray();
        string label=from.Location+" -> "+to.Location+" flags "+flags;
        int restored=Plan(Open(folder),"Restore",0,to,current,names);
        Check(restored==(int)(flags&5),"wrong folder flags "+label);
        Check(current.SequenceEqual(At(to).Reverse()),"manual gaps or monitor lost "+label);
        // Closing the status bar changes Explorer's row pitch independently of DPI.
        Plan(Open(folder),"Restore",0,to,current,names,new Point(80,77));
        Check(current.SequenceEqual(At(to).Reverse()),"appbar work-area change shifted the original rows "+label);
    }
    static void ChangedItems(string folder){
        var layout=Open(folder);
        var grid=At(shifted);
        Plan(layout,"Capture",4,shifted,grid);
        Plan(layout,"Layout",4,shifted,grid);
        // Remove bravo. Its replacement is enumerated first, on alpha's original spot.
        var original=At(shifted);
        var names=new[]{"added",ids[3],ids[0],ids[2]};
        var current=new[]{original[0],grid[3],grid[0],grid[2]};
        Check(Plan(layout,"Reconcile",0,shifted,current,names)==0,"reconcile failed");
        Check(Plan(Open(folder),"Restore",0,shifted,current,names)==4,"lost snap setting after insert");
        Check(current[1]==original[3]&&current[2]==original[0]&&current[3]==original[2],"new item displaced an original");
        Check(shifted.Contains(current[0])&&current.Skip(1).All(p=>Math.Abs(p.X-current[0].X)>=60||
            Math.Abs(p.Y-current[0].Y)>=54),"new item overlaps an original or landed on another screen");
    }
    static void Secondary(string folder){
        var screens=layoutType.GetField("screens",Private);
        var verified=layoutType.GetField("restored",Private);
        var layout=Open(folder);
        screens.SetValue(layout,new Dictionary<string,Rectangle>{{"",shifted},{"panel",single}});
        var current=At(shifted);
        current[3]=manual[3];
        Plan(layout,"Capture",4,shifted,current);
        Plan(layout,"Layout",4,shifted,current);
        Check(current[3]==manual[3],"Dock moved a secondary icon");
        // Move the secondary from the left to the right and change Explorer's icon spacing.
        var right=new Rectangle(1280,0,1920,1080);
        var restore=Open(folder);
        screens.SetValue(restore,new Dictionary<string,Rectangle>{{"",single},{"panel",right}});
        var step=new Point(100,90);
        Check(Plan(restore,"Restore",0,single,current,null,step)==4,"mixed-screen restore failed");
        for(int i=0;i<current.Length;i++){
            var area=i==3?right:single;
            var target=new Point(area.X+(int)Math.Round(manual[i].X*1.25),area.Y+(int)Math.Round(manual[i].Y*1.25));
            Check(current[i]==target,"wrong screen or scaled origin");
        }
        Check(Plan(restore,"Verify",4,single,current,null,step)==-1&&(bool)verified.GetValue(restore),"verification missed restored positions");
        current[0].Offset(15,0);
        Check(Plan(restore,"Verify",4,single,current,null,step)==-1&&!(bool)verified.GetValue(restore),"late Explorer movement ignored");
        var small=new Rectangle(0,0,80,72);
        var before=(Point[])current.Clone();
        Check(Plan(Open(folder),"Restore",0,small,current)==4&&current.SequenceEqual(before),"overfull desktop lost Windows flags or received a partial layout");
        Check(Plan(restore,"Verify",4,single,current,null,step)==-1&&!(bool)verified.GetValue(restore),"stale verification result");
    }
    static void Interrupted(string folder){
        var owner=Open(folder);
        var current=At(single);
        Plan(owner,"Capture",5,single,current);
        Plan(owner,"Layout",5,single,current);
        var dockGrid=(Point[])current.Clone();
        // An interrupted exit left exactly the previously computed grid.
        var resumed=Open(folder);
        Check(Plan(resumed,"Capture",0,single,current)==0&&current.SequenceEqual(dockGrid),"resume moved icons during capture");
        Check(Plan(resumed,"Restore",0,single,current)==5&&current.SequenceEqual(manual),"resumed session forgot pre-Dock arrangement");
        // A new manual placement or change of flags must win over the leftover file.
        current=(Point[])dockGrid.Clone();current[2]=new Point(761,235);
        var newer=(Point[])current.Clone();
        var fresh=Open(folder);
        Plan(fresh,"Capture",0,single,current);
        Plan(fresh,"Layout",0,single,current);
        Check(Plan(Open(folder),"Restore",0,single,current)==0&&current.SequenceEqual(newer),"stale snapshot overwrote a manual move");
        Plan(Open(folder),"Capture",4,single,dockGrid);
        Check(Plan(Open(folder),"Restore",0,single,current)==4&&current.SequenceEqual(dockGrid),"restored obsolete Windows options");
    }
    static void GuardCapture(string folder){
        var path=Path.Combine(folder,"desktop-session-v2.bin");
        var owner=Open(folder);
        var current=At(single);
        Check(Plan(owner,"Layout",5,single,current)==-1&&current.SequenceEqual(manual)&&!File.Exists(path),"late layout adopted a missing snapshot");
        var disabled=Path.Combine(folder,"desktop-layout.off");
        File.WriteAllText(disabled,"");
        Check(Plan(owner,"Capture",5,single,current)==-1&&!File.Exists(path),"disabled feature created a backup");
        File.Delete(disabled);
        Plan(owner,"Capture",4,single,current);
        var original=File.ReadAllBytes(path);
        current[0]=new Point(-200,-200);
        Check(Plan(owner,"Capture",0,single,current)==-1&&File.ReadAllBytes(path).SequenceEqual(original),"incomplete capture replaced a valid snapshot");
        current=At(single);
        Check(Plan(owner,"Capture",0,single,current,new[]{"alpha","alpha","charlie","delta"})==-1&&
            File.ReadAllBytes(path).SequenceEqual(original),"duplicate shell ID replaced a valid snapshot");
        Check(Plan(owner,"Capture",0,single,new Point[current.Length])==-1&&
            File.ReadAllBytes(path).SequenceEqual(original),"placeholder points replaced a valid snapshot");
        File.WriteAllText(disabled,"");
        current[2]=new Point(610,275);
        Check(Plan(owner,"Restore",0,single,current)==-1&&current[2]==new Point(610,275),"disabled feature restored stale icons");
    }
    static void EdgePositions(string folder){
        var layout=Open(folder);
        var current=At(single);
        current[0]=new Point(single.Right-24,single.Bottom-21);
        var expected=(Point[])current.Clone();
        Plan(layout,"Capture",0,single,current);
        Plan(layout,"Layout",0,single,current);
        Plan(Open(folder),"Restore",0,single,current,null,new Point(81,74));
        Check(current.SequenceEqual(expected),"small appbar pitch change moved a manual or edge position");
    }
    static void RecoveryTiming(){
        var settle=layoutType.GetMethod("Settle",BindingFlags.NonPublic|BindingFlags.Static);
        long now=0;
        int repairs=0,reads=0;
        bool applied=false;
        Func<bool> verify=()=>{reads++;return now<750||applied;};
        Action repair=()=>{repairs++;applied=true;};
        Action<int> wait=delay=>now+=delay;
        Func<long> elapsed=()=>now;
        Check((bool)settle.Invoke(null,new object[]{verify,repair,wait,elapsed})&&now>=1800&&repairs==1&&reads>=6,
            "deleted backup before late Explorer reflow or omitted read-back");
        now=0;reads=repairs=0;applied=false;
        verify=()=>{reads++;return applied;};
        repair=()=>{repairs++;applied=now>=2700;};
        Check((bool)settle.Invoke(null,new object[]{verify,repair,wait,elapsed})&&repairs==7&&reads==9,
            "last recovery attempt lacked two read-backs");
        now=0;repairs=0;
        verify=()=>false;
        Check(!(bool)settle.Invoke(null,new object[]{verify,repair,wait,elapsed})&&now<=4000,"unverified plan treated as success");
        now=0;reads=0;
        verify=()=>{reads++;now+=720;return true;};
        Check((bool)settle.Invoke(null,new object[]{verify,repair,wait,elapsed})&&reads<=4&&now<4000,"slow COM reads exhausted helper lease");
    }
    static void SessionOwnership(){
        var owner=layoutType.Assembly.GetType("DockRecovery",true);
        var signal=owner.GetField("layout",BindingFlags.NonPublic|BindingFlags.Static);
        var armed=owner.GetProperty("LayoutArmed",BindingFlags.NonPublic|BindingFlags.Static);
        string name=@"Local\Chino.Layout.Test."+Guid.NewGuid().ToString("N");
        using(var writer=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,name))
        using(var observer=System.Threading.EventWaitHandle.OpenExisting(name)){
            try{
                signal.SetValue(null,writer);
                Check(!(bool)armed.GetValue(null,null),"helper armed without a snapshot");
                armed.SetValue(null,true,null);
                writer.Dispose();
                signal.SetValue(null,observer);
                Check((bool)armed.GetValue(null,null),"helper lost snapshot ownership after exit");
                armed.SetValue(null,false,null);
                Check(!observer.WaitOne(0),"suspending layout failed to disarm helper");
            }finally{signal.SetValue(null,null);}
        }
    }
    static void FirstLayout(string folder){
        var layout=Open(folder);
        var panels=new Dictionary<string,Rectangle>{{"",shifted},{"left",single}};
        layoutType.GetField("screens",Private).SetValue(layout,panels);
        var starting=At(single);
        Plan(layout,"Capture",4,shifted,starting);
        var settled=At(shifted);
        Plan(layout,"Layout",0,shifted,settled);
        var recovery=Open(folder);
        layoutType.GetField("screens",Private).SetValue(recovery,panels);
        Check(Plan(recovery,"Restore",0,shifted,settled)==4&&settled.SequenceEqual(At(shifted)),"restored transient left-screen positions");
    }
    static void FourScreens(string folder){
        var layout=Open(folder);
        var panels=new Dictionary<string,Rectangle>{{"",shifted},{"left",single},
            {"right",new Rectangle(3840,0,1600,900)},{"lower",new Rectangle(2560,1167,900,1600)}};
        var field=layoutType.GetField("screens",Private);
        field.SetValue(layout,panels);
        var snapshot=new[]{At(shifted)[0],manual[1],At(panels["right"])[2],new Point(2650,1300)};
        Plan(layout,"Capture",0,shifted,snapshot);
        var restore=Open(folder);
        var live=At(shifted);
        field.SetValue(restore,panels);
        Plan(restore,"Restore",0,shifted,live);
        Check(live.SequenceEqual(snapshot),"lost a monitor in four-screen layout");
        panels.Remove("right");
        Plan(restore,"Restore",0,shifted,live);
        Check(shifted.Contains(live[2])&&live[0]==snapshot[0]&&live[1]==snapshot[1]&&live[3]==snapshot[3]&&live.Distinct().Count()==4,
            "disconnect changed unaffected screens");
    }
    static void Menu(string folder){
        var layout=Open(folder);
        var current=At(single);
        Plan(layout,"Capture",5,single,current);
        Plan(layout,"Layout",5,single,current);
        current[0]=new Point(620,330);
        Plan(layout,"MenuSnapshot",0,single,current);
        var before=(Point[])current.Clone();
        Check(Plan(layout,"MenuApply",0,single,current)==-1&&current.SequenceEqual(before),"cancelled menu changed layout");
        current=manual.Reverse().ToArray();
        Check(Plan(layout,"MenuApply",0,single,current)==0&&current[3].Y==43&&current[2].Y>=current[3].Y+72,"shell sort order ignored");
        Plan(layout,"MenuSnapshot",0,single,current);
        current[0]=new Point(15,12);
        Check(Plan(layout,"MenuApply",1,single,current)==0&&current[0].Y==43&&current.Distinct().Count()==4,"auto arrange");
        current[1]=new Point(630,404);current[2]=new Point(635,405);
        Plan(layout,"MenuSnapshot",0,single,current);
        current=At(single);
        Check(Plan(layout,"MenuApply",4,single,current)==0&&current[1].X>500&&current[2].X>500&&
            current.Distinct().Count()==4,"grid alignment lost manual gaps");
        Check(Plan(layout,"Restore",0,single,current)==5&&current.SequenceEqual(manual),"menu overwrote original snapshot");
    }
    [STAThread] static int Main(string[] args){
        try{Run(args);return 0;}
        catch(Exception ex){Console.Error.WriteLine(ex.GetBaseException().Message);return 1;}
    }
    static void Run(string[] args){
        layoutType=Assembly.LoadFrom(args[0]).GetType("DesktopLayout",true);
        operation=layoutType.GetNestedType("Operation",BindingFlags.NonPublic);
        arrange=layoutType.GetMethod("Arrange",Private);
        var areas=new[]{single,shifted,new Rectangle(0,1440,1280,800),new Rectangle(1920,0,1280,800)};
        int count=0;
        foreach(var from in areas)foreach(var to in areas)foreach(uint flags in new uint[]{0,1,4,5,0x104}){
            Isolated(folder=>RoundTrip(folder,from,to,flags));count++;
        }
        Console.WriteLine("PASS {0} bit, {1} origin, legacy snapshot and flags round trips",IntPtr.Size*8,count);
        Isolated(ChangedItems);
        Isolated(Secondary);
        Isolated(FirstLayout);
        Isolated(FourScreens);
        Console.WriteLine("PASS sign-in reflow, four monitors and disconnect to three");
        Console.WriteLine("PASS secondary screen, spacing change, read-back verification and insufficient space");
        Isolated(Menu);
        Console.WriteLine("PASS insertion, removal, collision, sorting, manual placement and grid alignment");
        Isolated(Interrupted);
        Isolated(GuardCapture);
        Isolated(EdgePositions);
        RecoveryTiming();
        SessionOwnership();
        Console.WriteLine("PASS interrupted session, manual change, guarded capture, edge positions, delayed Explorer recovery and session signal");
    }
}
