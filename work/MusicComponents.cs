using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

// Only these immutable release assets can be requested by the music installer.
// An accelerator is a transport, never a source of versions or hashes.
internal static class MusicComponents {
    internal const string ClientHash = "0D1DC654F65831BCDF5DD6C21650A1440DFC717C5D59366C74DD0F06172BB43C";
    internal static readonly Asset Manager = new Asset(
        "https://github.com/std-microblock/chromatic/releases/download/1.3.4/BetterNCMII.dll",
        "A7C77AF418D7940E63FAA58EA036FBA1F4BAAD497947109EA52ED78C8E86608F",1204224,true);
    internal static readonly Asset Plugin = new Asset(
        "https://github.com/apoint123/inflink-rs/releases/download/v3.4.0/InfLink-rs.plugin",
        "7D0B7B863B072A99B88EB614C788099315E690920889AACA22685D3663661468",1637976,false);
    internal sealed class Asset {
        internal readonly string Url,Hash;
        internal readonly int Size;
        readonly bool pe;
        internal Asset(string url,string hash,int size,bool pe){
            Url=url;Hash=hash;Size=size;this.pe=pe;
        }
        internal bool Matches(string path){
            var info=new FileInfo(path);
            if(!info.Exists||info.Length!=Size||(info.Attributes&FileAttributes.ReparsePoint)!=0)return false;
            using(var file=File.OpenRead(path))return DockUpdates.Digest(file)==Hash;
        }
        internal List<GitHubNetwork.Route> Routes(GitHubNetwork network){
            return GitHubNetwork.ReleaseRoutes(Url,(network.OfficialRoute&1)!=0,network.Accelerate);
        }
        internal string BestRoute(GitHubNetwork network){
            if(!network.Accelerate)return "github";
            var first=GitHubDownload.Measure(network,Routes(network),Size,pe).FirstOrDefault();
            if(first==null)return "github";
            switch(new Uri(first.Route.Url).Host){
                case "gh-proxy.org":return "proxy";
                case "ghfast.top":return "fast";
                default:return "github";
            }
        }
        internal void Fetch(GitHubNetwork network,string path,Action<string> progress){
            GitHubDownload.FetchVerified(network,Routes(network),Size,path,Hash,progress,pe,true);
        }
    }
    // The interactive installer accepts route names only. It has its own pinned
    // hashes and downloads directly into its private directory after consent.
    internal static async Task<string> WizardOptions(GitHubNetwork network,bool needPlugin){
        if(!network.Accelerate)return "/ChinoAccel=0";
        var choices=await Task.WhenAll(Task.Run(()=>Manager.BestRoute(network)),
            Task.Run(()=>needPlugin?Plugin.BestRoute(network):"github")).ConfigureAwait(false);
        return "/ChinoAccel=1 /ManagerRoute="+choices[0]+" /PluginRoute="+choices[1];
    }
}
