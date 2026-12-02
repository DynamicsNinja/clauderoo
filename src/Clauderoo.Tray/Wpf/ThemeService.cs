using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Color = System.Windows.Media.Color;
using SystemColors = System.Windows.SystemColors;
using WpfApplication = System.Windows.Application;

namespace Clauderoo.Tray;

/// <summary>The tray windows' theme setting: follow Windows (the default), or always light or dark.</summary>
public enum AppTheme { System, Light, Dark }

/// <summary>
/// The WPF windows' theme. <see cref="Apply"/> swaps the WPF-UI theme and our token dictionary (Themes/Light.xaml or
/// Themes/Dark.xaml) in the application's resources; windows use the tokens through DynamicResource, so open windows
/// recolour at once. With <see cref="AppTheme.System"/> it follows Windows' app mode, and in high contrast the tokens
/// are the system colours whatever the setting. Used on the WPF Application's thread only.
/// </summary>
internal static class ThemeService
{
    private const string LightUri = "pack://application:,,,/clauderoow;component/Wpf/Themes/Light.xaml";
    private const string DarkUri = "pack://application:,,,/clauderoow;component/Wpf/Themes/Dark.xaml";

    /// <summary>The token keys, all brushes. Each theme dictionary also has Radius, RadiusCorner and MonoFont.</summary>
    public static readonly string[] BrushKeys =
        ["Bg", "Surf", "Surf2", "Bd", "Bd2", "Tx", "Strong", "Sub", "Mute", "Acc", "AccTx", "Sel", "Track", "Ok", "Warn", "Bad"];

    private static ResourceDictionary? _tokens; // the token dictionary currently merged into the application's resources
    private static bool _watching;
    private static bool _isDark;

    /// <summary>The setting, as last applied.</summary>
    public static AppTheme Setting { get; private set; } = AppTheme.System;

    /// <summary>Whether the effective theme is dark (the setting, or Windows' app mode for System).</summary>
    public static bool IsDark
    {
        get => _isDark;
        private set
        {
            if (_isDark == value) return;
            _isDark = value;
            StaticPropertyChanged?.Invoke(null, new PropertyChangedEventArgs(nameof(IsDark)));
        }
    }

    /// <summary>For XAML bindings to <see cref="IsDark"/> (Styles.xaml's Avatar).</summary>
    public static event EventHandler<PropertyChangedEventArgs>? StaticPropertyChanged;

    /// <summary>Raised after the theme was applied (a new setting, or Windows' app mode or high contrast changed).</summary>
    public static event Action? Changed;

    /// <summary>Whether Windows asks apps to be dark. Replaced by tests.</summary>
    internal static Func<bool> SystemPrefersDark { get; set; } = ReadSystemPrefersDark;

    /// <summary>Whether high contrast is on. Replaced by tests.</summary>
    internal static Func<bool> HighContrast { get; set; } = () => SystemParameters.HighContrast;

    /// <summary>The config value: null, unknown or "system" is System; "light" and "dark" in any case.</summary>
    public static AppTheme Parse(string? value) =>
        string.Equals(value, "light", StringComparison.OrdinalIgnoreCase) ? AppTheme.Light
        : string.Equals(value, "dark", StringComparison.OrdinalIgnoreCase) ? AppTheme.Dark
        : AppTheme.System;

    /// <summary>What is saved in the config: System is not written (null).</summary>
    public static string? ToConfig(AppTheme theme) => theme switch
    {
        AppTheme.Light => "light",
        AppTheme.Dark => "dark",
        _ => null,
    };

    /// <summary>
    /// Makes <paramref name="theme"/> the setting and applies it to the WPF application's resources (when the
    /// application is started; otherwise it is applied by <see cref="WpfHost.EnsureStarted"/>), then raises
    /// <see cref="Changed"/>.
    /// </summary>
    public static void Apply(AppTheme theme)
    {
        Setting = theme;
        Refresh();
    }

    /// <summary>Applies the current setting again: Windows' app mode or high contrast may have changed.</summary>
    internal static void Refresh()
    {
        if (WpfApplication.Current is not { } app) return;
        WatchSystem();

        var highContrast = HighContrast();
        var dark = Setting switch
        {
            AppTheme.Light => false,
            AppTheme.Dark => true,
            _ => SystemPrefersDark(),
        };
        var tokens = LoadTokens(dark);
        if (highContrast) UseSystemColors(tokens);

        // WPF-UI's own controls first, then our tokens on top (later merged dictionaries win).
        ApplicationThemeManager.Apply(highContrast ? ApplicationTheme.HighContrast : dark ? ApplicationTheme.Dark : ApplicationTheme.Light,
            WindowBackdropType.None, updateAccent: false);
        if (!highContrast && tokens["Acc"] is SolidColorBrush acc)
            ApplicationAccentColorManager.Apply(acc.Color, dark ? ApplicationTheme.Dark : ApplicationTheme.Light);

        var merged = app.Resources.MergedDictionaries;
        var at = _tokens is null ? -1 : merged.IndexOf(_tokens);
        if (at >= 0) merged[at] = tokens;
        else merged.Add(tokens);
        _tokens = tokens;

        IsDark = highContrast ? IsDarkColor(SystemColors.WindowColor) : dark;
        Changed?.Invoke();
    }

    private static ResourceDictionary LoadTokens(bool dark) =>
        new() { Source = new Uri(dark ? DarkUri : LightUri, UriKind.Absolute) };

    /// <summary>
    /// High contrast: every token becomes a system colour (the user's high-contrast scheme); the radius and fonts stay.
    /// No status colours exist there, so ok, warn and bad are the text colour and the words carry the meaning.
    /// </summary>
    private static void UseSystemColors(ResourceDictionary tokens)
    {
        var window = SystemColors.WindowBrush;
        var text = SystemColors.WindowTextBrush;
        tokens["Bg"] = window;
        tokens["Surf"] = window;
        tokens["Surf2"] = window;
        tokens["Bd"] = text;
        tokens["Bd2"] = text;
        tokens["Tx"] = text;
        tokens["Strong"] = text;
        tokens["Sub"] = text;
        tokens["Mute"] = SystemColors.GrayTextBrush;
        tokens["Acc"] = SystemColors.HighlightBrush;
        tokens["AccTx"] = SystemColors.HighlightTextBrush;
        tokens["Sel"] = window;
        tokens["Track"] = SystemColors.GrayTextBrush;
        tokens["Ok"] = text;
        tokens["Warn"] = text;
        tokens["Bad"] = text;
    }

    private static bool IsDarkColor(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 128;

    /// <summary>Follows Windows' app mode and high contrast from the first apply on.</summary>
    private static void WatchSystem()
    {
        if (_watching) return;
        _watching = true;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    private static void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        // App mode arrives as General ("ImmersiveColorSet"), high contrast as Accessibility or Color.
        if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Accessibility or UserPreferenceCategory.Color)) return;
        var dispatcher = WpfApplication.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(() =>
        {
            try { Refresh(); }
            catch (Exception ex) { Clauderoo.Core.AppLog.Warn($"Tray: applying the theme failed: {ex.Message}"); }
        });
    }

    /// <summary>Windows' "Choose your default app mode": AppsUseLightTheme = 0 means dark. Light when unknown.</summary>
    private static bool ReadSystemPrefersDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException) { return false; }
    }
}
