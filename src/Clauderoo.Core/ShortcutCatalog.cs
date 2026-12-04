namespace Clauderoo.Core;

/// <summary>Where clauderoo's shortcuts live: the desktop, the taskbar's pins, and the Start menu folder pinning uses.</summary>
public sealed record ShortcutLocations(string Desktop, string Taskbar, string StartMenu)
{
    public static ShortcutLocations ForCurrentUser()
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return new(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Path.Combine(roaming, @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"),
            Path.Combine(roaming, @"Microsoft\Windows\Start Menu\Programs\clauderoo"));
    }
}

/// <summary>
/// One clauderoo shortcut, wherever its copies are: on the desktop, pinned to the taskbar (the taskbar keeps its own copy
/// of a pinned .lnk), or both. Copies are told apart from other shortcuts by their taskbar identity.
/// </summary>
public sealed record ShortcutEntry(string AppId, ShortcutSpec Spec, string Name, string IconPath, string? DesktopPath,
    string? TaskbarPath)
{
    public bool OnDesktop => DesktopPath is not null;
    public bool Pinned => TaskbarPath is not null;

    /// <summary>Every copy, desktop first.</summary>
    public IEnumerable<string> Paths => new[] { DesktopPath, TaskbarPath }.OfType<string>();

    /// <summary>"Terminal, pinned" / "VS Code, on the desktop": what the folder list says about it.</summary>
    public string Summary =>
        DesktopShortcut.KindName(Spec.Kind) + ", " + (OnDesktop && Pinned ? "desktop and taskbar" : Pinned ? "taskbar" : "desktop");
}

/// <summary>Finds clauderoo's shortcuts (a .lnk that starts clauderoow.exe with <c>--launch</c>) and groups their copies.</summary>
public static class ShortcutCatalog
{
    /// <summary>
    /// The shortcuts on the desktop and the taskbar. Copies with one per-shortcut identity are one shortcut (the
    /// desktop copy names it); a shortcut from before identities were per shortcut stands alone, copy by copy.
    /// Unreadable or foreign .lnk files are skipped.
    /// </summary>
    public static IReadOnlyList<ShortcutEntry> Scan(ShortcutLocations at)
    {
        var found = new List<(string Path, bool Desktop, ShortcutInfo Info, ShortcutSpec Spec)>();
        foreach (var (dir, desktop) in new[] { (at.Desktop, true), (at.Taskbar, false) })
            foreach (var lnk in SafeFiles(dir))
                if (TryRead(lnk) is { } r) found.Add((lnk, desktop, r.Info, r.Spec));

        var entries = new List<ShortcutEntry>();
        foreach (var group in found.GroupBy(f => IsOwnId(f.Info.AppUserModelId) ? f.Info.AppUserModelId! : f.Path,
                     StringComparer.OrdinalIgnoreCase))
        {
            var desktop = group.FirstOrDefault(f => f.Desktop);
            var taskbar = group.FirstOrDefault(f => !f.Desktop);
            var main = desktop.Path is not null ? desktop : taskbar;
            entries.Add(new ShortcutEntry(group.Key, main.Spec, Path.GetFileNameWithoutExtension(main.Path),
                main.Info.IconPath, desktop.Path, taskbar.Path));
        }
        return entries;
    }

    /// <summary>The shortcuts that open <paramref name="dir"/> for <paramref name="profile"/>.</summary>
    public static IEnumerable<ShortcutEntry> For(IEnumerable<ShortcutEntry> all, string profile, string dir) =>
        all.Where(e => string.Equals(e.Spec.Profile, profile, StringComparison.OrdinalIgnoreCase)
                       && string.Equals(Path.TrimEndingDirectorySeparator(e.Spec.Dir), Path.TrimEndingDirectorySeparator(dir),
                           StringComparison.OrdinalIgnoreCase));

    private static bool IsOwnId(string? id) =>
        id is not null && id.StartsWith(DesktopShortcut.LaunchAppId + ".", StringComparison.Ordinal);

    private static (ShortcutInfo Info, ShortcutSpec Spec)? TryRead(string lnk)
    {
        try
        {
            var info = DesktopShortcut.Read(lnk);
            if (!string.Equals(Path.GetFileName(info.Target), "clauderoow.exe", StringComparison.OrdinalIgnoreCase)) return null;
            return DesktopShortcut.TryParse(DesktopShortcut.SplitArguments(info.Arguments), out var spec) ? (info, spec) : null;
        }
        catch (ClauderooException) { return null; }
    }

    private static IEnumerable<string> SafeFiles(string dir)
    {
        try { return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.lnk") : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }
}
