using Clauderoo.Core;
using Microsoft.Win32;
// WPF (UseWPF) adds its own file dialogs to Microsoft.Win32: this window uses the WinForms ones.
using OpenFileDialog = System.Windows.Forms.OpenFileDialog;
using SaveFileDialog = System.Windows.Forms.SaveFileDialog;

namespace Clauderoo.Tray;

// The Profiles window: pick each profile's provider and env vars. Thin over ProfileManager.
// Layout is driven by auto-sizing panels (no fixed pixel positions), so it fits at any display scaling.
// Provider and sign-in words come from TrayText, so the window and the tray say the same thing.
sealed class ProfilesForm : Form
{
    private const string BaseTitle = "clauderoo — Profiles";
    private const string RestartText = "Running sessions pick up changes when restarted.";
    private const string CheckText = "&Check setup";
    private const string SaveAndCheckText = "Save and &check";

    private const string WhatsSharedText =
        "Your home profile is your normal Claude setup. clauderoo shares these from it with every other profile and " +
        "keeps them in step while it runs:\n\n" +
        "•  settings (settings.json), CLAUDE.md and keybindings\n" +
        "•  plugins, skills, hooks, agents, commands and output styles\n" +
        "•  MCP servers\n\n" +
        "Each profile keeps its own sign-in, provider and environment variables. Change a shared thing in your home " +
        "profile and every profile gets it.\n\n" +
        "To give a profile its own copy of something, or leave single skills, MCP servers or plugins out of it, select " +
        "the profile and choose Sharing….";

    /// <summary>A profile's last check, kept for the life of the tray process (closing the window keeps it).</summary>
    private sealed record CheckRecord(DateTime At, string Provider, CheckStatus? Status, string Message, IReadOnlyList<CheckItem>? Items);
    private static readonly Dictionary<string, CheckRecord> LastChecks = new(StringComparer.OrdinalIgnoreCase);

    private readonly ProfileManager _pm;
    private readonly Action<string> _startSession;
    private readonly Action? _showProblems;
    private readonly WriteGate? _gate;
    private readonly Action? _autoSwitchChanged;
    private Action? _resultLink;   // what the link at the end of the result line does (Undo, Open Problems…)
    private readonly Gcloud _gcloud = new();
    private readonly ToolTip _tips = new();

    private readonly ListBox _list = new()
    {
        Dock = DockStyle.Fill, IntegralHeight = false, Margin = new Padding(0, 0, 0, 6), DrawMode = DrawMode.OwnerDrawFixed,
    };
    private readonly FlowLayoutPanel _leftButtons;
    private readonly Button _new = Btn("&New…");
    private readonly Button _rename = Btn("Rena&me…");
    private readonly Button _remove = Btn("Remo&ve");
    // The menu bar: actions on the list and on clauderoo as a whole, kept out of the selected profile's settings.
    private readonly MenuStrip _menu = new() { Dock = DockStyle.Top, RenderMode = ToolStripRenderMode.System, Padding = new Padding(0, 2, 0, 2) };
    private readonly ToolStripMenuItem _autoSwitch = new("&Auto-switch…") { ToolTipText = "Switch the default profile when it nears a usage limit." };
    private readonly ToolStripMenuItem _export = new("E&xport…");
    private readonly ToolStripMenuItem _import = new("&Import");
    private readonly ToolStripMenuItem _importFile = new("From a &file…");
    private readonly ToolStripMenuItem _importLink = new("From a &link…") { ToolTipText = "Download a shared export from an https link." };
    private readonly ToolStripMenuItem _removedCopies = new("&Restore removed profiles…") { ToolTipText = "Restore or permanently delete removed profiles." };
    private readonly ToolStripMenuItem _duplicate = new("&Duplicate…");
    private readonly ToolStripMenuItem _miRename = new("Rena&me…");
    private readonly ToolStripMenuItem _miRemove = new("Remo&ve");

