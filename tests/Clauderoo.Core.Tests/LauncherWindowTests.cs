using System.Windows;
using System.Windows.Input;
using Clauderoo.Tray;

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

    private static void Press(LauncherWindow f, Key key)
    {
        var source = PresentationSource.FromVisual(f)!;
        f.RaiseEvent(new System.Windows.Input.KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });
        Sta.DoEvents();
    }
}
