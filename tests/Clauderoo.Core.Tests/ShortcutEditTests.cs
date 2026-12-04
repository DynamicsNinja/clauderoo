using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

/// <summary>Reading shortcuts back: the --launch parser, finding a shortcut's copies, and pinning one to the taskbar.</summary>
public class ShortcutCatalogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "clauderoo-cat-" + Guid.NewGuid().ToString("N"));
    private readonly ShortcutLocations _at;
    private readonly string _tray;

    public ShortcutCatalogTests()
    {
        _at = new ShortcutLocations(Path.Combine(_root, "desktop"), Path.Combine(_root, "taskbar"), Path.Combine(_root, "start"));
        Directory.CreateDirectory(_at.Desktop);
        Directory.CreateDirectory(_at.Taskbar);
        _tray = Path.Combine(_root, "clauderoow.exe");
        File.WriteAllText(_tray, "");
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    [Fact]
    public void TryParse_ReadsWhatArgumentsWrites()
    {
        var args = DesktopShortcut.Arguments(ShortcutKind.Terminal, "work", @"C:\a b", previous: "ask", terminal: "conhost", shell: "powershell");
        Assert.True(DesktopShortcut.TryParse(args, out var s));
        Assert.Equal(new ShortcutSpec(ShortcutKind.Terminal, "work", @"C:\a b", false, "ask", "conhost", "powershell"), s);
        Assert.True(DesktopShortcut.TryParse(DesktopShortcut.Arguments(ShortcutKind.VsCode, "w", @"C:\x", true, "last"), out s));
        Assert.Equal(new ShortcutSpec(ShortcutKind.VsCode, "w", @"C:\x", true, "last"), s);
        Assert.False(DesktopShortcut.TryParse(["--launch", "terminal", "w"], out _));
        Assert.False(DesktopShortcut.TryParse(["--other", "terminal", "w", @"C:\"], out _));
    }

    [Fact]
    public void SplitArguments_UndoesWindowsCommandLine()
    {
        List<string> args = ["--launch", "terminal", "my profile", @"C:\a b\c", "--previous", "last"];
        Assert.Equal(args, DesktopShortcut.SplitArguments(Launcher.WindowsCommandLine(args)));
        Assert.Empty(DesktopShortcut.SplitArguments(""));
    }

    [Fact]
    public void Write_GivenAppId_KeepsIt()
    {
        var lnk = Path.Combine(_at.Desktop, "a.lnk");
        DesktopShortcut.Write(lnk, ShortcutKind.Terminal, "w", _root, _tray, appId: "DynamicsNinja.Clauderoo.Launch.KEPT");
        Assert.Equal("DynamicsNinja.Clauderoo.Launch.KEPT", DesktopShortcut.Read(lnk).AppUserModelId);
    }

    [Fact]
    public void Scan_GroupsCopiesByIdentity_SkipsForeign()
    {
        var dir = Path.Combine(_root, "proj");
        Directory.CreateDirectory(dir);
        DesktopShortcut.Write(Path.Combine(_at.Desktop, "Terminal · w · proj.lnk"), ShortcutKind.Terminal, "w", dir, _tray,
            terminal: "wt", shell: "cmd");
        // The taskbar's copy of it, under the name it was pinned with.
        DesktopShortcut.Write(Path.Combine(_at.Taskbar, "Old name.lnk"), ShortcutKind.Terminal, "w", dir, _tray,
            terminal: "wt", shell: "cmd");
        DesktopShortcut.Write(Path.Combine(_at.Taskbar, "VS Code · w · proj.lnk"), ShortcutKind.VsCode, "w", dir, _tray, true, previous: "ask");
        // Not clauderoo's: another program, and a clauderoow shortcut without --launch.
        var other = Path.Combine(_root, "notepad.exe");
        File.WriteAllText(other, "");
        DesktopShortcut.Write(Path.Combine(_at.Desktop, "Notes.lnk"), ShortcutKind.Terminal, "w", dir, other);

        var all = ShortcutCatalog.Scan(_at);
        Assert.Equal(2, all.Count);
        var term = all.Single(e => e.Spec.Kind == ShortcutKind.Terminal);
        Assert.Equal("Terminal · w · proj", term.Name); // the desktop copy names it
        Assert.True(term.OnDesktop && term.Pinned);
        Assert.Equal(Path.Combine(_at.Taskbar, "Old name.lnk"), term.TaskbarPath);
        Assert.Equal("Terminal, desktop and taskbar", term.Summary);
        var code = all.Single(e => e.Spec.Kind == ShortcutKind.VsCode);
        Assert.False(code.OnDesktop);
        Assert.Equal("VS Code, taskbar", code.Summary);
        Assert.Equal(2, ShortcutCatalog.For(all, "W", dir + @"\").Count());
        Assert.Empty(ShortcutCatalog.For(all, "other", dir));
    }

    [Fact]
    public void Scan_MissingFolders_Empty() =>
        Assert.Empty(ShortcutCatalog.Scan(new ShortcutLocations(Path.Combine(_root, "no"), Path.Combine(_root, "nope"), "")));

    [Theory]
    [InlineData(0, 0)] // PinOutcome is internal: by value (Pinned, Declined, NotAllowed, Unsupported, Failed)
    [InlineData(1, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 3)]
    [InlineData(2, 4)]
    public async Task Pin_WritesStartEntryWithItsIdentity_AsksTheHelper_ThenRemovesIt(int code, int expected)
    {
        TaskbarPin.StartMenuSettle = TimeSpan.Zero;
        var spec = new ShortcutSpec(ShortcutKind.Terminal, "w", _root, false, "last", "wt", "cmd");
        string? sawAppId = null;
        IReadOnlyList<string>? sawArgs = null;
        var outcome = await TaskbarPin.PinAsync(_at, "Terminal · w · x", spec, null, "DynamicsNinja.Clauderoo.Launch.ABC", _tray,
            (exe, args) =>
            {
                Assert.Equal(_tray, exe);
                sawArgs = args;
                var info = DesktopShortcut.Read(args[1]);
                sawAppId = info.AppUserModelId;
                Assert.Contains("--terminal wt --shell cmd", info.Arguments);
                return Task.FromResult(code);
            });
        Assert.Equal((PinOutcome)expected, outcome);
        Assert.Equal("--pin", sawArgs![0]);
        Assert.Equal(Path.Combine(_at.StartMenu, "Terminal · w · x.lnk"), sawArgs[1]);
        Assert.Equal("DynamicsNinja.Clauderoo.Launch.ABC", sawAppId);
        Assert.False(Directory.Exists(_at.StartMenu)); // the Start entry, and its emptied folder, are gone again
    }

    [Fact]
    public void Describe_SaysWhatHappened()
    {
        Assert.Equal("Pinned X to the taskbar.", TaskbarPin.Describe(PinOutcome.Pinned, "X"));
        Assert.Contains("Right-click", TaskbarPin.Describe(PinOutcome.NotAllowed, "X"));
    }
}

/// <summary>The shortcut dialog's places (desktop, taskbar) and editing a shortcut.</summary>
[Collection(WpfCollection.Name)]
public class ShortcutDialogEditTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "clauderoo-sce-" + Guid.NewGuid().ToString("N"));
    private readonly string _desktop, _taskbar, _app, _tray;

    private static readonly IReadOnlyList<TerminalChoice.Option> Options = [new("wt", "cmd"), new("wt", "powershell")];

    public ShortcutDialogEditTests()
    {
        _desktop = Path.Combine(_root, "desktop");
        _taskbar = Path.Combine(_root, "taskbar");
        _app = Path.Combine(_root, "app");
        foreach (var d in new[] { _desktop, _taskbar, _app }) Directory.CreateDirectory(d);
        _tray = Path.Combine(_root, "clauderoow.exe");
        File.WriteAllText(_tray, "x");
    }

    public void Dispose() => Sta.RunWpf(() => { try { Directory.Delete(_root, true); } catch (IOException) { } });

    private ShortcutWindow Make(ShortcutEntry? editing = null, string? ico = null) =>
        new("work", _app, _desktop, (_, _) => true, () => _tray, () => { }, _ => null, _ => TasksResult.AlreadyThere, (_, _) => true,
            new ClauderooPaths(_root), (_, _, _) => ico ?? Path.Combine(_root, "made.ico"), Options, null, editing);

    // An existing shortcut: on the desktop and pinned, Windows PowerShell, the ocean rocket.
    private ShortcutEntry Existing(bool desktop = true, bool pinned = true)
    {
        const string appId = "DynamicsNinja.Clauderoo.Launch.EDITME";
        var spec = new ShortcutSpec(ShortcutKind.Terminal, "work", _app, false, "ask", "wt", "powershell");
        var icon = Path.Combine(_root, "rocket-ocean-powershell.ico");
        string? d = null, t = null;
        if (desktop)
        {
            d = Path.Combine(_desktop, "Mine.lnk");
            DesktopShortcut.Write(d, spec.Kind, spec.Profile, spec.Dir, _tray, false, icon, spec.Previous, spec.Terminal, spec.Shell, appId);
        }
        if (pinned)
        {
            t = Path.Combine(_taskbar, "Mine.lnk");
            DesktopShortcut.Write(t, spec.Kind, spec.Profile, spec.Dir, _tray, false, icon, spec.Previous, spec.Terminal, spec.Shell, appId);
        }
        return new ShortcutEntry(appId, spec, "Mine", icon, d, t);
    }

    [Fact]
    public void New_PinOff_ByDefault_AlwaysOnTheDesktop() => Sta.RunWpf(() =>
    {
        var dlg = Make();
        Assert.False(dlg.PinForTest);
        dlg.CreateForTest();
        Assert.False(dlg.PinRequested);
        Assert.Equal(Path.Combine(_desktop, "Terminal · work · app.lnk"), dlg.Saved!.DesktopPath);
        Assert.True(File.Exists(dlg.Saved.DesktopPath));
    });

    [Fact]
    public void New_Pin_AsksToPin_AndIsOnTheDesktop() => Sta.RunWpf(() =>
    {
        var dlg = Make();
        dlg.PinForTest = true;
        dlg.CreateForTest();
        Assert.True(dlg.PinRequested);
        Assert.True(File.Exists(dlg.Saved!.DesktopPath));
        Assert.StartsWith(DesktopShortcut.LaunchAppId + ".", dlg.Saved.AppId);
        Assert.Equal(dlg.Saved.AppId, DesktopShortcut.Read(dlg.Saved.DesktopPath!).AppUserModelId);
    });

    [Fact]
    public void Edit_LoadsEveryField() => Sta.RunWpf(() =>
    {
        var dlg = Make(Existing());
        Assert.Equal("Edit shortcut", dlg.TitleForTest);
        Assert.Equal("Mine", dlg.NameForTest);
        Assert.Equal(ShortcutKind.Terminal, dlg.KindForTest);
        Assert.Equal("ask", dlg.PreviousForTest);
        Assert.Equal(new TerminalChoice.Option("wt", "powershell"), dlg.TerminalForTest);
        Assert.Equal("rocket", dlg.PictureForTest);
        Assert.Equal("ocean", dlg.ColourForTest);
        Assert.True(dlg.PinForTest);
        Assert.False(dlg.PinEnabledForTest); // unpinning is the taskbar's
        dlg.FolderForTest = _root;
        Assert.Equal("Mine", dlg.NameForTest); // its name stays as it was
    });

    [Fact]
    public void Edit_Save_RewritesEveryCopy_KeepsIdentity_RenamesTheDesktopOne() => Sta.RunWpf(() =>
    {
        var e = Existing();
        var dlg = Make(e);
        dlg.NameForTest = "Renamed";
        dlg.TerminalForTest = new("wt", "cmd");
        dlg.CreateForTest();

        var desktop = Path.Combine(_desktop, "Renamed.lnk");
        Assert.False(File.Exists(e.DesktopPath));          // the old desktop copy went with the rename
        var d = DesktopShortcut.Read(desktop);
        var t = DesktopShortcut.Read(e.TaskbarPath!);      // the pinned copy: same file, new contents
        foreach (var info in new[] { d, t })
        {
            Assert.Equal(e.AppId, info.AppUserModelId);
            Assert.Contains("--terminal wt --shell cmd", info.Arguments);
        }
        Assert.True(dlg.PinnedNameKept);
        Assert.False(dlg.PinRequested);
        Assert.Equal(desktop, dlg.Saved!.DesktopPath);
        Assert.Equal(e.TaskbarPath, dlg.Saved.TaskbarPath);
    });

    [Fact]
    public void Edit_PinnedOnly_PutsTheDesktopCopyBack() => Sta.RunWpf(() =>
    {
        var e = Existing(desktop: false);
        var dlg = Make(e);
        dlg.CreateForTest();
        var desktop = Path.Combine(_desktop, "Mine.lnk");
        Assert.Equal(e.AppId, DesktopShortcut.Read(desktop).AppUserModelId);
        Assert.True(File.Exists(e.TaskbarPath));
        Assert.False(dlg.PinnedNameKept);
    });

    [Fact]
    public void Edit_NotPinned_TickingPin_AsksToPin() => Sta.RunWpf(() =>
    {
        var dlg = Make(Existing(pinned: false));
        Assert.True(dlg.PinEnabledForTest);
        Assert.False(dlg.PinForTest);
        dlg.PinForTest = true;
        dlg.CreateForTest();
        Assert.True(dlg.PinRequested);
        Assert.Equal("DynamicsNinja.Clauderoo.Launch.EDITME", dlg.Saved!.AppId);
    });
}

/// <summary>The Folders page: which folders have shortcuts, Edit, and pinning after the dialog.</summary>
[Collection(WpfCollection.Name)]
public class FoldersShortcutTests
{
    const string App = @"C:\src\app", Lib = @"C:\src\lib";

    private static (FoldersPage Page, TempHome Home, ProfileManager Pm) Make(IReadOnlyList<ShortcutEntry> shortcuts)
    {
        var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => DateTime.Now, new FakeSecretStore(), new FakeGcloud(), new FakeSecretStore())
        { HelperExe = @"C:\x\clauderoo.exe" };
        pm.Init();
        pm.Add("work");
        pm.Map("work", App);
        pm.Map("work", Lib);
        var services = new ShellServices(pm) { TryRunning = _ => [], DirExists = _ => true, RunCli = _ => (0, "") };
        var page = new FoldersPage(services, false) { ShowError = e => throw new Xunit.Sdk.XunitException(e), ScanShortcuts = () => shortcuts };
        page.Load("work");
        return (page, home, pm);
    }

    private static ShortcutEntry Entry(ShortcutKind kind, string dir, bool desktop = true, bool pinned = false) =>
        new("id-" + kind, new ShortcutSpec(kind, "work", dir), DesktopShortcut.DefaultName(kind, "work", dir), "x.ico",
            desktop ? @"C:\d\" + kind + ".lnk" : null, pinned ? @"C:\t\" + kind + ".lnk" : null);

    [Fact]
    public void Rows_SayWhichFoldersHaveShortcuts_EditFollows() => Sta.RunWpf(() =>
    {
        var (page, home, _) = Make([Entry(ShortcutKind.Terminal, App, pinned: true), Entry(ShortcutKind.VsCode, App)]);
        using var _h = home;
        var app = page.RowsForTest.Single(r => r.Dir == App);
        Assert.Equal("Terminal, desktop and taskbar · VS Code, desktop", app.Shortcuts);
        Assert.Equal("", page.RowsForTest.Single(r => r.Dir == Lib).Shortcuts);

        page.SelectForTest(page.RowsForTest.ToList().IndexOf(page.RowsForTest.Single(r => r.Dir == Lib)));
        Assert.False(page.EditShortcutButton.IsEnabled);
        page.SelectForTest(page.RowsForTest.ToList().IndexOf(app));
        Assert.True(page.EditShortcutButton.IsEnabled);
    });

    [Fact]
    public void Edit_OneShortcut_OpensTheDialogOnIt() => Sta.RunWpf(() =>
    {
        var entry = Entry(ShortcutKind.Terminal, App);
        var (page, home, _) = Make([entry]);
        using var _h = home;
        ShortcutEntry? asked = null;
        page.AskShortcut = (_, _, e) => { asked = e; return null; };
        page.SelectForTest(page.RowsForTest.ToList().FindIndex(r => r.Dir == App));
        page.EditShortcutForTest();
        Assert.Equal(entry, asked);
    });

    [Fact]
    public void AfterDialog_PinRequested_AsksWindows_AndSaysHowItWent() => Sta.RunWpf(() =>
    {
        var (page, home, _) = Make([]);
        using var _h = home;
        ShortcutEntry? pinned = null;
        page.PinShortcut = e => { pinned = e; return Task.FromResult(PinOutcome.Pinned); };
        var saved = Entry(ShortcutKind.Terminal, App);
        var task = page.AfterDialogAsync(new ShortcutDialogResult(saved, saved.DesktopPath, false, false, true, false), editing: false);
        WpfWindowTestUtil.PumpUntil(() => task.IsCompleted);
        Assert.Equal(saved, pinned);
        Assert.Equal($"Made {saved.Name}. Pinned {saved.Name} to the taskbar.", page.ResultText.Text);
    });

    [Fact]
    public void AfterDialog_EditOfRenamedPin_SaysTheTaskbarKeepsItsName() => Sta.RunWpf(() =>
    {
        var (page, home, _) = Make([]);
        using var _h = home;
        page.PinShortcut = _ => throw new Xunit.Sdk.XunitException("not asked");
        var saved = Entry(ShortcutKind.Terminal, App, pinned: true);
        var task = page.AfterDialogAsync(new ShortcutDialogResult(saved, saved.DesktopPath, false, false, false, true), editing: true);
        WpfWindowTestUtil.PumpUntil(() => task.IsCompleted);
        Assert.StartsWith($"Saved {saved.Name}. The taskbar keeps the name it was pinned with", page.ResultText.Text);
    });
}
