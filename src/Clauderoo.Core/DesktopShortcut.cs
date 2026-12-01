using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Clauderoo.Core;

/// <summary>What a desktop shortcut starts.</summary>
public enum ShortcutKind { Terminal, VsCode }

/// <summary>The fields of a .lnk that clauderoo writes and reads back.</summary>
public sealed record ShortcutInfo(string Target, string Arguments, string WorkingDir, string IconPath, int IconIndex);

/// <summary>
/// Desktop shortcuts that start the tray exe with <c>--launch terminal|code &lt;profile&gt; &lt;dir&gt;</c>,
/// which opens Claude under that profile in that folder.
/// </summary>
public static class DesktopShortcut
{
    public const string LaunchArgument = "--launch";

    public static string KindArgument(ShortcutKind k) => k == ShortcutKind.VsCode ? "code" : "terminal";

    public static bool TryParseKind(string s, out ShortcutKind k)
    {
        if (string.Equals(s, "terminal", StringComparison.OrdinalIgnoreCase)) { k = ShortcutKind.Terminal; return true; }
        if (string.Equals(s, "code", StringComparison.OrdinalIgnoreCase)) { k = ShortcutKind.VsCode; return true; }
        k = default;
        return false;
    }

    public static IReadOnlyList<string> Arguments(ShortcutKind kind, string profile, string dir) =>
        [LaunchArgument, KindArgument(kind), profile, dir];

    /// <summary>"Claude · profile · folder"; a drive root (no folder name) uses the drive letter.</summary>
    public static string DefaultName(string profile, string dir)
    {
        var folder = Path.GetFileName(Path.TrimEndingDirectorySeparator(dir));
        if (string.IsNullOrEmpty(folder)) folder = dir.TrimEnd('\\', '/', ':');
        return $"Claude · {profile} · {folder}";
    }

    /// <summary>A name Windows accepts as a file name: invalid characters become '_', edge spaces and dots go.</summary>
    public static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (var c in name) sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        var s = sb.ToString().Trim(' ', '.');
        return s.Length == 0 ? "Claude" : s;
    }

    public static string PathFor(string desktopDir, string name) => Path.Combine(desktopDir, SafeFileName(name) + ".lnk");

    /// <summary>The installed tray exe if present, otherwise the one next to this program.</summary>
    public static string TrayExe() => AutoStart.ResolveExe(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Path.Combine(AppContext.BaseDirectory, "clauderoow.exe"));

    public static void Write(string lnkPath, ShortcutKind kind, string profile, string dir, string trayExe)
    {
        object? link = null;
        try
        {
            var folder = Path.GetDirectoryName(lnkPath);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
            link = CreateLink();
            var sl = (IShellLinkW)link;
            sl.SetPath(trayExe);
            sl.SetArguments(Launcher.WindowsCommandLine(Arguments(kind, profile, dir)));
            sl.SetWorkingDirectory(dir);
            sl.SetIconLocation(trayExe, 0);
            sl.SetDescription($"Start Claude as {profile} in {dir}");
            ((IPersistFile)link).Save(lnkPath, true);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or InvalidCastException)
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
            var sb = new StringBuilder(1024);
            sl.GetPath(sb, sb.Capacity, IntPtr.Zero, SLGP_RAWPATH);
            var target = sb.ToString();
            sb.Clear(); sl.GetArguments(sb, sb.Capacity);
            var args = sb.ToString();
            sb.Clear(); sl.GetWorkingDirectory(sb, sb.Capacity);
            var wd = sb.ToString();
            sb.Clear(); sl.GetIconLocation(sb, sb.Capacity, out var idx);
            return new ShortcutInfo(target, args, wd, sb.ToString(), idx);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or InvalidCastException)
        {
            throw new ClauderooException($"Couldn't read the shortcut: {e.Message}");
        }
        finally { if (link is not null) Marshal.FinalReleaseComObject(link); }
    }

    private const int SLGP_RAWPATH = 4;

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
