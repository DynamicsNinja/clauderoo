using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Clauderoo.Core;

public enum TasksResult { Created, Added, AlreadyThere, LeftAlone }

/// <summary>
/// Adds clauderoo's folder-open task to a project's .vscode/tasks.json, so VS Code starts Claude in its terminal when
/// the folder opens. The user's file is never damaged: one with comments (VS Code allows them; rewriting would drop
/// them) or that doesn't parse is left exactly as it is, and when the task is added the new text is spliced into the
/// original so every other byte (formatting, indentation, line endings, escapes) stays as it was.
/// </summary>
public static class VsCodeTasks
{
    public const string Label = "Claude (clauderoo)";

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string FileIn(string dir) => Path.Combine(dir, ".vscode", "tasks.json");

    // presentation: reveal stays "always" because Claude's own terminal is the point of the task and must show.
    // close:true closes the terminal when the task ends, which also closes a failed run's terminal (its error vanishes with it).
    private static JsonObject NewTask() => new()
    {
        ["label"] = Label,
        ["type"] = "process",
        ["command"] = "cr",
        ["args"] = new JsonArray("code-session"),
        ["runOptions"] = new JsonObject { ["runOn"] = "folderOpen" },
        ["presentation"] = new JsonObject { ["reveal"] = "always", ["focus"] = true, ["panel"] = "dedicated", ["close"] = true },
        ["problemMatcher"] = new JsonArray(),
    };

    /// <summary>The task object as indented JSON, for telling the user to add it by hand.</summary>
    public static string TaskJson() => NewTask().ToJsonString(Indented);

