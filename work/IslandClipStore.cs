using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed class IslandClip {
    internal string Text="",Html="",Rtf="",Note="",Tags="",Source="";
    internal string[] Files;
    internal byte[] Png;
    internal DateTime Time=DateTime.Now;
    internal bool Star,Pin;
    internal string Kind {
        get {
            if(Files!=null&&Files.Length!=0)return "文件";
            if(Png!=null&&Png.Length!=0)return "图片";
            if(!String.IsNullOrWhiteSpace(Text)&&Text.Length<=2048){
                Uri uri;
                if(Uri.TryCreate(Text.Trim(),UriKind.Absolute,out uri)&&(uri.Scheme=="https"||uri.Scheme=="http")
                    &&!String.IsNullOrEmpty(uri.Host)&&String.IsNullOrEmpty(uri.UserInfo)&&!Text.Trim().Any(Char.IsWhiteSpace))return "链接";
            }
            return "文本";
        }
    }
    internal string Preview {
        get {
            if(Files!=null&&Files.Length!=0){
                string name=Files[0].TrimEnd('\\','/');
                name=name.Substring(Math.Max(name.LastIndexOf('\\'),name.LastIndexOf('/'))+1);
                return Files.Length==1?name:name+" 等 "+Files.Length+" 项";
            }
            if(Png!=null&&Png.Length>=24)return "图片  "+IslandClipStore.Dimension(Png,16)+" × "+IslandClipStore.Dimension(Png,20);
            string value=String.IsNullOrWhiteSpace(Text)?"富文本":Text;
            if(value.Length>240)value=value.Substring(0,240)+"…";
            return value.Replace('\n',' ').Replace('\r',' ').Replace('\t',' ').Trim();
        }
    }
    // Payloads are immutable; annotation changes must not race a pending disk write.
    internal IslandClip Snapshot(){return (IslandClip)MemberwiseClone();}
}

internal sealed class IslandClipStore : IDisposable {
    internal readonly List<IslandClip> Items=new List<IslandClip>();
    internal volatile string Error="";
    internal const int Capacity=200;
    const int MiB=1024*1024, Budget=24*MiB, MaxText=MiB/2, MaxRich=2*MiB, MaxImage=6*MiB;
    const int MaxPixels=12000000, MaxDimension=16384, MaxPaths=128;
    const int Magic=0x31484343; // CCH1
    static readonly byte[] entropy=Encoding.ASCII.GetBytes("Chino.LumaDock.Island.Clipboard.v1");
    readonly string path;
    readonly object gate=new object();
    IslandClip[] pending;
    Task worker;
    bool disposed;

