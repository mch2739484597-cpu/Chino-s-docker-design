using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

// Explorer reports positions in the desktop list's client space. Its origin can
// change even when the primary screen, list HWND and system DPI stay the same.
internal sealed class DesktopPositions {
    const int Format=0x324B4344;
    sealed class Entry {
        internal string Screen;
        internal Point Offset,Step;
        internal bool Added;
    }
    readonly Dictionary<string,Entry> saved=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
    internal readonly uint Flags;

    // The empty key follows the primary role. Only icons actually on a
    // secondary screen are tied to its device name.
    internal DesktopPositions(uint flags){Flags=flags&5;}
    internal DesktopPositions(string path,uint flags):this(flags){
        if(!File.Exists(path))return;
        using(var r=new BinaryReader(File.OpenRead(path))){
            if(r.ReadInt32()!=Format)throw new InvalidDataException();
            Flags=r.ReadUInt32()&5;
            int count=r.ReadInt32();
            if(count<0||count>r.BaseStream.Length/19)throw new InvalidDataException();
            for(int i=0;i<count;i++){
                var id=r.ReadString();
                var item=new Entry { Screen=r.ReadString(),Offset=new Point(r.ReadInt32(),r.ReadInt32()),
                    Step=new Point(r.ReadInt32(),r.ReadInt32()),Added=r.ReadBoolean() };
                if(id.Length==0||saved.ContainsKey(id)||item.Step.X<1||item.Step.Y<1)throw new InvalidDataException();
                saved.Add(id,item);
            }
            if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException();
        }
    }
    internal bool Remember(string name,Point position,Dictionary<string,Rectangle> screens,Point step,bool added){
        if(saved.ContainsKey(name))return false;
        foreach(var screen in screens){
            if(!screen.Value.Contains(position))continue;
            position.Offset(-screen.Value.Left,-screen.Value.Top);
            saved.Add(name,new Entry{Screen=screen.Key,Offset=position,Step=step,Added=added});
            return true;
        }
        return false; // List is still being populated, or the display is disconnecting.
    }
    // At sign-in Explorer can initially enumerate the whole grid on a
    // secondary monitor, then relocate it before our first layout pass.
    // Reject that transient map only on a complete, same-items migration.
    internal bool AllMovedToPrimary(IEnumerable<string> names){
        if(saved.Count<2||saved.Values.Any(e=>e.Screen==""||e.Added))return false;
        return SameItems(names);
    }
    internal bool SameItems(IEnumerable<string> names){return saved.Count==names.Count()&&names.All(saved.ContainsKey);}
    internal void Save(string path){
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var temp=path+".tmp";
        using(var w=new BinaryWriter(File.Create(temp))){
            w.Write(Format);w.Write(Flags);w.Write(saved.Count);
            foreach(var pair in saved){
                var e=pair.Value;
                w.Write(pair.Key);w.Write(e.Screen);w.Write(e.Offset.X);w.Write(e.Offset.Y);
                w.Write(e.Step.X);w.Write(e.Step.Y);w.Write(e.Added);
            }
        }
        if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
    }
    internal Point ForOrder(string name,Point current,Rectangle primary){
        Entry e;
        if(!saved.TryGetValue(name,out e)||e.Screen!="")return current;
        return new Point(primary.Left+e.Offset.X,primary.Top+e.Offset.Y);
    }
    static bool Occupied(List<Point> used,Point p,Point step){
        // A few pixels of variance are common even for Explorer's own grid.
        return used.Any(q=>Math.Abs((long)p.X-q.X)*4<step.X*3L&&Math.Abs((long)p.Y-q.Y)*4<step.Y*3L);
    }
    internal Dictionary<string,Point> Restore(Dictionary<string,Point> live,Dictionary<string,Rectangle> screens,Point step){
        var result=new Dictionary<string,Point>(StringComparer.OrdinalIgnoreCase);
        var used=new List<Point>();
        var waiting=new List<KeyValuePair<string,Rectangle>>();
        var primary=screens[""];
        // Reserve original positions first. Icons added after launch must
        // never displace an existing icon, even if Explorer reused its cell.
        foreach(var pair in live.OrderBy(x=>!saved.ContainsKey(x.Key)||saved[x.Key].Added).ThenBy(x=>x.Key,StringComparer.OrdinalIgnoreCase)){
            Entry entry;
            Rectangle area;
            Point target;
            bool exact=false;
            if(saved.TryGetValue(pair.Key,out entry)){
                if(!screens.TryGetValue(entry.Screen,out area)){
                    waiting.Add(new KeyValuePair<string,Rectangle>(pair.Key,primary));continue;
                }
                target=new Point(area.Left+entry.Offset.X,area.Top+entry.Offset.Y);
                // Removing an appbar alone can change GetSpacing().Y (e.g.
                // 103 to 98) without changing the scale of a single icon.
                double ratio=(double)step.X/entry.Step.X;
                // Explorer can redistribute a few pixels on both axes when
                // an appbar leaves. This is not an icon-size or DPI change.
                bool scaled=Math.Abs(1-ratio)>.05&&step.Y!=entry.Step.Y&&Math.Abs((double)step.Y/entry.Step.Y-ratio)<ratio*.1;
                exact=!entry.Added&&!scaled;
                if(scaled){
                    target=new Point(area.Left+(int)Math.Round(entry.Offset.X*ratio),
                        area.Top+(int)Math.Round(entry.Offset.Y*ratio));
                }
            }else{
                target=pair.Value;
                area=screens.Values.FirstOrDefault(r=>r.Contains(target));
                if(area.IsEmpty)area=primary;
            }
            if(!area.Contains(target)||(!exact&&(target.X+step.X/3>=area.Right||target.Y+step.Y/3>=area.Bottom))||
                (exact?used.Contains(target):Occupied(used,target,step))){
                waiting.Add(new KeyValuePair<string,Rectangle>(pair.Key,area));continue;
            }
            result[pair.Key]=target;used.Add(target);
        }
        foreach(var pending in waiting){
            bool found=false;
            foreach(var area in new[]{pending.Value,primary}.Concat(screens.Values).Distinct()){
                for(int x=area.Left;x<=area.Right-step.X&&!found;x+=step.X)
                    for(int y=area.Top;y<=area.Bottom-step.Y;y+=step.Y){
                        var point=new Point(x,y);
                        if(Occupied(used,point,step))continue;
                        result[pending.Key]=point;used.Add(point);found=true;break;
                    }
                if(found)break;
            }
            // Never partially write a plan which cannot fit on this desktop.
            if(!found)return null;
        }
        return result;
    }
}
