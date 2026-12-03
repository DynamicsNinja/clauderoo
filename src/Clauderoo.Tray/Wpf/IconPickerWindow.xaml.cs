using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using ListBox = System.Windows.Controls.ListBox;
using ListBoxItem = System.Windows.Controls.ListBoxItem;

namespace Clauderoo.Tray;

/// <summary>
/// More icons…: every Fluent System Icon (<see cref="FluentIcons.All"/>, one size per name), filtered by the search box
/// as you type, in a virtualised grid. The search keeps the keyboard: Down goes into the grid, where the arrows, Home,
/// End and Page Up/Down move, typing goes back to the search, and Up from the first row returns to it. Enter or a
/// double-click chooses, Esc cancels. <see cref="Ask"/> returns the chosen icon.
/// </summary>
internal partial class IconPickerWindow : ClauderooWindow
{
    private const double CellPitch = 48; // a cell's 44 and its 4 px gap (IconCell)

    private IReadOnlyList<FluentIcon> _shown = [];
    private bool _modal;

    /// <summary>Has a screen reader read the count after a search (a test replaces it).</summary>
    internal Action<UIElement> Announce { get; set; } = FieldMessage.Announce;

    /// <summary>The icon chosen with Choose, Enter or a double-click; null until then (and on Cancel).</summary>
    internal FluentIcon? Chosen { get; private set; }

    internal IconPickerWindow(string? current = null)
    {
        InitializeComponent();
        SearchBox.TextChanged += (_, _) => Filter();
        SearchBox.PreviewKeyDown += OnSearchKey;
        IconList.PreviewKeyDown += OnListKey;
        IconList.PreviewTextInput += OnListText;
        IconList.SelectionChanged += (_, _) => ShowName();
        // The footer names the icon under the pointer, and the chosen one again when the pointer leaves.
        IconList.MouseMove += (_, e) => ShowName((ItemUnder(e.OriginalSource as DependencyObject)?.DataContext as FluentIcon) ?? Selected);
        IconList.MouseLeave += (_, _) => ShowName();
        IconList.MouseDoubleClick += (_, e) =>
        {
            if (ItemUnder(e.OriginalSource as DependencyObject) is { } item) { IconList.SelectedItem = item.DataContext; Choose(); }
        };
        ChooseButton.Click += (_, _) => Choose();
        CancelButton.Click += (_, _) => { if (!_modal) Close(); }; // modal, IsCancel closes it
        Filter();
        if (current is not null && FluentIcons.TryGet(current, out var icon))
        {
            IconList.SelectedItem = icon;
            Loaded += (_, _) => Dispatcher.BeginInvoke(() => IconList.ScrollIntoView(icon), System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    /// <summary>Shows the picker over <paramref name="owner"/>; the chosen icon, or null on Cancel.</summary>
    public static FluentIcon? Ask(Window owner, string? current)
    {
        var w = new IconPickerWindow(current) { _modal = true };
        return WpfHost.ShowDialog(w, new System.Windows.Interop.WindowInteropHelper(owner).Handle) == true ? w.Chosen : null;
    }

    private FluentIcon? Selected => IconList.SelectedItem as FluentIcon;

    private void Filter()
    {
        var keep = Selected;
        _shown = FluentIcons.Search(SearchBox.Text);
        IconList.ItemsSource = _shown;
        var all = FluentIcons.All.Count;
        var before = CountText.Text;
        CountText.Text = SearchBox.Text.Trim().Length == 0
            ? $"{all.ToString("N0", CultureInfo.CurrentCulture)} icons"
            : _shown.Count == 1 ? "1 icon matches" : $"{_shown.Count.ToString("N0", CultureInfo.CurrentCulture)} icons match";
        if (before.Length > 0 && CountText.Text != before) Announce(CountText); // a polite live region: say the new count
        EmptyState.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ChooseButton.IsEnabled = _shown.Count > 0;
        // The best match is chosen, so Enter takes it; with no search, the one chosen before stays.
        IconList.SelectedItem = SearchBox.Text.Trim().Length == 0 && keep is not null && _shown.Contains(keep) ? keep : _shown.FirstOrDefault();
        if (IconList.SelectedItem is { } first) IconList.ScrollIntoView(first);
        ShowName();
    }

    private void ShowName() => ShowName(Selected);

    private void ShowName(FluentIcon? icon)
    {
        NameText.Text = icon?.Name ?? "";
        NameIcon.Symbol = icon?.Symbol ?? Wpf.Ui.Controls.SymbolRegular.Empty;
        NameIcon.Visibility = icon is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Choose()
    {
        if (Selected is not { } icon) return;
        Chosen = icon;
        if (_modal) DialogResult = true; // closes it
        else Close();
    }

    // ---------- keyboard ----------

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Down or Key.PageDown && _shown.Count > 0)
        {
            FocusSelected();
            e.Handled = true;
        }
    }

    private void OnListKey(object sender, KeyEventArgs e)
    {
        var columns = Columns();
        var rows = Math.Max(1, (int)(Viewport()?.ViewportHeight / CellPitch ?? 1));
        var index = IconList.SelectedIndex < 0 ? 0 : IconList.SelectedIndex;
        int? to = e.Key switch
        {
            Key.Left => index - 1,
            Key.Right => index + 1,
            Key.Up => index - columns,
            Key.Down => index + columns,
            Key.PageUp => index - columns * rows,
            Key.PageDown => index + columns * rows,
            Key.Home => 0,
            Key.End => _shown.Count - 1,
            Key.Back => -2, // back to the search, deleting there
            _ => null,
        };
        if (to is null) return;
        e.Handled = true;
        if (to == -2)
        {
            BackToSearch();
            if (SearchBox.Text.Length > 0) SearchBox.Text = SearchBox.Text[..^1];
            SearchBox.CaretIndex = SearchBox.Text.Length;
            return;
        }
        if (e.Key == Key.Up && index < columns) { BackToSearch(); return; } // the first row: back to the search
        IconList.SelectedIndex = Math.Clamp(to.Value, 0, _shown.Count - 1);
        FocusSelected();
    }

    // Typing in the grid goes on in the search box.
    private void OnListText(object sender, TextCompositionEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text) || e.Text.Any(char.IsControl)) return;
        BackToSearch();
        SearchBox.Text += e.Text;
        SearchBox.CaretIndex = SearchBox.Text.Length;
        e.Handled = true;
    }

