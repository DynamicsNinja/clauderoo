using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Clauderoo.Core;
using ThemedMessage = Clauderoo.Tray.Themed.Message;

namespace Clauderoo.Tray;

/// <summary>One shared item as the Sharing tab's toggle row shows it.</summary>
internal sealed record SharingToggleRow(SharedItemStatus Status, string Profile, bool Enabled)
{
    public string Item => Status.Item;
    public string Kind => SharingText.Kind(Status.Kind);
    public bool Shared => Status.State != ShareState.Owned;
    public string How => SharingText.State(Status);
    public bool CanChoose => Status.CanExclude && Status.State != ShareState.Owned;
    public string ChooseName => $"Choose what's shared: {Item}";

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
/// here each item is a toggle row (on: shared from home, off: the profile's own copy) with the same actions and the
/// same confirmation as that window: turning a toggle off is Own (no question), turning it on is Share again (asks
/// first, then keeps the profile's copy as a backup). "Choose what's shared…" is the same picker, and Sharing… still
/// opens the window. Every write goes through the tray's write gate, is saved at once, and ends with
/// <see cref="ShellServices.ProfilesChanged"/>. The page has no Save, so it is never dirty.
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
        OpenWindow = p => SharingDialog.ShowFor(new Win32Owner(OwnerHandle()), _s.Pm, p, w => _s.RunWriteAsync(w));
        Pick = (help, item, entries, excluded) => ExclusionPicker.Ask(OwnerHandle(), help, item, entries, excluded);
        Loaded += (_, _) => _unloaded = false;
        Unloaded += (_, _) => _unloaded = true;
    }

    /// <summary>Asks the Share again question (text, caption); true = OK. Tests replace it.</summary>
    internal Func<string, string, bool> Confirm { get; set; } = (text, caption) =>
        ThemedMessage.Show(null, text, caption, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;

    /// <summary>Opens the picker of what's left out (help, item, entries in home, left out now); null = cancelled. Tests replace it.</summary>
    internal Func<string, string, IReadOnlyList<string>, IReadOnlyList<string>, List<string>?> Pick { get; set; }

    /// <summary>Opens the Sharing window for the profile, as the old tab's button did. Tests replace it.</summary>
    internal Action<string> OpenWindow { get; set; }

    private IntPtr OwnerHandle() => Window.GetWindow(this) is { } w ? new WindowInteropHelper(w).Handle : IntPtr.Zero;

    private sealed class Win32Owner(IntPtr handle) : System.Windows.Forms.IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }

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
        MoreButton.Visibility = Items.Visibility = rows ? Visibility.Visible : Visibility.Collapsed;
        Intro.Text = _isHome ? AccountPage.WhatsSharedText : OthersText;
        if (!rows) { Items.ItemsSource = null; return; }
        _status = _s.Pm.SharingOf(_name!);
        Items.ItemsSource = _status.Select(s => new SharingToggleRow(s, _name!, !_busy)).ToList();
    }

    private void Reload()
    {
        try { Fill(); }
        catch (Exception e) when (e is ClauderooException or IOException or UnauthorizedAccessException) { ShowFailure(e.Message); }
    }

    // ---------- actions (the same as the Sharing window's) ----------

    private async void OnToggleClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SharingToggleRow row } && sender is Wpf.Ui.Controls.ToggleSwitch t)
            await ToggleAsync(row.Item, t.IsChecked == true);
    }

    private async void OnChooseClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is SharingToggleRow row) await ChooseAsync(row.Item);
    }

    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (_name is not { } name) return;
        try { OpenWindow(name); }
        catch (Exception ex) when (ex is ClauderooException or IOException or UnauthorizedAccessException) { ShowFailure(ex.Message); }
        // The window saved whatever it did right away: show it, and let the sidebar and header follow.
        Reload();
        _s.ProfilesChanged();
    }

    /// <summary>The toggle of <paramref name="item"/> was set to <paramref name="shared"/>: off is Own, on is Share again.</summary>
    internal async Task ToggleAsync(string item, bool shared)
    {
        if (_name is not { } name || _busy) return;
        var s = _status.FirstOrDefault(x => x.Item == item);
        if (s == null) return;
        if (!shared)
        {
            if (s.State == ShareState.Owned) return;
            await RunAsync(() => { _s.Pm.Own(name, item); return new SyncReport(); }, $"{name} now has its own {item}.");
            return;
        }
        if (s.State != ShareState.Owned) return;
        var text = $"{name} will use home's {item} again. Its own copy is kept as a backup next to it.";
        if (!Confirm(text, "Share again")) { Reload(); return; } // the toggle goes back to Own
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
        Reload();
        Cursor = System.Windows.Input.Cursors.Wait;
        var wrote = false;
        try
        {
            var report = await _s.RunWriteAsync(write);
            wrote = true;
            if (_unloaded) return;
            var titles = report.Problems.Select(p => ProblemTranslator.Translate(p).Title).Distinct().ToList();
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
            if (!_unloaded)
            {
                Cursor = null;
                Reload();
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
        ResultPanel.Visibility = Visibility.Visible;
    }

    // Test accessors.
    internal IReadOnlyList<SharingToggleRow> RowsForTest => Items.ItemsSource as IReadOnlyList<SharingToggleRow> ?? [];
    internal string ResultForTest => Result.Text;
    internal bool ResultVisibleForTest => ResultPanel.Visibility == Visibility.Visible;
    internal string IntroForTest => Intro.Text;
}
