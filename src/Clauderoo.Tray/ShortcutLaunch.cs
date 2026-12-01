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
            var o = p.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            p.WaitForExit();
            Task.WaitAll(o, e);
            return (p.ExitCode, e.Result);
        }
        catch (System.ComponentModel.Win32Exception ex) { return (1, ex.Message); }
    }
}
