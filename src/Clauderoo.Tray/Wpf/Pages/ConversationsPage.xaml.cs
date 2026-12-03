using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>
/// The Conversations page: every conversation across the profiles (when, profile, folder, first prompt), a search box
/// and a profile filter, and a "Continue as" choice (what the old ConversationsForm did). The list is read on a
/// background task (the services' <see cref="ShellServices.LoadConversations"/>) and shown on the UI thread. Only the
/// first prompt is displayed. It only reads, so it's never dirty.
/// </summary>
internal partial class ConversationsPage : System.Windows.Controls.UserControl, IShellPage
{
    private const string AllProfiles = "All profiles";

    /// <summary>One row of the table, the labels already made.</summary>
    internal sealed record Row(Conversation Conversation, string When, string Profile, string Folder, string Prompt);

    private readonly ShellServices _s;
    private IReadOnlyList<Conversation> _all = [];
    private IReadOnlyList<Conversation> _shown = [];
    private IReadOnlyList<ContinueTarget> _targets = [];
    private int _loadId;
    private bool _busy;
    private bool _filling;      // the code is filling a list: not a user's choice
    private bool _userPicked;   // the user chose a "Continue as" entry: it stops following the selection
    private bool _gone;

    public ConversationsPage(ShellServices services)
    {
        _s = services;
        InitializeComponent();
        Unloaded += (_, _) => _gone = true;
        Loaded += (_, _) => _gone = false;
        FillTargets(null);
    }

    // ---------- IShellPage ----------

    public string Title => "Conversations";
    public bool IsDirty => false;
    public bool Save() => true;
    public void Revert() { }

    // It only reads, so it's never raised.
    public event Action? DirtyChanged { add { } remove { } }

    public void Load(string? profile) => _ = ReloadAsync();

    // ---------- for tests ----------

    internal IReadOnlyList<Row> Rows => List.Items.Cast<Row>().ToList();
    internal string Status { get; private set; } = "";
    /// <summary>The status's kind: true a Continue that worked, false a failure (the footer's error), null neutral.</summary>
    internal bool? StatusOk { get; private set; }
    internal string SearchText { get => SearchBox.Text; set => SearchBox.Text = value; }
    internal IReadOnlyList<string> FilterItems => FilterBox.Items.Cast<string>().ToList();
    internal string? Filter { get => FilterBox.SelectedItem as string; set => FilterBox.SelectedItem = value; }
    internal IReadOnlyList<ContinueTarget> TargetItems => AsBox.Items.Cast<ContinueTarget>().ToList();
    internal ContinueTarget? Target { get => AsBox.SelectedItem as ContinueTarget; set => AsBox.SelectedItem = value; }
    internal bool ContinueEnabled => GoButton.IsEnabled;
    internal bool Busy => _busy;
    internal Conversation? Selected => List.SelectedItem is Row r ? r.Conversation : null;
    internal void Select(int index) => List.SelectedIndex = index;
    internal Task ContinueForTest() => ContinueSelected();

    /// <summary>Reads the conversations again (the page does it when it's loaded).</summary>
    internal async Task ReloadAsync()
    {
        var id = ++_loadId;
        SetStatus("Looking for conversations…", null, passive: true);
        IReadOnlyList<Conversation> loaded;
        try { loaded = await _s.LoadConversations(); } // on a background task; resumes on the UI thread
        catch (Exception e)
        {
            if (id == _loadId && !_gone)
            {
                EmptyState.Visibility = Visibility.Collapsed; // the status says what went wrong
                SetStatus("Couldn't list conversations: " + e.Message, false);
            }
            return;
        }
        if (id != _loadId || _gone) return;
        _all = loaded;
        FillProfileFilter();
        FillTargets(Selected);
        ApplyFilter();
    }

