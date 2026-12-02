using System.Drawing;
using System.Windows.Forms;
using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

// The "From a link…" dialog, driven through its test accessors with fake fetch, preview and import functions (no network).
[Collection(WinFormsCollection.Name)]
public class ImportLinkDialogTests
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

    private static ImportLinkDialog Make(Calls c) => new(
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

    [Fact]
    public void ImportDisabledUntilPreview()
    {
        using var dlg = Make(new Calls());
        Assert.False(dlg.ImportEnabledForTest);
        dlg.LinkForTest = Link;
        Assert.False(dlg.ImportEnabledForTest);
    }

    [Fact]
    public async Task Preview_EnablesImport_ThenEditingLinkDisablesIt()
    {
        using var dlg = Make(new Calls());
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();
        Assert.True(dlg.ImportEnabledForTest);
        dlg.LinkForTest = Link + "x";
        Assert.False(dlg.ImportEnabledForTest);
    }

    [Fact]
    public async Task EditingLinkAfterPreview_DisablesImport() // also the header and the update choice
    {
        using var dlg = Make(new Calls());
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
    }

    [Fact]
    public async Task Preview_ShowsFormattedText_MaskedSource()
    {
        var calls = new Calls { Json = "x" };
        using var dlg = Make(calls);
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();

        Assert.Contains("Source: https://example.com/cfg/team.json?… (1 B)", dlg.PreviewTextForTest);
        Assert.Contains("team", dlg.PreviewTextForTest);
        Assert.DoesNotContain("SECRET123", dlg.PreviewTextForTest);
        Assert.Equal("", dlg.ErrorForTest);
        Assert.Equal(1, calls.Previews);
    }

    [Fact]
    public async Task Preview_ExistingProfile_PointsAtTheCheckbox_NotTheCliFlag()
    {
        using var dlg = new ImportLinkDialog(
            (_, _, _) => Task.FromResult("{}"),
            (_, _) => new ImportPreview(
                [new PreviewProfile("team", PreviewAction.Skip, "exists; --force updates it", [], null, false)], [], [], false),
            (_, _) => Done());
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();

        Assert.Contains("skip (exists; tick Update existing profiles)", dlg.PreviewTextForTest);
        Assert.DoesNotContain("--force", dlg.PreviewTextForTest);
    }

    [Fact]
    public async Task Preview_Error_ShownInDialog()
    {
        var calls = new Calls { FetchError = new ClauderooException("The link returned 404 Not Found.") };
        using var dlg = Make(calls);
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();

        Assert.Equal("The link returned 404 Not Found.", dlg.ErrorForTest);
        Assert.False(dlg.ImportEnabledForTest);
        Assert.Equal("", dlg.PreviewTextForTest);
        Assert.Equal(0, calls.Previews);
    }

    [Fact]
    public async Task Preview_BadLink_ShownInDialog_NoFetch()
    {
        var calls = new Calls();
        using var dlg = Make(calls);
        dlg.LinkForTest = "http://example.com/a.json";
        await dlg.PreviewForTest();
        Assert.Equal("Only https:// links are supported.", dlg.ErrorForTest);
        Assert.Equal(0, calls.Fetches);

        dlg.LinkForTest = "";
        await dlg.PreviewForTest();
        Assert.NotEqual("", dlg.ErrorForTest);
        Assert.Equal(0, calls.Fetches);
    }

    [Fact]
    public async Task HeaderValue_Masked_NotInPreview()
    {
        var calls = new Calls();
        using var dlg = Make(calls);
        Assert.True(dlg.HeaderValueMaskedForTest);
        dlg.LinkForTest = Link;
        dlg.HeaderNameForTest = "Authorization";
        dlg.HeaderValueForTest = "Bearer TOPSECRET";
        await dlg.PreviewForTest();

        Assert.Equal("Authorization", calls.FetchedHeader!.Name);
        Assert.Equal("Bearer TOPSECRET", calls.FetchedHeader.Value);
        Assert.DoesNotContain("TOPSECRET", dlg.PreviewTextForTest);
        Assert.DoesNotContain("TOPSECRET", dlg.ErrorForTest);
    }

    [Fact]
    public async Task HeaderValue_IsTrimmed_LikeTheCli()
    {
        var calls = new Calls();
        using var dlg = Make(calls);
        dlg.LinkForTest = Link;
        dlg.HeaderNameForTest = "Authorization";
        dlg.HeaderValueForTest = " Bearer TOKEN\r\n ";
        await dlg.PreviewForTest();
        Assert.Equal("Bearer TOKEN", calls.FetchedHeader?.Value);
    }

    [Fact]
    public async Task HeaderValue_OnlyWhitespace_IsEmpty()
    {
        var calls = new Calls();
        using var dlg = Make(calls);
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
    }

    [Fact]
    public async Task Import_Success_LogsMaskedLink_NeverQueryOrHeader()
    {
        var (_, home, _) = CliTerminalTests.Make(); using var _h = home;
        AppLog.Start(home.Paths, "test");
        try
        {
            using var dlg = Make(new Calls());
            dlg.LinkForTest = Link;
            dlg.HeaderNameForTest = "x-api-key";
            dlg.HeaderValueForTest = "HEADERSECRET";
            await dlg.PreviewForTest();
            dlg.ImportForTest();
        }
        finally { AppLog.Stop(); }
        var log = string.Concat(Directory.GetFiles(Path.Combine(home.Paths.Root, "logs")).Select(AtomicFile.ReadAllTextShared));
        Assert.Contains("Import: imported from https://example.com/cfg/team.json?…", log);
        Assert.DoesNotContain("SECRET123", log);
        Assert.DoesNotContain("HEADERSECRET", log);
    }

    [Fact]
    public async Task Import_Failure_LogsNothing()
    {
        var (_, home, _) = CliTerminalTests.Make(); using var _h = home;
        AppLog.Start(home.Paths, "test");
        try
        {
            using var dlg = Make(new Calls { ImportError = new ClauderooException("nope") });
            dlg.LinkForTest = Link;
            await dlg.PreviewForTest();
            dlg.ImportForTest();
        }
        finally { AppLog.Stop(); }
        var logs = Path.Combine(home.Paths.Root, "logs");
        var log = Directory.Exists(logs) ? string.Concat(Directory.GetFiles(logs).Select(AtomicFile.ReadAllTextShared)) : "";
        Assert.DoesNotContain("imported from", log);
    }

    [Fact]
    public async Task HeaderNameWithoutValue_ShownInDialog()
    {
        var calls = new Calls();
        using var dlg = Make(calls);
        dlg.LinkForTest = Link;
        dlg.HeaderNameForTest = "Authorization";
        await dlg.PreviewForTest();
        Assert.NotEqual("", dlg.ErrorForTest);
        Assert.Equal(0, calls.Fetches);
    }

    [Fact]
    public async Task Import_CallsImportWithForceChoice()
    {
        var calls = new Calls();
        using var dlg = Make(calls);
        dlg.LinkForTest = Link;
        Assert.False(dlg.UpdateExistingForTest); // default off
        await dlg.PreviewForTest();
        dlg.ImportForTest();
        Assert.False(calls.PreviewForce);
        Assert.False(calls.ImportForce);
        Assert.Equal(1, calls.Imports);
        Assert.NotNull(dlg.ResultForTest);

        var calls2 = new Calls();
        using var dlg2 = Make(calls2);
        dlg2.LinkForTest = Link;
        dlg2.UpdateExistingForTest = true;
        await dlg2.PreviewForTest();
        dlg2.ImportForTest();
        Assert.True(calls2.PreviewForce);
        Assert.True(calls2.ImportForce);
    }

    [Fact]
    public async Task Import_Failure_ShownInDialog_NoResult()
    {
        var calls = new Calls { ImportError = new ClauderooException(TrayText.Busy) };
        using var dlg = Make(calls);
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();
        dlg.ImportForTest();
        Assert.Equal(TrayText.Busy, dlg.ErrorForTest);
        Assert.Null(dlg.ResultForTest);
    }

    [Fact]
    public async Task Import_Disabled_DoesNothing()
    {
        var calls = new Calls();
        using var dlg = Make(calls);
        dlg.LinkForTest = Link;
        dlg.ImportForTest(); // no preview yet
        Assert.Equal(0, calls.Imports);
        await dlg.PreviewForTest();
        dlg.LinkForTest = Link + "2";
        dlg.ImportForTest();
        Assert.Equal(0, calls.Imports);
    }

    [Fact]
    public async Task Cancel_DuringDownload_CancelsFetch_AndDisablesInputs()
    {
        var started = new TaskCompletionSource();
        CancellationToken seen = default;
        using var dlg = new ImportLinkDialog(
            async (_, _, ct) => { seen = ct; started.SetResult(); await Task.Delay(Timeout.Infinite, ct); return ""; },
            (_, _) => OnePreview(), (_, _) => Done());
        dlg.LinkForTest = Link;
        var preview = dlg.PreviewForTest();
        await started.Task;
        Assert.True(dlg.BusyForTest);
        Assert.Equal("Downloading…", dlg.StatusForTest);
        dlg.CancelForTest();
        await preview;
        Assert.True(seen.IsCancellationRequested);
        Assert.False(dlg.BusyForTest);
        Assert.Equal("", dlg.ErrorForTest);
        Assert.False(dlg.ImportEnabledForTest);
    }

    [Fact]
    public async Task Close_ClearsHeaderValue()
    {
        using var dlg = Make(new Calls());
        dlg.LinkForTest = Link;
        dlg.HeaderNameForTest = "X-Key";
        dlg.HeaderValueForTest = "secret";
        await dlg.PreviewForTest();
        dlg.CloseForTest();
        Assert.Equal("", dlg.HeaderValueForTest);
    }

    [Fact]
    public async Task Import_UnexpectedException_ShownInDialog()
    {
        var calls = new Calls { ImportError = new IOException("disk full") };
        using var dlg = Make(calls);
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();
        dlg.ImportForTest();
        Assert.Equal("disk full", dlg.ErrorForTest);
        Assert.Null(dlg.ResultForTest);
    }

    [Fact]
    public void EachCaptionedBox_FollowsItsLabel_InTabOrder()
    {
        using var dlg = Make(new Calls());
        Assert.Equal(3, dlg.LabelledForTest.Count);
        foreach (var (caption, box) in dlg.LabelledForTest)
        {
            Assert.Same(caption.Parent, box.Parent);
            Assert.True(caption.UseMnemonic && caption.Text.Contains('&'));
            Assert.Equal(caption.Parent!.Controls.GetChildIndex(caption) + 1, box.Parent!.Controls.GetChildIndex(box));
            Assert.Equal(caption.TabIndex + 1, box.TabIndex);
        }
    }

    [Fact]
    public void ImportButton_IsBeforeCancel_InTabOrder()
    {
        using var dlg = Make(new Calls());
        Assert.True(dlg.ImportTabIndexForTest < dlg.CancelTabIndexForTest);
    }

    [Fact]
    public async Task EditingAfterPreview_GreysOutOldPreview_AndSaysSo()
    {
        using var dlg = Make(new Calls());
        dlg.LinkForTest = Link;
        await dlg.PreviewForTest();
        var fresh = dlg.PreviewColorForTest;
        var text = dlg.PreviewTextForTest;
        dlg.LinkForTest = Link + "x";
        Assert.Equal(text, dlg.PreviewTextForTest);
        Assert.Equal(SystemColors.GrayText, dlg.PreviewColorForTest);
        Assert.NotEqual(fresh, dlg.PreviewColorForTest);
        Assert.Equal("Inputs changed. Preview again to import.", dlg.StatusForTest);
        await dlg.PreviewForTest();
        Assert.Equal(fresh, dlg.PreviewColorForTest);
        Assert.Equal("", dlg.StatusForTest);
    }

    [Fact]
    public void EditingWithoutPreview_SaysNothing()
    {
        using var dlg = Make(new Calls());
        dlg.LinkForTest = Link;
        Assert.Equal("", dlg.StatusForTest);
    }
}
