using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Clauderoo.Core;
using Clauderoo.Tray.Themed;

namespace Clauderoo.Tray;

/// <summary>
/// The Environment tab: a profile's extra environment variables as a name and value table. It's an
/// <see cref="IShellPage"/>: dirty while the rows differ from what's saved, with the shell's Save and Revert.
/// Everything the old Profiles window's tab did is kept: the validation and its messages (<see cref="EnvTableModel"/>),
/// the save through the write gate (<c>ProfileManager.ReplaceEnv</c>), the report with problems, and that a failed
/// save keeps the rows. Enter in the table moves down a row and stays in the table: the shell's Enter-saves leaves it alone.
/// </summary>
internal partial class EnvironmentPage : System.Windows.Controls.UserControl, IShellPage
{
    private readonly ShellServices _s;
    private readonly EnvTableModel _model = new();
    private string? _name;
    private bool _editable;
    private bool _editing;
    private bool _lastDirty;

    public EnvironmentPage(ShellServices services)
    {
        _s = services;
        InitializeComponent();
        HintText.Text = EnvTableModel.Hint;
        WarningText.Text = EnvTableModel.PlainTextWarning;
        Table.ItemsSource = _model.Rows;
        _model.Changed += OnModelChanged;
    }

    /// <summary>Shows a failure; tests replace it.</summary>
    internal Action<string> ShowError { get; set; } = text =>
        Clauderoo.Tray.Themed.Message.Show(null, text, "clauderoo", MessageBoxButton.OK, MessageBoxImage.Warning);

    /// <summary>The table, for tests.</summary>
    internal System.Windows.Controls.DataGrid TableForTest => Table;

    internal EnvTableModel Model => _model;

    internal string ErrorLine => ErrorText.Text;
    internal string ResultLine => ResultText.Text;

    // ---------- IShellPage ----------

    public string Title => "Environment";

    public bool IsDirty => _editable && _model.IsDirty;

    /// <summary>The variables save through the footer (home has none of its own).</summary>
    public bool HasFooterSave => _editable;

    public event Action? DirtyChanged;

    public void Load(string? profile)
    {
        _name = profile;
        ClearResult();
        ErrorText.Text = "";
        ErrorIcon.Visibility = Visibility.Collapsed;
        try
        {
            var info = profile == null ? null : _s.Pm.List().FirstOrDefault(p => p.Name == profile);
            _editable = info is { IsHome: false };
            if (_editable) _model.Load(_s.Pm.GetEnv(info!.Name));
            else _model.Load([]);
            Show(info);
        }
        catch (Exception e)
        {
            _editable = false;
            _model.Load([]);
            Show(null);
            ShowError(e.Message);
        }
    }

    private void Show(ProfileInfo? info)
    {
        var home = info is { IsHome: true };
        TableBorder.Visibility = _editable ? Visibility.Visible : Visibility.Collapsed;
        HintText.Visibility = WarningText.Visibility = _editable ? Visibility.Visible : Visibility.Collapsed;
        HomeText.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        UpdateRemoveButton();
        if (home)
            HomeText.Text = $"{info!.Name} is your home profile: it has no environment variables of its own here. " +
                            "Set them in your own Claude setup.";
    }

    public void Revert()
    {
        Table.CancelEdit();
        _model.Revert();
        ClearResult();
        Check();
    }

    public bool Save()
    {
        if (_name is not { } name || !_editable) return true;
        Table.CommitEdit(DataGridEditingUnit.Row, true);
        _model.TrimBlanks();
        ClearResult();

        // Validate before the write, so a failure changes nothing. The messages are inline already.
        if (Check() != null)
        {
            SetResult("Not saved: fix the fields marked above first.", failed: true);
            return false;
        }

        var env = _model.ToDictionary();
        SyncReport report;
        try { report = _s.Write(() => _s.Pm.ReplaceEnv(name, env)); }
        catch (Exception e) // file and sync errors too, not only ClauderooException
        {
            ShowError(e.Message);
            return false; // the rows stay, to fix and retry
        }

        Load(name); // what's saved now, as the old Reload(name)
        var titles = TrayText.ProblemTitles(report.Problems);
        var lines = new List<string> { titles.Count > 0 ? "Saved, with problems:" : "Saved." };
        lines.AddRange(report.Notices.Distinct());
        lines.AddRange(titles);
        var link = titles.Count > 0 ? _s.ShowProblems : null;
        ProblemsLink.Visibility = link != null ? Visibility.Visible : Visibility.Collapsed;
        SetResult(string.Join(Environment.NewLine, lines), failed: titles.Count > 0, link);
        return true;
    }

