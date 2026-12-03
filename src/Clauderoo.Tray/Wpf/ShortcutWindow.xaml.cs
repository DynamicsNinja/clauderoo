using System.Windows.Controls;
using System.Windows.Input;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Clauderoo.Core;
using Color = System.Windows.Media.Color;
using Visibility = System.Windows.Visibility;
using WpfRadioButton = System.Windows.Controls.RadioButton;

namespace Clauderoo.Tray;

/// <summary>
/// Asks for a folder, what to open it in and a name, then writes the desktop shortcut. It is also the owner handed to the
/// confirm prompts (<see cref="System.Windows.Forms.IWin32Window"/>), so a message box sits on top of it.
/// </summary>
internal sealed partial class ShortcutWindow : ClauderooWindow, System.Windows.Forms.IWin32Window
{
    // Icon row: a null picture is the clauderoo app icon, which leaves the colours switched off.
    private const string DefaultColour = "terracotta";
    private static readonly System.Drawing.Color NeutralTile = System.Drawing.Color.FromArgb(0x8A, 0x8F, 0x98);
    private const int TileImageDip = 28;
    private const int PreviewDip = 84;
    private const int Oversample = 2; // pictures are rendered at twice the size they are shown, so 200% displays stay sharp

    private readonly string _profile;
    private readonly string _desktopDir;
    private readonly Func<System.Windows.Forms.IWin32Window, string, bool> _confirmReplace;
    private readonly Func<string> _trayExe;
    private readonly Action _checkVsCode;
    private readonly Func<string, string?> _terminalProblem;
    private readonly Func<string, TasksResult> _ensureTasks;
    private readonly Func<System.Windows.Forms.IWin32Window, string, bool> _confirmWithoutTask;
    private readonly Func<string, string, string> _ensureIcon;

    private readonly List<WpfRadioButton> _tiles = [];
    private readonly List<WpfRadioButton> _swatches = [];
    private WpfRadioButton? _fluentTile; // the Fluent icon chosen with More icons…, after the quick picks
    private string? _fluentPicture; // its key
    private string? _picture; // a quick pick's id, a Fluent key (fluent:FolderOpen), or null for the clauderoo icon
    private string _colour = DefaultColour;
    private bool _nameEdited;
    private bool _settingName;
    private bool _creating;
    private bool _shownAsDialog;

    /// <summary>The .lnk written by Create; null until then.</summary>
    internal string? CreatedPath { get; private set; }

    /// <summary>True when Create put the Claude task into the folder's tasks.json, so VS Code will ask to allow it.</summary>
    internal bool TaskAdded { get; private set; }

    /// <summary>True when a picked icon couldn't be saved, so the shortcut got the clauderoo icon instead.</summary>
    internal bool IconFellBack { get; private set; }

    /// <summary>More icons…: the icon picker over this window (the name of the Fluent icon chosen before); null on Cancel.</summary>
    internal Func<string?, FluentIcon?> PickIcon { get; set; }

    /// <summary>The window's handle, which makes it the owner of the prompts and of the folder picker.</summary>
    public IntPtr Handle => new WindowInteropHelper(this).Handle;

    internal ShortcutWindow(string profile, string? initialDir, string desktopDir,
        Func<System.Windows.Forms.IWin32Window, string, bool> confirmReplace,
        Func<string> trayExe, Action checkVsCode, Func<string, string?> terminalProblem, Func<string, TasksResult> ensureTasks,
        Func<System.Windows.Forms.IWin32Window, string, bool> confirmWithoutTask, ClauderooPaths paths,
        Func<string, string, string>? ensureIcon = null)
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

        PickIcon = current => IconPickerWindow.Ask(this, current);
        InitializeComponent();
        BuildIconRow();
        MoreIconsButton.Click += (_, _) => MoreIcons();

