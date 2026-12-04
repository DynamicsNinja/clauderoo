using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

// The Desktop shortcut dialog (ShortcutWindow, WPF): it collects folder, kind and name and writes the .lnk through DesktopShortcut.
[Collection(WpfCollection.Name)]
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

    public void Dispose() => Sta.RunWpf(() =>
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    });

    private ShortcutWindow Make(string? initial, Func<IWin32Window, string, bool>? confirm = null, Action? checkVsCode = null,
        Func<string, string?>? terminalProblem = null, Func<string, TasksResult>? ensureTasks = null,
        Func<IWin32Window, string, bool>? confirmWithoutTask = null, Func<string, string, string?, string>? ensureIcon = null) =>
        new("work", initial, _desktop, confirm ?? ((_, _) => true), () => _tray, checkVsCode ?? (() => { }),
            terminalProblem ?? (_ => null), ensureTasks ?? (_ => TasksResult.AlreadyThere), confirmWithoutTask ?? ((_, _) => true),
            new ClauderooPaths(_root), ensureIcon);

    [Fact]
    public void Icon_DefaultsToAppIcon_ColoursDisabled() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        Assert.Null(dlg.PictureForTest);
        Assert.False(dlg.ColoursEnabledForTest);
    });

    [Fact]
    public void PickingPicture_EnablesColours_Terracotta() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        dlg.PictureForTest = "code";
        Assert.Equal("code", dlg.PictureForTest);
        Assert.True(dlg.ColoursEnabledForTest);
        Assert.Equal("terracotta", dlg.ColourForTest);
        dlg.PictureForTest = null;
        Assert.False(dlg.ColoursEnabledForTest);
    });

    [Fact]
    public void UnknownPicture_Throws() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        Assert.Throws<ArgumentException>(() => dlg.PictureForTest = "nope");
        Assert.Null(dlg.PictureForTest);
    });

    [Fact]
    public void Create_DefaultEnsureIcon_WritesIconUnderIconsDir() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app); // no ensureIcon seam: the real composer and embedded pictures
        dlg.PictureForTest = "code";
        dlg.ColourForTest = "ocean";
        dlg.CreateForTest();

        var expected = Path.Combine(new ClauderooPaths(_root).IconsDir, "code-ocean.ico");
        Assert.NotNull(dlg.CreatedPath);
        Assert.True(File.Exists(expected));
        Assert.Equal(expected, DesktopShortcut.Read(dlg.CreatedPath!).IconPath);
        Assert.False(dlg.IconFellBackForTest);
    });

    [Fact]
    public void FolderTextbox_OpensWithNothingSelected() => Sta.RunWpf(() =>
    {
        var deep = Path.Combine(_root, new string('d', 120));
        Directory.CreateDirectory(deep);
        var dlg = Make(deep);
        WpfHost.ShowModeless(dlg);
        try
        {
            Sta.DoEvents();
            Assert.Equal(0, dlg.FolderSelectionLengthForTest);
            Assert.Equal(deep.Length, dlg.FolderSelectionStartForTest);
        }
        finally { dlg.Close(); }
    });

    [Fact]
    public void Tiles_And_Swatches_HaveNames() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        Assert.Equal(["clauderoo", .. ShortcutIcons.Pictures.Select(p => p.Name)], dlg.IconTileNamesForTest);
        Assert.Equal(21, dlg.IconTileNamesForTest.Count);
        Assert.Equal("Rocket", dlg.IconTileNamesForTest[1]);
        Assert.Equal("Heart", dlg.IconTileNamesForTest[^1]);
        Assert.Equal(20, dlg.ColourNamesForTest.Count);
        Assert.Equal("Ocean", dlg.ColourNamesForTest[1]);
    });

    [Fact]
    public void Create_WithPicture_UsesComposedIcon() => Sta.RunWpf(() =>
    {
        var ico = Path.Combine(_root, "made.ico");
        File.WriteAllText(ico, "x");
        (string, string)? asked = null;
        var dlg = Make(_app, ensureIcon: (p, c, _) => { asked = (p, c); return ico; });
        dlg.PictureForTest = "code";
        dlg.ColourForTest = "ocean";
        dlg.CreateForTest();

        Assert.Equal(("code", "ocean"), asked);
        Assert.Equal(ico, DesktopShortcut.Read(dlg.CreatedPath!).IconPath);
        Assert.False(dlg.IconFellBackForTest);
    });

    [Fact]
    public void Create_AppIcon_UsesTrayExe() => Sta.RunWpf(() =>
    {
        var called = false;
        var dlg = Make(_app, ensureIcon: (_, _, _) => { called = true; return "x"; });
        dlg.CreateForTest();

        Assert.False(called);
        Assert.Equal(_tray, DesktopShortcut.Read(dlg.CreatedPath!).IconPath);
    });

    [Fact]
    public void Create_IconFails_FallsBackToAppIcon_WithNote() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app, ensureIcon: (_, _, _) => throw new IOException("disk full"));
        dlg.PictureForTest = "code";
        dlg.CreateForTest();

        Assert.NotNull(dlg.CreatedPath);
        Assert.Equal(_tray, DesktopShortcut.Read(dlg.CreatedPath!).IconPath);
        Assert.True(dlg.IconFellBackForTest);
        Assert.Contains("icon", dlg.ErrorForTest);
    });

    [Fact]
    public void NoFolder_CreateDisabled() => Sta.RunWpf(() =>
    {
        var dlg = Make(null);
        Assert.False(dlg.CreateEnabledForTest);
        Assert.Equal("", dlg.NameForTest);
    });

    [Fact]
    public void InitialFolder_FillsDefaultName() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        Assert.Equal("Terminal · work · app", dlg.NameForTest);
        Assert.True(dlg.CreateEnabledForTest);
    });

    [Fact]
    public void DefaultName_FollowsKind_UntilEdited() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        dlg.KindForTest = ShortcutKind.VsCode;
        Assert.Equal("VS Code · work · app", dlg.NameForTest);
        dlg.NameForTest = "Mine";
        dlg.KindForTest = ShortcutKind.Terminal;
        Assert.Equal("Mine", dlg.NameForTest);
    });

    [Fact]
    public void EditedName_SurvivesFolderChange() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        dlg.NameForTest = "Mine";
        dlg.FolderForTest = _other;
        Assert.Equal("Mine", dlg.NameForTest);
    });

    [Fact]
    public void Create_WritesLnk() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        dlg.CreateForTest();

        var path = DesktopShortcut.PathFor(_desktop, dlg.NameForTest);
        Assert.True(File.Exists(path));
        Assert.Contains("terminal", DesktopShortcut.Read(path).Arguments);
        Assert.Equal(path, dlg.CreatedPath);
    });

    [Fact]
    public void Create_VsCodeMissing_ShowsError_WritesNothing() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app, checkVsCode: () =>
            throw new ClauderooException("VS Code ('code') was not found on PATH. Install it."));
        dlg.KindForTest = ShortcutKind.VsCode;
        dlg.CreateForTest();

        Assert.StartsWith("VS Code ('code') was not found", dlg.ErrorForTest);
        Assert.Null(dlg.CreatedPath);
        Assert.Empty(Directory.GetFiles(_desktop));
    });

    [Fact]
    public void Create_Existing_Declined_KeepsFile() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app, confirm: (_, _) => false);
        var path = DesktopShortcut.PathFor(_desktop, dlg.NameForTest);
        File.WriteAllText(path, "x");
        dlg.CreateForTest();

        Assert.Equal("x", File.ReadAllText(path));
        Assert.Null(dlg.CreatedPath);
    });

    [Fact]
    public void Create_Existing_Accepted_Replaces() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app, confirm: (_, _) => true);
        var path = DesktopShortcut.PathFor(_desktop, dlg.NameForTest);
        File.WriteAllText(path, "x");
        dlg.CreateForTest();

        Assert.NotNull(DesktopShortcut.Read(path));
        Assert.Equal(path, dlg.CreatedPath);
    });

    [Fact]
    public void Create_Existing_ConfirmIsOwnedByTheDialog_AndCannotReenter() => Sta.RunWpf(() =>
    {
        IWin32Window? owner = null;
        var asked = 0;
        ShortcutWindow? dlg = null;
        dlg = Make(_app, confirm: (o, _) =>
        {
            owner = o; asked++;
            dlg!.CreateForTest(); // a click that arrives while the prompt is up
            return true;
        });
        File.WriteAllText(DesktopShortcut.PathFor(_desktop, dlg.NameForTest), "x");
        dlg.CreateForTest();

        Assert.Same(dlg, owner);
        Assert.Equal(1, asked);
        Assert.NotNull(dlg.CreatedPath);
    });

    [Fact]
    public void Create_Terminal_FolderCmdRejects_ShowsError_WritesNothing() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app, terminalProblem: _ => "Command Prompt can't start in a folder whose path has any of");
        dlg.CreateForTest();

        Assert.StartsWith("Command Prompt can't start", dlg.ErrorForTest);
        Assert.Null(dlg.CreatedPath);
        Assert.Empty(Directory.GetFiles(_desktop));
    });

    [Fact]
    public void Create_VsCode_IgnoresTheTerminalCheck() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app, terminalProblem: _ => "no");
        dlg.KindForTest = ShortcutKind.VsCode;
        dlg.CreateForTest();

        Assert.NotNull(dlg.CreatedPath);
    });

    [Fact]
    public void StartClaude_OnlyForVsCode_DefaultTicked() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        dlg.KindForTest = ShortcutKind.Terminal;
        Assert.False(dlg.StartClaudeVisibleForTest);
        dlg.KindForTest = ShortcutKind.VsCode;
        Assert.True(dlg.StartClaudeVisibleForTest);
        Assert.True(dlg.StartClaudeForTest);
    });

    [Fact]
    public void Create_VsCodeStartClaude_WritesFlag() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        dlg.KindForTest = ShortcutKind.VsCode;
        dlg.StartClaudeForTest = true;
        dlg.CreateForTest();

        Assert.EndsWith("--claude --previous last", DesktopShortcut.Read(dlg.CreatedPath!).Arguments);
    });

    [Fact]
    public void Previous_DefaultLast_VisibleForTerminal() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        Assert.Equal("last", dlg.PreviousForTest);
        Assert.True(dlg.PreviousVisibleForTest);
    });

    [Fact]
    public void Previous_VsCode_VisibleOnlyWithStartClaude() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        dlg.KindForTest = ShortcutKind.VsCode;
        Assert.True(dlg.PreviousVisibleForTest);
        dlg.StartClaudeForTest = false;
        Assert.False(dlg.PreviousVisibleForTest);
        dlg.StartClaudeForTest = true;
        Assert.True(dlg.PreviousVisibleForTest);
        dlg.KindForTest = ShortcutKind.Terminal;
        Assert.True(dlg.PreviousVisibleForTest);
    });

    [Fact]
    public void Create_WritesPrevious() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        dlg.PreviousForTest = "ask";
        dlg.CreateForTest();

        Assert.EndsWith("--previous ask", DesktopShortcut.Read(dlg.CreatedPath!).Arguments);
    });

    [Fact]
    public void Create_VsCodeNoClaude_NoPrevious() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        dlg.KindForTest = ShortcutKind.VsCode;
        dlg.StartClaudeForTest = false;
        dlg.CreateForTest();

        Assert.DoesNotContain("--previous", DesktopShortcut.Read(dlg.CreatedPath!).Arguments);
    });

    [Fact]
    public void Create_VsCodeUnticked_NoFlag() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        dlg.KindForTest = ShortcutKind.VsCode;
        dlg.StartClaudeForTest = false;
        dlg.CreateForTest();

        Assert.DoesNotContain("--claude", DesktopShortcut.Read(dlg.CreatedPath!).Arguments);
    });

    private ShortcutWindow VsCodeDialog(Func<string, TasksResult> ensure, Func<IWin32Window, string, bool>? confirmWithoutTask = null)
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
    public void Create_VsCodeStartClaude_EnsuresTheTask_AndReportsWhenAdded(TasksResult result, bool added) => Sta.RunWpf(() =>
    {
        string? asked = null;
        var dlg = VsCodeDialog(d => { asked = d; return result; });
        dlg.CreateForTest();

        Assert.Equal(_app, asked);
        Assert.NotNull(dlg.CreatedPath);
        Assert.Equal(added, dlg.TaskAddedForTest);
        Assert.Equal("", dlg.ErrorForTest);
    });

    [Fact]
    public void Create_VsCodeUnticked_DoesNotTouchTasks() => Sta.RunWpf(() =>
    {
        var called = false;
        var dlg = VsCodeDialog(_ => { called = true; return TasksResult.Created; });
        dlg.StartClaudeForTest = false;
        dlg.CreateForTest();

        Assert.False(called);
        Assert.NotNull(dlg.CreatedPath);
        Assert.False(dlg.TaskAddedForTest);
    });

    [Fact]
    public void Create_Terminal_DoesNotTouchTasks() => Sta.RunWpf(() =>
    {
        var called = false;
        var dlg = Make(_app, ensureTasks: _ => { called = true; return TasksResult.Created; });
        dlg.CreateForTest();

        Assert.False(called);
        Assert.NotNull(dlg.CreatedPath);
    });

    [Fact]
    public void Create_TasksLeftAlone_ShowsError_AndAsksBeforeMakingTheShortcut() => Sta.RunWpf(() =>
    {
        string? message = null;
        var dlg = VsCodeDialog(_ => TasksResult.LeftAlone, (_, m) => { message = m; return true; });
        dlg.CreateForTest();

        Assert.Contains("has comments or isn't plain JSON", dlg.ErrorForTest);
        Assert.Contains("Claude won't start automatically", dlg.ErrorForTest);
        Assert.Contains("Create the shortcut anyway?", message);
        Assert.NotNull(dlg.CreatedPath);
        Assert.False(dlg.TaskAddedForTest);
    });

    [Fact]
    public void Create_TasksLeftAlone_Declined_WritesNothing() => Sta.RunWpf(() =>
    {
        var dlg = VsCodeDialog(_ => TasksResult.LeftAlone, (_, _) => false);
        dlg.CreateForTest();

        Assert.Contains("has comments", dlg.ErrorForTest);
        Assert.Null(dlg.CreatedPath);
        Assert.Empty(Directory.GetFiles(_desktop));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Create_TasksIoError_ShowsReason_AndAsks(bool unauthorized) => Sta.RunWpf(() =>
    {
        string? message = null;
        var dlg = VsCodeDialog(_ => throw (unauthorized ? new UnauthorizedAccessException("Access to the path is denied.") : new IOException("disk full")),
            (_, m) => { message = m; return false; });
        dlg.CreateForTest();

        Assert.Contains(unauthorized ? "Access to the path is denied." : "disk full", dlg.ErrorForTest);
        Assert.Contains("Couldn't add the Claude task", dlg.ErrorForTest);
        Assert.Contains("Create the shortcut anyway?", message);
        Assert.Null(dlg.CreatedPath);
        Assert.Empty(Directory.GetFiles(_desktop));
    });

    [Fact]
    public void Create_TasksIoError_Confirmed_StillCreates() => Sta.RunWpf(() =>
    {
        var dlg = VsCodeDialog(_ => throw new IOException("x"), (_, _) => true);
        dlg.CreateForTest();

        Assert.NotNull(dlg.CreatedPath);
        Assert.EndsWith("--claude --previous last", DesktopShortcut.Read(dlg.CreatedPath!).Arguments);
    });

    [Fact]
    public void Create_ReplaceDeclined_DoesNotTouchTasks() => Sta.RunWpf(() =>
    {
        var called = false;
        var dlg = Make(_app, confirm: (_, _) => false, ensureTasks: _ => { called = true; return TasksResult.Created; });
        dlg.KindForTest = ShortcutKind.VsCode;
        File.WriteAllText(DesktopShortcut.PathFor(_desktop, dlg.NameForTest), "x");
        dlg.CreateForTest();

        Assert.False(called);
    });

    // ---- the WPF look: both themes, segmented controls, access keys, names

    [Theory]
    [InlineData(AppTheme.Light)]
    [InlineData(AppTheme.Dark)]
    public void Shortcut_BothThemes_Render(AppTheme theme) => Sta.RunWpf(() =>
    {
        ThemeService.Apply(theme);
        var dlg = Make(_app);
        dlg.KindForTest = ShortcutKind.VsCode;
        dlg.PictureForTest = "code";
        dlg.ColourForTest = "ocean";
        dlg.ShowInTaskbar = false;
        WpfHost.ShowModeless(dlg, Backdrop.None);
        try
        {
            Sta.DoEvents();
            dlg.UpdateLayout();
            Assert.True(dlg.ActualWidth > 500 && dlg.ActualHeight > 400);
            Assert.True(dlg.PreviewHasImageForTest);

            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)dlg.ActualWidth, (int)dlg.ActualHeight, 96, 96,
                System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(dlg);
            var pixels = new byte[rtb.PixelWidth * rtb.PixelHeight * 4];
            rtb.CopyPixels(pixels, rtb.PixelWidth * 4, 0);
            Assert.Contains(pixels.Where((b, i) => i % 4 == 3), a => a > 0); // something was drawn

            if (Environment.GetEnvironmentVariable("CLAUDEROO_SHOTS") is { Length: > 0 } dir)
            {
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                using var f = File.Create(Path.Combine(dir, $"shortcut-{theme.ToString().ToLowerInvariant()}.png"));
                encoder.Save(f);
            }
        }
        finally { dlg.Close(); }
    });

    [Fact]
    public void Segments_AreNamed_AndSelectTheKind() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        var kind = (System.Windows.Controls.ListBox)dlg.FindName("KindList");
        var previous = (System.Windows.Controls.ListBox)dlg.FindName("PreviousList");
        Assert.Equal("Opens in", System.Windows.Automation.AutomationProperties.GetName(kind));
        Assert.Equal("Previous conversation", System.Windows.Automation.AutomationProperties.GetName(previous));
        Assert.Equal(2, kind.Items.Count);
        Assert.Equal(3, previous.Items.Count);
        Assert.Equal(ShortcutKind.Terminal, dlg.KindForTest);
        kind.SelectedIndex = 1;
        Assert.Equal(ShortcutKind.VsCode, dlg.KindForTest);
        Assert.True(dlg.StartClaudeVisibleForTest);
        previous.SelectedIndex = 2;
        Assert.Equal("new", dlg.PreviousForTest);
        Assert.Equal("Folder", System.Windows.Automation.AutomationProperties.GetName((System.Windows.DependencyObject)dlg.FindName("Folder")));
        Assert.Equal("Name", System.Windows.Automation.AutomationProperties.GetName((System.Windows.DependencyObject)dlg.FindName("ShortcutName")));
        Assert.Equal("Icon preview", System.Windows.Automation.AutomationProperties.GetName((System.Windows.DependencyObject)dlg.FindName("Preview")));
    });

    [Fact]
    public void AccessKeys_VsCodeTerminalBrowseCreate() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        WpfHost.ShowModeless(dlg, Backdrop.None);
        try
        {
            Sta.DoEvents();
            WpfWindowTestUtil.ActivateUntilActive(dlg);
            Assert.True(System.Windows.Input.AccessKeyManager.IsKeyRegistered(null, "V"));
            Assert.True(System.Windows.Input.AccessKeyManager.IsKeyRegistered(null, "T"));
            var vsCodeItem = (System.Windows.Controls.ListBoxItem)dlg.FindName("VsCodeItem");
            var terminalItem = (System.Windows.Controls.ListBoxItem)dlg.FindName("TerminalItem");
            var targets = new List<object?>();
            System.Windows.Input.AccessKeyManager.AddAccessKeyPressedHandler(dlg, (_, e) => targets.Add(e.Target));
            System.Windows.Input.AccessKeyManager.ProcessKey(null, "V", false);
            Assert.Equal(ShortcutKind.VsCode, dlg.KindForTest);
            Assert.True(vsCodeItem.IsSelected);
            Assert.Same(vsCodeItem, WpfWindowTestUtil.FocusedIn(dlg));
            Assert.Contains(vsCodeItem, targets);
            targets.Clear();
            System.Windows.Input.AccessKeyManager.ProcessKey(null, "T", false);
            Assert.Equal(ShortcutKind.Terminal, dlg.KindForTest);
            Assert.True(terminalItem.IsSelected);
            Assert.Same(terminalItem, WpfWindowTestUtil.FocusedIn(dlg));
            Assert.Contains(terminalItem, targets);
            Assert.Equal("_Create", ((System.Windows.Controls.Button)dlg.FindName("CreateButton")).Content);
            Assert.Equal("_Browse…", ((System.Windows.Controls.Button)dlg.FindName("BrowseButton")).Content);
            Assert.True(((System.Windows.Controls.Button)dlg.FindName("CreateButton")).IsDefault);
            Assert.True(((System.Windows.Controls.Button)dlg.FindName("CancelButton")).IsCancel);
        }
        finally { dlg.Close(); }
    });

    [Fact]
    public void Create_Closes_ShownWindow() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        var closed = false;
        dlg.Closed += (_, _) => closed = true;
        WpfHost.ShowModeless(dlg, Backdrop.None);
        Sta.DoEvents();
        dlg.CreateForTest();
        Sta.DoEvents();
        Assert.True(closed);
        Assert.NotNull(dlg.CreatedPath);
    });

    // ---- keyboard: tab order, landing on the chosen tile and dot, arrow keys

    private static System.Windows.IInputElement? FocusNext(System.Windows.UIElement from) =>
        from.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next))
            ? WpfWindowTestUtil.FocusedIn(from) : null;

    private static bool IsInside(object? element, object owner)
    {
        for (var d = element as System.Windows.DependencyObject; d is not null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
            if (ReferenceEquals(d, owner)) return true;
        return false;
    }

    private static string Describe(object? o) =>
        o is System.Windows.FrameworkElement { Name.Length: > 0 } fe ? fe.Name : o?.GetType().Name ?? "nothing";

    [Fact]
    public void TabOrder_IsFolder_Browse_OpensIn_StartClaude_Previous_Name_Tile_MoreIcons_Dot_Pin_Cancel_Create() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        dlg.KindForTest = ShortcutKind.VsCode;
        dlg.PictureForTest = "code";
        dlg.ColourForTest = "ocean";
        WpfHost.ShowModeless(dlg, Backdrop.None);
        try
        {
            Sta.DoEvents();
            WpfWindowTestUtil.ActivateUntilActive(dlg);
            var folder = (System.Windows.Controls.TextBox)dlg.FindName("Folder");
            var previous = (System.Windows.Controls.ListBox)dlg.FindName("PreviousList");
            System.Windows.Input.Keyboard.Focus(folder);
            Assert.Same(folder, WpfWindowTestUtil.FocusedIn(dlg));

            object[] expected =
            [
                dlg.FindName("BrowseButton"), dlg.FindName("VsCodeItem"), dlg.FindName("StartClaude"),
                previous.ItemContainerGenerator.ContainerFromIndex(0), dlg.FindName("ShortcutName"),
                dlg.SelectedTileForTest!, dlg.MoreIconsButtonForTest, dlg.SelectedDotForTest!, dlg.FindName("PinCheck"),
                dlg.FindName("CancelButton"),
                dlg.FindName("CreateButton"), // as they show
            ];
            foreach (var want in expected)
            {
                var got = FocusNext((System.Windows.UIElement)WpfWindowTestUtil.FocusedIn(dlg)!);
                // a text box or switch may hand the focus to a part of itself: compare by the owning control
                Assert.True(ReferenceEquals(want, got) || IsInside(got, want),
                    $"expected {Describe(want)}, focus is on {Describe(got)}");
            }
        }
        finally { dlg.Close(); }
    });

    [Fact]
    public void ColourDot_FocusRing_IsKeyboardOnly_AClickShowsNoRing() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        dlg.PictureForTest = "code";
        WpfHost.ShowModeless(dlg, Backdrop.None);
        try
        {
            Sta.DoEvents();
            WpfWindowTestUtil.ActivateUntilActive(dlg);
            var dot = (System.Windows.Controls.RadioButton)dlg.SelectedDotForTest!;
            // The ring is the FocusVisualStyle, which WPF draws for keyboard focus only; the template has no focus trigger
            // that a click would set off (it had one on IsKeyboardFocused, which a click sets too).
            Assert.Same(dlg.FindResource("DotFocusVisual"), dot.FocusVisualStyle);
            Assert.DoesNotContain(dot.Template.Triggers.OfType<System.Windows.Trigger>(), t =>
                t.Property == System.Windows.UIElement.IsKeyboardFocusedProperty || t.Property == System.Windows.UIElement.IsFocusedProperty);
            // Clicked (focused by the mouse): the dot draws only itself and its chosen ring, no focus ellipse of its own.
            dot.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount,
                System.Windows.Input.MouseButton.Left) { RoutedEvent = System.Windows.UIElement.MouseLeftButtonDownEvent });
            dot.Focus();
            Sta.DoEvents();
            Assert.True(dot.IsKeyboardFocused);
            Assert.Equal(["Dot", "Ring"], MainShellTests.Visible<System.Windows.Shapes.Ellipse>(dot).Select(e => e.Name));
        }
        finally { dlg.Close(); }
    });

    [Fact]
    public void IconStrips_ShareOneColumnPitch_LeftAligned() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        WpfHost.ShowModeless(dlg, Backdrop.None);
        try
        {
            Sta.DoEvents();
            var tiles = (System.Windows.Controls.Primitives.UniformGrid)dlg.FindName("Tiles");
            var dots = (System.Windows.Controls.Primitives.UniformGrid)dlg.FindName("Swatches");
            // Both strips are left-aligned on a 40 px pitch (34 cells, 6 apart), so column n of one sits over column n of the other.
            Assert.Equal(40, tiles.ActualWidth / tiles.Columns, 1);
            Assert.Equal(40, dots.ActualWidth / dots.Columns, 1);
            Assert.Equal(System.Windows.HorizontalAlignment.Left, tiles.HorizontalAlignment);
            Assert.Equal(System.Windows.HorizontalAlignment.Left, dots.HorizontalAlignment);
        }
        finally { dlg.Close(); }
    });

    [Fact]
    public void Tab_IntoIconGrids_LandsOnTheChosenTileAndDot() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        dlg.PictureForTest = "bolt";
        dlg.ColourForTest = "ocean";
        WpfHost.ShowModeless(dlg, Backdrop.None);
        try
        {
            Sta.DoEvents();
            WpfWindowTestUtil.ActivateUntilActive(dlg);
            var name = (System.Windows.Controls.TextBox)dlg.FindName("ShortcutName");
            System.Windows.Input.Keyboard.Focus(name);
            Assert.Same(dlg.SelectedTileForTest, FocusNext(name));
            Assert.Same(dlg.MoreIconsButtonForTest, FocusNext(dlg.SelectedTileForTest!)); // More icons…, after the quick picks
            Assert.Same(dlg.SelectedDotForTest, FocusNext(dlg.MoreIconsButtonForTest));
            Assert.Equal("bolt", dlg.PictureForTest);
            Assert.Equal("ocean", dlg.ColourForTest);
        }
        finally { dlg.Close(); }
    });

    private static void PressKey(System.Windows.UIElement target, System.Windows.Input.Key key)
    {
        var source = System.Windows.PresentationSource.FromVisual(target);
        target.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, Environment.TickCount, key)
            { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
    }

    [Theory]
    [InlineData(System.Windows.Input.Key.Right)]
    [InlineData(System.Windows.Input.Key.Down)]
    [InlineData(System.Windows.Input.Key.Left)]
    [InlineData(System.Windows.Input.Key.Up)]
    public void ArrowKeys_MoveTheChosenTileAndDot_AndUpdateThePreview(System.Windows.Input.Key key) => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        dlg.PictureForTest = "code";
        WpfHost.ShowModeless(dlg, Backdrop.None);
        try
        {
            Sta.DoEvents();
            WpfWindowTestUtil.ActivateUntilActive(dlg);
            var before = dlg.PreviewSourceForTest;

            var tile = dlg.SelectedTileForTest!;
            System.Windows.Input.Keyboard.Focus(tile);
            PressKey(tile, key);
            Sta.DoEvents();
            Assert.NotEqual("code", dlg.PictureForTest);
            Assert.NotNull(dlg.PictureForTest);
            Assert.Same(dlg.SelectedTileForTest, WpfWindowTestUtil.FocusedIn(dlg));
            Assert.NotSame(before, dlg.PreviewSourceForTest);

            var colour = dlg.ColourForTest;
            before = dlg.PreviewSourceForTest;
            var dot = (System.Windows.Controls.RadioButton)dlg.SelectedDotForTest!;
            System.Windows.Input.Keyboard.Focus(dot);
            PressKey(dot, key);
            Sta.DoEvents();
            Assert.NotEqual(colour, dlg.ColourForTest);
            Assert.Same(dlg.SelectedDotForTest, WpfWindowTestUtil.FocusedIn(dlg));
            Assert.NotSame(before, dlg.PreviewSourceForTest);
        }
        finally { dlg.Close(); }
    });

    [Fact]
    public void ArrowKeys_WrapRound_AtEitherEnd() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        WpfHost.ShowModeless(dlg, Backdrop.None);
        try
        {
            Sta.DoEvents();
            WpfWindowTestUtil.ActivateUntilActive(dlg);
            var pictures = ShortcutIcons.Pictures.ToList();
            dlg.PictureForTest = pictures[^1].Id; // the last tile
            var tile = dlg.SelectedTileForTest!;
            System.Windows.Input.Keyboard.Focus(tile);
            PressKey(tile, System.Windows.Input.Key.Right);
            Sta.DoEvents();
            Assert.Null(dlg.PictureForTest); // round to the first tile: the app icon
            Assert.Same(dlg.SelectedTileForTest, WpfWindowTestUtil.FocusedIn(dlg));

            PressKey(dlg.SelectedTileForTest!, System.Windows.Input.Key.Left);
            Sta.DoEvents();
            Assert.Equal(pictures[^1].Id, dlg.PictureForTest); // and back round to the last

            var colours = ShortcutIcons.Colors.ToList();
            dlg.ColourForTest = colours[0].Id;
            var dot = (System.Windows.Controls.RadioButton)dlg.SelectedDotForTest!;
            System.Windows.Input.Keyboard.Focus(dot);
            PressKey(dot, System.Windows.Input.Key.Up);
            Sta.DoEvents();
            Assert.Equal(colours[^1].Id, dlg.ColourForTest);
            PressKey(dlg.SelectedDotForTest!, System.Windows.Input.Key.Down);
            Sta.DoEvents();
            Assert.Equal(colours[0].Id, dlg.ColourForTest);
            Assert.Same(dlg.SelectedDotForTest, WpfWindowTestUtil.FocusedIn(dlg));
        }
        finally { dlg.Close(); }
    });

    [Fact]
    public void ArrowKeys_SkipADisabledDot() => Sta.RunWpf(() =>
    {
        var dlg = Make(_app);
        dlg.PictureForTest = "code"; // the dots are enabled with a picture
        WpfHost.ShowModeless(dlg, Backdrop.None);
        try
        {
            Sta.DoEvents();
            WpfWindowTestUtil.ActivateUntilActive(dlg);
            var colours = ShortcutIcons.Colors.ToList();
            dlg.ColourForTest = colours[0].Id;
            var dots = ((System.Windows.Controls.Panel)dlg.FindName("Swatches")).Children.OfType<System.Windows.Controls.RadioButton>().ToList();
            dots[1].IsEnabled = false;
            System.Windows.Input.Keyboard.Focus(dots[0]);
            PressKey(dots[0], System.Windows.Input.Key.Right);
            Sta.DoEvents();
            Assert.Equal(colours[2].Id, dlg.ColourForTest);
            Assert.Same(dots[2], WpfWindowTestUtil.FocusedIn(dlg));
            PressKey(dots[2], System.Windows.Input.Key.Left);
            Sta.DoEvents();
            Assert.Equal(colours[0].Id, dlg.ColourForTest);
        }
        finally { dlg.Close(); }
    });
}
