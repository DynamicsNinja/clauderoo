using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>
/// The folder launcher (Ctrl+Alt+C, or the tray's "Open a folder…"): a search box, the profiles on the left, their
/// mapped folders on the right, and Enter / Ctrl+Enter to open the selected folder in a terminal / VS Code through the
/// hidden CLI. It closes when it loses focus, on Esc and after a successful launch. The filter, the Previous choice,
/// the size and when each folder was last opened from here are kept in launcher.json.
/// </summary>
internal sealed class LauncherForm : Form
{
    internal const string MissingText = "This folder no longer exists.";
    internal const string EmptyText = "No mapped folders yet. Map one on a profile's Folders tab, or with 'cr map <profile> <dir>'.";
    const string NoMatchText = "No folders match your search.";
    const string FailedText = "Claude couldn't be started.";
    static readonly string[] PreviousIds = ["last", "ask", "new"];
    static readonly Size DefaultClient = new(640, 420); // logical units
    static readonly Size MinimumClient = new(480, 300);

    // Light theme (Windows 11 list selection); High Contrast uses the system colours instead.
    static readonly Color SelectedBack = Color.FromArgb(0xCC, 0xE8, 0xFF);
    static readonly Color SelectedBar = Color.FromArgb(0x00, 0x5F, 0xB8);
    static readonly Color SelectedMuted = Color.FromArgb(0x4A, 0x4A, 0x4A);

    const TextFormatFlags RowMeasure = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
    const TextFormatFlags RowText = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
                                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

    readonly ClauderooConfig _cfg;
    readonly ClauderooPaths _paths;
    readonly IReadOnlyDictionary<string, UsageReading> _usage;
    readonly Func<IReadOnlyList<string>, (int Code, string Err)> _runCli;
    readonly Func<DateTimeOffset> _now;
    readonly Func<string, bool> _dirExists;
    readonly Action<IWin32Window, string> _showError;
    readonly Dictionary<string, bool> _exists = new(StringComparer.OrdinalIgnoreCase); // each folder checked once per opening
    readonly LauncherState _state;
    readonly Icon _icon;

