using System.Diagnostics;
using Clauderoo.Core;
using ThemedMessage = Clauderoo.Tray.Themed.Message;

namespace Clauderoo.Tray;

/// <summary>
/// Handles `clauderoow.exe --launch terminal|code &lt;profile&gt; &lt;dir&gt;` (what a desktop shortcut runs): starts the
/// CLI with no console window and shows its error, if any, in a message box.
/// </summary>
internal static class ShortcutLaunch
{
    private const string BrokenText = "This shortcut is broken. Make it again from the profile manager's Folders tab.";
    private const string FailedText = "Claude couldn't be started.";

    /// <summary>The CLI arguments for a --launch command line, or null when it is malformed.</summary>
    internal static IReadOnlyList<string>? CliArgs(string[] args)
    {
        if (args.Length < 4 || !string.Equals(args[0], DesktopShortcut.LaunchArgument, StringComparison.OrdinalIgnoreCase)
            || !DesktopShortcut.TryParseKind(args[1], out var kind))
            return null;
        // After the four fixed arguments: an optional --claude (VS Code only), then an optional --previous <mode>.
        var i = 4;
        var claude = false;
        if (i < args.Length && args[i] == DesktopShortcut.StartClaudeArgument)
        {
            if (kind != ShortcutKind.VsCode) return null;
            claude = true;
            i++;
        }
        string[] previous = [];
        if (i < args.Length)
        {
            // Only a shortcut that starts Claude may say what to do with the previous conversation.
            if (args.Length - i != 2 || args[i] != DesktopShortcut.PreviousArgument
                || !PreviousConversation.TryParse(args[i + 1], out var mode) || (kind == ShortcutKind.VsCode && !claude))
                return null;
            previous = [DesktopShortcut.PreviousArgument, PreviousConversation.Id(mode)];
        }
        List<string> cli = kind == ShortcutKind.Terminal ? ["run", args[2], args[3], "--tab"] : ["code", args[2], args[3]];
        if (claude) cli.Add(DesktopShortcut.StartClaudeArgument);
        cli.AddRange(previous);
        return cli;
    }

    internal static int Run(string[] args, Func<IReadOnlyList<string>, (int Code, string Err)> runCli, Action<string> showError)
    {
        var cli = CliArgs(args);
        if (cli is null) { showError(BrokenText); return 2; }
        var (code, err) = runCli(cli);
        if (code == 0) return 0;
        var text = err.Trim();
        showError(text.Length > 0 ? text : FailedText);
        return 1;
    }

    /// <summary>Production entry point: clauderoo.exe hidden, pipes drained.</summary>
    internal static int RunHidden(string[] args) => Run(args, RunCliHidden,
        s =>
        {
            Program.StartWpf(ClauderooPaths.ForCurrentUser()); // the saved theme, as the tray's windows have it
            ThemedMessage.Show(null, s, "clauderoo", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        });

    /// <summary>Runs the CLI (clauderoo.exe) hidden; shared by desktop shortcuts and the folder launcher.</summary>
    internal static (int Code, string Err) RunCliHidden(IReadOnlyList<string> cliArgs) =>
        RunProcess(HelperExePath.Resolve(), cliArgs);

    /// <summary>Runs <paramref name="exe"/> with no window and returns its exit code and stderr (see <see cref="Finish"/>).</summary>
    internal static (int Code, string Err) RunProcess(string exe, IReadOnlyList<string> cliArgs)
    {
        if (!File.Exists(exe)) return (1, "clauderoo isn't installed properly — reinstall it.");
        var dir = cliArgs.Count > 2 ? cliArgs[2] : "";
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Directory.Exists(dir) ? dir : Path.GetTempPath(),
        };
        foreach (var a in cliArgs) psi.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(psi);
            if (p == null) return (1, "");
            // Drained so the child never blocks on a full pipe. Stderr is collected as it arrives: an editor or terminal the
            // CLI starts inherits these pipes and may hold them open long after the CLI has exited.
            var err = new System.Text.StringBuilder();
            p.OutputDataReceived += (_, _) => { };
            var errEof = new TaskCompletionSource();
            p.ErrorDataReceived += (_, ev) =>
            {
                if (ev.Data == null) errEof.TrySetResult();
                else lock (err) err.AppendLine(ev.Data);
            };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            // WaitForExit(ms) returns when the process exits; only the no-argument form also waits for the pipes to close.
            var exited = Task.Run(() => p.WaitForExit(30_000));
            var result = Finish(exited, () => p.ExitCode, errEof.Task, () => { lock (err) return err.ToString(); }, TimeSpan.FromSeconds(2));
            if (!exited.Result)
            {
                // Still running at the limit: the tray exits and the CLI may keep writing to the inherited pipes. That is
                // harmless: a write to a pipe whose reader is gone just fails in the CLI, and nothing here waits for it.
                // Stop the async reads first so no event fires into a disposed Process.
                try { p.CancelOutputRead(); p.CancelErrorRead(); } catch (InvalidOperationException) { }
            }
            return result;
        }
        catch (System.ComponentModel.Win32Exception ex) { return (1, ex.Message); }
    }

    /// <summary>
    /// `exited` yields false when the CLI is still running at its limit: that hasn't failed, so (0, ""). Once it has exited
    /// the pipes get `drainLimit` to close (a child the CLI started may hold them open); the exit code is returned either
    /// way, with the stderr seen so far.
    /// </summary>
    internal static (int Code, string Err) Finish(Task<bool> exited, Func<int> exitCode, Task pipesClosed,
                                                  Func<string> stderrSoFar, TimeSpan drainLimit)
    {
        if (!exited.Result) return (0, "");
        var code = exitCode();
        if (code == 0) return (0, "");
        pipesClosed.Wait(drainLimit);
        return (code, stderrSoFar());
    }
}
