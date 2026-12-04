using System.Text.Json;

namespace Clauderoo.Core;

public record ProfileInfo(string Name, bool IsHome, bool IsDefault, string? Email,
    IReadOnlyList<string> Overrides, string Dir, string Provider = Providers.Login, string? ProviderDetail = null,
    string? StartDir = null,
    IReadOnlyList<string>? Exclude = null);

public record StatusReport(string? DefaultProfile, string? UserEnvValue, bool EnvMatchesDefault,
    IReadOnlyList<string> Problems);

public partial class ProfileManager
{
    private readonly ClauderooPaths paths;
    private readonly IEnvStore env;
    private readonly Func<DateTime> now;
    private readonly ISecretStore secrets; // API keys
    private readonly IGcloud gcloud;
    private readonly ISecretStore tokens;  // Claude setup tokens (provider "token")

    public ProfileManager(ClauderooPaths paths, IEnvStore env, Func<DateTime> now)
        : this(paths, env, now, new DpapiSecretStore(), new Gcloud()) { }

    public ProfileManager(ClauderooPaths paths, IEnvStore env, Func<DateTime> now, ISecretStore secrets, IGcloud gcloud)
        : this(paths, env, now, secrets, gcloud, new DpapiSecretStore(DpapiSecretStore.TokenFileName, "token")) { }

    internal ProfileManager(ClauderooPaths paths, IEnvStore env, Func<DateTime> now, ISecretStore secrets, IGcloud gcloud,
        ISecretStore tokens)
    {
        this.paths = paths;
        this.env = env;
        this.now = now;
        this.secrets = secrets;
        this.gcloud = gcloud;
        this.tokens = tokens;
    }

    /// <summary>The exe that apiKeyHelper runs; handed to every Syncer.</summary>
    public string HelperExe { get; set; } = HelperExePath.Resolve();

    /// <summary>The single place Syncers are built, so every sync writes the same apiKeyHelper exe.</summary>
    internal Syncer NewSyncer(ClauderooConfig cfg) => new(cfg, paths, now) { HelperExe = HelperExe };

    private const string EnvVar = "CLAUDE_CONFIG_DIR";

    internal string Stamp => now().ToString("yyyyMMdd-HHmmss");

    public ClauderooPaths Paths => paths;
    public IEnvStore Env => env;

    public SyncReport SyncAll()
    {
        var cfg = Config;
        var report = NewSyncer(cfg).SyncAll();
        RefreshWtFragment(cfg);
        return report;
    }

    public ClauderooConfig Config =>
        ConfigStore.Load(paths) ?? throw new ClauderooException("Run 'clauderoo init' first.");

    public void Init(string name = "personal", string? homeDir = null)
    {
        ProfileName.Validate(name);
        if (File.Exists(paths.ConfigFile))
            throw new ClauderooException("clauderoo is already initialised.");

        string home, homeJson;
        if (homeDir == null)
        {
            var v = env.GetProcess(EnvVar);
            if (string.IsNullOrEmpty(v)) v = env.GetUser(EnvVar);
            if (!string.IsNullOrEmpty(v))
                throw new ClauderooException(
                    $"{EnvVar} is set to '{v}'. Clear it, or run 'clauderoo init --home <path>'.");
            home = paths.DefaultHomeDir;
            homeJson = paths.DefaultHomeJson;
        }
        else
        {
            home = homeDir;
            homeJson = Path.Combine(homeDir, ".claude.json");
        }

        // Claude Code makes ~/.claude on its first run. Someone who just installed it hasn't run it yet: an empty
        // folder is what that first run would start from. A folder given with --home must exist.
        if (homeDir == null) Directory.CreateDirectory(home);
        else if (!Directory.Exists(home))
            throw new ClauderooException($"Home folder not found: {home}");

        ConfigStore.Create(paths, new ClauderooConfig
        {
            DefaultProfile = name,
            HomeDir = home,
            HomeJson = homeJson,
            Profiles = { [name] = new ProfileEntry { Home = true } },
        });
    }

    /// <summary>
    /// Sets clauderoo up (<see cref="Init"/> with its defaults) when it isn't yet. Setup asks nothing: it only writes
    /// clauderoo's own config, naming the existing <c>~/.claude</c> the home profile. True when it set up just now;
    /// false when it was set up already, or can't be without a choice (CLAUDE_CONFIG_DIR is set): the tray's
    /// "Set up clauderoo" and <c>cr init</c> say why.
    /// </summary>
    public bool InitIfMissing()
    {
        if (File.Exists(paths.ConfigFile)) return false;
        try
        {
            Init();
            AppLog.Info("Set clauderoo up on first start.");
            return true;
        }
        catch (ClauderooException e)
        {
            AppLog.Warn($"Couldn't set clauderoo up on first start: {e.Message}");
            return false;
        }
    }

