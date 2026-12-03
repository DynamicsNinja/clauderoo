using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>
/// A profile's tile in the flyout. <paramref name="Colour"/> is its avatar colour (its Windows Terminal tab colour);
/// <paramref name="Running"/> is the number of sessions running; <paramref name="FiveHour"/> and
/// <paramref name="SevenDay"/> are its usage in percent, null when there's no reading (or it isn't tracked).
/// </summary>
internal sealed record Tile(string Name, string Colour, string Subline, bool IsDefault, int Running,
    double? FiveHour, double? SevenDay)
{
    /// <summary>The tile's tooltip: its usage rows with reset times, or why there's no usage (the old submenu's rows).</summary>
    public string? Details { get; init; }
}

/// <summary>
/// The flyout's status banner, shown in a problem or setup state. Each action's text is the menu's (with an
/// &amp; access key), so the banner offers what the menu offers in that state.
/// </summary>
internal sealed record Banner(string Headline, string Detail, IReadOnlyList<(string Text, Action Run)> Actions);

/// <summary>What a search hit starts: a profile, or a mapped folder under its profile.</summary>
internal enum SearchHitKind { Profile, Folder }

/// <summary>A search result: <paramref name="Dir"/> is set for a folder.</summary>
internal sealed record SearchHit(SearchHitKind Kind, string Title, string Detail, string Profile, string? Dir);

/// <summary>An item of a tile's ⋯ menu; a null <paramref name="Run"/> is a separator.</summary>
internal sealed record TileMenuItem(string Text, Action? Run, bool Enabled = true, bool KeepsOpen = false)
{
    public bool IsSeparator => Run == null;
}

/// <summary>
/// What the tray flyout shows, with no UI: the status line, a banner in a problem or setup state, one tile per
/// profile (the default first), the setup card when there are no profiles, and the search over profiles and folders.
/// </summary>
internal sealed class TrayFlyoutModel
{
    private readonly TrayMenuState _s;
    private readonly TrayMenuActions _a;
    private readonly Lazy<LauncherState> _launcher;
    private readonly Func<string, bool> _dirExists;

    private TrayFlyoutModel(TrayMenuState s, TrayMenuActions a, Func<LauncherState>? launcher, Func<string, bool>? dirExists)
    {
        _s = s;
        _a = a;
        _dirExists = dirExists ?? (_ => true);
        _launcher = new Lazy<LauncherState>(launcher ?? (() => new LauncherState()));
        Tiles = s.Fallback != null ? [] : MakeTiles(s);
        Banner = MakeBanner(s, a);
    }

    public IReadOnlyList<Tile> Tiles { get; }
    public Banner? Banner { get; }

    /// <summary>No profiles to show and nothing wrong with the settings: the card that offers a first profile.</summary>
    public bool ShowsSetupCard => Tiles.Count == 0 && _s.Fallback == null;

    /// <summary>
    /// The status line: "clauderoo · all good", "clauderoo · 2 problems", or "clauderoo" alone when a card below says
    /// what's wrong or what to do (the settings banner, the setup card; audit A-13).
    /// </summary>
    public string Status => _s.Fallback != null ? "clauderoo"
        : _s.Problems.Count > 0 ? "clauderoo · " + TrayText.Problems(_s.Problems.Count)
        : ShowsSetupCard ? "clauderoo"
        : "clauderoo · all good";

    /// <summary>The status dot: Ok, Warn (problems the tray can fix) or Bad (one it can't, or no settings).</summary>
    public UsageLevel StatusLevel => _s.Fallback != null || _s.Problems.Any(TrayText.IsSevere) ? UsageLevel.High
        : _s.Problems.Count > 0 ? UsageLevel.Warn
        : UsageLevel.Ok;

    /// <summary>Refresh usage is offered (a Claude-login profile exists); its label says how old the numbers are.</summary>
    public bool CanRefreshUsage => _s.Fallback == null && _s.Profiles.Any(TrayMenuState.TracksUsage);

