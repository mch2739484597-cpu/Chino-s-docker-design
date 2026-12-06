using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.CSharp.RuntimeBinder;

internal static class OfficeTextInput {
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd,int flags);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPhysicalPoint(Point point);
    [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr hwnd,uint id,ref Guid iid,
        [MarshalAs(UnmanagedType.IDispatch)]out object result);
    static object Keep(List<object> objects,object value){
        if(value!=null&&Marshal.IsComObject(value))objects.Add(value);
        return value;
    }
    static bool Matches(IntPtr root,Point point,string program,bool slides,bool wpsSlides=false){
        var objects=new List<object>();
        try{
            dynamic app=null,window=null;
            var iid=new Guid("00020400-0000-0000-C000-000000000046");
            for(var h=WindowFromPhysicalPoint(point);h!=IntPtr.Zero&&h!=root;h=GetAncestor(h,1)){
                var name=new StringBuilder(80);Desktop.GetClassName(h,name,name.Capacity);
                if(slides?name.ToString()!="paneClassDC":name.ToString()!="_WwG")continue;
                object native;
                if(AccessibleObjectFromWindow(h,0xfffffff0,ref iid,out native)==0&&native!=null)window=Keep(objects,native);
                break;
            }
            if(window!=null)app=Keep(objects,(object)window.Application);
            else{
                app=Keep(objects,Marshal.GetActiveObject(program));
                window=Keep(objects,(object)app.ActiveWindow);
            }
            if(window==null)return false;
            if(wpsSlides){
                // WPS Presentation does not publish Application.HWND. Its visible
                // presentation window does publish the active presentation name.
                dynamic doc=Keep(objects,(object)app.ActivePresentation);
                if(doc==null||Desktop.GetForegroundWindow()!=root||GetAncestor(WindowFromPhysicalPoint(point),2)!=root)return false;
                string title=(string)doc.Name;
                var caption=new StringBuilder(512);
                Desktop.GetWindowText(root,caption,caption.Capacity);
                if(String.IsNullOrEmpty(title)||caption.ToString().IndexOf(title,StringComparison.OrdinalIgnoreCase)<0)return false;
            }else{
                int handle=slides?(int)app.HWND:(int)window.Hwnd;
                if(GetAncestor(new IntPtr(handle),2)!=root)return false;
            }
            dynamic hit=Keep(objects,(object)window.RangeFromPoint(point.X,point.Y));
            dynamic selection=Keep(objects,(object)window.Selection);
            if(slides){
                if((int)selection.Type!=3)return false; // ppSelectionText excludes selected slide objects.
                dynamic presentation=Keep(objects,(object)app.ActivePresentation);
                if((int)presentation.ReadOnly!=0)return false;
                dynamic shapes=Keep(objects,(object)selection.ShapeRange);
                dynamic shape=Keep(objects,(object)shapes.Item(1));
                if(hit!=null)return (int)shape.Id==(int)hit.Id;
                if(!wpsSlides)return false;
                // WPS sometimes returns no shape when the pointer is directly
                // over editable glyphs. Use the active text line in that case.
                dynamic text=Keep(objects,(object)selection.TextRange);
                if(text==null)return false;
                dynamic line=Keep(objects,(object)text.Lines(1,1));
                if(line==null)return false;
                float x=(float)line.BoundLeft,y=(float)line.BoundTop;
                int left=(int)window.PointsToScreenPixelsX(x),top=(int)window.PointsToScreenPixelsY(y);
                int right=(int)window.PointsToScreenPixelsX(x+(float)line.BoundWidth);
                int bottom=(int)window.PointsToScreenPixelsY(y+(float)line.BoundHeight);
                int tolerance=Math.Max(2,(int)(4*Desktop.WindowDpi(root)/96));
                return point.X>=left-tolerance&&point.X<=right+tolerance&&point.Y>=top-tolerance&&point.Y<=bottom+tolerance;
            }
            if(hit==null)return false;
            dynamic document=Keep(objects,(object)window.Document);
            if((bool)document.ReadOnly||(int)document.ProtectionType!=-1)return false;
            int type=(int)selection.Type;
            if(type!=1&&type!=2)return false;
            dynamic range=Keep(objects,(object)selection.Range);
            return (int)hit.StoryType==(int)range.StoryType&&(int)hit.Start<=(int)range.End+1&&(int)hit.End>=(int)range.Start-1;
        }catch(COMException){}catch(MissingMemberException){}catch(RuntimeBinderException){}catch(InvalidCastException){}catch(UnauthorizedAccessException){}
        finally{for(int i=objects.Count-1;i>=0;i--)Marshal.ReleaseComObject(objects[i]);}
        return false;
    }
    internal static bool At(IntPtr root,Point point){
        int pid;Desktop.GetWindowThreadProcessId(root,out pid);
        string name;
        try{using(var p=Process.GetProcessById(pid))name=p.ProcessName.ToLowerInvariant();}
        catch(ArgumentException){return false;}catch(InvalidOperationException){return false;}
        if(name=="winword")return Matches(root,point,"Word.Application",false);
        if(name=="powerpnt")return Matches(root,point,"PowerPoint.Application",true);
        if(name=="wps"||name=="wpp")return Matches(root,point,"KWPP.Application",true,true)||Matches(root,point,"KWPS.Application",false);
        return false;
    }
}