    public SyncReport Add(string name)
    {
        ProfileName.Validate(name);
        var cfg = Config;
        if (cfg.Profiles.ContainsKey(name))
            throw new ClauderooException($"Profile '{name}' already exists.");
        Directory.CreateDirectory(paths.ProfileDir(name));
        cfg = ConfigStore.Update(paths, c =>
        {
            if (c.Profiles.ContainsKey(name)) throw new ClauderooException($"Profile '{name}' already exists.");
            c.Profiles[name] = new ProfileEntry();
        });
        AppLog.Info($"Profile {name} added.");
        return NewSyncer(cfg).Sync(name);
    }

    public void Remove(string name, bool force = false)
    {
        var cfg = Config;
        var entry = Entry(cfg, name);
        if (entry.Home) throw new ClauderooException("Cannot remove the home profile.");
        if (cfg.DefaultProfile == name)
            throw new ClauderooException($"'{name}' is the default profile. Change the default first.");

        RefuseIfRunning(name, force);
        var dir = paths.ProfileDir(name);
        RefuseIfPluginRecordsReference(cfg, name, dir, force, $"remove {name}");

        // The API key is deleted only once the folder has moved, so a failed move keeps the profile working.
        var stamp = Stamp; // one stamp, so the profile and isolated folders pair up in RemovedDir
        var keyDir = dir;
        string? movedProfile = null;
        if (Directory.Exists(dir))
        {
            var moved = Path.Combine(paths.RemovedDir, $"{name}-{stamp}");
            try
            {
                // Unlink shared-folder junctions first so nothing that later deletes the moved
                // folder (e.g. PowerShell 5.1 Remove-Item -Recurse) can follow them into home.
                RemoveNestedLinks(dir);
                Directory.CreateDirectory(paths.RemovedDir);
                MoveFolder(dir, moved);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new ClauderooException(
                    $"Couldn't move {name}'s folder — close {name}'s Claude sessions and try again. ({e.Message})");
            }
            keyDir = moved;
            movedProfile = moved;
            // Saved before anything else can fail, so the settings survive even if a rollback below can't finish.
            ConfigStore.WriteEntry(Path.Combine(moved, EntryFileName), entry);
        }
        // The isolated folder goes aside with its profile (it holds a login, so it is never deleted).
        var isoDir = paths.IsolatedDir(name);
        if (Directory.Exists(isoDir))
        {
            try
            {
                BeforeIsolatedMove?.Invoke();
                RemoveNestedLinks(isoDir);
                Directory.CreateDirectory(paths.RemovedDir);
                MoveFolder(isoDir, Path.Combine(paths.RemovedDir, $"{name}-{stamp}-isolated"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                var msg = $"Couldn't move {name}'s isolated folder — close {name}'s Claude sessions and try again. ({e.Message})";
                // Put the profile folder back so the profile stays whole and the remove can be retried.
                if (movedProfile != null)
                {
                    try
                    {
                        MoveFolder(movedProfile, dir);
                        try { File.Delete(Path.Combine(dir, EntryFileName)); } catch (Exception) { }
                    }
                    catch (Exception)
                    {
                        msg += $" {name}'s folder is now at {movedProfile}; move it back to {dir} before retrying.";
                    }
                }
                throw new ClauderooException(msg);
            }
        }
        try { secrets.Delete(keyDir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* moved aside already; still DPAPI-protected */ }
        try { tokens.Delete(keyDir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* moved aside already; still DPAPI-protected */ }
        ConfigStore.Update(paths, c =>
        {
            c.Profiles.Remove(name);
            c.AutoSwitch?.Order.RemoveAll(n => n == name);
            foreach (var k in c.Folders.Where(kv => kv.Value == name).Select(kv => kv.Key).ToList())
                c.Folders.Remove(k);
        });
        AppLog.Info($"Profile {name} removed (its folder was moved aside).");
        try { Usage.Remove(name); } catch (IOException) { /* the cache is best effort */ }
        try { AutoSwitchState.Remove(name); } catch (IOException) { /* state is best effort */ }
    }

    // Shared by Remove and Rename: refuses while home's plugin records point inside the profile folder.
    private static void RefuseIfPluginRecordsReference(ClauderooConfig cfg, string name, string dir, bool force, string command)
    {
        if (!force && PluginRecordsReference(cfg.HomeDir, dir))
            throw new ClauderooException(
                $"{name}'s folder is referenced by shared plugin records (installed from the {name} profile). " +
                $"Reinstall those plugins from {cfg.HomeDir}, or run 'clauderoo {command} --force'.");
    }

    private static readonly string[] PluginRecordFiles = ["installed_plugins.json", "known_marketplaces.json"];

    // True when a string in home's shared plugin records points inside the profile folder.
    private static bool PluginRecordsReference(string homeDir, string profileDir)
    {
        var needle = profileDir.TrimEnd('\\', '/').Replace('/', '\\');
        foreach (var f in PluginRecordFiles)
        {
            var file = Path.Combine(homeDir, "plugins", f);
            try
            {
                if (!File.Exists(file)) continue;
                using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var doc = JsonDocument.Parse(fs);
                if (AnyStringIn(doc.RootElement, needle)) return true;
            }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        }
        return false;
    }

    private static bool AnyStringIn(JsonElement el, string needle)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.String:
                var v = (el.GetString() ?? "").Replace('/', '\\');
                var i = 0;
                while ((i = v.IndexOf(needle, i, StringComparison.OrdinalIgnoreCase)) >= 0)
                {
                    var end = i + needle.Length;
                    if (end == v.Length || v[end] == '\\') return true;
                    i = end;
                }
                return false;
            case JsonValueKind.Array:
                return el.EnumerateArray().Any(x => AnyStringIn(x, needle));
            case JsonValueKind.Object:
                return el.EnumerateObject().Any(p => AnyStringIn(p.Value, needle));
            default:
                return false;
        }
    }

    public IReadOnlyList<ProfileInfo> List()
    {
        var cfg = Config;
        return cfg.Profiles.Select(kv =>
        {
            var dir = kv.Value.Home ? cfg.HomeDir : paths.ProfileDir(kv.Key);
            var json = kv.Value.Home ? cfg.HomeJson : Path.Combine(dir, ".claude.json");
            var provider = kv.Value.Home ? Providers.Login : Providers.Of(kv.Value);
            var detail = provider == Providers.Vertex ? kv.Value.Vertex?.Project : null;
            return new ProfileInfo(kv.Key, kv.Value.Home, cfg.DefaultProfile == kv.Key,
                ReadEmail(json), kv.Value.Overrides.ToArray(), dir, provider, detail, kv.Value.StartDir,
                kv.Value.Exclude.ToArray());
        }).ToList();
    }

    public ProfileEntry Get(string name) => Entry(Config, name);

    /// <summary>The profile's Claude config folder: the home dir for the home profile, else its profile folder.</summary>
    public string ConfigDirOf(string name)
    {
        var cfg = Config;
        return Entry(cfg, name).Home ? cfg.HomeDir : paths.ProfileDir(name);
    }

    public void Own(string name, string item)
    {
        var cfg = Config;
        var entry = Entry(cfg, name);
        if (entry.Home) throw new ClauderooException("The home profile owns everything already.");
        if (!SharedItems.IsKnown(cfg, item)) throw new ClauderooException(SharedItems.UnknownItem(cfg, item));

        if (!entry.Overrides.Contains(item)) entry.Overrides.Add(item);

        if (SharedItems.IsDir(cfg, item))
        {
            var link = Path.Combine(paths.ProfileDir(name), item);
            var source = Path.Combine(cfg.HomeDir, item);
            var oldTarget = Junction.GetTarget(link);
            if (oldTarget != null)
            {
                var tmp = link + ".tmp-copy";
                if (Directory.Exists(tmp)) DeleteOwnCopy(tmp);
                try
                {
                    if (Directory.Exists(source)) CopyDir(source, tmp);
                    else Directory.CreateDirectory(tmp);
                    Directory.Delete(link); // non-recursive: removes only the junction, never the target
                    Directory.Move(tmp, link);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ClauderooException)
                {
                    DeleteOwnCopy(tmp);
                    if (!Directory.Exists(link)) Junction.Create(link, oldTarget);
                    throw new ClauderooException($"Could not copy {item} for '{name}': {e.Message}");
                }
            }
            else if (FilteredDir.IsFiltered(link))
            {
                // Its links into home become copies, so the owned folder never leads into home.
                try { FilteredDir.MakeOwned(link, CopyDir); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ClauderooException)
                {
                    throw new ClauderooException($"Could not copy {item} for '{name}': {e.Message}");
                }
            }
            else if (!Directory.Exists(link))
            {
                if (Directory.Exists(source)) CopyDir(source, link);
                else Directory.CreateDirectory(link);
            }
        }
        ConfigStore.Update(paths, c =>
        {
            var e = Entry(c, name);
            if (!e.Overrides.Contains(item)) e.Overrides.Add(item);
        });
    }

    public SyncReport Share(string name, string item)
    {
        var cfg = Config;
        var entry = Entry(cfg, name);
        if (entry.Home) throw new ClauderooException("The home profile is the source of shared items.");
        if (!SharedItems.IsKnown(cfg, item)) throw new ClauderooException(SharedItems.UnknownItem(cfg, item));

        entry.Overrides.Remove(item);

        string? dirBackup = null;
        if (SharedItems.IsDir(cfg, item))
        {
            var link = Path.Combine(paths.ProfileDir(name), item);
            // A filtered folder is already clauderoo's (shared, minus exclusions): the sync below keeps it.
            if (Directory.Exists(link) && Junction.GetTarget(link) == null && !FilteredDir.IsFiltered(link))
            {
                dirBackup = $"{item}.bak-{Stamp}";
                Directory.Move(link, $"{link}.bak-{Stamp}");
            }
        }
        cfg = ConfigStore.Update(paths, c => { Entry(c, name).Overrides.Remove(item); });
        var report = NewSyncer(cfg).Sync(name, justShared: item);
        if (dirBackup != null)
            report.Notices.Insert(0, $"{name}: now sharing {item} from {cfg.HomeProfileName}; previous copy saved as {dirBackup}.");
        return report;
    }

    public StatusReport Status()
    {
        var cfg = Config;
        var report = NewSyncer(cfg).SyncAll();

        var userValue = env.GetUser(EnvVar);
        string? expected = null;
        if (cfg.DefaultProfile != null && cfg.Profiles.TryGetValue(cfg.DefaultProfile, out var def) && !def.Home)
            expected = paths.ProfileDir(cfg.DefaultProfile);

        var matches = expected == null
            ? string.IsNullOrEmpty(userValue)
            : !string.IsNullOrEmpty(userValue) && Norm(userValue) == Norm(expected);

        var problems = report.Problems.ToList();
        if (cfg.DefaultProfile != null && cfg.Profiles.TryGetValue(cfg.DefaultProfile, out var defEntry)
            && !defEntry.Home && Providers.Of(defEntry) == Providers.Token)
            problems.Add($"{cfg.DefaultProfile} signs in with a token; start it with 'cr start {cfg.DefaultProfile}' " +
                         "(plain 'claude' isn't signed in).");
        problems.AddRange(TokenAgeProblems().Select(p => p.Detail));
        return new StatusReport(cfg.DefaultProfile, userValue, matches, problems);
    }

    private static string Norm(string p) =>
        p.TrimEnd('\\', '/').ToUpperInvariant();

    private static ProfileEntry Entry(ClauderooConfig cfg, string name) =>
        cfg.Profiles.TryGetValue(name, out var e)
            ? e
            : throw new ClauderooException(
                $"Unknown profile '{name}'. Known: {string.Join(", ", cfg.Profiles.Keys)}.");

    private static string? ReadEmail(string jsonPath)
    {
        try
        {
            if (!File.Exists(jsonPath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
            return doc.RootElement.TryGetProperty("oauthAccount", out var acct)
                   && acct.TryGetProperty("emailAddress", out var email)
                   && email.ValueKind == JsonValueKind.String
                ? email.GetString()
                : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    private static void CopyDir(string source, string dest)
    {
        Directory.CreateDirectory(dest);
        foreach (var f in Directory.GetFiles(source))
            File.Copy(f, Path.Combine(dest, Path.GetFileName(f)), overwrite: false);
        foreach (var d in Directory.GetDirectories(source))
        {
            var target = Path.Combine(dest, Path.GetFileName(d));
            var linkTarget = Junction.GetTarget(d);
            if (linkTarget != null) Junction.Create(target, linkTarget); // never follow links
            else CopyDir(d, target);
        }
    }

    // Deletes a copy this class made: nested junctions are removed non-recursively first.
    private static void DeleteOwnCopy(string dir)
    {
        if (!Directory.Exists(dir)) return;
        if (Junction.GetTarget(dir) != null) { Directory.Delete(dir); return; }
        RemoveNestedLinks(dir);
        Directory.Delete(dir, recursive: true);
    }

    private static void RemoveNestedLinks(string dir)
    {
        foreach (var sub in Directory.GetDirectories(dir))
        {
            if (Junction.GetTarget(sub) != null) Directory.Delete(sub);
            else RemoveNestedLinks(sub);
        }
    }
}
