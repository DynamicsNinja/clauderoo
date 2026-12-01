using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

public class ShortcutLaunchTests
{
    [Fact] public void CliArgs_Terminal() =>
        Assert.Equal(["run", "work", @"C:\a b", "--tab"], ShortcutLaunch.CliArgs(["--launch", "terminal", "work", @"C:\a b"]));
    [Fact] public void CliArgs_CodeClaude() =>
        Assert.Equal(["code", "w", @"C:", "--claude"], ShortcutLaunch.CliArgs(["--launch", "code", "w", @"C:", "--claude"]));
    [Fact] public void CliArgs_OldFourArgCode_Unchanged() =>
        Assert.Equal(["code", "w", @"C:"], ShortcutLaunch.CliArgs(["--launch", "code", "w", @"C:"]));
    [Theory, InlineData("terminal", "--claude"), InlineData("code", "--other")]
    public void CliArgs_BadFifth_Null(string kind, string fifth) =>
        Assert.Null(ShortcutLaunch.CliArgs(["--launch", kind, "w", @"C:", fifth]));
    [Fact] public void CliArgs_TerminalPrevious() =>
        Assert.Equal(["run", "w", @"C:", "--tab", "--previous", "last"], ShortcutLaunch.CliArgs(["--launch", "terminal", "w", @"C:", "--previous", "last"]));
    [Fact] public void CliArgs_CodeClaudePrevious() =>
        Assert.Equal(["code", "w", @"C:", "--claude", "--previous", "ask"], ShortcutLaunch.CliArgs(["--launch", "code", "w", @"C:", "--claude", "--previous", "ask"]));
    [Fact] public void CliArgs_OldForms_Unchanged()
    {
        Assert.Equal(["run", "w", @"C:", "--tab"], ShortcutLaunch.CliArgs(["--launch", "terminal", "w", @"C:"]));
        Assert.Equal(["code", "w", @"C:"], ShortcutLaunch.CliArgs(["--launch", "code", "w", @"C:"]));
        Assert.Equal(["code", "w", @"C:", "--claude"], ShortcutLaunch.CliArgs(["--launch", "code", "w", @"C:", "--claude"]));
    }
    [Theory]
    [InlineData("code", "--previous", "last", null)]
    [InlineData("terminal", "--previous", "maybe", null)]
    [InlineData("terminal", "--previous", null, null)]
    [InlineData("code", "--claude", "--previous", "maybe")]
    [InlineData("code", "--claude", "--previous", null)]
    public void CliArgs_BadPrevious_Null(string kind, string a, string? b, string? c)
    {
        string[] args = ["--launch", kind, "w", @"C:", a, .. new[] { b, c }.OfType<string>()];
        Assert.Null(ShortcutLaunch.CliArgs(args));
    }
    [Fact] public void CliArgs_TerminalClaudePrevious_Null() =>
        Assert.Null(ShortcutLaunch.CliArgs(["--launch", "terminal", "w", @"C:", "--claude", "--previous", "last"]));
    [Fact] public void CliArgs_SevenArgsWithJunk_Null() =>
        Assert.Null(ShortcutLaunch.CliArgs(["--launch", "terminal", "w", @"C:", "--previous", "last", "junk"]));
    [Fact] public void CliArgs_PreviousAnyCase_WrittenLowerCase() =>
        Assert.Equal(["run", "w", @"C:", "--tab", "--previous", "ask"], ShortcutLaunch.CliArgs(["--launch", "terminal", "w", @"C:", "--previous", "ASK"]));
    [Fact] public void CliArgs_Code() =>
        Assert.Equal(["code", "work", @"C:\a"], ShortcutLaunch.CliArgs(["--launch", "code", "work", @"C:\a"]));
    [Theory, InlineData("cursor"), InlineData("")]
    public void CliArgs_UnknownKind_Null(string kind) => Assert.Null(ShortcutLaunch.CliArgs(["--launch", kind, "w", @"C:\a"]));
    [Fact] public void CliArgs_WrongCount_Null() => Assert.Null(ShortcutLaunch.CliArgs(["--launch", "terminal", "w"]));
    [Fact] public void Run_CliFails_ShowsItsError()
    {
        string? shown = null;
        var code = ShortcutLaunch.Run(["--launch", "terminal", "gone", @"C:\a"], _ => (1, "Unknown profile 'gone'. Known: work.\n"), s => shown = s);
        Assert.Equal(1, code); Assert.Equal("Unknown profile 'gone'. Known: work.", shown);
    }
    [Fact] public void Run_Broken_ShowsBrokenMessage_DoesNotRunCli()
    {
        var ran = false; string? shown = null;
        Assert.Equal(2, ShortcutLaunch.Run(["--launch", "x"], _ => { ran = true; return (0, ""); }, s => shown = s));
        Assert.False(ran); Assert.StartsWith("This shortcut is broken.", shown);
    }
    [Fact] public void Run_Success_ShowsNothing() =>
        Assert.Equal(0, ShortcutLaunch.Run(["--launch", "code", "w", @"C:\a"], _ => (0, ""), _ => Assert.Fail("no message")));

    [Fact] public void Finish_ExitedNonZero_PipeNeverCloses_ReturnsCodeAndTextSoFar()
    {
        var never = new TaskCompletionSource().Task;
        var (code, err) = ShortcutLaunch.Finish(Task.FromResult(true), () => 1, never, () => "Folder not found", TimeSpan.FromMilliseconds(50));
        Assert.Equal(1, code); Assert.Equal("Folder not found", err);
    }
    // A real process: cmd.exe writes to stderr and exits 3, through the same code the shortcut uses to run clauderoo.exe.
    [Fact] public void RunProcess_RealProcess_ReturnsExitCodeAndStderr()
    {
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        var (code, err) = ShortcutLaunch.RunProcess(cmd, ["/c", "echo oops 1>&2 & exit 3"]);
        Assert.Equal(3, code);
        Assert.Equal("oops", err.Trim());
    }
    [Fact] public void RunProcess_MissingExe_Explains()
    {
        var (code, err) = ShortcutLaunch.RunProcess(@"C:\nope\clauderoo.exe", ["run", "w", @"C:\a", "--tab"]);
        Assert.Equal(1, code); Assert.Contains("isn't installed properly", err);
    }

    [Fact] public void Finish_StillRunningAtLimit_IsNotAFailure() =>
        Assert.Equal((0, ""), ShortcutLaunch.Finish(Task.FromResult(false), () => 1, Task.CompletedTask, () => "x", TimeSpan.Zero));
}
