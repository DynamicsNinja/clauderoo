using System.Windows;
using System.Windows.Media;
using Clauderoo.Tray;
using Color = System.Windows.Media.Color;
using WpfApplication = System.Windows.Application;

namespace Clauderoo.Core.Tests;

/// <summary>
/// The shared design system (Styles.xaml and the theme tokens): the state and metric tokens exist in both themes and in
/// high contrast, the focus visuals resolve, hover never looks like selection, and the text tokens meet AA.
/// </summary>
[Collection(WpfCollection.Name)]
public class DesignSystemTests
{
    public static TheoryData<AppTheme, bool> Themes => new()
    {
        { AppTheme.Light, false }, { AppTheme.Dark, false }, { AppTheme.Light, true }, { AppTheme.Dark, true },
    };

    private static readonly string[] FocusKeys = ["FocusVisual", "FocusVisualCard", "FocusVisualInset"];

    private static readonly string[] SharedStyleKeys =
    [
        "Caption", "CardTitle", "SectionLabel", "PageTitle", "PageIntro", "TableHeaderText", "MonoText", "MonoSubText",
        "SearchField", "Card", "SettingRow", "RowGroup", "GroupRow", "RowGlyph", "RowTitle", "RowNote", "ToggleRow",
        "ProfileTile", "StatTile", "Segmented", "LabelPill", "Kbd", "KeyChip", "PrimaryButton", "SubtleButton",
        "IconButton", "LinkButton", "InlineLink", "TextLink", "DialogButton", "DialogPrimaryButton", "DialogTitleBar",
        "DialogBody", "DialogFooter", "DialogActions", "FieldLabel", "FieldLabelFirst", "InlineLabel", "FieldMessage", "Avatar",
    ];

    private static void Apply(AppTheme theme, bool highContrast)
    {
        ThemeService.HighContrast = () => highContrast;
        ThemeService.Apply(theme);
    }

    private static void Reset(Func<bool> saved)
    {
        ThemeService.HighContrast = saved;
        ThemeService.Apply(AppTheme.Light);
    }

    private static object Res(object key) => WpfApplication.Current.FindResource(key);

    private static Color Solid(string key) => Assert.IsType<SolidColorBrush>(Res(key)).Color;

    /// <summary>A colour as it shows over <paramref name="under"/> (the state tokens may be translucent overlays).</summary>
    private static Color Over(Color top, Color under)
    {
        var a = top.A / 255.0;
        byte Mix(byte t, byte u) => (byte)Math.Round(t * a + u * (1 - a));
        return Color.FromRgb(Mix(top.R, under.R), Mix(top.G, under.G), Mix(top.B, under.B));
    }

