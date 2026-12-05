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
    static int Main(string[] args) {
        new Random(312).NextBytes(bytes); bytes[0] = 80; bytes[1] = 75; bytes[2] = 3; bytes[3] = 4;
        using (var ms = new MemoryStream(bytes)) digest = DockUpdates.Digest(ms).ToLowerInvariant();
        json = "{\"tag_name\":\"" + Tag + "\",\"draft\":false,\"prerelease\":false,\"assets\":[{\"id\":42,\"name\":\"" + Name +
            "\",\"size\":" + bytes.Length + ",\"digest\":\"sha256:" + digest + "\"}]}";
        MetadataAndRepair(); DownloadCases();
        Console.WriteLine("PASS official/relay metadata, pinned manifest, bad redirects, direct and system repair, exact ranges, fallback and digest checks");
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
