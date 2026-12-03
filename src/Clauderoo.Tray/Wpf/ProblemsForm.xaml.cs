using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>What a Fix did: Ok (with a plain confirmation) or not (with what's still wrong).</summary>
internal sealed record FixOutcome(bool Ok, string Message);

/// <summary>One problem as the list shows it: a glyph (red when there is no fix, amber when there is), title, profile.</summary>
internal sealed record ProblemRow(Problem Problem)
{
    public bool Severe => TrayText.IsSevere(Problem);
    public Wpf.Ui.Controls.SymbolRegular Glyph => Severe ? StateSymbols.Error : StateSymbols.Warning; // as FieldMessage
    public string Title => Problem.Title;
    public string Profile => Problem.Profile;
}

/// <summary>
/// The current sync problems (kept by the tray until the next sync): a list of plain-language titles, one line saying
/// what the Fix button will do (or what to do instead), the original text behind "Show technical details".
/// </summary>
internal partial class ProblemsForm : ClauderooWindow
{
    private readonly Func<Problem, Task<FixOutcome>> _fix;
    private readonly Action _openProfiles;
    private readonly ObservableCollection<ProblemRow> _rows = [];
    private readonly List<string> _recent = [];
    private bool _showTechnical;
    private bool _updating;
    private bool _busy;
    private bool _disposed;
    private bool? _statusOk;

    public ProblemsForm(Func<Problem, Task<FixOutcome>> fix, Action openProfiles)
    {
        _fix = fix;
        _openProfiles = openProfiles;
        InitializeComponent();
        List.ItemsSource = _rows;
        Closed += (_, _) => _disposed = true;
        SetProblems([]);
        // Focus on open (C-06): the selected problem's row, else Close.
        Loaded += (_, _) =>
        {
            if (List.SelectedItem != null && List.ItemContainerGenerator.ContainerFromItem(List.SelectedItem) is System.Windows.Controls.ListViewItem row) row.Focus();
            else CloseButton.Focus();
        };
    }

    private Problem? Selected => ListCard.Visibility == Visibility.Visible && List.SelectedItem is ProblemRow r ? r.Problem : null;

    /// <summary>Shows <paramref name="problems"/>, keeping the selection on the same problem when it's still there.</summary>
    public void SetProblems(IReadOnlyList<Problem> problems)
    {
        var keep = Selected is { } sel ? TrayText.Key(sel) : null;
        _updating = true;
        try
        {
            _rows.Clear();
            foreach (var p in problems) _rows.Add(new ProblemRow(p));

            var any = problems.Count > 0;
            Title = any ? "Sync problems" : "Recent messages";
            Summary.Text = any
                ? $"{TrayText.Problems(problems.Count)} from the last sync. Select one to see what clauderoo can do."
                : "clauderoo checks your profiles every time Claude's settings change.";
            ShowEmpty(!any, StateSymbols.Success, "Ok", "No problems — every profile is in sync.");

            if (any)
            {
                var index = keep == null ? 0 : Math.Max(0, problems.ToList().FindIndex(p => TrayText.Key(p) == keep));
                List.SelectedItem = _rows[index];
            }
        }
        finally { _updating = false; }
        ShowSelected();
    }

    private const int RecentMax = 8;

    /// <summary>
    /// Adds to the "Recent messages" list: what clauderoo did or noticed without a balloon (at startup, or an error the
    /// balloon only summarised). The tray hands each line over once; the list lasts while the window is open.
    /// </summary>
    public void AddRecent(IEnumerable<string> lines)
    {
        _recent.AddRange(lines);
        if (_recent.Count > RecentMax) _recent.RemoveRange(0, _recent.Count - RecentMax);
        RecentPanel.Visibility = _recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentText.Text = string.Join(Environment.NewLine, _recent.Select(l => "• " + l));
    }

    /// <summary>The settings can't be loaded, so there's nothing to list: say so instead of "No problems".</summary>
    public void ShowConfigError(string headline)
    {
        _updating = true;
        _rows.Clear();
        _updating = false;
        Title = "Sync problems";
        Summary.Text = headline + ".";
        SetStatus(null, null);
        ShowEmpty(true, StateSymbols.Error, "Bad",
            "Problems can't be checked until this is sorted out. Click the clauderoo tray icon for options.");
        ShowSelected();
    }

    private void ShowEmpty(bool empty, Wpf.Ui.Controls.SymbolRegular glyph, string colourToken, string text)
    {
        ListCard.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        EmptyCard.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        EmptyGlyph.Symbol = glyph;
        EmptyGlyph.SetResourceReference(Wpf.Ui.Controls.IconElement.ForegroundProperty, colourToken);
        EmptyText.Text = text;
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating) SetStatus(null, false);
        ShowSelected();
    }

    private void OnListSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // The Problem column takes what the Profile column leaves.
        if (Columns.Columns.Count < 2) return;
        Columns.Columns[0].Width = Math.Max(120, List.ActualWidth - Columns.Columns[1].ActualWidth - 40);
    }

    private void ShowSelected()
    {
        var p = Selected;
        var has = p != null;
        Explain.Visibility = Actions.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        Explain.Text = p == null ? "" : TrayText.Explain(p);
        FixButton.Visibility = p?.Fix != null ? Visibility.Visible : Visibility.Collapsed;
        if (p?.Fix is { } fix) FixButton.Content = TrayText.FixLabel(fix).Replace('&', '_'); // WinForms access key to WPF's
        FixButton.IsEnabled = CopyButton.IsEnabled = !_busy;
        ToggleButton.Content = _showTechnical ? "Hide technical details" : "Show technical details";
        var technical = has && _showTechnical;
        DetailsPanel.Visibility = technical ? Visibility.Visible : Visibility.Collapsed;
        Details.Text = p?.Detail ?? "";
    }

    private async void OnFix(object sender, RoutedEventArgs e) => await FixSelected();

    private async Task FixSelected()
    {
        if (Selected is not { } p || _busy) return;
        _busy = true;
        Cursor = System.Windows.Input.Cursors.Wait;
        SetStatus("Fixing…", null);
        ShowSelected();
        try
        {
            var outcome = await _fix(p);
            SetStatus(outcome.Message, outcome.Ok);
        }
        catch (Exception e)
        {
            SetStatus("Couldn't fix it: " + e.Message, false);
        }
        finally
        {
            _busy = false;
            Cursor = null;
            if (!_disposed) ShowSelected();
        }
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } p) return;
        try { System.Windows.Clipboard.SetText(CopyText(p)); }
        catch (ExternalException) { /* clipboard busy: nothing to do */ }
    }

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        _showTechnical = !_showTechnical;
        ShowSelected();
    }

    private void OnManage(object sender, RoutedEventArgs e) => _openProfiles();

    /// <summary>The result line under the buttons; null hides it. ok: true green, false red, null neutral.</summary>
    private void SetStatus(string? text, bool? ok)
    {
        if (_disposed) return;
        _statusOk = ok;
        StatusText.Visibility = text != null ? Visibility.Visible : Visibility.Collapsed;
        FieldMessage.Show(StatusText, text, ok switch { true => FieldMessage.Success, false => FieldMessage.Error, _ => FieldMessage.Hint });
    }

    internal static string CopyText(Problem p) =>
        p.Title + (p.Profile.Length > 0 ? $"\r\nProfile: {p.Profile}" : "") + "\r\nWhat clauderoo saw:\r\n" + p.Detail;

    // Close and Esc: IsCancel only works for ShowDialog, and this window is shown modeless.
    private void OnClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape && !e.Handled)
        {
            e.Handled = true;
            Close();
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    // ---- what UiWindows asks of an open window ----

    /// <summary>Whether the window has been closed.</summary>
    public bool IsDisposed => _disposed;

    /// <summary>Whether the window is on screen (not closed or hidden).</summary>
    public bool Visible => IsVisible;

    /// <summary>Closes the window (when the tray goes).</summary>
    public void Dispose()
    {
        if (_disposed) return;
        try { Close(); }
        catch (InvalidOperationException) { /* already closing */ }
    }

    /// <summary>Shows the window, restoring and bringing it to the front.</summary>
    public void ShowAndActivate()
    {
        if (!IsVisible) WpfHost.ShowModeless(this);
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    // ---- for tests ----
    internal IReadOnlyList<string> TitlesForTest => _rows.Select(r => r.Title).ToList();
    internal IReadOnlyList<Wpf.Ui.Controls.SymbolRegular> GlyphsForTest => _rows.Select(r => r.Glyph).ToList();
    internal string SummaryForTest => Summary.Text;
    internal TextBlock SummaryBlockForTest => Summary;
    internal System.Windows.Controls.Button ManageButtonForTest => ManageButton;
    internal bool ListVisibleForTest => ListCard.Visibility == Visibility.Visible;
    internal bool EmptyVisibleForTest => EmptyCard.Visibility == Visibility.Visible;
    internal string EmptyTextForTest => EmptyText.Text;
    internal string ExplainForTest => Explain.Visibility == Visibility.Visible ? Explain.Text : "";
    internal bool ActionsVisibleForTest => Actions.Visibility == Visibility.Visible;
    internal (bool Visible, string Text, bool Enabled) FixForTest =>
        (FixButton.Visibility == Visibility.Visible, FixButton.Content as string ?? "", FixButton.IsEnabled);
    internal string StatusForTest => StatusText.Visibility == Visibility.Visible ? StatusText.Content as string ?? "" : "";
    internal bool? StatusOkForTest => _statusOk;
    internal bool DetailsVisibleForTest => DetailsPanel.Visibility == Visibility.Visible;
    internal string DetailsForTest => Details.Text;
    internal string ToggleTextForTest => (string)ToggleButton.Content;
    internal string RecentForTest => RecentPanel.Visibility == Visibility.Visible ? RecentText.Text : "";
    internal string? SelectedTitleForTest => Selected?.Title;
    internal void SelectForTest(int index) => List.SelectedItem = _rows[index];
    internal Task FixForTestAsync() => FixSelected();
    internal void ToggleForTest() => OnToggle(this, new RoutedEventArgs());
    internal void ManageForTest() => OnManage(this, new RoutedEventArgs());
}
