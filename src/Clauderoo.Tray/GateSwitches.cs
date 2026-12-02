using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using Clauderoo.Core;
using WpfApplication = System.Windows.Application;
using WpfKeyboard = System.Windows.Input.Keyboard;

namespace Clauderoo.Tray;

/// <summary>
/// The gate's measurement switches (Task 2 of the modern UI plan). Undocumented and for developers only. They run
/// before the single-instance mutex, so they work next to a running tray, and they never use the user's clauderoo home.
/// <list type="bullet">
/// <item><c>--measure-start &lt;home&gt;</c>: starts the tray on a throwaway home (a folder in the temp directory) and
/// exits once the tray icon is up and the message loop is idle. Writes the milliseconds since the process started to
/// <c>&lt;home&gt;\measure-start.txt</c>. With <c>--first-window &lt;ms&gt;</c> it then waits that long, opens
/// SampleWindow (off screen, not activated) and writes how long that took, from the call to ContentRendered, to
/// <c>&lt;home&gt;\measure-first-window.txt</c>, then the same for a second window (measure-second-window.txt), before
/// exiting. <c>--no-warm-up</c> turns off the tray's WPF warm-up. <c>--manage</c> starts it as <c>clauderoow --manage</c>
/// does (the main window opens on a profile) and writes what the window shows to <c>&lt;home&gt;\measure-main.txt</c>.</item>
/// <item><c>--sample-window light|dark [--backdrop mica|acrylic|none] [--hold &lt;ms&gt;] [--report &lt;file&gt;] [--no-interop]</c>: shows SampleWindow
/// from the WinForms loop (as WpfHost.ShowModeless does, or without the keyboard interop), types "abc", Tab, "x" into
/// it by posting key messages to its window through the message loop, reads the two text boxes back, and records the
/// DWM backdrop before and after a theme switch. Exits 0 when the typed text arrived, 3 when it didn't.</item>
/// </list>
/// </summary>
internal static class GateSwitches
{
    public const string MeasureStart = "--measure-start";
    public const string SampleWindowSwitch = "--sample-window";

    /// <summary>The exit code when a switch matched, or null to start the tray as usual.</summary>
    public static int? TryRun(string[] args)
    {
        if (args.Length == 0) return null;
        if (Is(args[0], MeasureStart)) return RunMeasureStart(args);
        if (Is(args[0], SampleWindowSwitch)) return RunSampleWindow(args);
        return null;
    }

    private static bool Is(string a, string name) => string.Equals(a, name, StringComparison.OrdinalIgnoreCase);

    private static string? Option(string[] args, string name)
    {
        var i = Array.FindIndex(args, a => Is(a, name));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    // ---------- --measure-start ----------

    private static int RunMeasureStart(string[] args)
    {
        // Only a folder in the temp directory: this switch must never run the tray on a real home.
        if (args.Length < 2) return 2;
        var home = Path.GetFullPath(args[1]);
        var temp = Path.GetFullPath(Path.GetTempPath());
        if (!home.StartsWith(temp, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(home)) return 2;
        var paths = new ClauderooPaths(home);

        AppLog.Start(paths, "tray");
        ApplicationConfiguration.Initialize();
        Program.StartWpf(paths);
        var firstWindowAfter = int.TryParse(Option(args, "--first-window"), out var after) ? after : -1;
        if (args.Any(a => Is(a, "--no-warm-up"))) TrayContext.WpfWarmUpDelayMs = 0;
        // Not `using`: Application.Run disposes the context when its thread exits.
        var manage = args.Any(a => Is(a, "--manage"));
        var context = new TrayContext(openProfiles: manage, isolatedHome: paths);
        EventHandler? idle = null;
        idle = async (_, _) =>
        {
            Application.Idle -= idle;
            var ms = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
            File.WriteAllText(Path.Combine(home, "measure-start.txt"), ms.ToString("F0", CultureInfo.InvariantCulture));
            if (manage)
            {
                await Task.Delay(1000); // the window's first layout and its background reads
                var main = UiWindows.Main;
                File.WriteAllText(Path.Combine(home, "measure-main.txt"), main == null ? "no main window"
                    : $"visible={main.IsVisible} profile={main.Model.SelectedProfile} tab={main.Model.TabKey} page={main.Model.PageKey} " +
                      $"profiles={string.Join(",", main.Model.Profiles.Select(p => p.Name))} title={main.Model.WindowTitle}");
            }
            if (firstWindowAfter >= 0)
            {
                await Task.Delay(firstWindowAfter);
                // The first window, then a second one: what a later open costs once everything is loaded.
                foreach (var file in new[] { "measure-first-window.txt", "measure-second-window.txt" })
                {
                    var clock = Stopwatch.StartNew();
                    var w = new SampleWindow
                    {
                        ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000,
                        WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
                    };
                    var rendered = new TaskCompletionSource();
                    w.ContentRendered += (_, _) => rendered.TrySetResult();
                    WpfHost.ShowModeless(w);
                    await rendered.Task;
                    File.WriteAllText(Path.Combine(home, file), clock.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture));
                    w.Close();
                    await Task.Delay(300);
                }
            }
            context.ExitThread();
        };
        Application.Idle += idle;
        Application.Run(context);
        return 0;
    }

    // ---------- --sample-window ----------

    private const int WmKeyDown = 0x0100, WmKeyUp = 0x0101;
    private const int VkTab = 0x09;
    private const int DwmwaSystemBackdropType = 38;

    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);

