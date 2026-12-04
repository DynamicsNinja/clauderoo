using System.Drawing;
using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

/// <summary>A Terminal shortcut's own terminal and shell: what is offered, how it is stored and passed on, and its badge.</summary>
public class ShortcutTerminalTests
{
    private const string Exe = @"C:\Program Files\clauderoo\clauderoo.exe";

    private static ClauderooConfig Cfg(string terminal = "wt", string? shell = null) => new()
    {
        Terminal = terminal,
        Shell = shell,
        Profiles = new() { ["work"] = new ProfileEntry() },
    };

    // --- what is offered ---

    [Fact]
    public void Available_OnlyInstalled_WtFirst()
    {
        var options = TerminalChoice.Available(true, exe => exe == "powershell.exe");
        Assert.Equal(
            ["wt/cmd", "wt/powershell", "conhost/cmd", "conhost/powershell"],
            options.Select(o => $"{o.Terminal}/{o.Shell}"));
        Assert.Equal("Windows Terminal · Windows PowerShell", options[1].Label);
        Assert.Equal("Console window · Command Prompt", options[2].Label);
    }

    [Fact]
    public void Available_NoWt_OnlyConsole_CmdAlways()
    {
        var options = TerminalChoice.Available(false, _ => false);
        Assert.Equal([new TerminalChoice.Option("conhost", "cmd")], options);
    }

    [Fact]
    public void Preferred_ConfigWhenOffered_ElseSameShell_ElseFirst()
    {
        var options = TerminalChoice.Available(true, _ => true);
        Assert.Equal(new TerminalChoice.Option("conhost", "pwsh"), TerminalChoice.Preferred(Cfg("conhost", "pwsh"), options));
        var noWt = TerminalChoice.Available(false, _ => true);
        Assert.Equal(new TerminalChoice.Option("conhost", "powershell"), TerminalChoice.Preferred(Cfg("wt", "powershell"), noWt));
        var cmdOnly = TerminalChoice.Available(true, _ => false);
        Assert.Equal(new TerminalChoice.Option("wt", "cmd"), TerminalChoice.Preferred(Cfg("wt", "pwsh"), cmdOnly));
    }

    // --- stored in the shortcut ---

    [Fact]
    public void Arguments_Terminal_CarriesTerminalAndShell_BeforePrevious()
    {
        Assert.Equal(["--launch", "terminal", "work", @"C:\a", "--terminal", "wt", "--shell", "pwsh", "--previous", "last"],
            DesktopShortcut.Arguments(ShortcutKind.Terminal, "work", @"C:\a", previous: "last", terminal: "wt", shell: "pwsh"));
    }

    [Fact]
    public void Arguments_VsCode_IgnoresTerminal()
    {
        Assert.Equal(["--launch", "code", "work", @"C:\a"],
            DesktopShortcut.Arguments(ShortcutKind.VsCode, "work", @"C:\a", terminal: "wt", shell: "cmd"));
    }

    [Theory]
    [InlineData("wt", null)]
    [InlineData(null, "cmd")]
    [InlineData("xterm", "cmd")]
    [InlineData("wt", "bash")]
    public void Arguments_BadTerminal_Throws(string? terminal, string? shell) =>
        Assert.Throws<ArgumentException>(() =>
            DesktopShortcut.Arguments(ShortcutKind.Terminal, "work", @"C:\a", terminal: terminal, shell: shell));

    // --- taskbar identity: one per shortcut, so several can be pinned ---

