using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Clauderoo.Core;

public enum TasksResult { Created, Added, AlreadyThere, LeftAlone }

/// <summary>
/// Adds clauderoo's folder-open task to a project's .vscode/tasks.json, so VS Code starts Claude in its terminal when
/// the folder opens. The user's file is never damaged: one with comments (VS Code allows them; rewriting would drop
/// them) or that doesn't parse is left exactly as it is.
/// </summary>
public static class VsCodeTasks
{
    public const string Label = "Claude (clauderoo)";

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string FileIn(string dir) => Path.Combine(dir, ".vscode", "tasks.json");

    private static JsonObject NewTask() => new()
    {
        ["label"] = Label,
        ["type"] = "process",
        ["command"] = "cr",
        ["args"] = new JsonArray("code-session"),
        ["runOptions"] = new JsonObject { ["runOn"] = "folderOpen" },
        ["presentation"] = new JsonObject { ["reveal"] = "always", ["focus"] = true, ["panel"] = "dedicated" },
        ["problemMatcher"] = new JsonArray(),
    };

    /// <summary>The task object as indented JSON, for telling the user to add it by hand.</summary>
    public static string TaskJson() => NewTask().ToJsonString(Indented);

    /// <summary>
    /// Makes sure <paramref name="dir"/>'s tasks.json has the task. <see cref="TasksResult.LeftAlone"/> when the file
    /// has comments, doesn't parse as strict JSON, or isn't shaped as expected.
    /// </summary>
    public static TasksResult Ensure(string dir)
    {
        var file = FileIn(dir);
        if (!File.Exists(file))
        {
            var fresh = new JsonObject { ["version"] = "2.0.0", ["tasks"] = new JsonArray(NewTask()) };
            Write(file, fresh);
            return TasksResult.Created;
        }

        var text = File.ReadAllText(file);
        if (HasComment(text)) return TasksResult.LeftAlone;
        JsonObject root;
        try { root = JsonNode.Parse(text) as JsonObject ?? throw new JsonException("not an object"); }
        catch (JsonException) { return TasksResult.LeftAlone; }

        JsonArray tasks;
        switch (root["tasks"])
        {
            case null when !root.ContainsKey("tasks"): tasks = []; break;
            case JsonArray a: tasks = a; break;
            default: return TasksResult.LeftAlone;
        }
        if (tasks.Any(t => t is JsonObject o && o["label"] is JsonValue v && v.TryGetValue<string>(out var l) && l == Label))
            return TasksResult.AlreadyThere;

        tasks.Add(NewTask());
        root["tasks"] = tasks;
        Write(file, root);
        return TasksResult.Added;
    }

    private static void Write(string file, JsonObject root)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        AtomicFile.WriteAllText(file, root.ToJsonString(Indented) + Environment.NewLine);
    }

    /// <summary>True when a `//` or `/*` appears outside a string literal.</summary>
    private static bool HasComment(string text)
    {
        var inString = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inString)
            {
                if (c == (char)92) i++;
                else if (c == '"') inString = false;
            }
            else if (c == '"') inString = true;
            else if (c == '/' && i + 1 < text.Length && text[i + 1] is '/' or '*') return true;
        }
        return false;
    }
}
