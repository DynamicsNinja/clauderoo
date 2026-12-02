using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Clauderoo.Core;
using WpfButton = System.Windows.Controls.Button;
using WpfControls = System.Windows.Controls;
using Point = System.Windows.Point;

namespace Clauderoo.Tray;

/// <summary>
/// A themed list of check rows (see CheckRowList.xaml). While a check runs (<c>live</c>) the rows stay in check order,
/// each filling in where it is; finished, problems come first and the passed checks fold into one "N checks passed" row
/// that opens on click. A row's technical detail is behind its own "Show details" link. The height follows the content
/// up to <see cref="MaxContentHeight"/>, then it scrolls. Each row's accessible name, and Copy (Ctrl+C or the context
/// menu), is the CLI line from <see cref="CheckItemFormatter"/>.
/// <para>It takes its rows by push: call <c>SetItems(model)</c> (or <c>SetItems(items, live)</c>) whenever the model
/// changes; it does not bind.</para>
/// </summary>
internal partial class CheckRowList : WpfControls.UserControl
{
    private readonly ObservableCollection<CheckRow> _rows = [];
    private List<CheckItem> _items = [];
    private bool _live;
    private bool _okExpanded;
    // Set once the user scrolls during a live check: from then on the list stays where they put it instead of
    // following the rows still running. Cleared when the next check starts.
    private bool _userScrolled;
    private bool _followQueued;

