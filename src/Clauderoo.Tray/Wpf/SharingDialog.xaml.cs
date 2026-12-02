using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>The words the Sharing window uses for a shared item's state.</summary>
internal static class SharingText
{
    public static string Kind(SharedKind k) => k switch
    {
        SharedKind.Folder => "Folder",
        SharedKind.File => "File",
        _ => "MCP servers",
    };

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

/// <summary>One shared item as the Sharing list shows it.</summary>
internal sealed record SharingRow(SharedItemStatus Status)
{
    public string Item => Status.Item;
    public string Kind => SharingText.Kind(Status.Kind);
    public string How => SharingText.State(Status);
    public string LeftOut => SharingText.Detail(Status);
}

// Per profile: how each shared item reaches it, with Own / Share again and the choice of what's left out.
// Thin over ProfileManager (SharingOf, Own, Share, SetExclusions); every write goes through the caller's write gate.
internal partial class SharingDialog : ClauderooWindow
{
    private const string RestartText = "Running sessions pick up changes when restarted.";

    private readonly ProfileManager _pm;
    private readonly string _profile;
    private readonly Func<Func<SyncReport>, Task<SyncReport>> _write;
    private readonly ObservableCollection<SharingRow> _rows = [];
    private IReadOnlyList<SharedItemStatus> _status = [];
    private string? _selected; // the item the buttons act on
    private bool _busy;
    private bool _loading;
    private bool _closed;

    internal SharingDialog(ProfileManager pm, string profile, Func<Func<SyncReport>, Task<SyncReport>> write)
    {
        _pm = pm;
        _profile = profile;
        _write = write;
        InitializeComponent();
        WindowIcons.Apply(this, Bar);
        Title = Bar.Title = $"What {profile} shares";
        Intro.Text = $"{profile} gets these from your home profile. Own gives {profile} its own copy that home no longer " +
                     "updates; Share again goes back to home's (the profile's copy is kept as a backup). Choose what's shared " +
                     $"leaves single skills, agents, MCP servers or plugins out of {profile}.";
        Items.ItemsSource = _rows;
        Closed += (_, _) => _closed = true;
        Reload(null);
    }

    /// <summary>Shows the window for <paramref name="profile"/> above <paramref name="owner"/>.</summary>
    public static void ShowFor(System.Windows.Forms.IWin32Window owner, ProfileManager pm, string profile, Func<Func<SyncReport>, Task<SyncReport>> write)
    {
        var dlg = new SharingDialog(pm, profile, write);
        WpfHost.ShowDialog(dlg, owner.Handle);
    }

    private SharedItemStatus? Selected => _status.FirstOrDefault(s => s.Item == _selected);

    private void Reload(string? select)
    {
        _status = _pm.SharingOf(_profile);
        _selected = _status.Any(s => s.Item == select) ? select : _status.FirstOrDefault()?.Item;
        _loading = true;
        try
        {
            _rows.Clear();
            foreach (var s in _status) _rows.Add(new SharingRow(s));
            Items.SelectedItem = _rows.FirstOrDefault(r => r.Item == _selected);
        }
        finally { _loading = false; }
        UpdateButtons();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (Items.SelectedItem is SharingRow r) _selected = r.Item;
        UpdateButtons();
    }

