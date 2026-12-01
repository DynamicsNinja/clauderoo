using Clauderoo.Core;

namespace Clauderoo.Tray;

// Asks for a folder, what to open it in and a name, then writes the desktop shortcut.
// Layout is driven by auto-sizing panels (no fixed pixel positions), so it fits at any display scaling.
sealed class ShortcutDialog : Form
{
    private readonly string _profile;
    private readonly string _desktopDir;
    private readonly Func<IWin32Window, string, bool> _confirmReplace;
    private readonly Func<string> _trayExe;
    private readonly Action _checkVsCode;
    private readonly Func<string, string?> _terminalProblem;
    private readonly Func<string, TasksResult> _ensureTasks;
    private readonly Func<IWin32Window, string, bool> _confirmWithoutTask;
    private readonly Func<string, string, string> _ensureIcon;

    private readonly TextBox _folder = new() { ReadOnly = true, Dock = DockStyle.Fill, AccessibleName = "Folder" };
    private readonly RadioButton _terminal = new() { Text = "&Terminal", Checked = true, AutoSize = true };
    private readonly RadioButton _vsCode = new() { Text = "&VS Code", AutoSize = true };
    private readonly CheckBox _startClaude = new()
    {
        Text = "Start Claude in VS Code's terminal", Checked = true, AutoSize = true, Visible = false, UseMnemonic = false,
    };
    private readonly RadioButton _prevLast = new() { Text = "Resume the last one", Checked = true, AutoSize = true, UseMnemonic = false };
    private readonly RadioButton _prevAsk = new() { Text = "Ask", AutoSize = true, UseMnemonic = false };
    private readonly RadioButton _prevNew = new() { Text = "Start new", AutoSize = true, UseMnemonic = false };
    private readonly FlowLayoutPanel _previousRow = new()
    {
        FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Visible = true,
    };
    private bool _previousShown = true; // Visible reads false until the dialog itself is shown
    private readonly TextBox _name = new() { Dock = DockStyle.Fill, AccessibleName = "Name" };
    private readonly GlyphLabel _error = new() { GlyphSize = 14 };
    private readonly Button _create;
    private bool _startClaudeShown; // Visible reads false until the dialog itself is shown
    private bool _nameEdited;
    private bool _settingName;
    private bool _creating;

    // Icon row: a null picture is the clauderoo app icon, which leaves the colours switched off.
    private const string DefaultColour = "terracotta";
    private static readonly Color NeutralTile = Color.FromArgb(0x8A, 0x8F, 0x98);
    private readonly List<RadioButton> _tiles = [];
    private readonly List<ColourSwatch> _swatches = [];
    private readonly List<Bitmap> _tileImages = [];
    private readonly ToolTip _tip = new();
    private readonly PictureBox _preview = new() { SizeMode = PictureBoxSizeMode.CenterImage, AccessibleName = "Icon preview" };
    private string? _picture;
    private string _colour = DefaultColour;

    /// <summary>The .lnk written by Create; null until then.</summary>
    internal string? CreatedPath { get; private set; }

    /// <summary>True when Create put the Claude task into the folder's tasks.json, so VS Code will ask to allow it.</summary>
    internal bool TaskAdded { get; private set; }

    /// <summary>True when a picked icon couldn't be saved, so the shortcut got the clauderoo icon instead.</summary>
    internal bool IconFellBack { get; private set; }

