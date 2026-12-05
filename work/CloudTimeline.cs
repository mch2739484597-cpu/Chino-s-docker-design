using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;

// The Windows NetEase client can publish SMTC track names without publishing a timeline.
// Match its local now-playing list and operate the seek rail in its own playback window.
internal sealed class CloudTimeline {
    [DataContract]sealed class Playlist{[DataMember]public Entry[] list{get;set;}}
    [DataContract]sealed class Entry{[DataMember]public Track track{get;set;}}
    [DataContract]sealed class Track{[DataMember]public string name{get;set;}[DataMember]public int duration{get;set;}[DataMember]public Artist[] artists{get;set;}[DataMember]public Album album{get;set;}}
    [DataContract]sealed class Album{[DataMember]public string picUrl{get;set;}}
    [DataContract]sealed class Artist{[DataMember]public string name{get;set;}}
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll")]static extern bool PrintWindow(IntPtr h,IntPtr dc,uint flags);
    [DllImport("user32.dll")]static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32.dll")]static extern bool ScreenToClient(IntPtr h,ref Point pt);
    [DllImport("user32.dll")]static extern bool ClientToScreen(IntPtr h,ref Point pt);
    [DllImport("user32.dll")]static extern IntPtr ChildWindowFromPointEx(IntPtr h,Point p,uint skip);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
    readonly SemaphoreSlim gate=new SemaphoreSlim(1);
    string title,artist;
    DateTime fileDate;
    double duration;
    Uri artwork;
    internal sealed class State{public double Duration;public double? Fraction;public Uri Artwork;}
    double Duration(string song,string performer){
        string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"NetEase\CloudMusic\webdata\file\playingList");
        var file=new FileInfo(path);if(!file.Exists||file.Length>24*1024*1024)return 0;
        if(song==title&&performer==artist&&file.LastWriteTimeUtc==fileDate)return duration;
        using(var stream=file.Open(FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            var list=(Playlist)new DataContractJsonSerializer(typeof(Playlist)).ReadObject(stream);
            Track match=null;int count=0;
            foreach(var e in list.list){var t=e.track;if(t==null||!String.Equals(t.name,song,StringComparison.OrdinalIgnoreCase))continue;
                count++;match=t;
                if(t.artists!=null&&Array.Exists(t.artists,a=>a!=null&&!String.IsNullOrEmpty(a.name)&&(performer??"").IndexOf(a.name,StringComparison.OrdinalIgnoreCase)>=0)){count=1;break;}
            }
            title=song;artist=performer;fileDate=file.LastWriteTimeUtc;artwork=null;
            if(count!=1)return duration=0;
            Uri url;
            if(match.album!=null&&Uri.TryCreate(match.album.picUrl,UriKind.Absolute,out url)&&
                (url.Scheme=="http"||url.Scheme=="https")&&url.Host.EndsWith(".music.126.net",StringComparison.OrdinalIgnoreCase))
                artwork=new UriBuilder("https",url.Host){Path=url.AbsolutePath,Query="param=160y160"}.Uri;
            return duration=match.duration/1000.0;
        }
    }
    static bool Rail(Bitmap b,out int y,out double fraction){
        y=0;fraction=0;int height=Math.Min(b.Height,230),width=b.Width;
        if(width<210||height<60)return false;
        var rect=new Rectangle(0,b.Height-height,width,height);var data=b.LockBits(rect,ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
        try{
            var buf=new byte[data.Stride*height];Marshal.Copy(data.Scan0,buf,0,buf.Length);
            for(int row=0;row<height-36;row++){
                int offset=row*data.Stride,left=offset+8*4,right=offset+(width-9)*4;
                int contrast=Distance(buf,left,right);if(contrast<45)continue;
                if(buf[left+2]-buf[left]<22 && buf[left+1]-buf[left+2]<22 && buf[left]-buf[left+2]<22)continue;
                int last=width-9;
                while(last>8&&Distance(buf,right,offset+last*4)<32)last--;
                int boundary=last+1;
                if(boundary<=9||boundary>=width-9)continue;
                int good=0,total=0;
                for(int x=8;x<width-8;x+=4){total++;if(Distance(buf,x<boundary?left:right,offset+x*4)<64)good++;}
                if(good<total*.96)continue;
                y=b.Height-height+row+1;fraction=(double)boundary/width;return true;
            }
        }finally{b.UnlockBits(data);}
        return false;
    }
    static int Distance(byte[] b,int a,int c){return Math.Abs(b[a]-b[c])+Math.Abs(b[a+1]-b[c+1])+Math.Abs(b[a+2]-b[c+2]);}
    static void Click(IntPtr window,int x,int y){
        var screen=new Point(x,y);ClientToScreen(window,ref screen);var h=window;Point local;
        for(int i=0;;i++){
            local=screen;ScreenToClient(h,ref local);IntPtr child=ChildWindowFromPointEx(h,local,1|2|4);
            if(i>=8||child==IntPtr.Zero||child==h)break;h=child;
        }
        var point=new IntPtr((local.Y<<16)|(local.X&65535));PostMessage(h,0x200,IntPtr.Zero,point);PostMessage(h,0x201,new IntPtr(1),point);PostMessage(h,0x202,IntPtr.Zero,point);
    }
    internal async Task<State> Sample(string song,string performer,double? seek){
        await gate.WaitAsync();
        try{return await Task.Run(()=>Read(song,performer,seek));}catch(Exception){return null;}finally{gate.Release();}
    }
    internal static IntPtr VisiblePlayer(){
        var h=FindWindow("OrpheusBrowserHost",null);
        int cloaked;
        if(h==IntPtr.Zero||!Desktop.IsWindowVisible(h)||Desktop.IsIconic(h)||
           (Desktop.DwmGetWindowAttribute(h,14,out cloaked,4)==0&&cloaked!=0))return IntPtr.Zero;
        return h;
    }
    State Read(string song,string performer,double? seek){
        double length=Duration(song,performer);
        if(length<=0)return null;
        var state=new State{Duration=length,Artwork=artwork};
        // NetEase stops painting its Chromium view in the tray. The playlist can
        // still supply the duration without changing the player's window state.
        var h=VisiblePlayer();
        if(h==IntPtr.Zero||IsHungAppWindow(h))return state;
        int pid;uint thread=Desktop.GetWindowThreadProcessId(h,out pid);
        using(var p=Process.GetProcessById(pid))if(!p.ProcessName.Equals("cloudmusic",StringComparison.OrdinalIgnoreCase))return state;
        Desktop.Rect r;if(!Desktop.GetWindowRect(h,out r))return state;
        int w=r.Right-r.Left,height=r.Bottom-r.Top;if(w<210||height<100||w>8192||height>4320)return state;
        using(var b=new Bitmap(w,height,PixelFormat.Format32bppRgb)){
            using(var g=Graphics.FromImage(b)){var dc=g.GetHdc();try{if(!PrintWindow(h,dc,2))return state;}finally{g.ReleaseHdc(dc);}}
            int y;double position;
            if(!Rail(b,out y,out position))return state;
            if(seek.HasValue){
                Desktop.Rect now;int owner;
                if(VisiblePlayer()!=h||Desktop.GetWindowThreadProcessId(h,out owner)!=thread||owner!=pid||
                   !Desktop.GetWindowRect(h,out now)||now.Right-now.Left!=w||now.Bottom-now.Top!=height)return state;
                Click(h,(int)Math.Round((w-1)*seek.Value),y);Thread.Sleep(70);
            }
            state.Fraction=seek??position;
        }
        return state;
    }
}