    private async void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only a double click on a row, not on the header or the empty part of the list.
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(Items, d) is System.Windows.Controls.ListViewItem &&
            ChooseButton.IsEnabled)
            await ChooseAsync();
    }

    private async void OnOwnClick(object sender, RoutedEventArgs e) => await OwnAsync();
    private async void OnShareClick(object sender, RoutedEventArgs e) => await ShareAsync();
    private async void OnChooseClick(object sender, RoutedEventArgs e) => await ChooseAsync();

    private void UpdateButtons()
    {
        var s = Selected;
        OwnButton.IsEnabled = !_busy && s != null && s.State != ShareState.Owned;
        ShareButton.IsEnabled = !_busy && s?.State == ShareState.Owned;
        ChooseButton.IsEnabled = !_busy && s is { CanExclude: true } && s.State != ShareState.Owned;
    }

    private async Task OwnAsync()
    {
        if (Selected is not { } s) return;
        await RunAsync(s.Item, () => { _pm.Own(_profile, s.Item); return new SyncReport(); },
            $"{_profile} now has its own {s.Item}.");
    }

    private async Task ShareAsync()
    {
        if (Selected is not { } s) return;
        var text = $"{_profile} will use home's {s.Item} again. Its own copy is kept as a backup next to it.";
        var ok = ConfirmForTest?.Invoke(text, "Share again") ??
                 System.Windows.MessageBox.Show(this, text, "Share again", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
        if (!ok) return;
        await RunAsync(s.Item, () => _pm.Share(_profile, s.Item), $"{_profile} now shares {s.Item} from home.");
    }

    private async Task ChooseAsync()
    {
        if (Selected is not { CanExclude: true } s) return;
        IReadOnlyList<string> entries;
        try { entries = _pm.HomeEntries(s.Item); }
        catch (Exception e) when (e is ClauderooException or IOException or UnauthorizedAccessException)
        {
            ShowFailure(e.Message);
            return;
        }
        var help = SharingText.PickerHelp(_profile, s.Item);
        var excluded = PickForTest != null
            ? PickForTest(help, s.Item, entries, s.Exclusions)
            : ExclusionPicker.Ask(new WindowInteropHelper(this).Handle, help, s.Item, entries, s.Exclusions);
        if (excluded == null) return;
        await RunAsync(s.Item, () => _pm.SetExclusions(_profile, s.Item, excluded), $"Saved what {_profile} gets from {s.Item}.");
    }

    private async Task RunAsync(string item, Func<SyncReport> write, string done)
    {
        _busy = true;
        UpdateButtons();
        Cursor = System.Windows.Input.Cursors.Wait;
        try
        {
            var report = await _write(write);
            if (_closed) return;
            var titles = report.Problems.Select(p => ProblemTranslator.Translate(p).Title).Distinct().ToList();
            var text = string.Join(Environment.NewLine, new[] { done }.Concat(report.Notices).Concat(titles).Append(RestartText));
            ShowResult(titles.Count > 0 ? "!" : "✓", titles.Count > 0 ? "Bad" : "Ok", titles.Count > 0 ? "Bad" : "Tx", text);
        }
        catch (Exception e) when (e is ClauderooException or IOException or UnauthorizedAccessException)
        {
            if (!_closed) ShowFailure(e.Message);
        }
        finally
        {
            if (!_closed)
            {
                _busy = false;
                Cursor = null;
                try { Reload(item); }
                catch (Exception e) when (e is ClauderooException or IOException) { ShowFailure(e.Message); }
            }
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
    internal IReadOnlyList<string> RowsForTest =>
        _rows.Select(r => string.Join(" | ", r.Item, r.Kind, r.How, r.LeftOut)).ToList();
    internal void SelectForTest(string item) => Reload(item);
    internal Task OwnForTest() => OwnAsync();
    internal Task ShareForTest() => ShareAsync();
    internal Task ChooseForTest() => ChooseAsync();
    internal Task RunForTest(string item, Func<SyncReport> write, string done) => RunAsync(item, write, done);
    internal (bool Own, bool Share, bool Choose) ButtonsForTest => (OwnButton.IsEnabled, ShareButton.IsEnabled, ChooseButton.IsEnabled);
    internal string ResultForTest => Result.Text;
    internal bool ResultVisibleForTest => ResultPanel.Visibility == Visibility.Visible;
    internal string IntroForTest => Intro.Text;
    internal Func<string, string, bool>? ConfirmForTest { get; set; }
    internal Func<string, string, IReadOnlyList<string>, IReadOnlyList<string>, List<string>?>? PickForTest { get; set; }
}
