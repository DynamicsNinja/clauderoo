using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Clauderoo.Tray;
using Border = System.Windows.Controls.Border;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Control = System.Windows.Controls.Control;
using Panel = System.Windows.Controls.Panel;
using SystemColors = System.Windows.SystemColors;
using TextBlock = System.Windows.Controls.TextBlock;
using WpfApplication = System.Windows.Application;

namespace Clauderoo.Core.Tests;

/// <summary>
/// Text on a selected surface (a <c>Sel</c> background) uses <c>SelTx</c>: in high contrast Sel is the system highlight,
/// and only the highlight text colour is readable on it.
/// </summary>
[Collection(WpfCollection.Name)]
public class WpfHighContrastTests
{
    private static readonly DependencyProperty[] BackgroundProperties =
        [Border.BackgroundProperty, Control.BackgroundProperty, Panel.BackgroundProperty, TextBlock.BackgroundProperty];

    private static readonly DependencyProperty[] ForegroundProperties =
        [System.Windows.Documents.TextElement.ForegroundProperty, Control.ForegroundProperty, TextBlock.ForegroundProperty];

    /// <summary>The resource key of a setter's {DynamicResource Key} value (a DynamicResourceExtension, or the expression WPF makes of it).</summary>
    private static object? DynamicKey(object? value) => value switch
    {
        DynamicResourceExtension d => d.ResourceKey,
        null => null,
        _ => value.GetType().GetProperty("ResourceKey", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(value),
    };

    private static bool IsBackground(Setter s) => BackgroundProperties.Contains(s.Property);
    private static bool IsForeground(Setter s) => ForegroundProperties.Contains(s.Property);

    /// <summary>
    /// Every group of setters that applies together in one state: a style's own setters (with its BasedOn's), each
    /// style trigger on top of those, and the same for its control template's triggers.
    /// </summary>
    private static IEnumerable<(string State, IReadOnlyList<Setter> Setters)> States(string key, Style style)
    {
        var baseSetters = new List<Setter>();
        for (var s = style; s != null; s = s.BasedOn) baseSetters.InsertRange(0, s.Setters.OfType<Setter>());
        yield return (key, baseSetters);

        var triggers = new List<TriggerBase>(style.Triggers);
        if (baseSetters.LastOrDefault(s => s.Property == Control.TemplateProperty)?.Value is ControlTemplate template)
            triggers.AddRange(template.Triggers);
        foreach (var t in triggers)
        {
            var setters = t switch
            {
                Trigger tr => tr.Setters.OfType<Setter>(),
                DataTrigger dt => dt.Setters.OfType<Setter>(),
                MultiTrigger mt => mt.Setters.OfType<Setter>(),
                MultiDataTrigger mdt => mdt.Setters.OfType<Setter>(),
                _ => [],
            };
            var name = t is Trigger trig ? $"{key}:{trig.Property.Name}={trig.Value}" : $"{key}:{t.GetType().Name}";
            // A trigger's foreground wins over the base one; without one, the base foreground still applies.
            yield return (name, [.. baseSetters.Where(IsForeground), .. setters]);
        }
    }

    private static ResourceDictionary StylesDictionary() =>
        WpfApplication.Current.Resources.MergedDictionaries.Single(d => d.Source?.ToString().EndsWith("/Styles.xaml") == true);

