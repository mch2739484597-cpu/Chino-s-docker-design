using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

internal static class WindowIdentity {
    [DllImport("kernel32.dll")]static extern bool GetProcessTimes(IntPtr process,out long created,out long exit,out long kernel,out long user);
    internal static long CreationTime(int pid){
        var p=OpenProcess(0x1000,false,pid);if(p==IntPtr.Zero)return 0;
        try{long c,e,k,u;return GetProcessTimes(p,out c,out e,out k,out u)?c:0;}finally{CloseHandle(p);}
    }
    [DllImport("advapi32.dll")]static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
    [DllImport("advapi32.dll")]static extern bool GetTokenInformation(IntPtr token,int kind,IntPtr buffer,int size,out int required);
    [DllImport("advapi32.dll")]static extern IntPtr GetSidSubAuthorityCount(IntPtr sid);
    [DllImport("advapi32.dll")]static extern IntPtr GetSidSubAuthority(IntPtr sid,int index);
    static int Integrity(int pid){
        var process=OpenProcess(0x1000,false,pid);if(process==IntPtr.Zero)return -1;
        try{
            IntPtr token;if(!OpenProcessToken(process,8,out token))return -1;
            try{
                int size;GetTokenInformation(token,25,IntPtr.Zero,0,out size);if(size<=0||size>65536)return -1;
                var data=Marshal.AllocHGlobal(size);
                try{
                    if(!GetTokenInformation(token,25,data,size,out size))return -1;
                    var sid=Marshal.ReadIntPtr(data);int n=Marshal.ReadByte(GetSidSubAuthorityCount(sid));
                    return n>0?Marshal.ReadInt32(GetSidSubAuthority(sid,n-1)):-1;
                }finally{Marshal.FreeHGlobal(data);}
            }finally{CloseHandle(token);}
        }finally{CloseHandle(process);}
    }
    static readonly int ownPid=Process.GetCurrentProcess().Id,ownLevel=Integrity(ownPid);
    internal static bool AcceptsWindowCommands(IntPtr window){
        int pid;if(Desktop.GetWindowThreadProcessId(window,out pid)==0)return false;
        int level=Integrity(pid);return level>=0&&level<=ownLevel;
    }
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool QueryFullProcessImageName(IntPtr process,int flags,StringBuilder name,ref int size);
    [StructLayout(LayoutKind.Sequential)] struct Key {public Guid Format;public uint Id;}
    [StructLayout(LayoutKind.Explicit,Size=24)] struct Value {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Text;
    }
    [ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore {
        [PreserveSig]int GetCount(out uint count);
        [PreserveSig]int GetAt(uint index,out Key key);
        [PreserveSig]int GetValue(ref Key key,out Value value);
    }
    [DllImport("shell32.dll")]static extern int SHGetPropertyStoreForWindow(IntPtr h,ref Guid iid,out IPropertyStore store);
    [DllImport("shell32.dll")]static extern int SHGetKnownFolderPath(ref Guid folder,uint flags,IntPtr token,out IntPtr path);
    internal static string KnownExecutable(string id){
        int slash=id.IndexOf('\\');
        Guid folder;
        if(slash<1||!Guid.TryParse(id.Substring(0,slash),out folder))return null;
        IntPtr value;
        if(SHGetKnownFolderPath(ref folder,0,IntPtr.Zero,out value)!=0)return null;
        try{
            string path=System.IO.Path.Combine(Marshal.PtrToStringUni(value),id.Substring(slash+1));
            return path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?path:null;
        }finally{Marshal.FreeCoTaskMem(value);}
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern int GetApplicationUserModelId(IntPtr process,ref uint length,StringBuilder id);
    internal static string PackageId(IntPtr h){
        int pid;Desktop.GetWindowThreadProcessId(h,out pid);
        return ProcessPackage(ApplicationProcess(h,pid));
    }
    internal static string ProcessPackage(int pid){
        var handle=OpenProcess(0x1000,false,pid);
        if(handle==IntPtr.Zero)return null;
        try{
            uint length=256;var id=new StringBuilder((int)length);
            return GetApplicationUserModelId(handle,ref length,id)==0?id.ToString():null;
        }finally{CloseHandle(handle);}
    }
    [DllImport("ole32.dll")]static extern int PropVariantClear(ref Value value);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct ProcessEntry {
        public uint Size,Usage,Pid;public UIntPtr Heap;public uint Module,Threads,Parent;
        public int Priority;public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Image;
    }
    [DllImport("kernel32.dll")]static extern IntPtr CreateToolhelp32Snapshot(uint flags,uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool Process32First(IntPtr snapshot,ref ProcessEntry entry);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool Process32Next(IntPtr snapshot,ref ProcessEntry entry);
    [StructLayout(LayoutKind.Sequential)]struct BasicProcess{
        internal IntPtr ExitCode,Peb,Affinity,Priority,Pid,Parent;
    }
    [DllImport("ntdll.dll")]static extern int NtQueryInformationProcess(IntPtr process,int kind,out BasicProcess info,int size,out int written);
    internal static bool LaunchedBy(IntPtr window,int launcher){
        int pid;Desktop.GetWindowThreadProcessId(window,out pid);
        if(pid==launcher)return true;
        int parent=pid;
        for(int depth=0;depth<12;depth++){
            var process=OpenProcess(0x1000,false,parent);if(process==IntPtr.Zero)break;
            try{
                BasicProcess info;int written;
                if(NtQueryInformationProcess(process,0,out info,Marshal.SizeOf(typeof(BasicProcess)),out written)!=0)break;
                int next=info.Parent.ToInt32();if(next==launcher)return true;
                if(next<=0||next==parent)return false;parent=next;
            }finally{CloseHandle(process);}
        }
        var parents=new Dictionary<uint,uint>();
        foreach(var entry in Snapshot())parents[entry.Pid]=entry.Parent;
        uint p=(uint)pid;
        for(int i=0;i<16 && parents.TryGetValue(p,out p);i++)if(p==launcher)return true;
        return false;
    }
    // One process-only snapshot, without materializing every thread on the machine.
    static IEnumerable<ProcessEntry> Snapshot(){
        var snapshot=CreateToolhelp32Snapshot(2,0);
        if(snapshot==new IntPtr(-1))yield break;
        try{
            var entry=new ProcessEntry{Size=(uint)Marshal.SizeOf(typeof(ProcessEntry))};
            if(Process32First(snapshot,ref entry))
                do{yield return entry;}while(Process32Next(snapshot,ref entry));
        }finally{CloseHandle(snapshot);}
    }
    [DllImport("kernel32.dll")]static extern bool ProcessIdToSessionId(int pid,out int session);
    internal static IEnumerable<int> ProcessesNamed(string name,string alternate=null,bool currentSession=false){
        int ours=0;
        if(currentSession&&!ProcessIdToSessionId(ownPid,out ours))yield break;
        string primary=name+".exe",secondary=alternate==null?null:alternate+".exe";
        foreach(var entry in Snapshot()){
            if(!String.Equals(entry.Image,primary,StringComparison.OrdinalIgnoreCase)&&
               !String.Equals(entry.Image,secondary,StringComparison.OrdinalIgnoreCase))continue;
            int session,pid=(int)entry.Pid;
            if(!currentSession||ProcessIdToSessionId(pid,out session)&&session==ours)yield return pid;
        }
    }
    internal static string AppId(IntPtr h){
        IPropertyStore store;var iid=typeof(IPropertyStore).GUID;
        if(SHGetPropertyStoreForWindow(h,ref iid,out store)!=0)return null;
        try{
            var key=new Key{Format=new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),Id=5};
            Value v;if(store.GetValue(ref key,out v)!=0)return null;
            try{return v.Type==31?Marshal.PtrToStringUni(v.Text):null;}finally{PropVariantClear(ref v);}
        }finally{Marshal.ReleaseComObject(store);}
    }
    internal static string ProcessName(IntPtr h){
        int pid;Desktop.GetWindowThreadProcessId(h,out pid);
        if(pid<=0)return null;
        var path=WindowIdentity.Executable(IntPtr.Zero,pid);
        if(path!=null)return System.IO.Path.GetFileNameWithoutExtension(path);
        try{using(var p=Process.GetProcessById(pid))return p.ProcessName;}catch(ArgumentException){return null;}catch(InvalidOperationException){return null;}
    }
    static int ApplicationProcess(IntPtr h,int pid){
        if(h==IntPtr.Zero)return pid;
        var cls=new StringBuilder(96);Desktop.GetClassName(h,cls,96);
        if(cls.ToString()=="ApplicationFrameWindow"){
            int host=pid;
            Desktop.EnumChildWindows(h,delegate(IntPtr child,IntPtr unused){
                int owner;Desktop.GetWindowThreadProcessId(child,out owner);
                if(owner!=host){cls.Clear();Desktop.GetClassName(child,cls,96);
                    if(cls.ToString()=="Windows.UI.Core.CoreWindow"){pid=owner;return false;}}
                return true;
            },IntPtr.Zero);
        }
        return pid;
    }
    internal static string Executable(IntPtr h,int pid){
        var process=OpenProcess(0x1000,false,ApplicationProcess(h,pid));
        if(process==IntPtr.Zero)return null;
        try{int size=512;var path=new StringBuilder(size);
            if(QueryFullProcessImageName(process,0,path,ref size))return path.ToString();
            if(Marshal.GetLastWin32Error()!=122)return null;
            size=32768;path.EnsureCapacity(size);return QueryFullProcessImageName(process,0,path,ref size)?path.ToString():null;}
        finally{CloseHandle(process);}
    }
}
