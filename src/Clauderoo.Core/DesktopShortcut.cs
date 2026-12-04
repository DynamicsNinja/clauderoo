using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Clauderoo.Core;

/// <summary>What a desktop shortcut starts.</summary>
public enum ShortcutKind { Terminal, VsCode }

/// <summary>The fields of a .lnk that clauderoo writes and reads back.</summary>
public sealed record ShortcutInfo(string Target, string Arguments, string WorkingDir, string IconPath, int IconIndex,
    string? AppUserModelId = null);

/// <summary>What a clauderoo shortcut opens: the fields of its <c>--launch</c> arguments.</summary>
public sealed record ShortcutSpec(ShortcutKind Kind, string Profile, string Dir, bool StartClaude = false,
    string? Previous = null, string? Terminal = null, string? Shell = null);

/// <summary>
/// Desktop shortcuts that start the tray exe with <c>--launch terminal|code &lt;profile&gt; &lt;dir&gt;</c>,
/// which opens Claude under that profile in that folder.
/// </summary>
public static class DesktopShortcut
{
    public const string LaunchArgument = "--launch";

    /// <summary>
    /// The taskbar identity (AppUserModelID) of a shortcut. Without one the launch takes the tray exe's identity, so the
    /// taskbar shows clauderoo as starting and switches to its open window, although the shortcut opens a terminal or
    /// VS Code and its own process has no window.
    /// </summary>
    public const string LaunchAppId = "DynamicsNinja.Clauderoo.Launch";

    /// <summary>
    /// The taskbar identity of one shortcut: <see cref="LaunchAppId"/> plus a hash of what it opens (kind, profile,
    /// folder, terminal, shell). The taskbar treats shortcuts with one identity as one app, so a shared id let only one
    /// clauderoo shortcut be pinned at a time (the next offered only "Unpin"); this one is stable, so rewriting a shortcut
    /// keeps its pin, and it never equals <see cref="TrayAppId"/>.
    /// </summary>
    public static string AppIdFor(ShortcutKind kind, string profile, string dir, string? terminal = null, string? shell = null)
    {
        var key = string.Join('\n', KindArgument(kind), profile,
            Path.TrimEndingDirectorySeparator(dir).ToUpperInvariant(), terminal ?? "", shell ?? "");
        var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return $"{LaunchAppId}.{Convert.ToHexString(hash, 0, 8)}";
    }

    /// <summary>
    /// The identity <see cref="AppIdFor"/> gave the shortcut that ran with these <c>--launch</c> arguments, so the
    /// launch shows on that shortcut's own taskbar button; <see cref="LaunchAppId"/> when they don't parse.
    /// </summary>
    public static string AppIdForLaunch(IReadOnlyList<string> args)
    {
        if (args.Count < 4 || !TryParseKind(args[1], out var kind)) return LaunchAppId;
        string? terminal = null, shell = null;
        for (var i = 4; i + 1 < args.Count; i++)
        {
            if (args[i] == TerminalChoice.TerminalFlag) terminal = args[i + 1];
            else if (args[i] == TerminalChoice.ShellFlag) shell = args[i + 1];
        }
        return AppIdFor(kind, args[2], args[3], kind == ShortcutKind.Terminal ? terminal : null,
            kind == ShortcutKind.Terminal ? shell : null);
    }

    /// <summary>The tray's own taskbar identity, set explicitly so it never matches a shortcut, old or new.</summary>
    public const string TrayAppId = "DynamicsNinja.Clauderoo";

    public static string KindArgument(ShortcutKind k) => k == ShortcutKind.VsCode ? "code" : "terminal";

    public static bool TryParseKind(string s, out ShortcutKind k)
    {
        if (string.Equals(s, "terminal", StringComparison.OrdinalIgnoreCase)) { k = ShortcutKind.Terminal; return true; }
        if (string.Equals(s, "code", StringComparison.OrdinalIgnoreCase)) { k = ShortcutKind.VsCode; return true; }
        k = default;
        return false;
    }