    internal ShortcutDialog(string profile, string? initialDir, string desktopDir, Func<IWin32Window, string, bool> confirmReplace,
        Func<string> trayExe, Action checkVsCode, Func<string, string?> terminalProblem, Func<string, TasksResult> ensureTasks,
        Func<IWin32Window, string, bool> confirmWithoutTask, ClauderooPaths paths, Func<string, string, string>? ensureIcon = null)
    {
        _profile = profile;
        _desktopDir = desktopDir;
        _confirmReplace = confirmReplace;
        _trayExe = trayExe;
        _checkVsCode = checkVsCode;
        _terminalProblem = terminalProblem;
        _ensureTasks = ensureTasks;
        _confirmWithoutTask = confirmWithoutTask;
        _ensureIcon = ensureIcon ?? ((picture, colour) => ShortcutIcons.EnsureIcon(paths, picture, colour));

        Text = "Desktop shortcut";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = Scaled(12, 12, 12, 12);

        var width = LogicalToDeviceUnits(420);
        var browse = new Button
        {
            Text = "&Browse…", AutoSize = true, MinimumSize = new Size(LogicalToDeviceUnits(80), 0), Margin = Scaled(6, 0, 0, 0),
        };
        _create = new Button { Text = "&Create", AutoSize = true, MinimumSize = new Size(LogicalToDeviceUnits(80), 0) };
        var cancel = new Button
        {
            Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true,
            MinimumSize = new Size(LogicalToDeviceUnits(80), 0), Margin = Scaled(6, 0, 0, 0),
        };

        var folderRow = new TableLayoutPanel
        {
            ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = Scaled(0, 3, 0, 9),
        };
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _folder.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        folderRow.Controls.Add(_folder, 0, 0);
        folderRow.Controls.Add(browse, 1, 0);

        var kinds = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = Scaled(0, 3, 0, 9),
        };
        _terminal.Margin = Scaled(0, 0, 12, 0);
        _vsCode.Margin = Padding.Empty;
        kinds.Controls.AddRange([_terminal, _vsCode]);
        _startClaude.Margin = Scaled(0, 0, 0, 9);
        _vsCode.CheckedChanged += (_, _) =>
        {
            _startClaudeShown = _vsCode.Checked;
            _startClaude.Visible = _startClaudeShown;
            UpdatePrevious();
        };
        _startClaude.CheckedChanged += (_, _) => UpdatePrevious();

