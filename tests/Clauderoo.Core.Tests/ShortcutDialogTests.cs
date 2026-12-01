using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

// The Desktop shortcut dialog: it collects folder, kind and name and writes the .lnk through DesktopShortcut.
[Collection(WinFormsCollection.Name)]
public class ShortcutDialogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "clauderoo-sc-" + Guid.NewGuid().ToString("N"));
    private readonly string _desktop;
    private readonly string _app;
    private readonly string _other;
    private readonly string _tray;

    public ShortcutDialogTests()
    {
        _desktop = Path.Combine(_root, "desktop");
        _app = Path.Combine(_root, "app");
        _other = Path.Combine(_root, "other");
        Directory.CreateDirectory(_desktop);
        Directory.CreateDirectory(_app);
        Directory.CreateDirectory(_other);
        _tray = Path.Combine(_root, "clauderoow.exe");
        File.WriteAllText(_tray, "x");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private ShortcutDialog Make(string? initial, Func<IWin32Window, string, bool>? confirm = null, Action? checkVsCode = null,
        Func<string, string?>? terminalProblem = null, Func<string, TasksResult>? ensureTasks = null,
        Func<IWin32Window, string, bool>? confirmWithoutTask = null) =>
        new("work", initial, _desktop, confirm ?? ((_, _) => true), () => _tray, checkVsCode ?? (() => { }),
            terminalProblem ?? (_ => null), ensureTasks ?? (_ => TasksResult.AlreadyThere), confirmWithoutTask ?? ((_, _) => true));

    [Fact]
    public void NoFolder_CreateDisabled()
    {
        using var dlg = Make(null);
        Assert.False(dlg.CreateEnabledForTest);
        Assert.Equal("", dlg.NameForTest);
    }

    [Fact]
    public void InitialFolder_FillsDefaultName()
    {
        using var dlg = Make(_app);
        Assert.Equal("Claude · work · app", dlg.NameForTest);
        Assert.True(dlg.CreateEnabledForTest);
    }

    [Fact]
    public void EditedName_SurvivesFolderChange()
    {
        using var dlg = Make(_app);
        dlg.NameForTest = "Mine";
        dlg.FolderForTest = _other;
        Assert.Equal("Mine", dlg.NameForTest);
    }

    [Fact]
    public void Create_WritesLnk()
    {
        using var dlg = Make(_app);
        dlg.CreateForTest();

        var path = DesktopShortcut.PathFor(_desktop, dlg.NameForTest);
        Assert.True(File.Exists(path));
        Assert.Contains("terminal", DesktopShortcut.Read(path).Arguments);
        Assert.Equal(path, dlg.CreatedPath);
    }

    [Fact]
    public void Create_VsCodeMissing_ShowsError_WritesNothing()
    {
        using var dlg = Make(_app, checkVsCode: () =>
            throw new ClauderooException("VS Code ('code') was not found on PATH. Install it."));
        dlg.KindForTest = ShortcutKind.VsCode;
        dlg.CreateForTest();

        Assert.StartsWith("VS Code ('code') was not found", dlg.ErrorForTest);
        Assert.Null(dlg.CreatedPath);
        Assert.Empty(Directory.GetFiles(_desktop));
    }

    [Fact]
    public void Create_Existing_Declined_KeepsFile()
    {
        using var dlg = Make(_app, confirm: (_, _) => false);
        var path = DesktopShortcut.PathFor(_desktop, dlg.NameForTest);
        File.WriteAllText(path, "x");
        dlg.CreateForTest();

        Assert.Equal("x", File.ReadAllText(path));
        Assert.Null(dlg.CreatedPath);
    }

    [Fact]
    public void Create_Existing_Accepted_Replaces()
    {
        using var dlg = Make(_app, confirm: (_, _) => true);
        var path = DesktopShortcut.PathFor(_desktop, dlg.NameForTest);
        File.WriteAllText(path, "x");
        dlg.CreateForTest();

        Assert.NotNull(DesktopShortcut.Read(path));
        Assert.Equal(path, dlg.CreatedPath);
    }

    [Fact]
    public void Create_Existing_ConfirmIsOwnedByTheDialog_AndCannotReenter()
    {
        IWin32Window? owner = null;
        var asked = 0;
        ShortcutDialog? dlg = null;
        dlg = Make(_app, confirm: (o, _) =>
        {
            owner = o; asked++;
            dlg!.CreateForTest(); // a click that arrives while the prompt is up
            return true;
        });
        using (dlg)
        {
            File.WriteAllText(DesktopShortcut.PathFor(_desktop, dlg.NameForTest), "x");
            dlg.CreateForTest();

            Assert.Same(dlg, owner);
            Assert.Equal(1, asked);
            Assert.NotNull(dlg.CreatedPath);
        }
    }

    [Fact]
    public void Create_Terminal_FolderCmdRejects_ShowsError_WritesNothing()
    {
        using var dlg = Make(_app, terminalProblem: _ => "Command Prompt can't start in a folder whose path has any of");
        dlg.CreateForTest();

        Assert.StartsWith("Command Prompt can't start", dlg.ErrorForTest);
        Assert.Null(dlg.CreatedPath);
        Assert.Empty(Directory.GetFiles(_desktop));
    }

    [Fact]
    public void Create_VsCode_IgnoresTheTerminalCheck()
    {
        using var dlg = Make(_app, terminalProblem: _ => "no");
        dlg.KindForTest = ShortcutKind.VsCode;
        dlg.CreateForTest();

        Assert.NotNull(dlg.CreatedPath);
    }

    [Fact]
    public void StartClaude_OnlyForVsCode_DefaultTicked()
    {
        using var dlg = Make(_app);
        dlg.KindForTest = ShortcutKind.Terminal;
        Assert.False(dlg.StartClaudeVisibleForTest);
        dlg.KindForTest = ShortcutKind.VsCode;
        Assert.True(dlg.StartClaudeVisibleForTest);
        Assert.True(dlg.StartClaudeForTest);
    }

    [Fact]
    public void Create_VsCodeStartClaude_WritesFlag()
    {
        using var dlg = Make(_app);
        dlg.KindForTest = ShortcutKind.VsCode;
        dlg.StartClaudeForTest = true;
        dlg.CreateForTest();

        Assert.EndsWith("--claude", DesktopShortcut.Read(dlg.CreatedPath!).Arguments);
    }

    [Fact]
    public void Create_VsCodeUnticked_NoFlag()
    {
        using var dlg = Make(_app);
        dlg.KindForTest = ShortcutKind.VsCode;
        dlg.StartClaudeForTest = false;
        dlg.CreateForTest();

        Assert.DoesNotContain("--claude", DesktopShortcut.Read(dlg.CreatedPath!).Arguments);
    }

    private ShortcutDialog VsCodeDialog(Func<string, TasksResult> ensure, Func<IWin32Window, string, bool>? confirmWithoutTask = null)
    {
        var dlg = Make(_app, ensureTasks: ensure, confirmWithoutTask: confirmWithoutTask);
        dlg.KindForTest = ShortcutKind.VsCode;
        dlg.StartClaudeForTest = true;
        return dlg;
    }

    [Theory]
    [InlineData(TasksResult.Created, true)]
    [InlineData(TasksResult.Added, true)]
    [InlineData(TasksResult.AlreadyThere, false)]
    public void Create_VsCodeStartClaude_EnsuresTheTask_AndReportsWhenAdded(TasksResult result, bool added)
    {
        string? asked = null;
        using var dlg = VsCodeDialog(d => { asked = d; return result; });
        dlg.CreateForTest();

        Assert.Equal(_app, asked);
        Assert.NotNull(dlg.CreatedPath);
        Assert.Equal(added, dlg.TaskAddedForTest);
        Assert.Equal("", dlg.ErrorForTest);
    }

    [Fact]
    public void Create_VsCodeUnticked_DoesNotTouchTasks()
    {
        var called = false;
        using var dlg = VsCodeDialog(_ => { called = true; return TasksResult.Created; });
        dlg.StartClaudeForTest = false;
        dlg.CreateForTest();

        Assert.False(called);
        Assert.NotNull(dlg.CreatedPath);
        Assert.False(dlg.TaskAddedForTest);
    }

    [Fact]
    public void Create_Terminal_DoesNotTouchTasks()
    {
        var called = false;
        using var dlg = Make(_app, ensureTasks: _ => { called = true; return TasksResult.Created; });
        dlg.CreateForTest();

        Assert.False(called);
        Assert.NotNull(dlg.CreatedPath);
    }

    [Fact]
    public void Create_TasksLeftAlone_ShowsError_AndAsksBeforeMakingTheShortcut()
    {
        string? message = null;
        using var dlg = VsCodeDialog(_ => TasksResult.LeftAlone, (_, m) => { message = m; return true; });
        dlg.CreateForTest();

        Assert.Contains("has comments or isn't plain JSON", dlg.ErrorForTest);
        Assert.Contains("Claude won't start automatically", dlg.ErrorForTest);
        Assert.Contains("Create the shortcut anyway?", message);
        Assert.NotNull(dlg.CreatedPath);
        Assert.False(dlg.TaskAddedForTest);
    }

    [Fact]
    public void Create_TasksLeftAlone_Declined_WritesNothing()
    {
        using var dlg = VsCodeDialog(_ => TasksResult.LeftAlone, (_, _) => false);
        dlg.CreateForTest();

        Assert.Contains("has comments", dlg.ErrorForTest);
        Assert.Null(dlg.CreatedPath);
        Assert.Empty(Directory.GetFiles(_desktop));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Create_TasksIoError_ShowsReason_AndAsks(bool unauthorized)
    {
        string? message = null;
        using var dlg = VsCodeDialog(_ => throw (unauthorized ? new UnauthorizedAccessException("Access to the path is denied.") : new IOException("disk full")),
            (_, m) => { message = m; return false; });
        dlg.CreateForTest();

        Assert.Contains(unauthorized ? "Access to the path is denied." : "disk full", dlg.ErrorForTest);
        Assert.Contains("Couldn't add the Claude task", dlg.ErrorForTest);
        Assert.Contains("Create the shortcut anyway?", message);
        Assert.Null(dlg.CreatedPath);
        Assert.Empty(Directory.GetFiles(_desktop));
    }

    [Fact]
    public void Create_TasksIoError_Confirmed_StillCreates()
    {
        using var dlg = VsCodeDialog(_ => throw new IOException("x"), (_, _) => true);
        dlg.CreateForTest();

        Assert.NotNull(dlg.CreatedPath);
        Assert.EndsWith("--claude", DesktopShortcut.Read(dlg.CreatedPath!).Arguments);
    }

    [Fact]
    public void Create_ReplaceDeclined_DoesNotTouchTasks()
    {
        var called = false;
        using var dlg = Make(_app, confirm: (_, _) => false, ensureTasks: _ => { called = true; return TasksResult.Created; });
        dlg.KindForTest = ShortcutKind.VsCode;
        File.WriteAllText(DesktopShortcut.PathFor(_desktop, dlg.NameForTest), "x");
        dlg.CreateForTest();

        Assert.False(called);
    }
}