    public CheckRowList()
    {
        InitializeComponent();
        Rows.ItemsSource = _rows;
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, _) => CopyAll()));
        Scroller.PreviewMouseWheel += (_, _) => _userScrolled = true;
        Scroller.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End) _userScrolled = true;
        };
        // The scroll bar (thumb or track) is the user's too; the rows' own buttons aren't.
        Scroller.PreviewMouseLeftButtonDown += (_, e) =>
        {
            for (var d = e.OriginalSource as DependencyObject; d != null && d != Scroller; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
                if (d is WpfControls.Primitives.ScrollBar) { _userScrolled = true; break; }
        };
    }

    /// <summary>The height cap in device-independent pixels; infinite lets the list take what its parent gives it.</summary>
    public double MaxContentHeight
    {
        get => Scroller.MaxHeight;
        set => Scroller.MaxHeight = value;
    }

    public int Count => _items.Count;

    /// <summary>Shows what a running check has so far (<see cref="CheckProgressModel.Rows"/>), in check order.</summary>
    public void SetItems(CheckProgressModel model) => SetItems(model.Rows, live: true);

    /// <param name="live">
    /// A check still running: rows stay in check order (each fills in where it is) and passed checks aren't folded.
    /// Otherwise problems come first and passed checks fold into one row.
    /// </param>
    public void SetItems(IEnumerable<CheckItem> items, bool live = false)
    {
        var list = items.ToList();
        if (live && _live)
        {
            _items = list;
            if (!UpdateInPlace(list)) Rebuild(); // a row filled in: keep focus and open details
        }
        else if (live != _live || !list.SequenceEqual(_items))
        {
            if (live && !_live) _userScrolled = false; // a new check starts: follow its progress again
            var finished = _live && !live;
            _live = live;
            // Stable sort: keeps the check order within a status.
            _items = live ? list : list.OrderBy(i => Rank(i.Status)).ToList();
            _okExpanded = false;
            Rebuild();
            if (finished) Scroller.ScrollToTop(); // the finished list starts at the top (problems first)
        }
        if (_live && !_userScrolled) QueueFollow();
    }

    private static int Rank(CheckStatus s) => s switch
    {
        CheckStatus.Fail => 0,
        CheckStatus.Warn => 1,
        CheckStatus.Ok => 2,
        _ => 3,
    };

    // The same rows in the same order (a live check only fills them in): update the row objects, so nothing rebuilds.
    private bool UpdateInPlace(List<CheckItem> list)
    {
        if (list.Count != _rows.Count || _rows.Any(r => r.IsSummary)) return false;
        for (var i = 0; i < list.Count; i++)
            if (_rows[i].Item?.Key != list[i].Key || list[i].Key == null) return false;
        for (var i = 0; i < list.Count; i++)
            if (_rows[i].Item != list[i]) _rows[i].Item = list[i];
        return true;
    }

    private void Rebuild()
    {
        _rows.Clear();
        if (_live)
        {
            foreach (var i in _items) _rows.Add(new CheckRow(i));
            return;
        }
        var fails = _items.Where(i => i.Status is CheckStatus.Fail or CheckStatus.Warn).ToList();
        var oks = _items.Where(i => i.Status == CheckStatus.Ok).ToList();
        var rest = _items.Where(i => i.Status is not (CheckStatus.Fail or CheckStatus.Warn or CheckStatus.Ok)).ToList();
        foreach (var i in fails) _rows.Add(new CheckRow(i));
        if (oks.Count >= 2) _rows.Add(new CheckRow(oks.Count)); // its passed checks follow when it is opened
        else foreach (var i in oks) _rows.Add(new CheckRow(i));
        foreach (var i in rest) _rows.Add(new CheckRow(i));
    }

    // The summary row opens or folds the passed checks right under it; the row itself stays, with its focus.
    private void OnToggleSummary(object sender, RoutedEventArgs e)
    {
        if (((WpfButton)sender).DataContext is not CheckRow { IsSummary: true } summary) return;
        _okExpanded = !_okExpanded;
        summary.Expanded = _okExpanded;
        var at = _rows.IndexOf(summary);
        if (_okExpanded)
        {
            foreach (var i in _items.Where(i => i.Status == CheckStatus.Ok)) _rows.Insert(++at, new CheckRow(i));
        }
        else
        {
            while (at + 1 < _rows.Count && _rows[at + 1].Item is { Status: CheckStatus.Ok }) _rows.RemoveAt(at + 1);
        }
    }

    private void OnToggleDetail(object sender, RoutedEventArgs e)
    {
        if (((WpfButton)sender).DataContext is CheckRow row) row.DetailOpen = !row.DetailOpen;
    }

    private void OnCopyClick(object sender, RoutedEventArgs e) => CopyAll();

    /// <summary>All results as CLI lines (with details), for the clipboard.</summary>
    public string ResultsText => string.Join(Environment.NewLine, _items.Select(CheckItemFormatter.Format));

    public void CopyAll()
    {
        if (_items.Count == 0) return;
        try { System.Windows.Clipboard.SetText(ResultsText); }
        catch (ExternalException) { /* clipboard busy: nothing to do */ }
    }

    // While a check runs, scrolls (as little as needed) so the rows still checking are on screen, finished rows above
    // them giving way first.
    private void QueueFollow()
    {
        if (_followQueued) return;
        _followQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _followQueued = false;
            if (_live && !_userScrolled) KeepWaitingRowsInView();
        });
    }

    private void KeepWaitingRowsInView()
    {
        Scroller.UpdateLayout();
        var waiting = _rows.Where(r => r.Item?.Status is CheckStatus.Pending or CheckStatus.Running).ToList();
        if (waiting.Count == 0) return;
        if (Rows.ItemContainerGenerator.ContainerFromItem(waiting[0]) is not FrameworkElement first ||
            Rows.ItemContainerGenerator.ContainerFromItem(waiting[^1]) is not FrameworkElement last) return;
        var view = Scroller.ViewportHeight;
        var firstTop = first.TransformToAncestor(Rows).Transform(new Point(0, 0)).Y;
        var lastBottom = last.TransformToAncestor(Rows).Transform(new Point(0, last.ActualHeight)).Y;
        var offset = Scroller.VerticalOffset;
        var want = Math.Clamp(lastBottom - view, 0, firstTop);
        if (offset < want) Scroller.ScrollToVerticalOffset(want);
        else if (offset > firstTop) Scroller.ScrollToVerticalOffset(firstTop);
    }

    // ---- for tests ----

    /// <summary>Current scroll offset (0 = top).</summary>
    internal double ScrollOffset => Scroller.VerticalOffset;

    /// <summary>Scrolls by <paramref name="amount"/> on the user's behalf (wheel); stops the live follow.</summary>
    internal void UserScrollBy(double amount)
    {
        _userScrolled = true;
        Scroller.ScrollToVerticalOffset(Math.Clamp(Scroller.VerticalOffset + amount, 0, Scroller.ScrollableHeight));
        Scroller.UpdateLayout();
    }

    /// <summary>The rows as shown, in order.</summary>
    internal IReadOnlyList<CheckRow> RowsForTest => _rows;

    internal void ToggleSummaryForTest() => OnToggleSummary(
        new WpfButton { DataContext = _rows.First(r => r.IsSummary) }, new RoutedEventArgs());
}