        var previousChoices = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = Scaled(0, 3, 0, 9),
        };
        _prevLast.Margin = Scaled(0, 0, 12, 0);
        _prevAsk.Margin = Scaled(0, 0, 12, 0);
        _prevNew.Margin = Padding.Empty;
        previousChoices.Controls.AddRange([_prevLast, _prevAsk, _prevNew]);
        var previousCaption = Caption("Previous conversation");
        previousCaption.Margin = Padding.Empty;
        _previousRow.Margin = Padding.Empty;
        _previousRow.Controls.AddRange([previousCaption, previousChoices]);

        var iconRow = BuildIconRow(width);

        _name.Margin = Scaled(0, 3, 0, 3);
        // One line is always reserved for the error, so the dialog doesn't jump.
        _error.Margin = Scaled(0, 0, 0, 12);
        _error.MinimumSize = new Size(0, TextRenderer.MeasureText("Ag", Font).Height);
        _error.WrapTo(width);

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill,
            Margin = Padding.Empty, WrapContents = false,
        };
        buttons.Controls.AddRange([cancel, _create]);

        var layout = new TableLayoutPanel
        {
            ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill,
            MinimumSize = new Size(width, 0),
        };
        layout.Controls.Add(Caption("Folder"));
        layout.Controls.Add(folderRow);
        layout.Controls.Add(Caption("Opens in"));
        layout.Controls.Add(kinds);
        layout.Controls.Add(_startClaude);
        layout.Controls.Add(_previousRow);
        layout.Controls.Add(Caption("Name"));
        layout.Controls.Add(_name);
        layout.Controls.Add(Caption("Icon"));
        layout.Controls.Add(iconRow);
        layout.Controls.Add(_error);
        layout.Controls.Add(buttons);
        Controls.Add(layout);

        AcceptButton = _create;
        CancelButton = cancel;

        browse.Click += (_, _) => Browse();
        _create.Click += (_, _) => Create();
        _name.TextChanged += (_, _) =>
        {
            if (!_settingName) _nameEdited = true;
            UpdateCreate();
        };

        if (!string.IsNullOrEmpty(initialDir)) SetFolder(initialDir);
        UpdateCreate();
        RefreshIcon();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _preview.Image?.Dispose();
            _preview.Image = null;
            foreach (var image in _tileImages) image.Dispose();
            _tileImages.Clear();
            _tip.Dispose();
        }
        base.Dispose(disposing);
    }

    // The app-icon tile, 20 picture tiles in neutral grey, then 20 colour swatches, with the preview on the right.
    // Tiles and swatches are radio buttons sharing a parent per strip, so Tab lands on the chosen one and the arrow keys move within it.
    private TableLayoutPanel BuildIconRow(int width)
    {
        var tip = _tip;
        var tileImage = LogicalToDeviceUnits(28);
        var tileSize = new Size(LogicalToDeviceUnits(34), LogicalToDeviceUnits(34));
        var stripWidth = width - LogicalToDeviceUnits(64 + 16);

        var tiles = new FlowLayoutPanel
        {
            AutoSize = true, WrapContents = true, FlowDirection = FlowDirection.LeftToRight,
            MaximumSize = new Size(stripWidth, 0), Margin = Scaled(0, 3, 0, 6),
        };
        AddTile(tiles, tip, "clauderoo", null, AppIconImage(tileImage), tileSize);
        foreach (var (id, name) in ShortcutIcons.Pictures)
        {
            var image = ShortcutIcons.Thumbnail(id, NeutralTile, tileImage);
            _tileImages.Add(image);
            AddTile(tiles, tip, name, id, image, tileSize);
        }

        var swatches = new FlowLayoutPanel
        {
            AutoSize = true, WrapContents = true, FlowDirection = FlowDirection.LeftToRight,
            MaximumSize = new Size(stripWidth, 0), Margin = Scaled(0, 0, 0, 3),
        };
        var swatchSize = new Size(LogicalToDeviceUnits(26), LogicalToDeviceUnits(26));
        foreach (var (id, name, color) in ShortcutIcons.Colors)
        {
            var swatch = new ColourSwatch(color)
            {
                AccessibleName = name, Size = swatchSize, Margin = Scaled(1, 1, 1, 1), Enabled = false,
                Checked = id == DefaultColour, TabStop = id == DefaultColour,
            };
            tip.SetToolTip(swatch, name);
            var colourId = id;
            swatch.CheckedChanged += (_, _) =>
            {
                if (!swatch.Checked) return;
                _colour = colourId;
                RefreshIcon();
            };
            _swatches.Add(swatch);
            swatches.Controls.Add(swatch);
        }

        var strips = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = Padding.Empty,
        };
        strips.Controls.AddRange([tiles, swatches]);

        _preview.Size = new Size(LogicalToDeviceUnits(64), LogicalToDeviceUnits(64));
        _preview.Margin = Scaled(16, 3, 0, 3);

        var row = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = Scaled(0, 0, 0, 6) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(strips, 0, 0);
        row.Controls.Add(_preview, 1, 0);
        return row;
    }

    private Bitmap AppIconImage(int size)
    {
        using var icon = AppIcons.Load(AppIconState.Normal, new Size(size, size), SystemInformation.HighContrast);
        var image = icon.ToBitmap();
        _tileImages.Add(image);
        return image;
    }

    private void AddTile(FlowLayoutPanel strip, ToolTip tip, string name, string? picture, Bitmap image, Size size)
    {
        var tile = new RadioButton
        {
            Appearance = Appearance.Button, FlatStyle = FlatStyle.Flat, Image = image, ImageAlign = ContentAlignment.MiddleCenter,
            AccessibleName = name, Size = size, Margin = Scaled(1, 1, 1, 1), UseVisualStyleBackColor = false,
            BackColor = SystemColors.Control, Checked = picture is null, TabStop = picture is null,
        };
        tile.FlatAppearance.BorderSize = 1;
        tile.FlatAppearance.BorderColor = SystemColors.ControlDark;
        tile.FlatAppearance.CheckedBackColor = SystemColors.GradientActiveCaption;
        tip.SetToolTip(tile, name);
        tile.CheckedChanged += (_, _) =>
        {
            if (!tile.Checked) return;
            _picture = picture;
            foreach (var swatch in _swatches) swatch.Enabled = picture is not null;
            RefreshIcon();
        };
        _tiles.Add(tile);
        strip.Controls.Add(tile);
    }

    private void RefreshIcon()
    {
        var old = _preview.Image;
        var size = _preview.Width;
        try
        {
            if (_picture is null)
            {
                using var icon = AppIcons.Load(AppIconState.Normal, new Size(size, size), SystemInformation.HighContrast);
                _preview.Image = icon.ToBitmap();
            }
            else _preview.Image = ShortcutIcons.Thumbnail(_picture, ShortcutIcons.Colors.First(c => c.Id == _colour).Color, size);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            _preview.Image = null; // the preview is a courtesy; Create still reports a real problem
        }
        old?.Dispose();
    }

    // A round colour button: a filled circle, a ring when chosen, faded while the clauderoo icon is selected.
    private sealed class ColourSwatch : RadioButton
    {
        private readonly Color _fill;

        public ColourSwatch(Color fill)
        {
            _fill = fill;
            Appearance = Appearance.Button;
            FlatStyle = FlatStyle.Flat;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? SystemColors.Control);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var ring = Math.Max(2, Width / 12);
            var inner = new Rectangle(ring + 1, ring + 1, Width - 2 * (ring + 1) - 1, Height - 2 * (ring + 1) - 1);
            using (var brush = new SolidBrush(Enabled ? _fill : Color.FromArgb(70, _fill)))
                g.FillEllipse(brush, inner);
            if (Checked)
            {
                using var pen = new Pen(Enabled ? SystemColors.WindowText : SystemColors.GrayText, ring);
                g.DrawEllipse(pen, new Rectangle(ring / 2, ring / 2, Width - ring - 1, Height - ring - 1));
            }
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }
    }

    private Label Caption(string text) =>
        new() { Text = text, AutoSize = true, Margin = Padding.Empty, UseMnemonic = false };

    private Padding Scaled(int l, int t, int r, int b) =>
        new(LogicalToDeviceUnits(l), LogicalToDeviceUnits(t), LogicalToDeviceUnits(r), LogicalToDeviceUnits(b));

    // Shown wherever Claude starts: always for Terminal, and for VS Code only while Start Claude is ticked.
    private void UpdatePrevious()
    {
        _previousShown = !_vsCode.Checked || _startClaude.Checked;
        _previousRow.Visible = _previousShown;
    }

    private string Previous => PreviousConversation.Id(_prevNew.Checked ? PreviousMode.New : _prevAsk.Checked ? PreviousMode.Ask : PreviousMode.Last);

    private ShortcutKind Kind => _vsCode.Checked ? ShortcutKind.VsCode : ShortcutKind.Terminal;

    // Focus selects a textbox's whole text, which hides the end of a long folder path; caret at the end, nothing selected.
    private void ClearFolderSelection()
    {
        _folder.SelectionStart = _folder.Text.Length;
        _folder.SelectionLength = 0;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        ClearFolderSelection();
    }

    private void SetFolder(string dir)
    {
        _folder.Text = dir;
        ClearFolderSelection();
        if (!_nameEdited) SetName(dir.Length == 0 ? "" : DesktopShortcut.DefaultName(_profile, dir));
        UpdateCreate();
    }

    private void SetName(string text)
    {
        _settingName = true;
        try { _name.Text = text; }
        finally { _settingName = false; }
    }

    private void Browse()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = $"Choose the folder {_profile} opens in", UseDescriptionForTitle = true,
            InitialDirectory = Directory.Exists(_folder.Text) ? _folder.Text : "",
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) SetFolder(dlg.SelectedPath);
    }

    private bool CanCreate => _folder.Text.Length > 0 && Directory.Exists(_folder.Text) && _name.Text.Trim().Length > 0;

    private void UpdateCreate() => _create.Enabled = CanCreate;

    private void ShowError(string message) => _error.Show(Glyph.Error, StatusColors.Fail, message);

    private void Create()
    {
        // The replace prompt pumps messages, so a second click or Enter could arrive while it is up.
        if (_creating || !CanCreate) return;
        _creating = true;
        _error.Show(null, StatusColors.Muted, "");
        try
        {
            if (Kind == ShortcutKind.VsCode) _checkVsCode();
            else if (_terminalProblem(_folder.Text) is { } problem) throw new ClauderooException(problem);
            var path = DesktopShortcut.PathFor(_desktopDir, _name.Text.Trim());
            if (File.Exists(path) && !_confirmReplace(this, path)) return;
            // The task is written before the .lnk on purpose: an existing .lnk must not be overwritten before the user can decline
            // the "no task" prompt below, and an orphan task is harmless because code-session only starts Claude when the marker is set.
            // The tray discards the CLI's output, so what the CLI would say about tasks.json is checked here, while the user is looking.
            if (Kind == ShortcutKind.VsCode && _startClaude.Checked && !AddTask()) return;
            var icon = ChosenIcon();
            DesktopShortcut.Write(path, Kind, _profile, _folder.Text, _trayExe(), _startClaude.Checked, icon, Previous);
            CreatedPath = path;
        }
        catch (ClauderooException e)
        {
            ShowError(e.Message);
            return;
        }
        finally { _creating = false; }
        DialogResult = DialogResult.OK;
        Close();
    }

    // The composed .ico for the picked picture and colour; null for the app icon, and also when it can't be saved:
    // the shortcut is still worth making, so it keeps the clauderoo icon and says so.
    private string? ChosenIcon()
    {
        IconFellBack = false;
        if (_picture is null) return null;
        try { return _ensureIcon(_picture, _colour); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            IconFellBack = true;
            ShowError($"Couldn't save the chosen icon ({e.Message}), so the shortcut uses the clauderoo icon.");
            return null;
        }
    }

    // False when the task couldn't be added and the user chose not to make the shortcut anyway.
    private bool AddTask()
    {
        string problem;
        try
        {
            var result = _ensureTasks(_folder.Text);
            TaskAdded = result is TasksResult.Created or TasksResult.Added;
            if (result != TasksResult.LeftAlone) return true;
            problem = $"{VsCodeTasks.FileIn(_folder.Text)} has comments or isn't plain JSON, so Claude won't start automatically.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = $"Couldn't add the Claude task to {VsCodeTasks.FileIn(_folder.Text)}: {e.Message} Claude won't start automatically.";
        }
        ShowError(problem);
        return _confirmWithoutTask(this, problem + " Create the shortcut anyway?");
    }

    /// <summary>Shows the dialog above <paramref name="owner"/>; the created .lnk path, or null on Cancel.</summary>
    public static string? Ask(IWin32Window owner, string profile, string? initialDir, string desktopDir, ClauderooPaths paths,
        Func<IWin32Window, string, bool> confirmReplace, Func<string> trayExe, Action checkVsCode,
        Func<string, string?> terminalProblem, Func<string, TasksResult> ensureTasks,
        Func<IWin32Window, string, bool> confirmWithoutTask, out bool taskAdded, out bool iconFellBack)
    {
        using var dlg = new ShortcutDialog(profile, initialDir, desktopDir, confirmReplace, trayExe, checkVsCode, terminalProblem,
            ensureTasks, confirmWithoutTask, paths);
        var created = dlg.ShowDialog(owner) == DialogResult.OK ? dlg.CreatedPath : null;
        taskAdded = created is not null && dlg.TaskAdded;
        iconFellBack = created is not null && dlg.IconFellBack;
        return created;
    }

    // Test accessors.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string FolderForTest { get => _folder.Text; set => SetFolder(value); }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string NameForTest { get => _name.Text; set => _name.Text = value; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal ShortcutKind KindForTest { get => Kind; set { _vsCode.Checked = value == ShortcutKind.VsCode; _terminal.Checked = !_vsCode.Checked; } }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool StartClaudeForTest { get => _startClaude.Checked; set => _startClaude.Checked = value; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string PreviousForTest
    {
        get => Previous;
        set
        {
            if (!PreviousConversation.TryParse(value, out var mode))
                throw new ArgumentException($"Unknown mode '{value}'.", nameof(value));
            var button = mode switch { PreviousMode.Last => _prevLast, PreviousMode.Ask => _prevAsk, _ => _prevNew };
            button.Checked = true;
        }
    }
    internal bool PreviousVisibleForTest => _previousShown;
    internal bool StartClaudeVisibleForTest => _startClaudeShown;
    internal bool TaskAddedForTest => TaskAdded;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string? PictureForTest
    {
        get => _picture;
        set
        {
            var index = value is null ? -1 : ShortcutIcons.Pictures.ToList().FindIndex(p => p.Id == value);
            if (value is not null && index < 0) throw new ArgumentException($"Unknown picture '{value}'.", nameof(value));
            _tiles[index + 1].Checked = true;
        }
    }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal string ColourForTest
    {
        get => _colour;
        set => _swatches[ShortcutIcons.Colors.ToList().FindIndex(c => c.Id == value)].Checked = true;
    }
    internal bool ColoursEnabledForTest => _swatches.All(s => s.Enabled);
    internal IReadOnlyList<string> IconTileNamesForTest => _tiles.Select(t => t.AccessibleName!).ToList();
    internal IReadOnlyList<string> ColourNamesForTest => _swatches.Select(s => s.AccessibleName!).ToList();
    internal int FolderSelectionLengthForTest => _folder.SelectionLength;
    internal int FolderSelectionStartForTest => _folder.SelectionStart;
    internal bool IconFellBackForTest => IconFellBack;
    internal bool CreateEnabledForTest => _create.Enabled;
    internal string ErrorForTest => _error.Text;
    internal void CreateForTest() => Create();
}
