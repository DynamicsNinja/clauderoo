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
    private static readonly ConditionalWeakTable<Window, StrongBox<Backdrop>> Requested = new();

    /// <summary>
    /// Creates the WPF application once (later calls do nothing), with <see cref="ShutdownMode.OnExplicitShutdown"/>
    /// so closing a window never ends it, and its resources: WPF-UI's dictionaries, then the theme's tokens (the
    /// current <see cref="ThemeService.Setting"/>), then Styles.xaml. Call it on the UI thread: the application and its
    /// resources belong to the thread that creates them.
    /// </summary>
    public static void EnsureStarted()
    {
        lock (Gate)
        {
            if (_started) return;
            var app = WpfApplication.Current ?? new WpfApplication();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var merged = app.Resources.MergedDictionaries;
            merged.Add(new ThemesDictionary { Theme = ApplicationTheme.Light });
            merged.Add(new ControlsDictionary());
            ThemeService.Refresh(); // adds the tokens
            merged.Add(new ResourceDictionary { Source = new Uri(StylesUri, UriKind.Absolute) });
            _started = true;
        }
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
        return w.ShowDialog();
    }

    /// <summary>
    /// Gives the window its material, or the plain bg token where there is none (Windows 10, transparency effects off,
    /// high contrast). Applied again when the theme changes while the window is open.
    /// </summary>
    public static void ApplyBackdrop(Window w, Backdrop kind)
    {
        var first = !Requested.TryGetValue(w, out var box);
        if (first)
        {
            box = new StrongBox<Backdrop>(kind);
            Requested.AddOrUpdate(w, box);
            void OnThemeChanged() => Update(w, box!.Value);
            ThemeService.Changed += OnThemeChanged;
            w.Closed += (_, _) => ThemeService.Changed -= OnThemeChanged;
            w.SourceInitialized += (_, _) => UpdateNative(w, box!.Value);
        }
        box!.Value = kind;
        Update(w, kind);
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
        else w.Background = Brushes.Transparent; // the material shows through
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
