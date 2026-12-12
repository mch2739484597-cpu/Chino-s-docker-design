using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Threading;

// Only the dispatcher reads preferences and updates the island. A stalled shell or
// driver must never back up work on the dispatcher, or start a second sample.
internal sealed class IslandFeeds : IDisposable
{
    readonly Action<IslandActivity> publish;
    readonly Action<string> clear;
    readonly Func<string,bool> enabled;
    readonly DispatcherTimer timer;
    readonly IslandMetrics metrics = new IslandMetrics();
    readonly IslandTransfers transfers = new IslandTransfers();
    readonly IslandLive live = new IslandLive();
    readonly Dictionary<string,IslandActivity> shown = new Dictionary<string,IslandActivity>();
    IslandActivity notification;
    DateTime noticeUntil;
    bool busy, disposed;

    internal IslandFeeds(Action<IslandActivity> publish, Action<string> clear, Func<string,bool> enabled)
    {
        this.publish = publish;
        this.clear = clear;
        this.enabled = enabled;
        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1250) };
        timer.Tick += Poll;
        timer.Start();
    }

    internal void Observe(string app, string text, Action open)
    {
        if (disposed || !enabled("live")) return;
        var next = IslandLive.FromNotice(app, text, open);
        if (next == null) return;
        notification = next;
        noticeUntil = DateTime.UtcNow.AddMinutes(2);
        Show("live", next);
    }

    internal void ForgetNotice()
    {
        notification = null;
        noticeUntil = DateTime.MinValue;
        Show("live", null);
    }

    void Show(string id, IslandActivity next)
    {
        if (disposed) return;
        if (next == null || !enabled(id))
        {
            if (shown.Remove(id)) clear(id);
            return;
        }
        IslandActivity previous;
        if (shown.TryGetValue(id, out previous) &&
            previous.Title == next.Title && previous.Subtitle == next.Subtitle &&
            previous.Compact == next.Compact && previous.Color == next.Color &&
            previous.Glyph == next.Glyph && previous.Progress == next.Progress &&
            previous.Open == next.Open) return;
        shown[id] = next;
        publish(next);
    }

    async void Poll(object sender, EventArgs args)
    {
        if (busy || disposed) return;
        bool stats = enabled("stats"), network = enabled("network"), copy = enabled("copy");
        bool download = enabled("download"), extensions = enabled("live");
        if (!extensions || DateTime.UtcNow >= noticeUntil) notification = null;
        if (!stats && !network && !copy && !download && !extensions &&
            shown.Count == 0 && !metrics.Active && !transfers.Active && !live.Active) return;
        busy = true;
        try
        {
            IslandActivity hardware = null, speed = null, operation = null, browser = null, local = null;
            await Task.Run(() => {
                // A missing performance provider must not disable transfers or notifications.
                try { hardware = metrics.Hardware(stats); } catch { metrics.Dispose(); }
                try { speed = metrics.Network(network); } catch { }
                try { if (copy) operation = transfers.Explorer(); } catch { }
                try { browser = transfers.Download(download); } catch { transfers.Dispose(); }
                try { local = live.Read(extensions); } catch { }
            });
            if (disposed) return;
            Show("stats", hardware);
            Show("network", speed);
            Show("copy", operation);
            Show("download", browser);
            Show("live", notification ?? local);
        }
        finally
        {
            busy = false;
            if (disposed) Release();
        }
    }

    void Release()
    {
        transfers.Dispose();
        metrics.Dispose();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop();
        timer.Tick -= Poll;
        notification = null;
        shown.Clear();
        if (!busy) Release();
    }
}

