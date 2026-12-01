using System.Text.Json.Nodes;
using Clauderoo.Cli;

namespace Clauderoo.Core.Tests;

/// <summary>cr config, cr wt-profiles and cr code.</summary>
public class CliTerminalTests
{
    private static readonly DateTime Now = new(2026, 11, 18, 10, 0, 0);
    private const string Exe = @"C:\x\clauderoo.exe";

    internal static (ProfileManager pm, TempHome home, FakeSecretStore tokens) Make()
    {
        var home = new TempHome();
        var tokens = new FakeSecretStore();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => Now, new FakeSecretStore(), new FakeGcloud(), tokens)
        {
            HelperExe = Exe,
            WtFragmentFile = WtFragment.FileUnder(Path.Combine(home.Dir, "local")),
        };
        pm.Init();
        pm.Add("work");
        return (pm, home, tokens);
    }

    internal static (int code, string o, string e, List<LaunchSpec> launched) Run(ProfileManager pm, params string[] args) =>
        RunWithEnv(pm, null, args);

    internal static (int code, string o, string e, List<LaunchSpec> launched) RunWithEnv(ProfileManager pm,
        Func<string, string?>? getEnv, params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var launched = new List<LaunchSpec>();
        var code = Commands.Run(args, o, e, pm, s => { launched.Add(s); return 0; }, s => { launched.Add(s); return 7; },
            wtAvailable: true, claudePath: "claude.cmd", getEnv: getEnv);
        return (code, o.ToString(), e.ToString(), launched);
    }

    // ---------- config ----------

    [Fact]
    public void Config_ShowsDefaults()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var r = Run(pm, "config");
        Assert.Equal(0, r.code);
        Assert.Contains("terminal: wt", r.o);
        Assert.Contains("shell:    cmd  (Command Prompt)", r.o);
    }

    [Fact]
    public void Config_SetsTerminalAndShell()
    {
        var (pm, home, _) = Make(); using var _h = home;
        Assert.Equal(0, Run(pm, "config", "terminal", "conhost").code);
        Assert.Equal("conhost", pm.Config.Terminal);
        var r = Run(pm, "config", "shell", "pwsh", "terminal", "wt");
        Assert.Equal(0, r.code);
        Assert.Equal("pwsh", pm.Config.Shell);
        Assert.Equal("wt", pm.Config.Terminal);
        Assert.Contains("shell:    pwsh  (PowerShell 7)", r.o);
    }

    [Theory]
    [InlineData("terminal", "kitty")]
    [InlineData("shell", "bash")]
    [InlineData("shell")]
    [InlineData("colour", "red")]
    public void Config_Invalid_Exit1(params string[] rest)
    {
        var (pm, home, _) = Make(); using var _h = home;
        var r = Run(pm, ["config", .. rest]);
        Assert.Equal(1, r.code);
        Assert.Equal("wt", pm.Config.Terminal);
        Assert.Null(pm.Config.Shell);
    }

    [Fact]
    public void Config_Json()
    {
        var (pm, home, _) = Make(); using var _h = home;
        Run(pm, "config", "shell", "powershell");
        var r = Run(pm, "config", "--json");
        Assert.Equal(0, r.code);
        var j = JsonNode.Parse(r.o)!;
        Assert.Equal("wt", (string)j["terminal"]!);
        Assert.Equal("powershell", (string)j["shell"]!);
    }

    [Fact]
    public void Config_Conhost_StartTabOpensConsoleWindow()
    {
        var (pm, home, _) = Make(); using var _h = home;
        Run(pm, "config", "terminal", "conhost");
        var r = Run(pm, "start", "work", home.Dir, "--tab");
        Assert.Equal(0, r.code);
        var spec = Assert.Single(r.launched);
        Assert.Equal("cmd.exe", spec.FileName);
        Assert.Equal(new[] { "/c", "start", "Claude · work", "/D", home.Dir, "cmd", "/k" }, spec.Args.Take(7));
    }

    // ---------- wt-profiles ----------

    [Fact]
    public void WtProfiles_WritesRemovesAndFollowsProfileChanges()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var file = pm.WtFragmentFile!;
        var r = Run(pm, "wt-profiles");
        Assert.Equal(0, r.code);
        Assert.Contains("Added 2 profile(s) to Windows Terminal", r.o);
        var names = JsonNode.Parse(File.ReadAllText(file))!["profiles"]!.AsArray().Select(p => (string)p!["name"]!);
        Assert.Equal(new[] { "Claude · personal", "Claude · work" }, names);

        Assert.Equal(0, Run(pm, "add", "extra").code);
        Assert.Contains("Claude · extra", File.ReadAllText(file));
        Assert.Equal(0, Run(pm, "rename", "extra", "other").code);
        Assert.DoesNotContain("Claude · extra", File.ReadAllText(file));
        Assert.Contains("Claude · other", File.ReadAllText(file));
        Assert.Equal(0, Run(pm, "remove", "other").code);
        Assert.DoesNotContain("Claude · other", File.ReadAllText(file));
        Assert.Equal(0, Run(pm, "config", "shell", "pwsh").code);
        Assert.Contains("pwsh.exe -NoExit", File.ReadAllText(file));

        r = Run(pm, "wt-profiles", "--remove");
        Assert.Equal(0, r.code);
        Assert.False(File.Exists(file));
        Assert.Contains("Removed", r.o);
        Assert.Contains("no clauderoo profiles", Run(pm, "wt-profiles", "--remove").o);

        // Without a fragment, profile changes don't create one.
        Run(pm, "add", "later");
        Assert.False(File.Exists(file));
    }

    [Fact]
    public void WtProfiles_BadArgs_Exit1()
    {
        var (pm, home, _) = Make(); using var _h = home;
        Assert.Equal(1, Run(pm, "wt-profiles", "now").code);
        Assert.False(File.Exists(pm.WtFragmentFile));
    }

    // ---------- code ----------

    private static string FakeCode(TempHome home) =>
        Path.Combine(EditorLaunchTests.FakeVsCode(Path.Combine(home.Dir, "VS Code")).Bin, "code.cmd");

    [Fact]
    public void Code_OpensVsCodeWithTheProfile()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var (_, exe, js) = EditorLaunchTests.FakeVsCode(Path.Combine(home.Dir, "VS Code"));
        var dir = Path.Combine(home.Dir, "My Project");
        Directory.CreateDirectory(dir);
        var r = Run(pm, "code", "work", dir, "--editor", Path.Combine(home.Dir, "VS Code", "bin", "code.cmd"));
        Assert.Equal(0, r.code);
        var s = Assert.Single(r.launched);
        Assert.Equal(exe, s.FileName, ignoreCase: true);
        Assert.Equal(new[] { js, "--new-window", dir }, s.Args, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(home.Paths.ProfileDir("work"), s.ConfigDirEnv);
        Assert.Equal("work", s.ExtraEnv!["CLAUDEROO_PROFILE"]);
        Assert.Equal("1", s.ExtraEnv["ELECTRON_RUN_AS_NODE"]);
        Assert.Contains($"Opened {dir}", r.o);
        Assert.Contains("with work", r.o);
    }

    [Fact]
    public void Code_NoProfile_UsesFolderMappingThenDefault()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var editor = FakeCode(home);
        var mapped = Path.Combine(home.Dir, "mapped");
        Directory.CreateDirectory(mapped);
        pm.Map("work", FolderMap.Normalize(mapped));
        var r = Run(pm, "code", mapped, "--editor", editor);
        Assert.Equal(0, r.code);
        Assert.Contains("Using work (mapped from", r.o);
        Assert.Equal(home.Paths.ProfileDir("work"), Assert.Single(r.launched).ConfigDirEnv);

        var other = Path.Combine(home.Dir, "other");
        Directory.CreateDirectory(other);
        r = Run(pm, "code", other, "--editor", editor);
        Assert.Equal(0, r.code);
        Assert.Equal("personal", Assert.Single(r.launched).ExtraEnv!["CLAUDEROO_PROFILE"]);
        Assert.Null(r.launched[0].ConfigDirEnv); // home profile: no CLAUDE_CONFIG_DIR
    }

    [Fact]
    public void Code_TokenProfile_GetsItsToken()
    {
        var (pm, home, _) = Make(); using var _h = home;
        pm.SetProvider("work", Providers.Token, token: "sk-ant-oat01-SECRET");
        var r = Run(pm, "code", "work", home.Dir, "--editor", FakeCode(home));
        Assert.Equal(0, r.code);
        Assert.Equal("sk-ant-oat01-SECRET", Assert.Single(r.launched).ExtraEnv![ProfileManager.TokenEnvVar]);
        Assert.DoesNotContain("SECRET", r.o + r.e);
        Assert.DoesNotContain(r.launched[0].Args, a => a.Contains("SECRET"));
    }

    [Fact]
    public void Code_Errors()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var editor = FakeCode(home);
        Assert.Contains("Unknown profile", Run(pm, "code", "nope", home.Dir, "--editor", editor).e);
        Assert.Contains("Folder not found", Run(pm, "code", "work", Path.Combine(home.Dir, "missing"), "--editor", editor).e);
        Assert.Equal(1, Run(pm, "code", "work", "--editor").code);
        Assert.Equal(1, Run(pm, "code", "work", "--cursor", "--editor", editor).code);
        Assert.Equal(1, Run(pm, "code", "work", home.Dir, "--", "x").code);
        Assert.Equal(1, Run(pm, "code", "work", home.Dir, "--bogus").code);
        var missing = Run(pm, "code", "work", home.Dir, "--editor", Path.Combine(home.Dir, "nothing", "code.cmd"));
        Assert.Equal(1, missing.code);
        Assert.Contains("was not found", missing.e);
    }

    // ---------- code --claude and code-session ----------

    internal static Func<string, string?> Env(params (string, string)[] vars) => n => vars.FirstOrDefault(v => v.Item1 == n).Item2;

    [Fact]
    public void Code_Claude_WritesTaskBeforeLaunch()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var dir = Path.Combine(home.Dir, "proj");
        Directory.CreateDirectory(dir);
        var o = new StringWriter();
        var existedAtLaunch = false;
        var launched = new List<LaunchSpec>();
        var code = Commands.Run(["code", "work", dir, "--claude", "--editor", FakeCode(home)], o, new StringWriter(), pm,
            s => { existedAtLaunch = File.Exists(VsCodeTasks.FileIn(dir)); launched.Add(s); return 0; });
        Assert.Equal(0, code);
        Assert.True(existedAtLaunch);
        Assert.Equal(dir, Assert.Single(launched).ExtraEnv!["CLAUDEROO_START_CLAUDE"]);
        Assert.Contains(@"Added a task to .vscode\tasks.json that starts Claude when the folder opens. Code asks once whether to allow automatic tasks; choose Allow.", o.ToString());
    }

    [Fact]
    public void Code_Claude_CommentedTasks_PrintsTaskToAdd()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var dir = Path.Combine(home.Dir, "proj");
        Directory.CreateDirectory(Path.Combine(dir, ".vscode"));
        const string original = "{\n  // mine\n  \"version\": \"2.0.0\"\n}\n";
        File.WriteAllText(VsCodeTasks.FileIn(dir), original);
        var r = Run(pm, "code", "work", dir, "--claude", "--editor", FakeCode(home));
        Assert.Equal(0, r.code);
        Assert.Equal(original, File.ReadAllText(VsCodeTasks.FileIn(dir)));
        Assert.Contains("Left", r.o);
        Assert.Contains("Claude (clauderoo)", r.o);
        Assert.Single(r.launched);
    }

    [Fact]
    public void Code_Claude_UnwritableTasks_WarnsAndStillOpens()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var dir = Path.Combine(home.Dir, "proj");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, ".vscode"), "a file where the folder should be");
        var r = Run(pm, "code", "work", dir, "--claude", "--editor", FakeCode(home));
        Assert.Equal(0, r.code);
        Assert.Contains("warning: couldn't add the Claude task", r.o);
        Assert.Single(r.launched);
    }

    [Fact]
    public void Code_WithoutClaude_NoTasksFile()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var dir = Path.Combine(home.Dir, "proj");
        Directory.CreateDirectory(dir);
        var r = Run(pm, "code", "work", dir, "--editor", FakeCode(home));
        Assert.Equal(0, r.code);
        Assert.False(Directory.Exists(Path.Combine(dir, ".vscode")));
        Assert.Equal("", r.launched[0].ExtraEnv!["CLAUDEROO_START_CLAUDE"]);
    }

    [Fact]
    public void CodeSession_NoMarker_NothingToStart()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var r = RunWithEnv(pm, Env(("CLAUDEROO_PROFILE", "work")), "code-session");
        Assert.Equal(0, r.code);
        Assert.Contains("Not opened by clauderoo with --claude; nothing to start.", r.o);
        Assert.Empty(r.launched);
    }

    [Fact]
    public void CodeSession_MarkerWithoutProfile_NothingToStart()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var r = RunWithEnv(pm, Env(("CLAUDEROO_START_CLAUDE", Environment.CurrentDirectory)), "code-session");
        Assert.Equal(0, r.code);
        Assert.Contains("nothing to start", r.o);
        Assert.Empty(r.launched);
    }

    [Fact]
    public void CodeSession_Marker_RunsProfileInPlace()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var r = RunWithEnv(pm, Env(("CLAUDEROO_PROFILE", "work"), ("CLAUDEROO_START_CLAUDE", Environment.CurrentDirectory)), "code-session");
        Assert.Equal(7, r.code); // runInPlace's result
        var s = Assert.Single(r.launched);
        Assert.Equal(home.Paths.ProfileDir("work"), s.ConfigDirEnv);
        Assert.Equal("work", s.ExtraEnv!["CLAUDEROO_PROFILE"]);
        Assert.Equal(Environment.CurrentDirectory, s.WorkingDir);
        Assert.True(s.DropEnv!("CLAUDEROO_START_CLAUDE"));
        Assert.False(s.DropEnv!("VSCODE_IPC_HOOK_CLI"));
    }

    [Fact]
    public void CodeSession_MarkerNamesAnotherFolder_NothingToStart()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var other = Path.Combine(Environment.CurrentDirectory, "somewhere-else");
        var r = RunWithEnv(pm, Env(("CLAUDEROO_PROFILE", "work"), ("CLAUDEROO_START_CLAUDE", other)), "code-session");
        Assert.Equal(0, r.code);
        Assert.Contains("Not opened by clauderoo with --claude; nothing to start.", r.o);
        Assert.Empty(r.launched);
    }

    [Fact]
    public void CodeSession_MarkerIsThisFolder_CaseAndSeparatorInsensitive_Starts()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var marker = Environment.CurrentDirectory.ToUpperInvariant() + @"\";
        var r = RunWithEnv(pm, Env(("CLAUDEROO_PROFILE", "work"), ("CLAUDEROO_START_CLAUDE", marker)), "code-session");
        Assert.Equal(7, r.code);
        Assert.Single(r.launched);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    public void CodeSession_EmptyOrLegacyMarker_NothingToStart(string marker)
    {
        var (pm, home, _) = Make(); using var _h = home;
        var r = RunWithEnv(pm, Env(("CLAUDEROO_PROFILE", "work"), ("CLAUDEROO_START_CLAUDE", marker)), "code-session");
        Assert.Equal(0, r.code);
        Assert.Contains("nothing to start", r.o);
        Assert.Empty(r.launched);
    }

    [Fact]
    public void Code_Claude_AddedToExistingTasks_PrintsTheAllowHint()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var dir = Path.Combine(home.Dir, "proj");
        Directory.CreateDirectory(Path.Combine(dir, ".vscode"));
        File.WriteAllText(VsCodeTasks.FileIn(dir), """{"version":"2.0.0","tasks":[{"label":"build"}]}""");
        var r = Run(pm, "code", "work", dir, "--claude", "--editor", FakeCode(home));
        Assert.Equal(0, r.code);
        Assert.Contains("choose Allow.", r.o);
    }

    [Fact]
    public void Code_Claude_HintNamesTheEditor()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var dir = Path.Combine(home.Dir, "proj");
        Directory.CreateDirectory(dir);
        var cursor = Path.Combine(EditorLaunchTests.FakeVsCode(Path.Combine(home.Dir, "Cursor"), "cursor", "Cursor.exe").Bin, "cursor.cmd");
        var r = Run(pm, "code", "work", dir, "--claude", "--editor", cursor);
        Assert.Equal(0, r.code);
        Assert.Contains("Cursor asks once whether to allow automatic tasks; choose Allow.", r.o);
        Assert.DoesNotContain("VS Code", r.o);
    }

    [Fact]
    public void CodeSession_UnknownProfile_Errors()
    {
        var (pm, home, _) = Make(); using var _h = home;
        var r = RunWithEnv(pm, Env(("CLAUDEROO_PROFILE", "gone"), ("CLAUDEROO_START_CLAUDE", Environment.CurrentDirectory)), "code-session");
        Assert.Equal(1, r.code);
        Assert.Contains("Unknown profile 'gone'", r.e);
        Assert.Empty(r.launched);
    }

    [Fact]
    public void CodeSession_RejectsArguments()
    {
        var (pm, home, _) = Make(); using var _h = home;
        Assert.Equal(1, Run(pm, "code-session", "work").code);
    }
}