    /// <summary>The WCAG 2 contrast ratio of two opaque colours.</summary>
    internal static double Contrast(Color a, Color b)
    {
        static double Lin(byte c)
        {
            var s = c / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        static double L(Color c) => 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
        var (hi, lo) = (Math.Max(L(a), L(b)), Math.Min(L(a), L(b)));
        return (hi + 0.05) / (lo + 0.05);
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Tokens_StateEdgeAndMetricKeys_Resolve(AppTheme theme, bool highContrast) => Sta.RunWpf(() =>
    {
        var saved = ThemeService.HighContrast;
        try
        {
            Apply(theme, highContrast);
            foreach (var key in ThemeService.StateBrushKeys) Assert.IsType<SolidColorBrush>(Res(key));
            foreach (var key in ThemeService.EdgeBrushKeys) Assert.IsAssignableFrom<System.Windows.Media.Brush>(Res(key));
            foreach (var key in ThemeService.MetricKeys) Assert.NotNull(Res(key));
            Assert.Equal(theme == AppTheme.Dark ? 30.0 : 32.0, (double)Res("ControlHeight"));
            // WPF-UI's input keys are our tokens, so every TextBox, PasswordBox and ComboBox follows the theme (A-03, C-12).
            foreach (var (wpfUiKey, token) in ThemeService.WpfUiAliases) Assert.Same(Res(token), Res(wpfUiKey));
        }
        finally { Reset(saved); }
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public void FocusVisuals_Resolve_AndDrawATwoPixelRingInFocusRing(AppTheme theme, bool highContrast) => Sta.RunWpf(() =>
    {
        var saved = ThemeService.HighContrast;
        try
        {
            Apply(theme, highContrast);
            foreach (var key in FocusKeys)
            {
                var style = Assert.IsType<Style>(Res(key));
                var template = Assert.IsType<System.Windows.Controls.ControlTemplate>(
                    style.Setters.OfType<Setter>().Single(s => s.Property == System.Windows.Controls.Control.TemplateProperty).Value);
                var control = new System.Windows.Controls.Control { Template = template };
                control.ApplyTemplate();
                var ring = Assert.IsType<System.Windows.Controls.Border>(System.Windows.Media.VisualTreeHelper.GetChild(control, 0));
                Assert.Equal(new Thickness(2), ring.BorderThickness);
                Assert.Same(Res("FocusRing"), ring.BorderBrush);
            }
            // WPF's default focus visual and WPF-UI's are the same ring, so every control has it.
            Assert.Same(Res("FocusVisual"), Assert.IsType<Style>(Res(SystemParameters.FocusVisualStyleKey)).BasedOn);
            Assert.Same(Res("FocusVisual"), Assert.IsType<Style>(Res("DefaultControlFocusVisualStyle")).BasedOn);
            foreach (var key in new[] { "PrimaryButton", "SubtleButton", "LinkButton", "TextLink", "ToggleRow" })
            {
                var focus = ((Style)Res(key)).Setters.OfType<Setter>().Single(s => s.Property == FrameworkElement.FocusVisualStyleProperty);
                Assert.Contains(focus.Value, FocusKeys.Select(Res));
            }
        }
        finally { Reset(saved); }
    });

    [Theory]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void Hover_DiffersFromSelection_OnEverySurface(AppTheme theme) => Sta.RunWpf(() =>
    {
        var saved = ThemeService.HighContrast;
        try
        {
            Apply(theme, false);
            foreach (var surface in new[] { "Bg", "Surf", "Surf2" })
            {
                var under = Solid(surface);
                var hover = Over(Solid("Hover"), under);
                Assert.NotEqual(under, hover);           // hover shows
                Assert.NotEqual(Solid("Sel"), hover);    // and isn't the selection (A-07)
                Assert.NotEqual(Over(Solid("Pressed"), under), hover);
            }
            Assert.NotEqual(Solid("Surf2"), Solid("Surf2Hover"));
            Assert.NotEqual(Solid("Acc"), Solid("AccHover"));
        }
        finally { Reset(saved); }
    });

    [Theory]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void TextTokens_MeetAA_OnBgSurfAndSurf2(AppTheme theme) => Sta.RunWpf(() =>
    {
        var saved = ThemeService.HighContrast;
        try
        {
            Apply(theme, false);
            foreach (var text in new[] { "Mute", "Sub", "Tx" })
            foreach (var surface in new[] { "Bg", "Surf", "Surf2" })
            {
                var ratio = Contrast(Solid(text), Solid(surface));
                Assert.True(ratio >= 4.5, $"{theme}: {text} on {surface} is {ratio:0.00}:1");
            }
            Assert.True(Contrast(Solid("SelTx"), Solid("Sel")) >= 4.5, "SelTx on Sel");
        }
        finally { Reset(saved); }
    });

    [Theory]
    [MemberData(nameof(Themes))]
    public void SharedStyles_AllResolve(AppTheme theme, bool highContrast) => Sta.RunWpf(() =>
    {
        var saved = ThemeService.HighContrast;
        try
        {
            Apply(theme, highContrast);
            foreach (var key in SharedStyleKeys) Assert.IsType<Style>(Res(key));
            foreach (var key in new[] { "SpaceXS", "SpaceS", "SpaceM", "SpaceL", "SpaceXL", "FontSizeMicro", "FontSizeCaption", "FontSizeBody", "FontSizeStat" })
                Assert.IsType<double>(Res(key));
            Assert.Equal(new[] { 11.0, 12.0, 14.0, 22.0 },
                new[] { "FontSizeMicro", "FontSizeCaption", "FontSizeBody", "FontSizeStat" }.Select(k => (double)Res(k)));
        }
        finally { Reset(saved); }
    });

    [Fact]
    public void FieldMessage_ShowsTheStateAndText_AndClears() => Sta.RunWpf(() =>
    {
        var m = new System.Windows.Controls.ContentControl { Style = (Style)Res("FieldMessage") };
        Clauderoo.Tray.FieldMessage.Show(m, "Name taken", Clauderoo.Tray.FieldMessage.Error);
        Assert.Equal("Name taken", m.Content);
        Assert.Equal(Clauderoo.Tray.FieldMessage.Error, m.Tag);
        Assert.Equal(System.Windows.Automation.AutomationLiveSetting.Polite, System.Windows.Automation.AutomationProperties.GetLiveSetting(m));
        Clauderoo.Tray.FieldMessage.Show(m, null);
        Assert.Equal("", m.Content);
        Assert.Equal(Clauderoo.Tray.FieldMessage.Hint, m.Tag);
    });

    [Fact]
    public void ClauderooWindow_FindsTheTitleBar() => Sta.RunWpf(() =>
    {
        var bar = new Wpf.Ui.Controls.TitleBar();
        var panel = new System.Windows.Controls.DockPanel();
        panel.Children.Add(new System.Windows.Controls.TextBlock());
        panel.Children.Add(bar);
        Assert.Same(bar, ClauderooWindow.FindTitleBar(panel));
    });
}
