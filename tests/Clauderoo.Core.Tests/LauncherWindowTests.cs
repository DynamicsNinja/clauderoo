using System.Windows;
using System.Windows.Input;
using Clauderoo.Tray;
using ContentControl = System.Windows.Controls.ContentControl;
using Label = System.Windows.Controls.Label;
using ListBoxItem = System.Windows.Controls.ListBoxItem;
using Point = System.Windows.Point;

namespace Clauderoo.Core.Tests;

// The folder launcher window: lists mapped folders by profile and starts them through the hidden CLI.
// (Ported from LauncherFormTests; the window is WPF now, so the bodies run on the shared WPF thread.)
[Collection(WpfCollection.Name)]
public class LauncherWindowTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private const string Billing = @"C:\src\company\billing";
    private const string Api = @"C:\src\company\api";
    private const string Blog = @"C:\home\blog";

    private readonly TempHome _home = new();
    private readonly List<IReadOnlyList<string>> _calls = [];
    private readonly List<string> _errors = [];
    private readonly List<ManualResetEventSlim> _gates = [];
    private readonly List<LauncherWindow> _windows = [];

    public void Dispose()
    {
        foreach (var g in _gates) g.Set(); // let blocked fake checks finish
        Sta.RunWpf(() => { foreach (var w in _windows) if (!w.IsClosed) w.Close(); });
        _home.Dispose();
    }

    private static ClauderooConfig Cfg()
    {
        var c = new ClauderooConfig();
        c.Profiles["work"] = new ProfileEntry();
        c.Profiles["personal"] = new ProfileEntry();
        c.Folders[Billing] = "work";
        c.Folders[Api] = "work";
        c.Folders[Blog] = "personal";
        return c;
    }

    // Call on the WPF thread: awaits in the window come back on it, through the dispatcher the test pumps below.
    private LauncherWindow Make(ClauderooConfig? cfg = null, (int, string)? result = null, Func<string, bool>? exists = null,
        TimeSpan? timeout = null, Func<IReadOnlyList<string>, (int, string)>? cli = null)
    {
        var w = new LauncherWindow(cfg ?? Cfg(), _home.Paths, new Dictionary<string, UsageReading>(),
            cli ?? (args => { lock (_calls) _calls.Add(args); return result ?? (0, ""); }), () => Now, exists ?? (_ => true),
            (_, text) => _errors.Add(text), timeout);
        _windows.Add(w);
        return w;
    }

    /// <summary>Shows <paramref name="w"/> as the tray does, but off screen and without taking the focus.</summary>
    private static void ShowOffScreen(LauncherWindow w)
    {
        w.ShowActivated = false;
        w.ShowInTaskbar = false;
        w.Left = -20000;
        w.Top = -20000;
        WpfHost.ShowModeless(w, Backdrop.None);
        Sta.DoEvents();
    }

    private ManualResetEventSlim Gate()
    {
        var g = new ManualResetEventSlim(false);
        _gates.Add(g);
        return g;
    }

    private static void PumpUntil(Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(20);
        while (!done() && DateTime.UtcNow < until)
        {
            Sta.DoEvents();
            Thread.Sleep(5);
        }
        Assert.True(done(), "timed out");
    }

    private static void Enter(LauncherWindow f, bool ctrl)
    {
        var t = f.EnterForTest(ctrl);
        PumpUntil(() => t.IsCompleted);
        t.GetAwaiter().GetResult();
    }

    [Fact]
    public void Opens_WithRememberedFilterAndPrevious() => Sta.RunWpf(() =>
    {
        new LauncherState { Filter = "work", Previous = "ask" }.Save(_home.Paths);
        var f = Make();
        Assert.Equal("work", f.FilterForTest);
        Assert.Equal("ask", f.PreviousForTest);
        Assert.Equal(["All profiles | 3 folders", "work | Claude login", "personal | Claude login"], f.ProfilesForTest);
        Assert.Equal([$"api | {Api} · work | ", $"billing | {Billing} · work | "], f.RowsForTest);
    });

    [Fact]
    public void Search_FiltersRows() => Sta.RunWpf(() =>
    {
        var f = Make();
        Assert.Null(f.FilterForTest);
        Assert.Equal(3, f.RowsForTest.Count);
        f.SearchForTest = "BILL";
        Assert.Equal([$"billing | {Billing} · work | "], f.RowsForTest);
        f.SearchForTest = "perso";
        Assert.Equal([$"blog | {Blog} · personal | "], f.RowsForTest);
    });

    [Fact]
    public void Enter_LaunchesTerminal() => Sta.RunWpf(() =>
    {
        var f = Make();
        f.SearchForTest = "billing";
        f.SelectRowForTest(0);
        Enter(f, ctrl: false);
        Assert.Equal($"run work {Billing} --tab --previous last", f.LastCliForTest);
        Assert.Equal(["run", "work", Billing, "--tab", "--previous", "last"], _calls.Single());
    });

    [Fact]
    public void CtrlEnter_LaunchesVsCode() => Sta.RunWpf(() =>
    {
        var f = Make();
        f.SearchForTest = "billing";
        f.PreviousForTest = "new";
        f.SelectRowForTest(0);
        Enter(f, ctrl: true);
        Assert.Equal($"code work {Billing} --claude --previous new", f.LastCliForTest);
    });

    [Fact]
    public void Success_RecordsLastUsed_SavesStateOnClose() => Sta.RunWpf(() =>
    {
        var f = Make();
        ShowOffScreen(f); // as when shown: closing then goes through Closing, which saves
        f.FilterForTest = "personal";
        f.PreviousForTest = "ask";
        f.SelectRowForTest(0);
        Enter(f, ctrl: false);
        Assert.True(f.IsClosed); // closed after the launch
        var s = LauncherState.Load(_home.Paths);
        Assert.Equal(Now, s.LastUsed[LauncherModel.Key(Blog)]);
        Assert.Equal("personal", s.Filter);
        Assert.Equal("ask", s.Previous);
        Assert.NotNull(s.Width); // the size is kept too
        Assert.NotNull(s.Height);
        Assert.Empty(_errors);
    });

    [Fact]
    public void Failure_DoesNotRecordLastUsed() => Sta.RunWpf(() =>
    {
        var f = Make(result: (1, "Unknown profile 'work'.\n"));
        f.SelectRowForTest(0);
        Enter(f, ctrl: false);
        Assert.Single(_calls);
        Assert.Equal(["Unknown profile 'work'."], _errors);
        Assert.Empty(LauncherState.Load(_home.Paths).LastUsed);
        Assert.False(f.IsClosed); // stays open after a failure
        Assert.False(f.BusyForTest);
        Assert.True(f.ControlsEnabledForTest);
    });

    [Fact]
    public void FolderDeletedAfterTheFlyoutChecked_ShowsAsMissing_TheLauncherAsksTheDisk() => Sta.RunWpf(() =>
    {
        // The tray gives the launcher Directory.Exists, not the flyout's cached answers: those still say "present"
        // for a folder deleted since the flyout last looked.
        var dir = Path.Combine(_home.Dir, "gone");
        Directory.CreateDirectory(dir);
        var flyout = new FolderChecks(Directory.Exists);
        var primed = flyout.Prime([dir]);
        PumpUntil(() => primed.IsCompleted);
        Directory.Delete(dir);
        Assert.True(flyout.Exists(dir)); // stale

        var cfg = Cfg();
        cfg.Folders[dir] = "work";
        var f = Make(cfg, exists: Directory.Exists);
        PumpUntil(() => f.ChecksDoneForTest);
        f.SearchForTest = "gone";
        Assert.Equal([$"gone | {dir} · work | (missing)"], f.RowsForTest);
        f.SelectRowForTest(0);
        Enter(f, ctrl: false);
        Assert.Empty(_calls);
        Assert.Equal("This folder no longer exists.", f.StatusForTest);
    });

    [Fact]
    public void MissingRow_ShowsTheMissingTag_InPlaceOfLastUsed() => Sta.RunWpf(() =>
    {
        // A-19: the shared Missing tag (glyph and word in Warn), the same as on the Folders page.
        var f = Make(exists: d => d != Billing);
        ShowOffScreen(f);
        PumpUntil(() => f.ChecksDoneForTest);
        Sta.DoEvents();
        var tags = Descendants<ContentControl>(f.Folders).Where(c => c.Style == f.FindResource("RowMissingTag")).ToList();
        Assert.Equal(1, tags.Count(t => t.IsVisible));
        var row = (ListBoxItem)f.Folders.ItemContainerGenerator.ContainerFromIndex(
            f.RowsForTest.ToList().FindIndex(r => r.StartsWith("billing")));
        Assert.Contains(Descendants<ContentControl>(row), t => t.IsVisible && t.Style == f.FindResource("RowMissingTag"));
        f.Close();
    });

    [Fact]
    public void SearchField_HasInnerPadding_AndTheFooterStartsOnItsEdge() => Sta.RunWpf(() =>
    {
        // A-01 (reported): the caret and the placeholder sit inside the box, after the icon, not on its edge;
        // A-20: "Previous" starts on the same x as the search box.
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            var f = Make();
            ShowOffScreen(f);
            f.UpdateLayout();
            var search = f.Search;
            var host = (FrameworkElement)search.Template.FindName("PART_ContentHost", search);
            var placeholder = (FrameworkElement)search.Template.FindName("Placeholder", search);
            var hostX = host.TranslatePoint(new Point(0, 0), search).X;
            var placeholderX = placeholder.TranslatePoint(new Point(0, 0), search).X;
            Assert.True(hostX >= 30, $"the text starts {hostX} px in: after the icon, with room");
            Assert.Equal(hostX + 2, placeholderX, 0.5); // where the caret starts (the text view's 2 px inset)
            Assert.True(search.ActualHeight >= 32);
            var previous = Descendants<Label>(f).Single(l => l.Content as string == "_Previous");
            Assert.Equal(search.TranslatePoint(new Point(0, 0), f).X, previous.TranslatePoint(new Point(0, 0), f).X, 0.5);
            Assert.Equal(12.0, previous.FontSize);
            f.Close();
        }
        ThemeService.Apply(AppTheme.Light);
    });

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    [Fact]
    public void MissingRow_DoesNotLaunch() => Sta.RunWpf(() =>
    {
        var f = Make(exists: d => d != Billing);
        PumpUntil(() => f.ChecksDoneForTest);
        f.SearchForTest = "billing";
        Assert.Equal([$"billing | {Billing} · work | (missing)"], f.RowsForTest);
        f.SelectRowForTest(0);
        Enter(f, ctrl: false);
        Assert.Empty(_calls);
        Assert.Null(f.LastCliForTest);
        Assert.Equal("This folder no longer exists.", f.StatusForTest);
    });

    [Fact]
    public void EmptyState_ShowsHint() => Sta.RunWpf(() =>
    {
        var c = new ClauderooConfig();
        c.Profiles["work"] = new ProfileEntry();
        var f = Make(c);
        Assert.Empty(f.RowsForTest);
        Assert.Equal(["All profiles | 0 folders"], f.ProfilesForTest);
        Assert.Equal("No mapped folders yet. Map one on a profile's Folders tab, or with 'cr map <profile> <dir>'.", f.HintForTest);
        Enter(f, ctrl: false);
        Assert.Empty(_calls);
    });

    // ---------- final fixes ----------

    [Fact]
    public void Opens_AtOnce_WhileFolderChecksBlock_ThenMarksMissing() => Sta.RunWpf(() =>
    {
        var gate = Gate();
        var asked = 0;
        // A dead share: every check blocks until released; Billing then turns out to be gone.
        var f = Make(exists: d => { Interlocked.Increment(ref asked); gate.Wait(); return d != Billing; },
            timeout: TimeSpan.FromSeconds(30));
        Assert.Equal(3, f.RowsForTest.Count); // all shown, as present, before any check answered
        Assert.DoesNotContain(f.RowsForTest, r => r.EndsWith("(missing)"));
        Assert.False(f.ChecksDoneForTest);
        PumpUntil(() => Volatile.Read(ref asked) == 3); // off the UI thread, all at once
        gate.Set();
        PumpUntil(() => f.ChecksDoneForTest);
        Assert.Equal([$"blog | {Blog} · personal | ", $"api | {Api} · work | ", $"billing | {Billing} · work | (missing)"], f.RowsForTest);
    });

    [Fact]
    public void FolderCheck_TimesOut_CountsAsPresent() => Sta.RunWpf(() =>
    {
        var gate = Gate();
        var f = Make(exists: _ => { gate.Wait(); return false; }, timeout: TimeSpan.FromMilliseconds(50));
        PumpUntil(() => f.ChecksDoneForTest);
        Assert.DoesNotContain(f.RowsForTest, r => r.EndsWith("(missing)"));
        f.SearchForTest = "billing";
        f.SelectRowForTest(0);
        Enter(f, ctrl: false); // no second wait: the timed-out check counted
        Assert.Equal(["run", "work", Billing, "--tab", "--previous", "last"], _calls.Single());
    });

    [Fact]
    public void Enter_BeforeItsCheckAnswered_ChecksThatFolderFirst() => Sta.RunWpf(() =>
    {
        var gate = Gate();
        var f = Make(exists: d => { if (d == Billing) gate.Wait(); return d != Billing; }, timeout: TimeSpan.FromSeconds(30));
        f.SearchForTest = "billing";
        f.SelectRowForTest(0);
        Assert.Equal([$"billing | {Billing} · work | "], f.RowsForTest); // not known yet
        var t = f.EnterForTest(ctrl: false);
        Assert.True(f.BusyForTest);
        Assert.False(t.IsCompleted); // waiting on that folder's check
        gate.Set();
        PumpUntil(() => t.IsCompleted);
        Assert.Empty(_calls);
        Assert.Equal("This folder no longer exists.", f.StatusForTest);
        Assert.Equal([$"billing | {Billing} · work | (missing)"], f.RowsForTest);
    });

    [Fact]
    public void Enter_BeforeItsCheckAnswered_LaunchesWhenItExists() => Sta.RunWpf(() =>
    {
        var gate = Gate();
        var f = Make(exists: _ => { gate.Wait(); return true; }, timeout: TimeSpan.FromSeconds(30));
        f.SearchForTest = "api";
        f.SelectRowForTest(0);
        var t = f.EnterForTest(ctrl: false);
        Assert.Empty(_calls);
        gate.Set();
        PumpUntil(() => t.IsCompleted);
        Assert.Equal(["run", "work", Api, "--tab", "--previous", "last"], _calls.Single());
    });

    [Fact]
    public void Launch_RunsOffTheUiThread_AndKeepsTheWindowBusy() => Sta.RunWpf(() =>
    {
        var gate = Gate();
        var ui = Environment.CurrentManagedThreadId;
        var cliThread = 0;
        var f = Make(cli: args =>
        {
            cliThread = Environment.CurrentManagedThreadId;
            gate.Wait();
            lock (_calls) _calls.Add(args);
            return (0, "");
        });
        ShowOffScreen(f);
        PumpUntil(() => f.ChecksDoneForTest);
        f.SelectRowForTest(0);
        var t = f.EnterForTest(ctrl: false);
        PumpUntil(() => Volatile.Read(ref cliThread) != 0);
        Assert.NotEqual(ui, cliThread);
        Assert.True(f.BusyForTest);
        Assert.False(f.ControlsEnabledForTest); // buttons and lists disabled while it runs
        var second = f.EnterForTest(ctrl: true); // a second Enter does nothing
        Assert.True(second.IsCompleted);
        gate.Set();
        PumpUntil(() => t.IsCompleted);
        Assert.Single(_calls);
        Assert.True(f.IsClosed); // still closes on success
    });

    [Fact]
    public void ListItems_CarryTheFullTextForScreenReaders() => Sta.RunWpf(() =>
    {
        var s = new LauncherState();
        s.MarkUsed(Api, Now.AddMinutes(-5));
        s.Save(_home.Paths);
        var f = Make();
        Assert.Equal(["All profiles, 3 folders", "work, Claude login", "personal, Claude login"], f.ProfileItemsForTest);
        Assert.Equal([$"api, {Api} · work, 5 minutes ago", $"blog, {Blog} · personal", $"billing, {Billing} · work"], f.RowItemsForTest);
    });

    // The WinForms test checked the metrics were re-derived from logical units after a DPI change; WPF sizes in DIPs and
    // rescales itself, so what is left to check is that the declared sizes are the design's.
    [Fact]
    public void Metrics_AreTheDesignsLogicalUnits() => Sta.RunWpf(() =>
    {
        var f = Make();
        Assert.Equal(LauncherWindow.ExpectedMetricsForTest, f.MetricsForTest);
        Assert.Equal((190.0, 176.0, 24.0, 480.0, 300.0), f.MetricsForTest);
    });

    // ---------- new in WPF ----------

    [Fact]
    public void Controls_HaveAccessibleNames_AndTerminalIsTheDefaultButton() => Sta.RunWpf(() =>
    {
        var f = Make();
        Assert.Equal(("Search folders", "Profiles", "Folders", "Previous conversation"), f.AccessibleNamesForTest);
        Assert.True(f.IsDefaultTerminalForTest);
    });

    [Fact]
    public void KeyChips_UseTheEnterSymbol() => Sta.RunWpf(() =>
    {
        // The ↵ character sat above the baseline; the Fluent Enter symbol (the shared EnterKey style) doesn't.
        var f = Make();
        foreach (var (name, before) in new[] { ("Terminal", ""), ("Code", "Ctrl+") })
        {
            var chip = ((System.Windows.Controls.Button)f.FindName(name)).Content as System.Windows.Controls.StackPanel;
            var border = Assert.IsType<System.Windows.Controls.Border>(chip!.Children[1]);
            var glyph = DialogChromeTests.Find<DecorativeSymbol>(border).Single();
            Assert.Same(f.FindResource("EnterKey"), glyph.Style);
            Assert.Equal(Wpf.Ui.Controls.SymbolRegular.ArrowEnterLeft24, glyph.Symbol);
            Assert.Equal(before, string.Concat(DialogChromeTests.Find<System.Windows.Controls.TextBlock>(border)
                .Where(t => !DialogChromeTests.InSymbol(t))
                .Select(t => t.Text)));
        }
    });

    [Fact]
    public void Escape_Closes_Unless_ALaunchIsRunning() => Sta.RunWpf(() =>
    {
        var gate = Gate();
        var f = Make(cli: args => { gate.Wait(); lock (_calls) _calls.Add(args); return (0, ""); });
        ShowOffScreen(f);
        PumpUntil(() => f.ChecksDoneForTest);
        f.SelectRowForTest(0);
        var t = f.EnterForTest(ctrl: false);
        Press(f, Key.Escape);
        Assert.False(f.IsClosed); // the launch finishes first
        gate.Set();
        PumpUntil(() => t.IsCompleted);
        Assert.True(f.IsClosed);

        var g = Make();
        ShowOffScreen(g);
        Press(g, Key.Escape);
        Assert.True(g.IsClosed);
    });

    [Fact]
    public void EnterKey_Launches_AndMovingThroughFoldersSelectsNext() => Sta.RunWpf(() =>
    {
        var f = Make();
        ShowOffScreen(f);
        PumpUntil(() => f.ChecksDoneForTest);
        f.MoveFolderForTest(1);
        Assert.Equal(1, f.Folders.SelectedIndex);
        f.MoveFolderForTest(-1);
        Assert.Equal(0, f.Folders.SelectedIndex);
        Press(f, Key.Enter);
        PumpUntil(() => f.IsClosed);
        Assert.Equal(["run", "personal", Blog, "--tab", "--previous", "last"], _calls.Single()); // the first row
    });

    [Theory]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void Launcher_BothThemes_Render(AppTheme theme) => Sta.RunWpf(() =>
    {
        var before = ThemeService.Setting;
        try
        {
            ThemeService.Apply(theme);
            var f = Make();
            ShowOffScreen(f);
            Assert.True(f.ActualWidth > 0 && f.ActualHeight > 0);
            Assert.Equal(3, f.Profiles.Items.Count);
            Assert.Equal(3, f.Folders.Items.Count);
            Assert.NotNull(f.Folders.ItemContainerGenerator.ContainerFromIndex(0));
            Assert.NotNull(f.Profiles.ItemContainerGenerator.ContainerFromIndex(0));
            Assert.Equal(Visibility.Visible, f.Folders.Visibility);
        }
        finally { ThemeService.Apply(before); }
    });

    // Raised on `target` (the focused element in real use; the window by default), so it tunnels down through the window.
    private static void Press(LauncherWindow f, Key key, UIElement? target = null)
    {
        var source = PresentationSource.FromVisual(f)!;
        (target ?? f).RaiseEvent(new System.Windows.Input.KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });
        Sta.DoEvents();
    }

    private ClauderooConfig ManyFolders(int n)
    {
        var c = new ClauderooConfig();
        c.Profiles["work"] = new ProfileEntry();
        for (var i = 0; i < n; i++) c.Folders[$@"C:\src\p{i:00}"] = "work";
        return c;
    }

    [Fact]
    public void SearchKeys_DownUpPageDown_MoveThroughFolders() => Sta.RunWpf(() =>
    {
        var f = Make(ManyFolders(40));
        ShowOffScreen(f);
        Assert.IsAssignableFrom<System.Windows.Controls.TextBox>(f.Search); // the focus check relies on it
        Press(f, Key.Down, f.Search);
        Assert.Equal(1, f.Folders.SelectedIndex);
        Press(f, Key.Down, f.Search);
        Press(f, Key.Up, f.Search);
        Assert.Equal(1, f.Folders.SelectedIndex);
        var row = ((FrameworkElement)f.Folders.ItemContainerGenerator.ContainerFromIndex(0)).ActualHeight;
        Assert.True(row > 0);
        var page = Math.Max(1, (int)(f.Folders.ActualHeight / row) - 1);
        Assert.True(page > 1);
        Press(f, Key.PageDown, f.Search);
        Assert.Equal(1 + page, f.Folders.SelectedIndex);
        Press(f, Key.PageUp, f.Search);
        Assert.Equal(1, f.Folders.SelectedIndex);
        // Not from the search box (a list has the keys itself): the window leaves them alone.
        Press(f, Key.Down, f.Folders);
        Assert.Equal(1, f.Folders.SelectedIndex);
    });

    [Fact]
    public void CtrlEnter_ThroughTheKeyPath_LaunchesVsCode() => Sta.RunWpf(() =>
    {
        var f = Make();
        ShowOffScreen(f);
        PumpUntil(() => f.ChecksDoneForTest);
        f.ModifiersSource = () => ModifierKeys.Control;
        Press(f, Key.Enter, f.Search);
        PumpUntil(() => f.IsClosed);
        Assert.Equal("code", _calls.Single()[0]);
    });

    [Fact]
    public void RealisedContainers_CarryTheSpokenName() => Sta.RunWpf(() =>
    {
        var f = Make();
        ShowOffScreen(f);
        var row = (FrameworkElement)f.Folders.ItemContainerGenerator.ContainerFromIndex(0);
        Assert.Equal(f.RowItemsForTest[0], System.Windows.Automation.AutomationProperties.GetName(row));
        var profile = (FrameworkElement)f.Profiles.ItemContainerGenerator.ContainerFromIndex(1);
        Assert.Equal(f.ProfileItemsForTest[1], System.Windows.Automation.AutomationProperties.GetName(profile));
    });

    [Theory]
    [InlineData(96u, 0, 0, 1920, 1080, 600, 400, 660, 340)]
    [InlineData(144u, 0, 0, 1920, 1080, 720, 440, 420, 210)]      // 720 DIP = 1080 px at 150%
    [InlineData(192u, -2560, 40, 2560, 1400, 720, 440, -2560 + 560, 40 + 260)] // a monitor left of the primary, 200%
    [InlineData(96u, 0, 0, 400, 300, 720, 440, 0, 0)]             // bigger than the area: its corner
    public void CenterIn_UsesTheTargetMonitorsDpi(uint dpi, int ax, int ay, int aw, int ah, double w, double h, int x, int y)
    {
        Assert.Equal((x, y), LauncherWindow.CenterIn(new System.Drawing.Rectangle(ax, ay, aw, ah), w, h, dpi));
    }

    [Fact]
    public void Placement_UsesTheInjectedMonitor() => Sta.RunWpf(() =>
    {
        var old = LauncherWindow.MonitorUnderCursor;
        try
        {
            var area = new System.Drawing.Rectangle(-30000, 100, 1920, 1080);
            LauncherWindow.MonitorUnderCursor = () => (area, 96u);
            var f = Make();
            f.CenterUnderCursorForTest();
            var handle = new System.Windows.Interop.WindowInteropHelper(f).Handle;
            Assert.NotEqual(IntPtr.Zero, handle);
            GetWindowRect(handle, out var r);
            var expected = LauncherWindow.CenterIn(area, f.Width, f.Height, 96);
            Assert.Equal(expected, (r.Left, r.Top));
        }
        finally { LauncherWindow.MonitorUnderCursor = old; }
    });

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

    [Fact]
    public void ProfileColors_DifferByName_AndAreStable() => Sta.RunWpf(() =>
    {
        var a = Assert.IsType<System.Windows.Media.SolidColorBrush>(ProfileColors.Brush("work"));
        var b = Assert.IsType<System.Windows.Media.SolidColorBrush>(ProfileColors.Brush("personal"));
        Assert.NotEqual(a.Color, b.Color);
        Assert.Same(a, ProfileColors.Brush("work"));
        Assert.Equal(a.Color, ((System.Windows.Media.SolidColorBrush)ProfileColors.Brush(new string("work".ToCharArray()))).Color);
        Assert.True(a.IsFrozen);
        Assert.Equal(a.Color,
            (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(WtFragment.TabColor("work")));
    });

    [Fact]
    public void ProfileColors_HighContrast_UsesTheSystemHighlight() => Sta.RunWpf(() =>
    {
        var old = ThemeService.HighContrast;
        try
        {
            ThemeService.HighContrast = () => true;
            Assert.Same(System.Windows.SystemColors.HighlightBrush, ProfileColors.Brush("work"));
        }
        finally { ThemeService.HighContrast = old; }
    });

    [Fact]
    public void LauncherAvatars_TakeTheirProfilesColour() => Sta.RunWpf(() =>
    {
        var f = Make();
        ShowOffScreen(f);
        System.Windows.Media.Color Avatar(System.Windows.Controls.ListBox list, int index)
        {
            var item = (FrameworkElement)list.ItemContainerGenerator.ContainerFromIndex(index);
            var avatar = Descendants(item).OfType<System.Windows.Controls.ContentControl>().First(c => c.Visibility == Visibility.Visible);
            return ((System.Windows.Media.SolidColorBrush)avatar.Background).Color;
        }
        Assert.Equal(((System.Windows.Media.SolidColorBrush)ProfileColors.Brush("work")).Color, Avatar(f.Profiles, 1));
        Assert.Equal(((System.Windows.Media.SolidColorBrush)ProfileColors.Brush("personal")).Color, Avatar(f.Profiles, 2));
        // Folder rows use the folder's profile: the first row is blog (personal).
        Assert.Equal(((System.Windows.Media.SolidColorBrush)ProfileColors.Brush("personal")).Color, Avatar(f.Folders, 0));
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject d)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(d, i);
            yield return c;
            foreach (var x in Descendants(c)) yield return x;
        }
    }
}
