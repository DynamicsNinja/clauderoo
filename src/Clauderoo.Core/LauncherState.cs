using System.Text.Json;

namespace Clauderoo.Core;

/// <summary>What the folder launcher remembers between runs (~/.clauderoo/launcher.json).</summary>
public sealed class LauncherState
{
    /// <summary>The selected profile; null is "All profiles".</summary>
    public string? Filter { get; set; }

    /// <summary>The previous-conversation mode: "last" (default), "ask" or "new".</summary>
    public string Previous { get; set; } = "last";

    /// <summary>Last launch per normalized folder path (UTC), keys compared case-insensitively.</summary>
    public Dictionary<string, DateTimeOffset> LastUsed { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public int? Width { get; set; }
    public int? Height { get; set; }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Defaults when the file is missing, corrupt or only partly valid.</summary>
    public static LauncherState Load(ClauderooPaths p)
    {
        try
        {
            var text = AtomicFile.ReadAllTextShared(p.LauncherFile);
            var s = JsonSerializer.Deserialize<LauncherState>(text);
            if (s is null) return new LauncherState();
            s.Previous = PreviousConversation.TryParse(s.Previous, out var mode) ? PreviousConversation.Id(mode) : "last";
            var used = new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in s.LastUsed ?? []) used[kv.Key] = kv.Value; // keys differing only by case: last wins
            s.LastUsed = used;
            if (string.IsNullOrWhiteSpace(s.Filter)) s.Filter = null;
            if (s.Width is <= 0) s.Width = null;
            if (s.Height is <= 0) s.Height = null;
            return s;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException
            or NotSupportedException or InvalidOperationException)
        {
            return new LauncherState();
        }
    }

    /// <summary>Records a launch of <paramref name="dir"/>, under its normalized path (the key Rows looks up).</summary>
    public void MarkUsed(string dir, DateTimeOffset when) => LastUsed[LauncherModel.Key(dir)] = when.ToUniversalTime();

    public void Save(ClauderooPaths p)
    {
        Directory.CreateDirectory(p.Root);
        var copy = new LauncherState
        {
            Filter = Filter, Previous = Previous, Width = Width, Height = Height,
            LastUsed = LastUsed.ToDictionary(kv => kv.Key, kv => kv.Value.ToUniversalTime(), StringComparer.OrdinalIgnoreCase),
        };
        AtomicFile.WriteAllText(p.LauncherFile, JsonSerializer.Serialize(copy, Json));
    }
}