    /// <summary>"12:34" for the newest reading, or null.</summary>
    public string? UsageAsOf => _s.Usage is { Count: > 0 } u
        ? u.Values.Max(r => r.FetchedAt).ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)
        : null;

    /// <summary>A newer clauderoo: "&amp;Update to v1.2.0", or null.</summary>
    public string? UpdateText => _s.UpdateVersion is { } v ? TrayText.UpdateItem(v) : null;

    /// <summary>Messages kept for the Problems window, offered when there are no problems (as the menu did).</summary>
    public bool ShowsRecentMessages => _s.Problems.Count == 0 && _s.Fallback == null && _s.RecentCount > 0;

    /// <summary>The folder launcher's hotkey, shown on the Folders button.</summary>
    public string? LauncherHotkey => _s.LauncherHotkey;

    /// <summary>Where a usage bar turns amber: the auto-switch threshold while it's on, else 70 %.</summary>
    public int WarnFrom => TrayText.WarnThreshold(_s.AutoSwitch);

    /// <summary>The settings are fine: the footer and the search work.</summary>
    public bool Ready => _s.Fallback == null;

    /// <param name="launcher">The launcher's state (last-used times), loaded on the first search.</param>
    /// <param name="dirExists">Whether a mapped folder exists (<see cref="FolderChecks.Exists"/>); missing ones aren't listed.</param>
    public static TrayFlyoutModel From(TrayMenuState s, TrayMenuActions? a = null, Func<LauncherState>? launcher = null,
        Func<string, bool>? dirExists = null) =>
        new(s, a ?? new TrayMenuActions(), launcher, dirExists);

    private static IReadOnlyList<Tile> MakeTiles(TrayMenuState s)
    {
        var def = s.Profiles.FirstOrDefault(p => p.IsDefault);
        var ordered = def == null ? s.Profiles : [def, .. s.Profiles.Where(p => p != def)];
        return ordered.Select(p => MakeTile(p, s)).ToList();
    }

    private static Tile MakeTile(ProfileInfo p, TrayMenuState s)
    {
        var running = s.Running.GetValueOrDefault(p.Name);
        var tracked = TrayMenuState.TracksUsage(p);
        var signedOut = TrayText.IsSignedOut(p);
        var reading = tracked && !signedOut ? s.Usage?.GetValueOrDefault(p.Name) : null;
        var five = reading?.Windows.FirstOrDefault(w => w.Name == "5h");
        var seven = reading?.Windows.FirstOrDefault(w => w.Name == "7d");
        var subline = running > 0
            ? TrayText.Plural(running, "running", "running")
              + (five?.ResetsAt is { } at ? " · resets " + TrayText.UsageTime(at, Now(s)) : "")
            : TrayText.Describe(p);
        IReadOnlyList<string> rows = TrayText.UsageNotTrackedFor(p) is { } notTracked ? [notTracked]
            : signedOut ? [] : TrayText.UsageRows(reading, tracked ? s.UsageResults?.GetValueOrDefault(p.Name) : null, Now(s));
        var details = string.Join("\n", new[] { TrayText.Describe(p) }.Concat(running > 0 ? [TrayText.Running(running)] : []).Concat(rows));
        return new Tile(p.Name, WtFragment.TabColor(p.Name), subline, p.IsDefault, running, five?.Percent, seven?.Percent)
        {
            Details = details,
        };
    }

    private static DateTimeOffset Now(TrayMenuState s) => s.Now == default ? DateTimeOffset.Now : s.Now;

    private static Banner? MakeBanner(TrayMenuState s, TrayMenuActions a)
    {
        if (s.Fallback is { } f)
            return new Banner(f.Headline, f.Detail,
                TrayMenu.FallbackActions(f.Issue, a).Select(x => (x.Text, x.Run)).ToList());
        if (s.Problems.Count == 0) return null;
        var detail = s.Problems.Count == 1
            ? s.Problems[0].Title + (s.Problems[0].Profile is { Length: > 0 } who ? $" ({who})" : "")
            : "Open them to see what to do.";
        return new Banner(TrayText.Problems(s.Problems.Count) + (s.Problems.Count == 1 ? " needs" : " need") + " attention",
            detail, [("&Show problems…", a.ShowProblems)]);
    }

    /// <summary>
    /// Profiles whose name contains <paramref name="query"/> (those that start with it first), then the mapped
    /// folders the folder launcher matches (by path or profile, most recently used first). Empty for an empty query.
    /// </summary>
    public IReadOnlyList<SearchHit> Search(string query)
    {
        var q = (query ?? "").Trim();
        if (q.Length == 0 || _s.Fallback != null) return [];
        var hits = new List<SearchHit>();
        hits.AddRange(Tiles
            .Where(t => t.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(t => t.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase))
            .Select(t => new SearchHit(SearchHitKind.Profile, t.Name, t.Subline, t.Name, null)));
        if (_s.Config is { } cfg)
        {
            // The cached answers (FolderChecks): the flyout never waits on a folder (a dead share could stall it).
            foreach (var row in LauncherModel.Rows(cfg, _launcher.Value, null, q, Now(_s), _dirExists))
                if (!row.Missing) hits.Add(new SearchHit(SearchHitKind.Folder, row.Name, row.Detail, row.Profile, row.Dir));
        }
        return hits;
    }

    /// <summary>
    /// What Enter in the search box starts: the top search hit, or the default profile when the box is empty. Null
    /// when there's nothing to start (an empty box and no default).
    /// </summary>
    public SearchHit? TopMatch(string query)
    {
        if ((query ?? "").Trim().Length == 0)
            return Tiles.FirstOrDefault(t => t.IsDefault) is { } t ? new SearchHit(SearchHitKind.Profile, t.Name, t.Subline, t.Name, null) : null;
        return Search(query!).FirstOrDefault();
    }

    /// <summary>Starts <paramref name="hit"/>: a profile's session, or a session in the folder under its profile.</summary>
    public void Run(SearchHit hit)
    {
        if (hit.Kind == SearchHitKind.Folder && hit.Dir is { } dir) _a.StartFolder(hit.Profile, dir);
        else _a.Start(hit.Profile);
    }

    /// <summary>
    /// The tile's ⋯ menu: Start session, Start isolated session, Start in folder…, Open in VS Code…, Set as default
    /// (disabled on the default; it keeps the flyout open, and the tile moves when it's saved), then Profile settings….
    /// </summary>
    public IReadOnlyList<TileMenuItem> TileMenu(Tile t)
    {
        var name = t.Name;
        return
        [
            new("&Start session", () => _a.Start(name)),
            new("Start &isolated session", () => _a.StartIsolated(name)),
            new("Start in &folder…", () => _a.StartInFolder(name)),
            new("Open in &VS Code…", () => _a.OpenInCode(name)),
            new(t.IsDefault ? "Already the default" : "Set as &default", () => _a.SetDefault(name), Enabled: !t.IsDefault, KeepsOpen: true),
            new("", null),
            new("Profile &settings…", () => _a.ProfileSettings(name)),
        ];
    }

    /// <summary>
    /// Everything the flyout shows (but the "as of" time): the status, banner, tiles (names, sublines with the reset
    /// times, running counts, usage percentages, details), setup card, buttons and hotkey. Equal keys look the same, so
    /// the tray doesn't bind again for a poll that brought the same numbers.
    /// </summary>
    public string ShownKey => string.Join("\n",
        new[]
        {
            Status, StatusLevel.ToString(), Ready.ToString(), ShowsSetupCard.ToString(), CanRefreshUsage.ToString(),
            UpdateText ?? "", ShowsRecentMessages.ToString(), LauncherHotkey ?? "", WarnFrom.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Banner is { } b ? b.Headline + "|" + b.Detail + "|" + string.Join("|", b.Actions.Select(x => x.Text)) : "",
        }.Concat(Tiles.Select(t => t.ToString())));

    /// <summary>The actions behind the flyout's buttons.</summary>
    public TrayMenuActions Actions => _a;
}
