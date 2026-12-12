using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

internal static class StatusContrastTests {
    const BindingFlags Members = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
    const int ConfigurePalette = 0x8001;
    enum Scene { White, Black, Mixed, Split, FloatingWhite, FloatingBlack }
    static Type sampler;
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr hwnd, int message, IntPtr w, IntPtr l, int flags, int timeout, out IntPtr result);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    [DllImport("user32.dll")] static extern IntPtr GetTopWindow(IntPtr hwnd);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);

    static string WindowsCovering(Drawing.Point point) {
        var result = new List<string>();
        for (var w=GetTopWindow(IntPtr.Zero); w!=IntPtr.Zero && result.Count<8; w=GetWindow(w,2)) {
            if(!IsWindowVisible(w))continue;
            var frame=(Drawing.Rectangle)Invoke(sampler.Assembly.GetType("WindowFrame"),null,"DisplayBounds",w);
            if(!frame.Contains(point))continue;
            result.Add(Invoke(sampler,null,"WindowClass",w)+"["+GetWindowLong(w,-20).ToString("X")+"] "+frame);
        }
        return String.Join(" / ", result);
    }

    // Desktop pets and visual effects can have a monitor-sized transparent HWND.
    // Keep one above the ordinary window to detect misclassification of its bounds.
    sealed class TransparentOverlay : Forms.Form {
        internal TransparentOverlay() {
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = Forms.FormStartPosition.Manual;
            FormBorderStyle = Forms.FormBorderStyle.None;
            Opacity = .01;
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override Forms.CreateParams CreateParams {
            get {
                var p = base.CreateParams;
                p.ExStyle |= 0x08000020; // WS_EX_NOACTIVATE | WS_EX_TRANSPARENT
                return p;
            }
        }
    }
    sealed class Palette : Forms.Form {
        readonly Forms.Form right = new Forms.Form { Text = "Contrast test - right", BackColor = Drawing.Color.White, TopMost = true };
        readonly TransparentOverlay overlay = new TransparentOverlay();
        Scene scene;
        internal Palette() {
            Text = "Contrast test - left";
            TopMost = true;
            DoubleBuffered = true;
            Shown += (s,e) => { Console.WriteLine(Handle.ToInt64()); Console.Out.Flush(); };
            FormClosed += (s,e) => { overlay.Dispose(); right.Dispose(); };
        }
        protected override void OnPaint(Forms.PaintEventArgs e) {
            e.Graphics.Clear(scene == Scene.White || scene == Scene.FloatingWhite ? Drawing.Color.White : Drawing.Color.Black);
            if (scene == Scene.Mixed)
                e.Graphics.FillRectangle(Drawing.Brushes.White, ClientSize.Width / 2, 0, ClientSize.Width, ClientSize.Height);
        }
        protected override void WndProc(ref Forms.Message message) {
            if (message.Msg != ConfigurePalette) { base.WndProc(ref message); return; }
            scene = (Scene)message.WParam.ToInt32();
            var work = Forms.Screen.PrimaryScreen.WorkingArea;
            if (scene == Scene.Split) {
                WindowState = Forms.FormWindowState.Normal;
                Bounds = new Drawing.Rectangle(work.Left, work.Top, work.Width / 2, work.Height);
                right.StartPosition = Forms.FormStartPosition.Manual;
                right.Bounds = Drawing.Rectangle.FromLTRB(Bounds.Right, work.Top, work.Right, work.Bottom);
                right.Show();
                right.Refresh();
            } else {
                right.Hide();
                if (scene == Scene.FloatingBlack || scene == Scene.FloatingWhite) {
                    WindowState = Forms.FormWindowState.Normal;
                    Bounds = new Drawing.Rectangle(work.Left + work.Width/5, work.Top + work.Height/5, work.Width/2, work.Height/2);
                    if (!overlay.Visible) { overlay.Bounds = Forms.Screen.PrimaryScreen.Bounds; overlay.Show(this); }
                } else WindowState = Forms.FormWindowState.Maximized;
            }
            Activate();
            Refresh();
            message.Result = new IntPtr(1);
        }
    }

    static void Check(bool ok, string message) {
        if (!ok) throw new InvalidOperationException(message);
    }
    static object Invoke(Type type, object target, string name, params object[] args) {
        var method = type.GetMethod(name, Members);
        Check(method != null, "Missing " + type.Name + "." + name);
        return method.Invoke(target, args);
    }
    static T Field<T>(object target, string name) {
        return (T)target.GetType().GetField(name, Members).GetValue(target);
    }
    static bool WindowBackdrop(IntPtr hwnd, Forms.Screen screen) {
        return (bool)Invoke(sampler, null, "UseWindowBackdrop", hwnd, screen);
    }
    static double[] Sample(Drawing.Point[] buttons, Drawing.Rectangle shelf, Forms.Screen screen, bool window) {
        return (double[])Invoke(sampler, null, "Sample", buttons, shelf, screen, window);
    }
    static bool DarkInk(double luminance, bool? previous) {
        return (bool)Invoke(sampler, null, "DarkInk", luminance, previous);
    }
    static void Paint(IntPtr hwnd, Scene scene) {
        IntPtr result;
        Check(SendMessageTimeout(hwnd, ConfigurePalette, new IntPtr((int)scene), IntPtr.Zero, 2, 3000, out result) != IntPtr.Zero
            && result.ToInt32() == 1, "The test palette did not render " + scene);
        DwmFlush();
        Thread.Sleep(200);
    }
    static void MergedPalette() {
        double minimum=Double.PositiveInfinity;
        int cases=0;
        foreach(bool previous in new[]{false,true})
        for(int r=0;r<=255;r+=17)for(int g=0;g<=255;g+=17)for(int b=0;b<=255;b+=17) {
            var color=Drawing.Color.FromArgb(r,g,b);
            var tone=Invoke(sampler,null,"MergedPalette",color,previous);
            bool dark=Field<bool>(tone,"Dark");
            var surface=Field<Drawing.Color>(tone,"Surface");
            int behind=dark?0:255-surface.A;
            var background=Drawing.Color.FromArgb(behind+surface.A*surface.R/255,
                behind+surface.A*surface.G/255,behind+surface.A*surface.B/255);
            double l=(double)Invoke(sampler,null,"Luminance",background);
            minimum=Math.Min(minimum,dark?(l+.05)/.05:1.05/(l+.05));
            cases++;
        }
        Check(minimum>=4.5,"Merged label contrast is too low over a crossing stroke: "+minimum);
        foreach(bool previous in new[]{false,true})
            foreach(int value in new[]{112,116,120,124})
                Check(Field<bool>(Invoke(sampler,null,"MergedPalette",Drawing.Color.FromArgb(value,value,value),previous),"Dark")==previous,
                    "Merged controls flicker near mid-gray");
        Console.WriteLine("PASS {0} merged palette cases over opposite-color strokes, minimum center contrast {1:0.00}:1",cases,minimum);
    }
    static void NativeBackdrop() {
        var monitor = Forms.Screen.PrimaryScreen;
        var work = monitor.WorkingArea;
        // Keep the sampling band in the solid client areas, away from the user's running Dock.
        var shelf = new Drawing.Rectangle(work.X + work.Width/8, work.Y + work.Height*2/3, work.Width*3/4, 48);
        var buttons = new[] { new Drawing.Point(work.X + work.Width/4, shelf.Top+24), new Drawing.Point(work.X + work.Width*3/4, shelf.Top+24) };
        var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--palette") {
            UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true
        };
        using (var child = Process.Start(start)) {
            try {
                var ready = child.StandardOutput.ReadLineAsync();
                Check(ready.Wait(8000) && !String.IsNullOrEmpty(ready.Result), "Palette failed to open");
                var hwnd = new IntPtr(Int64.Parse(ready.Result));
                bool?[] previous = {null, null};
                foreach (var scene in new[]{ Scene.White, Scene.Black, Scene.Mixed, Scene.Split }) {
                    Paint(hwnd, scene);
                    Check(WindowBackdrop(hwnd, monitor), scene + " should select window content");
                    var samples = Sample(buttons, shelf, monitor, true);
                    Check(samples != null && samples.Length == buttons.Length, "Missing background samples");
                    for (int i = 0; i < buttons.Length; i++) {
                        bool white = scene == Scene.White || ((scene == Scene.Mixed || scene == Scene.Split) && i == 1);
                        bool dark = DarkInk(samples[i], previous[i]);
                        Check((white ? samples[i] >= .75 : samples[i] <= .12) && dark == white,
                            scene + " control " + i + " reported luminance " + samples[i] + ", dark ink " + dark);
                        previous[i] = dark;
                    }
                }
                var center = new Drawing.Point(work.Left + work.Width/2, work.Top + work.Height/2);
                var floatingShelf = new Drawing.Rectangle(center.X-50,center.Y-24,100,48);
                double? wallpaper = null;
                foreach (var scene in new[]{Scene.FloatingBlack,Scene.FloatingWhite}) {
                    Paint(hwnd, scene);
                    Check(!WindowBackdrop(hwnd, monitor), "Restored, floating window should select wallpaper");
                    var live=(Array)Invoke(sampler,null,"SampleMerged",new[]{floatingShelf},floatingShelf,monitor.Bounds,new[]{false});
                    var tone=live.GetValue(0);
                    Check(Field<bool>(tone,"Dark")==(scene==Scene.FloatingWhite),"Merged controls incorrectly followed wallpaper on "+scene);
                    var backdrop = Sample(new[]{center}, floatingShelf, monitor, false)[0];
                    if(wallpaper.HasValue && Math.Abs(backdrop-wallpaper.Value)>=.01)throw new InvalidOperationException(
                        "Ordinary window replaced wallpaper ("+wallpaper.Value+" -> "+backdrop+"), windows at "+center+" = "+WindowsCovering(center));
                    wallpaper = backdrop;
                }
                Check(!WindowBackdrop(IntPtr.Zero, monitor), "Desktop should select wallpaper");
                Console.WriteLine("PASS native maximized window, in-place black/white repaint, mixed colors, left-focused split and ordinary window source");
            } finally {
                if (!child.HasExited) {
                    child.CloseMainWindow();
                    if (!child.WaitForExit(2000)) { child.Kill(); child.WaitForExit(); }
                }
            }
        }
    }

    static void CheckInk(TextBlock element, bool dark, string name) {
        var ink = (SolidColorBrush)element.Foreground;
        Check(ink.Color == (dark ? Colors.Black : Colors.White), name + " text uses " + ink.Color);
    }
    static void WpfControls(Assembly app) {
        var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(application.Dispatcher));
        var type = app.GetType("ShellBars", true);
        Action noop = () => {};
        var bar = (Window)Activator.CreateInstance(type, noop, noop, noop, noop);
        var labels = new[] { "quickButton", "time", "bluetooth", "audio", "power" };
        try {
            bar.ShowActivated = false;
            bar.Show();
            Invoke(type, bar, "SetBarEdge", true);
            bar.Width = 650;
            bar.UpdateLayout();
            var getButtons = (IEnumerable<Button>)Invoke(type, bar, "BottomInkButtons");
            var buttons = getButtons.ToArray();
            var labelButtons = Field<Dictionary<TextBlock, Button>>(bar, "bottomLabels");
            var tray = Field<Button>(bar, "trayButton");
            var powerMenu = Field<Button>(bar, "powerMenuButton");
            foreach (var name in labels.Concat(new[]{"net"}))
                Check(buttons.Contains(labelButtons[Field<TextBlock>(bar, name)]), "Palette skips " + name);
            Check(buttons.Contains(tray) && buttons.Contains(powerMenu), "Palette skips a taskbar glyph");
            var wifi = Field<TextBlock>(bar, "bottomWifi");
            var path = (System.Windows.Shapes.Path)wifi.Inlines.OfType<InlineUIContainer>().Single().Child;
            foreach (bool dark in new[]{true, false, true}) {
                foreach(var button in buttons) Invoke(type, bar, "ApplyBottomInk", button, dark);
                bar.Dispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => {}));
                foreach(var name in labels) CheckInk(Field<TextBlock>(bar, name), dark, name);
                CheckInk((TextBlock)((Border)tray.Content).Child, dark, "tray");
                CheckInk((TextBlock)powerMenu.Content, dark, "power menu");
                Check(((SolidColorBrush)path.Stroke).Color == (dark ? Colors.Black : Colors.White), "Wi-Fi uses stale stroke");
            }
            Invoke(type, bar, "SetBarEdge", false);
            bar.Dispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => {}));
            foreach (var name in new[]{"time","bluetooth","audio","power"})
                CheckInk(Field<TextBlock>(bar, name), false, "restored top " + name);
            CheckInk((TextBlock)((Border)tray.Content).Child, false, "restored top tray");
            Console.WriteLine("PASS bottom clock, battery, Wi-Fi stroke, Bluetooth, sound, tray, control center and power menu; top bar restored");
        } finally {
            bar.Close();
            application.Shutdown();
        }
    }
    [STAThread] static int Main(string[] args) {
        try {
            SetThreadDpiAwarenessContext(new IntPtr(-4));
            if (args[0] == "--palette") { using(var fixture=new Palette()) Forms.Application.Run(fixture); return 0; }
            var app = Assembly.LoadFrom(args[0]);
            sampler = app.GetType("BottomStatusContrast", true);
            foreach (var color in new[]{ Drawing.Color.Black, Drawing.Color.White, Drawing.Color.Yellow, Drawing.Color.Navy }) {
                double luminance=(double)Invoke(sampler, null, "Luminance", color);
                Check(DarkInk(luminance, null) == (color == Drawing.Color.Yellow || color == Drawing.Color.White),
                    "Unreadable foreground on " + color.Name);
            }
            foreach(bool previous in new[]{true, false})
                Check(DarkInk(.18, previous) == previous, "Unnecessary color change near the contrast crossover");
            Check(!DarkInk(.10, true) && DarkInk(.25, false), "Old ink persisted beyond the crossover band");
            MergedPalette();
            NativeBackdrop();
            PanelSettingsTests.PrivateRegistry(args[1], () => WpfControls(app));
            return 0;
        } catch (Exception ex) {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