    readonly TextBox _search = new() { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 8), PlaceholderText = "Search folders" };
    readonly ListBox _profiles = new()
    {
        Dock = DockStyle.Fill, IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed, Margin = new Padding(0, 0, 8, 0),
    };
    readonly ListBox _folders = new() { Dock = DockStyle.Fill, IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed };
    readonly Label _hint = new()
    {
        Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false, Visible = false,
        BackColor = SystemColors.Window, ForeColor = SystemColors.GrayText, Padding = new Padding(24, 0, 24, 0),
    };
    readonly Label _status = new() { AutoSize = true, Margin = new Padding(0, 6, 0, 0), UseMnemonic = false };
    readonly Label _previousLabel = new() { Text = "&Previous", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 6, 0) };
    readonly ComboBox _previous = new() { DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left, Margin = new Padding(0), Width = 160 };
    readonly Button _terminal = new() { Text = "&Terminal ↵", AutoSize = true, Margin = new Padding(0, 0, 8, 0) };
    readonly Button _code = new() { Text = "&VS Code Ctrl+↵", AutoSize = true, Margin = new Padding(0) };

    IReadOnlyList<LauncherProfile> _profileItems = [];
    IReadOnlyList<LauncherRow> _rows = [];
    Font? _boldFont;
    bool _busy;          // a launch is running
    bool _modal;         // an error box is up: losing focus to it doesn't close the window
    bool _hintShown;
    bool _placed;

    public LauncherForm(ClauderooConfig cfg, ClauderooPaths paths, IReadOnlyDictionary<string, UsageReading> usage,
        Func<IReadOnlyList<string>, (int Code, string Err)> runCli, Func<DateTimeOffset> now, Func<string, bool> dirExists,
        Action<IWin32Window, string>? showError = null)
    {
        _cfg = cfg;
        _paths = paths;
        _usage = usage;
        _runCli = runCli;
        _now = now;
        _dirExists = dirExists;
        _showError = showError ?? ((owner, text) => MessageBox.Show(owner, text, "clauderoo", MessageBoxButtons.OK, MessageBoxIcon.Warning));
        _state = LauncherState.Load(paths);

        Text = "clauderoo — Open a folder";
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = true;
        MinimizeBox = false;
        MaximizeBox = false;
        Padding = new Padding(12);
        _icon = AppIcons.Load(AppIconState.Normal, SystemInformation.HighContrast);
        Icon = _icon;
        AcceptButton = _terminal;

        _search.AccessibleName = "Search folders";
        _profiles.AccessibleName = "Profiles";
        _folders.AccessibleName = "Folders";
        _previous.AccessibleName = "Previous conversation";
        _previous.Items.AddRange(["Resume the last one", "Ask", "Start new"]);
        _previous.SelectedIndex = Math.Max(0, Array.IndexOf(PreviousIds, _state.Previous));

        var right = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
        right.Controls.Add(_hint);
        right.Controls.Add(_folders);
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        body.Controls.Add(_profiles, 0, 0);
        body.Controls.Add(right, 1, 0);

        var bottom = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = new Padding(0, 10, 0, 0) };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.Controls.Add(_previousLabel, 0, 0);
        bottom.Controls.Add(_previous, 1, 0);
        bottom.Controls.Add(_terminal, 3, 0);
        bottom.Controls.Add(_code, 4, 0);

        Control[] rows = [_search, body, _status, bottom];
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows.Length, Margin = new Padding(0) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < rows.Length; i++)
        {
            root.RowStyles.Add(rows[i] == body ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            root.Controls.Add(rows[i], 0, i);
            rows[i].TabIndex = i;
        }
        Controls.Add(root);

        // Literals above are logical (96 DPI) units.
        ScaleLiterals(this);
        body.ColumnStyles[0].Width = LogicalToDeviceUnits(170);
        _previous.Width = LogicalToDeviceUnits(160);
        _hint.Padding = new Padding(LogicalToDeviceUnits(24), 0, LogicalToDeviceUnits(24), 0);
        MinimumSize = SizeFromClientSize(LogicalToDeviceUnits(MinimumClient));
        ClientSize = LogicalToDeviceUnits(new Size(
            Math.Max(MinimumClient.Width, _state.Width ?? DefaultClient.Width),
            Math.Max(MinimumClient.Height, _state.Height ?? DefaultClient.Height)));
        ApplyMetrics();

        _profiles.DrawItem += DrawProfile;
        _folders.DrawItem += DrawFolder;
        _search.TextChanged += (_, _) => FillRows();
        _profiles.SelectedIndexChanged += (_, _) =>
        {
            if (_profiles.SelectedIndex < 0) return;
            var name = _profileItems[_profiles.SelectedIndex].Name;
            if (name == _state.Filter) return;
            _state.Filter = name;
            FillRows();
        };
        _folders.SelectedIndexChanged += (_, _) => SetStatus("");
        _folders.DoubleClick += (_, _) => { if (_folders.IndexFromPoint(_folders.PointToClient(Cursor.Position)) >= 0) Launch(vsCode: false); };
        _previous.SelectedIndexChanged += (_, _) => _state.Previous = PreviousIds[Math.Max(0, _previous.SelectedIndex)];
        _terminal.Click += (_, _) => Launch(vsCode: false);
        _code.Click += (_, _) => Launch(vsCode: true);
        Deactivate += (_, _) =>
        {
            if (_modal || _busy) return;
            BeginInvoke(() => { if (!IsDisposed && !_modal && !_busy && ActiveForm != this) Close(); });
        };
        FormClosing += (_, _) => SaveState();

        _state.Filter = LauncherModel.ResolveFilter(cfg, _state.Filter);
        FillProfiles();
        FillRows();
        ActiveControl = _search;
    }

    LauncherRow? SelectedRow => _folders.SelectedIndex >= 0 && _folders.SelectedIndex < _rows.Count ? _rows[_folders.SelectedIndex] : null;

    /// <summary>Shows the window, the first time centred on the monitor under the mouse, and brings it to the front.</summary>
    public void ShowAndActivate()
    {
        if (!_placed) CenterUnderCursor();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Show();
        if (!_placed)
        {
            _placed = true;
            CenterUnderCursor(); // again: moving to a monitor with another scale may have resized it
        }
        Activate();
        _search.Focus();
    }

    void CenterUnderCursor()
    {
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var x = area.Left + Math.Max(0, (area.Width - Width) / 2);
        var y = area.Top + Math.Max(0, (area.Height - Height) / 2);
        Location = new Point(x, y);
    }

    // ---------- lists ----------

    void FillProfiles()
    {
        _profileItems = LauncherModel.Profiles(_cfg, _usage);
        _profiles.BeginUpdate();
        _profiles.Items.Clear();
        foreach (var p in _profileItems) _profiles.Items.Add(p.Title);
        _profiles.EndUpdate();
        var index = _profileItems.ToList().FindIndex(p => p.Name == _state.Filter);
        _profiles.SelectedIndex = Math.Max(0, index);
    }

    void FillRows()
    {
        var keep = SelectedRow?.Dir;
        _rows = LauncherModel.Rows(_cfg, _state, _state.Filter, _search.Text, _now(), Exists);
        _folders.BeginUpdate();
        _folders.Items.Clear();
        foreach (var r in _rows) _folders.Items.Add(r.Name);
        _folders.EndUpdate();
        if (_rows.Count > 0)
        {
            var index = keep == null ? -1 : _rows.ToList().FindIndex(r => r.Dir == keep);
            _folders.SelectedIndex = Math.Max(0, index);
        }
        var noneMapped = _profileItems.Count <= 1;
        ShowHint(noneMapped ? EmptyText : _rows.Count == 0 ? NoMatchText : null);
        _terminal.Enabled = _code.Enabled = _rows.Count > 0;
        SetStatus("");
    }

    bool Exists(string dir)
    {
        if (_exists.TryGetValue(dir, out var known)) return known;
        bool found;
        try { found = _dirExists(dir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { found = false; }
        return _exists[dir] = found;
    }

    void ShowHint(string? text)
    {
        _hintShown = text != null;
        _hint.Text = text ?? "";
        _hint.Visible = _hintShown;
        if (_hintShown) _hint.BringToFront();
    }

    void MoveFolder(int delta)
    {
        if (_rows.Count == 0) return;
        var page = Math.Max(1, _folders.ClientSize.Height / Math.Max(1, _folders.ItemHeight) - 1);
        var step = delta switch { 2 => page, -2 => -page, _ => delta };
        _folders.SelectedIndex = Math.Clamp(Math.Max(0, _folders.SelectedIndex) + step, 0, _rows.Count - 1);
    }

    // ---------- launching ----------

    void Launch(bool vsCode)
    {
        if (_busy || SelectedRow is not { } row) return;
        if (row.Missing)
        {
            SetStatus(MissingText, error: true);
            return;
        }
        var previous = PreviousIds[Math.Max(0, _previous.SelectedIndex)];
        List<string> args = vsCode
            ? ["code", row.Profile, row.Dir, DesktopShortcut.StartClaudeArgument, DesktopShortcut.PreviousArgument, previous]
            : ["run", row.Profile, row.Dir, "--tab", DesktopShortcut.PreviousArgument, previous];
        LastCliForTest = string.Join(" ", args);

        (int Code, string Err) result;
        _busy = true;
        UseWaitCursor = true;
        try { result = _runCli(args); }
        finally
        {
            _busy = false;
            if (!IsDisposed) UseWaitCursor = false;
        }
        if (result.Code != 0)
        {
            var text = result.Err.Trim();
            _modal = true;
            try { _showError(this, text.Length > 0 ? text : FailedText); }
            finally { _modal = false; }
            return;
        }
        _state.MarkUsed(row.Dir, _now());
        SaveState();
        Close();
    }

    void SaveState()
    {
        if (IsHandleCreated && WindowState == FormWindowState.Normal)
        {
            _state.Width = ClientSize.Width * 96 / DeviceDpi;
            _state.Height = ClientSize.Height * 96 / DeviceDpi;
        }
        try { _state.Save(_paths); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn($"Launcher: couldn't save {_paths.LauncherFile}: {e.Message}");
        }
    }

    // The line above the bottom row; it takes no room while empty.
    void SetStatus(string text, bool error = false)
    {
        _status.Text = text;
        _status.Visible = text.Length > 0;
        _status.ForeColor = error ? StatusColors.Fail : SystemColors.ControlText;
    }

    // ---------- keyboard ----------

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Escape when !_previous.DroppedDown:
                Close();
                return true;
            case Keys.Enter or (Keys.Control | Keys.Enter) when !_previous.DroppedDown:
                // A focused button presses itself on Enter.
                if (keyData == Keys.Enter && ActiveControl is Button) break;
                Launch(vsCode: keyData != Keys.Enter);
                return true;
            // Up and Down move through the folders while typing in the search box.
            case Keys.Up when ActiveControl == _search: MoveFolder(-1); return true;
            case Keys.Down when ActiveControl == _search: MoveFolder(1); return true;
            case Keys.PageUp when ActiveControl == _search: MoveFolder(-2); return true;
            case Keys.PageDown when ActiveControl == _search: MoveFolder(2); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ---------- drawing ----------

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyMetrics();
    }

    void ApplyMetrics()
    {
        var old = _boldFont;
        _boldFont = new Font(Font, FontStyle.Bold);
        old?.Dispose();
        var line = TextRenderer.MeasureText("Ag", _boldFont).Height;
        _profiles.ItemHeight = _folders.ItemHeight = Math.Min(255, 2 * line + LogicalToDeviceUnits(12));
        _profiles.Invalidate();
        _folders.Invalidate();
    }

    void DrawProfile(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _profileItems.Count) return;
        var p = _profileItems[e.Index];
        var (fore, muted) = Background(_profiles, e, bar: true);
        var (line1, line2) = Lines(_profiles, e.Bounds, _profiles.LogicalToDeviceUnits(12));
        TextRenderer.DrawText(e.Graphics, p.Title, _boldFont ?? _profiles.Font, line1, fore, RowText);
        TextRenderer.DrawText(e.Graphics, p.Detail, _profiles.Font, line2, muted, RowText);
    }

    void DrawFolder(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _rows.Count) return;
        var r = _rows[e.Index];
        var (fore, muted) = Background(_folders, e, bar: false);
        if (r.Missing) fore = muted;
        var (line1, line2) = Lines(_folders, e.Bounds, _folders.LogicalToDeviceUnits(10));
        var right = line1.Right;
        if (r.LastUsedLabel.Length > 0)
        {
            var w = TextRenderer.MeasureText(e.Graphics, r.LastUsedLabel, _folders.Font, Size.Empty, RowMeasure).Width + 1;
            TextRenderer.DrawText(e.Graphics, r.LastUsedLabel, _folders.Font, new Rectangle(right - w, line1.Top, w, line1.Height), muted, RowText);
            right -= w + _folders.LogicalToDeviceUnits(12);
        }
        TextRenderer.DrawText(e.Graphics, r.Name, _boldFont ?? _folders.Font,
            new Rectangle(line1.Left, line1.Top, Math.Max(0, right - line1.Left), line1.Height), fore, RowText);
        TextRenderer.DrawText(e.Graphics, r.Detail, _folders.Font, line2, muted, RowText | TextFormatFlags.PathEllipsis);
    }

    // Fills the row (light blue when selected, with a blue bar on the left for the profile pane); returns the text colours.
    static (Color Fore, Color Muted) Background(ListBox list, DrawItemEventArgs e, bool bar)
    {
        var selected = (e.State & DrawItemState.Selected) != 0;
        var g = e.Graphics;
        if (SystemInformation.HighContrast)
        {
            using var hb = new SolidBrush(selected ? SystemColors.Highlight : SystemColors.Window);
            g.FillRectangle(hb, e.Bounds);
            var ink = selected ? SystemColors.HighlightText : SystemColors.WindowText;
            if ((e.State & DrawItemState.Focus) != 0) e.DrawFocusRectangle();
            return (ink, selected ? ink : SystemColors.GrayText);
        }
        using (var b = new SolidBrush(selected ? SelectedBack : SystemColors.Window)) g.FillRectangle(b, e.Bounds);
        if (selected && bar)
        {
            var w = list.LogicalToDeviceUnits(3);
            var inset = list.LogicalToDeviceUnits(8);
            using var bb = new SolidBrush(SelectedBar);
            g.FillRectangle(bb, new Rectangle(e.Bounds.Left, e.Bounds.Top + inset, w, Math.Max(1, e.Bounds.Height - 2 * inset)));
        }
        if ((e.State & DrawItemState.Focus) != 0) e.DrawFocusRectangle();
        return (SystemColors.WindowText, selected ? SelectedMuted : SystemColors.GrayText);
    }

    static (Rectangle Line1, Rectangle Line2) Lines(ListBox list, Rectangle bounds, int left)
    {
        var r = Rectangle.FromLTRB(bounds.Left + left, bounds.Top + list.LogicalToDeviceUnits(5),
            bounds.Right - list.LogicalToDeviceUnits(8), bounds.Bottom - list.LogicalToDeviceUnits(5));
        var half = r.Height / 2;
        return (new Rectangle(r.Left, r.Top, r.Width, half), new Rectangle(r.Left, r.Top + half, r.Width, r.Height - half));
    }

    void ScaleLiterals(Control c)
    {
        Padding Scale(Padding p) => new(LogicalToDeviceUnits(p.Left), LogicalToDeviceUnits(p.Top),
            LogicalToDeviceUnits(p.Right), LogicalToDeviceUnits(p.Bottom));
        c.Margin = Scale(c.Margin);
        c.Padding = Scale(c.Padding);
        foreach (Control child in c.Controls) ScaleLiterals(child);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _icon.Dispose();
            _boldFont?.Dispose();
        }
        base.Dispose(disposing);
    }

    // ---------- test hooks ----------

    internal IReadOnlyList<string> ProfilesForTest => _profileItems.Select(p => $"{p.Title} | {p.Detail}").ToList();
    internal IReadOnlyList<string> RowsForTest => _rows.Select(r => $"{r.Name} | {r.Detail} | {r.LastUsedLabel}").ToList();

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string? FilterForTest
    {
        get => _state.Filter;
        set => _profiles.SelectedIndex = _profileItems.ToList().FindIndex(p => p.Name == value);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string SearchForTest
    {
        get => _search.Text;
        set => _search.Text = value;
    }

    internal void SelectRowForTest(int index) => _folders.SelectedIndex = index;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string PreviousForTest
    {
        get => PreviousIds[Math.Max(0, _previous.SelectedIndex)];
        set => _previous.SelectedIndex = Array.IndexOf(PreviousIds, value) is >= 0 and var i ? i : throw new ArgumentException(value);
    }

    internal void EnterForTest(bool ctrl) => Launch(vsCode: ctrl);
    internal string? LastCliForTest { get; private set; }
    internal string StatusForTest => _status.Text;
    internal string? HintForTest => _hintShown ? _hint.Text : null;
}
