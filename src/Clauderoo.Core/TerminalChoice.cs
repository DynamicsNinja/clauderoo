namespace Clauderoo.Core;

/// <summary>
/// Where new sessions open (<see cref="ClauderooConfig.Terminal"/>) and which shell hosts them
/// (<see cref="ClauderooConfig.Shell"/>). An unknown value in a hand-edited config falls back to the default.
/// </summary>
public static class TerminalChoice
{
    /// <summary>Windows Terminal; falls back to a console window when wt.exe isn't on PATH.</summary>
    public const string Wt = "wt";
    /// <summary>Always a classic console window.</summary>
    public const string Conhost = "conhost";

    public const string Cmd = "cmd";
    /// <summary>PowerShell 7 (pwsh.exe).</summary>
    public const string Pwsh = "pwsh";
    /// <summary>Windows PowerShell 5.1 (powershell.exe).</summary>
    public const string PowerShell = "powershell";

    public static IReadOnlyList<string> Terminals { get; } = [Wt, Conhost];
    public static IReadOnlyList<string> Shells { get; } = [Cmd, Pwsh, PowerShell];

    public static string TerminalOf(ClauderooConfig cfg) => Terminals.Contains(cfg.Terminal) ? cfg.Terminal : Wt;
    public static string ShellOf(ClauderooConfig cfg) => cfg.Shell is { } s && Shells.Contains(s) ? s : Cmd;

    /// <summary>
    /// `run --tab` flags (and a Terminal shortcut's arguments) that override <see cref="ClauderooConfig.Terminal"/> and
    /// <see cref="ClauderooConfig.Shell"/> for one launch, so a shortcut always opens the terminal it was made for.
    /// </summary>
    public const string TerminalFlag = "--terminal";
    public const string ShellFlag = "--shell";

    public static bool IsTerminal(string? s) => s is not null && Terminals.Contains(s);
    public static bool IsShell(string? s) => s is not null && Shells.Contains(s);

    /// <summary>A terminal and shell a shortcut can open, with the label the shortcut dialog shows for it.</summary>
    public sealed record Option(string Terminal, string Shell)
    {
        public string Label => $"{(Terminal == Conhost ? "Console window" : "Windows Terminal")} · {ShellName(Shell)}";
    }

    /// <summary>
    /// The terminal and shell pairs installed here, so a shortcut can't be made for one that fails to start: Windows
    /// Terminal only when wt.exe is found (the console window is part of Windows), Command Prompt always, and each
    /// PowerShell only when its exe is on PATH. Windows Terminal first, then the console window; shells in
    /// <see cref="Shells"/> order.
    /// </summary>
    public static IReadOnlyList<Option> Available(bool wtAvailable, Func<string, bool>? onPath = null)
    {
        onPath ??= OnPath;
        var shells = Shells.Where(s => s == Cmd || onPath(ShellExe(s))).ToList();
        return (wtAvailable ? new[] { Wt, Conhost } : [Conhost])
            .SelectMany(t => shells.Select(s => new Option(t, s))).ToList();
    }

    /// <summary>The config's terminal and shell when they are among <paramref name="options"/>, else the first option.</summary>
    public static Option Preferred(ClauderooConfig cfg, IReadOnlyList<Option> options)
    {
        var shell = ShellOf(cfg);
        return options.FirstOrDefault(o => o.Terminal == TerminalOf(cfg) && o.Shell == shell)
            ?? options.FirstOrDefault(o => o.Shell == shell)
            ?? options[0];
    }

    public static bool IsPowerShell(string shell) => shell is Pwsh or PowerShell;

    /// <summary>The shell's exe, as found on PATH.</summary>
    public static string ShellExe(string shell) => shell switch
    {
        Pwsh => "pwsh.exe",
        PowerShell => "powershell.exe",
        _ => "cmd.exe",
    };

    public static string TerminalName(string terminal) => terminal == Conhost ? "a console window" : "Windows Terminal";

    public static string ShellName(string shell) => shell switch
    {
        Pwsh => "PowerShell 7",
        PowerShell => "Windows PowerShell",
        _ => "Command Prompt",
    };

    /// <summary>True when <paramref name="exe"/> is in one of the PATH folders.</summary>
    public static bool OnPath(string exe)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var d in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try { if (File.Exists(Path.Combine(d.Trim('"'), exe))) return true; }
            catch (ArgumentException) { }
        }
        return false;
    }
}
