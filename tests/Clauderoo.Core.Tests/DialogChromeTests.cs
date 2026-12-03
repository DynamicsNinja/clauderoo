using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Clauderoo.Tray;
using ImageIcon = Wpf.Ui.Controls.ImageIcon;
using TitleBar = Wpf.Ui.Controls.TitleBar;
using TextBlock = System.Windows.Controls.TextBlock;
using Label = System.Windows.Controls.Label;
using Size = System.Windows.Size;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxResult = System.Windows.MessageBoxResult;
using MessageBoxImage = System.Windows.MessageBoxImage;
using static Clauderoo.Core.Tests.WpfWindowTestUtil;
using WpfButton = System.Windows.Controls.Button;

namespace Clauderoo.Core.Tests;

/// <summary>
/// Every dialog and tool window (audit C): its title bar is really there (a phase-1 regression had the DialogTitleBar style
/// replace WPF-UI's, leaving a bar with no template, so no title and no close button), and nothing in it is clipped at
/// its smallest size, in both themes.
/// </summary>
[Collection(WpfCollection.Name)]
public class DialogChromeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "clauderoo-chrome-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static T Private<T>(params object?[] args) =>
        (T)Activator.CreateInstance(typeof(T), BindingFlags.Instance | BindingFlags.NonPublic, null, args, null)!;

    private (string Name, Func<Window> Make)[] Windows()
    {
        Directory.CreateDirectory(Path.Combine(_root, "desktop"));
        Directory.CreateDirectory(Path.Combine(_root, "app"));
        var removed = new RemovedCopy("old", "1", DateTime.Now.AddDays(-2), 12_345_678, @"C:\x\old", @"C:\x\old-iso");
        return
        [
            ("New profile", () => new NewProfileDialog(["work"])),
            ("Desktop shortcut", () => new ShortcutWindow("work", Path.Combine(_root, "app"), Path.Combine(_root, "desktop"), (_, _) => true,
                () => Path.Combine(_root, "clauderoow.exe"), () => { }, _ => null, _ => TasksResult.AlreadyThere, (_, _) => true,
                new ClauderooPaths(_root), null)),
            ("Import profiles from a link", () => new ImportLinkWindow((_, _, _) => Task.FromResult(""), (_, _) => throw new InvalidOperationException(),
                (_, _) => throw new InvalidOperationException())),
            ("Folder launcher hotkey", () => Private<HotkeyDialog>("Ctrl+Alt+K")),
            ("Rename profile", () => Private<InputDialog>("Rename profile", "New name for 'work':", null, InputDialog.ProfileNameHint, true)),
            ("Use clauderoo from Claude", () => new UseFromClaudeDialog("claude mcp add clauderoo -- clauderoo mcp", _ => true)),
            ("Update", () => new UpdateForm("example/clauderoo", () => true) { AutoStart = false }),
            ("Delete permanently", () => new MessageWindow("Remove profile 'work'? Its settings and logins move to Removed profiles.",
                "Delete permanently", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)),
            ("Check this PC", () => new DoctorForm((_, _) => Task.FromResult<IReadOnlyList<CheckItem>>([]))),
            ("Recent messages", () => new ProblemsForm(_ => Task.FromResult(new FixOutcome(true, "")), () => { })),
            ("Removed profiles", () => RemovedProfilesDialog.CreateForTest(() => [removed], _ => Task.FromResult(new PurgeResult([], [], 0)))),
            ("Choose what's shared: skills", () => ExclusionPicker.CreateForTest("skills", ["a", "b"], ["b"])),
        ];
    }

    internal static List<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        var found = new List<T>();
        void Walk(DependencyObject d)
        {
            if (d is T t) found.Add(t);
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
        }
        Walk(root);
        return found;
    }

    [Theory]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void EveryDialog_HasATitleBar_WithItsTitle_TheIcon_AndAClose(AppTheme theme) => Sta.RunWpf(() =>
    {
        ThemeService.Apply(theme);
        foreach (var (title, make) in Windows())
        {
            var w = make();
            ShowOffScreen(w);
            try
            {
                Sta.DoEvents();
                var bar = ClauderooWindow.FindTitleBar(w);
                Assert.NotNull(bar);
                Assert.True(bar!.Template != null, $"{title}: the title bar has no template");
                Assert.Equal(44, bar.ActualHeight); // the mockup's .dlg .tb (C-03)
                Assert.Equal(title, w.Title);
                var text = Find<TextBlock>(bar).SingleOrDefault(t => t.Text == title);
                Assert.True(text is { IsVisible: true, ActualWidth: > 0 }, $"{title}: the title isn't shown");
                Assert.Equal(((SolidColorBrush)w.FindResource("Sub")).Color, ((SolidColorBrush)text!.Foreground).Color);
                var close = Find<FrameworkElement>(bar).Single(e => e.Name == "PART_CloseButton");
                Assert.True(close.IsVisible && close.ActualWidth > 0, $"{title}: no close button");
                Assert.DoesNotContain(Find<FrameworkElement>(bar), e => e.Name is "PART_MinimizeButton" or "PART_MaximizeButton" && e.IsVisible);
                Assert.IsType<ImageIcon>(bar.Icon); // the app icon on every window (C-03)
            }
            finally { w.Close(); }
        }
        ThemeService.Apply(AppTheme.Light);
    });

    [Theory]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void EveryDialog_AtItsSmallestSize_KeepsItsButtonsAndTextInsideTheWindow(AppTheme theme) => Sta.RunWpf(() =>
    {
        ThemeService.Apply(theme);
        foreach (var (title, make) in Windows())
        {
            var w = make();
            if (w.ResizeMode != ResizeMode.NoResize)
            {
                w.Width = w.MinWidth;
                w.Height = w.MinHeight;
            }
            ShowOffScreen(w);
            try
            {
                Sta.DoEvents();
                w.UpdateLayout();
                var content = (FrameworkElement)w.Content;
                foreach (var e in Find<FrameworkElement>(content).Where(e => e is WpfButton or TextBlock or Label && e.IsVisible))
                {
                    if (Find<TitleBar>(w).Any(b => b.IsAncestorOf(e))) continue;
                    var box = e.TransformToAncestor(content).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight));
                    Assert.True(box.Right <= content.ActualWidth - 24 + 0.5,
                        $"{title}: {e.GetType().Name} '{(e as TextBlock)?.Text ?? (e as ContentControl)?.Content}' ends at {box.Right:0.#} of {content.ActualWidth:0.#}");
                    Assert.True(box.Bottom <= content.ActualHeight + 0.5, $"{title}: {e.GetType().Name} is cut off at the bottom");
                    if (e is TextBlock { TextWrapping: TextWrapping.NoWrap, TextTrimming: TextTrimming.None } t && t.Text.Length > 0)
                    {
                        t.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                        var needs = t.DesiredSize.Width - t.Margin.Left - t.Margin.Right;
                        Assert.True(needs <= t.ActualWidth + 0.5, $"{title}: '{t.Text}' needs {needs:0.#} but has {t.ActualWidth:0.#}");
                    }
                }
            }
            finally { w.Close(); }
        }
        ThemeService.Apply(AppTheme.Light);
    });

    /// <summary>
    /// The icon pass: every icon is a <see cref="DecorativeSymbol"/>, which screen readers skip with everything inside it
    /// (a plain SymbolIcon lets UI Automation reach the TextBlock it draws, and Narrator reads its private-use character).
    /// Checks a window: the symbols' peers are neither control nor content and have no children; no other TextBlock draws
    /// an icon-font character (outside WPF-UI's own controls); and no peer in UI Automation's tree is named with one.
    /// </summary>
    /// <summary>Drawn by a DecorativeSymbol (the TextBlock inside it).</summary>
    internal static bool InSymbol(DependencyObject d)
    {
        for (var p = VisualTreeHelper.GetParent(d); p != null; p = VisualTreeHelper.GetParent(p))
            if (p is DecorativeSymbol) return true;
        return false;
    }

    internal static void AssertIconsAreSilent(Window w, string title)
    {
        // A private-use character: the BMP's (U+E000-U+F8FF), or planes 15 and 16 (U+F0000-U+10FFFF, where newer
        // Fluent symbols live), whole or as a stray half of a surrogate pair.
        static bool IconText(string? t) => t is { Length: > 0 }
            && (t.EnumerateRunes().Any(r => r.Value is >= 0xE000 and <= 0xF8FF or >= 0xF0000) || t.Any(char.IsSurrogate));
        static bool InWpfUi(DependencyObject d)
        {
            for (var p = VisualTreeHelper.GetParent(d); p != null; p = VisualTreeHelper.GetParent(p))
                if (p.GetType().Namespace?.StartsWith("Wpf.Ui") == true) return true; // a WPF-UI control's own icon
            return false;
        }
        var symbols = Find<DecorativeSymbol>(w);
        foreach (var g in symbols)
        {
            var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(g);
            Assert.NotNull(peer);
            Assert.False(peer.IsControlElement(), $"{title}: a symbol is a control element");
            Assert.False(peer.IsContentElement(), $"{title}: a symbol is a content element");
            Assert.Null(peer.GetChildren());
        }
        foreach (var t in Find<TextBlock>(w).Where(t => IconText(t.Text) && !InSymbol(t) && !InWpfUi(t)))
            Assert.Fail($"{title}: '{t.Name}' draws an icon-font character as text; use a DecorativeSymbol");
        foreach (var s in Find<Wpf.Ui.Controls.SymbolIcon>(w).Where(s => s is not DecorativeSymbol && !InWpfUi(s)))
            Assert.Fail($"{title}: a plain SymbolIcon ({s.Symbol}); use a DecorativeSymbol, which screen readers skip");

        void Walk(System.Windows.Automation.Peers.AutomationPeer peer)
        {
            if (peer is System.Windows.Automation.Peers.UIElementAutomationPeer { Owner: var owner } && InWpfUi(owner)) return;
            Assert.False(IconText(peer.GetName()), $"{title}: UI Automation reads an icon character ({peer.GetClassName()})");
            foreach (var child in peer.GetChildren() ?? []) Walk(child);
        }
        Walk(System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(w)!);
    }

    [Fact]
    public void Icons_AreDecorativeSymbols_ScreenReadersSkipThem() => Sta.RunWpf(() =>
    {
        // Message box (its state icon), Update and Check this PC (the heading symbol), Recent messages (marks), New profile
        // (the choice symbols), and every other dialog: no icon reaches UI Automation.
        var seen = 0;
        foreach (var (title, make) in Windows())
        {
            var w = make();
            ShowOffScreen(w);
            try
            {
                Sta.DoEvents();
                seen += Find<DecorativeSymbol>(w).Count;
                AssertIconsAreSilent(w, title);
            }
            finally { w.Close(); }
        }
        Assert.True(seen >= 5, $"only {seen} symbols in the dialogs");
        var m = new MessageWindow("t", "c", MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.None);
        Assert.IsType<DecorativeSymbol>(m.IconGlyph);
        Assert.Equal(StateSymbols.Warning, m.IconGlyph.Symbol);
    });

    [Fact]
    public void GlyphsAndCode_UseTheSharedSizesAndFonts() => Sta.RunWpf(() =>
    {
        var m = new MessageWindow("t", "c", MessageBoxButton.OK, MessageBoxImage.Warning, MessageBoxResult.None);
        Assert.Equal((double)m.FindResource("IconSizeLarge"), m.IconGlyph.FontSize);
        Assert.Null(m.TryFindResource("IconFont")); // one icon set: the Segoe icon font is gone
        var u = new UseFromClaudeDialog("cmd", _ => true);
        Assert.Same(u.FindResource("CodeFont"), u.Command.FontFamily);
        Assert.Equal("Cascadia Mono, Consolas", ((System.Windows.Media.FontFamily)u.FindResource("CodeFont")).Source);
        Assert.Equal(16, (double)u.FindResource("FontSizeLead"));
        Assert.Equal((12d, 16d, 24d), ((double)u.FindResource("IconSizeSmall"), (double)u.FindResource("IconSize"), (double)u.FindResource("IconSizeLarge")));
    });
}