    internal IslandClipStore(bool persistent){
        if(!persistent)return;
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if(String.IsNullOrEmpty(local)){Error="无法访问本地目录，仅本次可用";return;}
        path=Path.Combine(local,"LumaDock","Clipboard","history.dat");
        try{if(File.Exists(path))Load();}
        catch(Exception){Error="剪贴历史读取失败";Items.Clear();}
    }
    static int Length(string s){return s==null?0:s.Length;}
    static long Bytes(IslandClip c){
        long chars=(long)Length(c.Text)+Length(c.Html)+Length(c.Rtf)+Length(c.Source)+Length(c.Note)+Length(c.Tags);
        if(c.Files!=null)foreach(var p in c.Files)chars+=Length(p);
        return 512+chars*2+(c.Png==null?0:c.Png.Length);
    }
    static bool Valid(IslandClip c){
        if(c==null||Length(c.Text)>MaxText||Length(c.Html)>MaxRich||Length(c.Rtf)>MaxRich||
            Length(c.Source)>1024||Length(c.Note)>MaxText||Length(c.Tags)>32768)return false;
        if((c.Text!=null&&c.Text.IndexOf('\0')>=0)||(c.Rtf!=null&&c.Rtf.IndexOf('\0')>=0)||
            (c.Html!=null&&(c.Html.IndexOf('\0')>=0||Encoding.UTF8.GetByteCount(c.Html)>MaxRich)))return false;
        if(c.Files!=null&&(c.Files.Length>MaxPaths||c.Files.Any(p=>String.IsNullOrWhiteSpace(p)||p.Length>32767||p.Contains("\0"))))return false;
        if(c.Png!=null&&(c.Png.Length>MaxImage||!PngHeader(c.Png)))return false;
        return c.Png!=null||(c.Files!=null&&c.Files.Length!=0)||!String.IsNullOrWhiteSpace(c.Text)||Length(c.Html)>0||Length(c.Rtf)>0;
    }
    static bool Same(IslandClip a,IslandClip b){
        if(a==b)return true;
        if((a.Text??"")!=(b.Text??"")||(a.Html??"")!=(b.Html??"")||(a.Rtf??"")!=(b.Rtf??""))return false;
        if(a.Files!=b.Files&&(a.Files==null||b.Files==null||!a.Files.SequenceEqual(b.Files,StringComparer.OrdinalIgnoreCase)))return false;
        if(a.Png==b.Png)return true;
        if(a.Png==null||b.Png==null||a.Png.Length!=b.Png.Length)return false;
        for(int i=0;i<a.Png.Length;i++)if(a.Png[i]!=b.Png[i])return false;
        return true;
    }
    internal IslandClip Add(IslandClip item){
        if(disposed||!Valid(item))return null;
        var current=Items.FirstOrDefault(c=>Same(c,item));
        if(current!=null){
            Items.Remove(current);
            current.Time=DateTime.Now;
            if(!String.IsNullOrEmpty(item.Source))current.Source=item.Source;
            current.Star|=item.Star;current.Pin|=item.Pin;
            if(String.IsNullOrEmpty(current.Note))current.Note=item.Note;
            if(String.IsNullOrEmpty(current.Tags))current.Tags=item.Tags;
            item=current;
        }else{
            // Plan eviction before removing anything. A full set of favorites stays intact.
            long size=Items.Sum(c=>Bytes(c))+Bytes(item);
            var victims=new List<IslandClip>();
            for(int i=Items.Count-1;i>=0&&(size>Budget||Items.Count-victims.Count>=Capacity);i--){
                var v=Items[i];if(v.Pin||v.Star)continue;
                victims.Add(v);size-=Bytes(v);
            }
            if(size>Budget||Items.Count-victims.Count>=Capacity)return null;
            foreach(var v in victims)Items.Remove(v);
        }
        Items.Insert(0,item);Save();return item;
    }