    [Fact]
    public void AppId_DiffersPerShortcut_StableAndNotTheTray()
    {
        var a = DesktopShortcut.AppIdFor(ShortcutKind.Terminal, "personal", @"C:\src\a", "wt", "cmd");
        Assert.Equal(a, DesktopShortcut.AppIdFor(ShortcutKind.Terminal, "personal", @"c:\SRC\a\", "wt", "cmd")); // same folder
        Assert.NotEqual(a, DesktopShortcut.AppIdFor(ShortcutKind.Terminal, "work", @"C:\src\a", "wt", "cmd"));
        Assert.NotEqual(a, DesktopShortcut.AppIdFor(ShortcutKind.VsCode, "personal", @"C:\src\a"));
        Assert.NotEqual(a, DesktopShortcut.AppIdFor(ShortcutKind.Terminal, "personal", @"C:\src\a", "wt", "powershell"));
        Assert.NotEqual(DesktopShortcut.TrayAppId, a);
        Assert.True(a.Length <= 128 && !a.Contains(' '));
    }

    [Fact]
    public void AppIdForLaunch_MatchesWhatWriteGave()
    {
        var args = DesktopShortcut.Arguments(ShortcutKind.Terminal, "personal", @"C:\src\a", previous: "last", terminal: "wt", shell: "cmd");
        Assert.Equal(DesktopShortcut.AppIdFor(ShortcutKind.Terminal, "personal", @"C:\src\a", "wt", "cmd"),
            DesktopShortcut.AppIdForLaunch(args));
        var code = DesktopShortcut.Arguments(ShortcutKind.VsCode, "work", @"C:\b", true, "ask");
        Assert.Equal(DesktopShortcut.AppIdFor(ShortcutKind.VsCode, "work", @"C:\b"), DesktopShortcut.AppIdForLaunch(code));
        Assert.Equal(DesktopShortcut.LaunchAppId, DesktopShortcut.AppIdForLaunch(["--launch", "nope"]));
    }

    [Fact]
    public void Write_TwoShortcuts_TwoIdentities()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "clauderoo-aumid-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);
            var exe = Path.Combine(tmp, "clauderoow.exe");
            File.WriteAllText(exe, "");
            DesktopShortcut.Write(Path.Combine(tmp, "a.lnk"), ShortcutKind.Terminal, "personal", tmp, exe, terminal: "wt", shell: "cmd");
            DesktopShortcut.Write(Path.Combine(tmp, "b.lnk"), ShortcutKind.VsCode, "work", tmp, exe);
            Assert.NotEqual(DesktopShortcut.Read(Path.Combine(tmp, "a.lnk")).AppUserModelId,
                DesktopShortcut.Read(Path.Combine(tmp, "b.lnk")).AppUserModelId);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    // --- passed on when the shortcut runs ---

    [Fact]
    public void CliArgs_PassesTerminalAndShellToRun()
    {
        Assert.Equal(["run", "work", @"C:\a", "--tab", "--terminal", "conhost", "--shell", "powershell", "--previous", "ask"],
            ShortcutLaunch.CliArgs(["--launch", "terminal", "work", @"C:\a", "--terminal", "conhost", "--shell", "powershell", "--previous", "ask"]));
        // Older shortcuts have neither and follow the config.
        Assert.Equal(["run", "work", @"C:\a", "--tab"], ShortcutLaunch.CliArgs(["--launch", "terminal", "work", @"C:\a"]));
    }

    [Theory]
    [InlineData("--launch", "code", "work", @"C:\a", "--terminal", "wt", "--shell", "cmd")]
    [InlineData("--launch", "terminal", "work", @"C:\a", "--terminal", "wt")]
    [InlineData("--launch", "terminal", "work", @"C:\a", "--terminal", "nope", "--shell", "cmd")]
    [InlineData("--launch", "terminal", "work", @"C:\a", "--terminal", "wt", "--shell", "bash")]
    [InlineData("--launch", "terminal", "work", @"C:\a", "--previous", "last", "--terminal", "wt", "--shell", "cmd")]
    public void CliArgs_MalformedTerminal_IsBroken(params string[] args) => Assert.Null(ShortcutLaunch.CliArgs(args));

    [Fact]
    public void NewWindow_Overrides_BeatTheConfig()
    {
        using var home = new TempHome();
        var conhost = Launcher.NewWindow(Cfg("wt", "cmd"), home.Paths, "work", @"C:\p", [], true, Exe, terminal: "conhost");
        Assert.Equal("cmd.exe", conhost.FileName);
        var pwsh = Launcher.NewWindow(Cfg("conhost", "cmd"), home.Paths, "work", @"C:\p", [], true, Exe, onPath: _ => true,
            terminal: "wt", shell: "pwsh");
        Assert.Equal("wt.exe", pwsh.FileName);
        Assert.Contains("pwsh.exe", pwsh.Args);
        // No override: the config, as before.
        Assert.Equal("wt.exe", Launcher.NewWindow(Cfg("wt", "cmd"), home.Paths, "work", @"C:\p", [], true, Exe).FileName);
    }

    [Fact]
    public void TerminalFolderProblem_ByShell()
    {
        Assert.NotNull(Launcher.TerminalFolderProblem("cmd", @"C:\R&D"));
        Assert.Null(Launcher.TerminalFolderProblem("pwsh", @"C:\R&D"));
    }

    // --- the badge ---

    private static Bitmap Fake(string id, int size) => new(size, size);

    private static Bitmap Red(string badge, int px)
    {
        var b = new Bitmap(px, px);
        using var g = Graphics.FromImage(b);
        g.Clear(Color.Red);
        return b;
    }

    [Fact]
    public void FileName_Badge_RoundTrips()
    {
        Assert.Equal("code-ocean-pwsh.ico", ShortcutIcons.FileName("code", "ocean", "pwsh"));
        Assert.Equal("fluent-FolderOpen-ocean-vscode.ico", ShortcutIcons.FileName("fluent:FolderOpen", "ocean", "vscode"));
        Assert.True(ShortcutIcons.TryParseFileName("code-ocean-pwsh.ico", out var p, out var c, out var b));
        Assert.Equal(("code", "ocean", "pwsh"), (p, c, b));
        Assert.True(ShortcutIcons.TryParseFileName("rocket-ocean.ico", out p, out c, out b));
        Assert.Equal(("rocket", "ocean", (string?)null), (p, c, b));
        Assert.False(ShortcutIcons.TryParseFileName("rocket-pwsh.ico", out _, out _, out _));
    }

    [Fact]
    public void Render_Badge_InTheCorner_WithAGap()
    {
        using var bmp = ShortcutIcons.Render("code", "ocean", 256, Fake, "cmd", Red);
        var inBadge = bmp.GetPixel(256 * 49 / 64, 256 * 49 / 64);
        Assert.Equal(Color.Red.ToArgb(), inBadge.ToArgb());
        // The gap between the front square and the badge is cut out (front square spans to 46 on the 64 grid).
        Assert.True(bmp.GetPixel(256 * 33 / 64, 256 * 50 / 64).A < 10);
        // Outside the badge the front square is untouched.
        Assert.Equal(255, bmp.GetPixel(60, 225).A);
    }

    [Fact]
    public void Render_Badge_NoIcon_DrawsStandIn()
    {
        using var bmp = ShortcutIcons.Render("code", "ocean", 256, Fake, "vscode", (_, _) => null);
        var p = bmp.GetPixel(256 * 37 / 64, 256 * 37 / 64); // inside the badge, off its glyph
        Assert.Equal(Color.FromArgb(0x00, 0x7A, 0xCC).ToArgb(), Color.FromArgb(255, p.R, p.G, p.B).ToArgb());
    }

    [Fact]
    public void Render_UnknownBadge_Throws() =>
        Assert.Throws<ArgumentException>(() => ShortcutIcons.Render("code", "ocean", 32, Fake, "bash", Red));

    [Fact]
    public void EnsureIcon_Badge_SeparateFile()
    {
        using var h = new TempHome();
        var plain = ShortcutIcons.EnsureIcon(h.Paths, "code", "ocean", Fake);
        var badged = ShortcutIcons.EnsureIcon(h.Paths, "code", "ocean", Fake, "powershell", Red);
        Assert.Equal(Path.Combine(h.Paths.IconsDir, "code-ocean-powershell.ico"), badged);
        Assert.NotEqual(plain, badged);
        Assert.Equal([16, 24, 32, 48, 256], IcoFile.Read(File.ReadAllBytes(badged)).Select(f => f.Width));
    }

    [Fact]
    public void Badges_ForKind()
    {
        Assert.Equal("vscode", ShortcutBadges.For(ShortcutKind.VsCode, "cmd"));
        Assert.Equal("pwsh", ShortcutBadges.For(ShortcutKind.Terminal, "pwsh"));
        Assert.Equal(["cmd", "pwsh", "powershell", "vscode"], ShortcutBadges.All);
    }

    [Fact]
    public void Badges_CmdIcon_ComesFromTheExe()
    {
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "cmd.exe"), ShortcutBadges.ExePath("cmd"));
        using var icon = ShortcutBadges.Load("cmd", 32);
        Assert.NotNull(icon);
        Assert.Equal(new Size(32, 32), icon!.Size);
    }
}

