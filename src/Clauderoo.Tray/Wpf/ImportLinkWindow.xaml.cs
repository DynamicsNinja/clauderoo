using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Media;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>
/// "Import from a link": a link, an optional header (for a private link), a Preview of what the download would do and Import.
/// Import is only possible after a successful Preview of exactly the current inputs. The fetch, preview and import are
/// passed in, so tests never touch the network. The header value is never stored beyond the box and is cleared when the
/// window closes; it never reaches the preview, an error message or the log (only the masked link is logged).
/// </summary>
internal partial class ImportLinkWindow : ClauderooWindow
{
    private readonly Func<Uri, ImportHeader?, CancellationToken, Task<string>> _fetch;
    private readonly Func<string, bool, ImportPreview> _preview;
    private readonly Func<string, bool, ImportResult> _import;

    private CancellationTokenSource? _cts;
    private string? _maskedLink; // the preview's link with its query and user info hidden: the only form that is ever logged
    private string? _json; // the downloaded text of the last successful Preview, while the inputs still match it
    private bool _busy;
    private bool _closing;
    private bool _shownAsDialog; // set by ShowAsDialog: only a modal window can set DialogResult

    /// <summary>What Import did; null until it succeeds (and when the window is cancelled).</summary>
    internal ImportResult? Result { get; private set; }

    internal ImportLinkWindow(Func<Uri, ImportHeader?, CancellationToken, Task<string>> fetch,
        Func<string, bool, ImportPreview> preview, Func<string, bool, ImportResult> import)
    {
        _fetch = fetch;
        _preview = preview;
        _import = import;
        InitializeComponent();
        // Each caption's access key focuses its box (set here, not by binding, so it holds before the window is shown).
        LinkCaption.Target = LinkBox;
        HeaderNameCaption.Target = HeaderNameBox;
        HeaderValueCaption.Target = HeaderValueBox;

        LinkBox.TextChanged += (_, _) => InputsChanged();
        HeaderNameBox.TextChanged += (_, _) => InputsChanged();
        HeaderValueBox.PasswordChanged += (_, _) => InputsChanged();
        UpdateBox.Checked += (_, _) => InputsChanged(); // the preview depends on force
        UpdateBox.Unchecked += (_, _) => InputsChanged();
        PreviewButton.Click += async (_, _) => await PreviewAsync();
        ImportButton.Click += (_, _) => Import();
    }

    /// <summary>Shows the window as a modal dialog owned by <paramref name="owner"/>; true when Import was done.</summary>
    internal bool? ShowAsDialog(IntPtr owner = default, Backdrop backdrop = Backdrop.Mica)
    {
        _shownAsDialog = true;
        return WpfHost.ShowDialog(this, owner, backdrop);
    }

    protected override void OnClosed(EventArgs e)
    {
        Scrub();
        _cts?.Dispose();
        base.OnClosed(e);
    }

    // Stops a running download and drops the header value and the downloaded text.
    private void Scrub()
    {
        _closing = true;
        CancelDownload();
        HeaderValueBox.Clear();
        _json = null;
    }

