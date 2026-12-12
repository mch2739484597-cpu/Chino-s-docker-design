using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

internal static class GitHubDownload {
    const int SampleBytes = 128 * 1024;
    const int Megabyte = 1024 * 1024;
    internal sealed class Sample {
        internal GitHubNetwork.Route Route;
        internal bool Ranges;
        internal double EstimatedSeconds, SampleRate;
    }
    static bool Partial(HttpResponseMessage response, long first, long last, long size) {
        var content = response.Content.Headers;
        var range = content.ContentRange;
        if (response.StatusCode != HttpStatusCode.PartialContent) return false;
        if (range == null || !String.Equals(range.Unit, "bytes", StringComparison.OrdinalIgnoreCase) ||
            range.From != first || range.To != last || range.Length != size || (content.ContentLength.HasValue && content.ContentLength != last - first + 1))
            throw new InvalidDataException("下载线路返回了错误的文件分段");
        return true;
    }
    static void Whole(HttpResponseMessage response, long size) {
        var length = response.Content.Headers.ContentLength;
        if (response.StatusCode != HttpStatusCode.OK || (length.HasValue && length != size))
            throw new InvalidDataException("下载线路返回的文件长度不符");
    }
    static Stream Open(HttpResponseMessage response) {
        var stream = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
        if (stream.CanTimeout) stream.ReadTimeout = 15000;
        return stream;
    }
    static Sample Probe(GitHubNetwork network, GitHubNetwork.Route route, long size, CancellationToken token, bool pe) {
        int count = (int)Math.Min(SampleBytes, size);
        var clock = Stopwatch.StartNew();
        return network.Get(route, 0, count - 1, 7000, token, response => {
            bool ranges = Partial(response, 0, count - 1, size);
            if (!ranges) Whole(response, size);
            var data = new byte[count];
            int warm = Math.Min(8192, count - 1);
            double warmSeconds = 0;
            using (var input = Open(response)) {
                for (int at = 0; at < count;) {
                    int n = input.Read(data, at, (at < warm ? warm : count) - at);
                    if (n == 0) throw new EndOfStreamException();
                    at += n;
                    if (at == warm) warmSeconds = clock.Elapsed.TotalSeconds;
                }
            }
            if (data.Length < 4 || (pe ? data[0] != 0x4d || data[1] != 0x5a :
                data[0] != 0x50 || data[1] != 0x4b || data[2] != 3 || data[3] != 4))
                throw new InvalidDataException("线路未返回预期的发布文件");
            double seconds = clock.Elapsed.TotalSeconds;
            // Account for setup once and project the rest from payload throughput, not time to first byte alone.
            double payloadRate = (count - warm) / Math.Max(.002, seconds - warmSeconds);
            return new Sample { Route = route, Ranges = ranges, SampleRate = count / Math.Max(.002, seconds),
                EstimatedSeconds = seconds + (size - count) / payloadRate };
        });
    }
    internal static List<Sample> Measure(GitHubNetwork network, List<GitHubNetwork.Route> routes, long size, bool pe = false) {
        var results = new List<Sample>();
        using (var stop = new CancellationTokenSource()) {
            var token = stop.Token;
            var pending = routes.Select(route => Task.Run(() => {
                try { return Probe(network, route, size, token, pe); }
                catch (Exception e) { if (!token.IsCancellationRequested && !GitHubNetwork.NetworkError(e)) throw; return null; }
            })).ToList();
            var clock = Stopwatch.StartNew();
            long until = 7200;
            try {
                while (pending.Count > 0) {
                    int next = Task.WaitAny(pending.ToArray(), (int)Math.Max(0, until - clock.ElapsedMilliseconds));
                    if (next < 0) break;
                    var sample = pending[next].GetAwaiter().GetResult();
                    pending.RemoveAt(next);
                    if (sample == null) continue;
                    if (results.Count == 0) until = Math.Min(until, clock.ElapsedMilliseconds + 750);
                    results.Add(sample);
                }
            } finally { stop.Cancel(); }
        }
        return results.OrderBy(s => s.EstimatedSeconds).ToList();
    }
    sealed class SlowRouteException : IOException {}
    sealed class Meter {
        readonly Action<string> report;
        readonly string label;
        readonly long size;
        readonly double alternativeRate;
        readonly Stopwatch clock = Stopwatch.StartNew();
        long received, last;
        internal Meter(Action<string> report, string name, long size, bool split, double alternativeRate) {
            this.report = report; this.size = size; this.alternativeRate = alternativeRate;
            label = name + (split ? " · 分段下载" : " · 下载");
            if (report != null) report(label + "…");
        }
        internal void Add(int count) {
            lock (clock) {
                received += count;
                long now = clock.ElapsedMilliseconds;
                if (now - last < 400 && received != size) return;
                last = now;
                double kib = received * 1000.0 / (1024 * Math.Max(1, now));
                if (now >= 8000 && received < size / 2 && kib * 1024 < alternativeRate * .30) throw new SlowRouteException();
                if (report == null) return;
                string rate = kib < 1024 ? kib.ToString("0") + " KiB/s" : (kib / 1024).ToString("0.0") + " MiB/s";
                report(label + "  " + (100 * received / size) + "%  ·  " + rate);
            }
        }
    }
    static void Transfer(GitHubNetwork network, GitHubNetwork.Route route, string path, long size, long start, long end,
                         bool split, Meter meter, CancellationToken token) {
        network.Get(route, split ? (long?)start : null, split ? (long?)end : null, 20 * 60 * 1000, token, response => {
            if (split) {
                if (!Partial(response, start, end, size)) throw new InvalidDataException("该线路未按请求返回文件分段");
            } else Whole(response, size);
            using (var input = Open(response))
            using (var output = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) {
                output.Position = start;
                long left = end - start + 1;
                byte[] buffer = new byte[81920];
                while (left > 0) {
                    token.ThrowIfCancellationRequested();
                    int n = input.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                    if (n == 0) throw new EndOfStreamException("下载中断");
                    output.Write(buffer, 0, n); left -= n; meter.Add(n);
                }
                if (input.ReadByte() != -1) throw new InvalidDataException("下载线路返回了超出范围的内容");
            }
            return true;
        });
    }
    static void Download(GitHubNetwork network, GitHubNetwork.Route route, string path, long size, int parts, Action<string> progress,
                         double alternativeRate) {
        // No handles from a failed attempt may outlive this method and overwrite the next attempt.
        using (var f = File.Create(path)) f.SetLength(size);
        var meter = new Meter(progress, route.Name, size, parts > 1, alternativeRate);
        if (parts == 1) { Transfer(network, route, path, size, 0, size - 1, false, meter, CancellationToken.None); return; }
        using (var stop = new CancellationTokenSource()) {
            var tasks = Enumerable.Range(0, parts).Select(i => Task.Run(() => {
                try { Transfer(network, route, path, size, size * i / parts, size * (i + 1) / parts - 1, true, meter, stop.Token); }
                catch { stop.Cancel(); throw; }
            })).ToArray();
            var combined = Task.WhenAll(tasks);
            try { combined.GetAwaiter().GetResult(); }
            catch (Exception) {
                if (combined.Exception != null && combined.Exception.Flatten().InnerExceptions.Any(e => e is SlowRouteException))
                    throw new SlowRouteException();
                throw;
            }
        }
    }
    internal static void Fetch(GitHubNetwork network, GitHubUpdates.Release release, string path, string digest, Action<string> progress) {
        GitHubUpdates.RequireAsset(release);
        var routes = network.Routes(release, network.OfficialRoute, network.Accelerate);
        FetchVerified(network, routes, release.Windows.size, path, digest, progress, false);
    }
    internal static void FetchVerified(GitHubNetwork network, List<GitHubNetwork.Route> routes, long size, string path,
                                       string digest, Action<string> progress, bool pe, bool component = false) {
        List<Sample> ranked = new List<Sample>();
        if (network.Accelerate) {
            if (progress != null) progress("正在比较 GitHub 与加速线路的下载速度…");
            ranked = Measure(network, routes, size, pe);
        }
        // A slow handshake or a server declining a probe can still permit a normal download.
        ranked.AddRange(routes.Where(r => !ranked.Any(s => s.Route == r)).Select(r => new Sample { Route = r }).ToArray());
        Exception last = null;
        var deferred = new HashSet<GitHubNetwork.Route>();
        for (int i = 0; i < ranked.Count; i++) {
            var sample = ranked[i];
            var route = sample.Route;
            double alternative = deferred.Contains(route) ? 0 : ranked.Skip(i + 1).Where(s => !deferred.Contains(s.Route)).Select(s => s.SampleRate).DefaultIfEmpty().Max();
            int parts = sample.Ranges && size >= 2 * Megabyte ? (int)Math.Min(4, size / Megabyte) : 1;
            try {
                try { Download(network, route, path, size, parts, progress, alternative); }
                catch (SlowRouteException) { throw; }
                catch (Exception e) {
                    if (parts == 1 || !GitHubNetwork.NetworkError(e)) throw;
                    Download(network, route, path, size, 1, progress, alternative);
                }
                using (var file = File.OpenRead(path)) {
                    if (file.Length != size || DockUpdates.Digest(file) != digest) throw new InvalidDataException("下载内容与发布者的 SHA-256 不符");
                }
                RunLog.Event("update.route.verified", "route=" + route.Name);
                return;
            } catch (SlowRouteException) {
                // Retain a working slow route as a last resort if faster candidates subsequently fail.
                deferred.Add(route); ranked.Add(sample);
                if (progress != null) progress(route.Name + " 速度下降，正在切换线路…");
            } catch (Exception e) {
                if (!GitHubNetwork.NetworkError(e)) throw;
                last = e;
                RunLog.Error("update.route.failed", e);
                if (progress != null && i + 1 < ranked.Count) progress(route.Name + " 未能取得完整文件，正在尝试下一条线路…");
            }
        }
        if (component) throw new IOException("未能下载通过校验的组件，请检查网络或更换下载线路后重试。", last);
        throw new IOException("可用线路均未取得通过校验的更新包。可点击「一键修复 GitHub 直连」后重试。", last);
    }
}
