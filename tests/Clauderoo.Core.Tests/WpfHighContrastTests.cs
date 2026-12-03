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
            Assert.Same(SystemColors.ControlDarkBrush, Res("Pressed"));
            Assert.Same(SystemColors.HighlightBrush, Res("Surf2Hover"));
            Assert.Same(SystemColors.ControlDarkBrush, Res("Surf2Pressed"));
            Assert.Same(SystemColors.HotTrackBrush, Res("AccHover"));
            Assert.Same(SystemColors.WindowTextBrush, Res("AccPressed"));
            // Feedback: hover differs from the surface it is on, and the accent states from the accent and each other.
            Color Of(string key) => Assert.IsType<SolidColorBrush>(Res(key)).Color;
            Assert.NotEqual(Of("Surf"), Of("Hover"));
            Assert.NotEqual(Of("Surf2"), Of("Surf2Hover"));
            Assert.NotEqual(Of("Hover"), Of("Pressed"));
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
}
