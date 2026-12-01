using System.Diagnostics;
using Clauderoo.Core;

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
        if (args.Length != 4 || !string.Equals(args[0], DesktopShortcut.LaunchArgument, StringComparison.OrdinalIgnoreCase)
            || !DesktopShortcut.TryParseKind(args[1], out var kind))
            return null;
        return kind == ShortcutKind.Terminal ? ["run", args[2], args[3], "--tab"] : ["code", args[2], args[3]];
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
        s => MessageBox.Show(s, "clauderoo", MessageBoxButtons.OK, MessageBoxIcon.Warning));

    private static (int Code, string Err) RunCliHidden(IReadOnlyList<string> cliArgs)
    {
        var exe = HelperExePath.Resolve();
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
            return Finish(exited, () => p.ExitCode, errEof.Task, () => { lock (err) return err.ToString(); }, TimeSpan.FromSeconds(2));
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
