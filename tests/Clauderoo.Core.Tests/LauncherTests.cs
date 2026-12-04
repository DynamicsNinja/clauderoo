namespace Clauderoo.Core.Tests;

public class LauncherTests
{
    private const string Exe = @"C:\Program Files\clauderoo\clauderoo.exe";

    private static ClauderooConfig Cfg() => new()
    {
        Profiles = new()
        {
            ["personal"] = new ProfileEntry { Home = true },
            ["work"] = new ProfileEntry(),
        },
    };

    [Fact]
    public void Wt_Work_BuildsNewTab()
    {
        using var home = new TempHome();
        var workDir = home.Paths.ProfileDir("work");
        var dir = @"C:\proj";
        var s = Launcher.NewWindow(Cfg(), home.Paths, "work", dir, [], wtAvailable: true, clauderooExe: Exe);
        Assert.Equal("wt.exe", s.FileName);
        Assert.Equal(new[] { "-w", "0", "new-tab", "--title", "Claude · work", "-d", dir, "cmd", "/k",
            $"set CLAUDE_CONFIG_DIR={workDir}&& set CLAUDEROO_PROFILE=&& set CLAUDEROO_ISOLATED=&& \"{Exe}\" run work" }, s.Args);
        Assert.Equal(workDir, s.ConfigDirEnv);
        Assert.Equal(dir, s.WorkingDir);
    }

    [Fact]
    public void InPlace_SetsClauderooProfile()
    {
        using var home = new TempHome();
        var s = Launcher.InPlace(Cfg(), home.Paths, "work", @"C:\proj", [], claudePath: @"C:\bin\claude.cmd");
        Assert.Equal("work", s.ExtraEnv!["CLAUDEROO_PROFILE"]);
    }

    [Fact]
    public void Wt_Home_ClearsVar()
    {
        using var home = new TempHome();
        var s = Launcher.NewWindow(Cfg(), home.Paths, "personal", @"C:\proj", [], true, Exe);
        Assert.StartsWith("set CLAUDE_CONFIG_DIR=&& set CLAUDEROO_PROFILE=&& set CLAUDEROO_ISOLATED=&& \"" + Exe + "\" run personal", s.Args[^1]);
        Assert.Null(s.ConfigDirEnv);
    }

    [Fact]
    public void Wt_PathWithSpaces_PassedAsSingleArgs()
    {
        using var home = new TempHome();
        var s = Launcher.NewWindow(Cfg(), home.Paths, "work", @"C:\My Projects", [], true, Exe);
        Assert.Single(s.Args, a => a == @"C:\My Projects");
    }

    [Fact]
    public void Wt_ClaudeArgs_Appended()
    {
        using var home = new TempHome();
        var s = Launcher.NewWindow(Cfg(), home.Paths, "work", @"C:\p", ["--model", "opus"], true, Exe);
        Assert.EndsWith("run work -- --model opus", s.Args[^1]);
    }

    [Fact]
    public void Wt_ClaudeArgWithSpaces_Quoted()
    {
        using var home = new TempHome();
        var s = Launcher.NewWindow(Cfg(), home.Paths, "work", @"C:\p", ["hello world"], true, Exe);
        Assert.EndsWith("run work -- \"hello world\"", s.Args[^1]);
    }

    [Fact]
    public void NoWt_UsesCmdStart()
    {
        using var home = new TempHome();
        var workDir = home.Paths.ProfileDir("work");
        var s = Launcher.NewWindow(Cfg(), home.Paths, "work", @"C:\p", [], false, Exe);
        Assert.Equal("cmd.exe", s.FileName);
        Assert.Equal(new[] { "/c", "start", "Claude · work", "/D", @"C:\p", "cmd", "/k",
            Exe, "run", "work" }, s.Args);
        Assert.Equal(workDir, s.ConfigDirEnv);
        var withArgs = Launcher.NewWindow(Cfg(), home.Paths, "work", @"C:\p", ["--model", "opus"], false, Exe);
        Assert.Equal(new[] { "/c", "start", "Claude · work", "/D", @"C:\p", "cmd", "/k", Exe, "run", "work", "--", "--model", "opus" }, withArgs.Args);
        Assert.Throws<ClauderooException>(() => Launcher.NewWindow(Cfg(), home.Paths, "work", @"C:\p", [], false, @"C:\Program Files (x86)\c\clauderoo.exe"));
    }

    [Fact]
    public void Wt_AmpersandArg_Quoted()
    {
        using var home = new TempHome();
        var s = Launcher.NewWindow(Cfg(), home.Paths, "work", @"C:\p", ["foo&calc"], true, Exe);
        Assert.EndsWith("run work -- \"foo&calc\"", s.Args[^1]);
    }

