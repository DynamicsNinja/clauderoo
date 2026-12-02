using System.Reflection;
using System.Windows.Markup;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using FontFamily = System.Windows.Media.FontFamily;
using Clauderoo.Tray;
using WpfApplication = System.Windows.Application;
using WpfBorder = System.Windows.Controls.Border;
using WpfWindow = System.Windows.Window;

namespace Clauderoo.Core.Tests;

/// <summary>The WPF foundation: theme setting, theme service and tokens, shared styles, the host, and the tray's Theme menu.</summary>
[Collection(WpfCollection.Name)]
public class WpfFoundationTests
{
    // The token values from the design (docs/superpowers/plans/2026-12-02-modern-ui.md, Global Constraints).
    private static readonly Dictionary<string, string> LightTokens = new()
    {
        ["Bg"] = "#f3f3f3", ["Surf"] = "#fbfbfb", ["Surf2"] = "#ffffff", ["Bd"] = "#e5e5e5", ["Bd2"] = "#d0d0d0",
        ["Tx"] = "#1b1b1f", ["Strong"] = "#1b1b1f", ["Sub"] = "#5c5c5c", ["Mute"] = "#8a8a8a", ["Acc"] = "#0067c0",
        ["AccTx"] = "#ffffff", ["Sel"] = "#e6e6e6", ["SelTx"] = "#5c5c5c", ["SelItemTx"] = "#1b1b1f", ["Track"] = "#e1e1e1", ["Ok"] = "#0f7b0f", ["Warn"] = "#9d5d00",
        ["Bad"] = "#c42b1c",
    };

    private static readonly Dictionary<string, string> DarkTokens = new()
    {
        ["Bg"] = "#0f1115", ["Surf"] = "#12151a", ["Surf2"] = "#171a20", ["Bd"] = "#1f232b", ["Bd2"] = "#2a2e37",
        ["Tx"] = "#c9cdd5", ["Strong"] = "#ffffff", ["Sub"] = "#7b818c", ["Mute"] = "#5f6570", ["Acc"] = "#d9734a",
        ["AccTx"] = "#14100d", ["Sel"] = "#1c2029", ["SelTx"] = "#7b818c", ["SelItemTx"] = "#ffffff", ["Track"] = "#1f232b", ["Ok"] = "#3fb950", ["Warn"] = "#d29922",
        ["Bad"] = "#f85149",
    };

    private static readonly string[] StyleKeys =
        ["Card", "SettingRow", "ToggleRow", "ProfileTile", "StatTile", "Segmented", "MonoText", "LabelPill",
         "PrimaryButton", "SubtleButton", "Avatar"];

    private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static Color BrushColor(string key) => Assert.IsType<SolidColorBrush>(WpfApplication.Current.FindResource(key)).Color;

    /// <summary>A small borderless window off screen, so tests don't flash or take the focus.</summary>
    private static WpfWindow TestWindow(object content) => new()
    {
        Content = content, Width = 200, Height = 200, Left = -20000, Top = -20000,
        WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
        WindowStyle = System.Windows.WindowStyle.None, ShowInTaskbar = false, ShowActivated = false,
    };

    // ---------- setting ----------

    [Fact]
    public void ThemeService_Parse_NullAndUnknownAreSystem() => Sta.Run(() =>
    {
        Assert.Equal(AppTheme.System, ThemeService.Parse(null));
        Assert.Equal(AppTheme.System, ThemeService.Parse(""));
        Assert.Equal(AppTheme.System, ThemeService.Parse("purple"));
        Assert.Equal(AppTheme.System, ThemeService.Parse("system"));
        Assert.Equal(AppTheme.Light, ThemeService.Parse("light"));
        Assert.Equal(AppTheme.Dark, ThemeService.Parse("dark"));
        Assert.Equal(AppTheme.Dark, ThemeService.Parse("Dark")); // hand-edited
    });

