using System.ComponentModel;
using System.Windows;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>
/// One row of a <see cref="CheckRowList"/>: a check result (<see cref="Item"/>), or the "N checks passed" summary row
/// that folds the passed ones. Bound by the list's row template, so it tells the template what to show.
/// </summary>
internal sealed class CheckRow : INotifyPropertyChanged
{
    private CheckItem? _item;
    private bool _detailOpen;
    private bool _expanded;

    public CheckRow(CheckItem item) => _item = item;

    /// <summary>The summary row for <paramref name="okCount"/> passed checks.</summary>
    public CheckRow(int okCount) => OkCount = okCount;

    public event PropertyChangedEventHandler? PropertyChanged;

    public CheckItem? Item
    {
        get => _item;
        set { _item = value; Raise(); }
    }

    public int OkCount { get; }
    public bool IsSummary => _item == null;

    /// <summary>The summary row is open: the passed checks are listed under it.</summary>
    public bool Expanded
    {
        get => _expanded;
        set { _expanded = value; Raise(); }
    }

    /// <summary>The technical detail under this row is shown.</summary>
    public bool DetailOpen
    {
        get => _detailOpen;
        set { _detailOpen = value; Raise(); }
    }

    /// <summary>Ok, Warn, Fail, Wait (not decided yet) or Skip: the template colours the glyph by it.</summary>
    public string Kind => _item?.Status switch
    {
        null or CheckStatus.Ok => "Ok",
        CheckStatus.Warn => "Warn",
        CheckStatus.Fail => "Fail",
        CheckStatus.Pending or CheckStatus.Running => "Wait",
        _ => "Skip",
    };

    /// <summary>The state's symbol (<see cref="StateSymbols"/>), as the dialogs' state icons.</summary>
    public Wpf.Ui.Controls.SymbolRegular Glyph => Kind switch
    {
        "Ok" => StateSymbols.Success, "Warn" => StateSymbols.Warning, "Fail" => StateSymbols.Error, "Wait" => StateSymbols.Pending,
        _ => StateSymbols.Skipped,
    };

    public string Label => _item?.Label ?? "";
    public string Hint => _item?.Hint ?? "";
    public string Detail => _item?.Detail ?? "";
    public string SummaryText => OkCount == 1 ? "1 check passed" : $"{OkCount} checks passed";

    /// <summary>The summary's chevron after its text: down while open, right while folded.</summary>
    public Wpf.Ui.Controls.SymbolRegular Chevron =>
        _expanded ? Wpf.Ui.Controls.SymbolRegular.ChevronDown24 : Wpf.Ui.Controls.SymbolRegular.ChevronRight24;
    public string LinkText => _detailOpen ? "Hide details" : "Show details";

    public Visibility SummaryVisible => IsSummary ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ItemVisible => IsSummary ? Visibility.Collapsed : Visibility.Visible;
    public Visibility HintVisible => string.IsNullOrEmpty(Hint) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility LinkVisible => string.IsNullOrEmpty(Detail) ? Visibility.Collapsed : Visibility.Visible;
    public Visibility DetailVisible => _detailOpen && Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>What a screen reader says: the CLI line of the check, or the summary with its state.</summary>
    public string AccessName => _item is { } i
        ? CheckItemFormatter.Format(i)
        : SummaryText + (_expanded ? " (expanded)" : " (collapsed)");

    private void Raise() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