    private void BackToSearch()
    {
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
    }

    private void FocusSelected()
    {
        if (IconList.SelectedIndex < 0 && _shown.Count > 0) IconList.SelectedIndex = 0;
        if (Selected is not { } icon) return;
        IconList.ScrollIntoView(icon);
        IconList.UpdateLayout();
        if (IconList.ItemContainerGenerator.ContainerFromItem(icon) is ListBoxItem item)
        {
            item.Focus();
            Keyboard.Focus(item);
        }
    }

    /// <summary>Icons per row: what the grid's width holds (at least one).</summary>
    private int Columns() => Math.Max(1, (int)((Viewport()?.ViewportWidth ?? IconList.ActualWidth) / CellPitch));

    private ScrollViewer? Viewport() => Find<ScrollViewer>(IconList);

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) return t;
            if (Find<T>(child) is { } found) return found;
        }
        return null;
    }

    private ListBoxItem? ItemUnder(DependencyObject? d)
    {
        for (; d != null && d != IconList; d = VisualTreeHelper.GetParent(d))
            if (d is ListBoxItem item) return item;
        return null;
    }

    // Test accessors.
    internal string SearchForTest { get => SearchBox.Text; set => SearchBox.Text = value; }
    internal IReadOnlyList<FluentIcon> ShownForTest => _shown;
    internal FluentIcon? SelectedForTest => Selected;
    internal int ColumnsForTest => Columns();
    internal string CountForTest => CountText.Text;
    internal string NameForTest => NameText.Text;
    internal bool EmptyVisibleForTest => EmptyState.Visibility == Visibility.Visible;
    internal ListBox ListForTest => IconList;
    internal System.Windows.Controls.TextBox SearchBoxForTest => SearchBox;
    internal void ChooseForTest() => Choose();
}
