using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Windows.Media;
using Windows.Media.Playback;
using Windows.Media.Control;
using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

// A private, silent SMTC source. No media file, output change or global media key.
internal static class IslandMediaTests {
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static readonly string Token="Chino test "+Guid.NewGuid().ToString("N");
    static volatile string button;
    static long seekTicks=-1;
    static Window island;
    static object Get(string name){return island.GetType().GetField(name,Flags).GetValue(island);}
    static object Call(string name,params object[] args){return island.GetType().GetMethod(name,Flags).Invoke(island,args);}
    static void Require(bool ok,string why){if(!ok)throw new Exception(why);}
    static async Task Until(Func<bool> ready,string reason){
        for(int i=0;i<90;i++){if(ready())return;await Task.Delay(35);}
        throw new Exception(reason+" (received "+button+")");
    }
    static Task<T> Read<T>(Assembly app,Windows.Foundation.IAsyncOperation<T> op){
        var method=app.GetType("Desktop",true).GetMethod("Result",BindingFlags.NonPublic|BindingFlags.Static);
        return (Task<T>)method.MakeGenericMethod(typeof(T)).Invoke(null,new object[]{op,60});
    }
    static async Task Verify(Assembly app){
        var manager=await Read<GlobalSystemMediaTransportControlsSessionManager>(app,GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
        using(var fixture=new MediaPlayer()){
            fixture.IsMuted=true;
            fixture.CommandManager.IsEnabled=false;
            var control=fixture.SystemMediaTransportControls;
            control.ButtonPressed+=(s,e)=>{button=e.Button.ToString();};
            control.PlaybackPositionChangeRequested+=(s,e)=>Interlocked.Exchange(ref seekTicks,e.RequestedPlaybackPosition.Ticks);
            try{
                control.IsEnabled=true;
                control.IsPlayEnabled=control.IsPauseEnabled=control.IsPreviousEnabled=control.IsNextEnabled=true;
                var display=control.DisplayUpdater;
                display.Type=MediaPlaybackType.Music;
                display.MusicProperties.Title=Token;
                display.MusicProperties.Artist="Chino";
                display.Update();
                control.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties{
                    StartTime=TimeSpan.Zero,EndTime=TimeSpan.FromMinutes(4),Position=TimeSpan.FromSeconds(30),
                    MinSeekTime=TimeSpan.Zero,MaxSeekTime=TimeSpan.FromMinutes(4)});
                control.PlaybackStatus=MediaPlaybackStatus.Playing;
                Session own=null;
                for(int i=0;i<25&&own==null;i++){
                    await Task.Delay(120);
                    foreach(var s in manager.GetSessions()){
                        if(s.SourceAppUserModelId.IndexOf("ChinoMediaTest",StringComparison.OrdinalIgnoreCase)<0)continue;
                        if((await Read<GlobalSystemMediaTransportControlsSessionMediaProperties>(app,s.TryGetMediaPropertiesAsync())).Title==Token){own=s;break;}
                    }
                }
                Require(own!=null,"Windows did not expose the test session");
                island=(Window)Activator.CreateInstance(app.GetType("Island",true),Flags,null,new object[]{false},null);
                await (Task)Call("ReadSession",own);
                Require(Get("currentSession")==own&&((TextBlock)Get("song")).Text==Token&&((TextBlock)Get("artist")).Text=="Chino","metadata");
                Require((bool)Get("playing")&&(bool)Get("hasMedia"),"playing state");
                Console.WriteLine("PASS Windows SMTC discovery, title, artist, playback state");
                foreach(string wanted in new[]{"Pause","Play","Previous","Next"}){
                    Require(Get("currentSession")==own,"session changed");
                    button=null;
                    if(wanted=="Play"){
                        control.PlaybackStatus=MediaPlaybackStatus.Paused;
                        await Until(()=>own.GetPlaybackInfo().PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused,"pause acknowledged");
                        Call("SetMode",true,false);
                    }
                    if(wanted=="Previous"){
                        control.PlaybackStatus=MediaPlaybackStatus.Playing;
                        await Until(()=>own.GetPlaybackInfo().PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,"play acknowledged");
                        Call("SetMode",true,true);
                    }
                    Call("Transport",wanted=="Previous"?-1:wanted=="Next"?1:0);
                    await Until(()=>button==wanted&&!(bool)Get("commandPending"),wanted);
                    Console.WriteLine("PASS Windows SMTC "+wanted);
                }
                Require(Get("currentSession")==own&&(bool)Get("canSeek"),"seek not supported");
                Call("Seek",0.5);
                await Until(()=>Interlocked.Read(ref seekTicks)==TimeSpan.FromSeconds(120).Ticks&&!(bool)Get("commandPending"),"seek response");
                Console.WriteLine("PASS Windows SMTC 50% seek on four-minute timeline");
            }finally{
                if(island!=null)island.Close();
                control.PlaybackStatus=MediaPlaybackStatus.Closed;
                control.IsEnabled=false;
            }
        }
    }
    [STAThread] static int Main(string[] args){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        var task=Verify(Assembly.LoadFrom(args[0]));
        var frame=new DispatcherFrame();
        task.ContinueWith(t=>frame.Continue=false,TaskScheduler.FromCurrentSynchronizationContext());
        Dispatcher.PushFrame(frame);
        try{task.GetAwaiter().GetResult();return 0;}
        catch(Exception e){Console.WriteLine(e);return 1;}
        finally{app.Shutdown();}
    }
}
