using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

// A one-shot UAC helper. It accepts only a top-level window and its original
// process identity. It has no file, command execution, or persistence interface.
internal static class WindowAction {
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr h,uint mode);
    [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr h,int command);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,uint msg,IntPtr wp,IntPtr lp);
    [DllImport("kernel32.dll")]static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")]static extern bool GetProcessTimes(IntPtr process,out long created,out long exited,out long kernel,out long user);
    [DllImport("advapi32.dll")]static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
    [STAThread] static int Main(string[] args){
        long handle,stamp;int pid;
        if(args.Length!=4||(args[0]!="restore"&&args[0]!="minimize"&&args[0]!="close")||
            !long.TryParse(args[1],out handle)||!int.TryParse(args[2],out pid)||!long.TryParse(args[3],out stamp))return 2;
        var w=new IntPtr(handle);int owner;
        if(GetWindowThreadProcessId(w,out owner)==0||owner!=pid||GetAncestor(w,2)!=w||(GetWindowLong(w,-20)&0x80)!=0)return 3;
        try{
            using(var self=Process.GetCurrentProcess())using(var target=Process.GetProcessById(pid)){
                if(self.SessionId!=target.SessionId)return 3;
            }
        }catch(ArgumentException){return 3;}catch(InvalidOperationException){return 3;}
        var p=OpenProcess(0x1000,false,pid);if(p==IntPtr.Zero)return 3;
        try{
            long created,end,k,u;
            if(!GetProcessTimes(p,out created,out end,out k,out u)||created!=stamp)return 3;
            IntPtr token;if(!OpenProcessToken(p,8,out token))return 3;
            try{using(var identity=new WindowsIdentity(token))using(var self=WindowsIdentity.GetCurrent())
                if(!identity.User.Equals(self.User))return 3;}
            finally{CloseHandle(token);}
            if(GetWindowThreadProcessId(w,out owner)==0||owner!=pid)return 3;
            if(args[0]=="close")return PostMessage(w,0x10,IntPtr.Zero,IntPtr.Zero)?0:4;
            if(!ShowWindowAsync(w,args[0]=="restore"?9:6))return 4;
            if(args[0]=="restore")SetForegroundWindow(w);
            return 0;
        }finally{CloseHandle(p);}
    }
}