    private void CancelDownload()
    {
        try { _cts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    // Any change to what the preview was made from makes it stale: Import waits for the next Preview.
    private void InputsChanged()
    {
        if (_busy || _closing) return;
        var stale = _json != null;
        _json = null;
        UpdateButtons();
        if (!stale) return;
        // The old preview stays readable but greyed out, so it isn't mistaken for the current inputs.
        PreviewBox.SetResourceReference(ForegroundProperty, "Mute");
        ShowStatus("Inputs changed. Preview again to import.", error: false);
    }

    private void UpdateButtons()
    {
        ImportButton.IsEnabled = !_busy && _json != null;
        PreviewButton.IsEnabled = !_busy;
        // Enter does what the accent shows (C-16): Preview until there is a preview to import, then Import.
        var ready = _json != null;
        ImportButton.IsDefault = ready;
        PreviewButton.IsDefault = !ready;
        PreviewButton.SetResourceReference(StyleProperty, ready ? "DialogButton" : "DialogPrimaryButton");
        LinkBox.IsEnabled = HeaderNameBox.IsEnabled = HeaderValueBox.IsEnabled = UpdateBox.IsEnabled = !_busy;
    }

    private void ShowStatus(string text, bool error)
    {
        FieldMessage.Show(StatusText, text, error ? FieldMessage.Error : FieldMessage.Hint);
    }

    private void ShowError(string message) => ShowStatus(message, error: true);

    private async Task PreviewAsync()
    {
        if (_busy) return;
        _json = null;
        PreviewBox.Text = "";
        PreviewBox.SetResourceReference(ForegroundProperty, "Tx");
        ShowStatus("", error: false);
        UpdateButtons();

        var force = UpdateBox.IsChecked == true;
        CancellationTokenSource? cts = null;
        try
        {
            if (LinkBox.Text.Trim().Length == 0) throw new ClauderooException("Enter the link to import from.");
            var url = ImportSource.Normalize(LinkBox.Text.Trim());
            ImportHeader? header = null;
            var name = HeaderNameBox.Text.Trim();
            var rawValue = HeaderValueBox.Password;
            if (name.Length > 0)
            {
                ImportSource.ValidateHeaderName(name);
                var value = rawValue.Trim(); // as the CLI does: a pasted value often has a trailing newline or space
                if (value.Length == 0) throw new ClauderooException($"Enter the value for header {name}.");
                header = new ImportHeader(name, value);
            }
            else if (rawValue.Trim().Length > 0) throw new ClauderooException("Enter a header name, or clear the header value.");

            _cts?.Dispose();
            cts = _cts = new CancellationTokenSource();
            _busy = true;
            ShowStatus("Downloading…", error: false);
            UpdateButtons();
            var json = await _fetch(url, header, cts.Token);
            if (cts.IsCancellationRequested) return;
            var preview = _preview(json, force);
            var text = ProfileManager.FormatPreview(preview, ImportSource.Mask(url), Encoding.UTF8.GetByteCount(json),
                "tick Update existing profiles");
            _json = json;
            _maskedLink = ImportSource.Mask(url);
            PreviewBox.Text = text;
            ShowStatus("", error: false);
        }
        catch (OperationCanceledException) when (cts is { IsCancellationRequested: true })
        {
            ShowStatus("", error: false);
        }
        catch (ClauderooException e)
        {
            ShowError(e.Message);
        }
        catch (Exception)
        {
            // Only messages written by Core are known to be masked, so anything else is not repeated.
            ShowError("Couldn't preview that link.");
        }
        finally
        {
            _busy = false;
            UpdateButtons();
        }
    }

    private void Import()
    {
        if (_busy || _json is not { } json) return;
        ShowStatus("", error: false);
        try
        {
            Result = _import(json, UpdateBox.IsChecked == true);
            AppLog.Info($"Import: imported from {_maskedLink}"); // never the header
        }
        catch (Exception e)
        {
            // A ClauderooException (busy, bad file) or an IO failure from the config write: shown here, the window stays open.
            ShowError(e.Message);
            return;
        }
        if (_shownAsDialog) DialogResult = true; // closes a window shown with ShowDialog
        else Close(); // not shown as a dialog (a test)
    }

    // Test accessors.
    internal string LinkForTest { get => LinkBox.Text; set => LinkBox.Text = value; }
    internal string HeaderNameForTest { get => HeaderNameBox.Text; set => HeaderNameBox.Text = value; }
    internal string HeaderValueForTest { get => HeaderValueBox.Password; set => HeaderValueBox.Password = value; }
    internal bool UpdateExistingForTest { get => UpdateBox.IsChecked == true; set => UpdateBox.IsChecked = value; }
    internal System.Windows.Controls.Button PreviewButtonForTest => PreviewButton;
    internal System.Windows.Controls.Button ImportButtonForTest => ImportButton;
    internal System.Windows.Controls.Button CancelButtonForTest => CancelButton;
    internal bool ImportIsDefaultForTest => ImportButton.IsDefault;
    internal bool CancelIsCancelForTest => CancelButton.IsCancel;
    internal bool PreviewIsDefaultForTest => PreviewButton.IsDefault;
    internal IReadOnlyList<(System.Windows.Controls.Label Caption, System.Windows.Controls.Control Box)> LabelledForTest =>
        [(LinkCaption, LinkBox), (HeaderNameCaption, HeaderNameBox), (HeaderValueCaption, HeaderValueBox)];
    internal System.Windows.Media.Color PreviewColorForTest => ((SolidColorBrush)PreviewBox.Foreground).Color;
    internal bool ImportEnabledForTest => ImportButton.IsEnabled;
    internal bool BusyForTest => _busy;
    internal string PreviewTextForTest => PreviewBox.Text;
    internal string ErrorForTest => StatusText.Content as string ?? "";
    internal string StatusForTest => StatusText.Content as string ?? "";
    internal ImportResult? ResultForTest => Result;
    internal Task PreviewForTest() => PreviewAsync();
    internal void ImportForTest() => Import();
    internal void CancelForTest() => CancelDownload();
    internal void CloseForTest() => Close();
}
