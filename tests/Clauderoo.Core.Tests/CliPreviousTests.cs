using System.Text;
using System.Text.Json;
using Clauderoo.Cli;

namespace Clauderoo.Core.Tests;

/// <summary>`--previous` on start/run, code and code-session.</summary>
public class CliPreviousTests
{
    private const string Id = "cccc3333-0000-0000-0000-000000000003";
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 10, 0, 0, TimeSpan.Zero);

    private static string Folder(TempHome home)
    {
        var dir = Path.Combine(home.Dir, "proj");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Conversation(TempHome home, string profile, string dir)
    {
        var folder = Path.Combine(home.Paths.ProfileDir(profile), "projects", "C--proj");
        Directory.CreateDirectory(folder);
        var line = JsonSerializer.Serialize(new
        {
            type = "user", message = new { role = "user", content = "fix the build" }, sessionId = Id, cwd = dir,
            timestamp = "2026-11-18T09:00:00Z",
        });
        var file = Path.Combine(folder, Id + ".jsonl");
        File.WriteAllText(file, line + "\n");
        File.SetLastWriteTimeUtc(file, Now.UtcDateTime.AddHours(-2));
    }

    private static (int code, string o, string e, List<LaunchSpec> launched) Run(ProfileManager pm, Func<TextReader?> input, params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var launched = new List<LaunchSpec>();
        var code = Commands.Run(args, o, e, pm, s => { launched.Add(s); return 0; }, s => { launched.Add(s); return 7; },
            wtAvailable: true, claudePath: "claude.cmd", clock: () => Now, askInput: input);
        return (code, o.ToString(), e.ToString(), launched);
    }

    [Fact]
    public void Run_PreviousLast_AddsResumeId()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Conversation(home, "work", dir);
        var r = Run(pm, () => null, "run", "work", dir, "--previous", "last");
        Assert.Equal(7, r.code);
        Assert.Equal(["--resume", Id], Assert.Single(r.launched).Args);
    }

    [Fact]
    public void Run_PreviousLast_KeepsClaudeArgsAfterResume()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Conversation(home, "work", dir);
        var r = Run(pm, () => null, "run", "work", dir, "--previous", "last", "--", "--model", "opus");
        Assert.Equal(["--resume", Id, "--model", "opus"], Assert.Single(r.launched).Args);
    }

    [Fact]
    public void Run_PreviousAsk_Yes_Resumes()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Conversation(home, "work", dir);
        var r = Run(pm, () => new StringReader("y\n"), "run", "work", dir, "--previous", "ask");
        Assert.Contains("Last conversation here: 2 hours ago", r.o);
        Assert.Equal(["--resume", Id], Assert.Single(r.launched).Args);
    }

    [Fact]
    public void Run_PreviousAsk_NoInput_StartsNew()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Conversation(home, "work", dir);
        var r = Run(pm, () => null, "run", "work", dir, "--previous", "ask");
        Assert.Contains("Can't ask", r.o);
        Assert.Empty(Assert.Single(r.launched).Args);
    }

    [Fact]
    public void Run_PreviousNew_NoResume()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Conversation(home, "work", dir);
        Assert.Empty(Assert.Single(Run(pm, () => null, "run", "work", dir, "--previous", "new").launched).Args);
        Assert.Empty(Assert.Single(Run(pm, () => null, "run", "work", dir).launched).Args);
    }

    [Theory, InlineData("sometimes"), InlineData("")]
    public void Run_PreviousUnknown_UsageError(string mode)
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var r = Run(pm, () => null, "run", "work", Folder(home), "--previous", mode);
        Assert.Equal(1, r.code);
        Assert.Contains("last|ask|new", r.e);
        Assert.Empty(r.launched);
    }

    [Fact]
    public void Run_PreviousMissingValue_UsageError()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var r = Run(pm, () => null, "run", "work", Folder(home), "--previous");
        Assert.Equal(1, r.code);
        Assert.Contains("last|ask|new", r.e);
    }

    [Fact]
    public void Run_Tab_PassesPreviousToTheTab()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var r = Run(pm, () => null, "run", "work", Folder(home), "--tab", "--previous", "ask");
        Assert.Contains("--previous ask", Assert.Single(r.launched).Args.Last());
    }

    private static ClauderooConfig Cfg(string? shell = null) => new()
    {
        Shell = shell,
        Profiles = new() { ["personal"] = new ProfileEntry { Home = true }, ["work"] = new ProfileEntry() },
    };

    [Fact]
    public void Tab_Cmd_CarriesPrevious()
    {
        using var home = new TempHome();
        const string exe = @"C:\x\clauderoo.exe";
        var wt = Launcher.NewWindow(Cfg(), home.Paths, "work", @"C:\p", [], true, exe, previous: "last");
        Assert.Contains("run work --previous last", wt.Args.Last());
        var conhost = Launcher.NewWindow(Cfg(), home.Paths, "work", @"C:\p", ["--model", "opus"], false, exe, previous: "last");
        Assert.Equal(["--previous", "last", "--", "--model", "opus"], conhost.Args.SkipWhile(a => a != "work").Skip(1));
        Assert.DoesNotContain("--previous", Launcher.NewWindow(Cfg(), home.Paths, "work", @"C:\p", [], true, exe).Args.Last());
    }

    [Fact]
    public void Tab_Pwsh_CarriesPrevious()
    {
        using var home = new TempHome();
        var s = Launcher.NewWindow(Cfg("pwsh"), home.Paths, "work", @"C:\p", [], true, @"C:\x\clauderoo.exe", onPath: _ => true, previous: "last");
        var script = Encoding.Unicode.GetString(Convert.FromBase64String(s.Args[^1]));
        Assert.Contains("--previous last", script);
    }

    // A stand-in for the editor's exe, as CliTerminalTests uses.
    private static string Fake(TempHome home)
    {
        var f = Path.Combine(home.Dir, "FakeCode.exe");
        if (!File.Exists(f)) File.WriteAllBytes(f, []);
        return f;
    }

    [Fact]
    public void Code_ClaudePrevious_SetsEnv()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var r = CliTerminalTests.Run(pm, "code", "work", Folder(home), "--claude", "--previous", "ask", "--editor", Fake(home));
        Assert.Equal(0, r.code);
        Assert.Equal("ask", Assert.Single(r.launched).ExtraEnv!["CLAUDEROO_PREVIOUS"]);
    }

    [Fact]
    public void Code_NoPrevious_SetsExplicitNew()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var r = CliTerminalTests.Run(pm, "code", "work", Folder(home), "--claude", "--editor", Fake(home));
        var s = Assert.Single(r.launched);
        Assert.Equal("new", s.ExtraEnv!["CLAUDEROO_PREVIOUS"]);
        Assert.True(s.DropEnv!("CLAUDEROO_PREVIOUS"));
    }

    [Fact]
    public void Code_PreviousWithoutClaude_UsageError()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var r = CliTerminalTests.Run(pm, "code", "work", Folder(home), "--previous", "last", "--editor", Fake(home));
        Assert.Equal(1, r.code);
        Assert.Contains("Usage: clauderoo code", r.e);
        Assert.Empty(r.launched);
    }

    [Fact]
    public void CodeSession_ReadsPrevious()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Environment.CurrentDirectory;
        Conversation(home, "work", dir);
        var env = CliTerminalTests.Env(("CLAUDEROO_PROFILE", "work"), ("CLAUDEROO_START_CLAUDE", dir), ("CLAUDEROO_PREVIOUS", "last"));
        var r = CliTerminalTests.RunWithEnv(pm, env, "code-session");
        var s = Assert.Single(r.launched);
        Assert.Equal(["--resume", Id], s.Args);
        Assert.True(s.DropEnv!("CLAUDEROO_PREVIOUS"));
    }

    [Theory, InlineData(null), InlineData("bogus")]
    public void CodeSession_MissingOrUnknownPrevious_StartsNew(string? value)
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Environment.CurrentDirectory;
        Conversation(home, "work", dir);
        var env = CliTerminalTests.Env(("CLAUDEROO_PROFILE", "work"), ("CLAUDEROO_START_CLAUDE", dir), ("CLAUDEROO_PREVIOUS", value!));
        Assert.Empty(Assert.Single(CliTerminalTests.RunWithEnv(pm, env, "code-session").launched).Args);
    }
}
