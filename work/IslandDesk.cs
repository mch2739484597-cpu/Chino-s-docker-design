using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using UI = IslandTools;

internal sealed partial class IslandDesk : IDisposable
{
    readonly Action<IslandActivity> publish;
    readonly Action<string> clear;
    readonly Func<string,bool> enabled;
    internal Action<string> Navigate { get; set; }
    readonly ControlTemplate rounded = UI.RoundedButton();
    static SolidColorBrush Ink(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r,g,b));
        brush.Freeze();
        return brush;
    }
    static readonly Brush Gold = Ink(255,203,109), Sky = Ink(104,210,255), Violet = Ink(200,163,255),
        Hint = Ink(181,183,197), Surface = Ink(35,35,40), Background = Ink(17,18,22);
    DispatcherTimer clock;
    CancellationTokenSource request;
    bool disposed;

    internal IslandDesk(Action<IslandActivity> publish, Action<string> clear, Func<string,bool> enabled)
    {
        this.publish = publish;
        this.clear = clear;
        this.enabled = enabled;
    }

    internal FrameworkElement Page(string id)
    {
        if (disposed || !enabled(id)) return UI.Label("已停用此工具", Hint);
        var page = new Border { Width = 368, MaxHeight = 310, Background = Background, Padding = new Thickness(12,4,12,10) };
        page.Child = id == "weather" ? WeatherPage() : id == "world" ? WorldPage() : WallpaperPage();
        return page;
    }

    void Stop()
    {
        if (clock != null) { clock.Stop(); clock = null; }
        StopWeather();
    }
    public void Dispose() { disposed = true; Stop(); Navigate = null; }

    void Result(string id, string title, string summary, string compact, string glyph, string color, Action afterOpen = null)
    {
        if (disposed || !enabled(id)) return;
        var activity = new IslandActivity {
            Id = id, Title = title, Subtitle = summary, Compact = compact,
            Glyph = glyph, Color = color, Seconds = 8, Priority = 52
        };
        if (Navigate != null)
        {
            activity.ActionLabel = "查看";
            activity.Open = () => {
                if (disposed || !enabled(id) || Navigate == null) return;
                Navigate(id);
                if (afterOpen != null) afterOpen();
            };
        }
        publish(activity);
    }

    Button Button(string title, Brush tint, Action run, string glyph = null)
    {
        var content = glyph == null ? UI.Label(title,tint) : UI.Symbol(glyph,tint);
        content.HorizontalAlignment = HorizontalAlignment.Center;
        content.FontWeight = FontWeights.SemiBold;
        var b = new Button {
            Content = content, Template = rounded, Background = Surface, Cursor = Cursors.Hand,
            MinHeight = 36, MinWidth = 36, Padding = new Thickness(10,3,10,3), Margin = new Thickness(2), ToolTip = title
        };
        AutomationProperties.SetName(b,title);
        b.Click += (s,e) => { e.Handled = true; if (!disposed) run(); };
        b.IsEnabledChanged += delegate { b.Opacity = b.IsEnabled ? 1 : .48; };
        return b;
    }
    static TextBlock Center(string value, Brush tint, double size)
    {
        var t = UI.Label(value,tint,size);
        t.TextAlignment = TextAlignment.Center;
        return t;
    }
    static Border Tile(FrameworkElement child, double height, Brush fill = null)
    {
        return new Border { Height = height, Background = fill ?? Surface, Child = child,
            CornerRadius = new CornerRadius(16), Margin = new Thickness(2,4,2,4), Padding = new Thickness(12,7,12,7) };
    }

    // A Windows time-zone ID, rather than a fixed UTC offset, keeps daylight
    // saving transitions and changes to the local time zone correct.
    sealed class CityClock
    {
        internal string Name;
        internal TimeZoneInfo Zone;
    }
    static List<CityClock> Cities()
    {
        var cities = new List<CityClock>();
        var zones = TimeZoneInfo.GetSystemTimeZones();
        foreach (var pair in new[] {
            "北京|China Standard Time","新加坡|Singapore Standard Time","东京|Tokyo Standard Time",
            "伦敦|GMT Standard Time","纽约|Eastern Standard Time","巴黎|Romance Standard Time",
            "柏林|W. Europe Standard Time","旧金山|Pacific Standard Time","温哥华|Pacific Standard Time",
            "悉尼|AUS Eastern Standard Time","首尔|Korea Standard Time","迪拜|Arabian Standard Time",
            "新德里|India Standard Time","曼谷|SE Asia Standard Time","奥克兰|New Zealand Standard Time",
            "莫斯科|Russian Standard Time","开罗|Egypt Standard Time","圣保罗|E. South America Standard Time"
        })
        {
            var parts = pair.Split('|');
            var zone = zones.FirstOrDefault(z => z.Id == parts[1]);
            if (zone != null) cities.Add(new CityClock { Name = parts[0], Zone = zone });
        }
        foreach (var zone in zones)
            if (!cities.Any(c => c.Zone.Id == zone.Id)) cities.Add(new CityClock { Name = zone.DisplayName, Zone = zone });
        return cities;
    }
    FrameworkElement WorldPage()
    {
        var panel = new StackPanel();
        var list = new StackPanel();
        var cities = Cities();
        var selected = IslandOptions.Read("WorldCities","北京|伦敦|纽约").Split('|')
            .Select(name => cities.FirstOrDefault(c => c.Name == name)).Where(c => c != null).Distinct().Take(12).ToList();
        bool adding = false;
        var status = UI.Label("",Hint,12);
        Action render = null;
        var toggle = Button("选择城市",Sky,() => { adding = !adding; render(); });
        panel.Children.Add(UI.Row(status,toggle));
        var scroll = UI.Scroll(list,238);
        panel.Children.Add(scroll);
        var stamp = DateTime.MinValue;
        render = () => {
            list.Children.Clear();
            status.Text = adding ? "选择要显示的时区" : "本地时间与 " + selected.Count + " 个时区";
            ((TextBlock)toggle.Content).Text = adding ? "完成" : "选择城市";
            Action save = () => { IslandOptions.Save("WorldCities",string.Join("|",selected.Select(c => c.Name))); render(); };
            if (adding)
            {
                foreach (var c in cities)
                {
                    bool pinned = selected.Contains(c);
                    string label = c.Name == c.Zone.DisplayName ? c.Name : c.Name + "   " + c.Zone.DisplayName;
                    var b = Button((pinned ? "✓  " : "+  ") + label,pinned ? Sky : Brushes.White,() => {
                        if (pinned) selected.Remove(c);
                        else if (selected.Count < 12) selected.Add(c);
                        else { status.Text = "已选满 12 个时区，请先移除"; return; }
                        save();
                    });
                    ((TextBlock)b.Content).HorizontalAlignment = HorizontalAlignment.Left;
                    list.Children.Add(b);
                }
                return;
            }
            DateTime utc = DateTime.UtcNow, local = utc.ToLocalTime();
            stamp = utc;
            foreach (var c in new[] { new CityClock { Name = "本地", Zone = TimeZoneInfo.Local } }.Concat(selected))
            {
                var now = TimeZoneInfo.ConvertTimeFromUtc(utc,c.Zone);
                var diff = now - local;
                string day = now.Date == local.Date ? "今天" : now.Date < local.Date ? "昨天" : "明天";
                string offset = diff == TimeSpan.Zero ? "同一时间" : (diff < TimeSpan.Zero ? "慢 " : "快 ") +
                    diff.Duration().TotalHours.ToString("0.##") + " 小时";
                bool light = now.Hour >= 6 && now.Hour < 18;
                var desc = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                desc.Children.Add(UI.Label(c.Name,null,14));
                desc.Children.Add(UI.Label(day + "  " + now.ToString("M/d") + "   ·   " + offset,Hint,11));
                var value = UI.Label(now.ToString("HH:mm"),light ? Gold : Sky,24);
                value.FontFamily = new FontFamily("Segoe UI Semibold");
                var tile = Tile(UI.Row(desc,value),51);
                tile.ToolTip = c.Zone.DisplayName;
                list.Children.Add(tile);
            }
        };
        render();
        var ticker = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        ticker.Tick += delegate {
            var now = DateTime.UtcNow;
            if (!adding && (now.Minute != stamp.Minute || Math.Abs((now-stamp).TotalSeconds) > 60)) render();
        };
        panel.Loaded += delegate {
            if (disposed) return;
            if (clock != null && clock != ticker) clock.Stop();
            clock = ticker;
            ticker.Start();
        };
        panel.Unloaded += delegate { ticker.Stop(); if (ticker == clock) clock = null; };
        return panel;
    }

    [DllImport("user32.dll",CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool SystemParametersInfo(uint action, uint param, string path, uint flags);
    static bool LocalPicture(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length < 4 || path[1] != ':' || path[2] != '\\') return false;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext != ".png" && ext != ".jpg" && ext != ".jpeg" && ext != ".bmp") return false;
        if (new DriveInfo(path.Substring(0,3)).DriveType == DriveType.Network) return false;
        var info = new FileInfo(path);
        return info.Exists && info.Length <= 64 * 1024 * 1024 && (info.Attributes & FileAttributes.ReparsePoint) == 0;
    }
    internal static BitmapImage Preview(string path)
    {
        if (!LocalPicture(path)) return null;
        using (var file = File.OpenRead(path))
        {
            // Bound both axes. Constraining only the width would enlarge very
            // narrow portrait images into a potentially enormous allocation.
            var frame = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            int width = frame.PixelWidth, height = frame.PixelHeight;
            if (width < 1 || height < 1 || (long)width * height > 64000000 || width > 32768 || height > 32768) return null;
            file.Position = 0;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = file;
            if (width > 680 || height > 480)
            {
                if (width * 480 > height * 680) image.DecodePixelWidth = 680;
                else image.DecodePixelHeight = 480;
            }
            image.EndInit();
            image.Freeze();
            return image;
        }
    }
    FrameworkElement WallpaperPage()
    {
        var box = new StackPanel();
        var favorites = IslandOptions.Read("WallpaperStars").Split(new[]{'|'},StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(16).ToList();
        var title = UI.Label("",Hint,12);
        var name = Center("选择一张本地图片预览",Hint,13);
        var preview = Tile(name,160);
        var note = Center("支持 JPG、PNG 和 BMP，单张不超过 64 MB",Hint,11.5);
        string selected = null;
        bool loaded = false, applying = false;
        int version = 0;
        Action update = null;
        Action<string> select = null;
        Func<int> index = () => favorites.FindIndex(f => string.Equals(f,selected,StringComparison.OrdinalIgnoreCase));
        Action<int> browse = delta => {
            if (favorites.Count == 0) return;
            int target = index() < 0 ? 0 : (index() + delta + favorites.Count) % favorites.Count;
            select(favorites[target]);
        };
        var back = Button("上一张收藏",Violet,() => browse(-1),"\uE76B");
        var next = Button("下一张收藏",Violet,() => browse(1),"\uE76C");
        box.Children.Add(UI.Row(title,back,next));
        box.Children.Add(preview);
        var pick = Button("选择图片",Violet,() => {
            try
            {
                var dialog = new OpenFileDialog { Title = "预览本地壁纸", CheckFileExists = true,
                    Filter = "图片 (*.jpg, *.jpeg, *.png, *.bmp)|*.jpg;*.jpeg;*.png;*.bmp" };
                if (dialog.ShowDialog(Window.GetWindow(box)) == true && !disposed) select(dialog.FileName);
            }
            catch (Exception) { note.Text = "无法选择图片，请重试"; }
        });
        var star = Button("收藏",Gold,() => {
            int i = index();
            if (i >= 0) favorites.RemoveAt(i);
            else if (loaded && favorites.Count < 16) favorites.Add(selected);
            else { note.Text = "已收藏 16 张，请先取消部分收藏"; return; }
            IslandOptions.Save("WallpaperStars",string.Join("|",favorites));
            update();
            note.Text = i >= 0 ? "已取消收藏，原文件保留" : "已收藏图片路径，原文件保留在原处";
        });
        var apply = Button("设为壁纸",Sky,async () => {
            if (!loaded || applying || !enabled("wallpaper")) return;
            applying = true;
            update();
            string path = selected;
            try
            {
                bool changed = await Task.Run(() => LocalPicture(path) && SystemParametersInfo(0x14,0,path,3));
                if (disposed) return;
                note.Text = changed ? "已应用到 Windows 桌面" : "系统未能应用图片，请检查文件或壁纸设置";
                if (changed) Result("wallpaper","桌面壁纸已更新",Path.GetFileName(path),"已应用","\uEB9F","#C8A3FF");
            }
            catch (Exception) { note.Text = "未能应用壁纸，请检查图片"; }
            finally { applying = false; update(); }
        });
        var actions = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
        actions.Children.Add(pick); actions.Children.Add(star); actions.Children.Add(apply);
        box.Children.Add(actions);
        box.Children.Add(note);
        update = () => {
            int i = index();
            title.Text = i < 0 ? "本地收藏  ·  " + favorites.Count + " 张" : "本地收藏  ·  " + (i + 1) + " / " + favorites.Count;
            ((TextBlock)star.Content).Text = i < 0 ? "收藏" : "取消收藏";
            back.IsEnabled = next.IsEnabled = favorites.Count > 0 && !applying;
            pick.IsEnabled = !applying;
            star.IsEnabled = (loaded || i >= 0) && !applying;
            apply.IsEnabled = loaded && !applying;
        };
        select = async path => {
            int ticket = ++version;
            selected = path;
            loaded = false;
            preview.Background = Surface;
            name.Text = "正在载入预览…";
            note.Text = "选择后仅预览，点击设为壁纸才会更改桌面";
            update();
            BitmapImage image = null;
            try { image = await Task.Run(() => Preview(path)); } catch (Exception) { }
            if (ticket != version || disposed) return;
            loaded = image != null;
            if (loaded)
            {
                preview.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
                name.Text = "";
                note.Text = Path.GetFileName(path);
            }
            else { name.Text = "图片不可用"; note.Text = "检查文件是否存在、格式是否受支持或是否超过 64 MB"; }
            update();
        };
        update();
        if (favorites.Count > 0) select(favorites[0]);
        return box;
    }
}