    [Fact]
    public void ThemeService_ToConfig_SystemIsNull() => Sta.Run(() =>
    {
        Assert.Null(ThemeService.ToConfig(AppTheme.System));
        Assert.Equal("light", ThemeService.ToConfig(AppTheme.Light));
        Assert.Equal("dark", ThemeService.ToConfig(AppTheme.Dark));
        foreach (var t in Enum.GetValues<AppTheme>()) Assert.Equal(t, ThemeService.Parse(ThemeService.ToConfig(t)));
    });

    [Fact]
    public void Config_Theme_RoundTrips_And_OldConfigWithoutItLoads() => Sta.Run(() =>
    {
        using var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => DateTime.Now);
        pm.Init();
        // A config written before the setting existed: no "theme" at all.
        Assert.DoesNotContain("\"theme\"", File.ReadAllText(home.Paths.ConfigFile));
        Assert.Null(ConfigStore.Load(home.Paths)!.Theme);

        pm.SetTheme("dark");
        Assert.Equal("dark", pm.Config.Theme);
        Assert.Contains("\"theme\": \"dark\"", File.ReadAllText(home.Paths.ConfigFile));
        Assert.Equal("dark", ConfigStore.Load(home.Paths)!.Theme);

        pm.SetTheme(null); // System: not written
        Assert.Null(pm.Config.Theme);
        Assert.DoesNotContain("\"theme\"", File.ReadAllText(home.Paths.ConfigFile));
    });

    [Fact]
    public void SetTheme_DoesNotAppearIn_CrConfigOutput() => Sta.Run(() =>
    {
        var (pm, home, _) = CliTerminalTests.Make();
        using var _h = home;
        pm.SetTheme("dark");
        var text = CliTerminalTests.Run(pm, "config");
        Assert.Equal(0, text.code);
        Assert.DoesNotContain("theme", text.o, StringComparison.OrdinalIgnoreCase);
        var json = CliTerminalTests.Run(pm, "config", "--json");
        Assert.Equal(0, json.code);
        Assert.DoesNotContain("theme", json.o, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, CliTerminalTests.Run(pm, "config", "theme", "light").code); // and it can't be set there
        Assert.Equal("dark", pm.Config.Theme);
    });

    // ---------- theme service ----------

    [Fact]
    public void ThemeService_Light_ResolvesTokens() => Sta.RunWpf(() =>
    {
        ThemeService.Apply(AppTheme.Light);
        Assert.False(ThemeService.IsDark);
        Assert.Equal(AppTheme.Light, ThemeService.Setting);
        Assert.Equal(Hex("#0067c0"), BrushColor("Acc"));
        Assert.Equal(Hex("#f3f3f3"), BrushColor("Bg"));
        foreach (var (key, hex) in LightTokens) Assert.True(Hex(hex) == BrushColor(key), key);
        Assert.Equal(8.0, (double)WpfApplication.Current.FindResource("Radius"));
        // Light shows numbers and paths in the UI font.
        Assert.Equal(System.Windows.SystemFonts.MessageFontFamily.Source,
            ((FontFamily)WpfApplication.Current.FindResource("MonoFont")).Source);
    });

    [Fact]
    public void ThemeService_Dark_ResolvesTokens() => Sta.RunWpf(() =>
    {
        ThemeService.Apply(AppTheme.Dark);
        Assert.True(ThemeService.IsDark);
        Assert.Equal(AppTheme.Dark, ThemeService.Setting);
        Assert.Equal(Hex("#d9734a"), BrushColor("Acc"));
        Assert.Equal(Hex("#0f1115"), BrushColor("Bg"));
        foreach (var (key, hex) in DarkTokens) Assert.True(Hex(hex) == BrushColor(key), key);
        Assert.Equal(9.0, (double)WpfApplication.Current.FindResource("Radius"));
        Assert.Equal("Cascadia Mono, Consolas", ((FontFamily)WpfApplication.Current.FindResource("MonoFont")).Source);
    });

    [Fact]
    public void ThemeService_System_FollowsWindowsAppMode() => Sta.RunWpf(() =>
    {
        var saved = ThemeService.SystemPrefersDark;
        try
        {
            ThemeService.SystemPrefersDark = () => true;
            ThemeService.Apply(AppTheme.System);
            Assert.True(ThemeService.IsDark);
            Assert.Equal(Hex("#0f1115"), BrushColor("Bg"));

            ThemeService.SystemPrefersDark = () => false;
            ThemeService.Refresh(); // what a Windows app-mode change does
            Assert.False(ThemeService.IsDark);
            Assert.Equal(Hex("#f3f3f3"), BrushColor("Bg"));

            ThemeService.Apply(AppTheme.Dark); // an explicit choice ignores the app mode
            ThemeService.Refresh();
            Assert.True(ThemeService.IsDark);
        }
        finally { ThemeService.SystemPrefersDark = saved; }
    });

    [Fact]
    public void ThemeService_Switch_UpdatesOpenWindowResources() => Sta.RunWpf(() =>
    {
        ThemeService.Apply(AppTheme.Light);
        var border = (WpfBorder)XamlReader.Parse(
            "<Border xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Background='{DynamicResource Bg}' />");
        var w = TestWindow(border);
        var changed = 0;
        void OnChanged() => changed++;
        ThemeService.Changed += OnChanged;
        try
        {
            w.Show();
            Sta.DoEvents();
            Assert.Equal(Hex("#f3f3f3"), Assert.IsType<SolidColorBrush>(border.Background).Color);

            ThemeService.Apply(AppTheme.Dark);
            Sta.DoEvents();
            Assert.Equal(Hex("#0f1115"), Assert.IsType<SolidColorBrush>(border.Background).Color);
            Assert.Equal(1, changed);
        }
        finally
        {
            ThemeService.Changed -= OnChanged;
            w.Close();
        }
    });

    [Theory]
    [InlineData(AppTheme.Light, "#0067c0")]
    [InlineData(AppTheme.Dark, "#d9734a")]
    public void ThemeService_WpfUiAccent_IsTheAccToken(AppTheme theme, string acc) => Sta.RunWpf(() =>
    {
        // WPF-UI's own controls (ToggleSwitch's on-state, accent buttons, accent text) take our Acc exactly, not shades
        // WPF-UI derives from it (Dark's switch used to be a peach).
        ThemeService.Apply(theme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark); // from the other theme
        ThemeService.Apply(theme);
        object Find(string key) => WpfApplication.Current.FindResource(key);
        foreach (var key in new[] { "SystemAccentColor", "SystemAccentColorPrimary", "SystemAccentColorSecondary", "SystemAccentColorTertiary" })
            Assert.True(Hex(acc) == (Color)Find(key), $"{theme} {key}: {Find(key)}");
        foreach (var key in ThemeService.AccentBrushKeys.Concat(["AccentFillColorDefaultBrush", "AccentTextFillColorPrimaryBrush", "ToggleSwitchFillOn"]))
            Assert.True(Hex(acc) == Assert.IsType<SolidColorBrush>(Find(key)).Color, $"{theme} {key}: {Find(key)}");
    });

    [Fact]
    public void ThemeService_HighContrast_UsesSystemColors() => Sta.RunWpf(() =>
    {
        var saved = ThemeService.HighContrast;
        try
        {
            ThemeService.HighContrast = () => true;
            ThemeService.Apply(AppTheme.Dark);
            Assert.Equal(System.Windows.SystemColors.WindowColor, BrushColor("Bg"));
            Assert.Equal(System.Windows.SystemColors.WindowColor, BrushColor("Surf"));
            Assert.Equal(System.Windows.SystemColors.WindowTextColor, BrushColor("Tx"));
            Assert.Equal(System.Windows.SystemColors.HighlightColor, BrushColor("Acc"));
            Assert.Equal(System.Windows.SystemColors.HighlightTextColor, BrushColor("AccTx"));
            Assert.Equal(System.Windows.SystemColors.GrayTextColor, BrushColor("Mute"));
            // A selection is the system highlight, and text on it the highlight text: readable in every HC scheme.
            Assert.Equal(System.Windows.SystemColors.HighlightColor, BrushColor("Sel"));
            Assert.Equal(System.Windows.SystemColors.HighlightTextColor, BrushColor("SelTx"));
            Assert.Equal(System.Windows.SystemColors.HighlightTextColor, BrushColor("SelItemTx"));
            var pill = new WpfBorder { Style = (System.Windows.Style)WpfApplication.Current.FindResource("LabelPill") };
            Assert.Equal(BrushColor("Sel"), Assert.IsType<SolidColorBrush>(pill.Background).Color);
            Assert.Equal(System.Windows.SystemColors.HighlightTextColor,
                Assert.IsType<SolidColorBrush>(System.Windows.Documents.TextElement.GetForeground(pill)).Color);
            Assert.Equal(AppTheme.Dark, ThemeService.Setting); // the choice is kept for when high contrast ends

            ThemeService.HighContrast = () => false;
            ThemeService.Refresh();
            Assert.Equal(Hex("#0f1115"), BrushColor("Bg"));
        }
        finally
        {
            ThemeService.HighContrast = saved;
            ThemeService.Refresh();
        }
    });

    // ---------- host ----------

    [Fact]
    public void WpfHost_ModelessWindow_KeyboardInteropEnabled() => Sta.RunWpf(() =>
    {
        WpfHost.EnsureStarted(); // idempotent
        var app = WpfApplication.Current;
        WpfHost.EnsureStarted();
        Assert.Same(app, WpfApplication.Current);
        Assert.Equal(System.Windows.ShutdownMode.OnExplicitShutdown, app.ShutdownMode);

        var w = TestWindow(new WpfBorder());
        Assert.False(WpfHost.HasKeyboardInterop(w));
        try
        {
            WpfHost.ShowModeless(w);
            Sta.DoEvents();
            Assert.True(WpfHost.HasKeyboardInterop(w));
            Assert.True(w.IsVisible);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void WpfHost_And_ThemeService_FromAnotherThread_FailClearly()
    {
        Sta.RunWpf(() => WpfHost.EnsureStarted()); // the shared application exists, on its own thread
        Sta.Run(() =>
        {
            var start = Assert.Throws<InvalidOperationException>(WpfHost.EnsureStarted);
            Assert.Contains("EnsureStarted", start.Message);
            Assert.Contains("UI thread", start.Message);
            var apply = Assert.Throws<InvalidOperationException>(() => ThemeService.Apply(AppTheme.Dark));
            Assert.Contains("Apply", apply.Message);
            Assert.Throws<InvalidOperationException>(ThemeService.Refresh);
        });
    }

    [Fact]
    public void WpfHost_StartFailedPartway_RetryDoesNotMergeTwice() => Sta.RunWpf(() =>
    {
        var merged = WpfApplication.Current.Resources.MergedDictionaries;
        var before = merged.Count;
        WpfHost.ForgetStartedForTests();
        WpfHost.AfterWpfUiDictionaries = () => throw new InvalidOperationException("seam");
        try { Assert.Throws<InvalidOperationException>(WpfHost.EnsureStarted); }
        finally { WpfHost.AfterWpfUiDictionaries = null; }

        WpfHost.EnsureStarted(); // the retry
        Assert.True(before == merged.Count, string.Join(" | ", merged.Select(d => d.GetType().Name + " " + d.Source)));
        Assert.Single(merged, WpfHost.IsWpfUiTheme);
        Assert.Single(merged.OfType<Wpf.Ui.Markup.ControlsDictionary>());
        Assert.Single(merged, d => d.Source?.ToString().EndsWith("Styles.xaml") == true);
        Assert.Single(merged, d => d.Contains("Bg")); // one token dictionary
    });

    [Fact]
    public void WpfHost_ThemeHandler_RemovedWhenClosed_AndWhenShowDialogThrows() => Sta.RunWpf(() =>
    {
        ThemeService.Apply(AppTheme.Light);
        var baseline = ThemeService.ChangedHandlerCount;

        var modeless = TestWindow(new WpfBorder());
        WpfHost.ShowModeless(modeless);
        Assert.Equal(baseline + 1, ThemeService.ChangedHandlerCount);
        modeless.Close();
        Assert.Equal(baseline, ThemeService.ChangedHandlerCount);

        // ShowDialog throws on a window that is already shown: the handler must not stay behind.
        var shown = TestWindow(new WpfBorder());
        shown.Show();
        try
        {
            Assert.Throws<InvalidOperationException>(() => WpfHost.ShowDialog(shown));
            Assert.Equal(baseline, ThemeService.ChangedHandlerCount);
        }
        finally { shown.Close(); }
        Assert.Equal(baseline, ThemeService.ChangedHandlerCount);
    });

    [Fact]
    public void WpfHost_Backdrop_FallsBackToNone() => Sta.RunWpf(() =>
    {
        Assert.Equal(Backdrop.None, WpfHost.EffectiveBackdrop(Backdrop.Mica, build: 19045, transparency: true, highContrast: false));
        Assert.Equal(Backdrop.None, WpfHost.EffectiveBackdrop(Backdrop.Acrylic, build: 22631, transparency: false, highContrast: false));
        Assert.Equal(Backdrop.None, WpfHost.EffectiveBackdrop(Backdrop.Mica, build: 22631, transparency: true, highContrast: true));
        Assert.Equal(Backdrop.Mica, WpfHost.EffectiveBackdrop(Backdrop.Mica, build: 22000, transparency: true, highContrast: false));
        Assert.Equal(Backdrop.Acrylic, WpfHost.EffectiveBackdrop(Backdrop.Acrylic, build: 26100, transparency: true, highContrast: false));
        Assert.Equal(Backdrop.None, WpfHost.EffectiveBackdrop(Backdrop.None, build: 26100, transparency: true, highContrast: false));

        // Without a backdrop the window shows the plain bg token.
        ThemeService.Apply(AppTheme.Light);
        var w = TestWindow(new WpfBorder());
        WpfHost.ApplyBackdrop(w, Backdrop.None);
        Assert.Equal(Hex("#f3f3f3"), Assert.IsType<SolidColorBrush>(w.Background).Color);
    });

    // ---------- styles ----------

    [Fact]
    public void Styles_AllKeysResolve_InBothThemes() => Sta.RunWpf(() =>
    {
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            var panel = new System.Windows.Controls.StackPanel();
            foreach (var key in StyleKeys)
            {
                var style = Assert.IsType<System.Windows.Style>(WpfApplication.Current.FindResource(key));
                var element = (System.Windows.FrameworkElement)Activator.CreateInstance(style.TargetType)!;
                element.Style = style;
                switch (element)
                {
                    case System.Windows.Controls.ContentControl c: c.Content = key; break;
                    case System.Windows.Controls.TextBlock t: t.Text = key; break;
                    case System.Windows.Controls.ItemsControl i: i.ItemsSource = new[] { "One", "Two" }; break;
                }
                panel.Children.Add(element);
            }
            var w = TestWindow(panel);
            try
            {
                w.Show();
                Sta.DoEvents();
                foreach (System.Windows.FrameworkElement e in panel.Children) Assert.True(e.IsLoaded, e.Style.ToString());
                var mono = panel.Children.OfType<System.Windows.Controls.TextBlock>().Single();
                Assert.Equal(((FontFamily)WpfApplication.Current.FindResource("MonoFont")).Source, mono.FontFamily.Source);
                var card = (WpfBorder)panel.Children[Array.IndexOf(StyleKeys, "Card")];
                Assert.Equal(BrushColor("Surf"), Assert.IsType<SolidColorBrush>(card.Background).Color);

                // Avatar: a circle in Light, a rounded square in Dark (more in Avatar_SizesAndLetter_FollowTheDesign).
                var avatar = (System.Windows.Controls.ContentControl)panel.Children[Array.IndexOf(StyleKeys, "Avatar")];
                var expected = theme == AppTheme.Dark ? 3.0 : avatar.Width / 2;
                Assert.Equal(expected, Avatar.GetCornerRadius(avatar).TopLeft);
                // ToggleRow: the row is a WPF-UI ToggleSwitch.
                Assert.IsType<Wpf.Ui.Controls.ToggleSwitch>(panel.Children[Array.IndexOf(StyleKeys, "ToggleRow")]);
            }
            finally { w.Close(); }
        }
    });

    [Theory]
    [InlineData("work", "W")]
    [InlineData("personal", "P")]
    [InlineData("  ci", "C")]
    [InlineData("2nd", "2")]
    [InlineData("_lab", "L")]
    [InlineData("\u00e9lan", "\u00c9")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Avatar_Initial_IsTheFirstLetter_UpperCase(string? name, string expected)
    {
        Assert.Equal(expected, Avatar.Initial(name));
        Assert.True(new System.Globalization.StringInfo(Avatar.Initial(name)).LengthInTextElements <= 1);
    }

    [Fact]
    public void Avatar_SizesAndLetter_FollowTheDesign() => Sta.RunWpf(() =>
    {
        // Light: a circle with one letter, 28 px (Small) or 44 px (Large). Dark: a rounded square (radius 3) with no
        // letter, 10 px or 14 px. Mockup: .av, .hd .av, .tc .av, .tc .hd .av.
        var cases = new[]
        {
            (AppTheme.Light, AvatarSize.Small, 28.0, 14.0, true),
            (AppTheme.Light, AvatarSize.Large, 44.0, 22.0, true),
            (AppTheme.Dark, AvatarSize.Small, 10.0, 3.0, false),
            (AppTheme.Dark, AvatarSize.Large, 14.0, 3.0, false),
        };
        foreach (var (theme, size, side, radius, letter) in cases)
        {
            ThemeService.Apply(theme);
            var avatar = new System.Windows.Controls.ContentControl
            {
                Style = (System.Windows.Style)WpfApplication.Current.FindResource("Avatar"),
                Content = "personal",
            };
            Avatar.SetSize(avatar, size);
            var w = TestWindow(avatar);
            try
            {
                w.Show();
                Sta.DoEvents();
                var label = $"{theme} {size}";
                Assert.True(side == avatar.Width, label);
                Assert.True(side == avatar.Height, label);
                Assert.True(radius == Avatar.GetCornerRadius(avatar).TopLeft, label);
                var text = FindVisual<System.Windows.Controls.TextBlock>(avatar);
                Assert.Equal("P", text.Text);
                Assert.True(letter == (text.Visibility == System.Windows.Visibility.Visible), label);
            }
            finally { w.Close(); }
        }
    });

    [Fact]
    public void ToggleRow_IsAToggleSwitch_WhoseSwitchFollowsIt() => Sta.RunWpf(() =>
    {
        ThemeService.Apply(AppTheme.Light);
        var row = new Wpf.Ui.Controls.ToggleSwitch
        {
            Style = (System.Windows.Style)WpfApplication.Current.FindResource("ToggleRow"),
            Content = "_Start with Windows",
        };
        var w = TestWindow(row);
        try
        {
            w.Show();
            Sta.DoEvents();
            var inner = FindVisual<Wpf.Ui.Controls.ToggleSwitch>(row);
            Assert.False(inner.IsHitTestVisible); // clicks go to the row
            Assert.False(inner.Focusable);
            Assert.False(inner.IsChecked);
            row.IsChecked = true;
            Sta.DoEvents();
            Assert.True(inner.IsChecked);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void EveryWpfWindow_DerivesFromClauderooWindow()
    {
        // ClauderooWindow starts WPF before InitializeComponent; a window that skips it fails on its StaticResources
        // when it's the first one built.
        var windows = typeof(ClauderooWindow).Assembly.GetTypes()
            .Where(t => typeof(WpfWindow).IsAssignableFrom(t) && t != typeof(ClauderooWindow)).ToList();
        Assert.Contains(typeof(SampleWindow), windows);
        Assert.All(windows, t => Assert.True(t.IsSubclassOf(typeof(ClauderooWindow)), $"{t.Name} must derive from ClauderooWindow"));
    }

    [Fact]
    public void NoWinFormsWindowsRemain()
    {
        // T17: every window is WPF now. WinForms stays for the NotifyIcon, its menu and the message loop only: no Form
        // subclass is left in the tray (its hidden owner is a NativeWindow, not a Form), and no other WinForms control.
        var tray = typeof(TrayContext).Assembly.GetTypes();
        Assert.Empty(tray.Where(t => typeof(Form).IsAssignableFrom(t)).Select(t => t.FullName));
        Assert.Empty(tray.Where(t => typeof(Control).IsAssignableFrom(t)).Select(t => t.FullName));
        Assert.Contains(tray, t => t.IsSubclassOf(typeof(NativeWindow)) && t.DeclaringType == typeof(TrayContext)); // the owner
    }

    [Fact]
    public void NoSystemMessageBoxInTheTray()
    {
        // Every message box in the tray is the themed one (Themed.Message.Show), never WinForms' or WPF's MessageBox
        // (under any alias: WpfMessageBox.Show is caught too).
        var repo = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(repo, "clauderoo.slnx"))) repo = Path.GetDirectoryName(repo.TrimEnd('\\'))
            ?? throw new InvalidOperationException("clauderoo.slnx not found above the test folder.");
        var tray = Path.Combine(repo, "src", "Clauderoo.Tray");
        var found = Directory.EnumerateFiles(tray, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) &&
                        !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (f, i, line)))
            .Where(x => System.Text.RegularExpressions.Regex.IsMatch(x.line, @"MessageBox\s*\.\s*Show\s*\(") && !x.line.TrimStart().StartsWith("///"))
            .Select(x => $"{Path.GetRelativePath(tray, x.f)}:{x.i + 1}: {x.line.Trim()}")
            .ToList();
        Assert.Empty(found);
    }

    private static T FindVisual<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject =>
        TryFind<T>(root) ?? throw new InvalidOperationException($"No {typeof(T).Name} under {root}.");

    private static T? TryFind<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T found) return found;
            if (TryFind<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    // ---------- tray ----------

    [Fact]
    public void UiWindows_ExtractionKeepsBehaviour() => Sta.Run(() =>
    {
        // Every window the tray opens goes through UiWindows; TrayContext no longer creates or holds any of them.
        var shows = typeof(UiWindows).GetMethods(BindingFlags.Public | BindingFlags.Static).Select(m => m.Name).ToHashSet();
        foreach (var name in new[] { "ShowProfiles", "ShowConversations", "ShowLauncher", "ShowUpdate", "ShowDoctor", "ShowProblems" })
            Assert.Contains(name, shows);
        var formFields = typeof(TrayContext).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
            .Where(f => typeof(Form).IsAssignableFrom(f.FieldType)).Select(f => f.Name);
        Assert.Empty(formFields);
        // The behaviour itself is covered by the existing tests (TrayCoreTests and the window tests), unchanged.
    });

    [Fact]
    public void TrayContext_DisposedTwice_DoesNotThrow() => Sta.Run(() =>
    {
        // As on Quit: Application.Run disposes the context, then a caller may again. On a throwaway home (the
        // measuring mode's isolation), with the launcher hotkey off and no WPF warm-up.
        using var home = new TempHome();
        Directory.CreateDirectory(home.Paths.Root);
        File.WriteAllText(home.Paths.ConfigFile, System.Text.Json.JsonSerializer.Serialize(new
        {
            schemaVersion = 1, terminal = "wt", launcherHotkey = "", homeDir = home.Paths.DefaultHomeDir,
            homeJson = home.Paths.DefaultHomeJson, profiles = new { }, folders = new { },
        }));
        var delay = TrayContext.WpfWarmUpDelayMs;
        TrayContext.WpfWarmUpDelayMs = 0;
        try
        {
            var context = new TrayContext(openProfiles: false, isolatedHome: home.Paths);
            context.Dispose();
            context.Dispose();
        }
        finally { TrayContext.WpfWarmUpDelayMs = delay; }
    });

    // ---------- the gate: the published app ----------

    /// <summary>
    /// The real single-file clauderoow, published as the README and release.yml do, shows a WPF window from its WinForms
    /// loop in both themes, and typing reaches it (GateSwitches' --sample-window types into it and exits 0 only when
    /// the text arrived). Slow (a publish), so it runs only with CLAUDEROO_PUBLISH_TEST=1.
    /// </summary>
    [PublishFact]
    [Trait("Category", "Publish")]
    public void PublishedTray_StartsAndShowsSampleWindow_InBothThemes()
    {
        var repo = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(repo, "clauderoo.slnx"))) repo = Path.GetDirectoryName(repo.TrimEnd('\\'))
            ?? throw new InvalidOperationException("clauderoo.slnx not found above the test folder.");
        var dir = Path.Combine(Path.GetTempPath(), "clauderoo-publish-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            // Published from a copy of the sources (without their bin and obj), so it never touches the obj and bin
            // folders the IDE and the test run share. (A global BaseIntermediateOutputPath doesn't work: every project
            // would share one obj folder, and the real obj folders' generated files would be compiled as sources.)
            var src = Path.Combine(dir, "repo");
            CopySources(Path.Combine(repo, "src"), Path.Combine(src, "src"));
            File.Copy(Path.Combine(repo, "Directory.Build.props"), Path.Combine(src, "Directory.Build.props"));
            var publish = Run("dotnet", ["publish", Path.Combine(src, "src", "Clauderoo.Tray"), "-c", "Release", "-r", "win-x64",
                "-p:PublishSingleFile=true", "--self-contained", "false", "-o", Path.Combine(dir, "out")], TimeSpan.FromMinutes(5));
            Assert.True(publish == 0, $"dotnet publish exited {publish}");
            var exe = Path.Combine(dir, "out", "clauderoow.exe");
            Assert.True(File.Exists(exe));
            foreach (var theme in new[] { "light", "dark" })
                Assert.Equal(0, Run(exe, [GateSwitches.SampleWindowSwitch, theme], TimeSpan.FromSeconds(15)));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void CopySources(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var sub in Directory.GetDirectories(from))
            if (Path.GetFileName(sub) is not ("bin" or "obj")) CopySources(sub, Path.Combine(to, Path.GetFileName(sub)));
    }

    /// <summary>Runs a process to the end, or kills it (by its own handle) when the time is up and fails.</summary>
    private static int Run(string file, string[] args, TimeSpan timeout)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(psi)!;
        var output = p.StandardOutput.ReadToEndAsync();
        var error = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeout))
        {
            p.Kill(entireProcessTree: true);
            Assert.Fail($"{Path.GetFileName(file)} {string.Join(' ', args)} didn't exit within {timeout.TotalSeconds:0} s");
        }
        p.WaitForExit();
        if (p.ExitCode != 0) Console.Error.WriteLine(output.Result + error.Result);
        return p.ExitCode;
    }
}

/// <summary>A fact that runs only when CLAUDEROO_PUBLISH_TEST=1 (it publishes the app, which is slow).</summary>
public sealed class PublishFactAttribute : FactAttribute
{
    public PublishFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("CLAUDEROO_PUBLISH_TEST") != "1")
            Skip = "Publishes the app: set CLAUDEROO_PUBLISH_TEST=1 to run it.";
    }
}