    // ---------- the rows ----------

    // "Remove variable" only with the table shown and a variable in it (the empty last row can't be removed).
    private void UpdateRemoveButton()
    {
        var any = _model.Rows.Any(r => r.IsRemovable);
        RemoveButton.Visibility = _editable && any ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Visibility = _editable && !any ? Visibility.Visible : Visibility.Collapsed; // B-23
    }

    internal bool EmptyHintShown => EmptyHint.Visibility == Visibility.Visible;

    private void OnModelChanged()
    {
        Check();
        UpdateRemoveButton();
        // Only when it changed: the shell re-reads its footer on it (and Load fires this while it's still hooking up).
        var dirty = IsDirty;
        if (dirty == _lastDirty) return;
        _lastDirty = dirty;
        DirtyChanged?.Invoke();
    }

    // Validates and shows the first problem under the table (as the old tab); the rows with a bad name are marked.
    private string? Check()
    {
        var first = _editable ? _model.Validate() : null;
        ErrorText.Text = first ?? "";
        ErrorIcon.Visibility = first == null ? Visibility.Collapsed : Visibility.Visible;
        return first;
    }

    private void SetResult(string text, bool failed, Action? link = null)
    {
        ResultText.Text = text;
        ResultText.SetResourceReference(TextBlock.ForegroundProperty, failed ? "Bad" : "Tx");
        // Hosted, the result and its Open Problems… are the shell footer's (B-21).
        if (PageResult.Show(_s, this, ResultText, text, failed, link)) ProblemsLink.Visibility = Visibility.Collapsed;
    }

    private void ClearResult()
    {
        ProblemsLink.Visibility = Visibility.Collapsed;
        SetResult("", failed: false);
    }

    private void OnRemoveRow(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is EnvRow row) RemoveRow(row);
    }

    // The old "Remove variable" button: the rows of the selected cells, or of the current one.
    private void OnRemoveSelected(object sender, RoutedEventArgs e) => RemoveSelected();

    internal void RemoveSelected()
    {
        var rows = Table.SelectedCells.Select(c => c.Item).OfType<EnvRow>().Where(r => r.IsRemovable).Distinct().ToList();
        if (rows.Count == 0 && Table.CurrentItem is EnvRow { IsRemovable: true } cur) rows.Add(cur);
        if (rows.Count == 0) return;
        Table.CancelEdit();
        foreach (var r in rows) _model.Remove(r);
        ClearResult();
    }

    internal System.Windows.Controls.Button RemoveButtonForTest => RemoveButton;

    private void RemoveRow(EnvRow row)
    {
        Table.CancelEdit();
        _model.Remove(row);
        ClearResult();
    }

    private void OnOpenProblems(object sender, RoutedEventArgs e) => _s.ShowProblems?.Invoke();

    // ---------- keys and editing ----------

    // A click puts the cell in edit at once (a table of text boxes, not a grid to select in).
    private void OnTableClick(object sender, MouseButtonEventArgs e)
    {
        if (FindParent<System.Windows.Controls.DataGridCell>(e.OriginalSource as DependencyObject) is not { IsEditing: false, IsReadOnly: false } cell) return;
        if (e.OriginalSource is DependencyObject src && FindParent<System.Windows.Controls.Button>(src) != null) return;
        cell.Focus();
        Table.CurrentCell = new System.Windows.Controls.DataGridCellInfo(cell);
        Table.BeginEdit();
    }

    private void OnBeginningEdit(object sender, DataGridBeginningEditEventArgs e) => _editing = true;

    private void OnCellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        _editing = false;
        // Cleared rows go once the edit has ended (not under the caret).
        Dispatcher.BeginInvoke(() => _model.TrimBlanks(), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void OnTableKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // Delete removes the row of the cell, when no cell is being typed in (the ✕ is for the mouse).
        if (e.Key == Key.Delete && !_editing && Table.CurrentItem is EnvRow { IsRemovable: true })
        {
            RemoveSelected();
            e.Handled = true;
        }
    }

    private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }
}
