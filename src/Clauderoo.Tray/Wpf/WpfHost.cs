using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Forms.Integration;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;
using Brushes = System.Windows.Media.Brushes;
using WpfApplication = System.Windows.Application;

namespace Clauderoo.Tray;

/// <summary>A window's material: Mica for main windows, Acrylic for the tray flyout and the launcher.</summary>
internal enum Backdrop { Mica, Acrylic, None }

/// <summary>
/// WPF inside the WinForms tray. The WinForms message loop stays the app's loop; one WPF <see cref="WpfApplication"/>
/// is created on the same thread to hold the resources (WPF-UI's theme and controls, our tokens and styles). New
/// windows are shown through <see cref="ShowModeless"/> or <see cref="ShowDialog"/>, which make keyboard input work
/// from the WinForms loop and apply the theme's material.
/// </summary>
internal static class WpfHost
{
    private const string StylesUri = "pack://application:,,,/clauderoow;component/Wpf/Themes/Styles.xaml";

    private static readonly object Gate = new();
    private static bool _started;
    private static readonly ConditionalWeakTable<Window, object> KeyboardInterop = new();
    private static readonly ConditionalWeakTable<Window, Tracking> Tracked = new();

    /// <summary>A window's requested material and its <see cref="ThemeService.Changed"/> handler.</summary>
    private sealed class Tracking
    {
        public Backdrop Kind;
        public Action? OnThemeChanged;
    }

    /// <summary>Test seam: runs after WPF-UI's dictionaries are merged, so a test can make a start fail partway.</summary>
    internal static Action? AfterWpfUiDictionaries { get; set; }

    /// <summary>
    /// Creates the WPF application once (later calls do nothing), with <see cref="ShutdownMode.OnExplicitShutdown"/>
    /// so closing a window never ends it, and its resources: WPF-UI's dictionaries, then the theme's tokens (the
    /// current <see cref="ThemeService.Setting"/>), then Styles.xaml. Call it on the UI thread: the application and its
    /// resources belong to the thread that creates them, and a call from another thread throws.
    /// <para>
    /// Every step checks what is already there, so a start that failed partway (logged by Program.StartWpf) can be
    /// tried again without merging a dictionary twice.
    /// </para>
    /// </summary>
    public static void EnsureStarted()
    {
        lock (Gate)
        {
            if (WpfApplication.Current is { } existing) ThemeService.VerifyThread(existing, nameof(EnsureStarted));
            if (_started) return;
            var app = WpfApplication.Current ?? new WpfApplication();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var merged = app.Resources.MergedDictionaries;
            // Built in the resolved theme, so a dark start doesn't load the light one first.
            if (!merged.Any(IsWpfUiTheme)) merged.Add(new ThemesDictionary { Theme = ThemeService.WpfUiTheme() });
            if (!merged.OfType<ControlsDictionary>().Any()) merged.Add(new ControlsDictionary());
            AfterWpfUiDictionaries?.Invoke();
            ThemeService.Refresh(); // adds the tokens, or replaces the ones already there
            var styles = new Uri(StylesUri, UriKind.Absolute);
            if (!merged.Any(d => d.Source == styles)) merged.Add(new ResourceDictionary { Source = styles });
            _started = true;
        }
    }

    /// <summary>
    /// <see cref="EnsureStarted"/>, as an expression: <see cref="ClauderooWindow"/> passes its result to a chained
    /// constructor, so WPF is started before any base constructor runs. Always null.
    /// </summary>
    internal static object? StartedToken()
    {
        EnsureStarted();
        StartedTokenRan?.Invoke();
        return null;
    }

    /// <summary>Test seam: runs at the end of <see cref="StartedToken"/>, before the window's base constructors.</summary>
    internal static Action? StartedTokenRan { get; set; }