    [Theory]
    [InlineData("a\"b")]
    [InlineData("%PATH%")]
    [InlineData("a;b")]
    [InlineData("hi!")]
    public void BadClaudeArg_Throws(string arg)
    {
        using var home = new TempHome();
        Assert.Throws<ClauderooException>(() => Launcher.NewWindow(Cfg(), home.Paths, "work", @"C:\p", [arg], true));
    }

    [Fact]
    public void NoWt_ArgNeedingQuotes_Throws()
    {
        using var home = new TempHome();
        Assert.Throws<ClauderooException>(() => Launcher.NewWindow(Cfg(), home.Paths, "work", @"C:\p", ["a b"], false));
        Assert.Throws<ClauderooException>(() => Launcher.NewWindow(Cfg(), home.Paths, "work", @"C:\p", ["x&y"], false));
    }

    [Fact]
    public void BadDir_Throws()
    {
        using var home = new TempHome();
        Assert.Throws<ClauderooException>(() => Launcher.NewWindow(Cfg(), home.Paths, "work", @"C:\a;b", [], true));
        Assert.Throws<ClauderooException>(() => Launcher.NewWindow(Cfg(), home.Paths, "work", @"C:\a&b", [], false));
    }

    [Fact]
    public void UnknownProfile_Throws()
    {
        using var home = new TempHome();
        Assert.Throws<ClauderooException>(() => Launcher.NewWindow(Cfg(), home.Paths, "nope", @"C:\p", [], true));
        Assert.Throws<ClauderooException>(() => Launcher.InPlace(Cfg(), home.Paths, "nope", @"C:\p", []));
    }

    [Fact]
    public void ResolveClaude_FindsViaPathExt_AndThrowsWhenMissing()
    {
        using var home = new TempHome();
        var bin = Path.Combine(home.Dir, "bin");
        Directory.CreateDirectory(bin);
        var exe = Path.Combine(bin, "claude.cmd");
        File.WriteAllText(exe, "");
        Assert.Equal(exe, Launcher.ResolveClaude(bin, ".EXE;.CMD"), ignoreCase: true);
        Assert.Throws<ClauderooException>(() => Launcher.ResolveClaude(Path.Combine(home.Dir, "empty"), ".EXE;.CMD"));
    }

    [Fact]
    public void ResolveClaude_NotOnThisProcessPath_FallsBackToTheCurrentPath()
    {
        // Claude Code installed after the tray started: only the PATH a new process would get has its folder.
        using var home = new TempHome();
        var stale = Path.Combine(home.Dir, "stale");
        var bin = Path.Combine(home.Dir, ".local", "bin");
        Directory.CreateDirectory(stale);
        Directory.CreateDirectory(bin);
        var exe = Path.Combine(bin, "claude.exe");
        File.WriteAllText(exe, "");
        Assert.Equal(exe, Launcher.ResolveClaude(stale, ".EXE;.CMD", () => stale + ";" + bin), ignoreCase: true);
        Assert.Throws<ClauderooException>(() => Launcher.ResolveClaude(stale, ".EXE;.CMD", () => stale));
    }

    [Fact]
    public void ResolveClaude_OnThisProcessPath_DoesNotReadTheCurrentPath()
    {
        using var home = new TempHome();
        var bin = Path.Combine(home.Dir, "bin");
        Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(bin, "claude.exe"), "");
        Launcher.ResolveClaude(bin, ".EXE", () => throw new InvalidOperationException("read"));
    }

    [Fact]
    public void ResolveClaude_NotFound_SaysToInstallIt()
    {
        var e = Assert.Throws<ClauderooException>(() => Launcher.ResolveClaude("", ".EXE", () => ""));
        Assert.Contains("'claude' was not found on PATH", e.Message);
        Assert.Contains("irm https://claude.ai/install.ps1 | iex", e.Message);
    }

    [Fact]
    public void RequireHelper_Missing_ThrowsPlainMessage()
    {
        var missing = Path.Combine(Path.GetTempPath(), "clauderoo-missing-" + Guid.NewGuid().ToString("N"), "clauderoo.exe");
        var e = Assert.Throws<ClauderooException>(() => Launcher.RequireHelper(missing));
        Assert.Equal("clauderoo isn't installed properly — reinstall it.", e.Message);
    }

    [Fact]
    public void RequireHelper_Present_ReturnsPath()
    {
        var f = Path.GetTempFileName();
        try { Assert.Equal(f, Launcher.RequireHelper(f)); }
        finally { File.Delete(f); }
    }
}