/// <summary>The shortcut dialog's terminal choice.</summary>
[Collection(WpfCollection.Name)]
public class ShortcutDialogTerminalTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "clauderoo-sct-" + Guid.NewGuid().ToString("N"));
    private readonly string _desktop;
    private readonly string _app;
    private readonly string _tray;

    private static readonly IReadOnlyList<TerminalChoice.Option> Options =
        [new("wt", "cmd"), new("wt", "powershell"), new("conhost", "cmd"), new("conhost", "powershell")];

    public ShortcutDialogTerminalTests()
    {
        _desktop = Path.Combine(_root, "desktop");
        _app = Path.Combine(_root, "app");
        Directory.CreateDirectory(_desktop);
        Directory.CreateDirectory(_app);
        _tray = Path.Combine(_root, "clauderoow.exe");
        File.WriteAllText(_tray, "x");
    }

    public void Dispose() => Sta.RunWpf(() =>
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    });

    private ShortcutWindow Make(Func<string, string, string?, string>? ensureIcon = null,
        IReadOnlyList<TerminalChoice.Option>? terminals = null, TerminalChoice.Option? preferred = null,
        Func<string, string?>? terminalProblem = null) =>
        new("work", _app, _desktop, (_, _) => true, () => _tray, () => { }, terminalProblem ?? (_ => null),
            _ => TasksResult.AlreadyThere, (_, _) => true, new ClauderooPaths(_root), ensureIcon,
            terminals ?? Options, preferred);

    [Fact]
    public void TerminalRow_OnlyForTerminal_ListsOptions_PreferredSelected() => Sta.RunWpf(() =>
    {
        var dlg = Make(preferred: new("conhost", "powershell"));
        Assert.True(dlg.TerminalVisibleForTest);
        Assert.Equal(Options.Select(o => o.Label), dlg.TerminalLabelsForTest);
        Assert.Equal(new TerminalChoice.Option("conhost", "powershell"), dlg.TerminalForTest);
        dlg.KindForTest = ShortcutKind.VsCode;
        Assert.False(dlg.TerminalVisibleForTest);
    });

    [Fact]
    public void TerminalRow_HiddenWithoutOptions() => Sta.RunWpf(() =>
        Assert.False(Make(terminals: []).TerminalVisibleForTest));

    [Fact]
    public void Create_Terminal_WritesChoice_AndShellBadge() => Sta.RunWpf(() =>
    {
        var ico = Path.Combine(_root, "made.ico");
        File.WriteAllText(ico, "x");
        string? badge = "none";
        var dlg = Make(ensureIcon: (_, _, b) => { badge = b; return ico; });
        dlg.PictureForTest = "code";
        dlg.TerminalForTest = new("wt", "powershell");
        dlg.CreateForTest();

        Assert.Equal("powershell", badge);
        Assert.Contains("--terminal wt --shell powershell", DesktopShortcut.Read(dlg.CreatedPath!).Arguments);
    });

    [Fact]
    public void Create_VsCode_VsCodeBadge_NoTerminal() => Sta.RunWpf(() =>
    {
        var ico = Path.Combine(_root, "made.ico");
        File.WriteAllText(ico, "x");
        string? badge = null;
        var dlg = Make(ensureIcon: (_, _, b) => { badge = b; return ico; });
        dlg.PictureForTest = "code";
        dlg.KindForTest = ShortcutKind.VsCode;
        dlg.CreateForTest();

        Assert.Equal("vscode", badge);
        Assert.DoesNotContain("--terminal", DesktopShortcut.Read(dlg.CreatedPath!).Arguments);
    });

    [Fact]
    public void Create_ChosenShell_IsWhatTheFolderIsCheckedFor() => Sta.RunWpf(() =>
    {
        var odd = Path.Combine(_root, "R&D");
        Directory.CreateDirectory(odd);
        var configAsked = false;
        var dlg = Make(terminalProblem: _ => { configAsked = true; return null; });
        dlg.FolderForTest = odd;
        dlg.TerminalForTest = new("wt", "cmd");
        dlg.CreateForTest();
        Assert.Null(dlg.CreatedPath); // cmd can't start in R&D
        Assert.StartsWith("Command Prompt can't start", dlg.ErrorForTest);
        Assert.False(configAsked);

        dlg.TerminalForTest = new("wt", "powershell");
        dlg.CreateForTest();
        Assert.NotNull(dlg.CreatedPath);
    });
}
