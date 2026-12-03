using System.Diagnostics;
using System.Windows.Media;
using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

// The "From a link…" window, driven through its test accessors with fake fetch, preview and import functions (no network).
// Ported from ImportLinkDialogTests (WinForms); every assertion is kept.
[Collection(WpfCollection.Name)]
public class ImportLinkWindowTests
{
    private const string Link = "https://example.com/cfg/team.json?sig=SECRET123";

    private static ImportPreview OnePreview() => new(
        [new PreviewProfile("team", PreviewAction.Create, "Anthropic API", [], null, false)], [], [], false);

    private static ImportResult Done() => new(["team"], [], [], []);

    private sealed class Calls
    {
        public Uri? FetchedUri;
        public ImportHeader? FetchedHeader;
        public int Fetches, Previews, Imports;
        public bool? PreviewForce, ImportForce;
        public string Json = "{\"json\":true}";
        public Exception? FetchError, ImportError;
    }

    private static ImportLinkWindow Make(Calls c) => new(
        (uri, header, _) =>
        {
            c.Fetches++;
            c.FetchedUri = uri;
            c.FetchedHeader = header;
            return c.FetchError != null ? Task.FromException<string>(c.FetchError) : Task.FromResult(c.Json);
        },
        (json, force) => { c.Previews++; c.PreviewForce = force; return OnePreview(); },
        (json, force) =>
        {
            c.Imports++;
            c.ImportForce = force;
            if (c.ImportError != null) throw c.ImportError;
            return Done();
        });

    /// <summary>Closes a window the test made (WPF windows aren't disposable).</summary>
    private sealed class Closes(ImportLinkWindow w) : IDisposable
    {
        public void Dispose() => w.Close();
    }

