namespace Clauderoo.Core;

public partial class ProfileManager
{
    /// <summary>
    /// For someone whose only access is their company's Vertex AI: the home profile is a Claude login nobody signed in
    /// to, so when <paramref name="name"/> becomes a Vertex profile it takes over as the default (the tray's Start and
    /// plain <c>claude</c> in new terminals). Only while the default is still home, and home isn't signed in: a default
    /// someone picked, or a signed-in home, is never changed. Returns the notice to show, or null when nothing changed.
    /// </summary>
    internal string? PreferVertexDefault(string name)
    {
        var cfg = Config;
        if (!cfg.Profiles.TryGetValue(name, out var entry) || entry.Home || Providers.Of(entry) != Providers.Vertex) return null;
        if (cfg.DefaultProfile is { } current && cfg.Profiles.TryGetValue(current, out var def) && !def.Home) return null;
        if (ReadEmail(cfg.HomeJson) != null) return null;
        SetDefault(name);
        return $"'{name}' is now your default profile (Start in the tray, and plain 'claude' in new terminals), " +
               "because the home profile isn't signed in to Claude. Change it with 'cr default'.";
    }
}