    [Fact]
    public void Styles_TextOnSelBackground_IsSelTx_InHighContrast() => Sta.RunWpf(() =>
    {
        var saved = ThemeService.HighContrast;
        try
        {
            ThemeService.HighContrast = () => true;
            ThemeService.Apply(AppTheme.Light);
            var styles = StylesDictionary();
            var selStates = new List<string>();
            foreach (var key in styles.Keys.OfType<string>())
            {
                if (styles[key] is not Style style) continue;
                foreach (var (state, setters) in States(key, style))
                {
                    // Only states whose own setters put Sel on a background (base setters repeated in triggers aren't).
                    var ownBackground = setters.Where(IsBackground).LastOrDefault();
                    if (ownBackground == null || !Equals(DynamicKey(ownBackground.Value), "Sel")) continue;
                    selStates.Add(state);
                    var foreground = setters.LastOrDefault(IsForeground);
                    Assert.True(foreground != null, $"{state}: a Sel background with no foreground set");
                    Assert.True(Equals(DynamicKey(foreground!.Value), "SelTx") || Equals(DynamicKey(foreground.Value), "SelItemTx"),
                        $"{state}: text on Sel is {DynamicKey(foreground.Value) ?? foreground.Value}, not SelTx or SelItemTx");
                }
            }
            // The scan found the Sel state there is today (LabelPill); a new one is checked the same way.
            Assert.Contains("LabelPill", selStates);

            // And in high contrast SelTx is the highlight text on the highlight.
            var pill = new Border { Style = (Style)styles["LabelPill"] };
            Assert.Equal(SystemColors.HighlightColor, Assert.IsType<SolidColorBrush>(pill.Background).Color);
            Assert.Equal(SystemColors.HighlightTextColor,
                Assert.IsType<SolidColorBrush>(System.Windows.Documents.TextElement.GetForeground(pill)).Color);
        }
        finally
        {
            ThemeService.HighContrast = saved;
            ThemeService.Refresh();
        }
    });

    [Theory]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void InteractionStates_AreSystemColours_AndShowOnTheSurface(AppTheme theme) => Sta.RunWpf(() =>
    {
        var saved = ThemeService.HighContrast;
        try
        {
            ThemeService.HighContrast = () => true;
            ThemeService.Apply(theme);
            object Res(string key) => WpfApplication.Current.FindResource(key);
            Assert.Same(SystemColors.HighlightBrush, Res("Hover"));
            Assert.Same(SystemColors.HighlightBrush, Res("Surf2Hover"));
            // Pressed carries HighlightText too: the dark control colour where that reads (4.5:1), else the highlight.
            var darkReads = ThemeService.Contrast(SystemColors.HighlightTextColor, SystemColors.ControlDarkColor) >= 4.5;
            var pressed = darkReads ? SystemColors.ControlDarkBrush : SystemColors.HighlightBrush;
            Assert.Same(pressed, Res("Pressed"));
            Assert.Same(pressed, Res("Surf2Pressed"));
            Assert.Same(SystemColors.HotTrackBrush, Res("AccHover"));
            Assert.Same(SystemColors.WindowTextBrush, Res("AccPressed"));
            // Feedback: hover differs from the surface it is on, and the accent states from the accent and each other.
            Color Of(string key) => Assert.IsType<SolidColorBrush>(Res(key)).Color;
            Assert.NotEqual(Of("Surf"), Of("Hover"));
            Assert.NotEqual(Of("Surf2"), Of("Surf2Hover"));
            if (darkReads) Assert.NotEqual(Of("Hover"), Of("Pressed"));
            Assert.True(ThemeService.Contrast(SystemColors.HighlightTextColor, Of("Pressed")) >= 4.5
                        || Of("Pressed") == SystemColors.HighlightColor, "HighlightText reads on Pressed");
            Assert.NotEqual(Of("Acc"), Of("AccHover"));
            Assert.NotEqual(Of("Acc"), Of("AccPressed"));
            Assert.NotEqual(Of("AccHover"), Of("AccPressed"));
        }
        finally
        {
            ThemeService.HighContrast = saved;
            ThemeService.Refresh();
        }
    });

    [Theory]
    [InlineData(AppTheme.Light, "#5c5c5c")]
    [InlineData(AppTheme.Dark, "#9ea4af")]
    public void SelTx_IsSub_OutsideHighContrast(AppTheme theme, string sub) => Sta.RunWpf(() =>
    {
        var saved = ThemeService.HighContrast;
        try
        {
            ThemeService.HighContrast = () => false;
            ThemeService.Apply(theme);
            Color Of(string key) => Assert.IsType<SolidColorBrush>(WpfApplication.Current.FindResource(key)).Color;
            Assert.Equal((Color)ColorConverter.ConvertFromString(sub), Of("SelTx"));
            Assert.Equal(Of("Sub"), Of("SelTx"));
        }
        finally { ThemeService.HighContrast = saved; }
    });

    // ---------- text on Hover and Pressed ----------

    private static readonly string[] HoverBackgrounds = ["Hover", "Pressed", "Surf2Hover", "Surf2Pressed"];

