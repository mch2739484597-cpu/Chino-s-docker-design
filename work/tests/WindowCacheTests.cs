using System;
using System.Collections;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Threading;

// Compare the production cache with the same eight generated document surfaces.
// This fixture doesn't capture any user windows or register desktop event hooks.
internal static class WindowCacheTests {
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    const int Width=1920,Height=1080,Count=8;
    static byte[] Document(int page){
        using(var image=new Bitmap(Width,Height,PixelFormat.Format32bppRgb)){
            using(var g=Graphics.FromImage(image)){
                g.Clear(page%2==0?Color.White:Color.WhiteSmoke);
                for(int row=0;row<36;row++){
                    for(int col=0;col<10;col++){
                        int x=col*190,y=row*30;
                        g.DrawRectangle(Pens.LightGray,x,y,190,30);
                        g.DrawString((row*10+col+page*400).ToString(),SystemFonts.MessageBoxFont,Brushes.Navy,x+8,y+5);
                    }
                }
            }
            var bits=image.LockBits(new Rectangle(0,0,Width,Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            try{var data=new byte[Width*Height*4];Marshal.Copy(bits.Scan0,data,0,data.Length);return data;}
            finally{image.UnlockBits(bits);}
        }
    }
    static void Drain(object events,Type type){
        var busy=type.GetField("compressing",Private);
        var clock=Stopwatch.StartNew();
        while(busy!=null&&(bool)busy.GetValue(events)){
            if(clock.ElapsedMilliseconds>15000)throw new Exception("Snapshot compression did not finish.");
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));
            Thread.Sleep(2);
        }
    }
    static string Add(int i,object events,Type type,ConstructorInfo constructor){
        var pixels=Document(i);
        string digest;
        using(var sha=SHA256.Create())digest=Convert.ToBase64String(sha.ComputeHash(pixels));
        var args=new object[constructor.GetParameters().Length];
        args[0]=pixels;args[1]=new Rectangle(0,0,Width,Height);args[2]=new Size(Width,Height);
        args[3]=0;args[4]=(uint)0;args[5]=args[1];for(int j=6;j<args.Length;j++)args[j]=Type.Missing;
        var frame=constructor.Invoke(args);
        type.GetMethod("Store",Private).Invoke(events,new object[]{new IntPtr(i+1),frame});
        return digest;
    }
    [STAThread] static int Main(string[] args){
        var app=Assembly.LoadFrom(args[0]);
        var type=app.GetType("WindowEvents",true);var frames=app.GetType("WindowFrame",true);
        var target=FormatterServices.GetUninitializedObject(type);
        foreach(string field in new[]{"frames","age","pendingCompression"}){
            var f=type.GetField(field,Private);if(f!=null)f.SetValue(target,Activator.CreateInstance(f.FieldType));
        }
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var constructor=frames.GetConstructors(Private)[0];
        var saved=new string[Count];
        for(int i=0;i<Count;i++){saved[i]=Add(i,target,type,constructor);Drain(target,type);}
        // Let dead capture buffers from both builds go before reading retained memory.
        GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
        long bytes=(long)type.GetField("bytes",Private).GetValue(target);
        using(var proc=Process.GetCurrentProcess()){
            Console.WriteLine("{0}: frame cache {1:F2} MiB, private bytes {2:F1} MiB, working set {3:F1} MiB",
                app.GetName().Name,bytes/1048576.0,proc.PrivateMemorySize64/1048576.0,proc.WorkingSet64/1048576.0);
        }
        var cache=(IDictionary)type.GetField("frames",Private).GetValue(target);
        for(int i=0;i<Count;i++){
            var frame=cache[new IntPtr(i+1)];
            var prop=frames.GetProperty("Pixels",Private);
            var data=(byte[])(prop==null?frames.GetField("Pixels",Private).GetValue(frame):prop.GetValue(frame,null));
            using(var sha=SHA256.Create())if(saved[i]!=Convert.ToBase64String(sha.ComputeHash(data)))return 1;
        }
        if(type.GetField("compressing",Private)!=null&&bytes>=Count*(long)Width*Height*2)return 2;
        Console.WriteLine("Eight full-resolution windows restored pixel-for-pixel.");
        return 0;
    }
}
