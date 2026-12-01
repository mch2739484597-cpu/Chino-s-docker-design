using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;

// Release metadata and SHA-256 come from the public repository over HTTPS.
internal static class GitHubUpdates {
    const string Repository = "mch2739484597-cpu/Chino-s-docker-design";
    internal const string Releases = "https://github.com/" + Repository + "/releases";
    const int Limit = 128 * 1024 * 1024;

    [DataContract] internal sealed class Asset {
        [DataMember] internal string name { get; set; }
        [DataMember] internal string digest { get; set; }
        [DataMember] internal long size { get; set; }
    }
    [DataContract] internal sealed class Release {
        [DataMember] internal string tag_name { get; set; }
        [DataMember] internal bool draft { get; set; }
        [DataMember] internal bool prerelease { get; set; }
        [DataMember] internal Asset[] assets { get; set; }
        internal Version Version;
        internal Asset Windows;
        internal string Page { get { return Releases + "/tag/" + Uri.EscapeDataString(tag_name); } }
    }

    static HttpWebResponse Request(string url) {
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.UserAgent = "Chino-Docker-design-Updater";
        request.Timeout = 15000;
        request.ReadWriteTimeout = 20000;
        if ((int)ServicePointManager.SecurityProtocol != 0)
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        return (HttpWebResponse)request.GetResponse();
    }
    internal static Release Latest() {
        using (var response = Request("https://api.github.com/repos/" + Repository + "/releases/latest"))
        using (var stream = response.GetResponseStream())
            return Parse(stream);
    }
    internal static Release Parse(Stream stream) {
        var r = (Release)new DataContractJsonSerializer(typeof(Release)).ReadObject(stream);
        Version v;
        if (r == null || r.draft || r.prerelease || !Regex.IsMatch(r.tag_name ?? "", @"\Av?\d+\.\d+\.\d+(?:\.\d+)?\z", RegexOptions.IgnoreCase) ||
            !Version.TryParse(r.tag_name.TrimStart('v','V'), out v))
            throw new InvalidDataException("无法识别正式版标签");
        r.Version = new Version(v.Major, v.Minor, v.Build, Math.Max(0, v.Revision));
        string name = "Chino.Docker.design-" + v.ToString(3) + "-Windows.zip";
        r.Windows = (r.assets ?? new Asset[0]).SingleOrDefault(a => a != null &&
            String.Equals((a.name ?? "").Replace(' ', '.'), name, StringComparison.OrdinalIgnoreCase));
        return r;
    }

    static void Copy(Stream input, Stream output, long max) {
        byte[] buffer = new byte[81920];
        int count;
        while ((count = input.Read(buffer, 0, buffer.Length)) > 0) {
            max -= count;
            if (max < 0) throw new InvalidDataException("更新文件超出大小限制");
            output.Write(buffer, 0, count);
        }
    }
    static void Extract(ZipArchive archive, string prefix, string name, string dir, long limit) {
        var entry = archive.GetEntry(prefix + name);
        if (entry == null || entry.Length <= 0 || entry.Length > limit) throw new InvalidDataException("更新包内容不完整");
        using (var input = entry.Open())
        using (var output = File.Create(Path.Combine(dir, name))) Copy(input, output, limit);
    }
    internal static string Prepare(Release r, string cache, out string hash) {
        var asset = r.Windows;
        if (asset == null || !Regex.IsMatch(asset.digest ?? "", @"\Asha256:[0-9a-fA-F]{64}\z") || asset.size <= 0 || asset.size > Limit)
            throw new InvalidDataException("此发行版缺少可校验的 Windows 更新包，请查看发布页");
        string digest = asset.digest.Substring(7).ToUpperInvariant();
        Directory.CreateDirectory(cache);
        string zip = Path.Combine(cache, digest + ".zip");
        string stage = Path.Combine(cache, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try {
            string temp = Path.Combine(stage, "release.zip");
            bool valid = false;
            if (File.Exists(zip)) using (var f = File.OpenRead(zip)) valid = f.Length == asset.size && DockUpdates.Digest(f) == digest;
            if (!valid) {
                using (var response = Request(Releases + "/download/" + Uri.EscapeDataString(r.tag_name) + "/" + Uri.EscapeDataString(asset.name)))
                using (var input = response.GetResponseStream())
                using (var output = File.Create(temp)) Copy(input, output, asset.size);
                using (var f = File.OpenRead(temp))
                    if (f.Length != asset.size || DockUpdates.Digest(f) != digest) throw new InvalidDataException("GitHub 附件校验失败");
                if (File.Exists(zip)) File.Replace(temp, zip, null); else File.Move(temp, zip);
            }
            using (var f = File.OpenRead(zip)) {
                if (DockUpdates.Digest(f) != digest) throw new InvalidDataException("缓存附件校验失败");
                f.Position = 0;
                using (var archive = new ZipArchive(f, ZipArchiveMode.Read)) {
                    string prefix = "Chino Docker design " + r.Version.ToString(3) + "/";
                    Extract(archive, prefix, DockUpdates.Index, stage, 1024);
                    Version manifest;
                    hash = DockUpdates.ReadIndex(stage, out manifest);
                    if (manifest != r.Version) throw new InvalidDataException("发行标签与安装包版本不一致");
                    Extract(archive, prefix, DockUpdates.Package, stage, Limit);
                }
            }
            return DockUpdates.Download(stage, r.Version, hash, cache);
        } finally { Directory.Delete(stage, true); }
    }
}
