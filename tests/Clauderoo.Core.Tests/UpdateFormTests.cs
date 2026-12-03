using System.Net;
using System.Reflection;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

[Collection(WpfCollection.Name)]
public class UpdateFormTests
{
    [Fact]
    public void StatusText_IsVisible_NotSqueezedToNothing() => Sta.RunWpf(() =>
    {
        // Never the network: the window is told not to look for the latest version, and shown at its first step instead.
        var form = new UpdateForm("nobody-xyz/none-xyz", () => true) { AutoStart = false };
        form.Left = -20000;
        form.Top = -20000;
        form.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
        form.ShowActivated = false;
        WpfHost.ShowModeless(form);
        form.Step("Looking for the latest version…", $"You have {AppVersion.Current}.");
        Sta.DoEvents();
        var labels = new[] { form.Status, form.Detail };
        Assert.All(labels, l =>
        {
            Assert.True(l.Text.Length > 0);
            Assert.True(l.ActualWidth > 100, $"'{l.Text}' is {l.ActualWidth}px wide");
            Assert.True(l.ActualHeight > 0);
        });
        form.Close();
        Assert.True(form.IsClosed);
    });

    [Fact]
    public void Buttons_CancelIsEscape_UpdateNowStartsHidden() => Sta.RunWpf(() =>
    {
        var form = new UpdateForm("nobody-xyz/none-xyz", () => true) { AutoStart = false };
        Assert.True(form.CloseButton.IsCancel);
        Assert.Equal("Cancel", form.CloseButton.Content);
        Assert.Equal(System.Windows.Visibility.Collapsed, form.Go.Visibility);
        Assert.Contains("_Update now", form.Go.Content.ToString());
        Assert.Equal("Update progress", System.Windows.Automation.AutomationProperties.GetName(form.Bar));
        Assert.Equal("Update", form.Title);
    });

    // ---------- closing: the window is modeless, so IsCancel does nothing; the buttons and Esc close it themselves ----------

