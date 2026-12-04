using System.ComponentModel;
using System.Diagnostics;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>
/// "Update now": finds the latest release, downloads and verifies it, installs it, then asks the tray to restart so
/// the new version takes over. Every step shows here; nothing opens a terminal.
/// </summary>
internal sealed partial class UpdateForm : ClauderooWindow
{
    private readonly string _repo;
    private readonly Func<bool> _restart;
    private readonly bool _askFirst;
    private readonly Action<ReleaseInfo?> _checked;
    private TaskCompletionSource<bool>? _confirm;
    private readonly CancellationTokenSource _cts = new();
    private bool _installing;
    private bool _started;

    /// <summary>Test seam: false keeps the window from checking GitHub when it opens (tests never use the network).</summary>
    internal bool AutoStart { get; set; } = true;

    /// <summary>True once the window has closed (the tray opens a new one then).</summary>
    internal bool IsClosed { get; private set; }

    /// <summary>What the window shows now: the step, and under it the detail (for tests).</summary>
    internal string StatusText => Status.Text;
    internal string DetailText => Detail.Text;

    /// <param name="restart">
    /// Runs on the UI thread after a successful install: starts the new tray and exits this one (true), or returns false
    /// when this one stays (the main window's Cancel on unsaved changes).
    /// </param>
    /// <param name="askFirst">"Check for updates now": when a newer version exists, wait for Update now instead of installing.</param>
    /// <param name="checkedLatest">Runs on the UI thread with what GitHub reported (null: no release with a download).</param>
    public UpdateForm(string repo, Func<bool> restart, bool askFirst = false, Action<ReleaseInfo?>? checkedLatest = null)
    {
        _repo = repo;
        _restart = restart;
        _askFirst = askFirst;
        _checked = checkedLatest ?? (_ => { });
        InitializeComponent();
        // The first frame already says what's happening (C-21): the check starts once it's up.
        Step("Looking for the latest version…", $"You have {AppVersion.Current}.");
        // Starts once the first frame is up, as the WinForms window did on Shown.
        ContentRendered += (_, _) =>
        {
            if (_started || !AutoStart) return;
            _started = true;
            _ = RunAsync();
        };
    }

