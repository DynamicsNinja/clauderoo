using System.Text;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>
/// "Import from a link": a link, an optional header (for a private link), a Preview of what the download would do and Import.
/// Import is only possible after a successful Preview of exactly the current inputs. The fetch, preview and import are
/// passed in, so tests never touch the network. The header value is never stored beyond the box and is cleared when the
/// dialog closes; it never reaches the preview or an error message. Layout is auto-sized, so it fits at any display scaling.
/// </summary>
internal sealed class ImportLinkDialog : Form
{
    private readonly Func<Uri, ImportHeader?, CancellationToken, Task<string>> _fetch;
    private readonly Func<string, bool, ImportPreview> _preview;
    private readonly Func<string, bool, ImportResult> _import;

    private readonly TextBox _link = new() { Dock = DockStyle.Fill, AccessibleName = "Link" };
    private readonly TextBox _headerName = new() { Dock = DockStyle.Fill, AccessibleName = "Header name" };
    private readonly TextBox _headerValue = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true, AccessibleName = "Header value" };
    private readonly CheckBox _update = new() { Text = "&Update existing profiles", AutoSize = true };
    private readonly TextBox _previewBox = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, AccessibleName = "Preview", TabStop = true,
    };
    private readonly GlyphLabel _status = new() { GlyphSize = 14 };
    private readonly Button _previewButton;
    private readonly Button _importButton;
    private readonly Label _linkCaption;
    private readonly (Label Caption, Control Box)[] _labelled;
    private Font? _mono;
    private CancellationTokenSource? _cts;
    private string? _maskedLink; // the preview's link with its query and user info hidden: the only form that is ever logged
    private string? _json; // the downloaded text of the last successful Preview, while the inputs still match it
    private bool _busy;

    /// <summary>What Import did; null until it succeeds (and when the dialog is cancelled).</summary>
    internal ImportResult? Result { get; private set; }

    internal ImportLinkDialog(Func<Uri, ImportHeader?, CancellationToken, Task<string>> fetch,
        Func<string, bool, ImportPreview> preview, Func<string, bool, ImportResult> import)
    {
        _fetch = fetch;
        _preview = preview;
        _import = import;

        Text = "Import profiles from a link";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = Scaled(12, 12, 12, 12);

        _linkCaption = Caption("&Link", Padding.Empty);
        var width = LogicalToDeviceUnits(460);
        var buttonMin = new Size(LogicalToDeviceUnits(80), 0);
        _previewButton = new Button { Text = "&Preview", AutoSize = true, MinimumSize = buttonMin, Margin = Scaled(0, 0, 0, 0) };
        _importButton = new Button { Text = "&Import", AutoSize = true, MinimumSize = buttonMin, Enabled = false };
        var cancel = new Button
        {
            Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = buttonMin, Margin = Scaled(6, 3, 0, 3),
        };
        _importButton.Margin = Scaled(6, 3, 0, 3);

        _link.Margin = Scaled(0, 3, 0, 9);

        var headerRow = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = Scaled(0, 0, 0, 9) };
        headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var nameCaption = Caption("Header &name (optional)", Scaled(0, 0, 6, 0));
        var valueCaption = Caption("Header &value", Scaled(6, 0, 0, 0));
        _headerName.Margin = Scaled(0, 3, 6, 0);
        _headerValue.Margin = Scaled(6, 3, 0, 0);
        headerRow.Controls.Add(nameCaption, 0, 0);
        // Added caption, box, caption, box: the tab order and each caption's Alt key follow the order added.
        headerRow.Controls.Add(_headerName, 0, 1);
        headerRow.Controls.Add(valueCaption, 1, 0);
        headerRow.Controls.Add(_headerValue, 1, 1);
        _labelled = [(_linkCaption, _link), (nameCaption, _headerName), (valueCaption, _headerValue)];

        _update.Margin = Scaled(0, 0, 0, 9);

        var previewRow = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = Scaled(0, 0, 0, 6),
        };
        previewRow.Controls.Add(_previewButton);

        _mono = new Font("Consolas", Font.SizeInPoints, FontStyle.Regular, GraphicsUnit.Point);
        _previewBox.Font = _mono;
        _previewBox.Size = new Size(width, LogicalToDeviceUnits(150));
        _previewBox.Margin = Scaled(0, 0, 0, 6);

        // One line is always reserved for the status, so the dialog doesn't jump.
        _status.Margin = Scaled(0, 0, 0, 12);
        _status.MinimumSize = new Size(0, TextRenderer.MeasureText("Ag", Font).Height);
        _status.WrapTo(width);

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty, WrapContents = false,
        };
        buttons.Controls.AddRange([cancel, _importButton]);
        // Right to left puts Import left of Cancel (as in ShortcutDialog); Tab should reach Import first.
        _importButton.TabIndex = 0;
        cancel.TabIndex = 1;

        var layout = new TableLayoutPanel
        {
            ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill,
            MinimumSize = new Size(width, 0),
        };
        layout.Controls.Add(_linkCaption);
        layout.Controls.Add(_link);
        layout.Controls.Add(headerRow);
        layout.Controls.Add(_update);
        layout.Controls.Add(previewRow);
        layout.Controls.Add(_previewBox);
        layout.Controls.Add(_status);
        layout.Controls.Add(buttons);
        Controls.Add(layout);

        AcceptButton = _previewButton;
        CancelButton = cancel;

        _link.TextChanged += (_, _) => InputsChanged();
        _headerName.TextChanged += (_, _) => InputsChanged();
        _headerValue.TextChanged += (_, _) => InputsChanged();
        _update.CheckedChanged += (_, _) => InputsChanged(); // the preview depends on force
        _previewButton.Click += async (_, _) => await PreviewAsync();
        _importButton.Click += (_, _) => Import();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        CancelDownload();
        _headerValue.Text = "";
        _json = null;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CancelDownload();
            _headerValue.Text = "";
            _json = null;
            _cts?.Dispose();
            _mono?.Dispose();
        }
        base.Dispose(disposing);
    }

    private Label Caption(string text, Padding margin) =>
        new() { Text = text, AutoSize = true, Margin = margin, UseMnemonic = true };

    private Padding Scaled(int l, int t, int r, int b) =>
        new(LogicalToDeviceUnits(l), LogicalToDeviceUnits(t), LogicalToDeviceUnits(r), LogicalToDeviceUnits(b));

    private void CancelDownload()
    {
        try { _cts?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    // Any change to what the preview was made from makes it stale: Import waits for the next Preview.
    private void InputsChanged()
    {
        if (_busy) return;
        var stale = _json != null;
        _json = null;
        UpdateButtons();
        if (!stale) return;
        // The old preview stays readable but greyed out, so it isn't mistaken for the current inputs.
        _previewBox.ForeColor = StatusColors.Muted;
        _status.Show(null, StatusColors.Muted, "Inputs changed. Preview again to import.");
    }

    private void UpdateButtons()
    {
        _importButton.Enabled = !_busy && _json != null;
        _previewButton.Enabled = !_busy;
        _link.Enabled = _headerName.Enabled = _headerValue.Enabled = _update.Enabled = !_busy;
    }

    private void ShowError(string message) => _status.Show(Glyph.Error, StatusColors.Fail, message);

    private async Task PreviewAsync()
    {
        if (_busy) return;
        _json = null;
        _previewBox.Text = "";
        _previewBox.ForeColor = SystemColors.WindowText;
        _status.Show(null, StatusColors.Muted, "");
        UpdateButtons();

        var force = _update.Checked;
        CancellationTokenSource? cts = null;
        try
        {
            if (_link.Text.Trim().Length == 0) throw new ClauderooException("Enter the link to import from.");
            var url = ImportSource.Normalize(_link.Text.Trim());
            ImportHeader? header = null;
            var name = _headerName.Text.Trim();
            if (name.Length > 0)
            {
                ImportSource.ValidateHeaderName(name);
                var value = _headerValue.Text.Trim(); // as the CLI does: a pasted value often has a trailing newline or space
                if (value.Length == 0) throw new ClauderooException($"Enter the value for header {name}.");
                header = new ImportHeader(name, value);
            }
            else if (_headerValue.Text.Trim().Length > 0) throw new ClauderooException("Enter a header name, or clear the header value.");

            _cts?.Dispose();
            cts = _cts = new CancellationTokenSource();
            _busy = true;
            _status.Show(null, StatusColors.Muted, "Downloading…");
            UpdateButtons();
            var json = await _fetch(url, header, cts.Token);
            if (cts.IsCancellationRequested) return;
            var preview = _preview(json, force);
            var text = ProfileManager.FormatPreview(preview, ImportSource.Mask(url), Encoding.UTF8.GetByteCount(json),
                "tick Update existing profiles");
            _json = json;
            _maskedLink = ImportSource.Mask(url);
            _previewBox.Text = text;
            _status.Show(null, StatusColors.Muted, "");
        }
        catch (OperationCanceledException) when (cts is { IsCancellationRequested: true })
        {
            _status.Show(null, StatusColors.Muted, "");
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
            if (!IsDisposed) UpdateButtons();
        }
    }

    private void Import()
    {
        if (_busy || _json is not { } json) return;
        _status.Show(null, StatusColors.Muted, "");
        try
        {
            Result = _import(json, _update.Checked);
            AppLog.Info($"Import: imported from {_maskedLink}"); // never the header
        }
        catch (Exception e)
        {
            // A ClauderooException (busy, bad file) or an IO failure from the config write: shown here, the dialog stays open.
            ShowError(e.Message);
            return;
        }
        DialogResult = DialogResult.OK;
        Close();
    }

    // Test accessors.
    private const System.ComponentModel.DesignerSerializationVisibility Hidden = System.ComponentModel.DesignerSerializationVisibility.Hidden;
    [System.ComponentModel.DesignerSerializationVisibility(Hidden)]
    internal string LinkForTest { get => _link.Text; set => _link.Text = value; }
    [System.ComponentModel.DesignerSerializationVisibility(Hidden)]
    internal string HeaderNameForTest { get => _headerName.Text; set => _headerName.Text = value; }
    [System.ComponentModel.DesignerSerializationVisibility(Hidden)]
    internal string HeaderValueForTest { get => _headerValue.Text; set => _headerValue.Text = value; }
    [System.ComponentModel.DesignerSerializationVisibility(Hidden)]
    internal bool UpdateExistingForTest { get => _update.Checked; set => _update.Checked = value; }
    internal int ImportTabIndexForTest => _importButton.TabIndex;
    internal int CancelTabIndexForTest => CancelButton is Control c ? c.TabIndex : -1;
    internal IReadOnlyList<(Label Caption, Control Box)> LabelledForTest => _labelled;
    internal Color PreviewColorForTest => _previewBox.ForeColor;
    internal bool HeaderValueMaskedForTest => _headerValue.UseSystemPasswordChar;
    internal bool ImportEnabledForTest => _importButton.Enabled;
    internal bool BusyForTest => _busy;
    internal string PreviewTextForTest => _previewBox.Text;
    internal string ErrorForTest => _status.Text;
    internal string StatusForTest => _status.Text;
    internal ImportResult? ResultForTest => Result;
    internal Task PreviewForTest() => PreviewAsync();
    internal void ImportForTest() => Import();
    internal void CancelForTest() => CancelDownload();
    internal void CloseForTest() => Close();
}
