using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// QA only. The build under test is loaded as an assembly, not started as a shell.
static class FeedsCheck
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static Assembly app;
    static string root;
    static int pass,failed;
    static readonly Dictionary<string,object> events=new Dictionary<string,object>();
    static Type Target(string name){return app.GetType(name,true);}
    static object Call(object obj,string name,params object[] args){
        return (obj as Type??obj.GetType()).GetMethod(name,All).Invoke(obj is Type?null:obj,args);
    }
    static object Field(object obj,string name){
        return (obj as Type??obj.GetType()).GetField(name,All).GetValue(obj is Type?null:obj);
    }
    static string Text(object obj,string name){return Field(obj,name) as string;}
    static IDisposable Create(string type,params object[] args){
        return (IDisposable)Activator.CreateInstance(Target(type),All & ~BindingFlags.Static,null,args,null);
    }
    static void Capture(object value){events[Text(value,"Id")]=value;}
    static IDisposable Make(string type){
        return Create(type,new Action<object>(Capture),new Action<string>(id=>events.Remove(id)),new Func<string,bool>(id=>true));
    }
    static void Test(string label,Action run){
        try{run();}catch(Exception ex){
            ex=ex.GetBaseException();Console.WriteLine("FAIL "+label+" "+ex.GetType().Name+" "+ex.Message+" "+ex.StackTrace);
            failed++;
        }
    }
    static void Check(bool ok,string label){
        if(!ok)throw new Exception(label);
        Console.WriteLine("PASS "+label);pass++;
    }
    static void Pump(Func<bool> done,int ms){
        var frame=new DispatcherFrame();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};
        var watch=Stopwatch.StartNew();
        timer.Tick+=delegate{if(done()||watch.ElapsedMilliseconds>=ms)frame.Continue=false;};
        timer.Start();
        try{Dispatcher.PushFrame(frame);}finally{timer.Stop();}
    }

    static void BatteryNotices(){
        var t=Target("PointerOverlayRefresh");
        Func<string,string,string[],bool> battery=(appName,id,lines)=>(bool)Call(t,"BatteryNotice",appName,id,lines);
        string[] toast={"蓝牙","键盘电池电量不足","请尽快充电"};
        Check(battery(null,null,toast),"native Bluetooth keyboard low battery toast");
        Check(battery("Windows","Windows.SystemToast.Bluetooth",new[]{"电量过低"}),"Bluetooth source from listener");
        Check(battery("Bluetooth",null,new[]{"Low battery"})&&
            battery(null,null,new[]{"藍牙","鍵盤電量不足"}),"localized peripheral battery toasts");
        Check(!battery(null,null,new[]{"蓝牙","设备已连接"})&&!battery("Windows",null,new[]{"电脑电池电量不足"}),
            "unrelated battery and pairing notices excluded");
        Check(!(bool)Call(t,"DriverNotice","蓝牙",null,toast,IntPtr.Zero),
            "battery toast retains its original notification and actions");
        Check((bool)Call(t,"DriverNotice","Logitech G HUB",null,new[]{"DPI 1600"},IntPtr.Zero),
            "DPI notices still use the original driver path");
    }
    static void Metrics(){
        using(var meter=Create("IslandMetrics")){
            Check(Call(meter,"Hardware",true)==null&&Call(meter,"Network",true)==null,"first sample withheld");
            Thread.Sleep(1350);
            var system=Call(meter,"Hardware",true);
            var net=Call(meter,"Network",true);
            var title=Text(system,"Title");
            var ram=Text(system,"Subtitle");
            var cpu=(double)Field(system,"Progress");
            Check(cpu>=0&&cpu<=1&&ram.Contains("%"),title+" / "+ram);
            Check(Text(net,"Title").EndsWith("/s")&&Text(net,"Subtitle").EndsWith("/s"),
                Text(net,"Title")+" / "+Text(net,"Subtitle"));
            Call(meter,"Hardware",false);Call(meter,"Network",false);
            Check(!(bool)meter.GetType().GetProperty("Active",All).GetValue(meter,null),"sampling stopped");
            Check(Regex.IsMatch(title,@"GPU \d+%"),"GPU actual engine sample");
        }
    }
    static void Downloads(){
        var rx=(Regex)Field(Target("IslandTransfers"),"Percent");
        Check(rx.Match("已完成 37%").Groups[1].Value=="37"&&rx.Match("79％ complete").Groups[1].Value=="79"
            &&!rx.IsMatch("Preparing..."),"Explorer title parser, no actual customer transfer accessed");
        string folder=Path.Combine(root,"downloads");Directory.CreateDirectory(folder);
        using(var instance=Create("IslandTransfers")){
            Call(instance,"Watch",folder);
            var watcher=(FileSystemWatcher)Field(instance,"watcher");
            Check(watcher!=null&&watcher.Path==folder,"watcher bound only to QA directory");
            foreach(var ext in new[]{".crdownload",".part",".download"}){
                string path=Path.Combine(folder,"fixture"+ext);
                File.WriteAllText(path,"test");Thread.Sleep(170);
                Check(Call(instance,"Download",true)==null,ext+" ignore inactive file");
                File.AppendAllText(path,new string('x',12000));Thread.Sleep(70);
                var item=Call(instance,"Download",true);
                Check(item!=null&&Text(item,"Id")=="download"&&Text(item,"Compact").Contains("KB")&&Field(item,"Progress")==null,
                    ext+" byte amount, no invented percentage");
                File.WriteAllText(path,"");
                Check(Call(instance,"Download",true)==null,ext+" reset clears status");
            }
            Call(instance,"Download",false);
            Check(Field(instance,"watcher")==null,"download watcher stopped");
        }
    }
    static void Live(){
        var t=Target("IslandLive");
        foreach(var sample in new[]{"骑手已接单|配送动态","司机已到达|行程动态","开始登机|航班动态","全场比分 3:2|赛事比分",
                                    "训练已开始|运动记录","QA|手机消息"}){
            var parts=sample.Split('|');
            var item=Call(t,"FromNotice",parts[0]=="QA"?"手机连接":"测试",parts[0],null);
            Check(item!=null&&Text(item,"Compact")==parts[1]&&Text(item,"Color").Length==7,parts[1]);
        }
        Check(Call(t,"FromNotice","测试","hello",null)==null,"unrelated chat ignored");
        var fixture=Path.Combine(root,"LiveActivity.json");
        var live=Activator.CreateInstance(t,true);
        t.GetField("path",All).SetValue(live,fixture);
        Check((string)Field(live,"path")==fixture,"JSON test path isolated");
        File.WriteAllText(fixture,@"{""type"":""ride"",""title"":""QA"",""compact"":""3 min"",""progress"":0.68,""ttl"":60}",new UTF8Encoding(true));
        var row=Call(live,"Read",true);
        Check(row!=null&&(double)Field(row,"Progress")==.68&&Text(row,"Compact")=="3 min"&&Field(row,"Open")==null,"local activity progress, BOM, no command execution");
        File.SetLastWriteTimeUtc(fixture,DateTime.UtcNow.AddMinutes(-5));
        Check(Call(live,"Read",true)==null,"expired local activity removed");
        File.WriteAllText(fixture,new string('x',5000));
        Check(Call(live,"Read",true)==null,"oversized local activity ignored");
        // Synchronous notification test. Never let the feed timer poll the real profile.
        using(var feeds=Make("IslandFeeds")){
            ((DispatcherTimer)Field(feeds,"timer")).Stop();
            bool opened=false;
            Call(feeds,"Observe","手机连接","测试",new Action(()=>opened=true));
            ((Action)Field(events["live"],"Open"))();
            Call(feeds,"ForgetNotice");
            Check(opened&&!events.ContainsKey("live")&&Field(feeds,"notification")==null,"action callback, then privacy clear");
        }
    }

    static IEnumerable<T> Desc<T>(DependencyObject node) where T:DependencyObject {
        if(node is T)yield return (T)node;
        foreach(var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
            foreach(var match in Desc<T>(child))yield return match;
    }
    static string Caption(Button b){return ((TextBlock)b.Content).Text;}
    static Button Find(DependencyObject view,string title){
        return Desc<Button>(view).First(b=>b.ToolTip as string==title);
    }
    static void Click(Button b){
        if(!b.IsEnabled||b.ToolTip as string=="设为壁纸"||b.ToolTip as string=="选择图片")
            throw new Exception("Unexpected or prohibited button");
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    static Border Page(object desk,string id){
        var page=(Border)Call(desk,"Page",id);
        page.Measure(new Size(368,1000));
        Check(page.DesiredSize.Width==368&&page.DesiredSize.Height<=310,id+" "+page.DesiredSize);
        page.Arrange(new Rect(page.DesiredSize));page.UpdateLayout();
        return page;
    }
    static Button WeatherButton(Border page,string title){
        return Desc<Button>(page).FirstOrDefault(b=>AutomationProperties.GetName(b)==title);
    }
    static void WeatherClick(Border page,string title){
        var button=WeatherButton(page,title);
        if(button==null)throw new Exception("Missing weather action "+title);
        Click(button);
    }
    static void SearchWeather(Border page,string term){
        Desc<TextBox>(page).Single().Text=term;
        WeatherClick(page,"查询");
    }
    static void OnlineWeather(){
        using(var desk=Make("IslandDesk")){
            events.Remove("weather");
            var page=Page(desk,"weather");
            SearchWeather(page,"上海");
            Pump(()=>Field(desk,"request")==null,18000);
            Check(events.ContainsKey("weather"),"Open-Meteo real request for Shanghai");
            var weather=Field(desk,"lastWeather");
            var daily=weather.GetType().GetProperty("daily",All).GetValue(weather,null);
            Check(((Array)daily.GetType().GetProperty("weather_code",All).GetValue(daily,null)).Length==3&&
                Desc<TextBlock>(page).Any(x=>x.Text.StartsWith("后天")),"three-day forecast rendered");
            Check((int)Field(events["weather"],"Seconds")==8,"8-second weather card");
        }
    }

    // These callbacks replace both network and Windows location, including on re-open.
    sealed class WeatherFixture{
        public int Fetches,Locations,Prompts;
        public bool Denied=true;
        public string DeviceQuery;
        public readonly TaskCompletionSource<string> Slow=new TaskCompletionSource<string>();
        public readonly TaskCompletionSource<CancellationToken> Started=new TaskCompletionSource<CancellationToken>();
        public static string Forecast(int degrees){
            return @"{""current"":{""temperature_2m"":"+degrees+@",""weather_code"":1,""is_day"":1,""time"":""2026-04-21T12:00"",
                ""relative_humidity_2m"":70,""wind_speed_10m"":10,""apparent_temperature"":19},
                ""daily"":{""weather_code"":[1,2,3],""temperature_2m_min"":[9,10,11],""temperature_2m_max"":[29,30,31]}}";
        }
        static string City(string name,string province,string latitude,string longitude){
            return @"{""name"":"""+name+@""",""country"":""中国"",""admin1"":"""+province+@""",""latitude"":"+latitude+@",""longitude"":"+longitude+"}";
        }
        Task<string> Fetch(string url,CancellationToken cancel){
            Interlocked.Increment(ref Fetches);
            if(url.Contains("/v1/search")){
                string term=Uri.UnescapeDataString(Regex.Match(url,@"[?&]name=([^&]+)").Groups[1].Value);
                string matches=term=="南昌"?City(term,"江西","28.68","115.89"):
                    term=="杭州"?City(term,"浙江","30.25","120.15"):
                    term=="上海"?City(term,"上海","31.23","121.47"):
                    term=="鼓楼"?City(term,"福建","26.08","119.30")+","+City(term,"江苏","32.05","118.77"):"";
                return Task.FromResult(@"{""results"":["+matches+"]}");
            }
            if(url.Contains("/v1/forecast")){
                if(url.Contains("latitude=28."))return Task.FromResult(Forecast(18));
                if(url.Contains("latitude=30."))return Task.FromResult(Forecast(24));
                if(url.Contains("latitude=26."))return Task.FromResult(Forecast(22));
                if(url.Contains("latitude=32."))return Task.FromResult(Forecast(16));
                if(url.Contains("latitude=39.")){
                    DeviceQuery=new Uri(url).Query;
                    return Task.FromResult(Forecast(27));
                }
                if(url.Contains("latitude=31.")){
                    Started.TrySetResult(cancel);
                    return Slow.Task; // Deliver late even after cancellation.
                }
            }
            throw new InvalidOperationException("Unknown weather fixture URL");
        }
        Task<double[]> Locate(bool prompt,CancellationToken cancel){
            Interlocked.Increment(ref Locations);
            if(prompt)Interlocked.Increment(ref Prompts);
            if(Denied)throw new UnauthorizedAccessException("未获定位权限");
            return Task.FromResult(new[]{39.91634,116.40317});
        }
        public Border Open(IDisposable desk){
            desk.GetType().GetField("WeatherFetch",All).SetValue(desk,new Func<string,CancellationToken,Task<string>>(Fetch));
            desk.GetType().GetField("WeatherLocation",All).SetValue(desk,new Func<bool,CancellationToken,Task<double[]>>(Locate));
            var page=Page(desk,"weather");
            ((FrameworkElement)page.Child).RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Wait(desk);
            return page;
        }
    }
    static void Wait(IDisposable desk){
        Func<bool> idle=()=>Field(desk,"request")==null&&Field(desk,"localRequest")==null;
        Pump(idle,3000);
        if(!idle())throw new TimeoutException("Weather requests did not settle");
    }
    static bool Degrees(Border page,int value){
        return Desc<TextBlock>(page).Any(x=>x.Text==value+"°");
    }
    static void OfflineWeather(){
        var mock=new WeatherFixture();
        using(var desk=Make("IslandDesk")){
            var page=mock.Open(desk);
            Check(mock.Fetches==0&&mock.Locations==0,"first visit waits for local city or permission");
            SearchWeather(page,"A");Wait(desk);
            Check(mock.Fetches==0,"short city rejected locally");
            WeatherClick(page,"使用定位");Wait(desk);
            Check(mock.Locations==1&&mock.Prompts==1&&mock.Fetches==0,"denied location does not send coordinates");
            SearchWeather(page,"南昌");Wait(desk);
            Check(Degrees(page,18)&&Desc<TextBlock>(page).Any(t=>t.Text.StartsWith("后天")),"manual search after permission denial and three-day forecast");
            WeatherClick(page,"设为本地");Wait(desk);
            SearchWeather(page,"杭州");Wait(desk);
            Check(Degrees(page,24)&&Desc<TextBlock>(WeatherButton(page,"返回本地")).Any(t=>t.Text.Contains("南昌")&&t.Text.Contains("18°")),
                "local weather remains visible when previewing another city");
            WeatherClick(page,"不添加");Wait(desk);
            Check(Degrees(page,18),"discard preview restores home");
            WeatherClick(page,"我的城市");
            Check(WeatherButton(page,"查看 杭州")==null,"discarded preview not in saved cities");
        }
        using(var desk=Make("IslandDesk")){
            var page=mock.Open(desk);
            Check(Degrees(page,18)&&mock.Locations==1,"reopen restores manual home without retrying denied location");
            desk.GetType().GetProperty("Navigate",All).SetValue(desk,new Action<string>(id=>page=Page(desk,id)),null);
            SearchWeather(page,"杭州");Wait(desk);
            var openPreview=(Action)Field(events["weather"],"Open");
            page=mock.Open(desk);
            Check(Degrees(page,18),"ordinary open after search keeps the local forecast");
            openPreview();Wait(desk);
            Check(Degrees(page,24)&&WeatherButton(page,"添加城市")!=null,"weather activity reopens its own unsaved city");
            WeatherClick(page,"添加城市");Wait(desk);
        }
        using(var desk=Make("IslandDesk")){
            var page=mock.Open(desk);
            Check(Degrees(page,18),"saving another city does not replace home");
            WeatherClick(page,"我的城市");
            WeatherClick(page,"查看 杭州");Wait(desk);
            Check(Degrees(page,24)&&WeatherButton(page,"已添加")!=null&&WeatherButton(page,"添加城市")==null,"saved city survives reopen without duplicate add action");
            WeatherClick(page,"返回本地");Wait(desk);
            Check(Degrees(page,18),"return to local forecast");
            WeatherClick(page,"我的城市");
            WeatherClick(page,"移除 杭州");Wait(desk);
        }
        using(var desk=Make("IslandDesk")){
            var page=mock.Open(desk);
            WeatherClick(page,"我的城市");
            Check(WeatherButton(page,"查看 杭州")==null,"removal survives reopen");
        }
        using(var desk=Make("IslandDesk")){
            var page=mock.Open(desk);
            SearchWeather(page,"鼓楼");Wait(desk);
            Check(Degrees(page,22),"preview first matching place");
            WeatherClick(page,"同名地点");
            WeatherClick(page,"鼓楼 · 江苏 · 中国");Wait(desk);
            Check(Degrees(page,16),"choose a different region for a shared name");
            try{
                SearchWeather(page,"上海");
                Pump(()=>mock.Started.Task.IsCompleted,3000);
                Check(mock.Started.Task.IsCompleted,"first search in flight");
                SearchWeather(page,"杭州");Wait(desk);
                Check(mock.Started.Task.Result.IsCancellationRequested&&Degrees(page,24),"new search cancels earlier request");
            }finally{mock.Slow.TrySetResult(WeatherFixture.Forecast(33));}
            Pump(()=>Degrees(page,33),200);
            Check(Degrees(page,24)&&!Degrees(page,33),"late response cannot overwrite latest preview");
            WeatherClick(page,"不添加");Wait(desk);
            mock.Denied=false;
            WeatherClick(page,"位置设置");
            WeatherClick(page,"使用定位");Wait(desk);
            Check(mock.Locations==2&&mock.Prompts==2&&Degrees(page,27),"opt in uses the simulated device location");
            Check(Regex.IsMatch(mock.DeviceQuery,@"[?&]latitude=39\.9(&|$)")&&Regex.IsMatch(mock.DeviceQuery,@"[?&]longitude=116\.4(&|$)"),
                "device coordinates rounded to a tenth of a degree before forecasting");
            string prefs=(string)Call(Target("IslandOptions"),"Read","WeatherCitiesV1","");
            Check(!prefs.Contains("39.9")&&!prefs.Contains("116.4"),"neither exact nor rounded device coordinates saved");
        }
        using(var desk=Make("IslandDesk")){
            var page=mock.Open(desk);
            Check(mock.Locations==3&&mock.Prompts==2&&Degrees(page,27),"automatic refresh does not prompt for location");
            mock.Denied=true;
            int before=mock.Fetches;
            WeatherClick(page,"刷新");Wait(desk);
            Check(mock.Fetches==before&&!Degrees(page,27)&&Field(desk,"localPlace")==null&&Field(desk,"localWeather")==null,
                "revocation clears the prior device fix without sending another forecast request");
            WeatherClick(page,"位置设置");
            WeatherClick(page,"关闭定位");Wait(desk);
            Check(Degrees(page,18),"turning off location restores manual home");
        }
        using(var desk=Make("IslandDesk")){
            var page=mock.Open(desk);
            int before=mock.Fetches;
            WeatherClick(page,"刷新");Wait(desk);
            Check(mock.Locations==4&&mock.Fetches>before&&Degrees(page,18),"reopen and refresh respect location opt-out");
        }
    }

    // Override only this QA process's HKCU. Never open the actual product preferences.
    // A brand-new volatile branch is removed after all test handles close.
    [DllImport("advapi32.dll")] static extern int RegOverridePredefKey(IntPtr root,IntPtr replacement);
    static void IsolatedSettings(bool online){
        IntPtr hkcu=new IntPtr(unchecked((int)0x80000001));
        string branch=@"Software\Chino-Island-Fixture-"+Guid.NewGuid().ToString("N");
        string path=@"Software\LumaDock\Island";
        using(var isolated=Registry.CurrentUser.CreateSubKey(branch,RegistryKeyPermissionCheck.ReadWriteSubTree,RegistryOptions.Volatile)){
            var key=isolated;
            var temporary=new List<RegistryKey>();
            foreach(var name in path.Split('\\')){
                key=key.CreateSubKey(name,RegistryKeyPermissionCheck.ReadWriteSubTree,RegistryOptions.Volatile);
                temporary.Add(key);
            }
            string token=Guid.NewGuid().ToString("N");
            key.SetValue("Isolated",token);
            try{
                int err=RegOverridePredefKey(hkcu,isolated.Handle.DangerousGetHandle());
                if(err!=0)throw new InvalidOperationException("Registry isolation unavailable "+err);
                Check((string)Call(Target("IslandOptions"),"Read","Isolated","")==token,"private volatile test preferences");
                if(online)Test("online weather",OnlineWeather);
                else Console.WriteLine("SKIP online weather (use -OnlineWeather)");
                Test("weather",OfflineWeather);
                Test("world",World);
                Test("wallpaper",Wallpaper);
            }finally{
                if(RegOverridePredefKey(hkcu,IntPtr.Zero)!=0)throw new InvalidOperationException("Registry isolation restore failed");
                for(int i=temporary.Count-1;i>=0;i--)temporary[i].Dispose();
                isolated.DeleteSubKey(path);
                isolated.DeleteSubKey(@"Software\LumaDock");
                isolated.DeleteSubKey("Software");
            }
        }
        Registry.CurrentUser.DeleteSubKey(branch);
        Check(true,"volatile fixture removed");
    }
    static void World(){
        using(var desk=Make("IslandDesk")){
            var page=Page(desk,"world");
            var panel=(FrameworkElement)page.Child;
            panel.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            var ticker=(DispatcherTimer)Field(desk,"clock");
            Check(ticker!=null&&ticker.IsEnabled,"world timer started");
            var toggle=Find(page,"选择城市");Click(toggle);
            Click(Desc<Button>(panel).First(b=>Caption(b).StartsWith("+  东京")));
            Click(toggle);
            var tokyo=TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow,TimeZoneInfo.FindSystemTimeZoneById("Tokyo Standard Time")).ToString("HH:mm");
            Check(Desc<TextBlock>(panel).Any(t=>t.Text=="东京")&&Desc<TextBlock>(panel).Any(t=>t.Text==tokyo),"Tokyo city clock and UTC conversion");
            Click(toggle);Click(Desc<Button>(panel).First(b=>Caption(b).StartsWith("✓  东京")));Click(toggle);
            Check(!Desc<TextBlock>(panel).Any(t=>t.Text=="东京"),"city removed");
            panel.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            Check(!ticker.IsEnabled,"timer released");
        }
    }
    static string Picture(string name,int w,int h,BitmapEncoder encoder){
        string path=Path.Combine(root,name);
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,new byte[w*h*4],w*4)));
        using(var stream=File.Create(path))encoder.Save(stream);
        return path;
    }
    static void Wallpaper(){
        string a=Picture("wide.png",1600,500,new PngBitmapEncoder());
        string b=Picture("narrow.bmp",16,5120,new BmpBitmapEncoder());
        string c=Picture("test.jpg",1000,700,new JpegBitmapEncoder());
        foreach(string p in new[]{a,b,c}){
            var img=(BitmapImage)Call(Target("IslandDesk"),"Preview",p);
            using(var probe=File.Open(p,FileMode.Open,FileAccess.Read,FileShare.None))
                Check(img.IsFrozen&&img.PixelHeight<=480&&img.PixelWidth<=680,"preview released "+Path.GetExtension(p)+" "+img.PixelWidth+"x"+img.PixelHeight);
        }
        using(var desk=Make("IslandDesk")){
            var opts=Target("IslandOptions");
            Call(opts,"Save","WallpaperStars",a+"|"+b);
            Check((string)Call(opts,"Read","WallpaperStars","")==a+"|"+b,"seed only fixture paths");
            var view=Page(desk,"wallpaper");
            var apply=Find(view,"设为壁纸");var star=Find(view,"收藏");
            Pump(()=>apply.IsEnabled,3000);
            Check(apply.IsEnabled&&Caption(star)=="取消收藏","fixture preview displayed, apply not clicked");
            Click(Find(view,"下一张收藏"));Pump(()=>apply.IsEnabled,3000);
            Check(Desc<TextBlock>(view).Any(t=>t.Text=="narrow.bmp"),"next favorite");
            Click(star);
            Check((string)Call(opts,"Read","WallpaperStars","")==a,"unfavorite preserved fixture source");
            Click(star);
            Check((string)Call(opts,"Read","WallpaperStars","")==a+"|"+b&&!events.ContainsKey("wallpaper"),"favorite restored without applying wallpaper");
        }
    }
    [STAThread] static int Main(string[] args){
        Console.OutputEncoding=new UTF8Encoding(false);
        root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"run-"+Guid.NewGuid().ToString("N").Substring(0,8));
        Directory.CreateDirectory(root);
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        app=Assembly.LoadFrom(args[0]);
        Test("battery notices",BatteryNotices);
        Test("metrics",Metrics);Test("downloads",Downloads);Test("live",Live);
        Test("private preferences",()=>IsolatedSettings(args.Length>1&&args[1]=="online"));
        Console.WriteLine("SUMMARY PASS="+pass+" FAIL="+failed);
        return failed==0?0:1;
    }
}