    private static int RunSampleWindow(string[] args)
    {
        var theme = args.Length > 1 ? ThemeService.Parse(args[1]) : AppTheme.Light;
        var hold = int.TryParse(Option(args, "--hold"), out var h) ? h : 0;
        var reportFile = Option(args, "--report");
        var interop = !args.Any(a => Is(a, "--no-interop"));
        var backdrop = Option(args, "--backdrop")?.ToLowerInvariant() switch
        {
            "acrylic" => Backdrop.Acrylic,
            "none" => Backdrop.None,
            _ => Backdrop.Mica,
        };

        ApplicationConfiguration.Initialize();
        ThemeService.Apply(theme);
        WpfHost.EnsureStarted();

        var report = new StringBuilder();
        void Line(string key, object? value) => report.Append(key).Append(": ").Append(value).AppendLine();
        var ok = false;
        var context = new ApplicationContext();
        var w = new SampleWindow { Topmost = hold > 0 }; // on top while held, so a screen capture sees it
        var hwnd = IntPtr.Zero;
        var probing = false;
        // Subscribed before the window is shown, so it runs before WpfHost's own handler: it sees what WPF-UI's
        // ApplicationThemeManager left on the window, before WpfHost applies the material again.
        ThemeService.Changed += () =>
        {
            if (probing) Line("afterThemeSwitch.beforeWpfHostHandler.backdropType", BackdropType(hwnd));
        };

        w.ContentRendered += async (_, _) =>
        {
            try
            {
                hwnd = new WindowInteropHelper(w).Handle;
                Line("contentRendered.msSinceProcessStart",
                    ((DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds).ToString("F0", CultureInfo.InvariantCulture));
                Line("theme", $"{ThemeService.Setting} (IsDark={ThemeService.IsDark})");
                Line("requestedBackdrop", backdrop);
                Line("hwnd", hwnd.ToInt64().ToString(CultureInfo.InvariantCulture));
                Line("keyboardInterop", WpfHost.HasKeyboardInterop(w));
                Line("isApplicationMainWindow", ReferenceEquals(WpfApplication.Current.MainWindow, w));
                Line("backdropType.afterShow", BackdropType(hwnd));
                Line("windowBackdropType", w.WindowBackdropType);
                Line("foreground.atShow", GetForegroundWindow() == hwnd);

                // The test hook: the keys go into the thread's queue for this window, so the WinForms message loop has
                // to hand them to WPF (ElementHost.EnableModelessKeyboardInterop) for them to arrive and for Tab to move.
                w.Activate();
                w.First.Focus();
                WpfKeyboard.Focus(w.First);
                Line("first.focused", w.First.IsKeyboardFocused);
                // One key at a time: TranslateMessage queues each WM_CHAR behind whatever is already posted, so keys
                // posted all at once would have their characters arrive after the Tab.
                foreach (var vk in new[] { 'A', 'B', 'C', (char)VkTab, 'X' })
                {
                    Key(hwnd, vk);
                    await Task.Delay(60);
                }
                await Task.Delay(300);
                Line("typed.first", Quote(w.First.Text));
                Line("typed.second", Quote(w.Second.Text));
                ok = w.First.Text == "abc" && w.Second.Text == "x";
                Line("keyboard", ok ? "ok" : "FAILED");

                if (hold > 0)
                {
                    File.WriteAllText((reportFile ?? Path.Combine(Path.GetTempPath(), "sample-window")) + ".hwnd",
                        hwnd.ToInt64().ToString(CultureInfo.InvariantCulture));
                    await Task.Delay(hold); // a driver captures the window and sends its own keys meanwhile
                    Line("afterHold.first", Quote(w.First.Text));
                    Line("afterHold.second", Quote(w.Second.Text));
                    Line("foreground.afterHold", GetForegroundWindow() == hwnd);
                    Line("backdropType.afterHold", BackdropType(hwnd));
                }

                // Does WPF-UI's ApplicationThemeManager (run by ThemeService.Refresh) reset the backdrop of the
                // application's main window, which this first WPF window is?
                probing = true;
                ThemeService.Apply(ThemeService.IsDark ? AppTheme.Light : AppTheme.Dark);
                probing = false;
                await Task.Delay(200);
                Line("afterThemeSwitch.theme", $"{ThemeService.Setting} (IsDark={ThemeService.IsDark})");
                Line("afterThemeSwitch.backdropType", BackdropType(hwnd));
                Line("afterThemeSwitch.windowBackdropType", w.WindowBackdropType);
                Line("afterThemeSwitch.background", w.Background);
            }
            catch (Exception e) { Line("error", e); }
            finally
            {
                if (reportFile != null) File.WriteAllText(reportFile, report.ToString());
                w.Close();
                context.ExitThread();
            }
        };

        if (interop) WpfHost.ShowModeless(w, backdrop);
        else
        {
            WpfHost.ApplyBackdrop(w, backdrop);
            w.Show();
        }
        Application.Run(context);
        return ok ? 0 : 3;
    }

    private static void Key(IntPtr hwnd, char vk)
    {
        var scan = (int)MapVirtualKey(vk, 0);
        PostMessage(hwnd, WmKeyDown, vk, 1 | (scan << 16));
        PostMessage(hwnd, WmKeyUp, vk, unchecked((int)0xC0000001) | (scan << 16));
    }

    private static string BackdropType(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DwmwaSystemBackdropType, out var v, sizeof(int)) == 0
            ? v switch { 0 => "0 (auto)", 1 => "1 (none)", 2 => "2 (Mica)", 3 => "3 (Acrylic)", 4 => "4 (Mica Alt)", _ => v.ToString(CultureInfo.InvariantCulture) }
            : "unavailable";

    private static string Quote(string s) => "\"" + s + "\"";
}
