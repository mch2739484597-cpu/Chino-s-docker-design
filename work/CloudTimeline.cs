using System;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Threading.Tasks;
using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Metadata=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionMediaProperties;
using Status=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

// Only the player's Windows media session owns position and seek. The local
// playing list can supply a missing duration or cover, never a position.
internal sealed class CloudTimeline {
    internal static bool IsPlayer(Session candidate){
        try{return candidate!=null&&AudioStatus.MusicPlayerName(candidate.SourceAppUserModelId)=="网易云音乐";}
        catch(Exception){return false;}
    }

    internal sealed class Snapshot {
        internal TimeSpan First,Last,Position,Min,Max;
        internal bool CanSeek,HasPosition;
        internal int Rank {get{return !HasPosition?0:CanSeek?2:1;}}
    }
    internal static Snapshot Read(Session candidate){
        try{
            var state=candidate.GetPlaybackInfo();
            if(state==null||state.PlaybackStatus!=Status.Playing&&state.PlaybackStatus!=Status.Paused)return null;
            var t=candidate.GetTimelineProperties();
            if(t==null)return null;
            var first=t.StartTime;var last=t.EndTime;
            if(last<=first){first=t.MinSeekTime;last=t.MaxSeekTime;}
            if(first<TimeSpan.Zero||last<=first||(last-first).TotalSeconds>Int32.MaxValue)return null;
            var min=t.MinSeekTime<first?first:t.MinSeekTime;
            var max=t.MaxSeekTime>last?last:t.MaxSeekTime;
            // InfLink-rs publishes once per second. A suspended publisher must
            // not leave a frozen playing position or an actionable stale range.
            bool stale=state.PlaybackStatus==Status.Playing&&t.LastUpdatedTime.Year>2000&&
                (DateTimeOffset.UtcNow-t.LastUpdatedTime).TotalSeconds>8;
            var pos=t.Position;
            bool valid=!stale&&pos>=first&&pos<=last;
            return new Snapshot{First=first,Last=last,Position=pos,Min=min,Max=max,HasPosition=valid,
                CanSeek=valid&&max>min&&state.Controls.IsPlaybackPositionEnabled};
        }catch(Exception){return null;}
    }

    internal static string SongId(Metadata props){
        // InfLink-rs includes the NetEase track ID in the SMTC genre list.
        try{
            foreach(var value in props.Genres)
                if(value!=null&&value.StartsWith("NCM-",StringComparison.Ordinal)&&value.Length>4&&
                    value.Skip(4).All(c=>c>='0'&&c<='9'))return value;
        }catch(Exception){}
        return "";
    }
    internal static string Performer(Metadata props){
        return String.IsNullOrWhiteSpace(props.Artist)?props.AlbumArtist:props.Artist;
    }
    static string ArtistKey(string value){
        return String.Join("/",(value??"").Split(new[]{'/','、',',','，',';','；','&'},StringSplitOptions.RemoveEmptyEntries)
            .Select(s=>s.Trim()));
    }
    static bool SameSong(Metadata a,Metadata b){
        if(a==null||b==null)return false;
        var id=SongId(a);var other=SongId(b);
        if(id.Length>0&&other.Length>0)return id==other;
        if(String.IsNullOrWhiteSpace(a.Title)||!String.Equals(a.Title.Trim(),(b.Title??"").Trim(),StringComparison.OrdinalIgnoreCase))return false;
        var artist=ArtistKey(Performer(a));
        return artist.Length>0&&String.Equals(artist,ArtistKey(Performer(b)),StringComparison.OrdinalIgnoreCase);
    }
    internal static async Task<Metadata> Properties(Session target){
        try{return await Desktop.Result<Metadata>(target.TryGetMediaPropertiesAsync(),12);}
        catch(Exception){return null;}
    }
    // Windows may prefer the stock, metadata-only session even when InfLink-rs
    // exposes a second one. Never promote a different player merely by title.
    internal static async Task<Session> Prefer(Session selected,Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager manager){
        if(manager==null||!IsPlayer(selected))return selected;
        try{
            var sample=Read(selected);int rank=sample==null?0:sample.Rank;
            if(rank==2)return selected;
            Metadata original=null;
            foreach(var candidate in manager.GetSessions().ToArray()){
                if(candidate==selected||!IsPlayer(candidate))continue;
                var available=Read(candidate);
                if(available==null||available.Rank<=rank)continue;
                var props=Properties(candidate);
                if(original==null)original=await Properties(selected);
                if(!SameSong(original,await props))continue;
                selected=candidate;rank=available.Rank;
                if(rank==2)break;
            }
        }catch(Exception){}
        return selected;
    }

    [DataContract]sealed class Playlist{[DataMember]public Entry[] list{get;set;}}
    [DataContract]sealed class Entry{[DataMember]public Track track{get;set;}}
    [DataContract]sealed class Track{[DataMember]public string name{get;set;}[DataMember]public int duration{get;set;}[DataMember]public int dt{get;set;}[DataMember]public Artist[] artists{get;set;}[DataMember]public Album album{get;set;}}
    [DataContract]sealed class Album{[DataMember]public string picUrl{get;set;}}
    [DataContract]sealed class Artist{[DataMember]public string name{get;set;}}
    string title,artist;
    DateTime fileDate;
    double duration;
    Uri artwork;
    internal sealed class State{public double Duration;public Uri Artwork;}
    internal Task<State> MetadataFor(string song,string performer){
        return Task.Run(()=>{
            try{
                double length=Duration(song,performer);
                return length>0?new State{Duration=length,Artwork=artwork}:null;
            }catch(Exception){return null;}
        });
    }
    double Duration(string song,string performer){
        string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"NetEase\CloudMusic\webdata\file\playingList");
        var file=new FileInfo(path);if(!file.Exists||file.Length>24*1024*1024)return 0;
        if(song==title&&performer==artist&&file.LastWriteTimeUtc==fileDate)return duration;
        using(var stream=file.Open(FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            var list=(Playlist)new DataContractJsonSerializer(typeof(Playlist)).ReadObject(stream);
            Track match=null;int count=0;
            foreach(var e in list.list){var t=e.track;if(t==null||!String.Equals(t.name,song,StringComparison.OrdinalIgnoreCase))continue;
                if(!String.IsNullOrWhiteSpace(performer)&&t.artists!=null&&t.artists.Length>0&&
                    !Array.Exists(t.artists,a=>a!=null&&!String.IsNullOrEmpty(a.name)&&performer.IndexOf(a.name,StringComparison.OrdinalIgnoreCase)>=0))continue;
                count++;match=t;
            }
            title=song;artist=performer;fileDate=file.LastWriteTimeUtc;artwork=null;
            if(count!=1)return duration=0;
            Uri url;
            if(match.album!=null&&Uri.TryCreate(match.album.picUrl,UriKind.Absolute,out url)&&
                (url.Scheme=="http"||url.Scheme=="https")&&url.Host.EndsWith(".music.126.net",StringComparison.OrdinalIgnoreCase))
                artwork=new UriBuilder("https",url.Host){Path=url.AbsolutePath,Query="param=160y160"}.Uri;
            return duration=(match.duration>0?match.duration:match.dt)/1000.0;
        }
    }
}