    /// <summary>Optional fifth argument of a VS Code shortcut: also start Claude in VS Code's terminal.</summary>
    public const string StartClaudeArgument = "--claude";

    /// <summary>Trailing argument that says what to do with the folder's latest conversation: last, ask or new.</summary>
    public const string PreviousArgument = "--previous";

    /// <summary>
    /// <paramref name="previous"/> (last, ask or new) is written only where Claude starts: always for Terminal, and for
    /// VS Code only with <paramref name="startClaude"/>. A Terminal shortcut also carries its own
    /// <paramref name="terminal"/> (wt|conhost) and <paramref name="shell"/> (cmd|pwsh|powershell) when given, so it
    /// keeps opening the terminal its icon shows even after the config changes; a shortcut without them (older ones)
    /// follows the config. Both or neither; anything else throws ArgumentException.
    /// </summary>
    public static IReadOnlyList<string> Arguments(ShortcutKind kind, string profile, string dir, bool startClaude = false,
        string? previous = null, string? terminal = null, string? shell = null)
    {
        previous = CheckPrevious(previous);
        CheckTerminal(terminal, shell);
        var claude = kind == ShortcutKind.VsCode && startClaude;
        List<string> args = [LaunchArgument, KindArgument(kind), profile, dir];
        if (claude) args.Add(StartClaudeArgument);
        if (kind == ShortcutKind.Terminal && terminal is not null)
            args.AddRange([TerminalChoice.TerminalFlag, terminal, TerminalChoice.ShellFlag, shell!]);
        if (previous is not null && (claude || kind == ShortcutKind.Terminal)) args.AddRange([PreviousArgument, previous]);
        return args;
    }

    /// <summary>
    /// The <see cref="ShortcutSpec"/> of a <c>--launch</c> command line (args[0] is --launch), or false when it is
    /// malformed. After the four fixed arguments: an optional --claude (VS Code only), an optional --terminal t --shell s
    /// (Terminal only; older shortcuts have none and follow the config), then an optional --previous mode (only where
    /// Claude starts). The one reader of the format: the launch and the shortcut list both use it.
    /// </summary>
    public static bool TryParse(IReadOnlyList<string> args, out ShortcutSpec spec)
    {
        spec = null!;
        if (args.Count < 4 || !string.Equals(args[0], LaunchArgument, StringComparison.OrdinalIgnoreCase)
            || !TryParseKind(args[1], out var kind))
            return false;
        var i = 4;
        var claude = false;
        if (i < args.Count && args[i] == StartClaudeArgument)
        {
            if (kind != ShortcutKind.VsCode) return false;
            claude = true;
            i++;
        }
        string? terminal = null, shell = null;
        if (i < args.Count && args[i] == TerminalChoice.TerminalFlag)
        {
            if (kind != ShortcutKind.Terminal || args.Count < i + 4 || !TerminalChoice.IsTerminal(args[i + 1])
                || args[i + 2] != TerminalChoice.ShellFlag || !TerminalChoice.IsShell(args[i + 3]))
                return false;
            (terminal, shell) = (args[i + 1], args[i + 3]);
            i += 4;
        }
        string? previous = null;
        if (i < args.Count)
        {
            if (args.Count - i != 2 || args[i] != PreviousArgument
                || !PreviousConversation.TryParse(args[i + 1], out var mode) || (kind == ShortcutKind.VsCode && !claude))
                return false;
            previous = PreviousConversation.Id(mode);
        }
        spec = new ShortcutSpec(kind, args[2], args[3], claude, previous, terminal, shell);
        return true;
    }

