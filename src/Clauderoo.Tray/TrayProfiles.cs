using Clauderoo.Core;

namespace Clauderoo.Tray;

internal static class TrayProfiles
{
    /// <summary>
    /// The profiles the tray's flyout and menu list: all of them, except a home profile nobody signed in to while
    /// another profile is there and home isn't the default. Someone whose only access is their company's Vertex AI
    /// never uses it. The main window still lists it, and signing in to it brings it back.
    /// </summary>
    public static IReadOnlyList<ProfileInfo> Visible(IReadOnlyList<ProfileInfo> all) =>
        all.Count > 1 && all.FirstOrDefault(p => p.IsHome) is { Email: null, IsDefault: false }
            ? all.Where(p => !p.IsHome).ToList()
            : all;
}