        // Wired after InitializeComponent: the SelectedIndex set in XAML must not run these before the controls exist.
        KindList.SelectionChanged += (_, _) => UpdateKind();
        StartClaude.Checked += (_, _) => UpdatePrevious();
        StartClaude.Unchecked += (_, _) => UpdatePrevious();
        Tiles.PreviewKeyDown += (_, e) => ArrowThrough(_tiles, e);
        Swatches.PreviewKeyDown += (_, e) => ArrowThrough(_swatches, e);
        SelectOnAccessKey(TerminalItem);
        SelectOnAccessKey(VsCodeItem);
        BrowseButton.Click += (_, _) => Browse();
        CreateButton.Click += (_, _) => Create();
        ShortcutName.TextChanged += (_, _) =>
        {
            if (!_settingName) _nameEdited = true;
            UpdateCreate();
        };
        Loaded += (_, _) => ClearFolderSelection();
        ContentRendered += (_, _) => ClearFolderSelection();
        if (!string.IsNullOrEmpty(initialDir)) SetFolder(initialDir);
        UpdateCreate();
        RefreshIcon();
        // Focus on open (C-06): Browse while there's no folder yet, else the name; never the read-only folder box.
        System.Windows.Input.FocusManager.SetFocusedElement(this, Folder.Text.Length == 0 ? BrowseButton : ShortcutName);
    }

    // The app-icon tile, 20 picture tiles in neutral grey, then 20 colour dots, with the preview on the right.
    // Tiles and dots are radio buttons sharing a panel per strip: Tab lands on the chosen one and the arrow keys move within it.
    private void BuildIconRow()
    {
        var tileStyle = (System.Windows.Style)FindResource("IconTile");
        var dotStyle = (System.Windows.Style)FindResource("ColourDot");

        AddTile(tileStyle, "clauderoo", null, AppIconImage(TileImageDip * Oversample));
        foreach (var (id, name) in ShortcutIcons.Pictures)
        {
            using var bitmap = ShortcutIcons.Thumbnail(id, NeutralTile, TileImageDip * Oversample);
            AddTile(tileStyle, name, id, ToSource(bitmap));
        }

        foreach (var (id, name, color) in ShortcutIcons.Colors)
        {
            var dot = new WpfRadioButton
            {
                Style = dotStyle, GroupName = "colour", ToolTip = name, IsEnabled = false, IsChecked = id == DefaultColour,
                Background = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B)),
            };
            System.Windows.Automation.AutomationProperties.SetName(dot, name);
            var colourId = id;
            dot.Checked += (_, _) =>
            {
                _colour = colourId;
                RefreshIcon();
            };
            _swatches.Add(dot);
            Swatches.Children.Add(dot);
        }
    }

    // More icons…: the picker, then the chosen icon as the last tile, selected (one Fluent tile, replaced by the next pick).
    private void MoreIcons()
    {
        var current = FluentIcons.TryParseKey(_picture, out var now) ? now.Name : null;
        if (PickIcon(current) is not { } icon) return;
        SetFluent(icon);
    }

    /// <summary>Draws a Fluent icon's tile picture (a test replaces it to fail).</summary>
    internal Func<string, System.Drawing.Bitmap> DrawTile { get; set; } = key => ShortcutIcons.Thumbnail(key, NeutralTile, TileImageDip * Oversample);

    private void SetFluent(FluentIcon icon)
    {
        var key = FluentIcons.Key(icon);
        ImageSource image;
        ShowError("");
        try
        {
            using var bitmap = DrawTile(key);
            image = ToSource(bitmap);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.ExternalException
            or NotSupportedException)
        {
            // Not drawable here: the choice stays as it was, and says why.
            ShowError($"Couldn't draw {icon.Spoken} ({e.Message}), so the icon stays as it was.");
            return;
        }
        if (_fluentTile is null)
        {
            _fluentTile = AddTile((System.Windows.Style)FindResource("IconTile"), icon.Spoken, key, image);
        }
        else
        {
            _fluentTile.Content = TileImage(image);
            _fluentTile.ToolTip = icon.Spoken;
            System.Windows.Automation.AutomationProperties.SetName(_fluentTile, icon.Spoken);
        }
        _fluentPicture = key;
        if (_fluentTile.IsChecked == true) SelectPicture(key);
        else _fluentTile.IsChecked = true;
        _fluentTile.Focus();
    }

    private void SelectPicture(string? picture)
    {
        _picture = picture;
        foreach (var swatch in _swatches) swatch.IsEnabled = picture is not null;
        RefreshIcon();
    }

    private static System.Windows.Controls.Image TileImage(ImageSource image)
    {
        var content = new System.Windows.Controls.Image { Source = image, Width = TileImageDip, Height = TileImageDip };
        RenderOptions.SetBitmapScalingMode(content, BitmapScalingMode.HighQuality);
        return content;
    }

    private WpfRadioButton AddTile(System.Windows.Style style, string name, string? picture, ImageSource image)
    {
        var tile = new WpfRadioButton
        {
            Style = style, GroupName = "picture", ToolTip = name, IsChecked = picture is null, Content = TileImage(image),
        };
        System.Windows.Automation.AutomationProperties.SetName(tile, name);
        var fluent = FluentIcons.IsKey(picture);
        // The Fluent tile's picture changes with each pick; the quick picks' never do.
        tile.Checked += (_, _) => SelectPicture(fluent ? _fluentPicture : picture);
        _tiles.Add(tile);
        Tiles.Children.Add(tile);
        return tile;
    }

    private static ImageSource AppIconImage(int size)
    {
        using var icon = AppIcons.Load(AppIconState.Normal, new System.Drawing.Size(size, size), System.Windows.Forms.SystemInformation.HighContrast);
        using var bitmap = icon.ToBitmap();
        return ToSource(bitmap);
    }

    // A frozen WPF image from a GDI bitmap, through PNG so it keeps its transparency.
    private static BitmapSource ToSource(System.Drawing.Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void RefreshIcon()
    {
        var size = PreviewDip * Oversample;
        try
        {
            if (_picture is null) Preview.Source = AppIconImage(size);
            else
            {
                using var bitmap = ShortcutIcons.Thumbnail(_picture, ShortcutIcons.Colors.First(c => c.Id == _colour).Color, size);
                Preview.Source = ToSource(bitmap);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or System.Runtime.InteropServices.ExternalException
            or NotSupportedException)
        {
            Preview.Source = null; // the preview is a courtesy; Create still reports a real problem
        }
    }

    // Right and Down choose the next tile (or dot), Left and Up the previous one, wrapping round; the focus follows the choice.
    // Done here rather than left to WPF's directional navigation, so the choice (and the preview) always moves with the arrow.
    private static void ArrowThrough(List<WpfRadioButton> items, KeyEventArgs e)
    {
        var step = e.Key switch { Key.Right or Key.Down => 1, Key.Left or Key.Up => -1, _ => 0 };
        if (step == 0 || e.OriginalSource is not WpfRadioButton from) return;
        var index = items.IndexOf(from);
        if (index < 0) return;
        for (var n = 1; n <= items.Count; n++)
        {
            var next = items[((index + step * n) % items.Count + items.Count) % items.Count];
            if (!next.IsEnabled) continue;
            next.IsChecked = true;
            next.Focus();
            break;
        }
        e.Handled = true;
    }

    // A segment is a ListBoxItem, which has no access key of its own: pressing it selects the segment and focuses it.
    private static void SelectOnAccessKey(ListBoxItem item) =>
        AccessKeyManager.AddAccessKeyPressedHandler(item, (_, e) =>
        {
            e.Target = item;
            item.IsSelected = true;
            item.Focus();
        });

    // Shown wherever Claude starts: always for Terminal, and for VS Code only while Start Claude is ticked.
    private void UpdateKind()
    {
        StartClaude.Visibility = IsVsCode ? Visibility.Visible : Visibility.Collapsed;
        UpdatePrevious();
    }

    private void UpdatePrevious() =>
        PreviousRow.Visibility = !IsVsCode || StartClaude.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    private bool IsVsCode => KindList.SelectedIndex == 1;

    private string Previous => PreviousConversation.Id(PreviousList.SelectedIndex switch
    {
        2 => PreviousMode.New,
        1 => PreviousMode.Ask,
        _ => PreviousMode.Last,
    });

    private ShortcutKind Kind => IsVsCode ? ShortcutKind.VsCode : ShortcutKind.Terminal;

    // Focus selects a textbox's whole text, which hides the end of a long folder path; caret at the end, nothing selected.
    private void ClearFolderSelection() => Folder.Select(Folder.Text.Length, 0);

    private void SetFolder(string dir)
    {
        Folder.Text = dir;
        ClearFolderSelection();
        if (!_nameEdited) SetName(dir.Length == 0 ? "" : DesktopShortcut.DefaultName(_profile, dir));
        UpdateCreate();
    }

    private void SetName(string text)
    {
        _settingName = true;
        try { ShortcutName.Text = text; }
        finally { _settingName = false; }
    }

    private void Browse()
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = $"Choose the folder {_profile} opens in", UseDescriptionForTitle = true,
            InitialDirectory = Directory.Exists(Folder.Text) ? Folder.Text : "",
        };
        if (dlg.ShowDialog(this) == System.Windows.Forms.DialogResult.OK) SetFolder(dlg.SelectedPath);
    }

    private bool CanCreate => Folder.Text.Length > 0 && Directory.Exists(Folder.Text) && ShortcutName.Text.Trim().Length > 0;

    private void UpdateCreate() => CreateButton.IsEnabled = CanCreate;

    private void ShowError(string message)
    {
        FieldMessage.Show(Error, message, FieldMessage.Error);
    }

    private void Create()
    {
        // The replace prompt pumps messages, so a second click or Enter could arrive while it is up.
        if (_creating || !CanCreate) return;
        _creating = true;
        ShowError("");
        try
        {
            if (Kind == ShortcutKind.VsCode) _checkVsCode();
            else if (_terminalProblem(Folder.Text) is { } problem) throw new ClauderooException(problem);
            var path = DesktopShortcut.PathFor(_desktopDir, ShortcutName.Text.Trim());
            if (File.Exists(path) && !_confirmReplace(this, path)) return;
            // The task is written before the .lnk on purpose: an existing .lnk must not be overwritten before the user can decline
            // the "no task" prompt below, and an orphan task is harmless because code-session only starts Claude when the marker is set.
            // The tray discards the CLI's output, so what the CLI would say about tasks.json is checked here, while the user is looking.
            if (Kind == ShortcutKind.VsCode && StartClaude.IsChecked == true && !AddTask()) return;
            var icon = ChosenIcon();
            DesktopShortcut.Write(path, Kind, _profile, Folder.Text, _trayExe(), StartClaude.IsChecked == true, icon, Previous);
            CreatedPath = path;
        }
        catch (ClauderooException e)
        {
            ShowError(e.Message);
            return;
        }
        finally { _creating = false; }
        if (_shownAsDialog) DialogResult = true; // closes it
        else Close(); // shown modeless, or not at all (tests: Create_Closes_ShownWindow)
    }

    // The composed .ico for the picked picture and colour; null for the app icon, and also when it can't be saved:
    // the shortcut is still worth making, so it keeps the clauderoo icon and says so.
    private string? ChosenIcon()
    {
        IconFellBack = false;
        if (_picture is null) return null;
        try { return _ensureIcon(_picture, _colour); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or System.Runtime.InteropServices.ExternalException or NotSupportedException)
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
            var result = _ensureTasks(Folder.Text);
            TaskAdded = result is TasksResult.Created or TasksResult.Added;
            if (result != TasksResult.LeftAlone) return true;
            problem = $"{VsCodeTasks.FileIn(Folder.Text)} has comments or isn't plain JSON, so Claude won't start automatically.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problem = $"Couldn't add the Claude task to {VsCodeTasks.FileIn(Folder.Text)}: {e.Message} Claude won't start automatically.";
        }
        ShowError(problem);
        return _confirmWithoutTask(this, problem + " Create the shortcut anyway?");
    }

    /// <summary>Shows the window as a modal dialog owned by <paramref name="owner"/>; true when Create made the shortcut.</summary>
    internal bool ShowAsDialog(IntPtr owner)
    {
        _shownAsDialog = true;
        return WpfHost.ShowDialog(this, owner) == true;
    }

    // Test accessors.
    internal string FolderForTest { get => Folder.Text; set => SetFolder(value); }
    internal string NameForTest { get => ShortcutName.Text; set => ShortcutName.Text = value; }
    internal ShortcutKind KindForTest { get => Kind; set => KindList.SelectedIndex = value == ShortcutKind.VsCode ? 1 : 0; }
    internal bool StartClaudeForTest { get => StartClaude.IsChecked == true; set => StartClaude.IsChecked = value; }
    internal string PreviousForTest
    {
        get => Previous;
        set
        {
            if (!PreviousConversation.TryParse(value, out var mode))
                throw new ArgumentException($"Unknown mode '{value}'.", nameof(value));
            PreviousList.SelectedIndex = mode switch { PreviousMode.Last => 0, PreviousMode.Ask => 1, _ => 2 };
        }
    }
    internal bool PreviousVisibleForTest => PreviousRow.Visibility == Visibility.Visible;
    internal bool StartClaudeVisibleForTest => StartClaude.Visibility == Visibility.Visible;
    internal bool TaskAddedForTest => TaskAdded;
    internal System.Windows.UIElement? SelectedTileForTest => _tiles.FirstOrDefault(t => t.IsChecked == true);
    internal System.Windows.UIElement? SelectedDotForTest => _swatches.FirstOrDefault(t => t.IsChecked == true);
    internal ImageSource? PreviewSourceForTest => Preview.Source;
    internal string? PictureForTest
    {
        get => _picture;
        set
        {
            var index = value is null ? -1 : ShortcutIcons.Pictures.ToList().FindIndex(p => p.Id == value);
            if (value is not null && index < 0) throw new ArgumentException($"Unknown picture '{value}'.", nameof(value));
            _tiles[index + 1].IsChecked = true;
        }
    }
    internal string ColourForTest
    {
        get => _colour;
        set => _swatches[ShortcutIcons.Colors.ToList().FindIndex(c => c.Id == value)].IsChecked = true;
    }
    internal bool ColoursEnabledForTest => _swatches.All(s => s.IsEnabled);
    internal IReadOnlyList<string> IconTileNamesForTest => _tiles.Select(System.Windows.Automation.AutomationProperties.GetName).ToList();
    internal IReadOnlyList<string> ColourNamesForTest => _swatches.Select(System.Windows.Automation.AutomationProperties.GetName).ToList();
    internal int FolderSelectionLengthForTest => Folder.SelectionLength;
    internal int FolderSelectionStartForTest => Folder.SelectionStart;
    internal bool IconFellBackForTest => IconFellBack;
    internal bool CreateEnabledForTest => CreateButton.IsEnabled;
    internal string ErrorForTest => Error.Content as string ?? "";
    internal void CreateForTest() => Create();
    internal bool PreviewHasImageForTest => Preview.Source is not null;
    internal void MoreIconsForTest() => MoreIcons();
    internal System.Windows.Controls.Button MoreIconsButtonForTest => MoreIconsButton;
    internal System.Windows.UIElement? FluentTileForTest => _fluentTile;
}
