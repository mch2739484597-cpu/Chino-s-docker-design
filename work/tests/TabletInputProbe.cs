using System;
using System.Runtime.InteropServices;
public static class TabletInputProbe {
 [StructLayout(LayoutKind.Sequential)] public struct Point {public int x,y;}
 [StructLayout(LayoutKind.Sequential)] struct Rect {public int l,t,r,b;}
 [StructLayout(LayoutKind.Sequential)] struct Pointer {
  public uint type,id,frame,flags;public IntPtr device,window;
  public Point pixel,himetric,raw,rawMetric;public uint time,history;public int data;public uint keys;public ulong counter;public uint change;
 }
 [StructLayout(LayoutKind.Sequential)] struct Contact {
  public Pointer pointer; public uint flags,mask;public Rect area,rawArea;public uint orientation,pressure;
 }
 [StructLayout(LayoutKind.Sequential)] struct Frame {public uint type;public Contact contact;}
 static IntPtr device;
 [DllImport("user32.dll",SetLastError=true)] static extern IntPtr CreateSyntheticPointerDevice(uint type,uint count,uint feedback);
 [DllImport("user32.dll")] static extern void DestroySyntheticPointerDevice(IntPtr device);
 public static void Stop(){if(device!=IntPtr.Zero)DestroySyntheticPointerDevice(device);device=IntPtr.Zero;}
 [DllImport("user32.dll",SetLastError=true)] static extern bool InjectSyntheticPointerInput(IntPtr device, ref Frame frame,uint count);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr w,System.Text.StringBuilder b,int n);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(Point point);
 [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr w,out int pid);
 public static string Front(){int id;var w=GetForegroundWindow();GetWindowThreadProcessId(w,out id);return id==0?"none":System.Diagnostics.Process.GetProcessById(id).ProcessName;}
 delegate void EventProc(IntPtr hook,uint evt,IntPtr w,int obj,int child,uint thread,uint time);
 [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,EventProc callback,uint pid,uint thread,uint flags);
 [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
 static IntPtr monitor;
 static readonly EventProc observe=Observe;
 public static int ShellActivations;
 static void Observe(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time){
  int pid;if(GetWindowThreadProcessId(hwnd,out pid)==0)return;
  try{using(var proc=System.Diagnostics.Process.GetProcessById(pid)){
   if(proc.ProcessName=="StartMenuExperienceHost"||proc.ProcessName=="SearchHost")ShellActivations++;
  }}catch(ArgumentException){}
 }
 public static void WatchShell(){ShellActivations=0;monitor=SetWinEventHook(3,3,IntPtr.Zero,observe,0,0,0);if(monitor==IntPtr.Zero)throw new InvalidOperationException("Cannot observe foreground changes");}
 public static void StopWatching(){if(monitor!=IntPtr.Zero)UnhookWinEvent(monitor);monitor=IntPtr.Zero;}
 public static void Init(){device=CreateSyntheticPointerDevice(2,1,3);if(device==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();}
 public static void Send(IntPtr expected,int x,int y,uint flags){
  Point p=new Point{x=x,y=y};
  if((flags&0x10000)!=0&&WindowFromPoint(p)!=expected){var b=new System.Text.StringBuilder(150);GetClassName(WindowFromPoint(p),b,150);throw new InvalidOperationException("Test surface does not own "+x+","+y+"; owner "+b);}
  Contact c=new Contact();c.pointer.type=2;c.pointer.id=1;c.pointer.flags=flags;c.pointer.pixel=p;
  c.mask=7;c.area=new Rect{l=x-2,t=y-2,r=x+2,b=y+2};c.orientation=90;c.pressure=512;
  Frame frame=new Frame{type=2,contact=c};
  if(!InjectSyntheticPointerInput(device,ref frame,1))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(),"Touch injection at "+x+","+y+" flags "+flags+" size "+Marshal.SizeOf(typeof(Frame))+" error "+Marshal.GetLastWin32Error());
 }
}