internal sealed class IslandMetrics : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Memory {
        internal uint Size, Load;
        internal ulong Physical, Available, Page, FreePage, Virtual, FreeVirtual, Extended;
    }
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref Memory memory);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    ulong lastIdle, lastTotal;
    readonly IslandGpu gpu = new IslandGpu();
    struct Traffic { internal long Received, Sent; }
    Dictionary<string,Traffic> last;
    long stamp;
    internal bool Active { get { return lastTotal != 0 || last != null; } }

    static void Details()
    {
        using (Process.Start(Path.Combine(Environment.SystemDirectory, "Taskmgr.exe"))) { }
    }

    internal IslandActivity Hardware(bool enabled)
    {
        if (!enabled) { Dispose(); return null; }
        ulong idle, kernel, user;
        if (!GetSystemTimes(out idle, out kernel, out user)) return null;
        var total = kernel + user;
        var valid = total > lastTotal && lastTotal != 0 && idle >= lastIdle;
        var cpu = valid ? Math.Max(0, 1 - (double)(idle - lastIdle) / (total - lastTotal)) : 0;
        lastIdle = idle;
        lastTotal = total;
        var video = gpu.Read();
        if (!valid) return null;
        var memory = new Memory { Size = (uint)Marshal.SizeOf(typeof(Memory)) };
        var ram = GlobalMemoryStatusEx(ref memory) ? memory.Load + "%" : "—";
        return new IslandActivity {
            Id = "stats", Title = "CPU " + cpu.ToString("0%") + "   ·   GPU " + (video.HasValue ? video.Value.ToString("0%") : "—"),
            Subtitle = "内存 " + ram, Compact = "CPU " + cpu.ToString("0%"), Progress = cpu,
            Color = "#79DDCA", Glyph = "\uE9D9", Priority = 15, ActionLabel = "任务管理器", Open = Details
        };
    }

    internal IslandActivity Network(bool enabled)
    {
        if (!enabled) { last = null; return null; }
        var now = Stopwatch.GetTimestamp();
        var elapsed = (now - stamp) / (double)Stopwatch.Frequency;
        var sample = new Dictionary<string,Traffic>();
        long received = 0, sent = 0;
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.OperationalStatus != OperationalStatus.Up ||
                adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                adapter.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
            try
            {
                var totals = adapter.GetIPStatistics();
                var current = new Traffic { Received = totals.BytesReceived, Sent = totals.BytesSent };
                sample[adapter.Id] = current;
                Traffic prior;
                if (last == null || !last.TryGetValue(adapter.Id, out prior)) continue;
                received += Math.Max(0, current.Received - prior.Received);
                sent += Math.Max(0, current.Sent - prior.Sent);
            }
            catch (NetworkInformationException) { } // disconnected during the sample
        }
        var first = last == null;
        stamp = now;
        last = sample;
        if (first || elapsed <= 0) return null;
        string down = Bytes(received / elapsed) + "/s", up = Bytes(sent / elapsed) + "/s";
        return new IslandActivity {
            Id = "network", Title = "下载 " + down, Subtitle = "上传 " + up, Compact = "↓" + down,
            Glyph = "\uE839", Color = "#65B9FF", Priority = 15, ActionLabel = "任务管理器", Open = Details
        };
    }

    internal static string Bytes(double bytes)
    {
        if (bytes >= 1L << 30) return (bytes / (1L << 30)).ToString("0.#") + " GB";
        if (bytes >= 1 << 20) return (bytes / (1 << 20)).ToString("0.#") + " MB";
        if (bytes >= 1024) return (bytes / 1024).ToString("0.#") + " KB";
        return bytes.ToString("0") + " B";
    }

    public void Dispose() { lastTotal = 0; gpu.Dispose(); }
}