    private void FillProfileFilter()
    {
        var keep = FilterBox.SelectedItem as string;
        _filling = true;
        try
        {
            FilterBox.Items.Clear();
            FilterBox.Items.Add(AllProfiles);
            foreach (var name in _all.Select(c => c.Profile).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
                FilterBox.Items.Add(name);
            FilterBox.SelectedItem = keep != null && FilterBox.Items.Contains(keep) ? keep : AllProfiles;
        }
        finally { _filling = false; }
    }

    // Remembers the chosen entry (when it's still offered); otherwise the default for the selected conversation.
    private void FillTargets(Conversation? forConversation)
    {
        var previous = AsBox.SelectedItem as ContinueTarget;
        IReadOnlyList<ProfileInfo> profiles;
        try { profiles = _s.Pm.List(); }
        catch (Exception) { profiles = []; }
        _targets = ConversationPicker.Targets(profiles);
        _filling = true;
        try
        {
            AsBox.Items.Clear();
            foreach (var t in _targets) AsBox.Items.Add(t);
            var pick = previous != null ? _targets.FirstOrDefault(t => t.Label == previous.Label) : null;
            pick ??= forConversation != null ? ConversationPicker.DefaultTarget(_targets, forConversation) : _targets.FirstOrDefault();
            if (pick != null) AsBox.SelectedItem = pick;
        }
        finally { _filling = false; }
    }

    private void ApplyFilter()
    {
        var profile = FilterBox.SelectedItem is string s && s != AllProfiles ? s : null;
        var keep = Selected?.FilePath;
        _shown = ConversationPicker.Filter(_all, SearchBox.Text, profile);
        var now = DateTime.Now;
        _filling = true; // refilling the list isn't the user choosing
        try
        {
            List.Items.Clear();
            foreach (var c in _shown)
                List.Items.Add(new Row(c, ConversationPicker.WhenLabel(c.When.ToLocalTime().DateTime, now),
                    ConversationPicker.ProfileLabel(c), ConversationPicker.FolderLabel(c), ConversationPicker.PromptLabel(c)));
            var index = keep == null ? -1 : _shown.ToList().FindIndex(c => c.FilePath == keep);
            if (index >= 0)
            {
                List.SelectedIndex = index;
                List.ScrollIntoView(List.Items[index]);
            }
        }
        finally { _filling = false; }
        OnSelection();
        ShowEmptyState();
        if (!_busy) SetStatus(CountText(_shown.Count, _all.Count), null, passive: true);
    }

    /// <summary>The footer's count, a fragment with no full stop (A-26): "4 conversations", "1 of 4 conversations".</summary>
    internal static string CountText(int shown, int all) =>
        all == 0 ? ""
        : shown == all ? TrayText.Plural(all, "conversation", "conversations")
        : $"{shown} of {all} conversations";

    internal const string NoneTitle = "No conversations yet", NoneDetail = "Sessions you start with clauderoo show up here.";
    internal const string NoMatchTitle = "No matches", NoMatchDetail = "No conversation's prompt or folder matches.";

    /// <summary>On the table (A-23): nothing at all yet, or nothing that matches (with Clear search when there's a search).</summary>
    private void ShowEmptyState()
    {
        var none = _all.Count == 0;
        EmptyState.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = none ? NoneTitle : NoMatchTitle;
        EmptyIcon.Symbol = none ? Wpf.Ui.Controls.SymbolRegular.History24 : Wpf.Ui.Controls.SymbolRegular.Search24;
        EmptyDetail.Text = none ? NoneDetail
            : SearchBox.Text.Trim().Length > 0 ? NoMatchDetail : "None in this profile.";
        ClearSearchButton.Visibility = !none && SearchBox.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal string EmptyStateText => EmptyState.Visibility == Visibility.Visible ? EmptyTitle.Text : "";

    private void OnClearSearch(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = "";
        SearchBox.Focus();
    }

    private void OnSelection()
    {
        GoButton.IsEnabled = !_busy && Selected != null && _targets.Count > 0;
        // Until the user chooses, "Continue as" follows the selection: another profile than the one it's in.
        if (!_userPicked && Selected is { } c && ConversationPicker.DefaultTarget(_targets, c) is { } pick)
        {
            _filling = true;
            try { AsBox.SelectedItem = pick; }
            finally { _filling = false; }
        }
    }

    private async Task ContinueSelected()
    {
        if (_busy || Selected is not { } c || AsBox.SelectedItem is not ContinueTarget target) return;
        _busy = true;
        GoButton.IsEnabled = false;
        Cursor = System.Windows.Input.Cursors.Wait;
        SetStatus($"Copying the conversation to {target.Label}…", null);
        try
        {
            var outcome = await _s.ContinueConversation(c, target);
            SetStatus(ConversationPicker.ContinuedStatus(target, outcome), true);
        }
        catch (Exception e)
        {
            SetStatus(e.Message, false);
        }
        finally
        {
            _busy = false;
            if (!_gone)
            {
                ClearValue(CursorProperty);
                OnSelection();
            }
        }
    }

    /// <summary>
    /// The count, or what is happening: in the shell's footer, as every page's result (B-21); ok: false shows it as an
    /// error there. On its own (tests) the page only keeps it (<see cref="Status"/>). Passive: the count and the loading
    /// note, which leave a pending Undo in the footer alone (opening the page mustn't end the offer).
    /// </summary>
    private void SetStatus(string text, bool? ok, bool passive = false)
    {
        if (_gone) return;
        Status = text;
        StatusOk = ok;
        PageResult.Show(_s, this, null, text, problems: ok == false, passive: passive);
    }

    // When and Profile keep their widths; Folder takes a third of what's left (120 to 200), First prompt the rest, so
    // the table fits the card down to the window's minimum width (no clipped header, no horizontal scroll bar).
    private void FitColumns()
    {
        if (List.View is not GridView { Columns.Count: 4 } grid) return;
        // The card's padding and the scroll bar: a little room, so no horizontal scroll bar appears.
        var rest = Math.Max(0, List.ActualWidth - 24 - grid.Columns[0].Width - grid.Columns[1].Width);
        grid.Columns[2].Width = Math.Clamp(rest / 3, 120, 200);
        grid.Columns[3].Width = Math.Max(80, rest - grid.Columns[2].Width);
    }

    // ---------- events ----------

    private void OnSearchChanged(object sender, TextChangedEventArgs e) { if (IsInitialized) ApplyFilter(); }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) { if (!_filling && IsInitialized) ApplyFilter(); }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_filling && IsInitialized) OnSelection(); }

    // Only a choice of the user's (not the code filling or following the selection) stops "Continue as" following.
    private void OnAsChanged(object sender, SelectionChangedEventArgs e) { if (!_filling && IsInitialized) _userPicked = true; }

    private void OnListSizeChanged(object sender, SizeChangedEventArgs e) => FitColumns();

    private async void OnGo(object sender, RoutedEventArgs e) => await ContinueSelected();

    private async void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only a row: a double click on the header or the empty part of the list does nothing.
        if (FindRow(e.OriginalSource as DependencyObject) != null) await ContinueSelected();
    }

    private static System.Windows.Controls.ListViewItem? FindRow(DependencyObject? d)
    {
        while (d != null && d is not System.Windows.Controls.ListViewItem) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        return d as System.Windows.Controls.ListViewItem;
    }

    // Enter in the search box or on the list continues the selected conversation (the shell would otherwise treat it
    // as a save, and there is nothing to save).
    private async void OnEnterContinues(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        await ContinueSelected();
    }
}
