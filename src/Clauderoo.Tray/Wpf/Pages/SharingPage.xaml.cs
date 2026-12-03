using System.Windows;
using System.Windows.Controls;
using Clauderoo.Core;
using ThemedMessage = Clauderoo.Tray.Themed.Message;

namespace Clauderoo.Tray;

/// <summary>The words the Sharing page uses for a shared item's state.</summary>
internal static class SharingText
{
    public static string State(SharedItemStatus s) => s.State switch
    {
        ShareState.Owned => "Own copy",
        ShareState.Excluding when s.Item == SharedItems.Plugins =>
            s.Exclusions.Count == 1 ? "Shared, 1 plugin turned off" : $"Shared, {s.Exclusions.Count} plugins turned off",
        ShareState.Excluding => $"Shared, leaving out {s.Exclusions.Count}",
        _ => "Shared from home",
    };

    public static string Detail(SharedItemStatus s) => s.State switch
    {
        ShareState.Owned => "Not updated from home",
        ShareState.Excluding => string.Join(", ", s.Exclusions),
        _ => "",
    };

    /// <summary>A built-in shared item's name in words; anything else as it is.</summary>
    public static string DisplayName(string item) => item switch
    {
        "plugins" => "Plugins",
        "skills" => "Skills",
        "hooks" => "Hooks",
        "agents" => "Agents",
        "commands" => "Commands",
        "output-styles" => "Output styles",
        "settings.json" => "Settings",
        "CLAUDE.md" => "Instructions (CLAUDE.md)",
        "keybindings.json" => "Key bindings",
        SharedItems.McpServers => "MCP servers",
        _ => item,
    };

    /// <summary>
    /// The item's symbol at the start of its row: what kind of thing it is at a glance. An extra item: a folder or a
    /// document, by whether its name has an extension.
    /// </summary>
    public static Wpf.Ui.Controls.SymbolRegular Icon(string item) => item switch
    {
        "plugins" => Wpf.Ui.Controls.SymbolRegular.PuzzlePiece24,
        "skills" => Wpf.Ui.Controls.SymbolRegular.Lightbulb24,
        "hooks" => Wpf.Ui.Controls.SymbolRegular.Flash24,
        "agents" => Wpf.Ui.Controls.SymbolRegular.Bot24,
        "commands" => Wpf.Ui.Controls.SymbolRegular.SlashForward24,
        "output-styles" => Wpf.Ui.Controls.SymbolRegular.PaintBrush24,
        "settings.json" => Wpf.Ui.Controls.SymbolRegular.Settings24,
        "CLAUDE.md" => Wpf.Ui.Controls.SymbolRegular.DocumentText24,
        "keybindings.json" => Wpf.Ui.Controls.SymbolRegular.Keyboard24,
        SharedItems.McpServers => Wpf.Ui.Controls.SymbolRegular.PlugConnected24,
        _ => Path.HasExtension(item) ? Wpf.Ui.Controls.SymbolRegular.Document24 : Wpf.Ui.Controls.SymbolRegular.Folder24,
    };

    public static string PickerHelp(string profile, string item) => item switch
    {
        SharedItems.Plugins =>
            $"Ticked plugins stay on for {profile}. Unticked ones are turned off in {profile}'s settings.json; " +
            "they stay installed for your other profiles.",
        SharedItems.McpServers => $"Ticked MCP servers are shared with {profile}. Unticked ones are left out of {profile}.",
        _ => $"Ticked entries of {item} are shared with {profile}. Unticked ones are left out of {profile}; " +
             "home keeps them.",
    };
}

/// <summary>One shared item as the Sharing tab's row shows it.</summary>
internal sealed record SharingToggleRow(SharedItemStatus Status, string Profile)
{
    public string Item => Status.Item;
    public bool Shared => Status.State != ShareState.Owned;
    public string Label => Shared ? "Shared" : "Own";
    public string How => SharingText.State(Status);
    public bool CanChoose => Status.CanExclude && Status.State != ShareState.Owned;
    public string ChooseName => $"Choose what's shared: {DisplayName}";

    /// <summary>The item's name in words (B-22): "Output styles" for output-styles; an extra item keeps its own name.</summary>
    public string DisplayName => SharingText.DisplayName(Item);

    /// <summary>The kind's symbol (<see cref="SharingText.Icon"/>).</summary>
    public Wpf.Ui.Controls.SymbolRegular Icon => SharingText.Icon(Item);

    /// <summary>The note under the name: the folder or file it is (when the name is in words), then <see cref="Note"/>.</summary>
    public string Detail =>
        string.Equals(DisplayName, Item, StringComparison.OrdinalIgnoreCase) ? Note : $"{Item} · {Note}";