    /// <summary>
    /// Makes sure <paramref name="dir"/>'s tasks.json has the task. <see cref="TasksResult.LeftAlone"/> when the file
    /// has comments, doesn't parse as strict JSON, or isn't shaped as expected. File-system errors
    /// (<see cref="IOException"/>, <see cref="UnauthorizedAccessException"/>) propagate; the caller handles them.
    /// </summary>
    public static TasksResult Ensure(string dir)
    {
        var file = FileIn(dir);
        if (!File.Exists(file))
        {
            var fresh = new JsonObject { ["version"] = "2.0.0", ["tasks"] = new JsonArray(NewTask()) };
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            AtomicFile.WriteAllText(file, fresh.ToJsonString(Indented) + Environment.NewLine);
            return TasksResult.Created;
        }

        var bytes = File.ReadAllBytes(file);
        var skip = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? Encoding.UTF8.Preamble.Length : 0;
        var text = Encoding.UTF8.GetString(bytes, skip, bytes.Length - skip);
        // Invalid UTF-8 decodes to U+FFFD, and writing the text back would silently replace those bytes.
        if (!bytes.AsSpan(skip).SequenceEqual(Encoding.UTF8.GetBytes(text))) return TasksResult.LeftAlone;
        if (HasComment(text)) return TasksResult.LeftAlone;
        JsonObject root;
        try { root = JsonNode.Parse(text, null, new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject ?? throw new JsonException("not an object"); }
        catch (Exception e) when (e is JsonException or ArgumentException) { return TasksResult.LeftAlone; }

        var tasks = root["tasks"] as JsonArray;
        if (root.ContainsKey("tasks") && tasks is null) return TasksResult.LeftAlone;
        if (tasks is not null
            && tasks.Any(t => t is JsonObject o && o["label"] is JsonValue v && v.TryGetValue<string>(out var l) && l == Label))
            return TasksResult.AlreadyThere;

        var spliced = tasks is null ? AddTasksKey(text, root.Count > 0) : AddToArray(text, tasks.Count > 0);
        if (spliced is null) return TasksResult.LeftAlone;
        AtomicFile.WriteAllBytes(file, [.. bytes.AsSpan(0, skip), .. Encoding.UTF8.GetBytes(spliced)]);
        return TasksResult.Added;
    }

    // ---- splicing: the new text goes into the original string, nothing else changes -------------------------

    private static string? AddToArray(string text, bool hasItems)
    {
        if (!FindTasksArray(text, out var open, out var close)) return null;
        var nl = LineEnding(text);
        var unit = IndentUnit(text);
        var baseIndent = LineIndent(text, open);
        var first = NextNonWs(text, open + 1);
        var elem = first < close && OnlyWsBefore(text, first) ? LineIndent(text, first) : baseIndent + unit;
        var task = TaskText(elem, unit, nl);
        if (hasItems)
        {
            var last = PrevNonWs(text, close - 1);
            return text.Insert(last + 1, "," + nl + elem + task);
        }
        var gap = text[(open + 1)..close];
        // An empty array: a blank gap without a line break is replaced; one with a line break stays and holds the bracket.
        return gap.Contains('\n')
            ? text.Insert(open + 1, nl + elem + task)
            : text[..(open + 1)] + nl + elem + task + nl + baseIndent + text[close..];
    }

    private static string? AddTasksKey(string text, bool hasMembers)
    {
        var open = NextNonWs(text, 0);
        var close = PrevNonWs(text, text.Length - 1);
        if (open >= text.Length || text[open] != '{' || close <= open || text[close] != '}') return null;
        var nl = LineEnding(text);
        var unit = IndentUnit(text);
        var memberIndent = unit;
        var first = NextNonWs(text, open + 1);
        if (hasMembers && OnlyWsBefore(text, first)) memberIndent = LineIndent(text, first);
        var block = "\"tasks\": [" + nl + memberIndent + unit + TaskText(memberIndent + unit, unit, nl) + nl + memberIndent + "]";
        if (hasMembers)
        {
            var last = PrevNonWs(text, close - 1);
            return text.Insert(last + 1, "," + nl + memberIndent + block);
        }
        var gap = text[(open + 1)..close];
        return gap.Contains('\n')
            ? text.Insert(open + 1, nl + memberIndent + block)
            : text[..(open + 1)] + nl + memberIndent + block + nl + text[close..];
    }

    /// <summary>The task as JSON in the file's own indent unit and line ending; its first line is not indented.</summary>
    private static string TaskText(string indent, string unit, string nl)
    {
        var lines = TaskJson().Replace("\r", "").Split('\n');
        var sb = new StringBuilder();
        for (var i = 0; i < lines.Length; i++)
        {
            var body = lines[i].TrimStart(' ');
            if (i > 0) sb.Append(nl).Append(indent);
            for (var n = 0; n < (lines[i].Length - body.Length) / 2; n++) sb.Append(unit);
            sb.Append(body);
        }
        return sb.ToString();
    }

    private static string LineEnding(string text)
    {
        var i = text.IndexOf('\n');
        if (i < 0) return Environment.NewLine;
        return i > 0 && text[i - 1] == '\r' ? "\r\n" : "\n";
    }

    /// <summary>The first indented line's leading whitespace (one tab, or that run of spaces); two spaces if none.</summary>
    private static string IndentUnit(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Trim().Length == 0 || line[0] is not (' ' or '\t')) continue;
            return line[0] == '\t' ? "\t" : new string(' ', line.Length - line.TrimStart(' ').Length);
        }
        return "  ";
    }

    /// <summary>Leading whitespace of the line containing <paramref name="index"/>.</summary>
    private static string LineIndent(string text, int index)
    {
        var start = text.LastIndexOf('\n', index) + 1;
        var end = start;
        while (end < text.Length && text[end] is ' ' or '\t') end++;
        return text[start..end];
    }

    private static bool OnlyWsBefore(string text, int index)
    {
        for (var i = index - 1; i >= 0 && text[i] != '\n'; i--)
            if (text[i] is not (' ' or '\t' or '\r')) return false;
        return true;
    }

    private static int NextNonWs(string text, int from)
    {
        while (from < text.Length && char.IsWhiteSpace(text[from])) from++;
        return from;
    }

    private static int PrevNonWs(string text, int from)
    {
        while (from > 0 && char.IsWhiteSpace(text[from])) from--;
        return from;
    }

    /// <summary>Index of the closing quote of the string that opens at <paramref name="open"/>.</summary>
    private static int StringEnd(string text, int open)
    {
        for (var i = open + 1; i < text.Length; i++)
        {
            if (text[i] == '\\') i++;
            else if (text[i] == '"') return i;
        }
        return text.Length;
    }

    /// <summary>Finds the `[` and matching `]` of the root object's "tasks" member (text is already valid JSON).</summary>
    private static bool FindTasksArray(string text, out int open, out int close)
    {
        open = close = -1;
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '"')
            {
                var end = StringEnd(text, i);
                if (depth == 1 && text[(i + 1)..end] == "tasks")
                {
                    var colon = NextNonWs(text, end + 1);
                    if (colon < text.Length && text[colon] == ':')
                    {
                        var v = NextNonWs(text, colon + 1);
                        if (v < text.Length && text[v] == '[')
                        {
                            open = v;
                            close = MatchClose(text, v);
                            return close > 0;
                        }
                    }
                }
                i = end;
            }
            else if (c is '{' or '[') depth++;
            else if (c is '}' or ']') depth--;
        }
        return false;
    }

    private static int MatchClose(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '"') i = StringEnd(text, i);
            else if (c is '{' or '[') depth++;
            else if (c is '}' or ']' && --depth == 0) return i;
        }
        return -1;
    }

    /// <summary>True when a `//` or `/*` appears outside a string literal.</summary>
    private static bool HasComment(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '"') i = StringEnd(text, i);
            else if (text[i] == '/' && i + 1 < text.Length && text[i + 1] is '/' or '*') return true;
        }
        return false;
    }
}