    /// <summary>
    /// WPF-UI's theme dictionary. Its ApplicationThemeManager swaps our ThemesDictionary for a plain ResourceDictionary
    /// with the new theme's Source, so it is recognised by its Source too.
    /// </summary>
    internal static bool IsWpfUiTheme(ResourceDictionary d) =>
        d is ThemesDictionary
        || d.Source?.ToString().Contains("/Wpf.Ui;component/Resources/Theme/", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>For tests: makes the next <see cref="EnsureStarted"/> run its steps again on the same application.</summary>
    internal static void ForgetStartedForTests()
    {
        lock (Gate) _started = false;
    }

    /// <summary>
    /// Shows a modeless window from the WinForms tray: keyboard input is routed to it (without
    /// <see cref="ElementHost.EnableModelessKeyboardInterop"/> text boxes drop keys and Tab doesn't move), and it gets
    /// the theme's material.
    /// </summary>
    public static void ShowModeless(Window w, Backdrop backdrop = Backdrop.Mica)
    {
        EnsureStarted();
        if (!KeyboardInterop.TryGetValue(w, out _))
        {
            ElementHost.EnableModelessKeyboardInterop(w);
            KeyboardInterop.AddOrUpdate(w, true);
        }
        ApplyBackdrop(w, backdrop);
        w.Show();
    }

    /// <summary>Whether <see cref="ShowModeless"/> routed keyboard input to <paramref name="w"/> (for tests).</summary>
    internal static bool HasKeyboardInterop(Window w) => KeyboardInterop.TryGetValue(w, out _);

    /// <summary>Shows a modal window, owned by a WinForms window (or the tray's) when <paramref name="owner"/> is given.</summary>
    public static bool? ShowDialog(Window w, IntPtr owner = default, Backdrop backdrop = Backdrop.Mica)
    {
        EnsureStarted();
        if (owner != IntPtr.Zero) new WindowInteropHelper(w).Owner = owner;
        ApplyBackdrop(w, backdrop);
        try { return w.ShowDialog(); }
        finally { Untrack(w); } // closed, or it never opened (ShowDialog threw): no more theme updates either way
    }

    /// <summary>
    /// Gives the window its material, or the plain bg token where there is none (Windows 10, transparency effects off,
    /// high contrast). Applied again when the theme changes while the window is open: the handler goes when the
    /// window closes, and it holds the window only weakly, so a window that never closes can still be collected (the
    /// handler then removes itself at the next theme change).
    /// </summary>
    public static void ApplyBackdrop(Window w, Backdrop kind)
    {
        if (!Tracked.TryGetValue(w, out var t))
        {
            t = new Tracking();
            Tracked.AddOrUpdate(w, t);
            var tracking = t;
            t.OnThemeChanged = ThemeHandler(new WeakReference<Window>(w), t);
            ThemeService.Changed += t.OnThemeChanged;
            w.Closed += (_, _) => Untrack(w);
            w.SourceInitialized += (_, _) => UpdateNative(w, tracking.Kind);
        }
        t.Kind = kind;
        Update(w, kind);
    }

    /// <summary>
    /// The window's theme handler, built apart from <see cref="ApplyBackdrop"/> so its closure holds only the weak
    /// reference (a closure there would share the window's other lambdas' captured, strong, window).
    /// </summary>
    private static Action ThemeHandler(WeakReference<Window> weak, Tracking t)
    {
        Action? handler = null;
        handler = () =>
        {
            if (weak.TryGetTarget(out var window)) Update(window, t.Kind);
            else ThemeService.Changed -= handler;
        };
        return handler;
    }

    /// <summary>Stops following theme changes for <paramref name="w"/>. Safe to call more than once.</summary>
    private static void Untrack(Window w)
    {
        if (!Tracked.TryGetValue(w, out var t) || t.OnThemeChanged is not { } handler) return;
        ThemeService.Changed -= handler;
        t.OnThemeChanged = null;
        Tracked.Remove(w);
    }

    /// <summary>The material actually used: none below Windows 11 (build 22000), with transparency off, or in high contrast.</summary>
    internal static Backdrop EffectiveBackdrop(Backdrop kind, int build, bool transparency, bool highContrast) =>
        kind == Backdrop.None || build < 22000 || !transparency || highContrast ? Backdrop.None : kind;

    private static Backdrop Effective(Backdrop kind) =>
        EffectiveBackdrop(kind, Environment.OSVersion.Version.Build, TransparencyOn(), ThemeService.HighContrast());

    private static void Update(Window w, Backdrop kind)
    {
        var effective = Effective(kind);
        if (effective == Backdrop.None) w.SetResourceReference(Window.BackgroundProperty, "Bg");
        else w.Background = Brushes.Transparent; // intentional, not a theme colour: lets the Mica/Acrylic material show through
        if (w is FluentWindow fluent) fluent.WindowBackdropType = ToWpfUi(effective);
        if (new WindowInteropHelper(w).Handle != IntPtr.Zero) UpdateNative(w, kind);
    }

    /// <summary>The DWM side: the backdrop and the dark or light title bar. Needs the window's handle.</summary>
    private static void UpdateNative(Window w, Backdrop kind)
    {
        var theme = ThemeService.HighContrast() ? ApplicationTheme.HighContrast
            : ThemeService.IsDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        var effective = Effective(kind);
        WindowBackgroundManager.UpdateBackground(w, theme, ToWpfUi(effective));
        if (effective == Backdrop.None) w.SetResourceReference(Window.BackgroundProperty, "Bg"); // UpdateBackground may clear it
    }

    private static WindowBackdropType ToWpfUi(Backdrop kind) => kind switch
    {
        Backdrop.Mica => WindowBackdropType.Mica,
        Backdrop.Acrylic => WindowBackdropType.Acrylic,
        _ => WindowBackdropType.None,
    };

    /// <summary>Settings › Personalization › Colors › Transparency effects (on when unknown).</summary>
    private static bool TransparencyOn()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is not int on || on != 0;
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException) { return true; }
    }
}
