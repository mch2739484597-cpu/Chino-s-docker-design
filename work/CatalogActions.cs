using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

internal sealed class CatalogCommand {
    internal readonly string Target,Verb;
    internal CatalogCommand(string target,string verb){Target=target;Verb=verb;}
    internal bool IsUninstall {get{return String.Equals(Verb,"Uninstall",StringComparison.OrdinalIgnoreCase);}}
    internal bool Run(IntPtr owner){
        if(Verb==null)return TaskbarPin.ShowInFolder(Target);
        return TaskbarList.InvokeCatalogVerb(Target,Verb,owner);
    }
}

internal sealed class CatalogActions {
    internal CatalogCommand Administrator,Location,Uninstall;

    internal static Task<CatalogActions> ReadAsync(string target){
        var result=new TaskCompletionSource<CatalogActions>();
        var thread=new Thread(()=>{
            try{result.SetResult(Read(target));}
            catch(Exception error){result.SetException(error);}
        });
        thread.IsBackground=true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }
    internal static CatalogActions Read(string target){
        var actions=new CatalogActions();
        bool registered=TaskbarList.ShellId(target)!=null;
        if(!registered){
            if(!File.Exists(target)&&!Directory.Exists(target))return actions;
            actions.Location=new CatalogCommand(target,null);
        }
        var verbs=TaskbarList.CatalogVerbs(target);
        if(verbs.Contains("runas"))actions.Administrator=new CatalogCommand(target,"runas");
        if(verbs.Contains("OpenFileLocation"))actions.Location=new CatalogCommand(target,"OpenFileLocation");
        else if(verbs.Contains("opencontaining"))actions.Location=new CatalogCommand(target,"opencontaining");
        if(registered){
            if(verbs.Contains("Uninstall"))actions.Uninstall=new CatalogCommand(target,"Uninstall");
            return actions;
        }

        // A shortcut can start the same executable as an unrelated entry (or open
        // a document). Only use the uninstall verb of its own registered app.
        if(!target.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)&&!target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return actions;
        string identity=CatalogApp.Registration(target);
        if(identity!=null&&TaskbarList.CatalogVerbs(identity).Contains("Uninstall"))actions.Uninstall=new CatalogCommand(identity,"Uninstall");
        return actions;
    }
}

internal static partial class TaskbarList {
    [DllImport("user32.dll")]static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32.dll")]static extern uint GetMenuItemID(IntPtr menu,int position);
    [DllImport("user32.dll")]static extern uint GetMenuState(IntPtr menu,uint position,uint flags);

    // Native command offsets belong to a particular HMENU. When the user clicks,
    // bind again and invoke the canonical verb only if this menu still offers it.
    static void ReadCatalogMenu(string target,Action<IContextMenu,Dictionary<string,int>> visit){
        var item=Parse(target);
        if(item==null)return;
        object bound=null;
        IntPtr popup=IntPtr.Zero,buffer=IntPtr.Zero;
        try{
            var handler=new Guid("3981E225-F559-11D3-8E3A-00C04F6837D5");
            var iid=typeof(IContextMenu).GUID;
            if(item.Bind(IntPtr.Zero,ref handler,ref iid,out bound)<0)return;
            var menu=bound as IContextMenu;
            if(menu==null)return;
            popup=CreatePopupMenu();
            if(popup==IntPtr.Zero||menu.Populate(popup,0,1,0x7fff,0)<0)return;
            var verbs=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            const int capacity=256;
            buffer=Marshal.AllocHGlobal((capacity+1)*sizeof(char));
            Marshal.WriteInt16(buffer,capacity*sizeof(char),0);
            int count=GetMenuItemCount(popup);
            for(int pos=0;pos<count;pos++){
                uint id=GetMenuItemID(popup,pos);
                if(id<1||id>0x7fff||(GetMenuState(popup,(uint)pos,0x400)&3)!=0)continue;
                Marshal.WriteInt16(buffer,0);
                if(menu.GetVerb(new UIntPtr(id-1),4,IntPtr.Zero,buffer,capacity)!=0)continue;
                string verb=Marshal.PtrToStringUni(buffer);
                if(verb.Length!=0)verbs[verb]=(int)id-1;
            }
            visit(menu,verbs);
        }finally{
            if(buffer!=IntPtr.Zero)Marshal.FreeHGlobal(buffer);
            if(popup!=IntPtr.Zero)DestroyMenu(popup);
            if(bound!=null)Marshal.ReleaseComObject(bound);
            Marshal.ReleaseComObject(item);
        }
    }
    internal static HashSet<string> CatalogVerbs(string target){
        var verbs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ReadCatalogMenu(target,(menu,commands)=>verbs.UnionWith(commands.Keys));
        return verbs;
    }
    internal static bool InvokeCatalogVerb(string target,string verb,IntPtr owner){
        bool handled=false;
        ReadCatalogMenu(target,(menu,commands)=>{
            int offset;
            if(!commands.TryGetValue(verb,out offset))return;
            var info=new InvokeInfo{Size=Marshal.SizeOf(typeof(InvokeInfo)),Owner=owner,Verb=new IntPtr(offset),Show=1};
            int hr=menu.Invoke(ref info);
            if(hr<0&&hr!=unchecked((int)0x800704C7)&&hr!=unchecked((int)0x80004004))Marshal.ThrowExceptionForHR(hr);
            handled=true;
        });
        return handled;
    }
}
