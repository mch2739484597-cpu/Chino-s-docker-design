using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

internal sealed partial class Dock {
    readonly Border tileDivider=new Border{Width=1,Height=33,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(4,0,4,8),Background=Brush("#80FFFFFF")};
    readonly List<string> tileOrder=new List<string>();
    string OrderFile {get{return System.IO.Path.Combine(folder,"dock-order.txt");}}
    Point pressInDock;
    double gripX;
    TileSlot[] dragStartOrder;
    double[] dragCenters;

    void LoadTileOrder(){
        try{
            if(File.Exists(OrderFile))tileOrder.AddRange(File.ReadAllLines(OrderFile).Where(k=>k.Length!=0).Distinct(StringComparer.OrdinalIgnoreCase));
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void ApplyTileOrder(List<Entry> entries){
        foreach(var entry in entries){
            entry.OrderKey=entry.GroupKey==null?Identity(entry):"app/"+entry.GroupKey+"|0";
        }
        if(tileOrder.Count==0)return;
        var visible=entries.ToDictionary(e=>e.OrderKey,StringComparer.OrdinalIgnoreCase);
        var result=tileOrder.Where(visible.ContainsKey).Select(k=>visible[k]).ToList();
        // New icons enter beside their default neighbours. Saved icons keep their relative order.
        for(int i=entries.Count-1;i>=0;i--){
            if(result.Contains(entries[i]))continue;
            int at=i+1<entries.Count?result.IndexOf(entries[i+1]):result.Count;
            result.Insert(at,entries[i]);
        }
        entries.Clear();entries.AddRange(result);
    }
    void SaveTileOrder(TileSlot[] slots){
        var keys=slots.Select(s=>s.Item.OrderKey).ToList();
        var visible=new HashSet<string>(keys,StringComparer.OrdinalIgnoreCase);
        var live=new Queue<string>(keys);
        var merged=new List<string>();
        foreach(string key in tileOrder)merged.Add(visible.Contains(key)?live.Dequeue():key);
        merged.AddRange(live);
        if(!preview){
            Directory.CreateDirectory(folder);
            string tmp=OrderFile+".tmp";
            File.WriteAllLines(tmp,merged);
            if(File.Exists(OrderFile))File.Replace(tmp,OrderFile,null);else File.Move(tmp,OrderFile);
        }
        tileOrder.Clear();tileOrder.AddRange(merged);
    }
    bool InsideShelf(Point p){
        return p.Y>=-20&&p.Y<=row.ActualHeight+20&&p.X>=-20&&p.X<=row.ActualWidth+20;
    }
    TileSlot[] Slots(){return tiles.Select(t=>(TileSlot)t.Parent).ToArray();}
    void MovePressedTile(object sender,MouseEventArgs e){
        if(pressedTile==null||e.LeftButton!=MouseButtonState.Pressed)return;
        if(dragStartOrder==null){
            if(Math.Abs(e.GetPosition(this).X-pressInDock.X)<SystemParameters.MinimumHorizontalDragDistance)return;
            dragStartOrder=Slots();
            dragCenters=dragStartOrder.Select(s=>VisualTreeHelper.GetOffset(s).X+s.ActualWidth/2).ToArray();
            pulseId=null;Panel.SetZIndex(pressedTile,1);
            if(hoverPreview!=null)hoverPreview.Dismiss();
            StopAnimation();
        }
        UpdateReorder(e.GetPosition(row).X);
        e.Handled=true;
    }
    void UpdateReorder(double x){
        var slots=Slots().ToList();
        int from=slots.IndexOf(pressedTile),to=from;
        while(to+1<slots.Count&&x>(dragCenters[to]+dragCenters[to+1])/2)to++;
        while(to>0&&x<(dragCenters[to]+dragCenters[to-1])/2)to--;
        if(to!=from){
            slots.RemoveAt(from);slots.Insert(to,pressedTile);ArrangeSlots(slots);
        }
        var shift=(TranslateTransform)pressedTile.RenderTransform;
        shift.BeginAnimation(TranslateTransform.XProperty,null);
        double left=Math.Max(0,Math.Min(row.ActualWidth-pressedTile.ActualWidth,x-gripX));
        shift.X=left-VisualTreeHelper.GetOffset(pressedTile).X;
    }
    void ArrangeSlots(IList<TileSlot> slots){
        var old=slots.ToDictionary(s=>s,s=>s.TranslatePoint(new Point(),row).X);
        row.Children.Clear();tiles.Clear();
        foreach(var s in slots){
            if(s.Item.Title=="回收站")row.Children.Add(tileDivider);
            row.Children.Add(s);tiles.Add((FrameworkElement)s.Children[0]);
        }
        row.UpdateLayout();
        foreach(var s in slots){
            var shift=(TranslateTransform)s.RenderTransform;
            shift.BeginAnimation(TranslateTransform.XProperty,null);shift.X=0;
            Glide(shift,TranslateTransform.XProperty,old[s]-VisualTreeHelper.GetOffset(s).X,0);
        }
    }
    void FinishReorder(bool commit){
        if(dragStartOrder==null)return;
        var original=dragStartOrder;
        dragStartOrder=null;dragCenters=null;
        var slots=Slots();bool changed=!original.SequenceEqual(slots);
        string error=null;
        if(commit&&changed){
            try{Controller.SaveTileOrder(slots);}
            catch(IOException ex){error=ex.Message;}catch(UnauthorizedAccessException ex){error=ex.Message;}
        }
        if(changed&&(!commit||error!=null))ArrangeSlots(original);
        else{
            var shift=(TranslateTransform)pressedTile.RenderTransform;
            double x=shift.X;shift.BeginAnimation(TranslateTransform.XProperty,null);shift.X=0;
            Glide(shift,TranslateTransform.XProperty,x,0);
        }
        Panel.SetZIndex(pressedTile,0);
        StartAnimation();
        if(error!=null)MessageBox.Show(error,"无法保存 Dock 排列");
    }
}
