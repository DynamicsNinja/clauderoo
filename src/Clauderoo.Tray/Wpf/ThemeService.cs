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

    /// <summary>
    /// The colour token keys, all solid brushes. Each theme dictionary also has the state tokens (<see cref="StateBrushKeys"/>),
    /// the edge brushes (<see cref="EdgeBrushKeys"/>) and the metrics (<see cref="MetricKeys"/>).
    /// </summary>
    public static readonly string[] BrushKeys =
        ["Bg", "Surf", "Surf2", "Bd", "Bd2", "Tx", "Strong", "Sub", "Mute", "Acc", "AccTx", "Sel", "SelTx", "SelItemTx", "Track", "Ok", "Warn", "Bad"];

    /// <summary>Interaction-state tokens, solid brushes: hover and pressed overlays and faces, and the focus ring.</summary>
    public static readonly string[] StateBrushKeys =
        ["Hover", "Pressed", "Surf2Hover", "Surf2Pressed", "AccHover", "AccPressed", "FocusRing"];

    /// <summary>Control edges: a gradient with a darker bottom stroke in Light (Fluent's elevation), solid in Dark.</summary>
    public static readonly string[] EdgeBrushKeys = ["CtlBd", "InputBd"];

    /// <summary>Per-theme metrics: radii, control height and padding, type sizes, and the mono font.</summary>
    public static readonly string[] MetricKeys =
        ["Radius", "RadiusCorner", "RadiusCard", "RadiusControl", "RadiusSmall", "RadiusFocus", "RadiusFocusCard", "PillRadius",
         "ControlHeight", "InputPadding", "PageTitleSize", "MonoSize", "MonoFont"];

    /// <summary>
    /// WPF-UI's resource keys for its text inputs and combos, mapped to our tokens (A-02, A-03, C-12): WPF-UI's own TextBox,
    /// PasswordBox and ComboBox styles read these through DynamicResource, so every input in every window takes the
    /// theme's surface, edge, text, padding, height and radius at once. Set in <see cref="Refresh"/> on the token
    /// dictionary (merged after WPF-UI's, so these win), after high contrast has swapped the tokens for system colours.
    /// </summary>
    /// <summary>
    /// Text on a Hover or Pressed background (a row, a flat button, a tile under the mouse): the text's own colour, so
    /// nothing changes outside high contrast; in high contrast, where Hover is the system highlight, the highlight text.
    /// A trigger that puts Hover, Pressed, Surf2Hover or Surf2Pressed on a background sets its text to the Hover twin of
    /// the colour the text has at rest (WpfHighContrastTests checks every such trigger).
    /// </summary>
    internal static readonly (string Key, string Token)[] HoverTextTokens =
    [
        ("HoverTx", "Tx"),
        ("HoverStrong", "Strong"),
        ("HoverSub", "Sub"),
        ("HoverMute", "Mute"),
        ("HoverAcc", "Acc"),
        ("HoverBad", "Bad"),
    ];

    /// <summary>The WPF-UI hover faces of inputs, whose text WPF-UI doesn't change on hover (see Apply).</summary>
    internal static readonly string[] InputPointerOverKeys = ["TextControlBackgroundPointerOver", "ComboBoxBackgroundPointerOver"];

    internal static readonly (string WpfUiKey, string Token)[] WpfUiAliases =
    [
        ("TextControlBackground", "Surf2"),
        ("TextControlBackgroundPointerOver", "Surf2Hover"),
        ("TextControlBackgroundFocused", "Surf2"),
        ("TextControlElevationBorderBrush", "InputBd"),
        ("TextControlFocusedBorderBrush", "Acc"),
        ("TextControlForeground", "Tx"),
        ("TextControlPlaceholderForeground", "Mute"),
        ("TextControlButtonForeground", "Sub"),
        ("ComboBoxBackground", "Surf2"),
        ("ComboBoxBackgroundPointerOver", "Surf2Hover"),
        ("ComboBoxBackgroundFocused", "Surf2"),
        ("ComboBoxForeground", "Tx"),
        ("ComboBoxItemForeground", "Tx"),
        ("ComboBoxItemForegroundSelected", "Strong"),
        ("ComboBoxDropDownBackground", "Surf2"),
        ("ComboBoxDropDownBorderBrush", "Bd2"),
        ("ComboBoxDropDownGlyphForeground", "Sub"),
        ("ControlElevationBorderBrush", "CtlBd"),
        ("ControlCornerRadius", "RadiusControl"),
        ("TextControlThemePadding", "InputPadding"),
        ("ComboBoxPadding", "InputPadding"),
        ("TextControlThemeMinHeight", "ControlHeight"),
    ];

    private static ResourceDictionary? _tokens; // the token dictionary currently merged into the application's resources
    private static bool _watching;
    private static bool _isDark, _isHighContrast;

    /// <summary>WPF-UI's accent brushes that ApplicationAccentColorManager leaves alone; set to Acc in Refresh.</summary>
    internal static readonly string[] AccentBrushKeys =
        ["SystemAccentColorPrimaryBrush", "SystemAccentColorSecondaryBrush", "SystemAccentColorTertiaryBrush"];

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

    /// <summary>Whether high contrast was on when the theme was last applied (for XAML bindings: OrderRowCaption).</summary>
    public static bool IsHighContrast
    {
        get => _isHighContrast;
        private set
        {
            if (_isHighContrast == value) return;
            _isHighContrast = value;
            StaticPropertyChanged?.Invoke(null, new PropertyChangedEventArgs(nameof(IsHighContrast)));
        }
    }

    /// <summary>For XAML bindings to <see cref="IsDark"/> and <see cref="IsHighContrast"/> (Styles.xaml's Avatar).</summary>
    public static event EventHandler<PropertyChangedEventArgs>? StaticPropertyChanged;

    /// <summary>Raised after the theme was applied (a new setting, or Windows' app mode or high contrast changed).</summary>
    public static event Action? Changed;

    /// <summary>How many handlers <see cref="Changed"/> has (for tests: windows unsubscribe when they go).</summary>
    internal static int ChangedHandlerCount => Changed?.GetInvocationList().Length ?? 0;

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
        if (WpfApplication.Current is { } app) VerifyThread(app, nameof(Apply));
        Setting = theme;
        Refresh();
    }

    /// <summary>Applies the current setting again: Windows' app mode or high contrast may have changed.</summary>
    internal static void Refresh()
    {
        if (WpfApplication.Current is not { } app) return;
        VerifyThread(app, nameof(Refresh));
        WatchSystem();

        var highContrast = HighContrast();
        var dark = ResolveDark();
        var tokens = LoadTokens(dark);
        if (highContrast) UseSystemColors(tokens);
        foreach (var (key, token) in HoverTextTokens) tokens[key] = highContrast ? SystemColors.HighlightTextBrush : tokens[token];
        foreach (var (wpfUiKey, token) in WpfUiAliases) tokens[wpfUiKey] = tokens[token];
        // WPF-UI's inputs keep their text colour under the pointer, so in high contrast their hover face can't be the
        // highlight (Surf2Hover there): it stays the input's own face, and the pointer shows in the edge.
        if (highContrast) foreach (var key in InputPointerOverKeys) tokens[key] = tokens["Surf2"];

        // WPF-UI's own controls first, then our tokens on top (later merged dictionaries win).
        ApplicationThemeManager.Apply(WpfUiTheme(), WindowBackdropType.None, updateAccent: false);
        // WPF-UI's accent is our Acc token, exactly: the one-colour overload would derive lighter (Dark) or darker
        // (Light) shades for its fills, so the switch's on-state and accent fills would drift from the token (a peach
        // in Dark). In high contrast the system's accent stays.
        if (highContrast) ApplicationAccentColorManager.ApplySystemAccent();
        else if (tokens["Acc"] is SolidColorBrush acc)
        {
            ApplicationAccentColorManager.Apply(acc.Color, acc.Color, acc.Color, acc.Color);
            // The accent manager updates the colours and the fill brushes, but not these three brushes from WPF-UI's
            // theme files: they'd stay WPF-UI's blue. Our tokens dictionary is merged last, so these win.
            foreach (var key in AccentBrushKeys) tokens[key] = acc;
        }

        var merged = app.Resources.MergedDictionaries;
        var at = _tokens is null ? -1 : merged.IndexOf(_tokens);
        if (at >= 0) merged[at] = tokens;
        else merged.Add(tokens);
        _tokens = tokens;

        IsDark = highContrast ? IsDarkColor(SystemColors.WindowColor) : dark;
        IsHighContrast = highContrast;
        Changed?.Invoke();
    }

    /// <summary>Whether the setting resolves to dark (System: Windows' app mode).</summary>
    private static bool ResolveDark() => Setting switch
    {
        AppTheme.Light => false,
        AppTheme.Dark => true,
        _ => SystemPrefersDark(),
    };

    /// <summary>WPF-UI's theme for the current setting, high contrast and app mode.</summary>
    internal static ApplicationTheme WpfUiTheme() =>
        HighContrast() ? ApplicationTheme.HighContrast : ResolveDark() ? ApplicationTheme.Dark : ApplicationTheme.Light;

    /// <summary>
    /// The application and its resources belong to the thread that created it (the tray's UI thread): a call from
    /// any other thread fails here, with a message saying so, instead of somewhere deep in WPF.
    /// </summary>
    internal static void VerifyThread(WpfApplication app, string caller)
    {
        if (!app.Dispatcher.CheckAccess())
            throw new InvalidOperationException(
                $"{caller} was called on thread {Environment.CurrentManagedThreadId}, but the WPF application belongs to "
                + $"thread {app.Dispatcher.Thread.ManagedThreadId} (the tray's UI thread). Marshal the call with Dispatcher.Invoke.");
    }

    private static ResourceDictionary LoadTokens(bool dark) =>
        new() { Source = new Uri(dark ? DarkUri : LightUri, UriKind.Absolute) };

    /// <summary>
    /// High contrast: every token becomes a system colour (the user's high-contrast scheme); the radius and fonts stay.
    /// No status colours exist there, so ok, warn and bad are the text colour and the words carry the meaning. A
    /// selection is the system highlight, with the highlight text colour on it (SelTx).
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
        tokens["Sel"] = SystemColors.HighlightBrush;
        tokens["SelTx"] = SystemColors.HighlightTextBrush;
        tokens["SelItemTx"] = SystemColors.HighlightTextBrush;
        tokens["Track"] = SystemColors.GrayTextBrush;
        tokens["Ok"] = text;
        tokens["Warn"] = text;
        tokens["Bad"] = text;
        // States must show: hover is the system highlight and pressed the dark control colour (so hover and pressed differ
        // from the window and from each other). The primary button, a highlight face with HighlightText on it, goes to the
        // hot-track colour on hover and the window-text colour on press, both distinct from the highlight and readable
        // under HighlightText. The focus ring and the control edges are the text colour.
        tokens["Hover"] = SystemColors.HighlightBrush;
        // Pressed puts HighlightText on it too: the dark control colour where that text reads on it (4.5:1), else the
        // highlight, as hover (the theme guarantees HighlightText on Highlight).
        var pressed = Contrast(SystemColors.HighlightTextColor, SystemColors.ControlDarkColor) >= 4.5
            ? SystemColors.ControlDarkBrush : SystemColors.HighlightBrush;
        tokens["Pressed"] = pressed;
        tokens["Surf2Hover"] = SystemColors.HighlightBrush;
        tokens["Surf2Pressed"] = pressed;
        tokens["AccHover"] = SystemColors.HotTrackBrush;
        tokens["AccPressed"] = text;
        tokens["FocusRing"] = text;
        tokens["CtlBd"] = text;
        tokens["InputBd"] = text;
    }

    /// <summary>The WCAG 2 contrast ratio of two opaque colours.</summary>
    internal static double Contrast(Color a, Color b)
    {
        static double Lin(byte c)
        {
            var v = c / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        static double L(Color c) => 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
        var (hi, lo) = (Math.Max(L(a), L(b)), Math.Min(L(a), L(b)));
        return (hi + 0.05) / (lo + 0.05);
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
