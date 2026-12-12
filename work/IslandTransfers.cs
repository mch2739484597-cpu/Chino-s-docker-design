using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class IslandTransfers : IDisposable
{
    [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);

    static bool ExplorerWindow(IntPtr window)
    {
        return Desktop.IsWindowVisible(window) && string.Equals(WindowIdentity.ProcessName(window), "explorer", StringComparison.OrdinalIgnoreCase);
    }

    // Explorer publishes an aggregate percentage in the title of the operation
    // window. No UI Automation tree walk or messaging the foreground app.
    static readonly Regex Percent = new Regex(@"(?<![\d.,])(\d{1,3})\s*[%％]");
    IntPtr operation;
    Action showOperation;
    internal IslandActivity Explorer()
    {
        var window = IntPtr.Zero;
        for (int i = 0; i < 16; i++)
        {
            window = Desktop.FindWindowEx(IntPtr.Zero, window, "OperationStatusWindow", null);
            if (window == IntPtr.Zero) break;
            if (!ExplorerWindow(window)) continue;
            var caption = new StringBuilder(160);
            Desktop.GetWindowText(window, caption, caption.Capacity);
            var text = caption.ToString().Trim();
            var match = Percent.Match(text);
            int value;
            bool known = int.TryParse(match.Groups[1].Value, out value) && value <= 100;
            if (window != operation)
            {
                operation = window;
                showOperation = () => {
                    try
                    {
                        if (!ExplorerWindow(window)) return;
                        if (Desktop.IsIconic(window)) Desktop.ShowWindowAsync(window, 9);
                        Desktop.SetForegroundWindow(window);
                    }
                    catch (ArgumentException) { } // the operation already ended
                    catch (InvalidOperationException) { }
                };
            }
            return new IslandActivity {
                Id = "copy", Title = "资源管理器 · 文件操作",
                Subtitle = string.IsNullOrEmpty(text) ? "查看进度窗口" : text,
                Compact = known ? value + "%" : "文件操作", Progress = known ? (double?)(value / 100.0) : null,
                Color = "#61E198", Glyph = "\uE8C8", Priority = 46,
                ActionLabel = "查看进度", Open = showOperation
            };
        }
        operation = IntPtr.Zero;
        showOperation = null;
        return null;
    }

    static string Downloads()
    {
        var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        IntPtr folder;
        if (SHGetKnownFolderPath(ref id, 0x4000, IntPtr.Zero, out folder) != 0) return null;
        try { return Marshal.PtrToStringUni(folder); }
        finally { Marshal.FreeCoTaskMem(folder); }
    }

    static void OpenDownloads()
    {
        // Never run the downloaded file, even if its extension changes.
        using (Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "shell:Downloads")) { }
    }

    sealed class Transfer { internal long Length; internal DateTime Changed, Grew; }
    const int Limit = 48;
    readonly Dictionary<string, Transfer> tracked = new Dictionary<string, Transfer>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> queue = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    FileSystemWatcher watcher;
    DateTime nextAttempt;
    volatile bool rescan;
    internal bool Active { get { return watcher != null; } }

    void Track(object sender, FileSystemEventArgs args)
    {
        lock (queue) if (sender == watcher) Enqueue(args.FullPath);
    }

    void Enqueue(string path)
    {
        if (queue.Count >= Limit) return;
        string ext = Path.GetExtension(path);
        if (string.Equals(ext, ".crdownload", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ext, ".part", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ext, ".download", StringComparison.OrdinalIgnoreCase)) queue.Add(path);
    }

    void Watch(string folder)
    {
        if (string.IsNullOrEmpty(folder) || folder.StartsWith(@"\\") ||
            new DriveInfo(Path.GetPathRoot(folder)).DriveType == DriveType.Network || !Directory.Exists(folder)) return;
        watcher = new FileSystemWatcher(folder) {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite
        };
        watcher.Created += Track;
        watcher.Changed += Track;
        watcher.Renamed += Track;
        watcher.Error += (sender, e) => { if (watcher == sender) rescan = true; };
        watcher.EnableRaisingEvents = true;
        // Seed active downloads once. Subsequent polls only stat temporary files
        // and never enumerate a user's downloads directory on every refresh.
        foreach (var filter in new[] { "*.crdownload", "*.part", "*.download" })
            foreach (var path in Directory.EnumerateFiles(folder, filter))
            {
                lock (queue)
                {
                    if (queue.Count >= Limit) return;
                    Enqueue(path);
                }
            }
    }

    internal IslandActivity Download(bool enabled)
    {
        if (!enabled || rescan) Dispose();
        if (!enabled) return null;
        var now = DateTime.UtcNow;
        if (watcher == null)
        {
            if (now < nextAttempt) return null;
            nextAttempt = now.AddMinutes(2);
            Watch(Downloads());
            if (watcher == null) return null;
        }
        lock (queue)
        {
            foreach (var path in queue)
                if (tracked.Count < Limit && !tracked.ContainsKey(path)) tracked[path] = new Transfer { Length = -1, Changed = now };
            queue.Clear();
        }
        if (tracked.Count == 0) return null;
        int count = 0;
        long bytes = 0;
        foreach (var path in new List<string>(tracked.Keys))
        {
            var file = new FileInfo(path);
            if (!file.Exists || (file.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                tracked.Remove(path);
                continue;
            }
            var transfer = tracked[path];
            if (file.Length != transfer.Length)
            {
                transfer.Grew = transfer.Length >= 0 && file.Length > transfer.Length ? now : DateTime.MinValue;
                transfer.Length = file.Length;
                transfer.Changed = now;
            }
            if (now - transfer.Changed > TimeSpan.FromMinutes(2)) tracked.Remove(path);
            if (now - transfer.Grew > TimeSpan.FromSeconds(12)) continue;
            count++;
            bytes += transfer.Length;
        }
        if (count == 0) return null;
        string size = IslandMetrics.Bytes(bytes);
        return new IslandActivity {
            Id = "download", Title = count == 1 ? "浏览器下载" : count + " 项下载",
            Subtitle = "临时文件大小 " + size, Compact = size, Color = "#6ACAFF", Glyph = "\uE896",
            Priority = 45, ActionLabel = "打开下载", Open = OpenDownloads
        };
    }

    public void Dispose()
    {
        var previous = watcher;
        lock (queue) { watcher = null; queue.Clear(); }
        if (previous != null) previous.Dispose();
        tracked.Clear();
        rescan = false;
        nextAttempt = DateTime.MinValue;
    }
}
