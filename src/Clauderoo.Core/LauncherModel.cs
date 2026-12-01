using System.Globalization;

namespace Clauderoo.Core;

/// <summary>A left-pane entry; <paramref name="Name"/> null means All profiles.</summary>
public record LauncherProfile(string? Name, string Title, string Detail);

public record LauncherRow(string Dir, string Profile, string Name, string Detail, string LastUsedLabel, bool Missing);

/// <summary>The folder launcher's lists, with no UI.</summary>
public static class LauncherModel
{
    public const string MissingLabel = "(missing)";

    /// <summary>All profiles, then each profile with a mapped folder, in config (profile manager) order.</summary>
    public static IReadOnlyList<LauncherProfile> Profiles(ClauderooConfig cfg, IReadOnlyDictionary<string, UsageReading> usage)
    {
        var folders = cfg.Folders ?? new();
        var mapped = folders.Values.ToHashSet(StringComparer.Ordinal);
        var n = folders.Count(kv => cfg.Profiles.ContainsKey(kv.Value));
        var list = new List<LauncherProfile> { new(null, "All profiles", $"{n} {(n == 1 ? "folder" : "folders")}") };
        foreach (var (name, entry) in cfg.Profiles)
        {
            if (!mapped.Contains(name)) continue;
            var provider = entry.Home ? Providers.Login : Providers.Of(entry);
            list.Add(new LauncherProfile(name, name, DetailOf(provider, name, usage)));
        }
        return list;
    }

    /// <summary>The saved filter if it is one of the profiles <see cref="Profiles"/> shows, else null (All profiles).</summary>
    public static string? ResolveFilter(ClauderooConfig cfg, string? filter) =>
        filter != null && cfg.Profiles.ContainsKey(filter) && (cfg.Folders ?? new()).ContainsValue(filter) ? filter : null;

    /// <summary>The LastUsed key for a folder: its normalized full path.</summary>
    public static string Key(string dir)
    {
        try { return FolderMap.Normalize(dir); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return dir; }
    }

    private static string DetailOf(string provider, string name, IReadOnlyDictionary<string, UsageReading> usage)
    {
        switch (provider)
        {
            case Providers.Vertex: return "Vertex AI";
            case Providers.ApiKey: return "API key";
            case Providers.Token: return "Claude token";
        }
        if (usage.TryGetValue(name, out var r))
        {
            var five = Pct(r, "5h", "5-hour");
            var seven = Pct(r, "7d", "7-day");
            if (five != null || seven != null) return $"5h {five ?? "-"} · 7d {seven ?? "-"}";
        }
        return "Claude login";
    }

    private static string? Pct(UsageReading r, params string[] names)
    {
        var w = r.Windows.FirstOrDefault(w => names.Contains(w.Name, StringComparer.OrdinalIgnoreCase));
        return w == null ? null : Math.Round(w.Percent, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%";
    }

    public static IReadOnlyList<LauncherRow> Rows(ClauderooConfig cfg, LauncherState state, string? profile, string search,
        DateTimeOffset now, Func<string, bool> dirExists)
    {
        var q = (search ?? "").Trim();
        var rows = new List<(LauncherRow Row, DateTimeOffset? Used)>();
        foreach (var (dir, prof) in cfg.Folders ?? new())
        {
            if (!cfg.Profiles.ContainsKey(prof)) continue;
            if (profile != null && !string.Equals(prof, profile, StringComparison.Ordinal)) continue;
            if (q.Length > 0
                && dir.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0
                && prof.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
            DateTimeOffset? used = state.LastUsed.TryGetValue(Key(dir), out var u) ? u : null;
            var missing = !dirExists(dir);
            var label = missing ? MissingLabel : used is { } t ? Ago(t, now) : "";
            rows.Add((new LauncherRow(dir, prof, NameOf(dir), $"{dir} · {prof}", label, missing), used));
        }
        return rows
            .OrderByDescending(r => r.Used.HasValue)
            .ThenByDescending(r => r.Used ?? DateTimeOffset.MinValue)
            .ThenBy(r => r.Row.Dir, StringComparer.OrdinalIgnoreCase)
            .Select(r => r.Row)
            .ToList();
    }

    private static string NameOf(string dir)
    {
        var t = dir.TrimEnd('\\', '/');
        var i = t.LastIndexOfAny(['\\', '/']);
        var name = i < 0 ? t : t[(i + 1)..];
        return name.Length == 0 ? dir : name;
    }

    public static string Ago(DateTimeOffset when, DateTimeOffset now)
    {
        var d = now - when;
        if (d < TimeSpan.FromMinutes(1)) return "just now";
        if (d < TimeSpan.FromHours(1)) return Plural((int)d.TotalMinutes, "minute");
        if (d < TimeSpan.FromDays(1)) return Plural((int)d.TotalHours, "hour");
        if (d < TimeSpan.FromDays(2)) return "yesterday";
        return Plural((int)d.TotalDays, "day");
    }

    private static string Plural(int n, string unit) => $"{n} {unit}{(n == 1 ? "" : "s")} ago";
}
