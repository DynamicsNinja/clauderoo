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
        Seed("""{"version":"2.0.0","tasks":[{"label":"build"}],"inputs":[]}""");
        Assert.Equal(TasksResult.Added, VsCodeTasks.Ensure(_dir));
        var root = Read();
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
    public void TaskJson_ContainsLabel() =>
        Assert.Contains("\"label\": \"Claude (clauderoo)\"", VsCodeTasks.TaskJson());
}
