using System.Windows;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>One entry of the picker: ticked means shared, unticked means left out.</summary>
internal sealed class PickerEntry(string name, string text, bool isChecked)
{
    /// <summary>The entry's real name (what is stored as left out).</summary>
    public string Name { get; } = name;

    /// <summary>What the list shows: the name, or "name  (not in home)".</summary>
    public string Text { get; } = text;

    public bool IsChecked { get; set; } = isChecked;
}

/// <summary>Ticks for what's shared, unticked for what's left out. Returns the left-out entries, or null on Cancel.</summary>
internal partial class ExclusionPicker : ClauderooWindow
{
    private readonly List<PickerEntry> _entries = [];

    private ExclusionPicker(string help, string item, IReadOnlyList<string> inHome, IReadOnlyList<string> excluded)
    {
        InitializeComponent();
        Title = Bar.Title = $"Choose what's shared: {item}";
        System.Windows.Automation.AutomationProperties.SetName(Entries, item);

        var cmp = SharedItems.EntryComparer(item);
        foreach (var n in inHome) _entries.Add(new PickerEntry(n, n, !excluded.Contains(n, cmp)));
        // Left-out entries home doesn't have (any more): shown so they can be shared again.
        foreach (var n in excluded.Where(x => !inHome.Contains(x, cmp))) _entries.Add(new PickerEntry(n, $"{n}  (not in home)", false));
        Entries.ItemsSource = _entries;

        Help.Text = help;
        Help.Visibility = string.IsNullOrWhiteSpace(help) ? Visibility.Collapsed : Visibility.Visible;
        Empty.Text = $"Home has nothing in {item} yet.";
        Empty.Visibility = _entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        // Focus on open (C-06): the first check box, else OK.
        Loaded += (_, _) => { if (!Dialog.FocusFirst<System.Windows.Controls.CheckBox>(Entries)) OkButton.Focus(); };
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (_modal) DialogResult = true;
        else Close();
    }

    private bool _modal;

    /// <summary>The entries left unticked.</summary>
    internal List<string> Excluded => _entries.Where(e => !e.IsChecked).Select(e => e.Name).ToList();

    internal IReadOnlyList<PickerEntry> EntriesForTest => _entries;
    internal bool EmptyVisibleForTest => Empty.Visibility == Visibility.Visible;
    internal bool HelpVisibleForTest => Help.Visibility == Visibility.Visible;
    internal System.Windows.Controls.TextBlock EmptyForTest => Empty;

    internal static ExclusionPicker CreateForTest(string item, IReadOnlyList<string> inHome, IReadOnlyList<string> excluded) =>
        new("", item, inHome, excluded);

    public static List<string>? Ask(System.Windows.Forms.IWin32Window owner, string help, string item, IReadOnlyList<string> inHome,
        IReadOnlyList<string> excluded) => Ask(owner.Handle, help, item, inHome, excluded);

    /// <summary>The same, over a window given by its handle (the Sharing window, which is WPF).</summary>
    public static List<string>? Ask(IntPtr owner, string help, string item, IReadOnlyList<string> inHome,
        IReadOnlyList<string> excluded)
    {
        var dlg = new ExclusionPicker(help, item, inHome, excluded) { _modal = true };
        return WpfHost.ShowDialog(dlg, owner) == true ? dlg.Excluded : null;
    }
}
