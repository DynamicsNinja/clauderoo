using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Clauderoo.Core;
using ThemedMessage = Clauderoo.Tray.Themed.Message;

namespace Clauderoo.Tray;

/// <summary>The dialog's text. Pure.</summary>
internal static class RemovedText
{
    public static string When(RemovedCopy c) => c.RemovedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);

    public static string Count(int n) => n == 1 ? "1 removed copy" : $"{n} removed copies";

    public static string Summary(IReadOnlyList<RemovedCopy> copies) =>
        copies.Count == 0
            ? "No removed profiles."
            : $"{Count(copies.Count)}, {RemovedProfiles.FormatSize(copies.Sum(c => c.Size))} in all.";

    public static string ConfirmDelete(IReadOnlyList<RemovedCopy> copies)
    {
        var nl = Environment.NewLine;
        var shown = copies.Take(8).Select(c => $"  {c.Name}, removed {When(c)} ({RemovedProfiles.FormatSize(c.Size)})");
        var more = copies.Count > 8 ? $"{nl}  …and {copies.Count - 8} more" : "";
        return $"Permanently delete {Count(copies.Count)} ({RemovedProfiles.FormatSize(copies.Sum(c => c.Size))})?{nl}{nl}" +
               string.Join(nl, shown) + more + $"{nl}{nl}" +
               "Their logins and conversations are deleted too. This can't be undone. Folders shared from your home " +
               "profile aren't touched.";
    }

    public static string Purged(PurgeResult r) =>
        $"Deleted {Count(r.Deleted.Count)}, freed {RemovedProfiles.FormatSize(r.Freed)}.";
}
/// <summary>One removed copy as the list shows it.</summary>
internal sealed record RemovedRow(RemovedCopy Copy)
{
    public string Name => Copy.Name;
    public string When => RemovedText.When(Copy);
    public string Size => RemovedProfiles.FormatSize(Copy.Size);
    public string Note => !Copy.CanRestore ? "isolated folder only" : Copy.IsolatedDir != null ? "with isolated folder" : "";
}

/// <summary>
/// Lists the removed copies in profiles\_removed, with Restore (the caller restores the chosen copy once the dialog
/// closes) and Delete permanently (junction-safe, see <see cref="ProfileManager.Purge"/>).
/// </summary>
internal partial class RemovedProfilesDialog : ClauderooWindow
{
    private readonly Func<IReadOnlyList<RemovedCopy>> _list;
    private readonly Func<IReadOnlyList<RemovedCopy>, Task<PurgeResult>> _purge;
    private readonly ObservableCollection<RemovedRow> _rows = [];
    private bool _busy;
    private bool _modal;
    private bool _closed;

    /// <summary>The copy the user chose to restore; the caller restores it.</summary>
    public RemovedCopy? ToRestore { get; private set; }

    private RemovedProfilesDialog(Func<IReadOnlyList<RemovedCopy>> list, Func<IReadOnlyList<RemovedCopy>, Task<PurgeResult>> purge)
    {
        _list = list;
        _purge = purge;
        InitializeComponent();
        List.ItemsSource = _rows;
        Closing += (_, e) => { if (_busy) e.Cancel = true; }; // a delete is running
        Closed += (_, _) => _closed = true;
        Loaded += (_, _) => LoadTask = LoadAsync();
        UpdateButtons();
    }

