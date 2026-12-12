using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Threading;

internal sealed class GitHubNetwork {
    const string Repo = GitHubUpdates.Repository;
    const string Api = "https://api.github.com/repos/" + Repo + "/releases/";
    const string Relay = "https://gh-proxy.org/";
    const string Fast = "https://ghfast.top/";
    const string ManifestPath = "/updates/release.json";
    static readonly HttpClient systemClient = Client(true), directClient = Client(false);
    readonly HttpClient system, direct;
    internal readonly bool Accelerate;
    // Bit 0 bypasses the system proxy for official hosts. Bit 1 prefers the official asset API.
    internal int OfficialRoute { get; private set; }

    internal GitHubNetwork(bool accelerate, int officialRoute) : this(accelerate, officialRoute, systemClient, directClient) {}
    internal GitHubNetwork(bool accelerate, int officialRoute, HttpClient system, HttpClient direct) {
        Accelerate = accelerate;
        OfficialRoute = officialRoute & 3;
        this.system = system;
        this.direct = direct;
    }
    static HttpClient Client(bool useProxy) {
        if ((int)ServicePointManager.SecurityProtocol != 0) ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var handler = new HttpClientHandler { UseProxy = useProxy, UseCookies = false, AllowAutoRedirect = false,
            MaxConnectionsPerServer = 6, AutomaticDecompression = DecompressionMethods.None };
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }
    internal sealed class Route {
        internal readonly string Name, Url;
        internal readonly bool Direct, AssetApi;
        internal Route(string name, string url, bool direct = false, bool assetApi = false) {
            Name = name; Url = url; Direct = direct; AssetApi = assetApi;
        }
    }
    internal static bool NetworkError(Exception e) {
        return e is IOException || e is InvalidDataException || e is HttpRequestException || e is WebException ||
            e is OperationCanceledException || e is SerializationException || e is System.Xml.XmlException;
    }
    static bool IsGitHub(string host) {
        return host == "github.com" || host == "api.github.com" || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }
    static bool ValidRedirect(Uri origin, Uri next, bool sameHostOnly) {
        if (next.Scheme != Uri.UriSchemeHttps || !next.IsDefaultPort || next.UserInfo.Length != 0) return false;
        if (next.Host == origin.Host) return true;
        if (sameHostOnly) return false;
        if (IsGitHub(next.Host)) return true;
        return (origin.Host == "gh-proxy.org" || origin.Host == "ghfast.top") &&
            next.Host.EndsWith("." + origin.Host, StringComparison.OrdinalIgnoreCase);
    }
    // Keep redirects, all response reads and their deadlines inside the lifetime of the request.
    internal T Get<T>(Route route, long? first, long? last, int budgetMs, CancellationToken cancel,
                      Func<HttpResponseMessage,T> read, bool metadata = false, bool follow = true) {
        var origin = new Uri(route.Url);
        var uri = origin;
        using (var budget = CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
            budget.CancelAfter(budgetMs);
            var token = budget.Token;
            for (int hop = 0; hop <= 5; hop++) {
                using (var request = new HttpRequestMessage(HttpMethod.Get, uri)) {
                    request.Headers.UserAgent.ParseAdd("Chino-Docker-design-Updater");
                    request.Headers.Accept.ParseAdd(metadata ? "application/json" : route.AssetApi ? "application/octet-stream" : "*/*");
                    if (first.HasValue) request.Headers.Range = new RangeHeaderValue(first, last);
                    HttpResponseMessage response;
                    using (var headers = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                        headers.CancelAfter(9000);
                        response = (route.Direct ? direct : system).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, headers.Token).GetAwaiter().GetResult();
                    }
                    using (response)
                    using (token.Register(response.Dispose)) {
                        int code = (int)response.StatusCode;
                        if (follow && (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)) {
                            Uri next;
                            if (response.Headers.Location == null || !Uri.TryCreate(uri, response.Headers.Location, out next) ||
                                !ValidRedirect(origin, next, metadata)) throw new InvalidDataException("更新线路返回了无效的跳转地址");
                            uri = next; continue;
                        }
                        if (follow) response.EnsureSuccessStatusCode();
                        try { return read(response); }
                        catch (Exception) { token.ThrowIfCancellationRequested(); throw; }
                    }
                }
            }
        }
        throw new InvalidDataException("更新线路跳转次数过多");
    }
    static GitHubUpdates.Release ReadRelease(HttpResponseMessage response) {
        const int max = 1024 * 1024;
        if (response.Content.Headers.ContentLength > max) throw new InvalidDataException("版本信息过大");
        using (var body = response.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
        using (var buffer = new MemoryStream()) {
            byte[] block = new byte[8192];
            int count;
            while ((count = body.Read(block, 0, block.Length)) > 0) {
                if (buffer.Length + count > max) throw new InvalidDataException("版本信息过大");
                buffer.Write(block, 0, count);
            }
            buffer.Position = 0;
            return GitHubUpdates.Parse(buffer);
        }
    }
    GitHubUpdates.Release Json(string url, bool bypass) {
        return Get(new Route("版本信息", url, bypass), null, null, 6000, CancellationToken.None, ReadRelease, true);
    }
    GitHubUpdates.Release TaggedManifest(string tag, bool bypass, bool cdn) {
        string url = cdn ? "https://cdn.jsdelivr.net/gh/" + Repo + "@" + tag + ManifestPath
                         : "https://raw.githubusercontent.com/" + Repo + "/" + tag + ManifestPath;
        var release = Json(url, bypass);
        if (release.tag_name.TrimStart('v','V') != tag.TrimStart('v','V')) throw new InvalidDataException("仓库清单与发行标签不一致");
        GitHubUpdates.RequireAsset(release);
        release.tag_name = tag;
        return release;
    }
    GitHubUpdates.Release Official(bool bypass) {
        try { return Json(Api + "latest", bypass); }
        catch (Exception e) { if (!NetworkError(e)) throw; }
        // GitHub's latest release redirect also works when the REST API is rate limited.
        string latest = GitHubUpdates.Releases + "/latest";
        string tag = Get(new Route("GitHub", latest, bypass), null, null, 5000, CancellationToken.None, response => {
            Uri location;
            string prefix = GitHubUpdates.Releases + "/tag/";
            if ((int)response.StatusCode < 300 || (int)response.StatusCode >= 400 || response.Headers.Location == null ||
                !Uri.TryCreate(new Uri(latest), response.Headers.Location, out location) || !location.AbsoluteUri.StartsWith(prefix, StringComparison.Ordinal))
                throw new InvalidDataException("无法识别 GitHub 正式版");
            string value = location.AbsoluteUri.Substring(prefix.Length);
            if (!GitHubUpdates.IsTag(value)) throw new InvalidDataException("无效的发行标签");
            return value;
        }, false, false);
        return TaggedManifest(tag, bypass, false);
    }
    internal GitHubUpdates.Release Latest() {
        bool bypass = (OfficialRoute & 1) != 0;
        foreach (bool mode in new[]{bypass, !bypass}) {
            try {
                var release = Official(mode);
                OfficialRoute = (OfficialRoute & 2) | (mode ? 1 : 0);
                return release;
            }
            catch (Exception e) { if (!NetworkError(e)) throw; }
        }
        if (!Accelerate) throw new IOException("无法连接 GitHub，可使用「一键修复 GitHub 直连」或开启下载加速。");
        // A public download relay may suggest a version, but cannot authorize executable bytes.
        GitHubUpdates.Release hint;
        try { hint = Json(Relay + Api + "latest", bypass); }
        catch (Exception e) {
            if (!NetworkError(e)) throw;
            bypass = !bypass;
            hint = Json(Relay + Api + "latest", bypass);
        }
        GitHubUpdates.RequireAsset(hint);
        GitHubUpdates.Release verified;
        try { verified = TaggedManifest(hint.tag_name, bypass, false); }
        catch (Exception e) {
            if (!NetworkError(e)) throw;
            verified = TaggedManifest(hint.tag_name, bypass, true);
        }
        if (verified.Windows.size != hint.Windows.size || !String.Equals(verified.Windows.digest, hint.Windows.digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("加速线路的版本信息与发布者清单不一致");
        OfficialRoute = (OfficialRoute & 2) | (bypass ? 1 : 0);
        return verified;
    }
    internal List<Route> Routes(GitHubUpdates.Release r, int profile, bool mirrors) {
        string url = GitHubUpdates.Releases + "/download/" + Uri.EscapeDataString(r.tag_name) + "/" + Uri.EscapeDataString(r.Windows.name);
        bool bypass = (profile & 1) != 0;
        var routes = ReleaseRoutes(url, bypass, mirrors);
        if (r.Windows.id > 0) {
            var api = new Route("GitHub 附件 API", Api + "assets/" + r.Windows.id.ToString(CultureInfo.InvariantCulture), bypass, true);
            routes.Insert((profile & 2) == 0 ? 1 : 0, api);
        }
        return routes;
    }
    // Third-party components use a fixed publisher URL, never the Dock release API.
    internal static List<Route> ReleaseRoutes(string url, bool bypass, bool mirrors) {
        if (!url.StartsWith("https://github.com/", StringComparison.Ordinal)) throw new ArgumentException("GitHub release URL expected");
        var routes = new List<Route> { new Route("GitHub Releases", url, bypass) };
        if (mirrors) {
            routes.Add(new Route("GH-Proxy", Relay + url, bypass));
            routes.Add(new Route("GHFast", Fast + url, bypass));
        }
        return routes;
    }
    internal int Repair() {
        // Report direct connectivity only when both the official metadata and real ZIP bytes can be read.
        bool packageMissing = false;
        foreach (bool bypass in new[]{true, false}) {
            try {
                var release = Official(bypass);
                try { GitHubUpdates.RequireAsset(release); }
                catch (InvalidDataException) { packageMissing = true; continue; }
                var official = Routes(release, bypass ? 1 : 0, false);
                var samples = GitHubDownload.Measure(this, official, release.Windows.size);
                if (samples.Count > 0) return (bypass ? 1 : 0) | (samples[0].Route.AssetApi ? 2 : 0);
            } catch (Exception e) { if (!NetworkError(e)) throw; }
        }
        if (packageMissing) throw new IOException("已连上 GitHub，当前正式版缺少可校验的 Windows 更新包，暂时无法验证下载线路。");
        throw new IOException("版本接口或附件直连仍不可用。可开启「自动选择 GitHub 下载加速线路」后再检查更新。");
    }
}