    // One writer per store. Rapid copies collapse into the newest snapshot.
    internal void Save(){
        if(disposed||path==null)return;
        if(Items.Count>Capacity||Items.Any(c=>!Valid(c))||Items.Sum(c=>Bytes(c))>Budget){Error="剪贴历史已满，请清理后再保存";return;}
        lock(gate){
            pending=Items.Select(c=>c.Snapshot()).ToArray();
            if(worker==null)worker=Task.Run((Func<Task>)Drain);
        }
    }
    async Task Drain(){
        while(true){
            await Task.Delay(240).ConfigureAwait(false);
            IslandClip[] rows;
            lock(gate){rows=pending;pending=null;}
            try{WriteHistory(rows);Error="";}
            catch(Exception){Error="无法保存剪贴历史";}
            lock(gate){if(pending==null){worker=null;return;}}
        }
    }
    public void Dispose(){
        if(disposed)return;
        disposed=true;
        Task current;lock(gate)current=worker;
        if(current!=null)try{current.Wait(3000);}catch(AggregateException){}
        Items.Clear();
    }
    static byte[] Protect(IslandClip row){
        using(var buf=new MemoryStream())using(var w=new BinaryWriter(buf)){
            w.Write(row.Time.ToBinary());w.Write(row.Star);w.Write(row.Pin);
            foreach(string s in new[]{row.Text,row.Html,row.Rtf,row.Note,row.Tags,row.Source})w.Write(s??"");
            w.Write(row.Files==null?0:row.Files.Length);
            if(row.Files!=null)foreach(string p in row.Files)w.Write(p);
            w.Write(row.Png==null?0:row.Png.Length);
            if(row.Png!=null)w.Write(row.Png);
            w.Flush();
            var raw=buf.ToArray();
            try{return ProtectedData.Protect(raw,entropy,DataProtectionScope.CurrentUser);}
            finally{Array.Clear(raw,0,raw.Length);Array.Clear(buf.GetBuffer(),0,(int)buf.Length);}
        }
    }
    static IslandClip Unprotect(byte[] blob){
        var raw=ProtectedData.Unprotect(blob,entropy,DataProtectionScope.CurrentUser);
        try{
            using(var r=new BinaryReader(new MemoryStream(raw,false))){
                var item=new IslandClip{Time=DateTime.FromBinary(r.ReadInt64()),Star=r.ReadBoolean(),Pin=r.ReadBoolean(),
                    Text=r.ReadString(),Html=r.ReadString(),Rtf=r.ReadString(),Note=r.ReadString(),Tags=r.ReadString(),Source=r.ReadString()};
                int count=r.ReadInt32();
                if(count<0||count>MaxPaths)throw new InvalidDataException();
                if(count>0){
                    item.Files=new string[count];
                    for(int i=0;i<count;i++)item.Files[i]=r.ReadString();
                }
                int size=r.ReadInt32();
                if(size<0||size>MaxImage||size!=r.BaseStream.Length-r.BaseStream.Position)throw new InvalidDataException();
                if(size!=0)item.Png=r.ReadBytes(size);
                if(!Valid(item))throw new InvalidDataException();
                return item;
            }
        }finally{Array.Clear(raw,0,raw.Length);}
    }
    void WriteHistory(IslandClip[] rows){
        if(rows.Length==0){File.Delete(path);return;}
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var w=new BinaryWriter(new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))){
                w.Write(Magic);w.Write(rows.Length);
                foreach(var row in rows){var blob=Protect(row);w.Write(blob.Length);w.Write(blob);}
            }
            if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    void Load(){
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
        using(var reader=new BinaryReader(stream)){
            if(stream.Length>Budget*2||reader.ReadInt32()!=Magic)throw new InvalidDataException();
            int count=reader.ReadInt32();long total=0;
            if(count<0||count>Capacity)throw new InvalidDataException();
            for(int i=0;i<count;i++){
                int size=reader.ReadInt32();
                if(size<1||size>Budget*2||size>stream.Length-stream.Position)throw new InvalidDataException();
                var row=Unprotect(reader.ReadBytes(size));
                total+=Bytes(row);
                if(total>Budget)throw new InvalidDataException();
                Items.Add(row);
            }
        }
    }

    // Only request well-known native formats. Do not let IDataObject deserialize
    // arbitrary objects offered by other applications.
    const uint UnicodeText=13,FileDrop=15,Dib=8,DibV5=17;
    [DllImport("user32.dll",SetLastError=true)] static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll",SetLastError=true)] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetClipboardData(uint format,IntPtr memory);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr CreateWindowEx(uint ex,string name,string text,uint style,int x,int y,int width,int height,
        IntPtr parent,IntPtr menu,IntPtr instance,IntPtr args);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr window);
    [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr memory);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags,UIntPtr bytes);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr memory);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern uint DragQueryFile(IntPtr drop,uint i,StringBuilder file,uint length);
    static class Formats {
        internal static readonly uint Png=RegisterClipboardFormat("PNG"),MimePng=RegisterClipboardFormat("image/png"),
            Rtf=RegisterClipboardFormat("Rich Text Format"),Html=RegisterClipboardFormat("HTML Format"),
            Include=RegisterClipboardFormat("CanIncludeInClipboardHistory"),Cloud=RegisterClipboardFormat("CanUploadToCloudClipboard"),
            Copy=RegisterClipboardFormat("Preferred DropEffect");
        internal static readonly uint[] Private=new[]{"ExcludeClipboardContentFromMonitorProcessing","Clipboard Viewer Ignore",
            "Clipboard Monitor Ignore","DisableClipboardHistory","KeePassKPEntry","KeePassPassword","x-kde-passwordManagerHint",
            "org.nspasteboard.ConcealedType","org.nspasteboard.TransientType"}.Select(RegisterClipboardFormat).ToArray();
    }
    static readonly string[] ProtectedOwners={"keepass","1password","bitwarden","dashlane","nordpass","lastpass",
        "enpass","protonpass","keeperpasswordmanager","roboform"};
    static string Owner(){
        try{
            var owner=GetClipboardOwner();
            return WindowIdentity.ProcessName(owner==IntPtr.Zero?Desktop.GetForegroundWindow():owner)??"";
        }catch(Exception){return "";}
    }
    static byte[] Raw(uint format,int limit){
        if(format==0||!IsClipboardFormatAvailable(format))return null;
        var h=GetClipboardData(format);if(h==IntPtr.Zero)return null;
        ulong size=GlobalSize(h).ToUInt64();
        if(size==0||size>(ulong)limit)return null;
        var ptr=GlobalLock(h);if(ptr==IntPtr.Zero)return null;
        try{
            var raw=new byte[(int)size];
            Marshal.Copy(ptr,raw,0,raw.Length);return raw;
        }finally{GlobalUnlock(h);}
    }
    static string TextFormat(uint format,Encoding enc,int maxBytes){
        var data=Raw(format,maxBytes+16);
        if(data==null)return "";
        int end=0;
        if(enc==Encoding.Unicode){
            while(end+1<data.Length&&(data[end]!=0||data[end+1]!=0))end+=2;
        }else{
            end=Array.IndexOf(data,(byte)0);if(end<0)end=data.Length;
        }
        return end>maxBytes?"":enc.GetString(data,0,end);
    }
    static string[] Paths(){
        var drop=GetClipboardData(FileDrop);
        if(drop==IntPtr.Zero)return null;
        ulong length=GlobalSize(drop).ToUInt64();
        if(length<22||length>MaxPaths*32768UL*2+64)return null;
        uint count=DragQueryFile(drop,UInt32.MaxValue,null,0);
        if(count<1||count>MaxPaths)return null;
        var paths=new string[count];
        for(uint i=0;i<count;i++){
            uint size=DragQueryFile(drop,i,null,0);
            if(size<1||size>32767)return null;
            var name=new StringBuilder((int)size+1);
            if(DragQueryFile(drop,i,name,size+1)!=size)return null;
            paths[i]=name.ToString();
        }
        return paths;
    }
    internal static IslandClip Capture(){return CaptureIfAllowed(null);}
    internal static IslandClip CaptureIfAllowed(Predicate<IslandClip> ignored){
        if(!OpenClipboard(IntPtr.Zero))throw new ExternalException("剪贴板正忙");
        var item=new IslandClip();
        byte[] dib=null;
        try{
            if(Formats.Private.Any(f=>f==0||IsClipboardFormatAvailable(f)))return null;
            if(IsClipboardFormatAvailable(Formats.Include)){
                var flag=Raw(Formats.Include,64);
                if(flag==null||flag.Length<4||BitConverter.ToUInt32(flag,0)!=1)return null;
            }
            item.Source=Owner();
            string name=item.Source.Replace(" ","").Replace("-","");
            if(ProtectedOwners.Any(p=>name.StartsWith(p,StringComparison.OrdinalIgnoreCase))||ignored!=null&&ignored(item))return null;
            if(IsClipboardFormatAvailable(FileDrop)){
                item.Files=Paths();return Valid(item)?item:null;
            }
            item.Text=TextFormat(UnicodeText,Encoding.Unicode,MaxText*2);
            item.Html=TextFormat(Formats.Html,Encoding.UTF8,MaxRich);
            // RTF can contain arbitrary code-page escapes. Latin-1 is used as
            // a lossless byte container; it is never evaluated or rendered.
            item.Rtf=TextFormat(Formats.Rtf,Encoding.GetEncoding(28591),MaxRich);
            if(String.IsNullOrWhiteSpace(item.Text)){
                var png=Raw(Formats.Png,MaxImage)??Raw(Formats.MimePng,MaxImage);
                if(PngHeader(png))item.Png=PngContents(png);
                if(item.Png==null)dib=Raw(DibV5,MaxPixels*4+4096)??Raw(Dib,MaxPixels*4+4096);
            }
        }finally{CloseClipboard();}
        if(dib!=null)item.Png=FromDib(dib);
        if(item.Png!=null){
            if(Thumbnail(item,48)==null)return null;
            item.Html=item.Rtf=item.Text="";
        }
        return Valid(item)?item:null;
    }
    static IntPtr Prepare(uint format,byte[] data){
        if(format==0)throw new ExternalException("无法注册剪贴板格式");
        var h=GlobalAlloc(0x42,(UIntPtr)(uint)data.Length); // GMEM_MOVEABLE | GMEM_ZEROINIT
        if(h==IntPtr.Zero)throw new OutOfMemoryException();
        try{
            var p=GlobalLock(h);if(p==IntPtr.Zero)throw new ExternalException();
            try{Marshal.Copy(data,0,p,data.Length);}finally{GlobalUnlock(h);}
            return h;
        }catch{GlobalFree(h);throw;}
    }
    static void Offer(uint format,ref IntPtr memory){
        if(SetClipboardData(format,memory)==IntPtr.Zero)throw new ExternalException("无法复制此格式");
        memory=IntPtr.Zero; // Windows owns this handle after SetClipboardData.
    }
    internal static uint Write(IslandClip item,bool plain){
        if(!Valid(item))throw new InvalidDataException("无效的剪贴条目");
        var data=new List<KeyValuePair<uint,byte[]>>();
        Action<uint,byte[]> add=(format,payload)=>data.Add(new KeyValuePair<uint,byte[]>(format,payload));
        string text=item.Text;
        if(item.Files!=null&&item.Files.Length>0){
            if(plain)text=String.Join(Environment.NewLine,item.Files);
            else{
                var names=Encoding.Unicode.GetBytes(String.Join("\0",item.Files)+"\0\0");
                var drop=new byte[20+names.Length];drop[0]=20;drop[16]=1; // DROPFILES, fWide
                Buffer.BlockCopy(names,0,drop,20,names.Length);
                add(FileDrop,drop);add(Formats.Copy,BitConverter.GetBytes(1));
            }
        }else if(item.Png!=null){
            add(Formats.Png,item.Png);add(DibV5,ToDib(item.Png));
        }else if(!plain){
            if(!String.IsNullOrEmpty(item.Html))add(Formats.Html,Encoding.UTF8.GetBytes(item.Html+"\0"));
            if(!String.IsNullOrEmpty(item.Rtf))add(Formats.Rtf,Encoding.GetEncoding(28591).GetBytes(item.Rtf+"\0"));
        }
        if(!String.IsNullOrEmpty(text))add(UnicodeText,Encoding.Unicode.GetBytes(text+"\0"));
        if(data.Count==0)throw new InvalidDataException("没有可以复制的内容");
        // Replaying local history should not opt items into Windows cloud sync.
        add(Formats.Cloud,BitConverter.GetBytes(0));
        // SetClipboardData requires a valid owner HWND. A message-only window
        // keeps the previous app's focus and has no lifetime dependency on WPF.
        var handles=new IntPtr[data.Count];
        var owner=CreateWindowEx(0,"STATIC","",0,0,0,0,0,new IntPtr(-3),IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
        if(owner==IntPtr.Zero)throw new ExternalException("无法打开剪贴板");
        try{
            // Finish allocation before clearing the user's original clipboard.
            for(int i=0;i<data.Count;i++)handles[i]=Prepare(data[i].Key,data[i].Value);
            if(!OpenClipboard(owner))throw new ExternalException("剪贴板正忙");
            try{
                if(!EmptyClipboard())throw new ExternalException("无法写入剪贴板");
                for(int i=0;i<data.Count;i++)Offer(data[i].Key,ref handles[i]);
                return Desktop.GetClipboardSequenceNumber();
            }finally{CloseClipboard();}
        }finally{
            foreach(var h in handles)if(h!=IntPtr.Zero)GlobalFree(h);
            DestroyWindow(owner);
        }
    }

    static bool SizeAllowed(int w,int h){
        return w>0&&w<=MaxDimension&&h>0&&h<=MaxDimension&&(long)w*h<=MaxPixels;
    }
    internal static int Dimension(byte[] b,int p){return (b[p]<<24)|(b[p+1]<<16)|(b[p+2]<<8)|b[p+3];}
    static bool PngHeader(byte[] bytes){
        return bytes!=null&&bytes.Length>=33&&Dimension(bytes,0)==unchecked((int)0x89504e47)
            &&Dimension(bytes,4)==0x0d0a1a0a&&Dimension(bytes,8)==13&&Dimension(bytes,12)==0x49484452
            &&SizeAllowed(Dimension(bytes,16),Dimension(bytes,20));
    }
    // GlobalSize may include allocator padding after IEND. Exclude that tail
    // from both storage and deduplication.
    static byte[] PngContents(byte[] png){
        for(int offset=8;offset<=png.Length-12;){
            int size=Dimension(png,offset);
            if(size<0||size>png.Length-offset-12)return null;
            if(size==0&&Dimension(png,offset+4)==0x49454e44){
                if(offset+12!=png.Length)Array.Resize(ref png,offset+12);
                return png;
            }
            offset+=size+12;
        }
        return null;
    }
    static BitmapSource ReadPng(byte[] png,int width){
        if(!PngHeader(png))throw new InvalidDataException();
        using(var stream=new MemoryStream(png,false)){
            var image=new BitmapImage();
            image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
            image.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
            image.StreamSource=stream;
            int w=Dimension(png,16),h=Dimension(png,20);
            if(width>0&&Math.Max(w,h)>width){
                if(w>=h)image.DecodePixelWidth=width;
                else image.DecodePixelHeight=width;
            }
            image.EndInit();image.Freeze();return image;
        }
    }
    internal static ImageSource Thumbnail(IslandClip item,int width){
        if(item==null||item.Png==null)return null;
        try{return ReadPng(item.Png,Math.Max(1,width));}catch(Exception){return null;}
    }
    // Stack PNGs without accessing the file system or decoding linked content.
    internal static byte[] StackImages(IslandClip[] entries){
        try{
            int width=entries.Max(x=>Dimension(x.Png,16)),height=entries.Sum(x=>Dimension(x.Png,20));
            if(!SizeAllowed(width,height))return null;
            var result=new WriteableBitmap(width,height,96,96,PixelFormats.Bgra32,null);
            int top=0;
            foreach(var entry in entries){
                BitmapSource image=ReadPng(entry.Png,0);
                if(image.Format!=PixelFormats.Bgra32)image=new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0);
                int stride=image.PixelWidth*4;
                var line=new byte[stride*Math.Min(image.PixelHeight,64)];
                for(int y=0;y<image.PixelHeight;y+=64){
                    int count=Math.Min(64,image.PixelHeight-y);
                    image.CopyPixels(new System.Windows.Int32Rect(0,y,image.PixelWidth,count),line,stride,0);
                    result.WritePixels(new System.Windows.Int32Rect((width-image.PixelWidth)/2,top+y,image.PixelWidth,count),line,stride,0);
                }
                top+=image.PixelHeight;
            }
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(result));
            using(var stream=new MemoryStream()){encoder.Save(stream);return stream.Length<=MaxImage?stream.ToArray():null;}
        }catch(Exception){return null;}
    }
    static byte[] ToDib(byte[] png){
        var original=ReadPng(png,0);
        BitmapSource image=original.Format==PixelFormats.Bgra32?original:
            new FormatConvertedBitmap(original,PixelFormats.Bgra32,null,0);
        int width=image.PixelWidth,height=image.PixelHeight,stride=width*4;
        var result=new byte[124+stride*height];
        using(var w=new BinaryWriter(new MemoryStream(result))){
            w.Write(124);w.Write(width);w.Write(-height); // top-down BITMAPV5HEADER
            w.Write((ushort)1);w.Write((ushort)32);w.Write(3);w.Write(stride*height);
            w.BaseStream.Position=40;
            w.Write(0x00ff0000);w.Write(0x0000ff00);w.Write(0x000000ff);w.Write(0xff000000u);
            w.Write(0x73524742);w.BaseStream.Position=108;w.Write(4);
        }
        image.CopyPixels(System.Windows.Int32Rect.Empty,result,stride,124);
        return result;
    }
    static byte[] FromDib(byte[] data){
        try{
            if(data.Length<40)return null;
            int head=BitConverter.ToInt32(data,0),w=BitConverter.ToInt32(data,4);
            int signed=BitConverter.ToInt32(data,8);
            if((head!=40&&head!=52&&head!=56&&head!=108&&head!=124)||data.Length<head||
                signed==Int32.MinValue||!SizeAllowed(w,Math.Abs(signed))||BitConverter.ToUInt16(data,12)!=1)return null;
            int h=Math.Abs(signed),bits=BitConverter.ToUInt16(data,14),mode=BitConverter.ToInt32(data,16);
            if((bits!=24&&bits!=32)||(mode!=0&&mode!=3&&mode!=6))return null;
            int off=head;
            if(mode==3||mode==6){
                if(head==40)off+=mode==6?16:12;
                if(data.Length<off||BitConverter.ToUInt32(data,40)!=0x00ff0000||
                    BitConverter.ToUInt32(data,44)!=0x0000ff00||BitConverter.ToUInt32(data,48)!=0x000000ff)return null;
            }
            int used=BitConverter.ToInt32(data,32);
            if(used<0||used>256)return null;
            off+=used*4;
            int stride=((w*(bits/8)+3)&~3);
            if(data.Length-off<h*stride)return null;
            bool alpha=bits==32&&off>=56&&head>=56&&BitConverter.ToUInt32(data,52)==0xff000000;
            if(bits==32&&!alpha){
                // BI_RGB has a reserved byte. A zero byte in every pixel usually
                // comes from an opaque screenshot, not a transparent image.
                for(int n=off+3;n<off+h*stride;n+=4)if(data[n]!=0){alpha=true;break;}
            }
            // Reuse the native-copy buffer so a 4K capture does not allocate a
            // second full-sized pixel array solely for orientation changes.
            Buffer.BlockCopy(data,off,data,0,h*stride);
            if(signed>0){
                var temp=new byte[stride];
                for(int y=0;y<h/2;y++){
                    int upper=y*stride,lower=(h-1-y)*stride;
                    Buffer.BlockCopy(data,upper,temp,0,stride);
                    Buffer.BlockCopy(data,lower,data,upper,stride);
                    Buffer.BlockCopy(temp,0,data,lower,stride);
                }
            }
            var format=bits==24?PixelFormats.Bgr24:alpha?PixelFormats.Bgra32:PixelFormats.Bgr32;
            var source=BitmapSource.Create(w,h,96,96,format,null,data,stride);
            using(var encoded=new MemoryStream()){
                var writer=new PngBitmapEncoder();writer.Frames.Add(BitmapFrame.Create(source));writer.Save(encoded);
                return encoded.Length>MaxImage?null:encoded.ToArray();
            }
        }catch(Exception){return null;}
    }
}