    private sealed class FakeHttp(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request, ct);
    }

    private static HttpResponseMessage Json(string tag) => new(HttpStatusCode.OK)
    {
        Content = new StringContent($$"""
            {"tag_name":"{{tag}}","assets":[
              {"name":"clauderoo-1-win-x64.zip","browser_download_url":"https://example.test/z.zip"},
              {"name":"clauderoo-1-win-x64.zip.sha256","browser_download_url":"https://example.test/z.sha"}]}
            """),
    };

    /// <summary>The release lookup answers <paramref name="release"/>; a download waits until the window cancels it.</summary>
    private static Func<HttpMessageHandler> Server(Func<HttpResponseMessage> release) => () => new FakeHttp(async (req, ct) =>
    {
        if (req.RequestUri!.AbsoluteUri.Contains("api.github.com")) return release();
        await Task.Delay(Timeout.Infinite, ct); // the download: never finishes by itself
        throw new InvalidOperationException();
    });

    private static UpdateForm Show(Func<HttpMessageHandler> handler, bool askFirst = false, bool autoStart = true)
    {
        var form = new UpdateForm("me/clauderoo", () => true, askFirst) { HandlerFactory = handler, AutoStart = autoStart };
        form.Left = -20000;
        form.Top = -20000;
        form.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
        form.ShowActivated = false;
        WpfHost.ShowModeless(form);
        return form;
    }

    private static void WaitFor(Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!done())
        {
            Assert.True(DateTime.UtcNow < until, "timed out waiting for the window");
            Sta.DoEvents();
            Thread.Sleep(10);
        }
    }

    private static void Press(UpdateForm f) => f.CloseButton.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    private static void Esc(UpdateForm f) => f.RaiseEvent(new System.Windows.Input.KeyEventArgs(Keyboard.PrimaryDevice, System.Windows.PresentationSource.FromVisual(f)!, 0, Key.Escape)
    {
        RoutedEvent = Keyboard.PreviewKeyDownEvent,
    });

    [Fact]
    public void NotNow_ClosesTheAskFirstPrompt() => Sta.RunWpf(() =>
    {
        var form = Show(Server(() => Json("v99.0.0")), askFirst: true);
        WaitFor(() => form.Go.Visibility == System.Windows.Visibility.Visible);
        Assert.Equal("Not now", form.CloseButton.Content);
        Assert.Contains("99.0.0", form.StatusText);
        Press(form);
        Assert.True(form.IsClosed);
    });

    [Fact]
    public void Cancel_DuringTheDownload_CancelsTheTokenAndCloses() => Sta.RunWpf(() =>
    {
        var form = Show(Server(() => Json("v99.0.0")));
        WaitFor(() => form.StatusText.StartsWith("Downloading"));
        Assert.Equal("Cancel", form.CloseButton.Content);
        var token = form.Token;
        Assert.False(token.IsCancellationRequested);
        Press(form);
        Assert.True(form.IsClosed);
        Assert.True(token.IsCancellationRequested);
    });

    [Fact]
    public void Close_AfterUpToDate_AndAfterAFailure_Closes() => Sta.RunWpf(() =>
    {
        var upToDate = Show(Server(() => Json("v0.0.0")));
        WaitFor(() => Equals(upToDate.CloseButton.Content, "Close"));
        Assert.Contains("up to date", upToDate.StatusText);
        Press(upToDate);
        Assert.True(upToDate.IsClosed);

        var failed = Show(Server(() => new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        WaitFor(() => Equals(failed.CloseButton.Content, "Close"));
        Assert.Contains("reach GitHub", failed.StatusText);
        Press(failed);
        Assert.True(failed.IsClosed);
    });

    [Fact]
    public void Esc_Closes() => Sta.RunWpf(() =>
    {
        var form = Show(Server(() => Json("v99.0.0")), autoStart: false);
        Sta.DoEvents();
        Esc(form);
        Assert.True(form.IsClosed);
    });

    [Fact]
    public void WhileInstalling_EscAndCloseDoNotClose() => Sta.RunWpf(() =>
    {
        var form = Show(Server(() => Json("v99.0.0")), autoStart: false);
        Sta.DoEvents();
        var installing = typeof(UpdateForm).GetField("_installing", BindingFlags.NonPublic | BindingFlags.Instance)!;
        installing.SetValue(form, true);
        Esc(form);
        Assert.False(form.IsClosed);
        Press(form);
        Assert.False(form.IsClosed);
        Assert.False(form.Token.IsCancellationRequested);
        installing.SetValue(form, false);
        Press(form);
        Assert.True(form.IsClosed);
    });

    [Fact]
    public void AfterTheInstall_TheTrayStays_SaysItRunsTheNewVersionNextTime_AndCloses() => Sta.RunWpf(() =>
    {
        // The main window's Cancel kept the old tray (RestartSelf returned false): no "Restarting…" left hanging.
        var asked = 0;
        var form = new UpdateForm("nobody-xyz/none-xyz", () => { asked++; return false; }) { AutoStart = false };
        form.Left = -20000;
        form.Top = -20000;
        form.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
        form.ShowActivated = false;
        WpfHost.ShowModeless(form);
        form.Step("Updated to 99.0.0. Restarting clauderoo…");
        form.CloseButton.IsEnabled = false;
        form.Restart("99.0.0");
        Assert.Equal(1, asked);
        Assert.Equal("Updated to 99.0.0.", form.StatusText);
        Assert.Equal("clauderoo runs the new version the next time it starts.", form.DetailText);
        Assert.Equal(100, form.Bar.Value);
        Assert.Equal("Close", form.CloseButton.Content);
        Assert.True(form.CloseButton.IsEnabled);
        Press(form);
        Assert.True(form.IsClosed);

        // Restarted (true): the tray closes this window itself; the text isn't replaced.
        var restarting = new UpdateForm("nobody-xyz/none-xyz", () => true) { AutoStart = false };
        restarting.Step("Updated to 99.0.0. Restarting clauderoo…");
        restarting.Restart("99.0.0");
        Assert.Equal("Updated to 99.0.0. Restarting clauderoo…", restarting.StatusText);
    });

    // ---------- C-21: the first frame and the end states ----------

    [Fact]
    public void FirstFrame_AlreadySaysWhatsHappening() => Sta.RunWpf(() =>
    {
        // Before the window is shown (and the check starts): never a blank heading over a floating bar.
        var form = new UpdateForm("nobody-xyz/none-xyz", () => true) { AutoStart = false };
        Assert.Equal("Looking for the latest version…", form.StatusText);
        Assert.Equal($"You have {AppVersion.Current}.", form.DetailText);
        Assert.Null(form.StatusState);
        Assert.Equal(System.Windows.Visibility.Visible, form.Bar.Visibility);
    });

    [Fact]
    public void Failure_HidesTheBar_ShowsTheErrorGlyph_AndTryAgainRunsItAgain() => Sta.RunWpf(() =>
    {
        var calls = 0;
        var form = Show(() => new FakeHttp((_, _) =>
        {
            calls++;
            return Task.FromResult(calls == 1 ? new HttpResponseMessage(HttpStatusCode.InternalServerError) : Json("v0.0.0"));
        }));
        try
        {
            WaitFor(() => form.TryAgain.Visibility == System.Windows.Visibility.Visible);
            Assert.Contains("reach GitHub", form.StatusText);
            Assert.Equal(FieldMessage.Error, form.StatusState);
            Assert.Equal(System.Windows.Visibility.Collapsed, form.Bar.Visibility); // no empty track that reads as stalled
            Assert.True(form.TryAgain.IsDefault); // Enter tries again
            Assert.Same(form.FindResource("DialogPrimaryButton"), form.TryAgain.Style);
            Assert.Equal("Close", form.CloseButton.Content);
            Assert.Equal(System.Windows.Visibility.Collapsed, form.Go.Visibility);

            form.TryAgain.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.Equal(System.Windows.Visibility.Collapsed, form.TryAgain.Visibility);
            WaitFor(() => form.StatusText.Contains("up to date"));
            Assert.Equal(2, calls);
            Assert.Equal(FieldMessage.Success, form.StatusState); // the check mark
            Assert.Equal(System.Windows.Visibility.Collapsed, form.Detail.Visibility); // nothing to say: no empty band
            Assert.Equal(System.Windows.Visibility.Collapsed, form.Bar.Visibility);
            Assert.Equal(System.Windows.Visibility.Collapsed, form.TryAgain.Visibility);
            Assert.False(form.TryAgain.IsDefault);
        }
        finally { form.Close(); }
    });

    [Fact]
    public void Footer_IsCancelThenThePrimary_LeftToRight() => Sta.RunWpf(() =>
    {
        var form = new UpdateForm("nobody-xyz/none-xyz", () => true) { AutoStart = false };
        var actions = (System.Windows.Controls.Panel)form.CloseButton.Parent;
        Assert.Equal([form.CloseButton, form.Go, form.TryAgain], actions.Children.Cast<object>());
    });

    [Fact]
    public void AfterTheAskFirstPrompt_AFailure_LeavesOnlyTryAgainAsTheDefault() => Sta.RunWpf(() =>
    {
        var form = Show(Server(() => Json("v99.0.0")), askFirst: true);
        try
        {
            WaitFor(() => form.Go.Visibility == System.Windows.Visibility.Visible);
            Assert.True(form.Go.IsDefault);
            typeof(UpdateForm).GetMethod("Finish", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(form, ["The update failed.", "x", false]);
            Assert.False(form.Go.IsDefault);
            Assert.True(form.TryAgain.IsDefault);
        }
        finally { form.Close(); }
    });
}
