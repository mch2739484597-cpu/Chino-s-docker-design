using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

// Build in a temporary directory with DockStartup.cs. Only this test executable
// is registered; the current user's Dock and Windows Run keys are never used.
internal static class LogonTaskTests {
    static string Exe {get{return Assembly.GetExecutingAssembly().Location;}}
    static void Check(bool pass,string name){if(!pass)throw new InvalidOperationException(name);}
    static int Main(string[] args){
        string marker=Exe+".triggered";
        if(args.Length==1&&args[0]==DockStartup.PriorityArgument){File.WriteAllText(marker,"launched");return 0;}
        string token=Guid.NewGuid().ToString("N"),prefix="ChinoDock QA "+token;
        string root=@"Software\ChinoDock-QA-"+token,run=root+@"\Run",state=root+@"\State";
        string name=prefix+" - "+WindowsIdentity.GetCurrent().User.Value;
        dynamic service=Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service",true));
        service.Connect();dynamic folder=service.GetFolder(@"\");
        var config=new DockStartup(Exe,run,state,prefix);
        try{
            Check(config.Read()==StartupMode.Off,"new profile");
            using(var key=Registry.CurrentUser.CreateSubKey(run))key.SetValue("LumaDock","\""+Exe+"\"");
            Check(config.Read()==StartupMode.Normal,"v2.2.4 Run value");
            config.Set(StartupMode.Priority);
            dynamic task=folder.GetTask(name);
            Check(config.Read()==StartupMode.Priority&&config.SelectedAtLogon(true)&&!config.SelectedAtLogon(false),"priority readback");
            Check(Registry.GetValue(@"HKEY_CURRENT_USER\"+run,"LumaDock",null)==null,"priority excludes normal");
            dynamic def=task.Definition;
            Check((int)def.Principal.LogonType==3&&(int)def.Principal.RunLevel==0,"interactive, limited privileges");
            dynamic trigger=def.Triggers[1];
            string delay=(string)trigger.Delay;
            Check((int)trigger.Type==9&&(String.IsNullOrEmpty(delay)||System.Xml.XmlConvert.ToTimeSpan(delay)==TimeSpan.Zero)&&!String.IsNullOrEmpty((string)trigger.UserId),"immediate logon trigger");
            Check(!(bool)def.Settings.DisallowStartIfOnBatteries&&!(bool)def.Settings.StopIfGoingOnBatteries,"battery settings");
            task.Run(null);
            var elapsed=Stopwatch.StartNew();
            while(!File.Exists(marker)&&elapsed.ElapsedMilliseconds<15000)Thread.Sleep(100);
            Check(File.Exists(marker),"Task Scheduler launched the test program");
            config.Set(StartupMode.Priority);
            new DockStartup(Exe+".another",run,state,prefix).RemoveThisCopy();
            Check(config.Read()==StartupMode.Priority,"uninstall respects another copy");
            config.Set(StartupMode.Normal);
            Check(config.Read()==StartupMode.Normal&&config.SelectedAtLogon(false)&&!config.SelectedAtLogon(true),"priority to normal");
            Check((string)Registry.GetValue(@"HKEY_CURRENT_USER\"+run,"LumaDock",null)=="\""+Exe+"\" "+DockStartup.NormalArgument,"quoted executable and argument");
            bool removed=false;
            try{folder.GetTask(name);}catch(Exception e){removed=e.HResult==unchecked((int)0x80070002);}
            Check(removed,"normal removed scheduled task");
            def.RegistrationInfo.Source="Unrelated test task";
            folder.RegisterTaskDefinition(name,def,2,null,null,3,null);
            bool collision=false;
            try{config.Set(StartupMode.Priority);}catch(InvalidOperationException){collision=true;}
            Check(collision&&config.Read()==StartupMode.Normal,"failed registration preserves normal mode");
            Check((string)folder.GetTask(name).Definition.RegistrationInfo.Source=="Unrelated test task","unrelated task preserved");
            folder.DeleteTask(name,0);
            config.Set(StartupMode.Off);
            Check(config.Read()==StartupMode.Off,"disabled");
            config.Set(StartupMode.Priority);config.RemoveThisCopy();
            Check(config.Read()==StartupMode.Off,"uninstall removed priority mode");
            Console.WriteLine("PASS legacy, priority registration/launch, battery, mutual exclusion, switching, ownership and uninstall ("+IntPtr.Size*8+" bit)");
            return 0;
        }finally{
            try{folder.DeleteTask(name,0);}catch(Exception e){if(e.HResult!=unchecked((int)0x80070002))throw;}
            Registry.CurrentUser.DeleteSubKeyTree(root,false);
            if(File.Exists(marker))File.Delete(marker);
        }
    }
}