    // Cancel, Not now, Close and Esc: IsCancel only works for ShowDialog, and this window is shown modeless. While the
    // install runs OnClosing refuses (and the button is disabled).
    private void OnClose(object sender, System.Windows.RoutedEventArgs e) => Close();

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape && !e.Handled)
        {
            e.Handled = true;
            Close();
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    /// <summary>Test seam: the HTTP handler the update check and download use (default: a real one).</summary>
    internal Func<HttpMessageHandler>? HandlerFactory { get; set; }

    /// <summary>Cancelled when the window closes (for tests).</summary>
    internal CancellationToken Token => _cts.Token;

    private void OnGo(object sender, System.Windows.RoutedEventArgs e)
    {
        Go.Visibility = System.Windows.Visibility.Collapsed;
        _confirm?.TrySetResult(true);
    }

    internal void Step(string status, string detail = "")
    {
        Status.Text = status;
        Detail.Text = detail;
        Detail.Visibility = System.Windows.Visibility.Visible; // keeps its lines while running, so the window doesn't jump
        HeadingGlyph.Set(StatusGlyph, null);
        FieldMessage.Announce(Status);
    }

    /// <summary>
    /// The end: the bar goes (an empty track reads as stalled), the heading gets the check mark or the error glyph, and a
    /// failure offers Try again, which takes Enter and the focus (C-21).
    /// </summary>
    private void Finish(string status, string detail = "", bool ok = false)
    {
        Step(status, detail);
        HeadingGlyph.Set(StatusGlyph, ok ? FieldMessage.Success : FieldMessage.Error);
        Bar.IsIndeterminate = false;
        Bar.Value = ok ? 100 : 0;
        Bar.Visibility = System.Windows.Visibility.Collapsed;
        if (detail.Length == 0) Detail.Visibility = System.Windows.Visibility.Collapsed; // no empty band under a bare heading
        Go.Visibility = System.Windows.Visibility.Collapsed;
        Go.IsDefault = false; // after the ask-first prompt: only Try again (on a failure) takes Enter
        CloseButton.Content = "Close";
        CloseButton.IsEnabled = true;
        TryAgain.Visibility = ok ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
        TryAgain.IsDefault = !ok;
        if (!ok && IsActive) TryAgain.Focus();
    }

    /// <summary>The heading's glyph: Error, Success or null while it runs (for tests).</summary>
    internal string? StatusState => HeadingGlyph.State(StatusGlyph);

    // Try again: back to the first step, with the bar, and the check runs again from the start.
    private void OnTryAgain(object sender, System.Windows.RoutedEventArgs e)
    {
        if (_running) return;
        TryAgain.Visibility = System.Windows.Visibility.Collapsed;
        TryAgain.IsDefault = false;
        Bar.Visibility = System.Windows.Visibility.Visible;
        Bar.IsIndeterminate = true;
        CloseButton.Content = "Cancel";
        CloseButton.Focus();
        _ = RunAsync();
    }

    /// <summary>
    /// After the install: the tray restarts on the new version. When it stays instead (Cancel on the main window's
    /// unsaved changes), the window says so and can be closed.
    /// </summary>
    internal void Restart(string version)
    {
        CloseButton.IsEnabled = true;
        if (!_restart())
            Finish($"Updated to {version}.", "clauderoo runs the new version the next time it starts.", ok: true);
    }

    private bool _running;

    private async Task RunAsync()
    {
        _running = true;
        var current = AppVersion.Parse(AppVersion.Current) ?? new Version(0, 0);
        var tmp = Path.Combine(Path.GetTempPath(), "clauderoo-upgrade-" + Guid.NewGuid().ToString("N"));
        using HttpMessageHandler handler = HandlerFactory?.Invoke() ?? new SocketsHttpHandler();
        var updater = new Updater(handler, _repo);
        try
        {
            Step("Looking for the latest version…", $"You have {AppVersion.Current}.");
            var lookup = await updater.LookupAsync(_cts.Token);
            _checked(lookup.Info);
            if (lookup.Info is not { } latest)
            {
                Finish("No update could be found.", lookup.ReleaseExists
                    ? $"The latest release ({lookup.Tag}) has no Windows download."
                    : "No release was found on GitHub.");
                return;
            }
            if (latest.Version <= current)
            {
                Finish($"clauderoo {AppVersion.Current} is up to date.", ok: true);
                return;
            }

            if (_askFirst)
            {
                Step($"clauderoo {latest.Version} is available.", $"You have {AppVersion.Current}. clauderoo restarts after updating.");
                Bar.IsIndeterminate = false;
                Bar.Value = 0;
                CloseButton.Content = "Not now";
                Go.Visibility = System.Windows.Visibility.Visible;
                Go.IsDefault = true;
                Go.Focus();
                _confirm = new TaskCompletionSource<bool>();
                using (_cts.Token.Register(() => _confirm.TrySetCanceled()))
                    await _confirm.Task;
                Bar.IsIndeterminate = true;
                CloseButton.Content = "Cancel";
            }

            Step($"Downloading {latest.Tag}…", $"{AppVersion.Current} → {latest.Version}");
            var extracted = await updater.DownloadVerifiedAsync(latest, tmp, _cts.Token);
            var exe = Path.Combine(extracted, "clauderoo.exe");
            if (!File.Exists(exe)) { Finish("The download didn't contain clauderoo.exe.", "Nothing was changed."); return; }

            // Past this point the install runs to the end: cancelling half way would leave a mix of versions.
            _installing = true;
            CloseButton.IsEnabled = false;
            Step($"Installing {latest.Version}…", "Verified. Replacing the installed files.");
            var (code, output) = await Task.Run(() => RunInstall(exe));
            if (code != 0)
            {
                _installing = false;
                Finish("The update couldn't be installed.", (output.Length > 0 ? output + " " : "") + "The previous version is still in place.");
                return;
            }

            Finish($"Updated to {latest.Version}. Restarting clauderoo…",
                "Open a new terminal to use the new 'cr'. Running Claude sessions keep going.", ok: true);
            CloseButton.IsEnabled = false;
            await Task.Delay(1500);
            _installing = false;
            Restart(latest.Version.ToString());
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested) { /* closed */ }
        catch (ObjectDisposedException) { /* closed */ }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            Finish("Couldn't reach GitHub.", "Check your connection and try again. Nothing was changed.");
        }
        catch (Exception e) when (e is ClauderooException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _installing = false;
            Finish("The update failed.", e.Message);
        }
        finally
        {
            _running = false;
            try { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    // The new version installs itself (as `cr upgrade` does), with no window; its last line explains a failure.
    private static (int Code, string Output) RunInstall(string exe)
    {
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetTempPath(),
        };
        psi.ArgumentList.Add("install");
        psi.ArgumentList.Add("--no-tray"); // this tray restarts itself afterwards
        using var p = Process.Start(psi) ?? throw new ClauderooException("Couldn't start the new installer.");
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        p.WaitForExit();
        var text = (e.Result.Trim().Length > 0 ? e.Result : o.Result).Trim();
        return (p.ExitCode, text.Split('\n').LastOrDefault()?.Trim() ?? "");
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_installing) { e.Cancel = true; return; }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        IsClosed = true;
        _cts.Cancel();
        base.OnClosed(e);
        _cts.Dispose();
    }
}