    // Header: who the selected profile is, its usage, and the two things people come here to do.
    private readonly Label _headName = new() { AutoSize = true, Margin = new Padding(0, 0, 0, 2), UseMnemonic = false };
    private readonly GlyphLabel _headDetail = new() { Margin = new Padding(0, 0, 0, 4) };
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 0) };
    private readonly TabPage _tabAccount = Page("Account");
    private readonly TabPage _tabFolders = Page("Folders");
    private readonly TabPage _tabEnv = Page("Environment");
    private readonly TabPage _tabSharing = Page("Sharing");
    private readonly WrapLabel _sharingText = new() { Margin = new Padding(0, 0, 0, 8) };
    private readonly WrapLabel _foldersNote = new()
    {
        Text = "Changes on this tab are saved right away.", ForeColor = SystemColors.GrayText, Margin = new Padding(0, 10, 0, 0),
    };
    private readonly Button _revert = Btn("Revert");
    private readonly ComboBox _provider = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 0, 2),
        AccessibleName = "Provider",
    };
    private static readonly string[] ProviderOrder = [Providers.Login, Providers.Vertex, Providers.ApiKey, Providers.Token];
    // Vertex's model names are optional: folded away unless one is set.
    private readonly LinkLabel _modelsToggle = new() { AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
    private readonly TableLayoutPanel _modelsPanel = FieldGrid();
    private bool _modelsOpen;
    private Font? _headFont;

    // Home: an explanation instead of disabled controls.
    private readonly TableLayoutPanel _homePanel;
    private readonly GlyphLabel _homeHeading = new() { GlyphSize = 16, Margin = new Padding(0, 0, 0, 4) };
    private readonly WrapLabel _homeText = new() { Margin = new Padding(0, 0, 0, 2) };
    private readonly LinkLabel _whatsShared = new() { Text = "What's shared?", AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
    private readonly GlyphLabel _homeAccount = new() { Margin = new Padding(0, 0, 0, 8) };

    private readonly TableLayoutPanel _providerRow;

    private readonly TableLayoutPanel _vertexPanel = FieldGrid();
    private readonly TextBox _project = Field("e.g. my-gcp-project");
    private readonly TextBox _region = Field("e.g. eu or europe-west1");
    private readonly TextBox _sonnet = Field("e.g. claude-sonnet-5-5");
    private readonly TextBox _opus = Field("empty = Claude's default");
    private readonly TextBox _haiku = Field("empty = Claude's default");
    private readonly WrapLabel _vertexHelp = new()
    {
        Text = "Your Google Cloud admin can tell you the project and region. Leave a model empty to use Claude's default.",
        ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, 6),
    };

    private readonly TableLayoutPanel _apiKeyPanel = FieldGrid();
    private readonly TextBox _apiKey = Field("");

    private readonly TableLayoutPanel _tokenPanel = FieldGrid();
    private readonly TextBox _token = Field("");
    private readonly WrapLabel _tokenHelp = new()
    {
        Text = "Create one with 'claude setup-token'. Sessions started from clauderoo use it; a plain 'claude' " +
               "isn't signed in with it.",
        ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, 6),
    };
    private const string TokenSavedCue = "(saved — leave empty to use it, or paste a new one)";
    private const string KeySavedCue = "•••• saved — leave empty to use it, or paste a new one";
    // Shown under a saved key or token, whichever provider is in use: switching provider keeps it.
    private readonly LinkLabel _forget = new() { AutoSize = true, Margin = new Padding(0, 0, 0, 6) };
    private const string TokenCue = "Paste the token (sk-ant-oat…)";

    // Folders that `cr start` maps to this profile; changed right away (not part of Save).
    private readonly Label _foldersLabel = new() { Text = "Projects that use this profile", AutoSize = true, Margin = new Padding(0, 0, 0, 0) };
    private readonly WrapLabel _foldersHint = new()
    {
        Text = "Running 'cr start' in one of these folders, or a folder inside it, uses this profile.",
        ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, 3),
    };
    private readonly TableLayoutPanel _foldersRow;
    private readonly ListBox _folders = new()
    {
        Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, IntegralHeight = false, HorizontalScrollbar = true,
        Margin = new Padding(0, 0, 6, 0), AccessibleName = "Folders",
    };
    private readonly Button _addFolder = Btn("Add folder…");
    private readonly Button _removeFolder = Btn("Remove folder");
    private readonly Button _shortcut = Btn("Desktop s&hortcut…");
    // Own / Share again / what's left out, per shared item (SharingDialog).
    private readonly Button _sharing = Btn("Sharin&g…");
    internal ToolStripMenuItem ImportMenuForTest => _import;
    internal Button SharingButtonForTest => _sharing;

    // Start folder: where Start session (here and in the tray) opens; saved right away, like folder mappings.
    private readonly Label _startDirLabel = new() { Text = "Start session opens in", AutoSize = true, Margin = new Padding(0, 14, 0, 0) };
    private readonly TableLayoutPanel _startDirRow = Table(3);
    private readonly TextBox _startDir = new()
    {
        ReadOnly = true, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 2, 6, 2),
        PlaceholderText = "Your user folder", AccessibleName = "Start folder",
    };
    private readonly Button _browseStartDir = Btn("Browse…");
    private readonly Button _clearStartDir = Btn("Reset");

    private readonly TableLayoutPanel _loginPanel = FieldGrid();
    private readonly Label _account = new() { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 3, 0, 3), UseMnemonic = false };

    // Usage: a bar per window, the plan and "as of", and Refresh (Claude login); otherwise why it isn't tracked.
    private readonly UsageView? _usageView;
    // In the header, without a frame: Claude-login profiles only.
    private readonly Panel _usageGroup = new()
    {
        AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, 0, 4), Padding = Padding.Empty,
    };
    private readonly TableLayoutPanel _usageRows = Table(3);
    // Right margin: the group's border and padding, so the wrapped lines stay inside it.
    private readonly WrapLabel _usageInfo = new() { ForeColor = SystemColors.GrayText, Margin = new Padding(0, 2, 0, 2) };
    private readonly GlyphLabel _usageStatus = new() { Margin = new Padding(0, 2, 0, 2) };
    private readonly Button _usageRefresh = Btn("Re&fresh");
    // Shown instead of Refresh when the sign-in has expired: clauderoo never renews a token, but claude does when a
    // session starts, so checking again would only find the same expired sign-in.
    private readonly Button _usageRenew = Btn("Start session to renew");

    // Required fields that are still empty (provider part).
    private readonly GlyphLabel _fieldError = new() { Margin = new Padding(0, 0, 0, 6) };

    private readonly Button _check = Btn(CheckText);
    private readonly Button _copy = Btn("Cop&y results");
    private readonly Button _signIn = Btn("Sign &in to Google…");
    // No access key: every letter of "Live check" is taken by another control.
    private readonly CheckBox _liveCheck = new() { Text = "Include a live test", AutoSize = true, Margin = new Padding(6, 4, 6, 0) };
    private readonly WrapLabel _liveNote = new() { ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, 6) };
    private readonly GlyphLabel _checkStatus = new() { Margin = new Padding(0, 0, 0, 6) };
    private readonly CheckListView _checkList = new()
    {
        Margin = new Padding(0, 0, 0, 6), Visible = false,
    };
    private readonly FlowLayoutPanel _checkRow;
    private readonly TableLayoutPanel _root;
    private readonly TableLayoutPanel _right;
    private readonly TableLayoutPanel _top;
    private readonly FlowLayoutPanel _envButtons;

    private readonly Label _envLabel = new() { Text = "Environment variables", AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
    private readonly WrapLabel _envHint = new()
    {
        Text = "clauderoo sets the provider's own variables for you; add only extras here (e.g. HTTPS_PROXY).",
        ForeColor = SystemColors.GrayText, Margin = new Padding(0, 0, 0, 3),
    };
    private readonly DataGridView _env = new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = true, AllowUserToDeleteRows = true,
        AllowUserToResizeRows = false, RowHeadersVisible = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
        AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells,
        SelectionMode = DataGridViewSelectionMode.CellSelect,
        BackgroundColor = SystemColors.Window, Margin = new Padding(0, 0, 0, 3),
    };
    private readonly Button _envDelete = Btn("Remove varia&ble");
    private readonly GlyphLabel _envError = new() { Margin = new Padding(0, 3, 0, 0) };

    private readonly WrapLinkLabel _result = new()
    {
        Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 0, 3),
    };
    private readonly Label _restartNote = new()
    {
        Text = RestartText, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText,
        Margin = new Padding(0, 0, 12, 0),
    };
    private readonly Label _unsaved = new()
    {
        Text = "Unsaved changes", AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText,
        Margin = new Padding(6, 0, 6, 0), Visible = false,
    };
    private readonly Button _setDefault = Btn("Set as &default");
    private readonly Button _start = Btn("S&tart session");
    private readonly Button _save = Btn("&Save");
    private readonly ToolStripMenuItem _useFromClaude = new("&Connect Claude to clauderoo (MCP)…")
    {
        ToolTipText = "Shows the command that lets a Claude session list profiles, check usage and hand prompts to another profile.",
    };

    private readonly System.Windows.Forms.Timer _runningTimer = new() { Interval = 3000 };
    private Dictionary<string, int> _running = new(StringComparer.Ordinal);
    private volatile bool _runningBusy; // a background Running() read is in flight
    private Icon? _icon;
    private Font? _boldFont;
    private bool _highContrast = SystemInformation.HighContrast;

    private ProfileInfo? _currentInfo;
    private string? _current;      // profile shown in the editor
    private bool _currentIsHome;
    private bool _currentIsDefault;
    private bool _hasSavedKey;     // the current profile has an API key stored
    private bool _hasSavedToken;   // the current profile has a Claude token stored
    private string _loadedState = "";
    private bool _loading;         // suppresses change handlers while filling controls
    private bool _switching;       // suppresses re-entrant selection changes
    private string? _undoName;     // removed profile the status line offers to restore
    private bool _showRestart;     // the last action saved the current profile (the restart note may apply)
    private string? _checkingFor;  // profile a check is running for (one at a time)
    private string? _checkingProvider; // the provider a checklist check (Vertex, live check) is running for
    private int _checkSeq;         // bumped when a check is cancelled: its result is dropped
    private CancellationTokenSource? _checkCts; // the running setup check, if any
    private Task? _checkTask;      // its background task (completes once its claude process is killed)
    private CheckProgressModel? _checkProgress; // its live checklist (rows fill in as each check finishes)

    /// <param name="showProblems">Opens the tray's Problems window; without it a result lists problem titles only.</param>
    /// <param name="usage">The tray's usage readings and Refresh; without it the Usage group says nothing is known yet.</param>
    /// <param name="gate">The tray's write gate: the window's writes take turns with the tray's (syncs, auto-switch).</param>
    /// <param name="autoSwitchChanged">Called after the Auto-switch settings were saved (the tray decides again).</param>
    public ProfilesForm(ProfileManager pm, Action<string> startSession, Action? showProblems = null, UsageView? usage = null,
        WriteGate? gate = null, Action? autoSwitchChanged = null)
    {
        _pm = pm;
        _startSession = startSession;
        _showProblems = showProblems;
        _usageView = usage;
        _gate = gate;
        _autoSwitchChanged = autoSwitchChanged;

        Text = BaseTitle;
        StartPosition = FormStartPosition.CenterScreen;
        Padding = new Padding(12);
        ShowInTaskbar = true;
        try { Icon = _icon = AppIcons.Load(AppIconState.Normal, _highContrast); }
        catch (Exception) { /* keep the default icon */ }

        // Left: the profile list, with the three things done to a row under it. The rest is in the File menu.
        _list.MinimumSize = new Size(250, 200);
        _list.AccessibleName = "Profiles";
        var leftButtons = _leftButtons = Flow(FlowDirection.LeftToRight);
        leftButtons.Margin = new Padding(0, 0, 0, 0);
        leftButtons.Controls.AddRange([_new, _rename, _remove]);
        var left = Table(1);
        left.Dock = DockStyle.Fill;
        left.Margin = new Padding(0, 0, 12, 0);
        left.RowCount = 2;
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.Controls.Add(_list, 0, 0);
        left.Controls.Add(leftButtons, 0, 1);

        // Menu bar.
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.AddRange([
            new ToolStripMenuItem("&New profile…", null, (_, _) => Guard(NewProfile)),
            _duplicate, _miRename, _miRemove,
            new ToolStripSeparator(),
            _import, _export, _removedCopies,
            new ToolStripSeparator(),
            new ToolStripMenuItem("&Close", null, (_, _) => Close()),
        ]);
        // Rename and Remove follow their buttons (enabled, and why not).
        file.DropDownOpening += (_, _) =>
        {
            _miRename.Enabled = _rename.Enabled;
            _miRemove.Enabled = _remove.Enabled;
            _miRemove.ToolTipText = _remove.AccessibleDescription;
        };
        _miRename.Click += (_, _) => Guard(RenameProfile);
        _miRemove.Click += (_, _) => Guard(RemoveProfile);
        var tools = new ToolStripMenuItem("Too&ls");
        tools.DropDownItems.AddRange([_autoSwitch, _useFromClaude, new ToolStripSeparator(),
            new ToolStripMenuItem("A&bout clauderoo", null, (_, _) => MessageBox.Show(this, TrayText.About(AppVersion.Current, AppVersion.Repo),
                "About clauderoo", MessageBoxButtons.OK, MessageBoxIcon.Information))]);
        _menu.Items.AddRange([file, tools]);
        _menu.ShowItemToolTips = true;
        foreach (var dd in new[] { file, tools }) dd.DropDown.ShowItemToolTips = true;
        MainMenuStrip = _menu;

        // Account tab: the home explanation, or the provider and its fields, then the setup check.
        _homePanel = Table(1);
        _homePanel.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _homePanel.Margin = new Padding(0, 0, 0, 6);
        _homePanel.Controls.Add(_homeHeading, 0, 0);
        _homePanel.Controls.Add(_homeText, 0, 1);
        _homePanel.Controls.Add(_whatsShared, 0, 2);
        _homePanel.Controls.Add(_homeAccount, 0, 3);

        foreach (var p in ProviderOrder) _provider.Items.Add(TrayText.ProviderName(p));
        _provider.SelectedIndex = 0;
        _provider.MinimumSize = new Size(240, 0);
        _providerRow = Table(2);
        _providerRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _providerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        // Each label sits right before its control in the tab order, so its mnemonic moves focus there.
        _providerRow.Controls.Add(new Label { Text = "Pr&ovider:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 3, 12, 3) }, 0, 0);
        _providerRow.Controls.Add(_provider, 1, 0);
        _providerRow.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _providerRow.Margin = new Padding(0, 0, 0, 8);

        AddField(_vertexPanel, "&Project:", _project);
        AddField(_vertexPanel, "&Region:", _region);
        _vertexPanel.Margin = new Padding(0, 0, 0, 0);
        AddField(_modelsPanel, "Sonn&et model:", _sonnet);
        AddField(_modelsPanel, "Op&us model:", _opus);
        AddField(_modelsPanel, "&Haiku model:", _haiku);
        _modelsPanel.Margin = new Padding(0, 0, 0, 2);
        foreach (var tb in new[] { _project, _region, _sonnet, _opus, _haiku, _apiKey, _token })
            tb.MinimumSize = new Size(240, 0);
        _apiKey.UseSystemPasswordChar = true;
        AddField(_apiKeyPanel, "API &key:", _apiKey);
        _token.UseSystemPasswordChar = true;
        _token.AccessibleName = "Claude token";
        AddField(_tokenPanel, "Token:", _token);
        _tokenPanel.Margin = new Padding(0, 0, 0, 2);
        AddField(_loginPanel, "Account:", _account);

        _checkRow = Flow(FlowDirection.LeftToRight);
        _checkRow.Margin = new Padding(0, 8, 0, 4);
        _checkRow.Controls.AddRange([_check, _liveCheck, _copy, _signIn]);

        var account = Content(
            _homePanel, _providerRow, _vertexPanel, _modelsToggle, _modelsPanel, _vertexHelp, _apiKeyPanel, _tokenPanel, _tokenHelp,
            _forget, _loginPanel, _fieldError, _checkRow, _liveNote, _checkStatus, _checkList);
        _tabAccount.Controls.Add(account);

        // Folders tab: the projects that pick this profile, then where Start session opens. Both saved right away.
        var folderButtons = Flow(FlowDirection.TopDown);
        _addFolder.Margin = new Padding(0, 0, 0, 4);
        _removeFolder.Margin = new Padding(0, 0, 0, 4);
        _shortcut.Margin = Padding.Empty;
        folderButtons.Controls.AddRange([_addFolder, _removeFolder, _shortcut]);
        _foldersRow = Table(2);
        _foldersRow.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _foldersRow.Margin = new Padding(0, 0, 0, 6);
        _foldersRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _foldersRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _foldersRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _foldersRow.Controls.Add(_folders, 0, 0);
        _foldersRow.Controls.Add(folderButtons, 1, 0);

        _startDirRow.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _startDirRow.Margin = new Padding(0, 0, 0, 6);
        _startDirRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _startDirRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _startDirRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _startDirRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _startDirRow.Controls.Add(_startDir, 0, 0);
        _startDirRow.Controls.Add(_browseStartDir, 1, 0);
        _startDirRow.Controls.Add(_clearStartDir, 2, 0);
        var folders = Content(_foldersLabel, _foldersHint, _foldersRow, _startDirLabel, _startDirRow, _foldersNote);
        _tabFolders.Controls.Add(folders);

        // Environment tab: the grid takes the height.
        var envButtons = _envButtons = Flow(FlowDirection.LeftToRight);
        envButtons.Controls.Add(_envDelete);
        envButtons.Padding = new Padding(0, 3, 0, 0);
        _env.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Name", FillWeight = 40 });
        _env.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Value", FillWeight = 60 });
        _env.MinimumSize = new Size(300, 100);
        _env.Dock = DockStyle.Fill;
        var envArea = Table(1);
        envArea.AutoSize = false;
        envArea.Dock = DockStyle.Fill;
        envArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        envArea.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        envArea.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        envArea.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        envArea.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        envArea.Controls.Add(_envHint, 0, 0);
        envArea.Controls.Add(_env, 0, 1);
        envArea.Controls.Add(_envError, 0, 2);
        envArea.Controls.Add(envButtons, 0, 3);
        _tabEnv.Controls.Add(envArea);
        _tabEnv.AutoScroll = false;

        // Sharing tab.
        _sharing.Margin = new Padding(0, 2, 0, 6);
        var sharing = Content(_sharingText, _sharing);
        _tabSharing.Controls.Add(sharing);

        _tabs.TabPages.AddRange([_tabAccount, _tabFolders, _tabEnv, _tabSharing]);

        // Header: name, provider and account (and sessions running), usage bars; Start session and Set as default.
        _usageRows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _usageRows.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _usageRows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _usageRows.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _usageRefresh.Margin = new Padding(0, 2, 0, 2);
        _usageRenew.Margin = new Padding(0, 2, 0, 2);
        _usageRenew.Visible = false;
        var usageButtons = Flow(FlowDirection.LeftToRight);
        usageButtons.Controls.AddRange([_usageRefresh, _usageRenew]);
        var usageBody = Table(1);
        usageBody.Dock = DockStyle.Top;
        usageBody.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Control[] usageParts = [_usageRows, _usageInfo, _usageStatus, usageButtons];
        usageBody.RowCount = usageParts.Length;
        for (var i = 0; i < usageParts.Length; i++)
        {
            usageBody.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            usageBody.Controls.Add(usageParts[i], 0, i);
        }
        _usageGroup.Controls.Add(usageBody);
        _usageGroup.MinimumSize = new Size(300, 0);

        var headButtons = Flow(FlowDirection.LeftToRight);
        headButtons.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _start.Margin = Padding.Empty;
        headButtons.Controls.AddRange([_setDefault, _start]);
        var header = Table(2);
        header.Dock = DockStyle.Fill;
        header.Margin = new Padding(0, 0, 0, 4);
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.RowCount = 3;
        for (var i = 0; i < 3; i++) header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.Controls.Add(_headName, 0, 0);
        header.Controls.Add(headButtons, 1, 0);
        header.SetRowSpan(headButtons, 2);
        header.Controls.Add(_headDetail, 0, 1);
        header.Controls.Add(_usageGroup, 0, 2);
        header.SetColumnSpan(_usageGroup, 2);

        // Under the tabs: the restart note, then Save for the Account and Environment tabs.
        var saveButtons = Flow(FlowDirection.LeftToRight);
        saveButtons.Anchor = AnchorStyles.Right;
        _save.Margin = Padding.Empty;
        saveButtons.Controls.AddRange([_unsaved, _revert, _save]);
        var bottom = Table(2);
        bottom.Dock = DockStyle.Fill;
        bottom.Margin = new Padding(0, 8, 0, 0);
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        bottom.Controls.Add(_restartNote, 0, 0);
        bottom.Controls.Add(saveButtons, 1, 0);

        var right = _right = Table(1);
        right.AutoSize = false;
        right.Dock = DockStyle.Fill;
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        right.RowCount = 3;
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.Controls.Add(header, 0, 0);
        right.Controls.Add(_tabs, 0, 1);
        right.Controls.Add(bottom, 0, 2);
        _top = account;

        // Below both columns: the status line, with an optional Undo, across the window.
        _result.Visible = false;
        _result.Margin = new Padding(0, 8, 0, 0);
        var root = _root = Table(2);
        root.Dock = DockStyle.Fill;
        root.AutoSize = false;
        root.RowCount = 2;
        root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(left, 0, 0);
        root.Controls.Add(right, 1, 0);
        root.Controls.Add(_result, 0, 1);
        root.SetColumnSpan(_result, 2);
        root.Margin = new Padding(0, 6, 0, 0);
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 6, 12, 12) };
        body.Controls.Add(root);
        Controls.Add(body);
        Controls.Add(_menu); // docked after the body, so it takes the top edge first
        Padding = Padding.Empty;

        // All Padding/Margin/MinimumSize literals above are logical (96 DPI) units: scale them once.
        ScaleLiterals(this);
        ApplyDpiResources();
        AcceptButton = _save;

        // A fixed, comfortable size: every tab scrolls on its own, so the window never has to grow to fit.
        ClientSize = new Size(LogicalToDeviceUnits(900), LogicalToDeviceUnits(640));
        MinimumSize = new Size(LogicalToDeviceUnits(760), LogicalToDeviceUnits(520));
        _checkList.MaxContentHeight = LogicalToDeviceUnits(190);

        // Status labels wrap to the width of their column.
        WrapTo(account, _homeHeading, _homeText, _homeAccount, _vertexHelp, _tokenHelp, _liveNote, _fieldError, _checkStatus, _checkList);
        WrapTo(folders, _foldersHint, _foldersNote);
        WrapTo(envArea, _envHint, _envError);
        WrapTo(sharing, _sharingText);
        WrapTo(_usageGroup, _usageInfo, _usageStatus);
        WrapTo(root, _result);
        // The header's detail line wraps beside the buttons, not under them.
        void FitHeader()
        {
            _headDetail.WrapTo(Math.Max(1, header.ClientSize.Width - headButtons.Width - headButtons.Margin.Horizontal - _headDetail.Margin.Horizontal));
            header.PerformLayout();
        }
        _headDetail.AutoSize = false;
        _headDetail.Anchor = AnchorStyles.Left | AnchorStyles.Top;
        _headDetail.TextChanged += (_, _) => FitHeader();
        header.SizeChanged += (_, _) => FitHeader();
        FitHeader();
        // SizeChanged: a wrapped label takes its new height after TextChanged has been raised.
        foreach (var c in new Control[] { _checkStatus, _fieldError, _envError, _homeText, _checkList, _usageGroup })
            c.SizeChanged += (_, _) => EnsureFits();
        _result.TextChanged += (_, _) =>
        {
            _result.Visible = _result.Text.Length > 0;
            EnsureFits();
        };
        _result.SizeChanged += (_, _) => EnsureFits();
        _result.LinkClicked += (_, _) => { if (_resultLink is { } link) Guard(link); };
        _whatsShared.LinkClicked += (_, _) =>
            MessageBox.Show(this, WhatsSharedText, "What's shared?", MessageBoxButtons.OK, MessageBoxIcon.Information);

        _list.DrawItem += DrawProfile;
        _list.SelectedIndexChanged += (_, _) => OnListSelection();
        _new.Click += (_, _) => Guard(NewProfile);
        _rename.Click += (_, _) => Guard(RenameProfile);
        _remove.Click += (_, _) => Guard(RemoveProfile);
        _autoSwitch.Click += async (_, _) => await EditAutoSwitchAsync();
        _export.Click += (_, _) => Guard(ExportProfiles);
        _import.DropDownItems.AddRange([_importFile, _importLink]);
        _importFile.Click += (_, _) => Guard(ImportProfiles);
        _importLink.Click += (_, _) => Guard(ImportFromLink);
        _removedCopies.Click += (_, _) => Guard(ShowRemovedCopies);
        _duplicate.Click += (_, _) => Guard(DuplicateProfile);
        _browseStartDir.Click += (_, _) => Guard(BrowseStartDir);
        _clearStartDir.Click += (_, _) => Guard(ClearStartDir);
        _provider.SelectedIndexChanged += (_, _) =>
        {
            UpdateProviderPanels();
            OnEdited();
        };
        _modelsToggle.LinkClicked += (_, _) => { _modelsOpen = !_modelsOpen; UpdateProviderPanels(); };
        _revert.Click += (_, _) => Guard(() => LoadProfile(_currentInfo));
        _tips.SetToolTip(_revert, "Throw away the unsaved changes on the Account and Environment tabs.");
        foreach (var tb in new[] { _project, _region, _sonnet, _opus, _haiku, _apiKey, _token })
            tb.TextChanged += (_, _) => OnEdited();
        _folders.SelectedIndexChanged += (_, _) => _removeFolder.Enabled = _folders.SelectedIndex >= 0;
        _addFolder.Click += (_, _) => Guard(AddFolder);
        _removeFolder.Click += (_, _) => Guard(RemoveFolder);
        _shortcut.Click += (_, _) => Guard(MakeShortcut);
        _tips.SetToolTip(_sharing, "Choose what this profile shares with your home profile, owns, or leaves out.");
        _sharing.Click += (_, _) => Guard(() => { if (_current != null) SharingDialog.ShowFor(this, _pm, _current, w => RunWriteAsync(w)); });
        // Commit each keystroke so validation and the Save state follow typing in the grid.
        _env.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_env.IsCurrentCellDirty) _env.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _env.CellValueChanged += (_, _) => OnEdited();
        _env.RowsAdded += (_, _) => OnEdited();
        _env.RowsRemoved += (_, _) => OnEdited();
        _check.Click += (_, _) => RunCheck();
        _liveCheck.CheckedChanged += (_, _) => { UpdateLiveNote(); EnsureFits(); };
        _forget.LinkClicked += (_, _) => Guard(ForgetSecret);
        _copy.Click += (_, _) => CopyResults();
        _signIn.Click += (_, _) => Guard(_gcloud.OpenSignIn);
        _envDelete.Click += (_, _) => DeleteEnvRows();
        _setDefault.Click += async (_, _) => await SetDefaultAsync();
        // Only shows and copies the command; never runs it or writes ~/.claude.json, so it needs no WriteGate.
        _useFromClaude.Click += (_, _) => Guard(() => UseFromClaudeDialog.ShowFor(this));
        _start.Click += (_, _) => Guard(StartSession);
        _save.Click += (_, _) => Save();
        _runningTimer.Tick += (_, _) => RefreshRunning();
        _usageRefresh.Click += async (_, _) => await RefreshUsageAsync();
        _usageRenew.Click += (_, _) => Guard(StartSession);
        if (_usageView != null) _usageView.Changed += ShowUsage;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        Reload(null);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        RefreshRunning();
        _runningTimer.Start();
    }

    // ---------- DPI / theme dependent resources ----------

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyDpiResources();
        _checkList.MaxContentHeight = LogicalToDeviceUnits(190);
    }

    // Button glyphs, the bold fonts and the list's row height, for the current DPI and theme.
    private void ApplyDpiResources()
    {
        var dpi = DeviceDpi;
        foreach (var (b, g) in new (Button, Glyph)[]
                 {
                     (_new, Glyph.Add), (_rename, Glyph.Rename), (_remove, Glyph.Delete), (_check, Glyph.Diagnostic),
                     (_signIn, Glyph.Person), (_envDelete, Glyph.Remove), (_setDefault, Glyph.StarOutline),
                     (_start, Glyph.Play), (_save, Glyph.Save), (_usageRefresh, Glyph.Refresh), (_usageRenew, Glyph.Play),
                     (_addFolder, Glyph.FolderOpen), (_removeFolder, Glyph.Remove), (_revert, Glyph.Undo),
                     (_shortcut, Glyph.Add),
                 })
        {
            b.Image = Glyphs.Get(g, 16, dpi, SystemColors.ControlText);
            b.ImageAlign = ContentAlignment.MiddleLeft;
            b.TextImageRelation = TextImageRelation.ImageBeforeText;
        }

        foreach (var (m, g) in new (ToolStripMenuItem, Glyph)[]
                 {
                     (_duplicate, Glyph.Add), (_miRename, Glyph.Rename), (_miRemove, Glyph.Delete), (_export, Glyph.Save),
                     (_import, Glyph.FolderOpen), (_removedCopies, Glyph.Undo), (_autoSwitch, Glyph.Settings), (_useFromClaude, Glyph.Code),
                 })
            m.Image = Glyphs.Get(g, 16, dpi, SystemColors.ControlText);

        var old = _boldFont;
        _boldFont = new Font(Font, FontStyle.Bold);
        _save.Font = _boldFont; // the primary action (also the AcceptButton)
        _start.Font = _boldFont; // the window's other main action
        _homeHeading.Font = _boldFont;
        old?.Dispose();
        var oldHead = _headFont;
        _headFont = new Font(Font.FontFamily, Font.SizeInPoints + 4, FontStyle.Bold, GraphicsUnit.Point);
        _headName.Font = _headFont;
        oldHead?.Dispose();

        var line = TextRenderer.MeasureText("Ag", _boldFont).Height;
        _list.ItemHeight = Math.Min(255, 2 * line + LogicalToDeviceUnits(12));
        _list.Invalidate();
        SizeFolderList();
    }

    // Three rows high, and never shorter than its three buttons.
    private void SizeFolderList()
    {
        var border = _folders.Height - _folders.ClientSize.Height;
        var buttons = _addFolder.GetPreferredSize(Size.Empty).Height + _addFolder.Margin.Vertical
                      + _removeFolder.GetPreferredSize(Size.Empty).Height + _removeFolder.Margin.Vertical
                      + _shortcut.GetPreferredSize(Size.Empty).Height;
        _folders.Height = Math.Max(3 * _folders.ItemHeight + border, buttons);
    }

    // High Contrast switched on or off while the window is open: new icon, re-inked glyphs and status colours.
    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed || SystemInformation.HighContrast == _highContrast) return;
                _highContrast = SystemInformation.HighContrast;
                var oldIcon = _icon;
                try { Icon = _icon = AppIcons.Load(AppIconState.Normal, _highContrast); }
                catch (Exception) { _icon = oldIcon; oldIcon = null; }
                oldIcon?.Dispose();
                ApplyDpiResources();
                if (_currentIsHome && _currentInfo != null) ShowHome(_currentInfo);
                ShowCheckRecord();
                OnEdited();
                _checkList.Invalidate();
                _list.Invalidate();
            });
        }
        catch (InvalidOperationException) { /* handle went away meanwhile */ }
    }

    // ---------- profile list ----------

    /// <summary>Reloads the profile list, selecting <paramref name="select"/> (or the current/first profile).</summary>
    public void Reload(string? select)
    {
        IReadOnlyList<ProfileInfo> profiles;
        try { profiles = _pm.List(); }
        catch (Exception e) { ShowError(e.Message); return; }

        RefreshRunning();
        select ??= _current;
        _switching = true;
        try
        {
            _list.Items.Clear();
            foreach (var p in profiles) _list.Items.Add(new ListItem(p));
            var idx = profiles.ToList().FindIndex(p => p.Name == select);
            _list.SelectedIndex = idx >= 0 ? idx : (profiles.Count > 0 ? 0 : -1);
        }
        finally { _switching = false; }
        LoadProfile((_list.SelectedItem as ListItem)?.Info);
    }

    private void OnListSelection()
    {
        if (_switching) return;
        var target = (_list.SelectedItem as ListItem)?.Info;
        if (target?.Name == _current) return;
        if (_undoName == null) ClearResult(); // a save made by ConfirmLeave reports below; Undo stays offered
        if (!ConfirmLeave())
        {
            SelectInList(_current);
            return;
        }
        // Saving may have reloaded the list; re-select the target by name.
        SelectInList(target?.Name);
        LoadProfile((_list.SelectedItem as ListItem)?.Info);
    }

    private void SelectInList(string? name)
    {
        _switching = true;
        try
        {
            for (var i = 0; i < _list.Items.Count; i++)
                if (((ListItem)_list.Items[i]).Info.Name == name) { _list.SelectedIndex = i; return; }
        }
        finally { _switching = false; }
    }

    private sealed record ListItem(ProfileInfo Info)
    {
        // Settable so the default marker can be refreshed without reloading the list (see RefreshDefaultMarker).
        public ProfileInfo Info { get; set; } = Info;

        // The accessible name of the row (the visible row is owner-drawn).
        public override string ToString() =>
            Info.Name + (Info.IsDefault ? ", default" : "") + (Info.IsHome ? ", home" : "") + " — " + TrayText.Describe(Info);
    }

    private static Glyph ProviderGlyph(string provider) => provider switch
    {
        Providers.Vertex => Glyph.Cloud,
        Providers.ApiKey or Providers.Token => Glyph.Key,
        _ => Glyph.Person,
    };

    private const TextFormatFlags RowMeasure = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
    private const TextFormatFlags RowText =
        TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

    // The profile's last check, if it was made for the provider it uses now.
    private static CheckRecord? RecordFor(string name, string provider) =>
        LastChecks.TryGetValue(name, out var r) && r.Provider == provider ? r : null;

    private static string When(DateTime at) => at.Date == DateTime.Today ? at.ToString("HH:mm") : at.ToString("d MMM HH:mm");

    // Two lines per profile: bold name + ★ Default / ⌂ Home badges; provider glyph + details, last check, "● 1 running".
    private void DrawProfile(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= _list.Items.Count) return;
        var info = ((ListItem)_list.Items[e.Index]).Info;
        var g = e.Graphics;
        var selected = (e.State & DrawItemState.Selected) != 0;
        var fore = selected ? SystemColors.HighlightText : SystemColors.WindowText;
        var muted = selected ? SystemColors.HighlightText : SystemColors.GrayText;
        using (var b = new SolidBrush(selected ? SystemColors.Highlight : SystemColors.Window)) g.FillRectangle(b, e.Bounds);

        var dpi = _list.DeviceDpi;
        int D(int v) => _list.LogicalToDeviceUnits(v);
        var bold = _boldFont ?? _list.Font;
        var r = Rectangle.FromLTRB(e.Bounds.Left + D(6), e.Bounds.Top + D(5), e.Bounds.Right - D(6), e.Bounds.Bottom - D(5));
        var half = r.Height / 2;
        var line1 = new Rectangle(r.Left, r.Top, r.Width, half);
        var line2 = new Rectangle(r.Left, r.Top + half, r.Width, r.Height - half);
        var gap = D(4);

        // Draws glyph + text right-aligned ending at x; returns the new right edge.
        int Badge(int x, Rectangle line, Glyph glyph, Color ink, string text, Color textColor)
        {
            var tw = text.Length == 0 ? 0 : TextRenderer.MeasureText(g, text, _list.Font, Size.Empty, RowMeasure).Width + 1;
            var img = Glyphs.Get(glyph, 12, dpi, ink);
            var left = x - tw - (tw > 0 ? gap : 0) - img.Width;
            g.DrawImage(img, new Rectangle(left, line.Top + (line.Height - img.Height) / 2, img.Width, img.Height));
            if (tw > 0)
                TextRenderer.DrawText(g, text, _list.Font, new Rectangle(left + img.Width + gap, line.Top, tw, line.Height), textColor, RowText);
            return left - D(10);
        }

        // Line 1: badges from the right, then the name in what is left.
        var right1 = line1.Right;
        if (info.IsHome) right1 = Badge(right1, line1, Glyph.Home, fore, "Home", fore);
        if (info.IsDefault) right1 = Badge(right1, line1, Glyph.Star, selected ? fore : StatusColors.Accent, "Default", fore);
        TextRenderer.DrawText(g, info.Name, bold, new Rectangle(line1.Left, line1.Top, Math.Max(0, right1 - line1.Left), line1.Height), fore, RowText);

        // Line 2 from the right: running count, last check; then provider glyph + details.
        var right2 = line2.Right;
        if (_running.TryGetValue(info.Name, out var n) && n > 0)
        {
            var text = $"● {n} running";
            var tw = TextRenderer.MeasureText(g, text, _list.Font, Size.Empty, RowMeasure).Width + 1;
            TextRenderer.DrawText(g, text, _list.Font, new Rectangle(right2 - tw, line2.Top, tw, line2.Height),
                selected ? fore : StatusColors.Ok, RowText);
            right2 -= tw + D(10);
        }
        if (!info.IsHome && RecordFor(info.Name, info.Provider) is { } rec)
        {
            var (glyph, color) = rec.Status is { } s ? CheckListView.Look(s) : (Glyph.Info, StatusColors.Muted);
            right2 = Badge(right2, line2, glyph, selected ? fore : color,
                rec.Status == CheckStatus.Ok ? When(rec.At) : "", muted);
        }
        // Usage, right-aligned, so the list shows which account has room without clicking each one.
        if (!TrayText.IsSignedOut(info) && TrayText.UsageNotTrackedFor(info) == null
            && _usageView?.Readings.GetValueOrDefault(info.Name) is { } reading)
        {
            var parts = TrayText.UsageSuffixParts(reading, WarnFrom()).Where(x => x.Text != " · ").ToList();
            if (parts.Count > 0)
            {
                var text = string.Join(" · ", parts.Select(x => x.Text));
                var level = parts.Max(x => x.Level);
                var ink = selected ? fore : level switch
                {
                    UsageLevel.High => StatusColors.Fail,
                    UsageLevel.Warn => StatusColors.Warn,
                    _ => SystemColors.GrayText,
                };
                var tw = TextRenderer.MeasureText(g, text, _list.Font, Size.Empty, RowMeasure).Width + 1;
                TextRenderer.DrawText(g, text, _list.Font, new Rectangle(right2 - tw, line2.Top, tw, line2.Height), ink, RowText);
                right2 -= tw + D(10);
            }
        }
        var icon = Glyphs.Get(ProviderGlyph(info.Provider), 12, dpi, muted);
        g.DrawImage(icon, new Rectangle(line2.Left, line2.Top + (line2.Height - icon.Height) / 2, icon.Width, icon.Height));
        var tx = line2.Left + icon.Width + gap;
        TextRenderer.DrawText(g, TrayText.ShortDescribe(info), _list.Font, new Rectangle(tx, line2.Top, Math.Max(0, right2 - tx), line2.Height), muted, RowText);

        if ((e.State & DrawItemState.Focus) != 0) e.DrawFocusRectangle();
    }

    // Re-reads, off the UI thread, which profiles have clauderoo-started sessions running (timer, reloads). The sessions
    // file is read under a machine-wide lock that can take seconds; when it can't tell, the last shown counts stay.
    private void RefreshRunning()
    {
        if (_runningBusy || IsDisposed || !IsHandleCreated) return;
        _runningBusy = true;
        var sessions = _pm.Sessions;
        Task.Run(() =>
        {
            IReadOnlyList<RunningSession>? now;
            try { now = sessions.TryRunning(); }
            catch (Exception) { now = null; }
            try
            {
                BeginInvoke(() =>
                {
                    _runningBusy = false;
                    if (now != null && !IsDisposed) ApplyRunning(now);
                });
            }
            catch (InvalidOperationException) { _runningBusy = false; /* window closed meanwhile */ }
        });
    }

    private void ApplyRunning(IReadOnlyList<RunningSession> sessions)
    {
        var now = sessions.GroupBy(s => s.Profile).ToDictionary(grp => grp.Key, grp => grp.Count(), StringComparer.Ordinal);
        if (now.Count == _running.Count && now.All(kv => _running.TryGetValue(kv.Key, out var v) && v == kv.Value)) return;
        _running = now;
        _list.Invalidate();
        UpdateHeader();
        UpdateRestartNote();
    }

    // Shown after a successful Save of a profile that has sessions running.
    private void UpdateRestartNote() =>
        _restartNote.Visible = _showRestart && _current != null && _running.TryGetValue(_current, out var n) && n > 0;

    // ---------- editor ----------

    private void LoadProfile(ProfileInfo? info)
    {
        _loading = true;
        try
        {
            if (info?.Name != _current) _showRestart = false;
            _currentInfo = info;
            _current = info?.Name;
            _currentIsHome = info?.IsHome ?? false;
            _currentIsDefault = info?.IsDefault ?? false;
            _project.Text = _region.Text = _sonnet.Text = _opus.Text = _haiku.Text = _apiKey.Text = _token.Text = "";
            _apiKey.PlaceholderText = "Paste the key (sk-ant-…)";
            _token.PlaceholderText = TokenCue;
            _env.Rows.Clear();
            _hasSavedKey = _hasSavedToken = false;
            LoadFolders(info?.Name);
            LoadStartDir(info?.Name);

            if (info == null)
            {
                ChooseProvider(Providers.Login);
                _account.Text = "";
                _modelsOpen = false;
            }
            else
            {
                // The header already says "not signed in": here, what to do about it.
                _account.Text = info.Email ?? "Start a session to sign in.";
                if (info.IsHome) ShowHome(info);
                else
                {
                    var entry = _pm.Get(info.Name);
                    var v = entry.Vertex;
                    _modelsOpen = v is { } m && !string.IsNullOrWhiteSpace((m.SonnetModel ?? "") + m.OpusModel + m.HaikuModel);
                    if (v != null)
                    {
                        _project.Text = v.Project;
                        _region.Text = v.Region;
                        _sonnet.Text = v.SonnetModel ?? "";
                        _opus.Text = v.OpusModel ?? "";
                        _haiku.Text = v.HaikuModel ?? "";
                    }
                    // Kept across provider switches, so a key or token saved earlier is reused when its provider is
                    // picked again. The secret itself is never read here: only whether there is one.
                    _hasSavedKey = _pm.HasApiKey(info.Name);
                    _hasSavedToken = _pm.HasToken(info.Name);
                    ShowSavedCues();
                    foreach (var kv in _pm.GetEnv(info.Name).OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
                        _env.Rows.Add(kv.Key, kv.Value);
                }
                ChooseProvider(info.IsHome ? Providers.Login : info.Provider);
            }

            _start.Enabled = info != null;
            _shortcut.Enabled = info != null;
            UpdateHeader();
            UpdateRestartNote();
            ShowUsage();
            UpdateProviderPanels();
        }
        catch (Exception e)
        {
            ShowError(e.Message);
        }
        finally
        {
            _loading = false;
        }
        _loadedState = State();
        ShowCheckRecord();
        OnEdited();
    }

    private void ShowHome(ProfileInfo info)
    {
        var where = string.Equals(info.Dir.TrimEnd('\\'), _pm.Paths.DefaultHomeDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
            ? "~/.claude"
            : info.Dir;
        _homeHeading.Show(Glyph.Home, SystemColors.ControlText, $"{info.Name} is your home profile");
        _homeText.Text = $"This is your own Claude setup ({where}). clauderoo shares its settings, plugins, skills, hooks, " +
                         "agents, commands and MCP servers with your other profiles; it always uses your Claude login.";
        _homeAccount.Show(Glyph.Person, info.Email != null ? SystemColors.ControlText : SystemColors.GrayText,
            info.Email != null ? $"Signed in as {info.Email}" : "Not signed in — start a session to sign in.");
    }

    // ---------- usage ----------

    /// <summary>
    /// The Usage group for the profile shown: a bar per window with its value and reset time, the plan and "as of",
    /// and a status line when the last check didn't work. Other providers: why usage isn't tracked. Follows the
    /// saved provider, not an unsaved radio choice.
    /// </summary>
    private void ShowUsage()
    {
        if (IsDisposed) return;
        var info = _currentInfo;
        _usageGroup.Visible = info != null;
        if (info == null) return;

        _usageGroup.SuspendLayout();
        try
        {
            var old = _usageRows.Controls.Cast<Control>().ToList();
            _usageRows.Controls.Clear();
            foreach (var c in old) c.Dispose();
            _usageRows.RowStyles.Clear();
            _usageRows.RowCount = 0;

            // Vertex, API-key and token profiles: never polled, never peeked; the window just says why.
            var notTracked = TrayText.UsageNotTrackedFor(info);
            var last = _usageView?.Results.GetValueOrDefault(info.Name);
            var expired = last is UsageResult.Expired;
            _usageRefresh.Visible = notTracked == null && _usageView != null && info.Email != null && !expired;
            _usageRenew.Visible = notTracked == null && info.Email != null && expired;
            // Vertex, API key and token: nothing to show, so nothing takes room. Signed out: the header says so.
            if (notTracked != null || info.Email == null)
            {
                _usageGroup.Visible = false;
                _usageRows.Visible = false;
                _usageInfo.Text = "";
                _usageStatus.Show(null, StatusColors.Muted, "");
                return;
            }

            var now = DateTimeOffset.Now;
            var reading = _usageView?.Readings.GetValueOrDefault(info.Name);
            DateTimeOffset? checkedAt = _usageView?.CheckedAt.TryGetValue(info.Name, out var checkedTime) == true ? checkedTime : null;
            _usageRows.Visible = reading is { Windows.Count: > 0 };
            if (reading != null)
                foreach (var w in reading.Windows) AddUsageRow(w, now);

            _usageInfo.Text = TrayText.UsageInfo(reading, checkedAt, signedIn: true, now);
            if (TrayText.UsageStatus(last) is { } why)
                _usageStatus.Show(Glyph.Warning, StatusColors.Warn, why);
            else
                _usageStatus.Show(null, StatusColors.Muted, "");
        }
        finally
        {
            _usageGroup.ResumeLayout(true);
            EnsureFits();
        }
    }

    private void AddUsageRow(UsageWindow w, DateTimeOffset now)
    {
        var row = _usageRows.RowCount++;
        _usageRows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var name = TrayText.UsageWindowName(w.Name);
        var value = TrayText.UsageValue(w, now);
        _usageRows.Controls.Add(new Label
        {
            Text = name, AutoSize = true, Anchor = AnchorStyles.Left, UseMnemonic = false,
            Margin = new Padding(0, LogicalToDeviceUnits(3), LogicalToDeviceUnits(12), LogicalToDeviceUnits(3)),
        }, 0, row);
        _usageRows.Controls.Add(new UsageBar
        {
            Percent = w.Percent, WarnFrom = WarnFrom(), Anchor = AnchorStyles.Left | AnchorStyles.Right,
            MinimumSize = new Size(LogicalToDeviceUnits(120), LogicalToDeviceUnits(10)),
            Size = new Size(LogicalToDeviceUnits(120), LogicalToDeviceUnits(10)),
            Margin = new Padding(0, LogicalToDeviceUnits(3), 0, LogicalToDeviceUnits(3)),
            AccessibleName = $"{name} usage: {value}",
        }, 1, row);
        _usageRows.Controls.Add(new Label
        {
            Text = value, AutoSize = true, Anchor = AnchorStyles.Left, UseMnemonic = false,
            Margin = new Padding(LogicalToDeviceUnits(12), LogicalToDeviceUnits(3), 0, LogicalToDeviceUnits(3)),
        }, 2, row);
    }

    // The fetch runs off the UI thread; the new readings arrive through the UsageView's Changed event.
    private async Task RefreshUsageAsync()
    {
        if (_usageView == null) return;
        _usageRefresh.Enabled = false;
        try { await _usageView.Refresh(); }
        catch (Exception) { /* a failed check shows as the status line */ }
        finally
        {
            if (!IsDisposed) _usageRefresh.Enabled = true;
        }
    }

    // Where the bars turn amber: the same rule as the tray menu.
    private int WarnFrom()
    {
        try { return TrayText.WarnThreshold(_pm.Config.AutoSwitch); }
        catch (ClauderooException) { return TrayText.DefaultWarn; }
    }

    /// <summary>A flat bar coloured like the tray menu (<see cref="TrayText.UsageLevelOf"/>): amber from WarnFrom, red from 90 %.</summary>
    private sealed class UsageBar : Control
    {
        private double _percent;

        public UsageBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                     | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            AccessibleRole = AccessibleRole.ProgressBar;
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int WarnFrom { get; set; } = TrayText.DefaultWarn;

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public double Percent
        {
            get => _percent;
            set { _percent = Math.Clamp(value, 0, 100); Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var back = new SolidBrush(SystemColors.Window)) e.Graphics.FillRectangle(back, r);
            var ink = TrayText.UsageLevelOf(_percent, WarnFrom) switch
            {
                UsageLevel.High => StatusColors.Fail,
                UsageLevel.Warn => StatusColors.Warn,
                _ => StatusColors.Ok,
            };
            var fill = (int)Math.Round(r.Width * _percent / 100.0);
            if (fill > 0)
                using (var b = new SolidBrush(ink)) e.Graphics.FillRectangle(b, new Rectangle(r.X, r.Y, fill, r.Height));
            using var border = new Pen(SystemColors.ControlDark);
            e.Graphics.DrawRectangle(border, r);
        }
    }

    private string SelectedProvider =>
        _provider.SelectedIndex is >= 0 and var i && i < ProviderOrder.Length ? ProviderOrder[i] : Providers.Login;

    private void ChooseProvider(string provider)
    {
        var i = Array.IndexOf(ProviderOrder, provider);
        _provider.SelectedIndex = i < 0 ? 0 : i;
    }

    /// <summary>
    /// The header for the profile shown: its name, then provider · account (and default, home, sessions running).
    /// Follows the saved settings, not unsaved edits.
    /// </summary>
    private void UpdateHeader()
    {
        var info = _currentInfo;
        if (info == null)
        {
            _headName.Text = "No profile selected";
            _headDetail.Show(null, SystemColors.GrayText, "");
            return;
        }
        _headName.Text = info.Name;
        var parts = new List<string> { TrayText.ProviderName(info.IsHome ? Providers.Login : info.Provider) };
        if (TrayText.Account(info) is { } a) parts.Add(a);
        if (info.IsDefault) parts.Add("default");
        if (info.IsHome) parts.Add("home");
        if (_running.TryGetValue(info.Name, out var n) && n > 0) parts.Add($"● {n} running"); // as in the list
        _headDetail.Show(ProviderGlyph(info.IsHome ? Providers.Login : info.Provider), SystemColors.GrayText, string.Join(" · ", parts));
    }

    // The tabs a profile has: home has no provider fields or environment of its own here, but still has folders.
    private void UpdateTabs(bool editable)
    {
        var want = _current == null ? new[] { _tabAccount }
            : editable ? new[] { _tabAccount, _tabFolders, _tabEnv, _tabSharing }
            : new[] { _tabAccount, _tabFolders, _tabSharing };
        if (_tabs.TabPages.Cast<TabPage>().SequenceEqual(want)) return;
        var selected = _tabs.SelectedTab;
        _tabs.TabPages.Clear();
        _tabs.TabPages.AddRange(want);
        if (selected != null && want.Contains(selected)) _tabs.SelectedTab = selected;
    }

    private void UpdateTabCaptions()
    {
        static string With(string name, int n) => n > 0 ? $"{name} ({n})" : name;
        _tabFolders.Text = With("Folders", _folders.Items.Count);
        _tabEnv.Text = With("Environment", EnvRows().Count());
    }

    // Shows what fits the selected profile: the home explanation, or the provider fields, checks and env vars.
    private void UpdateProviderPanels()
    {
        SuspendLayout();
        var editable = _current != null && !_currentIsHome;
        var p = SelectedProvider;
        _homePanel.Visible = _current != null && _currentIsHome;
        _providerRow.Visible = editable;
        _vertexPanel.Visible = _vertexHelp.Visible = _modelsToggle.Visible = editable && p == Providers.Vertex;
        _modelsPanel.Visible = editable && p == Providers.Vertex && _modelsOpen;
        _modelsToggle.Text = (_modelsOpen ? "▾ " : "▸ ") + "Models (optional)";
        UpdateTabs(editable);
        _sharingText.Text = _currentIsHome ? WhatsSharedText
            : "Choose what this profile shares with your home profile (settings, plugins, skills, hooks, MCP servers and " +
              "more), keeps its own copy of, or leaves out. Changes are saved right away.";
        _apiKeyPanel.Visible = editable && p == Providers.ApiKey;
        _tokenPanel.Visible = _tokenHelp.Visible = editable && p == Providers.Token;
        _loginPanel.Visible = editable && p == Providers.Login;
        // Folder mappings work for every profile, the home profile too.
        _foldersLabel.Visible = _foldersHint.Visible = _foldersRow.Visible = _current != null;
        _startDirLabel.Visible = _startDirRow.Visible = _current != null;
        _fieldError.Visible = _checkRow.Visible = _checkStatus.Visible = editable;
        _sharing.Visible = editable;
        _signIn.Visible = p == Providers.Vertex;
        _liveCheck.Visible = LiveCheckShown;
        UpdateLiveNote();
        UpdateForgetLink();
        _envLabel.Visible = _envHint.Visible = _env.Visible = _envButtons.Visible = _envError.Visible = editable;
        _save.Visible = _revert.Visible = editable;
        _env.AllowUserToAddRows = editable;
        UpdateTabCaptions();
        if (!_loading) ShowCheckRecord(); // a running check keeps running; its result is filed under its profile
        ResumeLayout(true);
        EnsureFits();
    }

    // Everything the user can edit, as one comparable string (dirty tracking).
    private string State()
    {
        var parts = new List<string>
        {
            SelectedProvider, _project.Text, _region.Text, _sonnet.Text, _opus.Text, _haiku.Text, _apiKey.Text, _token.Text,
        };
        foreach (var (name, value) in EnvRows()) parts.Add(name + "=" + value);
        return string.Join("\u0001", parts);
    }

    private bool IsDirty => _current != null && !_currentIsHome && State() != _loadedState;

    // After any edit: validation messages, the Save and Check buttons, the "Unsaved changes" marks.
    private void OnEdited()
    {
        if (_loading) return;
        var dirty = IsDirty;
        var fieldsOk = ValidateFields();
        var envOk = ValidateEnv();
        Text = BaseTitle + (dirty ? " •" : "");
        _unsaved.Visible = dirty;
        _revert.Enabled = dirty;
        UpdateTabCaptions();
        _save.Enabled = dirty && fieldsOk && envOk;
        _check.Text = dirty ? SaveAndCheckText : CheckText;
        UpdateActionStates();
    }

    // Required provider fields; shows what is missing under them.
    private bool ValidateFields()
    {
        string? missing = null;
        if (_current != null && !_currentIsHome)
        {
            if (SelectedProvider == Providers.Vertex)
            {
                var noProject = string.IsNullOrWhiteSpace(_project.Text);
                var noRegion = string.IsNullOrWhiteSpace(_region.Text);
                if (noProject || noRegion)
                    missing = noProject && noRegion ? "Enter a project and a region to save."
                        : noProject ? "Enter a project to save." : "Enter a region to save.";
            }
            else if (SelectedProvider == Providers.ApiKey && string.IsNullOrWhiteSpace(_apiKey.Text) && !_hasSavedKey)
                missing = "Paste the API key to save.";
            else if (SelectedProvider == Providers.Token)
            {
                var token = _token.Text.Trim();
                if (token.Length == 0 && !_hasSavedToken) missing = "Paste the token to save.";
                // Never echoes what was typed.
                else if (token.Length > 0 && !token.StartsWith("sk-ant-oat", StringComparison.Ordinal))
                    missing = "That doesn't look like a Claude token: it starts with sk-ant-oat.";
            }
        }
        if (missing == null) _fieldError.Show(null, StatusColors.Muted, "");
        else _fieldError.Show(Glyph.Info, StatusColors.Muted, missing);
        return missing == null;
    }

    // Env rows: names follow the rules, aren't provider-managed, aren't listed twice. Marks bad rows with an error icon.
    private bool ValidateEnv()
    {
        string? first = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (DataGridViewRow r in _env.Rows)
        {
            if (r.IsNewRow) continue;
            var name = (r.Cells[0].Value as string ?? "").Trim();
            var value = r.Cells[1].Value as string ?? "";
            string? error = null;
            if (name.Length == 0)
            {
                if (value.Length > 0) error = "Give this variable a name.";
            }
            else if (ProviderOverlay.ReservedEnv.Contains(name))
                error = $"{name} is set by the provider above and can't be set here.";
            else
            {
                try { ProviderOverlay.ValidateEnvName(name); }
                catch (ClauderooException) { error = $"'{name}' isn't a valid name: use letters, digits and _, not starting with a digit."; }
                if (error == null && !seen.Add(name)) error = $"{name} is listed twice.";
            }
            r.Cells[0].ErrorText = error ?? "";
            first ??= error;
        }
        if (first == null) _envError.Show(null, StatusColors.Muted, "");
        else _envError.Show(Glyph.Error, StatusColors.Fail, first);
        return first == null;
    }

    private List<(string Name, string Value)> EnvRows()
    {
        var rows = new List<(string, string)>();
        foreach (DataGridViewRow r in _env.Rows)
        {
            if (r.IsNewRow) continue;
            var name = (r.Cells[0].Value as string ?? "").Trim();
            var value = r.Cells[1].Value as string ?? "";
            if (name.Length == 0 && value.Length == 0) continue;
            rows.Add((name, value));
        }
        return rows;
    }

    private void DeleteEnvRows()
    {
        var rows = _env.SelectedCells.Cast<DataGridViewCell>().Select(c => c.OwningRow)
            .Where(r => r is { IsNewRow: false }).Distinct().ToList();
        if (rows.Count == 0 && _env.CurrentRow is { IsNewRow: false } cur) rows.Add(cur);
        foreach (var r in rows) _env.Rows.Remove(r!);
    }

    // ---------- save ----------

    /// <summary>Saves the editor; false (after showing why) when nothing was saved.</summary>
    private bool Save()
    {
        if (_current == null || _currentIsHome) return true;
        _env.EndEdit();
        ClearResult();
        var name = _current;
        var provider = SelectedProvider;

        // Validate everything before the first write, so a failure changes nothing. The messages are inline already.
        if (!ValidateFields() || !ValidateEnv())
        {
            SetResult("Not saved: fix the fields marked above first.", StatusColors.Fail);
            return false;
        }
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (n, v) in EnvRows()) env[n] = v;
        // Switching provider keeps a saved key or token (Forget deletes one), so there is nothing to confirm.

        var notices = new List<string>();
        var problems = new List<string>();
        var providerSaved = false;
        try
        {
            var vertex = provider == Providers.Vertex
                ? new VertexSettings
                {
                    Project = _project.Text, Region = _region.Text,
                    SonnetModel = _sonnet.Text, OpusModel = _opus.Text, HaikuModel = _haiku.Text,
                }
                : null;
            var apiKey = provider == Providers.ApiKey && !string.IsNullOrWhiteSpace(_apiKey.Text) ? _apiKey.Text.Trim() : null;
            // An empty token box keeps the saved token (Core keeps it when none is given).
            var token = provider == Providers.Token && !string.IsNullOrWhiteSpace(_token.Text) ? _token.Text.Trim() : null;
            Write(() =>
            {
                Collect(_pm.SetProvider(name, provider, vertex, apiKey, token), notices, problems);
                providerSaved = true;
                Collect(_pm.ReplaceEnv(name, env), notices, problems);
            });
        }
        catch (Exception e) // file/sync errors too, not only ClauderooException: never let them reach the tray
        {
            if (!providerSaved)
            {
                ShowError(e.Message);
                return false;
            }
            // The provider is stored but the env vars aren't: show the saved state, keep the unsaved rows to retry.
            var unsaved = EnvRows();
            Reload(name);
            _env.Rows.Clear();
            foreach (var (n, v) in unsaved) _env.Rows.Add(n, v);
            var message = $"Provider saved, but environment variables failed: {e.Message}";
            ShowReport([message, .. notices.Distinct()], problems, failed: true);
            ShowError(message);
            return false;
        }

        Reload(name);
        ShowReport([problems.Count > 0 ? "Saved, with problems:" : "Saved.", .. notices.Distinct()], problems);
        _showRestart = true;
        UpdateRestartNote();
        return true;
    }

    private static void Collect(SyncReport r, List<string> notices, List<string> problems)
    {
        notices.AddRange(r.Notices);
        problems.AddRange(r.Problems);
    }

    /// <summary>Asks to save unsaved changes; false when the user cancelled (or the save failed).</summary>
    private bool ConfirmLeave()
    {
        if (!IsDirty) return true;
        var answer = MessageBox.Show(this, $"Save changes to {_current}?", "clauderoo",
            MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        return answer switch
        {
            DialogResult.Yes => Save(),
            DialogResult.No => true,
            _ => false,
        };
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.S:
                if (_save.Visible && _save.Enabled) Save();
                return true;
            case Keys.Control | Keys.N:
                Guard(NewProfile);
                return true;
            case Keys.F2 when _list.Focused: // elsewhere (e.g. the env grid) F2 keeps its own meaning
                if (_rename.Enabled) Guard(RenameProfile);
                return true;
            case Keys.Control | Keys.Enter:
                if (_start.Enabled) Guard(StartSession);
                return true;
            case Keys.Delete when _list.Focused:
                if (_remove.Enabled) Guard(RemoveProfile);
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && !ConfirmLeave()) e.Cancel = true;
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _runningTimer.Stop();
        AbortCheck();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            if (_usageView != null) _usageView.Changed -= ShowUsage;
            AbortCheck(); // the tray may dispose the window without closing it
            _runningTimer.Dispose();
            _tips.Dispose();
        }
        base.Dispose(disposing);
        if (disposing)
        {
            // After base: the form still uses its icon and fonts while it is torn down.
            _icon?.Dispose();
            _boldFont?.Dispose();
        }
    }

    // Stops a running setup check without touching controls (the window is going away).
    private void AbortCheck()
    {
        _checkSeq++;
        _checkCts?.CancelAsync(); // callbacks run off the UI thread
        _checkCts = null;
        _checkProgress?.Cancel();
    }

    // ---------- saved key / token ----------

    // The key and token boxes say when a saved one will be used (also one kept from before a provider switch).
    private void ShowSavedCues()
    {
        _apiKey.PlaceholderText = _hasSavedKey ? KeySavedCue : "Paste the key (sk-ant-…)";
        _token.PlaceholderText = _hasSavedToken ? TokenSavedCue : TokenCue;
    }

    // "Forget the saved key/token": under the selected provider's box when one is saved.
    private void UpdateForgetLink()
    {
        _forget.Text = SelectedProvider == Providers.Token ? "Forget the saved token" : "Forget the saved key";
        _forget.Visible = ForgetShown;
    }

    // Deletes the saved key or token right away (not part of Save), after asking.
    private void ForgetSecret()
    {
        if (_current == null || _currentIsHome) return;
        var name = _current;
        var kind = SelectedProvider;
        if (kind is not (Providers.ApiKey or Providers.Token)) return;
        var word = kind == Providers.Token ? "Claude token" : "API key";
        var inUse = _currentInfo?.Provider == kind;
        var question = $"Delete the saved {word} for {name}?" + Environment.NewLine + Environment.NewLine +
                       (inUse ? $"{name} uses it now: its sessions can't sign in until you paste a new one."
                              : "You'll need to paste it again to use it.");
        if (MessageBox.Show(this, question, "clauderoo", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;
        ClearResult();
        Write(() => _pm.ForgetSecret(name, kind));
        if (kind == Providers.Token) _hasSavedToken = false; else _hasSavedKey = false;
        ShowSavedCues();
        UpdateForgetLink();
        OnEdited(); // an API-key profile now needs a key to save
        SetResult($"Deleted the saved {word} for {name}.", SystemColors.ControlText);
    }

    // The note under Live check: what it does with the secret, and what it costs.
    private void UpdateLiveNote()
    {
        _liveNote.Text = SelectedProvider == Providers.Token
            ? "Live check sends one tiny prompt with the token, so it uses a little of its quota."
            : "Live check tries the key against the Anthropic API (it uses no quota).";
        _liveNote.Visible = LiveNoteShown;
    }

    // The window's own state, not Control.Visible (which reads false until the window is shown).
    private bool LiveCheckShown => _current != null && !_currentIsHome && SelectedProvider is Providers.ApiKey or Providers.Token;
    private bool LiveNoteShown => LiveCheckShown && _liveCheck.Checked;
    private bool ForgetShown => _current != null && !_currentIsHome &&
                                ((SelectedProvider == Providers.ApiKey && _hasSavedKey) || (SelectedProvider == Providers.Token && _hasSavedToken));

    // ---------- checks ----------

    private void RunCheck()
    {
        if (_current == null || _currentIsHome || _checkingFor != null) return;
        ClearResult();
        if (IsDirty) // Check tests what is saved: save first
        {
            if (!_save.Enabled)
            {
                _checkStatus.Show(Glyph.Info, StatusColors.Muted, "Fill in the fields marked above, then Check setup.");
                return;
            }
            if (!Save()) return;
        }
        var name = _current;
        var provider = SelectedProvider;
        if (provider == Providers.Vertex)
        {
            RunChecklist(name, provider, (ct, progress) => _pm.CheckSetupAsync(name, ct, progress));
            return;
        }
        if (_liveCheck.Checked && provider is Providers.ApiKey or Providers.Token)
        {
            RunChecklist(name, provider, (ct, progress) => LiveCheckAsync(name, provider, ct, progress));
            return;
        }

        var seq = _checkSeq;
        _checkingFor = name;
        ShowCheckRecord();
        UpdateActionStates();
        // Can take a moment: run off the UI thread, then marshal the result back with BeginInvoke.
        Task.Run(() =>
        {
            CheckResult result;
            try { result = _pm.Check(name); }
            catch (Exception e) { result = new CheckResult(false, e.Message); }
            try
            {
                BeginInvoke(() =>
                {
                    if (seq != _checkSeq) return; // cancelled (profile renamed/removed, window closing)
                    LastChecks[name] = new CheckRecord(DateTime.Now, provider,
                        !result.Ok ? CheckStatus.Fail : result.Warning != null ? CheckStatus.Warn : result.Verified ? CheckStatus.Ok : null,
                        SignInWords(result.Message), null);
                    CheckFinished(name);
                });
            }
            catch (InvalidOperationException) { /* window closed meanwhile */ }
        });
    }

    // Core's login check says "logged in"; the window says "signed in" everywhere.
    private static string SignInWords(string s) =>
        s.Replace("Not logged in", "Not signed in").Replace("Logged in", "Signed in").Replace("logged in", "signed in");

    private string? _liveExe;            // tests: the exe the live check runs (null: the installed clauderoo.exe)
    private LiveCheck.Runner? _liveRun;  // tests: how it runs (null: a hidden process)

    internal void UseLiveCheckRunnerForTest(string exe, LiveCheck.Runner run) => (_liveExe, _liveRun) = (exe, run);

    // The live check of an API key or token, through the hidden CLI (the tray never reads a secret itself). The CLI
    // reports at the end only, so the planned rows wait as Pending and the test itself as Running until then.
    private async Task<IReadOnlyList<CheckItem>> LiveCheckAsync(string name, string provider, CancellationToken ct,
        IProgress<CheckItem> progress)
    {
        var plan = ProfileManager.SecretCheckPlan(provider);
        foreach (var (key, label) in plan)
            progress.Report(new CheckItem(key == "live" ? CheckStatus.Running : CheckStatus.Pending, label, null) { Key = key });
        var (items, error) = await LiveCheck.RunAsync(name, ct, _liveExe, _liveRun).ConfigureAwait(false);
        if (items == null) throw new ClauderooException(error ?? "The check couldn't run.");
        foreach (var item in items) progress.Report(item);
        return items;
    }

    // A checklist check: Vertex's full setup (gcloud, sign-in, IAM, leftover vars, a tiny prompt per model), or the
    // live check of a key or token. Rows fill in as reported; the result is filed under the profile and provider.
    private void RunChecklist(string name, string provider,
        Func<CancellationToken, IProgress<CheckItem>, Task<IReadOnlyList<CheckItem>>> run)
    {
        var seq = _checkSeq;
        _checkingProvider = provider;
        var cts = _checkCts = new CancellationTokenSource();
        var ct = cts.Token;
        var live = _checkProgress = new CheckProgressModel();
        // Each row fills in as its check finishes; posted through the same queue as the final result, so in order.
        var progress = new UiProgress(this, item =>
        {
            if (seq != _checkSeq) return; // cancelled
            live.Apply(item);
            if (_current == name && _checkingFor == name) ShowCheckRecord();
        });
        _checkingFor = name;
        ShowCheckRecord();
        UpdateActionStates(); // Rename/Remove would move the folder `claude -p` runs in
        _checkTask = Task.Run(async () =>
        {
            IReadOnlyList<CheckItem>? items = null;
            string? error = null;
            try { items = await run(ct, progress).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception e) { error = e.Message; }
            try
            {
                BeginInvoke(() =>
                {
                    // The CTS is only touched on the UI thread, so cancelling and disposing never race.
                    if (_checkCts == cts) _checkCts = null;
                    cts.Dispose();
                    if (seq != _checkSeq) return; // cancelled: drop the result
                    if (_checkProgress == live) _checkProgress = null;
                    if (items != null) LastChecks[name] = Summarise(items, provider);
                    else if (error != null) LastChecks[name] = new CheckRecord(DateTime.Now, provider, CheckStatus.Fail, error, null);
                    CheckFinished(name);
                });
            }
            catch (InvalidOperationException) { cts.Dispose(); /* window closed meanwhile */ }
        });
    }

    // Runs each report on the UI thread through the window's own BeginInvoke queue (FIFO with the final result).
    private sealed class UiProgress(Control owner, Action<CheckItem> apply) : IProgress<CheckItem>
    {
        public void Report(CheckItem value)
        {
            try { owner.BeginInvoke(() => apply(value)); }
            catch (InvalidOperationException) { /* window closed meanwhile */ }
        }
    }

    // A check ended (its result, if any, is filed under the profile it was started for).
    private void CheckFinished(string name)
    {
        if (_checkingFor == name) _checkingFor = null;
        UpdateActionStates();
        _list.Invalidate();
        if (_current == name) ShowCheckRecord();
    }

    private static CheckRecord Summarise(IReadOnlyList<CheckItem> items, string provider)
    {
        var fails = items.Count(i => i.Status == CheckStatus.Fail);
        var warns = items.Count(i => i.Status == CheckStatus.Warn);
        var (status, message) =
            fails > 0 ? (CheckStatus.Fail, fails == 1 ? "1 problem found." : $"{fails} problems found.")
            : warns > 0 ? (CheckStatus.Warn, warns == 1 ? "Works, with 1 warning." : $"Works, with {warns} warnings.")
            : (CheckStatus.Ok, "Setup looks good.");
        return new CheckRecord(DateTime.Now, provider, status, message, items);
    }

    // The current profile's check: running, or the last result if it was made for the provider now selected.
    private void ShowCheckRecord()
    {
        if (_current == null || _currentIsHome)
        {
            _checkStatus.Show(null, StatusColors.Muted, "");
            ShowCheckList(null);
            return;
        }
        if (_checkingFor == _current)
        {
            if (SelectedProvider == _checkingProvider && _checkProgress is { Total: > 0 } live)
            {
                _checkStatus.Show(Glyph.Info, StatusColors.Muted, live.StatusText);
                ShowCheckList(live.Rows, live: true);
            }
            else
            {
                _checkStatus.Show(Glyph.Info, StatusColors.Muted,
                    SelectedProvider == Providers.Vertex ? "Checking… (tests a tiny prompt per model)" : "Checking…");
                ShowCheckList(null);
            }
            UpdateActionStates();
            return;
        }
        if (RecordFor(_current, SelectedProvider) is not { } rec)
        {
            _checkStatus.Show(null, StatusColors.Muted, "");
            ShowCheckList(null);
            UpdateActionStates();
            return;
        }
        var (glyph, color) = rec.Status is { } s ? CheckListView.Look(s) : (Glyph.Info, StatusColors.Muted);
        _checkStatus.Show(glyph, color, $"{rec.Message}  Last checked {When(rec.At)}.");
        ShowCheckList(rec.Items);
        UpdateActionStates();
    }

    private void ShowCheckList(IReadOnlyList<CheckItem>? items, bool live = false)
    {
        var show = items is { Count: > 0 } && _current != null && !_currentIsHome;
        // The check list needs the room: fold the optional model names away (one click brings them back), so the
        // Account tab doesn't get a scrollbar around the list's own.
        if (show && !_checkList.Visible && _modelsOpen)
        {
            _modelsOpen = false;
            _modelsPanel.Visible = false;
            _modelsToggle.Text = "▸ Models (optional)";
        }
        if (show) _checkList.SetItems(items!, live);
        if (_checkList.Visible == show) return;
        _checkList.Visible = show;
        EnsureFits();
    }

    private void CopyResults()
    {
        if (_current == null || RecordFor(_current, SelectedProvider) is not { } rec) return;
        var text = $"{_current}: {rec.Message} (checked {When(rec.At)})";
        if (rec.Items is { Count: > 0 } items)
            text += Environment.NewLine + string.Join(Environment.NewLine, items.Select(CheckItemFormatter.Format));
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) { /* clipboard busy */ }
    }

    /// <summary>
    /// Cancels a check running for <paramref name="name"/> and waits (at most ~3 s) for its task to end; on cancellation
    /// the claude runner kills its process tree before the task completes, so the profile folder is released.
    /// </summary>
    private void StopCheckAndWait(string name)
    {
        if (_checkingFor != name) return;
        var running = _checkCts != null ? _checkTask : null;
        _checkSeq++;
        _checkCts?.CancelAsync(); // callbacks run off the UI thread
        _checkCts = null;
        _checkProgress?.Cancel(); // rows still waiting read "Cancelled", never stuck on "Checking…"
        _checkingFor = null;
        UpdateActionStates();
        if (running == null) return;
        // The task never needs the UI thread to finish (ConfigureAwait(false); results are posted with BeginInvoke).
        try { running.Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException) { /* the task catches its own exceptions; nothing to report */ }
    }

    private void UpdateActionStates()
    {
        var checkingHere = _checkingFor != null && _checkingFor == _current;
        _rename.Enabled = _current != null && !checkingHere;
        _duplicate.Enabled = _current != null;
        _setDefault.Enabled = _current != null && !_currentIsDefault;
        _remove.Enabled = _current != null && !_currentIsHome && !_currentIsDefault && !checkingHere;
        _check.Enabled = _liveCheck.Enabled = _checkingFor == null;
        _copy.Enabled = _current != null && !checkingHere && RecordFor(_current, SelectedProvider) != null;
        // A disabled button shows no tooltip itself: put the reason on its panel too.
        var why = _current == null ? null
            : _currentIsHome ? "The home profile can't be removed."
            : _currentIsDefault ? "Choose another default first."
            : null;
        _tips.SetToolTip(_remove, why);
        _tips.SetToolTip(_leftButtons, why);
        _remove.AccessibleDescription = why;
    }

    // ---------- New / Rename / Remove / Undo / Start ----------

    private IEnumerable<string> ProfileNames() => _list.Items.Cast<ListItem>().Select(i => i.Info.Name);

    private void NewProfile()
    {
        if (!ConfirmLeave()) return;
        ClearResult();
        if (NewProfileDialog.Ask(ProfileNames(), Handle) is not { } made) return;
        var name = made.Name;
        var report = Write(() => _pm.Add(name));
        Reload(name);
        if (made.Provider == Providers.Login)
        {
            ShowResult(report, $"Profile '{name}' created. Start a session in it to sign in.");
            return;
        }
        // Another sign-in: open its settings on the new profile, to be filled in and saved.
        ChooseProvider(made.Provider);
        ShowResult(report, $"Profile '{name}' created. Enter its {TrayText.ProviderName(made.Provider)} details, then save.");
    }

    private const string ExportEnvWarning =
        "Environment variables are saved as plain text in the file. Check it before sharing it.";

    // Export every profile except home, or only the selected one: a small options dialog first, then the save dialog.
    private void ExportProfiles()
    {
        if (!ConfirmLeave()) return;
        ClearResult();
        bool includeEnv;
        var single = _current != null && !_currentIsHome ? _current : null;
        string? only = null;
        using (var options = new Form
        {
            Text = "Export profiles", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12),
        })
        {
            var all = new RadioButton { Text = "All profiles (except home)", AutoSize = true, Checked = true, Margin = new Padding(0, 0, 0, 2) };
            var one = new RadioButton { Text = $"Only {single}", AutoSize = true, Margin = new Padding(0, 0, 0, 8), UseMnemonic = false };
            var env = new CheckBox { Text = "Include environment variables", AutoSize = true, Margin = new Padding(0, 0, 0, 6) };
            var note = new WrapLabel { Text = ExportEnvWarning, Margin = new Padding(0, 0, 0, 10) };
            var ok = new Button { Text = "Continue", AutoSize = true, DialogResult = DialogResult.OK, MinimumSize = new Size(80, 0) };
            var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel, MinimumSize = new Size(80, 0) };
            var buttons = Flow(FlowDirection.RightToLeft);
            buttons.Dock = DockStyle.Fill;
            buttons.Controls.AddRange([cancel, ok]);
            var table = Table(1);
            var row = 0;
            if (single != null)
            {
                table.Controls.Add(all, 0, row++);
                table.Controls.Add(one, 0, row++);
            }
            table.Controls.Add(env, 0, row++);
            table.Controls.Add(note, 0, row++);
            table.Controls.Add(buttons, 0, row);
            table.MaximumSize = new Size(LogicalToDeviceUnits(380), 0);
            options.Controls.Add(table);
            options.AcceptButton = ok;
            options.CancelButton = cancel;
            options.Font = Font;
            if (options.ShowDialog(this) != DialogResult.OK) return;
            includeEnv = env.Checked;
            if (single != null && one.Checked) only = single;
        }

        using var dialog = new SaveFileDialog
        {
            Title = only == null ? "Export profiles" : $"Export {only}",
            FileName = only == null ? "clauderoo-profiles.json" : $"clauderoo-{only}.json", DefaultExt = "json",
            Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*", OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        // The save dialog has already confirmed any overwrite.
        // Gated too, so the export reads a config no tray write is halfway through.
        Write(() => _pm.ExportToFile(dialog.FileName, only == null ? null : [only], includeEnv, force: true));
        SetResult($"Exported to {dialog.FileName}." + (includeEnv ? " " + ExportEnvWarning : ""), SystemColors.ControlText);
    }

    private void ImportProfiles()
    {
        if (!ConfirmLeave()) return;
        ClearResult();
        using var dialog = new OpenFileDialog
        {
            Title = "Import profiles", Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*", CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var force = MessageBox.Show(this, "Update profiles that already exist? Choose No to skip them.", "clauderoo",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        var result = Write(() => _pm.ImportFile(dialog.FileName, force)); // changes the config: inside the write gate
        ShowImported(result);
    }

    // File › Import › From a link…: the dialog downloads and previews; its import runs inside the write gate like the file one.
    private void ImportFromLink()
    {
        if (!ConfirmLeave()) return;
        ClearResult();
        using var dialog = new ImportLinkDialog(
            (uri, header, ct) => ImportSource.FetchAsync(uri, header, ct: ct),
            (json, force) => _pm.PreviewImport(json, force),
            (json, force) => Write(() => _pm.Import(json, force)));
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Result is not { } result)
        {
            Reload(null); // a write that failed half-way may still have changed the config
            return;
        }
        ShowImported(result);
    }

    private void ShowImported(ImportResult result)
    {
        Reload(null);
        MessageBox.Show(this, TrayText.ImportSummary(result), "Import profiles", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void RenameProfile()
    {
        if (_current == null || !ConfirmLeave()) return;
        ClearResult();
        var oldName = _current;
        if (BlockIfRunning(oldName, "renamed")) return;
        var newName = InputDialog.Ask("Rename profile", $"New name for '{oldName}':", this, oldName,
            InputDialog.ProfileNameRule(ProfileNames(), oldName), InputDialog.ProfileNameHint, lowercase: true);
        if (string.IsNullOrEmpty(newName)) return;
        // A running setup check may have `claude -p` open in the old folder: stop it before the folder moves.
        StopCheckAndWait(oldName);
        SyncReport report;
        try
        {
            report = Write(() => _pm.Rename(oldName, newName));
        }
        catch (SessionsRunningException e)
        {
            ShowBlocked(e.Profile, e.Count, "renamed");
            return;
        }
        catch (ClauderooException e) when (e.Message.Contains("--force"))
        {
            if (MessageBox.Show(this, WithoutCli(e.Message) + Environment.NewLine + Environment.NewLine + "Rename anyway?", "clauderoo",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            if (BlockIfRunning(oldName, "renamed")) return; // force skips Core's session check: check again
            report = Write(() => _pm.Rename(oldName, newName, force: true));
        }
        if (LastChecks.Remove(oldName, out var rec)) LastChecks[newName] = rec;
        _loadedState = State(); // the editor's profile is gone under its old name: nothing left to save
        _current = null;
        Reload(newName);
        ShowResult(report, $"Profile '{oldName}' renamed to '{newName}'.");
    }

    private void RemoveProfile()
    {
        if (_current == null || _currentIsHome || _currentIsDefault) return;
        ClearResult();
        var name = _current;
        if (BlockIfRunning(name, "removed")) return;
        if (MessageBox.Show(this, $"Remove profile '{name}'?{Environment.NewLine}{Environment.NewLine}" +
                                  "You can undo this here until you do something else, or restore it later from Removed….", "clauderoo",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        StopCheckAndWait(name);
        try
        {
            Write(() => _pm.Remove(name));
        }
        catch (SessionsRunningException e)
        {
            ShowBlocked(e.Profile, e.Count, "removed");
            return;
        }
        catch (ClauderooException e) when (e.Message.Contains("--force"))
        {
            if (MessageBox.Show(this, WithoutCli(e.Message) + Environment.NewLine + Environment.NewLine + "Remove anyway?", "clauderoo",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            if (BlockIfRunning(name, "removed")) return; // force skips Core's session check: check again
            Write(() => _pm.Remove(name, force: true));
        }
        LastChecks.Remove(name);
        _loadedState = State(); // removed: nothing left to save
        _current = null;
        Reload(null);
        _undoName = name;
        _result.Show($"Removed {name}.", SystemColors.ControlText, "Undo");
        _resultLink = UndoRemove;
    }

    private void UndoRemove()
    {
        var name = _undoName;
        if (name == null || !ConfirmLeave()) return;
        // The Undo link stays until the restore is written: when the gate is busy (or the restore fails) the error is
        // shown and Undo can be clicked again.
        var report = Write(() => _pm.Restore(name));
        ClearResult();
        Reload(name);
        ShowResult(report, $"Restored {name}.");
    }

    // The removed copies in profiles\_removed: restore one (here, like Undo) or delete some permanently (in the dialog).
    private void ShowRemovedCopies()
    {
        ClearResult();
        var copy = RemovedProfilesDialog.Pick(this, () => _pm.ListRemoved(), sel => RunWriteAsync(() => _pm.Purge(sel)));
        if (copy == null || !ConfirmLeave()) return;
        var report = Write(() => _pm.Restore(copy.Name, copy.Id));
        Reload(copy.Name);
        ShowResult(report, $"Restored {copy.Name} (removed {RemovedText.When(copy)}).");
    }

    // True (after saying why) when clauderoo-started sessions of the profile are running, or when that can't be told.
    private bool BlockIfRunning(string name, string verb)
    {
        IReadOnlyList<RunningSession>? running;
        try { running = _pm.Sessions.TryRunning(name); }
        catch (Exception) { running = null; }
        if (running == null)
        {
            MessageBox.Show(this, "clauderoo couldn't check for running sessions — try again in a moment.", "clauderoo",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }
        if (running.Count == 0) return false;
        ShowBlocked(name, running.Count, verb);
        return true;
    }

    private void ShowBlocked(string name, int count, string verb)
    {
        var sessions = count == 1 ? "a Claude session" : $"{count} Claude sessions";
        MessageBox.Show(this,
            $"{name} can't be {verb} while {sessions} started from clauderoo {(count == 1 ? "is" : "are")} running in it." +
            $"{Environment.NewLine}{Environment.NewLine}Close {(count == 1 ? "it" : "them")}, then try again.",
            "clauderoo", MessageBoxButtons.OK, MessageBoxIcon.Information);
        RefreshRunning();
    }

    // Core's refusals end with a CLI hint ("…, or run 'clauderoo remove x --force'."); the window asks instead.
    private static string WithoutCli(string message)
    {
        var i = message.IndexOf(", or run '", StringComparison.Ordinal);
        return i < 0 ? message : message[..i] + ".";
    }

    private void StartSession()
    {
        if (_current == null || !ConfirmLeave()) return;
        ClearResult();
        _startSession(_current);
    }

    // ---------- folders ----------

    private void LoadFolders(string? name, string? select = null)
    {
        _folders.BeginUpdate();
        try
        {
            _folders.Items.Clear();
            if (name != null)
                foreach (var (dir, profile) in _pm.Maps())
                    if (string.Equals(profile, name, StringComparison.OrdinalIgnoreCase)) _folders.Items.Add(dir);
            var idx = -1;
            for (var i = 0; select != null && i < _folders.Items.Count; i++)
                if (string.Equals((string)_folders.Items[i], select, StringComparison.OrdinalIgnoreCase)) idx = i;
            _folders.SelectedIndex = idx;
            UpdateTabCaptions();
        }
        finally { _folders.EndUpdate(); }
        _removeFolder.Enabled = _folders.SelectedIndex >= 0;
    }

    // Takes effect right away: the mapping only tells `cr start` which profile a folder uses.
    private void AddFolder()
    {
        if (_current == null) return;
        var name = _current;
        using var dlg = new FolderBrowserDialog { Description = $"Choose a folder for {name}", UseDescriptionForTitle = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        ClearResult();
        var dir = FolderMap.Normalize(dlg.SelectedPath);
        var other = _pm.Maps().Where(m => string.Equals(m.Dir, dir, StringComparison.OrdinalIgnoreCase))
            .Select(m => m.Profile).FirstOrDefault();
        if (string.Equals(other, name, StringComparison.OrdinalIgnoreCase))
        {
            LoadFolders(name, dir);
            SetResult($"{dir} already uses {name}.", SystemColors.ControlText);
            return;
        }
        if (other != null && MessageBox.Show(this, $"{dir} uses {other} now.{Environment.NewLine}{Environment.NewLine}" +
                                                   $"Use {name} for it instead?", "clauderoo",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Write(() => _pm.Map(name, dir));
        LoadFolders(name, dir);
        SetResult($"{dir} now uses {name}.", SystemColors.ControlText);
    }

    private void RemoveFolder()
    {
        if (_current == null || _folders.SelectedItem is not string dir) return;
        ClearResult();
        var name = _current;
        Write(() => _pm.Unmap(dir));
        LoadFolders(name);
        SetResult($"{dir} no longer uses {name}.", SystemColors.ControlText);
    }

    // The selected folder, else where Start session opens, else nothing: the shortcut dialog asks for the rest.
    private void MakeShortcut()
    {
        if (_current == null) return;
        ClearResult();
        var initial = _folders.SelectedItem as string ?? _pm.Get(_current).StartDir;
        var created = ShortcutDialog.Ask(this, _current, initial,
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), _pm.Paths,
            (owner, path) => MessageBox.Show(owner, $"{Path.GetFileName(path)} is already on your desktop. Replace it?", "clauderoo",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes,
            DesktopShortcut.TrayExe, () => EditorLaunch.Resolve(EditorLaunch.VsCode),
            dir => Launcher.TerminalFolderProblem(_pm.Config, dir),
            VsCodeTasks.Ensure,
            (owner, message) => MessageBox.Show(owner, message, "clauderoo", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes,
            out var taskAdded, out var iconFellBack);
        if (created != null)
            SetResult($"Made a desktop shortcut: {Path.GetFileName(created)}" +
                      (iconFellBack ? " (with the clauderoo icon: couldn't save the chosen one)." : ".") +
                      (taskAdded ? " VS Code will ask once to allow automatic tasks; choose Allow." : ""), SystemColors.ControlText);
    }

    // ---------- start folder / duplicate ----------

    private void LoadStartDir(string? name)
    {
        _startDir.Text = name == null ? "" : _pm.Get(name).StartDir ?? "";
        _clearStartDir.Enabled = _startDir.Text.Length > 0;
    }

    // Takes effect right away, like a folder mapping: it only tells Start session where to open.
    private void BrowseStartDir()
    {
        if (_current == null) return;
        var name = _current;
        using var dlg = new FolderBrowserDialog { Description = $"Choose the folder {name}'s sessions start in", UseDescriptionForTitle = true };
        if (Directory.Exists(_startDir.Text)) dlg.InitialDirectory = _startDir.Text;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        ClearResult();
        Write(() => _pm.SetStartDir(name, dlg.SelectedPath));
        LoadStartDir(name);
        SetResult($"{name}'s sessions now start in {_startDir.Text}.", SystemColors.ControlText);
    }

    private void ClearStartDir()
    {
        if (_current == null) return;
        var name = _current;
        ClearResult();
        Write(() => _pm.SetStartDir(name, null));
        LoadStartDir(name);
        SetResult($"{name}'s sessions now start in your user folder.", SystemColors.ControlText);
    }

    private void DuplicateProfile()
    {
        if (_current == null || !ConfirmLeave()) return;
        ClearResult();
        var source = _current;
        var name = InputDialog.Ask("Duplicate profile", $"Name for the copy of '{source}':", this, null,
            InputDialog.ProfileNameRule(ProfileNames()), InputDialog.ProfileNameHint, lowercase: true);
        if (string.IsNullOrEmpty(name)) return;
        var r = Write(() => _pm.Clone(source, name));
        Reload(name);
        ShowResult(r.Report, TrayText.Duplicated(source, name, r.SecretToSet));
    }

    /// <summary>
    /// A default chosen by hand: on a worker thread inside the tray's write gate (SetDefault syncs), and noted as a
    /// manual hold so auto-switch doesn't move straight off it.
    /// </summary>
    private async Task SetDefaultAsync()
    {
        if (_current == null || _currentIsDefault || !ConfirmLeave()) return;
        ClearResult();
        var name = _current;
        _setDefault.Enabled = false; // no second click while the first one waits its turn in the gate
        try
        {
            var report = await RunWriteAsync(() => _pm.SetDefaultByUser(name));
            if (IsDisposed) return;
            // Unsaved edits (made during the await) are kept: then only the default marker is refreshed.
            if (!IsDirty) Reload(name);
            else RefreshDefaultMarker();
            ShowResult(report, $"Default is now {name}. New terminals will use it.");
        }
        catch (Exception e)
        {
            if (!IsDisposed) ShowError(e.Message);
        }
        finally
        {
            if (!IsDisposed) UpdateActionStates();
        }
    }

    /// <summary>
    /// Re-reads which profile is the default and updates just that: the star in the list and the buttons that depend
    /// on it. The editor, and any unsaved edits in it, are left alone.
    /// </summary>
    private void RefreshDefaultMarker()
    {
        string? def;
        try { def = _pm.Config.DefaultProfile; }
        catch (Exception) { return; } // shown elsewhere; the marker catches up on the next reload
        foreach (ListItem item in _list.Items)
            if (item.Info.IsDefault != (item.Info.Name == def))
                item.Info = item.Info with { IsDefault = item.Info.Name == def };
        _currentIsDefault = _current != null && _current == def;
        if (_currentInfo != null) _currentInfo = _currentInfo with { IsDefault = _currentIsDefault };
        _list.Invalidate();
        UpdateActionStates();
    }

    /// <summary>
    /// The Auto-switch dialog. Saved straight to the config inside the write gate (read, change and save in one go):
    /// it doesn't touch the profile being edited. The tray then decides again with the new settings.
    /// </summary>
    private async Task EditAutoSwitchAsync()
    {
        try
        {
            ClearResult();
            var cfg = _pm.Config;
            var profiles = cfg.Profiles.Select(kv => (kv.Key, Providers.Of(kv.Value))).ToList();
            if (AutoSwitchDialog.Edit(this, cfg.AutoSwitch ?? new AutoSwitchSettings(), profiles) is not { } edited) return;
            _autoSwitch.Enabled = false; // no second dialog while this save waits its turn
            try
            {
                await RunWriteAsync(() =>
                {
                    // Read again inside the config lock: the tray or the CLI may have changed it while the dialog was open.
                    ConfigStore.Update(_pm.Paths, fresh =>
                    {
                        edited.Extra = fresh.AutoSwitch?.Extra; // fields this version doesn't know survive the save
                        fresh.AutoSwitch = edited;
                    });
                    return true;
                });
            }
            finally
            {
                if (!IsDisposed) _autoSwitch.Enabled = true;
            }
            if (IsDisposed) return;
            SetResult(TrayText.AutoSwitchSummary(edited), SystemColors.ControlText);
            _autoSwitchChanged?.Invoke();
        }
        catch (Exception e)
        {
            if (!IsDisposed) ShowError(e.Message);
        }
    }

    /// <summary>A write on a worker thread, waiting its turn in the tray's write gate (the window never blocks).</summary>
    private Task<T> RunWriteAsync<T>(Func<T> write) => _gate != null ? _gate.RunAsync(write) : Task.Run(write);

    /// <summary>
    /// A write on the UI thread, as before, inside the tray's write gate. The gate is only tried, never waited on:
    /// while another write runs (a sync, an automatic switch) this throws <see cref="TrayText.Busy"/>, shown as a message.
    /// </summary>
    private T Write<T>(Func<T> write)
    {
        if (_gate == null) return write();
        using var held = _gate.TryEnter() ?? throw new ClauderooException(TrayText.Busy);
        return write();
    }

    private void Write(Action write) => Write(() => { write(); return true; });

    private void ShowResult(SyncReport report, string message) =>
        ShowReport([message, .. report.Notices], report.Problems);

    /// <summary>
    /// The result line: <paramref name="lines"/> (plain sentences), then each problem's plain title (never the raw
    /// text, which speaks to the command line). The details and fixes are in the tray's Problems window, linked when
    /// there is one.
    /// </summary>
    private void ShowReport(IEnumerable<string> lines, IEnumerable<string> problems, bool failed = false)
    {
        var titles = ProblemTitles(problems);
        var text = string.Join(Environment.NewLine, lines.Concat(titles));
        var color = failed || titles.Count > 0 ? StatusColors.Fail : SystemColors.ControlText;
        _undoName = null;
        if (titles.Count > 0 && _showProblems != null)
        {
            _result.Show(text, color, "Open Problems…", Environment.NewLine);
            _resultLink = _showProblems;
        }
        else
        {
            _result.Show(text, color);
            _resultLink = null;
        }
    }

    /// <summary>The plain titles of raw sync problems, each once.</summary>
    internal static List<string> ProblemTitles(IEnumerable<string> problems) =>
        problems.Select(p => ProblemTranslator.Translate(p).Title).Distinct().ToList();

    // Test accessors: the window has no other seams for these.
    internal string? UndoNameForTest => _undoName;
    internal Action? ResultLinkForTest => _resultLink;
    internal void OfferUndoForTest(string name, Action link) { _undoName = name; _resultLink = link; }
    internal DataGridView EnvGridForTest => _env;
    internal Button SetDefaultButtonForTest => _setDefault;
    internal CheckBox LiveCheckBoxForTest => _liveCheck;
    internal Label LiveNoteForTest => _liveNote;
    internal LinkLabel ForgetLinkForTest => _forget;
    internal bool LiveCheckShownForTest => LiveCheckShown;
    internal bool LiveNoteShownForTest => LiveNoteShown;
    internal bool ForgetShownForTest => ForgetShown;
    internal TextBox ApiKeyBoxForTest => _apiKey;
    internal TextBox TokenBoxForTest => _token;
    internal void SelectProviderForTest(string provider) => ChooseProvider(provider);
    internal void RunCheckForTest() => RunCheck();
    internal bool CheckRunningForTest => _checkingFor != null;
    internal IReadOnlyList<CheckItem>? LastCheckItemsForTest(string name) =>
        LastChecks.TryGetValue(name, out var r) ? r.Items : null;
    internal string? LastCheckMessageForTest(string name) => LastChecks.TryGetValue(name, out var r) ? r.Message : null;
    internal bool CurrentIsDefaultForTest => _currentIsDefault;
    internal IReadOnlyList<ProfileInfo> ListedProfilesForTest => _list.Items.Cast<ListItem>().Select(i => i.Info).ToList();
    internal void UndoRemoveForTest() => UndoRemove();

    private void SetResult(string text, Color color)
    {
        _undoName = null;
        _resultLink = null;
        _result.Show(text, color);
    }

    // Every action starts by clearing the previous result, which also ends the offer to undo a remove.
    private void ClearResult()
    {
        SetResult("", SystemColors.ControlText);
        _showRestart = false;
        UpdateRestartNote();
    }

    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception e) { ShowError(e.Message); }
    }

    private void ShowError(string message) =>
        MessageBox.Show(this, message, "clauderoo", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    /// <summary>Re-reads profiles from disk unless the user has unsaved edits; then only the default marker.</summary>
    public void RefreshList()
    {
        if (!IsDirty) Reload(null);
        else RefreshDefaultMarker();
    }

    /// <summary>Shows the window, restoring and bringing it to the front.</summary>
    public void ShowAndActivate(bool reload)
    {
        if (reload) RefreshList();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Show();
        Activate();
    }

    // ---------- layout helpers ----------

    private void ScaleLiterals(Control c)
    {
        Padding Scale(Padding p) => new(LogicalToDeviceUnits(p.Left), LogicalToDeviceUnits(p.Top),
            LogicalToDeviceUnits(p.Right), LogicalToDeviceUnits(p.Bottom));
        c.Margin = Scale(c.Margin);
        c.Padding = Scale(c.Padding);
        c.MinimumSize = LogicalToDeviceUnits(c.MinimumSize);
        foreach (Control child in c.Controls) ScaleLiterals(child);
    }

    // Labels that wrap to the width of their column (TableLayoutPanel doesn't wrap AutoSize labels reliably).
    private static void WrapTo(Control column, params Control[] labels)
    {
        void Fit()
        {
            foreach (var l in labels) ((IWrapping)l).WrapTo(Math.Max(1, column.ClientSize.Width - l.Margin.Horizontal));
            column.PerformLayout();
        }
        foreach (var l in labels)
        {
            l.AutoSize = false;
            l.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            l.TextChanged += (_, _) => Fit();
        }
        column.SizeChanged += (_, _) => Fit();
        Fit();
    }

    // Grows the window (within the screen) when wrapped status text or the check list needs more room than it
    // has, and keeps the minimum height in step so the window can't then be shrunk over the content.
    private void EnsureFits()
    {
        // The tabs scroll, so nothing has to grow: only make sure a window opened on a small screen fits on it.
        if (!IsHandleCreated || WindowState == FormWindowState.Minimized) return;
        _root.PerformLayout();
        var area = Screen.FromControl(this).WorkingArea;
        if (Height > area.Height) Height = area.Height;
        if (MinimumSize.Height > area.Height) MinimumSize = new Size(MinimumSize.Width, area.Height);
    }

    private static Button Btn(string text) =>
        new() { Text = text, AutoSize = true, MinimumSize = new Size(80, 0), Margin = new Padding(0, 0, 6, 0) };

    private static TabPage Page(string text) => new(text) { AutoScroll = true, Padding = new Padding(10, 8, 10, 8), UseVisualStyleBackColor = true };

    // A tab's content: one column of auto-sized rows, docked to the top so the page scrolls when it's taller.
    private static TableLayoutPanel Content(params Control[] rows)
    {
        var t = Table(1);
        t.Dock = DockStyle.Top;
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.RowCount = rows.Length;
        // Explicit cells: auto-placement skips invisible controls, which would shift rows when panels swap.
        for (var i = 0; i < rows.Length; i++)
        {
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.Controls.Add(rows[i], 0, i);
        }
        return t;
    }

    private static TextBox Field(string cue) => new()
    {
        Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 2, 0, 2), PlaceholderText = cue,
    };

    private static TableLayoutPanel Table(int columns) => new()
    {
        ColumnCount = columns, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty,
        Padding = Padding.Empty,
    };

    private static FlowLayoutPanel Flow(FlowDirection direction) => new()
    {
        FlowDirection = direction, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
        Margin = Padding.Empty, Padding = Padding.Empty,
    };

    private static TableLayoutPanel FieldGrid()
    {
        var t = Table(2);
        t.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        t.Margin = new Padding(0, 0, 0, 6);
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return t;
    }

    private static void AddField(TableLayoutPanel grid, string label, Control field)
    {
        var row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 3, 12, 3) }, 0, row);
        grid.Controls.Add(field, 1, row);
    }
}