    /// <summary>Text on a hover or pressed background: a Hover twin (HoverTextTokens), or a selection's text.</summary>
    private static bool ReadableOnHover(string key) =>
        ThemeService.HoverTextTokens.Any(t => t.Key == key) || key is "SelItemTx" or "SelTx" or "AccTx";

    private static string? DynamicKeyOf(string? value)
    {
        var m = value == null ? null : System.Text.RegularExpressions.Regex.Match(value, @"^\{DynamicResource\s+(\w+)\}$");
        return m is { Success: true } ? m.Groups[1].Value : null;
    }

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "clauderoo.slnx"))) return d.FullName;
        throw new InvalidOperationException("clauderoo.slnx not found above the test folder.");
    }

    [Fact]
    public void EveryHoverOrPressedBackground_SetsItsTextToo()
    {
        // In high contrast Hover is the system highlight (Pressed the dark control colour): text left in WindowText on it
        // can't be read. So every trigger, in Styles.xaml and in every window's own XAML, that puts one of them on a
        // background also sets the text, to a Hover twin (the same colour outside high contrast, HighlightText in it).
        var src = Path.Combine(RepoRoot(), "src", "Clauderoo.Tray");
        var files = Directory.EnumerateFiles(src, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
        var found = new List<string>();
        var bad = new List<string>();
        foreach (var file in files)
        {
            var doc = System.Xml.Linq.XDocument.Load(file, System.Xml.Linq.LoadOptions.SetLineInfo);
            foreach (var trigger in doc.Descendants().Where(e => e.Name.LocalName is "Trigger" or "MultiTrigger" or "DataTrigger" or "MultiDataTrigger"))
            {
                var setters = trigger.Elements().Where(e => e.Name.LocalName == "Setter").ToList();
                var background = setters.FirstOrDefault(e => ((string?)e.Attribute("Property"))?.EndsWith("Background") == true
                                                              && HoverBackgrounds.Contains(DynamicKeyOf((string?)e.Attribute("Value"))));
                if (background == null) continue;
                var where = $"{Path.GetFileName(file)}:{((System.Xml.IXmlLineInfo)trigger).LineNumber}";
                found.Add(where);
                var text = setters.Where(e => ((string?)e.Attribute("Property"))?.EndsWith("Foreground") == true)
                    .Select(e => DynamicKeyOf((string?)e.Attribute("Value"))).ToList();
                if (text.Count == 0 || !text.All(k => k != null && ReadableOnHover(k)))
                    bad.Add($"{where}: {DynamicKeyOf((string?)background.Attribute("Value"))} with text {string.Join(", ", text.Select(k => k ?? "(not a token)"))}");
            }
        }
        Assert.True(found.Count >= 15, $"the scan found only {found.Count} hover triggers");
        Assert.Empty(bad);
    }

    [Theory]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void WpfUiPointerOverAliases_NeverPutTheHighlightUnderUnchangedText(AppTheme theme) => Sta.RunWpf(() =>
    {
        // WPF-UI's own hover faces (our aliases): WPF-UI doesn't change its text on them, so in high contrast none may be
        // the highlight unless its text alias is the highlight text.
        var saved = ThemeService.HighContrast;
        try
        {
            ThemeService.HighContrast = () => true;
            ThemeService.Apply(theme);
            object Res(string key) => WpfApplication.Current.FindResource(key);
            var hovers = ThemeService.WpfUiAliases.Where(a => a.WpfUiKey.EndsWith("PointerOver")).ToList();
            Assert.NotEmpty(hovers);
            foreach (var (key, _) in hovers)
            {
                var text = key.Replace("Background", "Foreground");
                var textIsHighlight = ThemeService.WpfUiAliases.Any(a => a.WpfUiKey == text) && ReferenceEquals(Res(text), SystemColors.HighlightTextBrush);
                Assert.True(!ReferenceEquals(Res(key), SystemColors.HighlightBrush) || textIsHighlight, $"{key} is the highlight under unchanged text");
            }
        }
        finally
        {
            ThemeService.HighContrast = saved;
            ThemeService.Refresh();
        }
    });

    [Theory]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void HoverText_IsTheTextsOwnColour_AndTheHighlightTextInHighContrast(AppTheme theme) => Sta.RunWpf(() =>
    {
        var saved = ThemeService.HighContrast;
        try
        {
            object Res(string key) => WpfApplication.Current.FindResource(key);
            ThemeService.HighContrast = () => false;
            ThemeService.Apply(theme);
            foreach (var (key, token) in ThemeService.HoverTextTokens) Assert.Same(Res(token), Res(key));
            Assert.False(ThemeService.IsHighContrast);

            ThemeService.HighContrast = () => true;
            ThemeService.Refresh();
            foreach (var (key, _) in ThemeService.HoverTextTokens) Assert.Same(SystemColors.HighlightTextBrush, Res(key));
            Assert.True(ThemeService.IsHighContrast);
        }
        finally
        {
            ThemeService.HighContrast = saved;
            ThemeService.Refresh();
        }
    });

    // ---------- secondary text and icons inside a highlighted row ----------

    [Theory]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void RowSubText_OnAHighlightedRow_IsTheHighlightText_InHighContrastOnly(AppTheme theme) => Sta.RunWpf(() =>
    {
        // A caption, a mono subline, plain Sub text and icons in a row: Sub as ever, and HighlightText while the row is
        // under the pointer or selected (RowState.Highlighted) in high contrast, where the row is the system highlight.
        var saved = ThemeService.HighContrast;
        try
        {
            object Res(string key) => WpfApplication.Current.FindResource(key);
            FrameworkElement[] Make()
            {
                var els = new FrameworkElement[]
                {
                    new TextBlock { Style = (Style)Res("RowCaption") }, new TextBlock { Style = (Style)Res("RowMonoSub") },
                    new TextBlock { Style = (Style)Res("RowSub") }, new DecorativeSymbol { Style = (Style)Res("RowIcon") },
                    new DecorativeSymbol { Style = (Style)Res("RowGlyph") },
                };
                var host = new StackPanel();
                foreach (var e in els) host.Children.Add(e);
                return els;
            }
            static System.Windows.Media.Brush Fg(FrameworkElement e) => e is TextBlock t ? t.Foreground : ((DecorativeSymbol)e).Foreground;

            foreach (var hc in new[] { false, true })
            {
                ThemeService.HighContrast = () => hc;
                ThemeService.Apply(theme);
                var els = Make();
                foreach (var e in els) Assert.Same(Res("Sub"), Fg(e));
                foreach (var e in els) RowState.SetHighlighted(e, true);
                foreach (var e in els) Assert.Same(hc ? SystemColors.HighlightTextBrush : Res("Sub"), Fg(e));
            }
        }
        finally
        {
            ThemeService.HighContrast = saved;
            ThemeService.Refresh();
        }
    });

    [Fact]
    public void Sidebar_SelectedRowsSubline_IsTheHighlightText_InHighContrast() => Sta.RunWpf(() =>
    {
        // The leftover from the cleanup round: the sidebar's sublines stayed WindowText on the highlight.
        var saved = ThemeService.HighContrast;
        var home = new TempHome();
        try
        {
            ThemeService.HighContrast = () => true;
            ThemeService.Apply(AppTheme.Light);
            var pm = new ProfileManager(home.Paths, new FakeEnv(), () => DateTime.Now, new FakeSecretStore(), new FakeGcloud(), new FakeSecretStore())
            { HelperExe = @"C:\x\clauderoo.exe" };
            pm.Init();
            pm.Add("work");
            pm.SetDefault("personal");
            var w = MainShellTests.NewWindow(pm);
            MainShellTests.Show(w);
            try
            {
                w.Open("work", "account");
                Sta.DoEvents();
                w.UpdateLayout();
                TextBlock Subline(string name)
                {
                    var item = (ListBoxItem)w.ProfileList.ItemContainerGenerator.ContainerFromItem(
                        w.Model.Profiles.Single(p => p.Name == name));
                    return MainShellTests.Visible<TextBlock>(item).Single(t => t.Style == w.FindResource("RowCaption"));
                }
                Assert.True(RowState.GetHighlighted(Subline("work")));
                Assert.Same(SystemColors.HighlightTextBrush, Subline("work").Foreground);
                Assert.NotSame(SystemColors.HighlightTextBrush, Subline("personal").Foreground); // not highlighted: Sub
            }
            finally { w.Close(); }
        }
        finally
        {
            home.Dispose();
            ThemeService.HighContrast = saved;
            ThemeService.Refresh();
        }
    });
}
