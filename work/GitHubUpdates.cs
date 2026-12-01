using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;

// Only canonical Windows assets with a publisher digest can reach the installer.
internal static class GitHubUpdates {
    internal const string Repository = "mch2739484597-cpu/Chino-s-docker-design";
    internal const string Releases = "https://github.com/" + Repository + "/releases";
    internal const int Limit = 128 * 1024 * 1024;

    [DataContract] internal sealed class Asset {
        [DataMember] internal string name { get; set; }
        [DataMember] internal string digest { get; set; }
        [DataMember] internal long size { get; set; }
        [DataMember] internal long id { get; set; }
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

    internal static bool IsTag(string tag) {
        return Regex.IsMatch(tag ?? "", @"\Av?\d+\.\d+\.\d+(?:\.\d+)?\z", RegexOptions.IgnoreCase);
    }
    internal static void RequireAsset(Release release) {
        var a = release.Windows;
        if (a == null || !Regex.IsMatch(a.digest ?? "", @"\Asha256:[0-9a-fA-F]{64}\z") || a.size < 4 || a.size > Limit)
            throw new InvalidDataException("此发行版缺少可校验的 Windows 更新包，请查看发布页");
    }
    internal static Release Parse(Stream stream) {
        var r = (Release)new DataContractJsonSerializer(typeof(Release)).ReadObject(stream);
        Version v;
        if (r == null || r.draft || r.prerelease || !IsTag(r.tag_name) ||
            !Version.TryParse(r.tag_name.TrimStart('v','V'), out v))
            throw new InvalidDataException("无法识别正式版标签");
        r.Version = new Version(v.Major, v.Minor, v.Build, Math.Max(0, v.Revision));
        string name = "Chino.Docker.design-" + v.ToString(3) + "-Windows.zip";
        var matches = (r.assets ?? new Asset[0]).Where(a => a != null &&
            String.Equals((a.name ?? "").Replace(' ', '.'), name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (matches.Length > 1) throw new InvalidDataException("正式版包含多个同名 Windows 更新包");
        r.Windows = matches.FirstOrDefault();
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
    internal static string Prepare(Release r, string cache, GitHubNetwork network, Action<string> progress, out string hash) {
        var asset = r.Windows;
        RequireAsset(r);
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
                GitHubDownload.Fetch(network, r, temp, digest, progress);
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
