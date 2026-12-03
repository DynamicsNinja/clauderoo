using System.Windows;
using System.Windows.Threading;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>
/// "Check this PC…": the same read-only checklist as `cr doctor` (Claude Code, Windows Terminal, gcloud, the install
/// folder and PATH, the MCP server, the home folder, the default profile, every profile's shared-folder links), with
/// each row filling in as its check finishes. It changes nothing.
/// </summary>
internal partial class DoctorForm : ClauderooWindow
{
    /// <summary>Runs the checks, reporting each as it is decided; returns all of them in plan order.</summary>
    internal delegate Task<IReadOnlyList<CheckItem>> CheckRun(CancellationToken ct, IProgress<CheckItem> progress);

    private readonly CheckRun _run;
    private CancellationTokenSource? _cts;
    private int _seq;
    private bool _disposed;

    public DoctorForm(ClauderooPaths paths, IEnvStore env)
        : this((ct, progress) => Doctor.RunAsync(paths, env, null, ct, progress)) { }

    internal DoctorForm(CheckRun run)
    {
        _run = run;
        InitializeComponent();
        Loaded += (_, _) => Start();
        Closed += OnClosed;
    }

    /// <summary>Starts a check; the previous one, if still running, is cancelled and its late reports ignored.</summary>
    private void Start()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var seq = ++_seq;
        var model = new CheckProgressModel();
        AgainButton.IsEnabled = false;
        HeadingGlyph.Set(StatusGlyph, null);
        Running.Visibility = Visibility.Visible;
        Status.Text = "Checking…";
        var progress = new Progress(Dispatcher, item =>
        {
            if (seq != _seq) return;
            model.Apply(item);
            Status.Text = model.StatusText;
            List.SetItems(model);
        });
        RunTask = Task.Run(async () =>
        {
            IReadOnlyList<CheckItem>? items = null;
            string? error = null;
            try { items = await _run(cts.Token, progress).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
            catch (Exception e) { error = e.Message; }
            try
            {
                // Reports are posted through the window's own queue, in order, before the final result.
                await Dispatcher.InvokeAsync(() => Finish(seq, items, error));
            }
            catch (Exception e) when (e is TaskCanceledException or InvalidOperationException) { /* window closed meanwhile */ }
        });
    }

    private void Finish(int seq, IReadOnlyList<CheckItem>? items, string? error)
    {
        if (seq != _seq) return;
        AgainButton.IsEnabled = true;
        Running.Visibility = Visibility.Collapsed;
        if (items == null)
        {
            Status.Text = error ?? "Cancelled.";
            HeadingGlyph.Set(StatusGlyph, error != null ? FieldMessage.Error : null);
            FieldMessage.Announce(Status);
            return;
        }
        var fails = items.Count(i => i.Status == CheckStatus.Fail);
        var warns = items.Count(i => i.Status == CheckStatus.Warn);
        Status.Text = fails > 0 ? $"{fails} problem{(fails == 1 ? "" : "s")} found."
            : warns > 0 ? $"Works, with {warns} warning{(warns == 1 ? "" : "s")}."
            : "Everything looks good.";
        HeadingGlyph.Set(StatusGlyph, fails > 0 ? FieldMessage.Error : warns > 0 ? FieldMessage.Warning : FieldMessage.Success);
        FieldMessage.Announce(Status);
        List.SetItems(items);
    }

    /// <summary>Whether the running ring shows, and the heading glyph's state (for tests).</summary>
    internal bool RunningForTest => Running.Visibility == Visibility.Visible;
    internal string? StatusStateForTest => HeadingGlyph.State(StatusGlyph);

    private void OnAgain(object sender, RoutedEventArgs e) => Start();
    private void OnCopy(object sender, RoutedEventArgs e) => List.CopyAll();

    private void OnClosed(object? sender, EventArgs e)
    {
        _disposed = true;
        _cts?.Cancel();
        _cts?.Dispose();
        _seq++;
    }

    // Close and Esc: IsCancel only works for ShowDialog, and this window is shown modeless.
    private void OnClose(object sender, RoutedEventArgs e) => Close();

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

    // ---- what UiWindows asks of an open window ----

    /// <summary>Whether the window has been closed.</summary>
    public bool IsDisposed => _disposed;

    /// <summary>Closes the window (when the tray goes).</summary>
    public void Dispose()
    {
        if (_disposed) return;
        try { Close(); }
        catch (InvalidOperationException) { /* already closing */ }
    }

    /// <summary>Shows the window, restoring and bringing it to the front.</summary>
    public void ShowAndActivate()
    {
        if (!IsVisible) WpfHost.ShowModeless(this);
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    // Reports are posted through the window's dispatcher, in order.
    private sealed class Progress(Dispatcher dispatcher, Action<CheckItem> apply) : IProgress<CheckItem>
    {
        public void Report(CheckItem value)
        {
            try { dispatcher.BeginInvoke(() => apply(value)); }
            catch (InvalidOperationException) { /* window closed meanwhile */ }
        }
    }

    // ---- for tests ----
    internal Task? RunTask { get; private set; }
    internal string StatusForTest => Status.Text;
    internal bool AgainEnabledForTest => AgainButton.IsEnabled;
    internal CheckRowList ListForTest => List;
    internal void AgainForTest() => Start();
}
