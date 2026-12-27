using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Drawing=System.Drawing;

internal sealed partial class TrayGlass {
    // The normal fast path stays in-process. Once a provider stalls, keep at
    // most one fallback reader, reused until this flyout closes. Neither a
    // timed-out request nor a second click releases the blocked local slot.
    static readonly SemaphoreSlim readerSlot=new SemaphoreSlim(1,1);
    CaptureReader reader;
    void StopReader(){
        if(reader==null)return;
        reader.Dispose();reader=null;
    }
    sealed class CaptureReader : IDisposable {
        readonly object gate=new object();
        Process child;
        bool closed,starting;
        static void Stop(Process p){
            if(p==null)return;
            try{if(!p.HasExited)p.Kill();}
            catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            finally{p.Dispose();}
        }
        public void Dispose(){
            Process p;
            lock(gate){
                if(closed)return;
                closed=true;
                // Process.Start itself runs off the dispatcher. Keep the slot
                // until a cancelled start has returned and its child is gone.
                if(starting)return;
                p=child;child=null;
            }
            try{Stop(p);}finally{readerSlot.Release();}
        }
        Process GetReader(){
            lock(gate){
                if(closed)return null;
                if(child!=null)return child;
                starting=true;
            }
            Process p=null;bool cancelled;
            try{
                p=Process.Start(new ProcessStartInfo(typeof(TrayGlass).Assembly.Location,"--tray-read"){
                    UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
                });
                if(p==null)throw new InvalidOperationException();
            }finally{
                lock(gate){
                    starting=false;cancelled=closed;
                    if(!cancelled)child=p;
                }
                if(cancelled)try{Stop(p);}finally{readerSlot.Release();}
            }
            return cancelled?null:p;
        }
        internal Frame Capture(IntPtr w,Drawing.Rectangle bounds){
            var p=GetReader();if(p==null)return null;
            var request=new BinaryWriter(p.StandardInput.BaseStream);
            var response=new BinaryReader(p.StandardOutput.BaseStream);
            request.Write(w.ToInt64());request.Write(bounds.Left);request.Write(bounds.Top);
            request.Write(bounds.Width);request.Write(bounds.Height);request.Flush();
            return Receive(response,bounds.Size);
        }
    }

    // Inputs are geometry guards only. Resolve the actual visible overflow
    // from Explorer on every read. Never capture a caller-selected window.
    internal static int ReadWorker(){
        try{
            using(var deadline=new Timer(_=>Environment.Exit(3),null,5000,Timeout.Infinite))
            using(var input=new BinaryReader(Console.OpenStandardInput()))
            using(var output=new BinaryWriter(Console.OpenStandardOutput())){
                for(;;){
                    long expected=input.ReadInt64();
                    var bounds=new Drawing.Rectangle(input.ReadInt32(),input.ReadInt32(),input.ReadInt32(),input.ReadInt32());
                    var w=ShellBars.TrayHandle();
                    if(w==IntPtr.Zero||w.ToInt64()!=expected||!ValidSize(bounds)||!Desktop.IsWindowVisible(w))return 2;
                    deadline.Change(3500,Timeout.Infinite);
                    Frame frame=null;
                    try{frame=Read(w,bounds,null);}catch(Exception){}
                    if(ShellBars.TrayHandle()!=w||!Matches(w,bounds))frame=null;
                    Send(output,frame);output.Flush();
                    // Also exit on an abandoned pipe even if the UI provider blocks.
                    deadline.Change(5000,Timeout.Infinite);
                }
            }
        }catch(EndOfStreamException){return 0;}catch(Exception){return 1;}
    }

    // No tooltip text, temporary files, or named IPC endpoints. Exchange only
    // the masked icon pixels and geometry consumed by the normal paint path.
    const int MaxCells=4096;
    static void Send(BinaryWriter output,Frame frame){
        if(frame==null||frame.Boxes.Count>MaxCells){output.Write(0);return;}
        output.Write(frame.Boxes.Count);output.Write(frame.Identity.GetHashCode());
        for(int i=0;i<frame.Boxes.Count;i++){
            var box=frame.Boxes[i];
            output.Write(box.X);output.Write(box.Y);output.Write(box.Width);output.Write(box.Height);
            output.Write(frame.Heights[i]);
        }
        int stride=frame.Image.PixelWidth*4;
        var pixels=new byte[stride*frame.Image.PixelHeight];
        frame.Image.CopyPixels(pixels,stride,0);output.Write(pixels);
    }
    static Frame Receive(BinaryReader input,Drawing.Size size){
        int count=input.ReadInt32();if(count==0)return null;
        var area=new Drawing.Rectangle(Drawing.Point.Empty,size);
        if(count<0||count>MaxCells||!ValidSize(area))throw new InvalidDataException();
        var frame=new Frame{Identity="worker:"+input.ReadInt32(),Heights=new int[count],
            Boxes=new System.Collections.Generic.List<Drawing.Rectangle>(count)};
        for(int i=0;i<count;i++){
            var box=new Drawing.Rectangle(input.ReadInt32(),input.ReadInt32(),input.ReadInt32(),input.ReadInt32());
            int height=input.ReadInt32();
            if(box.X<0||box.Y<0||box.Width<2||box.Height<2||box.X>size.Width-box.Width||box.Y>size.Height-box.Height||
               height<1||height>box.Height)throw new InvalidDataException();
            frame.Boxes.Add(box);frame.Heights[i]=height;
        }
        int stride=size.Width*4,len=stride*size.Height;
        var pixels=input.ReadBytes(len);
        if(pixels.Length!=len)throw new EndOfStreamException();
        frame.Image=BitmapSource.Create(size.Width,size.Height,96,96,PixelFormats.Pbgra32,null,pixels,stride);
        frame.Image.Freeze();return frame;
    }
}