    /// <summary>A .lnk's argument string split as Windows splits a command line (CommandLineToArgvW).</summary>
    public static string[] SplitArguments(string arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments)) return [];
        var argv = CommandLineToArgvW("x.exe " + arguments, out var n);
        if (argv == IntPtr.Zero) return [];
        try
        {
            var result = new string[Math.Max(0, n - 1)];
            for (var i = 1; i < n; i++) result[i - 1] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size)) ?? "";
            return result;
        }
        finally { LocalFree(argv); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CommandLineToArgvW(string commandLine, out int count);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);

    /// <summary>What a shortcut opens, as its name starts: Terminal or VS Code.</summary>
    public static string KindName(ShortcutKind kind) => kind == ShortcutKind.VsCode ? "VS Code" : "Terminal";

    /// <summary>
    /// "Terminal · profile · folder" or "VS Code · profile · folder": every shortcut starts Claude, so the name says what
    /// it opens instead. A drive root (no folder name) uses the drive letter.
    /// </summary>
    public static string DefaultName(ShortcutKind kind, string profile, string dir)
    {
        var folder = Path.GetFileName(Path.TrimEndingDirectorySeparator(dir));
        if (string.IsNullOrEmpty(folder)) folder = dir.TrimEnd('\\', '/', ':');
        return $"{KindName(kind)} · {profile} · {folder}";
    }

    /// <summary>A name Windows accepts as a file name: invalid characters become '_', edge spaces and dots go.</summary>
    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name) sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        var s = sb.ToString().Trim(' ', '.');
        if (s.Length == 0) return "Claude";
        // Device names are reserved with or without an extension ("con", "con.txt"): "_" ends the name before any dot.
        var dot = s.IndexOf('.');
        var stem = (dot < 0 ? s : s[..dot]).TrimEnd(' ');
        return Reserved.Contains(stem) ? stem + "_" + s[stem.Length..] : s;
    }

    private static readonly HashSet<string> Reserved = new(
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).SelectMany(i => new[] { $"COM{i}", $"LPT{i}" })],
        StringComparer.OrdinalIgnoreCase);

    public static string PathFor(string desktopDir, string name) => Path.Combine(desktopDir, SafeFileName(name) + ".lnk");

    /// <summary>The running tray exe, else the installed one if present, else the one next to this program.</summary>
    public static string TrayExe() => TrayExe(Environment.ProcessPath,
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppContext.BaseDirectory);

    /// <summary>
    /// A dev build's shortcuts must start that build, not an older installed tray that has no --launch, so the running
    /// process wins when it is a clauderoow.exe (the CLI isn't, and falls back to the installed tray).
    /// </summary>
    public static string TrayExe(string? processPath, string localAppData, string baseDir) =>
        processPath is not null && string.Equals(Path.GetFileName(processPath), "clauderoow.exe", StringComparison.OrdinalIgnoreCase)
            ? processPath
            : AutoStart.ResolveExe(localAppData, Path.Combine(baseDir, "clauderoow.exe"));

    // last, ask or new (any case, written lower-case); a shortcut must never carry a mode `cr` would refuse.
    private static string? CheckPrevious(string? previous) =>
        previous is null ? null
        : PreviousConversation.TryParse(previous, out var mode) ? PreviousConversation.Id(mode)
        : throw new ArgumentException($"Unknown previous-conversation mode '{previous}' (expected last, ask or new).", nameof(previous));

    private static void CheckTerminal(string? terminal, string? shell)
    {
        if ((terminal is null) != (shell is null))
            throw new ArgumentException("A shortcut's terminal and shell are given together or not at all.");
        if (terminal is not null && !TerminalChoice.IsTerminal(terminal))
            throw new ArgumentException($"Unknown terminal '{terminal}' (expected wt or conhost).", nameof(terminal));
        if (shell is not null && !TerminalChoice.IsShell(shell))
            throw new ArgumentException($"Unknown shell '{shell}' (expected cmd, pwsh or powershell).", nameof(shell));
    }

    /// <param name="appId">
    /// The taskbar identity to give it; null for a new shortcut's own (<see cref="AppIdFor"/>). An edited shortcut keeps
    /// the one it has, so its taskbar pin stays attached to it.
    /// </param>
    public static void Write(string lnkPath, ShortcutKind kind, string profile, string dir, string trayExe,
        bool startClaude = false, string? iconPath = null, string? previous = null, string? terminal = null,
        string? shell = null, string? appId = null)
    {
        previous = CheckPrevious(previous); // before anything is created
        CheckTerminal(terminal, shell);
        object? link = null;
        try
        {
            var folder = Path.GetDirectoryName(lnkPath);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            link = CreateLink();
            var sl = (IShellLinkW)link;
            sl.SetPath(trayExe);
            sl.SetArguments(Launcher.WindowsCommandLine(Arguments(kind, profile, dir, startClaude, previous, terminal, shell)));
            // Explorer itself refuses a missing or offline "Start in" folder before clauderoow runs; the temp-dir fallback in
            // ShortcutLaunch.RunProcess covers launches that don't go through Explorer.
            sl.SetWorkingDirectory(dir);
            sl.SetIconLocation(iconPath ?? trayExe, 0);
            sl.SetDescription($"Start Claude as {profile} in {dir}");
            SetAppId((IPropertyStore)link, appId ?? AppIdFor(kind, profile, dir,
                kind == ShortcutKind.Terminal ? terminal : null, kind == ShortcutKind.Terminal ? shell : null));
            ((IPersistFile)link).Save(lnkPath, true);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or InvalidCastException
                                      or ArgumentException)
        {
            throw new ClauderooException($"Couldn't create the shortcut: {e.Message}");
        }
        finally { if (link is not null) Marshal.FinalReleaseComObject(link); }
    }

    public static ShortcutInfo Read(string lnkPath)
    {
        object? link = null;
        try
        {
            link = CreateLink();
            ((IPersistFile)link).Load(lnkPath, 0);
            var sl = (IShellLinkW)link;
            var sb = new StringBuilder(MaxPath);
            sl.GetPath(sb, sb.Capacity, IntPtr.Zero, SLGP_RAWPATH);
            var target = sb.ToString();
            sb.Clear(); sl.GetArguments(sb, sb.Capacity);
            var args = sb.ToString();
            sb.Clear(); sl.GetWorkingDirectory(sb, sb.Capacity);
            var wd = sb.ToString();
            sb.Clear(); sl.GetIconLocation(sb, sb.Capacity, out var idx);
            return new ShortcutInfo(target, args, wd, sb.ToString(), idx, GetAppId((IPropertyStore)link));
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or InvalidCastException)
        {
            throw new ClauderooException($"Couldn't read the shortcut: {e.Message}");
        }
        finally { if (link is not null) Marshal.FinalReleaseComObject(link); }
    }

    private static void SetAppId(IPropertyStore store, string id)
    {
        var key = AppIdKey;
        var v = new PropVariant { vt = VT_LPWSTR, p = Marshal.StringToCoTaskMemUni(id) };
        try
        {
            store.SetValue(ref key, ref v);
            store.Commit();
        }
        finally { PropVariantClear(ref v); }
    }

    private static string? GetAppId(IPropertyStore store)
    {
        var key = AppIdKey;
        store.GetValue(ref key, out var v);
        try { return v.vt == VT_LPWSTR ? Marshal.PtrToStringUni(v.p) : null; }
        finally { PropVariantClear(ref v); }
    }

    // PKEY_AppUserModel_ID
    private static readonly PropertyKey AppIdKey = new() { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };
    private const ushort VT_LPWSTR = 31;

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid fmtid; public uint pid; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort vt;
        public ushort r1, r2, r3;
        public IntPtr p;
        public IntPtr p2;
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint cProps);
        void GetAt(uint iProp, out PropertyKey pkey);
        void GetValue(ref PropertyKey key, out PropVariant pv);
        void SetValue(ref PropertyKey key, ref PropVariant pv);
        void Commit();
    }

    private const int SLGP_RAWPATH = 4;
    private const int MaxPath = 32768; // the long-path maximum, for the path, arguments and working directory

    private static object CreateLink() =>
        Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"))
            ?? throw new COMException("The shell link class isn't available"))
        ?? throw new COMException("Couldn't create a shell link");

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