    /// <summary>The state, then what is left out or that the copy isn't updated.</summary>
    public string Note
    {
        get
        {
            var detail = SharingText.Detail(Status);
            return detail.Length == 0 ? How : $"{How}: {detail}";
        }
    }
}

/// <summary>
/// The Sharing tab of the main window. The old tab was a sentence and a Sharing… button that opened the Sharing window;
/// here each item is a row with a switch (on: shared from home, off: the profile's own copy) and the same actions and
/// confirmation as that window: turning a switch off is Own (no question), turning it on is Share again (asks first,
/// then keeps the profile's copy as a backup). "Choose what's shared…" is the same picker. Every write goes through the
/// tray's write gate, is saved at once, and ends with <see cref="ShellServices.ProfilesChanged"/>. The page has no
/// Save, so it is never dirty.
/// </summary>
internal partial class SharingPage : System.Windows.Controls.UserControl, IShellPage
{
    private const string RestartText = "Running sessions pick up changes when restarted.";

    private const string OthersText =
        "Choose what this profile shares with your home profile (settings, plugins, skills, hooks, MCP servers and " +
        "more), keeps its own copy of, or leaves out. Changes are saved right away.";

    private readonly ShellServices _s;
    private string? _name;
    private bool _isHome;
    private IReadOnlyList<SharedItemStatus> _status = [];
    private bool _busy;
    private bool _unloaded;