    private List<RemovedCopy> Selected() => List.SelectedItems.Cast<RemovedRow>().Select(r => r.Copy).ToList();

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only a double click on a row, not on the header or the empty part of the list.
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(List, d) is System.Windows.Controls.ListViewItem) RestoreSelected();
    }

    private void OnRestoreClick(object sender, RoutedEventArgs e) => RestoreSelected();
    private async void OnDeleteClick(object sender, RoutedEventArgs e) => await DeleteSelectedAsync();

    private void UpdateButtons()
    {
        var sel = Selected();
        RestoreButton.IsEnabled = !_busy && sel.Count == 1 && sel[0].CanRestore;
        DeleteButton.IsEnabled = !_busy && sel.Count > 0;
    }

    private async Task LoadAsync(string? message = null)
    {
        FieldMessage.Show(Summary, "Reading removed profiles…");
        IReadOnlyList<RemovedCopy> copies;
        try { copies = await Task.Run(_list); } // sizes walk the folders: off the UI thread
        catch (Exception e)
        {
            if (!_closed) FieldMessage.Show(Summary, $"Couldn't read the removed profiles: {e.Message}", FieldMessage.Error);
            return;
        }
        if (_closed) return;
        _rows.Clear();
        foreach (var c in copies) _rows.Add(new RemovedRow(c));
        FieldMessage.Show(Summary, message == null ? RemovedText.Summary(copies) : message + "  " + RemovedText.Summary(copies));
        UpdateButtons();
        // On open (C-06, C-27): the first row selected, so Restore and Delete are ready, and focused if the focus is still
        // on Close.
        if (_rows.Count > 0 && List.SelectedItems.Count == 0) List.SelectedIndex = 0;
        if (_rows.Count > 0 && CloseButton.IsKeyboardFocused)
        {
            List.UpdateLayout();
            if (List.ItemContainerGenerator.ContainerFromIndex(Math.Max(0, List.SelectedIndex)) is System.Windows.Controls.ListViewItem row) row.Focus();
        }
    }

    private void RestoreSelected()
    {
        var sel = Selected();
        if (_busy || sel.Count != 1 || !sel[0].CanRestore) return;
        ToRestore = sel[0];
        if (_modal) DialogResult = true;
        else Close();
    }

    private async Task DeleteSelectedAsync()
    {
        var sel = Selected();
        if (_busy || sel.Count == 0) return;
        if (!Confirm(RemovedText.ConfirmDelete(sel), "Delete permanently")) return;
        _busy = true;
        UpdateButtons();
        FieldMessage.Show(Summary, "Deleting…");
        PurgeResult result;
        try { result = await _purge(sel); }
        catch (Exception e)
        {
            _busy = false;
            if (_closed) return;
            Warn(e.Message);
            await LoadAsync();
            return;
        }
        _busy = false;
        if (_closed) return;
        if (result.Failed.Count > 0) Warn(string.Join(Environment.NewLine, result.Failed.Select(f => f.Message)));
        await LoadAsync(RemovedText.Purged(result));
    }

    // Delete or Cancel, with Cancel as the default (the delete can't be undone): a verb, not Yes / No (C-22).
    private bool Confirm(string text, string caption) =>
        ConfirmForTest?.Invoke(text, caption) ??
        ThemedMessage.Confirm(this, null, text, "_Delete", destructive: true, caption: caption);

    private void Warn(string text)
    {
        if (WarnForTest != null) WarnForTest(text);
        else ThemedMessage.Show(this, text, "clauderoo", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>
    /// Shows the dialog over <paramref name="owner"/>. <paramref name="list"/> runs on a worker thread;
    /// <paramref name="purge"/> must not block the UI thread. Returns the copy to restore, or null.
    /// </summary>
    public static RemovedCopy? Pick(System.Windows.Forms.IWin32Window owner, Func<IReadOnlyList<RemovedCopy>> list,
        Func<IReadOnlyList<RemovedCopy>, Task<PurgeResult>> purge)
    {
        var dlg = new RemovedProfilesDialog(list, purge) { _modal = true };
        return WpfHost.ShowDialog(dlg, owner.Handle) == true ? dlg.ToRestore : null;
    }

    // ---- for tests ----
    internal static RemovedProfilesDialog CreateForTest(Func<IReadOnlyList<RemovedCopy>> list,
        Func<IReadOnlyList<RemovedCopy>, Task<PurgeResult>> purge) => new(list, purge);
    internal Task? LoadTask { get; private set; }
    internal Func<string, string, bool>? ConfirmForTest { get; set; }
    internal Action<string>? WarnForTest { get; set; }
    internal IReadOnlyList<RemovedRow> RowsForTest => _rows;
    internal System.Windows.Controls.ListView ListForTest => List;
    internal string SummaryForTest => Summary.Content as string ?? "";
    internal void SelectForTest(params int[] indexes)
    {
        List.SelectedItems.Clear();
        foreach (var i in indexes) List.SelectedItems.Add(_rows[i]);
    }
    internal (bool Restore, bool Delete) ButtonsForTest => (RestoreButton.IsEnabled, DeleteButton.IsEnabled);
    internal void RestoreForTest() => RestoreSelected();
    internal Task DeleteForTest() => DeleteSelectedAsync();
}
