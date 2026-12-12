using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

[assembly: System.Reflection.AssemblyFileVersion("1.0.0.0")]
internal static class GitHubUpdateTests {
    const string Tag = "v9.8.7", Name = "Chino.Docker.design-9.8.7-Windows.zip";
    static readonly byte[] bytes = new byte[4 * 1024 * 1024 + 371];
    const int ProbeLength = 128 * 1024;
    static string digest, json;
    sealed class Handler : HttpMessageHandler {
        internal Func<HttpRequestMessage,HttpResponseMessage> Reply;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(Reply(request));
        }
    }
    static HttpClient Client(Func<HttpRequestMessage,HttpResponseMessage> reply) {
        return new HttpClient(new Handler { Reply = reply });
    }
    static void Assert(bool pass, string message) { if (!pass) throw new Exception(message); }
    static void Rejected(Action run, string name) {
        try { run(); } catch (Exception e) { if (GitHubNetwork.NetworkError(e)) return; throw; }
        throw new Exception(name + " was accepted");
    }
    static HttpResponseMessage Fail(HttpRequestMessage r) { return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable); }
    static HttpResponseMessage Json(string text) { return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) }; }
    static GitHubUpdates.Release Parse(string text) {
        using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(text))) return GitHubUpdates.Parse(ms);
    }
    static HttpResponseMessage Blob(HttpRequestMessage request, byte[] body, bool ignoreRange = false, bool badRange = false) {
        var range = request.Headers.Range;
        if (range == null || ignoreRange) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        var part = range.Ranges.Single();
        int first = (int)part.From.Value, end = (int)part.To.Value;
        var content = new ByteArrayContent(body, first, end - first + 1);
        content.Headers.ContentRange = new ContentRangeHeaderValue(first, end, body.Length + (badRange ? 1 : 0));
        return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content };
    }
    sealed class PacedStream : MemoryStream {
        readonly int delay;
        internal PacedStream(byte[] data, int offset, int count, int delay) : base(data, offset, count) { this.delay = delay; }
        public override int Read(byte[] buffer, int offset, int count) {
            Thread.Sleep(delay);
            return base.Read(buffer, offset, Math.Min(count, 16384));
        }
    }
    static HttpResponseMessage PacedRange(HttpRequestMessage request, int delay) {
        var part = request.Headers.Range.Ranges.Single();
        int first = (int)part.From.Value, last = (int)part.To.Value;
        var content = new StreamContent(new PacedStream(bytes, first, last - first + 1, delay));
        content.Headers.ContentRange = new ContentRangeHeaderValue(first, last, bytes.Length);
        return new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = content };
    }
    static void MetadataAndRepair() {
        Func<HttpRequestMessage,HttpResponseMessage> cdnFallback = r => {
            switch (r.RequestUri.Host) {
                case "gh-proxy.org": return Json(json);
                case "cdn.jsdelivr.net":
                    Assert(r.RequestUri.AbsolutePath.EndsWith("@" + Tag + "/updates/release.json"), "unpinned manifest");
                    return Json(json.Replace("\"id\":42", "\"id\":0"));
                default: return Fail(r);
            }
        };
        var network = new GitHubNetwork(true, 0, Client(cdnFallback), Client(Fail));
        var release = network.Latest();
        Assert(release.tag_name == Tag && release.Windows.id == 0, "relay metadata promoted without corroboration");
        var tampered = Client(r => r.RequestUri.Host == "cdn.jsdelivr.net" ? Json(json.Replace(digest, new string('1', 64))) : cdnFallback(r));
        Rejected(() => new GitHubNetwork(true, 0, tampered, Client(Fail)).Latest(), "conflicting digest");
        Rejected(() => new GitHubNetwork(false, 0, Client(cdnFallback), Client(Fail)).Latest(), "acceleration disabled fallback");
        Rejected(() => Parse(json.Replace("\"prerelease\":false", "\"prerelease\":true")), "prerelease");
        var web = Client(r => {
            if (r.RequestUri.Host == "github.com") {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri(GitHubUpdates.Releases + "/tag/" + Tag);
                return redirect;
            }
            return r.RequestUri.Host == "raw.githubusercontent.com" ? Json(json) : Fail(r);
        });
        Assert(new GitHubNetwork(false, 0, web, Client(Fail)).Latest().tag_name == Tag, "official web fallback");
        Func<HttpRequestMessage,HttpResponseMessage> apiOnly = r => {
            if (r.RequestUri.Host != "api.github.com") return Fail(r);
            if (r.RequestUri.AbsolutePath.EndsWith("/latest")) return Json(json);
            Assert(r.Headers.Accept.Any(h => h.MediaType == "application/octet-stream"), "missing asset API Accept");
            return Blob(r, bytes);
        };
        network = new GitHubNetwork(true, 0, Client(Fail), Client(apiOnly));
        Assert(network.Repair() == 3, "direct repair did not pick working official API");
        Assert(network.Latest().Windows.id == 42 && network.OfficialRoute == 1, "broken system proxy fallback");
        Assert(new GitHubNetwork(true, 1, Client(apiOnly), Client(Fail)).Repair() == 2, "system-network repair mislabeled");
        var html = Client(r => r.RequestUri.AbsolutePath.EndsWith("/latest") ? Json(json) : Blob(r, new byte[bytes.Length]));
        Rejected(() => new GitHubNetwork(true, 0, html, html).Repair(), "reachable HTML/error body presented as repair success");
        var unknown = Client(r => {
            var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
            redirect.Headers.Location = new Uri("http://unrelated.invalid/");
            Assert(r.RequestUri.Host != "unrelated.invalid", "redirect followed");
            return redirect;
        });
        Rejected(() => new GitHubNetwork(false, 0, unknown, unknown).Latest(), "invalid redirect");
    }
    static void DownloadCases() {
        var release = Parse(json);
        string path = Path.GetTempFileName();
        try {
            var counters = new ConcurrentDictionary<string,int>();
            var fast = Client(r => {
                string host = r.RequestUri.Host;
                if (host != "ghfast.top") return Fail(r);
                var range = r.Headers.Range;
                if (range != null && range.Ranges.Single().To - range.Ranges.Single().From >= ProbeLength)
                    counters.AddOrUpdate(host, 1, (k,n) => n + 1);
                return Blob(r, bytes);
            });
            GitHubDownload.Fetch(new GitHubNetwork(true, 0, fast, fast), release, path, digest.ToUpperInvariant(), null);
            Assert(counters["ghfast.top"] == 4 && File.ReadAllBytes(path).SequenceEqual(bytes), "parallel byte assembly");

            int whole = 0, wrongRange = 0;
            var wrong = Client(r => {
                if (r.RequestUri.Host != "github.com") return Fail(r);
                if (r.Headers.Range == null) { Interlocked.Increment(ref whole); return Blob(r, bytes); }
                bool probe = r.Headers.Range.Ranges.Single().To == ProbeLength - 1;
                if (!probe) Interlocked.Increment(ref wrongRange);
                return Blob(r, bytes, false, !probe);
            });
            GitHubDownload.Fetch(new GitHubNetwork(true, 0, wrong, wrong), release, path, digest.ToUpperInvariant(), null);
            Assert(wrongRange > 0 && whole == 1 && File.ReadAllBytes(path).SequenceEqual(bytes), "reject invalid Content-Range and retry whole");

            var throughput = Client(r => {
                if (r.RequestUri.Host == "github.com") return PacedRange(r, 9);
                if (r.RequestUri.Host == "ghfast.top") { Thread.Sleep(180); return Blob(r, bytes); }
                return Fail(r);
            });
            var measured = new GitHubNetwork(true, 0, throughput, throughput);
            var samples = GitHubDownload.Measure(measured, measured.Routes(release, 0, true), bytes.Length);
            Assert(samples.Count == 2 && samples[0].Route.Name == "GHFast", "ranking chose low handshake latency over higher throughput");

            var interrupted = Client(r => {
                if (r.RequestUri.Host == "github.com") {
                    var shortPart = new ByteArrayContent(bytes, 0, 105);
                    shortPart.Headers.ContentLength = bytes.Length;
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = shortPart };
                }
                return Blob(r, bytes, true);
            });
            GitHubDownload.Fetch(new GitHubNetwork(false, 0, interrupted, interrupted), release, path, digest.ToUpperInvariant(), null);
            Assert(File.ReadAllBytes(path).SequenceEqual(bytes), "truncated download was accepted");

            var broken = (byte[])bytes.Clone(); broken[bytes.Length - 1] ^= 7;
            int first = 0, switched = 0;
            var retry = Client(r => {
                Assert(!r.RequestUri.Host.Contains("gh-proxy") && !r.RequestUri.Host.Contains("ghfast"), "relay contacted while off");
                if (r.RequestUri.Host == "github.com") { Interlocked.Increment(ref first); return Blob(r, broken); }
                Interlocked.Increment(ref switched); return Blob(r, bytes, true);
            });
            GitHubDownload.Fetch(new GitHubNetwork(false, 0, retry, retry), release, path, digest.ToUpperInvariant(), null);
            Assert(first == 1 && switched == 1 && File.ReadAllBytes(path).SequenceEqual(bytes), "hash mismatch did not switch route");
            var allBad = Client(r => Blob(r, broken, true));
            Rejected(() => GitHubDownload.Fetch(new GitHubNetwork(true, 0, allBad, allBad), release, path, digest.ToUpperInvariant(), null), "all corrupted routes");

            int deferred = 0, fallback = 0;
            var slowsDown = Client(r => {
                bool probe = r.Headers.Range != null && r.Headers.Range.Ranges.Single().To == ProbeLength - 1;
                if (r.RequestUri.Host == "github.com") {
                    if (!probe && Volatile.Read(ref deferred) == 0) return PacedRange(r, 8200);
                    return Blob(r, bytes);
                }
                if (r.RequestUri.Host == "ghfast.top") {
                    if (probe) Thread.Sleep(180); else Interlocked.Increment(ref fallback);
                    return Blob(r, broken);
                }
                return Fail(r);
            });
            GitHubDownload.Fetch(new GitHubNetwork(true, 0, slowsDown, slowsDown), release, path, digest.ToUpperInvariant(),
                text => { if (text.Contains("速度下降")) Interlocked.Exchange(ref deferred, 1); });
            Assert(deferred == 1 && fallback > 0 && File.ReadAllBytes(path).SequenceEqual(bytes), "slow route did not recover after a corrupt alternative");
        } finally { File.Delete(path); }
    }
    // Exercise component selection without contacting any server or running a downloaded file.
    static void MusicCases(MusicComponents.Asset asset, bool manager, string fixtures) {
        var url = manager ? "https://github.com/std-microblock/chromatic/releases/download/1.3.4/BetterNCMII.dll"
                          : "https://github.com/apoint123/inflink-rs/releases/download/v3.4.0/InfLink-rs.plugin";
        Assert(asset.Url == url, "wrong component source");
        var official = asset.Routes(new GitHubNetwork(false, 3, Client(Fail), Client(Fail)));
        Assert(official.Count == 1 && official[0].Direct && official[0].Url == url, "component direct-only profile");
        var accelerated = asset.Routes(new GitHubNetwork(true, 0, Client(Fail), Client(Fail)));
        var expected = new[] { url, "https://gh-proxy.org/" + url, "https://ghfast.top/" + url };
        Assert(accelerated.Count == 3 && expected.All(u => accelerated.Any(r => r.Url == u && !r.Direct)), "component relay set");

        // Identical length, different signatures. The probe should choose the only
        // correct candidate even when an error page or a different asset is faster.
        var mz = new byte[asset.Size]; mz[0] = 0x4d; mz[1] = 0x5a;
        var zip = new byte[asset.Size]; Array.Copy(bytes, zip, 4);
        var html = new byte[asset.Size]; Encoding.ASCII.GetBytes("<html>").CopyTo(html, 0);
        var shape = manager ? mz : zip;
        var probe = Client(r => {
            if (r.RequestUri.Host == "github.com") return Blob(r, html);
            if (r.RequestUri.Host == (manager ? "gh-proxy.org" : "ghfast.top")) return Blob(r, manager ? zip : mz);
            Thread.Sleep(80);
            return Blob(r, shape);
        });
        var best = asset.BestRoute(new GitHubNetwork(true, 1, Client(Fail), probe));
        Assert(best == (manager ? "fast" : "proxy"), "component format check failed for " + url);

        string path = Path.Combine(Path.GetTempPath(), "ChinoMusicTest-" + Guid.NewGuid().ToString("N") + ".tmp");
        try {
            int direct = 0;
            var redirect = Client(r => {
                Assert(r.RequestUri.AbsoluteUri == url, "component request followed downgrade or contacted a disabled relay");
                Interlocked.Increment(ref direct);
                var reply = new HttpResponseMessage(HttpStatusCode.Found);
                reply.Headers.Location = new Uri(url.Replace("https:", "http:"));
                return reply;
            });
            Rejected(() => asset.Fetch(new GitHubNetwork(false, 1, Client(Fail), redirect), path, null), "component HTTP downgrade");
            Assert(direct > 0, "component ignored direct profile");
            var invalid = Client(r => Blob(r, shape));
            Rejected(() => asset.Fetch(new GitHubNetwork(true, 0, invalid, invalid), path, null), "right header and length, incorrect component hash");
            if (fixtures == null) return;

            // Optional upstream fixtures are read as bytes only. Only GitHub passes
            // probing, then fails the full hash. A relay rejecting Range can still work.
            var actual = File.ReadAllBytes(Path.Combine(fixtures, Path.GetFileName(url)));
            using (var ms = new MemoryStream(actual)) Assert(actual.Length == asset.Size && DockUpdates.Digest(ms) == asset.Hash, "unexpected fixture");
            var corrupt = (byte[])actual.Clone(); corrupt[corrupt.Length - 1] ^= 1;
            var attempts = new List<string>();
            var retry = Client(r => {
                string host = r.RequestUri.Host;
                if (r.Headers.Range == null) {
                    lock (attempts) attempts.Add(host);
                    if (host == "ghfast.top") return Blob(r, actual);
                }
                return host == "github.com" ? Blob(r, corrupt) : Fail(r);
            });
            asset.Fetch(new GitHubNetwork(true, 0, retry, Client(Fail)), path, null);
            Assert(attempts.First() == "github.com" && attempts.Last() == "ghfast.top" && File.ReadAllBytes(path).SequenceEqual(actual),
                "component failed to recover from corrupt first route");
            var good = Client(r => {
                Assert(r.RequestUri.AbsoluteUri == url, "relay contacted with component acceleration disabled");
                return Blob(r, actual);
            });
            asset.Fetch(new GitHubNetwork(false, 3, Client(Fail), good), path, null);
            Assert(File.ReadAllBytes(path).SequenceEqual(actual), "official component bytes");
        } finally { File.Delete(path); }
    }
    static void MusicWizardCases() {
        var manager = new byte[MusicComponents.Manager.Size]; manager[0] = 77; manager[1] = 90;
        var plugin = new byte[MusicComponents.Plugin.Size]; Array.Copy(bytes, plugin, 4);
        int calls = 0, pluginCalls = 0;
        var client = Client(r => {
            Interlocked.Increment(ref calls);
            if (r.RequestUri.AbsoluteUri.EndsWith(MusicComponents.Plugin.Url, StringComparison.Ordinal)) {
                Interlocked.Increment(ref pluginCalls);
                return r.RequestUri.Host == "ghfast.top" ? Blob(r, plugin) : Fail(r);
            }
            return r.RequestUri.Host == "gh-proxy.org" ? Blob(r, manager) : Fail(r);
        });
        var off = new GitHubNetwork(false, 0, client, client);
        var on = new GitHubNetwork(true, 0, client, client);
        Assert(MusicComponents.WizardOptions(off, true).GetAwaiter().GetResult() == "/ChinoAccel=0" && calls == 0,
            "wizard probed with acceleration disabled");
        Assert(MusicComponents.WizardOptions(on, false).GetAwaiter().GetResult().Contains("/ManagerRoute=proxy") && pluginCalls == 0,
            "wizard probed an existing plugin");
        Assert(MusicComponents.WizardOptions(on, true).GetAwaiter().GetResult() == "/ChinoAccel=1 /ManagerRoute=proxy /PluginRoute=fast",
            "wizard did not pass independent route names");
    }
    static int Main(string[] args) {
        if (args.Contains("--live-music")) {
            var network=DockUpdates.Network(true);
            foreach(var asset in new[]{MusicComponents.Manager,MusicComponents.Plugin}){
                string temp=Path.GetTempFileName();
                try{
                    Console.WriteLine("Checking "+Path.GetFileName(asset.Url));
                    asset.Fetch(network,temp,Console.WriteLine);
                    Assert(asset.Matches(temp),"downloaded component is not the pinned release");
                }finally{File.Delete(temp);}
            }
            Console.WriteLine("PASS live verified public components (download only)");
            return 0;
        }
        new Random(312).NextBytes(bytes); bytes[0] = 80; bytes[1] = 75; bytes[2] = 3; bytes[3] = 4;
        using (var ms = new MemoryStream(bytes)) digest = DockUpdates.Digest(ms).ToLowerInvariant();
        json = "{\"tag_name\":\"" + Tag + "\",\"draft\":false,\"prerelease\":false,\"assets\":[{\"id\":42,\"name\":\"" + Name +
            "\",\"size\":" + bytes.Length + ",\"digest\":\"sha256:" + digest + "\"}]}";
        MetadataAndRepair(); DownloadCases();
        Console.WriteLine("PASS official/relay metadata, pinned manifest, bad redirects, direct and system repair, exact ranges, fallback and digest checks");
        int fixtureIndex = Array.IndexOf(args, "--music-fixtures");
        string fixtures = fixtureIndex < 0 ? null : args[fixtureIndex + 1];
        MusicCases(MusicComponents.Manager, true, fixtures);
        MusicCases(MusicComponents.Plugin, false, fixtures);
        MusicWizardCases();
        Console.WriteLine("PASS component routes, proxy settings, wizard hints, MZ/ZIP validation, HTTPS and hash rejection" +
            (fixtures == null ? "" : ", fixture fallback and direct bytes"));
        if (args.Contains("--live")) {
            var network = new GitHubNetwork(true, 0);
            var release = network.Latest();
            GitHubUpdates.RequireAsset(release);
            int repaired = network.Repair();
            Console.WriteLine("Public release {0}, verified official route {1}", release.tag_name, repaired);
            string path = Path.GetTempFileName();
            try { GitHubDownload.Fetch(network, release, path, release.Windows.digest.Substring(7).ToUpperInvariant(), Console.WriteLine); }
            finally { File.Delete(path); }
            Console.WriteLine("PASS live verified public ZIP (download only)");
        }
        return 0;
    }
}
