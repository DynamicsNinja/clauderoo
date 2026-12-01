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

    private readonly TextBox _folder = new() { ReadOnly = true, Dock = DockStyle.Fill, AccessibleName = "Folder" };
    private readonly RadioButton _terminal = new() { Text = "&Terminal", Checked = true, AutoSize = true };
    private readonly RadioButton _vsCode = new() { Text = "&VS Code", AutoSize = true };
    private readonly CheckBox _startClaude = new()
    {
        Text = "Start Claude in VS Code's terminal", Checked = true, AutoSize = true, Visible = false, UseMnemonic = false,
    };
    private readonly TextBox _name = new() { Dock = DockStyle.Fill, AccessibleName = "Name" };
    private readonly GlyphLabel _error = new() { GlyphSize = 14 };
    private readonly Button _create;
    private bool _startClaudeShown; // Visible reads false until the dialog itself is shown
    private bool _nameEdited;
    private bool _settingName;
    private bool _creating;

    /// <summary>The .lnk written by Create; null until then.</summary>
    internal string? CreatedPath { get; private set; }

    /// <summary>True when Create put the Claude task into the folder's tasks.json, so VS Code will ask to allow it.</summary>
    internal bool TaskAdded { get; private set; }

    internal ShortcutDialog(string profile, string? initialDir, string desktopDir, Func<IWin32Window, string, bool> confirmReplace,
        Func<string> trayExe, Action checkVsCode, Func<string, string?> terminalProblem, Func<string, TasksResult> ensureTasks,
        Func<IWin32Window, string, bool> confirmWithoutTask)
    {
        _profile = profile;
        _desktopDir = desktopDir;
        _confirmReplace = confirmReplace;
        _trayExe = trayExe;
        _checkVsCode = checkVsCode;
        _terminalProblem = terminalProblem;
        _ensureTasks = ensureTasks;
        _confirmWithoutTask = confirmWithoutTask;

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
        };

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
        layout.Controls.Add(Caption("Name"));
        layout.Controls.Add(_name);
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
    }

    private Label Caption(string text) =>
        new() { Text = text, AutoSize = true, Margin = Padding.Empty, UseMnemonic = false };

    private Padding Scaled(int l, int t, int r, int b) =>
        new(LogicalToDeviceUnits(l), LogicalToDeviceUnits(t), LogicalToDeviceUnits(r), LogicalToDeviceUnits(b));

    private ShortcutKind Kind => _vsCode.Checked ? ShortcutKind.VsCode : ShortcutKind.Terminal;

    private void SetFolder(string dir)
    {
        _folder.Text = dir;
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
            // The tray discards the CLI's output, so what the CLI would say about tasks.json is checked here, while the user is looking.
            if (Kind == ShortcutKind.VsCode && _startClaude.Checked && !AddTask()) return;
            DesktopShortcut.Write(path, Kind, _profile, _folder.Text, _trayExe(), _startClaude.Checked);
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
    public static string? Ask(IWin32Window owner, string profile, string? initialDir, string desktopDir,
        Func<IWin32Window, string, bool> confirmReplace, Func<string> trayExe, Action checkVsCode,
        Func<string, string?> terminalProblem, Func<string, TasksResult> ensureTasks,
        Func<IWin32Window, string, bool> confirmWithoutTask, out bool taskAdded)
    {
        using var dlg = new ShortcutDialog(profile, initialDir, desktopDir, confirmReplace, trayExe, checkVsCode, terminalProblem,
            ensureTasks, confirmWithoutTask);
        var created = dlg.ShowDialog(owner) == DialogResult.OK ? dlg.CreatedPath : null;
        taskAdded = created is not null && dlg.TaskAdded;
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
    internal bool StartClaudeVisibleForTest => _startClaudeShown;
    internal bool TaskAddedForTest => TaskAdded;
    internal bool CreateEnabledForTest => _create.Enabled;
    internal string ErrorForTest => _error.Text;
    internal void CreateForTest() => Create();
}