// Changes this process's environment, so it shares the collection that never runs alongside other tests.
[Collection(nameof(DelegateEnvTests))]
public class CodeSessionProcessEnvTests
{
    [Fact]
    public void HomeProfile_ClearsInheritedConfigDir()
    {
        var (pm, home, _) = CliTerminalTests.Make(); using var _h = home;
        var r = CliTerminalTests.RunWithEnv(pm, CliTerminalTests.Env(("CLAUDEROO_PROFILE", "personal"), ("CLAUDEROO_START_CLAUDE", Environment.CurrentDirectory)), "code-session");
        var s = Assert.Single(r.launched);
        Assert.Null(s.ConfigDirEnv);
        var old = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        var oldMarker = Environment.GetEnvironmentVariable("CLAUDEROO_START_CLAUDE");
        try
        {
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", @"C:\leftover");
            Environment.SetEnvironmentVariable("CLAUDEROO_START_CLAUDE", "1");
            var env = Launcher.StartInfo(s).Environment;
            Assert.False(env.ContainsKey("CLAUDE_CONFIG_DIR"));
            Assert.False(env.ContainsKey("CLAUDEROO_START_CLAUDE"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", old);
            Environment.SetEnvironmentVariable("CLAUDEROO_START_CLAUDE", oldMarker);
        }
    }
}
