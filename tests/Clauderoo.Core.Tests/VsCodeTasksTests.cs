using System.Text.Json.Nodes;

namespace Clauderoo.Core.Tests;

public class VsCodeTasksTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cr-vsct-" + Guid.NewGuid().ToString("N")[..8]);

    public VsCodeTasksTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string Seed(string text)
    {
        var file = VsCodeTasks.FileIn(_dir);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        return file;
    }

    private JsonObject Read() => JsonNode.Parse(File.ReadAllText(VsCodeTasks.FileIn(_dir)))!.AsObject();

    [Fact]
    public void NoFile_Creates()
    {
        Assert.Equal(TasksResult.Created, VsCodeTasks.Ensure(_dir));
        var root = Read();
        Assert.Equal("2.0.0", (string)root["version"]!);
        var t = root["tasks"]!.AsArray().Single()!;
        Assert.Equal("Claude (clauderoo)", (string)t["label"]!);
        Assert.Equal("process", (string)t["type"]!);
        Assert.Equal("cr", (string)t["command"]!);
        Assert.Equal(["code-session"], t["args"]!.AsArray().Select(a => (string)a!).ToArray());
        Assert.Equal("folderOpen", (string)t["runOptions"]!["runOn"]!);
        Assert.Equal("always", (string)t["presentation"]!["reveal"]!);
        Assert.True((bool)t["presentation"]!["focus"]!);
        Assert.Equal("dedicated", (string)t["presentation"]!["panel"]!);
        Assert.True((bool)t["presentation"]!["close"]!); // an ordinary open (no marker) shouldn't leave a terminal behind
        Assert.Empty(t["problemMatcher"]!.AsArray());
    }

    [Fact]
    public void SecondCall_AlreadyThere()
    {
        Assert.Equal(TasksResult.Created, VsCodeTasks.Ensure(_dir));
        Assert.Equal(TasksResult.AlreadyThere, VsCodeTasks.Ensure(_dir));
        Assert.Single(Read()["tasks"]!.AsArray());
    }

    [Fact]
    public void OtherTasks_Added_Kept()
    {
        Seed("""{"version":"2.0.0","tasks":[{"label":"build","type":"shell","command":"make"}],"inputs":[]}""");
        Assert.Equal(TasksResult.Added, VsCodeTasks.Ensure(_dir));
        var root = Read();
        Assert.Equal(["version", "tasks", "inputs"], root.Select(kv => kv.Key).ToArray());
        Assert.Equal("""{"label":"build","type":"shell","command":"make"}""", root["tasks"]![0]!.ToJsonString());
        var tasks = root["tasks"]!.AsArray();
        Assert.Equal(2, tasks.Count);
        Assert.Equal("build", (string)tasks[0]!["label"]!);
        Assert.Equal("Claude (clauderoo)", (string)tasks[1]!["label"]!);
        Assert.NotNull(root["inputs"]);
    }

    [Fact]
    public void NoTasksArray_Added()
    {
        Seed("""{"version":"2.0.0"}""");
        Assert.Equal(TasksResult.Added, VsCodeTasks.Ensure(_dir));
        Assert.Equal("Claude (clauderoo)", (string)Read()["tasks"]!.AsArray().Single()!["label"]!);
    }

    [Theory]
    [InlineData("{ // c\n\"version\":\"2.0.0\",\"tasks\":[] }")]
    [InlineData("{ /* c */ \"tasks\":[] }")]
    [InlineData("{\"tasks\":[],}")]
    [InlineData("not json")]
    [InlineData("[]")]
    public void Unsafe_LeftAlone_Unchanged(string text)
    {
        var file = Seed(text);
        var before = File.ReadAllBytes(file);
        Assert.Equal(TasksResult.LeftAlone, VsCodeTasks.Ensure(_dir));
        Assert.Equal(before, File.ReadAllBytes(file));
    }

    [Fact]
    public void SlashesInsideString_NotAComment()
    {
        Seed("""{"version":"2.0.0","tasks":[{"label":"x","command":"http://a/*b*/"}]}""");
        Assert.Equal(TasksResult.Added, VsCodeTasks.Ensure(_dir));
        Assert.Equal("http://a/*b*/", (string)Read()["tasks"]![0]!["command"]!);
    }

    [Fact]
    public void EscapedQuoteThenSlashes_NotAComment()
    {
        Seed("""{"version":"2.0.0","tasks":[{"label":"a\"//b"}]}""");
        Assert.Equal(TasksResult.Added, VsCodeTasks.Ensure(_dir));
    }

    [Theory]
    [InlineData("""{"version":"2.0.0","tasks":"x"}""")]
    [InlineData("""{"version":"2.0.0","tasks":null}""")]
    [InlineData("""{"version":"2.0.0","tasks":[],"tasks":[]}""")]
    public void BadTasksShape_LeftAlone_Unchanged(string text)
    {
        var file = Seed(text);
        var before = File.ReadAllBytes(file);
        Assert.Equal(TasksResult.LeftAlone, VsCodeTasks.Ensure(_dir));
        Assert.Equal(before, File.ReadAllBytes(file));
    }

    private void AssertSpliced(string original)
    {
        var file = Seed(original);
        var before = JsonNode.Parse(original)!.AsObject();
        Assert.Equal(TasksResult.Added, VsCodeTasks.Ensure(_dir));
        var after = File.ReadAllText(file);
        var root = JsonNode.Parse(after)!.AsObject();
        // Every other task and key is deep-equal; ours is last with the exact fields.
        var oldTasks = before["tasks"]?.AsArray() ?? [];
        var newTasks = root["tasks"]!.AsArray();
        Assert.Equal(oldTasks.Count + 1, newTasks.Count);
        for (var i = 0; i < oldTasks.Count; i++) Assert.True(JsonNode.DeepEquals(oldTasks[i], newTasks[i]));
        foreach (var kv in before.Where(k => k.Key != "tasks")) Assert.True(JsonNode.DeepEquals(kv.Value, root[kv.Key]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(VsCodeTasks.TaskJson()), newTasks[^1]));
        // One contiguous span was inserted: removing it gives back the original, byte for byte.
        var prefix = 0;
        while (prefix < original.Length && original[prefix] == after[prefix]) prefix++;
        var suffix = 0;
        while (suffix < original.Length - prefix && original[^(suffix + 1)] == after[^(suffix + 1)]) suffix++;
        Assert.Equal(original, after.Remove(prefix, after.Length - prefix - suffix));
        // Line endings stay consistent with the file.
        if (original.Contains("\r\n")) Assert.Equal(after.Count(c => c == '\n'), after.Count(c => c == '\r'));
        else if (original.Contains('\n')) Assert.DoesNotContain('\r', after);
    }

    [Fact]
    public void Splice_TabIndented_ArrayWithItems() =>
        AssertSpliced("{\n\t\"version\": \"2.0.0\",\n\t\"tasks\": [\n\t\t{ \"label\": \"build\" }\n\t]\n}\n");

    [Fact]
    public void Splice_FourSpaces_Lf_ArrayWithItems() =>
        AssertSpliced("{\n    \"version\": \"2.0.0\",\n    \"tasks\": [\n        { \"label\": \"build\" }\n    ]\n}\n");

    [Fact]
    public void Splice_FourSpaces_EmptyArray() =>
        AssertSpliced("{\n    \"version\": \"2.0.0\",\n    \"tasks\": []\n}\n");

    [Fact]
    public void Splice_Crlf_NoTasksKey() =>
        AssertSpliced("{\r\n  \"version\": \"2.0.0\"\r\n}\r\n");

    [Fact]
    public void Splice_Crlf_ArrayWithItems() =>
        AssertSpliced("{\r\n  \"tasks\": [\r\n    { \"label\": \"a\" }\r\n  ],\r\n  \"inputs\": []\r\n}\r\n");

    [Fact]
    public void Splice_EmptyObject() => AssertSpliced("{}");

    [Fact]
    public void Splice_KeepsUnicodeEscapes_AndBom()
    {
        var file = VsCodeTasks.FileIn(_dir);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        byte[] bom = [0xEF, 0xBB, 0xBF];
        var body = "{\"tasks\":[{\"label\":\"\u00e9\"}]}";
        File.WriteAllBytes(file, [.. bom, .. System.Text.Encoding.UTF8.GetBytes(body)]);
        Assert.Equal(TasksResult.Added, VsCodeTasks.Ensure(_dir));
        var after = File.ReadAllBytes(file);
        Assert.Equal(bom, after[..3]);
        var text = System.Text.Encoding.UTF8.GetString(after, 3, after.Length - 3);
        Assert.StartsWith("{\"tasks\":[{\"label\":\"\u00e9\"},", text);
    }

    [Fact]
    public void Splice_NestedTasksKey_IsNotTheRoots_NoRootTasks() =>
        AssertSpliced("""{"other":{"tasks":[{"label":"inner"}]},"version":"2.0.0"}""");

    [Fact]
    public void Splice_NestedTasksKey_BeforeTheRealOne() =>
        AssertSpliced("""{"inputs":[{"tasks":[1]}],"tasks":[{"label":"a","tasks":[2]}]}""");

    [Fact]
    public void Splice_BracketsAndBracesInsideStrings() =>
        AssertSpliced("""{"tasks":[{"label":"a]}","command":"}] [{ \" ]"}],"x":"}"}""");

    [Fact]
    public void Splice_EmptyArrayWithSpaces_ReplacesTheGap()
    {
        var file = Seed("""{"version":"2.0.0","tasks": [ ]}""");
        Assert.Equal(TasksResult.Added, VsCodeTasks.Ensure(_dir));
        var after = File.ReadAllText(file);
        Assert.Equal("Claude (clauderoo)", (string)Read()["tasks"]!.AsArray().Single()!["label"]!);
        Assert.Matches(@"^\{""version"":""2\.0\.0"",""tasks"": \[\r?\n", after); // no stray space after the bracket
        Assert.EndsWith("]}", after);
    }

    [Fact]
    public void Splice_EmptyObjectWithSpaces_ReplacesTheGap()
    {
        var file = Seed("{ }");
        Assert.Equal(TasksResult.Added, VsCodeTasks.Ensure(_dir));
        var after = File.ReadAllText(file);
        Assert.Equal("Claude (clauderoo)", (string)Read()["tasks"]!.AsArray().Single()!["label"]!);
        Assert.DoesNotContain("{ ", after);
    }

    [Fact]
    public void InvalidUtf8_LeftAlone_Unchanged()
    {
        var file = VsCodeTasks.FileIn(_dir);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        byte[] before = [.. "{\"tasks\":[{\"label\":\"caf"u8, 0xE9, .. "\"}]}"u8]; // Latin-1 e-acute: not valid UTF-8
        File.WriteAllBytes(file, before);
        Assert.Equal(TasksResult.LeftAlone, VsCodeTasks.Ensure(_dir));
        Assert.Equal(before, File.ReadAllBytes(file));
    }

    [Fact]
    public void TaskJson_ContainsLabel() =>
        Assert.Contains("\"label\": \"Claude (clauderoo)\"", VsCodeTasks.TaskJson());
}
