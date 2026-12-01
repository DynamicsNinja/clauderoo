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

    // ---- final fixes ----

    private static string Write(TempHome home, string profile, string id, string cwd, DateTime whenUtc, string? entrypoint = null,
        string slug = "C--proj")
    {
        var folder = Path.Combine(home.Paths.ProfileDir(profile), "projects", slug);
        Directory.CreateDirectory(folder);
        var line = JsonSerializer.Serialize(new
        {
            type = "user", message = new { role = "user", content = "hi" }, sessionId = id, cwd, entrypoint,
            timestamp = "2026-11-18T09:00:00Z",
        });
        var file = Path.Combine(folder, id + ".jsonl");
        File.WriteAllText(file, line + "\n");
        File.SetLastWriteTimeUtc(file, whenUtc);
        return file;
    }

    private const string Older = "aaaa1111-0000-0000-0000-000000000001";
    private const string Newer = "bbbb2222-0000-0000-0000-000000000002";

    [Fact]
    public void Run_PreviousLast_SkipsHeadlessRuns()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Write(home, "work", Older, dir, Now.UtcDateTime.AddHours(-3), "cli");
        Write(home, "work", Newer, dir, Now.UtcDateTime.AddHours(-1), "sdk-cli");
        Assert.Equal(["--resume", Older], Assert.Single(Run(pm, () => null, "run", "work", dir, "--previous", "last").launched).Args);
    }

    [Fact]
    public void Index_ReadsEntrypoint()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Write(home, "work", Older, dir, Now.UtcDateTime, "sdk-cli");
        var c = Assert.Single(ConversationIndex.List(pm, "work"));
        Assert.Equal("sdk-cli", c.Entrypoint);
        Assert.True(c.Headless);
    }

    [Fact]
    public void Latest_StopsAtTheFirstMatch()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        for (var i = 0; i < 5; i++)
            Write(home, "work", $"old{i}", dir, Now.UtcDateTime.AddDays(-1 - i), "cli", slug: $"s{i}");
        Write(home, "work", "elsewhere", Path.Combine(home.Dir, "other"), Now.UtcDateTime.AddMinutes(-20), "cli", slug: "other");
        Write(home, "work", Newer, dir, Now.UtcDateTime.AddHours(-1), "cli");
        // A newer conversation in the isolated folder is never looked at.
        var iso = Write(home, "work", "iso", dir, Now.UtcDateTime, "cli");
        var isoDir = Path.Combine(pm.Paths.IsolatedDir("work"), "projects", "C--proj");
        Directory.CreateDirectory(isoDir);
        File.Move(iso, Path.Combine(isoDir, "iso.jsonl"));

        var read = new List<string>();
        ConversationIndex.ReadForTests = f => read.Add(Path.GetFileNameWithoutExtension(f));
        try { Assert.Equal(Newer, PreviousConversation.Latest(pm, "work", dir)!.Id); }
        finally { ConversationIndex.ReadForTests = null; }
        // Newest first, stopped at the match: the five older ones are never opened.
        Assert.Equal(["elsewhere", Newer], read);
    }

    [Fact]
    public void Run_PreviousLast_SaysItResumes()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Conversation(home, "work", dir);
        var r = Run(pm, () => null, "run", "work", dir, "--previous", "last");
        Assert.Contains($"Starting Claude as work in {dir}. Resuming your conversation from 2 hours ago. This can take a few seconds...", r.o);
    }

    [Fact]
    public void Run_PreviousAsk_Yes_SaysItResumes_No_DoesNot()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Conversation(home, "work", dir);
        Assert.Contains("Resuming your conversation from 2 hours ago.", Run(pm, () => new StringReader("y\n"), "run", "work", dir, "--previous", "ask").o);
        var no = Run(pm, () => new StringReader("n\n"), "run", "work", dir, "--previous", "ask");
        Assert.DoesNotContain("Resuming", no.o);
        Assert.Contains($"Starting Claude as work in {dir}. This can take a few seconds...", no.o);
    }

    [Fact]
    public void Run_PreviousLast_RecentlyWritten_AsksFirst()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Write(home, "work", Older, dir, Now.UtcDateTime.AddSeconds(-30), "cli");
        var yes = Run(pm, () => new StringReader("y\n"), "run", "work", dir, "--previous", "last");
        Assert.Contains("Claude may still be open on this conversation." + Environment.NewLine + "Last conversation here: just now", yes.o);
        Assert.Equal(["--resume", Older], Assert.Single(yes.launched).Args);
        var no = Run(pm, () => new StringReader("n\n"), "run", "work", dir, "--previous", "last");
        Assert.Empty(Assert.Single(no.launched).Args);
    }

    [Theory, InlineData("last"), InlineData("ask")]
    public void Run_Previous_RecentlyWritten_CantAsk_StartsNew(string mode)
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Write(home, "work", Older, dir, Now.UtcDateTime.AddSeconds(-30), "cli");
        var r = Run(pm, () => null, "run", "work", dir, "--previous", mode);
        Assert.Contains("Claude may still be open on the last conversation here; starting a new one.", r.o);
        Assert.Empty(Assert.Single(r.launched).Args);
    }

    [Fact]
    public void Run_PreviousAsk_RecentlyWritten_NoteBeforeQuestion()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Write(home, "work", Older, dir, Now.UtcDateTime.AddSeconds(-30), "cli");
        var r = Run(pm, () => new StringReader("n\n"), "run", "work", dir, "--previous", "ask");
        var note = r.o.IndexOf("Claude may still be open on this conversation.", StringComparison.Ordinal);
        Assert.InRange(note, 0, r.o.IndexOf("Resume it?", StringComparison.Ordinal));
    }

    private static readonly DateTime Started = new(2026, 11, 18, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Run_PreviousLast_LiveSessionInThisFolder_AsksFirst()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Conversation(home, "work", dir);
        pm.Sessions = new SessionTracker(home.Paths, _ => (true, Started));
        pm.Sessions.Record("work", 42, Started, dir.ToUpperInvariant() + "\\");
        var r = Run(pm, () => null, "run", "work", dir, "--previous", "last");
        Assert.Contains("Claude may still be open on the last conversation here; starting a new one.", r.o);
        Assert.Empty(Assert.Single(r.launched).Args);
        var ask = Run(pm, () => new StringReader("y\n"), "run", "work", dir, "--previous", "ask");
        Assert.Contains("Claude may still be open on this conversation.", ask.o);
        Assert.Equal(["--resume", Id], Assert.Single(ask.launched).Args);
    }

    [Fact]
    public void Run_PreviousLast_LiveSessionElsewhereOrOtherProfile_Resumes()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Conversation(home, "work", dir);
        pm.Sessions = new SessionTracker(home.Paths, _ => (true, Started));
        pm.Sessions.Record("work", 42, Started, Path.Combine(dir, "sub"));
        pm.Sessions.Record("personal", 43, Started, dir);
        pm.Sessions.Record("work", 44, Started); // an editor or a delegated run: no folder
        var r = Run(pm, () => null, "run", "work", dir, "--previous", "last");
        Assert.DoesNotContain("may still be open", r.o);
        Assert.Equal(["--resume", Id], Assert.Single(r.launched).Args);
    }

    [Fact]
    public void Run_RecordsTheFolderForTheSession()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Assert.Equal(dir, Assert.Single(Run(pm, () => null, "run", "work", dir).launched).ConversationDir);
        Assert.Null(Assert.Single(Run(pm, () => null, "run", "work", dir, "--isolated").launched).ConversationDir);
    }

    [Fact]
    public void Sessions_RecordTheFolder_AndReadOldEntries()
    {
        using var home = new TempHome();
        var t = new SessionTracker(home.Paths, _ => (true, Started));
        t.Record("work", 42, Started, @"C:\p");
        Assert.Equal(@"C:\p", Assert.Single(t.Running()).Dir);
        File.WriteAllText(Path.Combine(home.Paths.Root, "sessions.json"),
            $$"""[{"Profile":"work","Pid":7,"StartTicks":{{Started.Ticks}}}]""");
        var old = Assert.Single(t.Running());
        Assert.Equal(7, old.Pid);
        Assert.Null(old.Dir);
    }

    [Fact]
    public void Run_IsolatedWithPrevious_SaysItDoesntApply()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Conversation(home, "work", dir);
        var r = Run(pm, () => null, "run", "work", dir, "--isolated", "--previous", "last");
        Assert.Contains("--previous doesn't apply to isolated runs; starting a new conversation.", r.o);
        Assert.Empty(Assert.Single(r.launched).Args);
        Assert.DoesNotContain("--previous doesn't apply", Run(pm, () => null, "run", "work", dir, "--isolated", "--previous", "new").o);
    }

    [Fact]
    public void Run_ResumeEqualsClaudeArg_NothingAdded()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var dir = Folder(home);
        Conversation(home, "work", dir);
        var r = Run(pm, () => null, "run", "work", dir, "--previous", "last", "--", "--resume=" + Id);
        Assert.Equal(["--resume=" + Id], Assert.Single(r.launched).Args);
    }

    [Theory, InlineData(false, false, true), InlineData(true, false, false), InlineData(false, true, false), InlineData(true, true, false)]
    public void AskInput_NeedsBothConsoleStreams(bool inRedirected, bool outRedirected, bool asks)
    {
        var stdin = new StringReader("");
        Assert.Same(asks ? stdin : null, Commands.AskInputFor(inRedirected, outRedirected, stdin));
    }
}