    public SharingPage(ShellServices services)
    {
        _s = services;
        InitializeComponent();
        Confirm = (text, caption) =>
            ThemedMessage.Show(Window.GetWindow(this), text, caption, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
        Pick = (help, item, entries, excluded) =>
            ExclusionPicker.Ask(Window.GetWindow(this) is { } w ? new System.Windows.Interop.WindowInteropHelper(w).Handle : IntPtr.Zero,
                help, item, entries, excluded);
        Loaded += (_, _) => _unloaded = false;
        Unloaded += (_, _) => _unloaded = true;
    }

    /// <summary>Asks the Share again question (text, caption); true = OK. Tests replace it.</summary>
    internal Func<string, string, bool> Confirm { get; set; }

    /// <summary>Opens the picker of what's left out (help, item, entries in home, left out now); null = cancelled. Tests replace it.</summary>
    internal Func<string, string, IReadOnlyList<string>, IReadOnlyList<string>, List<string>?> Pick { get; set; }

    // ---------- IShellPage ----------

    public string Title => "Sharing";
    public bool IsDirty => false;
    public bool Save() => true;
    public void Revert() { }
    public event Action? DirtyChanged { add { } remove { } }

    public void Load(string? profile)
    {
        _name = profile;
        try
        {
            _isHome = profile != null && _s.Pm.List().FirstOrDefault(p => p.Name == profile)?.IsHome == true;
            Fill();
        }
        catch (Exception e) when (e is ClauderooException or IOException or UnauthorizedAccessException)
        {
            Items.ItemsSource = null;
            ShowFailure(e.Message);
        }
    }

    private void Fill()
    {
        var rows = !_isHome && _name != null;
        ItemsGroup.Visibility = rows ? Visibility.Visible : Visibility.Collapsed;
        Intro.Text = _isHome ? AccountPage.WhatsSharedText : OthersText;
        if (!rows) { Items.ItemsSource = null; return; }
        _status = _s.Pm.SharingOf(_name!);
        Items.ItemsSource = _status.Select(s => new SharingToggleRow(s, _name!)).ToList();
    }

    // Shows what Core says now (the switches go back to it after a cancel, a failure or a no-op). The rows are made
    // again, so the keyboard focus goes back to the same row's switch (refocus: the row focused before a write).
    private void Reload(string? refocus = null)
    {
        refocus ??= FocusedItem();
        try { Fill(); }
        catch (Exception e) when (e is ClauderooException or IOException or UnauthorizedAccessException) { ShowFailure(e.Message); }
        if (refocus != null) FocusToggle(refocus);
    }

    // The item whose switch has the keyboard focus, if one has.
    private string? FocusedItem() =>
        System.Windows.Input.Keyboard.FocusedElement is Wpf.Ui.Controls.ToggleSwitch { DataContext: SharingToggleRow row } t
        && Items.IsAncestorOf(t) ? row.Item : null;

    // Once the new rows are laid out: the switch of item takes the focus.
    private void FocusToggle(string item) =>
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            if (_unloaded) return;
            Toggles(Items).FirstOrDefault(t => t.DataContext is SharingToggleRow r && r.Item == item)?.Focus();
        });

    private static IEnumerable<Wpf.Ui.Controls.ToggleSwitch> Toggles(DependencyObject parent)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is Wpf.Ui.Controls.ToggleSwitch t) yield return t;
            foreach (var d in Toggles(child)) yield return d;
        }
    }

    // ---------- actions (the same as the Sharing window's) ----------

    private async void OnToggleClick(object sender, RoutedEventArgs e)
    {
        // Only the row's own click: a click on its Choose… link bubbles up here too.
        if (!ReferenceEquals(e.OriginalSource, sender)) return;
        if (sender is Wpf.Ui.Controls.ToggleSwitch { DataContext: SharingToggleRow row } t)
            await ToggleAsync(row.Item, t.IsChecked == true);
    }

    private async void OnChooseClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is SharingToggleRow row) await ChooseAsync(row.Item);
    }

    /// <summary>The switch of <paramref name="item"/> was set to <paramref name="shared"/>: off is Own, on is Share again.</summary>
    internal async Task ToggleAsync(string item, bool shared)
    {
        if (_name is not { } name || _busy) return;
        var s = _status.FirstOrDefault(x => x.Item == item);
        if (s == null) { Reload(); return; }
        if (!shared)
        {
            if (s.State == ShareState.Owned) { Reload(); return; }
            await RunAsync(() => { _s.Pm.Own(name, item); return new SyncReport(); }, $"{name} now has its own {item}.");
            return;
        }
        if (s.State != ShareState.Owned) { Reload(); return; }
        var text = $"{name} will use home's {item} again. Its own copy is kept as a backup next to it.";
        if (!Confirm(text, "Share again")) { Reload(); return; } // the switch goes back to Own
        await RunAsync(() => _s.Pm.Share(name, item), $"{name} now shares {item} from home.");
    }

    internal async Task ChooseAsync(string item)
    {
        if (_name is not { } name || _busy) return;
        if (_status.FirstOrDefault(x => x.Item == item) is not { CanExclude: true } s || s.State == ShareState.Owned) return;
        IReadOnlyList<string> entries;
        try { entries = _s.Pm.HomeEntries(item); }
        catch (Exception e) when (e is ClauderooException or IOException or UnauthorizedAccessException)
        {
            ShowFailure(e.Message);
            return;
        }
        var excluded = Pick(SharingText.PickerHelp(name, item), item, entries, s.Exclusions);
        if (excluded == null) return;
        await RunAsync(() => _s.Pm.SetExclusions(name, item, excluded), $"Saved what {name} gets from {item}.");
    }

    internal async Task RunAsync(Func<SyncReport> write, string done)
    {
        _busy = true;
        var refocus = FocusedItem(); // disabling the rows takes the focus away
        Items.IsEnabled = false; // the rows keep what the user just did until the write is done
        Cursor = System.Windows.Input.Cursors.Wait;
        var wrote = false;
        try
        {
            var report = await _s.RunWriteAsync(write);
            wrote = true;
            if (_unloaded) return;
            var titles = TrayText.ProblemTitles(report.Problems);
            var text = string.Join(Environment.NewLine, new[] { done }.Concat(report.Notices).Concat(titles).Append(RestartText));
            ShowResult(titles.Count > 0 ? "!" : "✓", titles.Count > 0 ? "Bad" : "Ok", titles.Count > 0 ? "Bad" : "Tx", text);
        }
        catch (Exception e) when (e is ClauderooException or IOException or UnauthorizedAccessException)
        {
            if (!_unloaded) ShowFailure(e.Message);
        }
        finally
        {
            _busy = false;
            Items.IsEnabled = true;
            if (!_unloaded)
            {
                Cursor = null;
                Reload(refocus); // whatever Core says now, so a failed write puts the switch back
            }
            // Whatever was saved shows in the sidebar, the header and the tab captions.
            if (wrote) _s.ProfilesChanged();
        }
    }

    private void ShowFailure(string message) => ShowResult("✕", "Bad", "Bad", message);

    // The colours are theme tokens (SetResourceReference), so they follow a theme change.
    private void ShowResult(string glyph, string glyphToken, string textToken, string text)
    {
        ResultGlyph.Text = glyph;
        ResultGlyph.SetResourceReference(TextBlock.ForegroundProperty, glyphToken);
        Result.Text = text;
        Result.SetResourceReference(TextBlock.ForegroundProperty, textToken);
        // Hosted, the result is the shell footer's (B-21); a problem's Open Problems… comes with it.
        if (!PageResult.Show(_s, this, ResultPanel, text, textToken == "Bad", glyph == "!" ? _s.ShowProblems : null))
            ResultPanel.Visibility = Visibility.Visible;
    }

    // Test accessors.
    internal IReadOnlyList<SharingToggleRow> RowsForTest => Items.ItemsSource as IReadOnlyList<SharingToggleRow> ?? [];
    internal string ResultForTest => Result.Text;
    internal bool ResultVisibleForTest => ResultPanel.Visibility == Visibility.Visible;
    internal string IntroForTest => Intro.Text;
    internal bool RowsEnabledForTest => Items.IsEnabled;
}