    // Runs an async test body on the WPF thread, pumping its dispatcher until the body is done.
    private static void Run(Func<Task> body) => Sta.RunWpf(() =>
    {
        var task = body();
        var clock = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            Sta.DoEvents();
            if (clock.Elapsed > TimeSpan.FromSeconds(20)) throw new TimeoutException("The test body didn't finish.");
            Thread.Sleep(1);
        }
        task.GetAwaiter().GetResult();
    });

    private static string ReadLog(TempHome home)
    {
        var logs = Path.Combine(home.Paths.Root, "logs");
        return Directory.Exists(logs) ? string.Concat(Directory.GetFiles(logs).Select(AtomicFile.ReadAllTextShared)) : "";
    }

    [Fact]
    public void ImportDisabledUntilPreview() => Run(() =>
    {
        var dlg = Make(new Calls()); using var _c = new Closes(dlg);
        Assert.False(dlg.ImportEnabledForTest);
        dlg.LinkForTest = Link;
        Assert.False(dlg.ImportEnabledForTest);
        return Task.CompletedTask;
    });

    [Fact]
    public void Preview_EnablesImport_ThenEditingLinkDisablesIt() => Run(async () =>
    {
        var dlg = Make(new Calls()); using var _c = new Closes(dlg);
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();
        Assert.True(dlg.ImportEnabledForTest);
        dlg.LinkForTest = Link + "x";
        Assert.False(dlg.ImportEnabledForTest);
    });

    [Fact]
    public void EditingLinkAfterPreview_DisablesImport() => Run(async () => // also the header and the update choice
    {
        var dlg = Make(new Calls()); using var _c = new Closes(dlg);
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();
        dlg.HeaderNameForTest = "Authorization";
        Assert.False(dlg.ImportEnabledForTest);

        dlg.HeaderValueForTest = "v";
        await dlg.PreviewForTest();
        Assert.True(dlg.ImportEnabledForTest);
        dlg.HeaderValueForTest = "w";
        Assert.False(dlg.ImportEnabledForTest);

        await dlg.PreviewForTest();
        Assert.True(dlg.ImportEnabledForTest);
        dlg.UpdateExistingForTest = true; // the preview depends on it
        Assert.False(dlg.ImportEnabledForTest);
    });

    [Fact]
    public void Preview_ShowsFormattedText_MaskedSource() => Run(async () =>
    {
        var calls = new Calls { Json = "x" };
        var dlg = Make(calls); using var _c = new Closes(dlg);
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();

        Assert.Contains("Source: https://example.com/cfg/team.json?… (1 B)", dlg.PreviewTextForTest);
        Assert.Contains("team", dlg.PreviewTextForTest);
        Assert.DoesNotContain("SECRET123", dlg.PreviewTextForTest);
        Assert.Equal("", dlg.ErrorForTest);
        Assert.Equal(1, calls.Previews);
    });

    [Fact]
    public void Preview_ExistingProfile_PointsAtTheCheckbox_NotTheCliFlag() => Run(async () =>
    {
        var dlg = new ImportLinkWindow(
            (_, _, _) => Task.FromResult("{}"),
            (_, _) => new ImportPreview(
                [new PreviewProfile("team", PreviewAction.Skip, "exists; --force updates it", [], null, false)], [], [], false),
            (_, _) => Done());
        using var _c = new Closes(dlg);
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();

        Assert.Contains("skip (exists; tick Update existing profiles)", dlg.PreviewTextForTest);
        Assert.DoesNotContain("--force", dlg.PreviewTextForTest);
    });

    [Fact]
    public void Preview_Error_ShownInDialog() => Run(async () =>
    {
        var calls = new Calls { FetchError = new ClauderooException("The link returned 404 Not Found.") };
        var dlg = Make(calls); using var _c = new Closes(dlg);
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();

        Assert.Equal("The link returned 404 Not Found.", dlg.ErrorForTest);
        Assert.False(dlg.ImportEnabledForTest);
        Assert.Equal("", dlg.PreviewTextForTest);
        Assert.Equal(0, calls.Previews);
    });

    [Fact]
    public void Preview_BadLink_ShownInDialog_NoFetch() => Run(async () =>
    {
        var calls = new Calls();
        var dlg = Make(calls); using var _c = new Closes(dlg);
        dlg.LinkForTest = "http://example.com/a.json";
        await dlg.PreviewForTest();
        Assert.Equal("Only https:// links are supported.", dlg.ErrorForTest);
        Assert.Equal(0, calls.Fetches);

        dlg.LinkForTest = "";
        await dlg.PreviewForTest();
        Assert.NotEqual("", dlg.ErrorForTest);
        Assert.Equal(0, calls.Fetches);
    });

    [Fact]
    public void HeaderValue_Masked_NotInPreview() => Run(async () =>
    {
        var calls = new Calls();
        var dlg = Make(calls); using var _c = new Closes(dlg);
        // The value box is a PasswordBox, which never shows its text (WinForms: UseSystemPasswordChar).
        Assert.IsType<System.Windows.Controls.PasswordBox>(dlg.LabelledForTest[2].Box);
        dlg.LinkForTest = Link;
        dlg.HeaderNameForTest = "Authorization";
        dlg.HeaderValueForTest = "Bearer TOPSECRET";
        await dlg.PreviewForTest();

        Assert.Equal("Authorization", calls.FetchedHeader!.Name);
        Assert.Equal("Bearer TOPSECRET", calls.FetchedHeader.Value);
        Assert.DoesNotContain("TOPSECRET", dlg.PreviewTextForTest);
        Assert.DoesNotContain("TOPSECRET", dlg.ErrorForTest);
    });

    [Fact]
    public void HeaderValue_IsTrimmed_LikeTheCli() => Run(async () =>
    {
        var calls = new Calls();
        var dlg = Make(calls); using var _c = new Closes(dlg);
        dlg.LinkForTest = Link;
        dlg.HeaderNameForTest = "Authorization";
        dlg.HeaderValueForTest = " Bearer TOKEN\r\n ";
        await dlg.PreviewForTest();
        Assert.Equal("Bearer TOKEN", calls.FetchedHeader?.Value);
    });

    [Fact]
    public void HeaderValue_OnlyWhitespace_IsEmpty() => Run(async () =>
    {
        var calls = new Calls();
        var dlg = Make(calls); using var _c = new Closes(dlg);
        dlg.LinkForTest = Link;
        dlg.HeaderNameForTest = "Authorization";
        dlg.HeaderValueForTest = "  \r\n ";
        await dlg.PreviewForTest();
        Assert.Equal(0, calls.Fetches);
        Assert.Contains("Enter the value for header Authorization.", dlg.ErrorForTest);

        dlg.HeaderNameForTest = "";
        await dlg.PreviewForTest(); // a blank value with no name is no header at all
        Assert.Equal(1, calls.Fetches);
        Assert.Null(calls.FetchedHeader);
    });

    [Fact]
    public void Import_Success_LogsMaskedLink_NeverQueryOrHeader() => Run(async () =>
    {
        var (_, home, _) = CliTerminalTests.Make(); using var _h = home;
        AppLog.Start(home.Paths, "test");
        try
        {
            var dlg = Make(new Calls()); using var _c = new Closes(dlg);
            dlg.LinkForTest = Link;
            dlg.HeaderNameForTest = "x-api-key";
            dlg.HeaderValueForTest = "HEADERSECRET";
            await dlg.PreviewForTest();
            dlg.ImportForTest();
        }
        finally { AppLog.Stop(); }
        var log = ReadLog(home);
        Assert.Contains("Import: imported from https://example.com/cfg/team.json?…", log);
        Assert.DoesNotContain("SECRET123", log);
        Assert.DoesNotContain("HEADERSECRET", log);
    });

    [Fact]
    public void Import_Failure_LogsNothing() => Run(async () =>
    {
        var (_, home, _) = CliTerminalTests.Make(); using var _h = home;
        AppLog.Start(home.Paths, "test");
        try
        {
            var dlg = Make(new Calls { ImportError = new ClauderooException("nope") }); using var _c = new Closes(dlg);
            dlg.LinkForTest = Link;
            await dlg.PreviewForTest();
            dlg.ImportForTest();
        }
        finally { AppLog.Stop(); }
        Assert.DoesNotContain("imported from", ReadLog(home));
    });

    [Fact]
    public void HeaderNameWithoutValue_ShownInDialog() => Run(async () =>
    {
        var calls = new Calls();
        var dlg = Make(calls); using var _c = new Closes(dlg);
        dlg.LinkForTest = Link;
        dlg.HeaderNameForTest = "Authorization";
        await dlg.PreviewForTest();
        Assert.NotEqual("", dlg.ErrorForTest);
        Assert.Equal(0, calls.Fetches);
    });

    [Fact]
    public void Import_CallsImportWithForceChoice() => Run(async () =>
    {
        var calls = new Calls();
        var dlg = Make(calls);
        dlg.LinkForTest = Link;
        Assert.False(dlg.UpdateExistingForTest); // default off
        await dlg.PreviewForTest();
        dlg.ImportForTest(); // not shown as a dialog: Import closes the window
        Assert.False(calls.PreviewForce);
        Assert.False(calls.ImportForce);
        Assert.Equal(1, calls.Imports);
        Assert.NotNull(dlg.ResultForTest);

        var calls2 = new Calls();
        var dlg2 = Make(calls2);
        dlg2.LinkForTest = Link;
        dlg2.UpdateExistingForTest = true;
        await dlg2.PreviewForTest();
        dlg2.ImportForTest();
        Assert.True(calls2.PreviewForce);
        Assert.True(calls2.ImportForce);
    });

    [Fact]
    public void Import_Failure_ShownInDialog_NoResult() => Run(async () =>
    {
        var calls = new Calls { ImportError = new ClauderooException(TrayText.Busy) };
        var dlg = Make(calls); using var _c = new Closes(dlg);
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();
        dlg.ImportForTest();
        Assert.Equal(TrayText.Busy, dlg.ErrorForTest);
        Assert.Null(dlg.ResultForTest);
    });

    [Fact]
    public void Import_Disabled_DoesNothing() => Run(async () =>
    {
        var calls = new Calls();
        var dlg = Make(calls); using var _c = new Closes(dlg);
        dlg.LinkForTest = Link;
        dlg.ImportForTest(); // no preview yet
        Assert.Equal(0, calls.Imports);
        await dlg.PreviewForTest();
        dlg.LinkForTest = Link + "2";
        dlg.ImportForTest();
        Assert.Equal(0, calls.Imports);
    });

    [Fact]
    public void Cancel_DuringDownload_CancelsFetch_AndDisablesInputs() => Run(async () =>
    {
        var started = new TaskCompletionSource();
        CancellationToken seen = default;
        var dlg = new ImportLinkWindow(
            async (_, _, ct) => { seen = ct; started.SetResult(); await Task.Delay(Timeout.Infinite, ct); return ""; },
            (_, _) => OnePreview(), (_, _) => Done());
        using var _c = new Closes(dlg);
        dlg.LinkForTest = Link;
        var preview = dlg.PreviewForTest();
        await started.Task;
        Assert.True(dlg.BusyForTest);
        Assert.Equal("Downloading…", dlg.StatusForTest);
        Assert.False(dlg.LabelledForTest[0].Box.IsEnabled); // the inputs are disabled while it downloads
        dlg.CancelForTest();
        await preview;
        Assert.True(seen.IsCancellationRequested);
        Assert.False(dlg.BusyForTest);
        Assert.Equal("", dlg.ErrorForTest);
        Assert.False(dlg.ImportEnabledForTest);
    });

    [Fact]
    public void Close_ClearsHeaderValue() => Run(async () =>
    {
        var dlg = Make(new Calls());
        dlg.LinkForTest = Link;
        dlg.HeaderNameForTest = "X-Key";
        dlg.HeaderValueForTest = "secret";
        await dlg.PreviewForTest();
        dlg.CloseForTest();
        Assert.Equal("", dlg.HeaderValueForTest);
    });

    [Fact]
    public void Import_UnexpectedException_ShownInDialog() => Run(async () =>
    {
        var calls = new Calls { ImportError = new IOException("disk full") };
        var dlg = Make(calls); using var _c = new Closes(dlg);
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();
        dlg.ImportForTest();
        Assert.Equal("disk full", dlg.ErrorForTest);
        Assert.Null(dlg.ResultForTest);
    });

    [Fact]
    public void EachCaptionedBox_FollowsItsLabel_InTabOrder() => Run(() =>
    {
        var dlg = Make(new Calls()); using var _c = new Closes(dlg);
        Assert.Equal(3, dlg.LabelledForTest.Count);
        var previous = -1;
        foreach (var (caption, box) in dlg.LabelledForTest)
        {
            Assert.Same(box, caption.Target); // the caption's access key focuses its box
            Assert.True(caption.Content is string s && s.Contains('_'));
            Assert.True(box.TabIndex > previous); // each box comes after the one before
            previous = box.TabIndex;
        }
        return Task.CompletedTask;
    });

    [Fact]
    public void Footer_TabOrderFollowsTheVisualOrder_PreviewCancelImport() => Run(() =>
    {
        var dlg = Make(new Calls()); using var _c = new Closes(dlg);
        dlg.LinkForTest = Link;
        MainShellTests.Show(dlg);
        dlg.PreviewButtonForTest.IsEnabled = true;
        dlg.ImportButtonForTest.IsEnabled = true; // as after a preview, so Tab can reach it
        MainShellTests.FocusIn(dlg, dlg.PreviewButtonForTest);
        System.Windows.Input.Keyboard.Focus(dlg.PreviewButtonForTest);
        Assert.True(dlg.PreviewButtonForTest.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next)));
        Assert.Same(dlg.CancelButtonForTest, System.Windows.Input.Keyboard.FocusedElement);
        Assert.True(dlg.CancelButtonForTest.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next)));
        Assert.Same(dlg.ImportButtonForTest, System.Windows.Input.Keyboard.FocusedElement);
        Assert.True(dlg.CancelIsCancelForTest); // Esc
        Assert.True(dlg.PreviewIsDefaultForTest); // Enter
        return Task.CompletedTask;
    });

    [Fact]
    public void Enter_MovesToImport_OnceAPreviewIsReady_AndBackWhenItGoesStale() => Run(async () =>
    {
        var dlg = Make(new Calls()); using var _c = new Closes(dlg);
        Assert.True(dlg.PreviewIsDefaultForTest);
        Assert.False(dlg.ImportIsDefaultForTest);
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();
        Assert.True(dlg.ImportIsDefaultForTest); // the accent and Enter: Import
        Assert.False(dlg.PreviewIsDefaultForTest);
        Assert.Same(dlg.FindResource("DialogButton"), dlg.PreviewButtonForTest.Style);
        dlg.LinkForTest = Link + "x"; // stale: back to Preview
        Assert.True(dlg.PreviewIsDefaultForTest);
        Assert.False(dlg.ImportIsDefaultForTest);
        Assert.Same(dlg.FindResource("DialogPrimaryButton"), dlg.PreviewButtonForTest.Style);
    });

    [Fact]
    public void EditingAfterPreview_GreysOutOldPreview_AndSaysSo() => Run(async () =>
    {
        var dlg = Make(new Calls()); using var _c = new Closes(dlg);
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();
        var fresh = dlg.PreviewColorForTest;
        var text = dlg.PreviewTextForTest;
        dlg.LinkForTest = Link + "x";
        Assert.Equal(text, dlg.PreviewTextForTest);
        Assert.Equal(((SolidColorBrush)dlg.FindResource("Mute")).Color, dlg.PreviewColorForTest);
        Assert.NotEqual(fresh, dlg.PreviewColorForTest);
        Assert.Equal("Inputs changed. Preview again to import.", dlg.StatusForTest);
        await dlg.PreviewForTest();
        Assert.Equal(fresh, dlg.PreviewColorForTest);
        Assert.Equal("", dlg.StatusForTest);
    });

    [Fact]
    public void EditingWithoutPreview_SaysNothing() => Run(() =>
    {
        var dlg = Make(new Calls()); using var _c = new Closes(dlg);
        dlg.LinkForTest = Link;
        Assert.Equal("", dlg.StatusForTest);
        return Task.CompletedTask;
    });

    [Fact]
    public void Import_WhenShownAsDialog_SetsDialogResult() => Run(async () =>
    {
        var dlg = Make(new Calls());
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();
        _ = dlg.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => dlg.ImportForTest()); // fire and forget: runs inside ShowDialog's loop
        var ok = dlg.ShowAsDialog(default, Backdrop.None);
        Assert.True(ok);
        Assert.NotNull(dlg.ResultForTest);
    });

    [Fact]
    public void ShownInBothThemes_Opens() => Run(() =>
    {
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            var dlg = Make(new Calls()); using var _c = new Closes(dlg);
            WpfHost.ShowModeless(dlg, Backdrop.None);
            Sta.DoEvents();
            Assert.True(dlg.IsLoaded);
        }
        return Task.CompletedTask;
    });
}