// PDH reports percentages per process and engine. Add processes for each
// physical engine, then use the busiest engine, not the sum across engines.
internal sealed class IslandGpu : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Value { internal uint Status; internal double Percent; }
    [StructLayout(LayoutKind.Sequential)] struct Item { internal IntPtr Name; internal Value Data; }
    [DllImport("pdh.dll", CharSet=CharSet.Unicode)] static extern uint PdhOpenQuery(string source, IntPtr user, out IntPtr query);
    [DllImport("pdh.dll", CharSet=CharSet.Unicode)] static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr user, out IntPtr counter);
    [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll", CharSet=CharSet.Unicode)] static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);
    [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
    IntPtr query, counter;
    DateTime retry;

    internal double? Read()
    {
        if (DateTime.UtcNow < retry) return null;
        try
        {
            bool first = query == IntPtr.Zero;
            if (first && (PdhOpenQuery(null, IntPtr.Zero, out query) != 0 ||
                PdhAddEnglishCounter(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out counter) != 0))
                return Unavailable();
            if (PdhCollectQueryData(query) != 0) return Unavailable();
            if (first) return null;
            const uint format = 0x200; // PDH_FMT_DOUBLE
            uint size = 0, count;
            PdhGetFormattedCounterArray(counter, format, ref size, out count, IntPtr.Zero);
            if (size == 0 || size > 4 * 1024 * 1024) return Unavailable();
            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                int stride = Marshal.SizeOf(typeof(Item));
                if (PdhGetFormattedCounterArray(counter, format, ref size, out count, buffer) != 0 ||
                    count > size / stride) return null;
                var engines = new Dictionary<string,double>();
                double peak = 0;
                bool valid = false;
                for (int i = 0; i < count; i++)
                {
                    var item = (Item)Marshal.PtrToStructure(IntPtr.Add(buffer, i * stride), typeof(Item));
                    if (item.Data.Status > 1 || item.Name == IntPtr.Zero || double.IsNaN(item.Data.Percent)) continue;
                    valid = true;
                    if (item.Data.Percent <= 0) continue;
                    var name = Marshal.PtrToStringUni(item.Name);
                    int start = name.IndexOf("_luid_", StringComparison.OrdinalIgnoreCase);
                    string key = start < 0 ? name : name.Substring(start);
                    double sum;
                    engines.TryGetValue(key, out sum);
                    engines[key] = sum + item.Data.Percent;
                    peak = Math.Max(peak, engines[key]);
                }
                return valid ? (double?)Math.Min(1, peak / 100) : null;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch (Exception) { return Unavailable(); }
    }

    double? Unavailable() { Dispose(); retry = DateTime.UtcNow.AddMinutes(2); return null; }
    public void Dispose()
    {
        if (query != IntPtr.Zero) PdhCloseQuery(query);
        query = counter = IntPtr.Zero;
    }
}

// Passive, per-user interchange. No paths, URIs, actions or code from a
// source file are accepted. The single bounded record expires even if its
// writer exits unexpectedly. Deleting it withdraws the activity immediately.
internal sealed class IslandLive
{
    [DataContract]
    sealed class Record
    {
        [DataMember(Name="type")] internal string Kind { get; set; }
        [DataMember(Name="title")] internal string Title { get; set; }
        [DataMember(Name="subtitle")] internal string Subtitle { get; set; }
        [DataMember(Name="compact")] internal string Compact { get; set; }
        [DataMember(Name="progress")] internal double? Progress { get; set; }
        [DataMember(Name="ttl")] internal int? Ttl { get; set; }
    }
    readonly string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LumaDock", "LiveActivity.json");
    DateTime written, expires;
    IslandActivity cached;
    internal bool Active { get { return cached != null; } }

    internal IslandActivity Read(bool enabled)
    {
        if (!enabled) return cached = null;
        var info = new FileInfo(path);
        var now = DateTime.UtcNow;
        if (!info.Exists || info.Length == 0 || info.Length > 4096 ||
            (info.Attributes & FileAttributes.ReparsePoint) != 0 ||
            info.LastWriteTimeUtc > now.AddSeconds(2) || info.LastWriteTimeUtc < now.AddHours(-1))
            return cached = null;
        if (cached != null && info.LastWriteTimeUtc == written)
            return now < expires ? cached : (cached = null);
        Record data;
        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var input = new BinaryReader(file))
        {
            var bytes = input.ReadBytes(4097);
            if (bytes.Length > 4096) return null;
            int offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            using (var json = new MemoryStream(bytes, offset, bytes.Length - offset))
                data = (Record)new DataContractJsonSerializer(typeof(Record)).ReadObject(json);
        }
        if (data == null || string.IsNullOrWhiteSpace(data.Title)) return cached = null;
        written = info.LastWriteTimeUtc;
        expires = written.AddSeconds(Math.Max(1, Math.Min(3600, data.Ttl ?? 300)));
        if (now >= expires) return cached = null;
        cached = Card(data.Kind, Clean(data.Title, 48), Clean(data.Subtitle, 96));
        if (!string.IsNullOrWhiteSpace(data.Compact)) cached.Compact = Clean(data.Compact, 12);
        if (data.Progress >= 0 && data.Progress <= 1) cached.Progress = data.Progress;
        return cached;
    }

    static string Clean(string text, int limit)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var result = new StringBuilder();
        foreach (char c in text)
        {
            if (result.Length >= limit) break;
            if (char.IsControl(c)) result.Append(' ');
            else if (!(c >= '\u202A' && c <= '\u202E') && !(c >= '\u2066' && c <= '\u2069')) result.Append(c);
        }
        if (result.Length > 0 && char.IsHighSurrogate(result[result.Length - 1])) result.Length--;
        return result.ToString().Trim();
    }

    static bool ContainsAny(string text, params string[] terms)
    {
        foreach (var term in terms) if (text.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

    internal static IslandActivity FromNotice(string app, string text, Action open)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var source = Clean(app, 36);
        var body = Clean(text, 160);
        string kind;
        if (ContainsAny(body, "骑手已", "骑手正", "外卖已", "正在配送", "配送中", "包裹正在", "out for delivery", "order is on the way")) kind = "delivery";
        else if (ContainsAny(body, "司机已", "司机距", "车辆已接单", "前往上车点", "行程开始", "driver is arriving", "your driver")) kind = "ride";
        else if (ContainsAny(body, "登机口", "开始登机", "航班延误", "航班已", "boarding gate", "now boarding")) kind = "flight";
        else if (ContainsAny(body, "实时比分", "半场比分", "全场比分", "live score", "half-time score")) kind = "sports";
        else if (ContainsAny(body, "运动记录中", "训练已开始", "锻炼已完成", "公里配速", "workout started", "workout complete")) kind = "workout";
        else if (ContainsAny(source, "手机连接", "连接至手机", "Phone Link", "跨设备体验", "Intel Unison", "多屏协同", "手机互联")) kind = "phone";
        else return null;
        var result = Card(kind, source, Clean(body, 96));
        result.Open = open;
        if (open != null) result.ActionLabel = "打开";
        return result;
    }

    static IslandActivity Card(string kind, string title, string subtitle)
    {
        var card = new IslandActivity { Id = "live", Title = title, Subtitle = subtitle, Priority = 48 };
        switch (kind)
        {
            case "delivery": card.Compact = "配送动态"; card.Color = "#FFD60A"; card.Glyph = "\uE7B8"; break;
            case "ride": card.Compact = "行程动态"; card.Color = "#FF9F0A"; card.Glyph = "\uE804"; break;
            case "flight": card.Compact = "航班动态"; card.Color = "#64D2FF"; card.Glyph = "\uE709"; break;
            case "sports": card.Compact = "赛事比分"; card.Color = "#30D158"; card.Glyph = "\uE735"; break;
            case "workout": card.Compact = "运动记录"; card.Color = "#FF375F"; card.Glyph = "\uEB51"; break;
            case "phone": card.Compact = "手机消息"; card.Color = "#BF5AF2"; card.Glyph = "\uE8EA"; break;
            case "transfer": card.Compact = "传输动态"; card.Color = "#5EAEFF"; card.Glyph = "\uE896"; break;
            default: card.Compact = "实时活动"; card.Color = "#64D2FF"; card.Glyph = "\uE9D9"; break;
        }
        if (string.IsNullOrEmpty(card.Title)) card.Title = card.Compact;
        return card;
    }
}
