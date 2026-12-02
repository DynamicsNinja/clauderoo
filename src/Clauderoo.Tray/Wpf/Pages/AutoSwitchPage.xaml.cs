using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Clauderoo.Core;
using ThemedMessage = Clauderoo.Tray.Themed.Message;
using WpfBrush = System.Windows.Media.Brush;

namespace Clauderoo.Tray;

/// <summary>
/// The Auto-switch app page, replacing the old dialog: the same on/off switch, threshold (6–100), ordered list with
/// ticks and Move up / Move down, and the same save (read, change and save inside the config lock, in the write gate;
/// then the tray decides again). The dialog's OK is Save and its Cancel is Revert (or leaving and answering No).
/// </summary>
internal partial class AutoSwitchPage : System.Windows.Controls.UserControl, IShellPage
{
    private readonly ShellServices _s;
    private AutoSwitchModel _m;
    private int _selected;
    private bool _filling;
    private readonly List<(Border Row, System.Windows.Controls.CheckBox Box)> _rows = [];

    public AutoSwitchPage(ShellServices services)
    {
        _s = services;
        _m = new AutoSwitchModel(new AutoSwitchSettings(), []);
        InitializeComponent();
    }

    /// <summary>Shows a failure; tests replace it.</summary>
    internal Action<string> ShowError { get; set; } = text =>
        ThemedMessage.Show(null, text, "clauderoo", MessageBoxButton.OK, MessageBoxImage.Warning);

    // ---------- IShellPage ----------

    public string Title => "Auto-switch";
    public bool IsDirty => _m.IsDirty;
    public event Action? DirtyChanged;

    public void Load(string? profile)
    {
        ResultText.Text = "";
        try
        {
            var cfg = _s.Pm.Config;
            var profiles = cfg.Profiles.Select(kv => (kv.Key, Providers.Of(kv.Value))).ToList();
            _m = new AutoSwitchModel(cfg.AutoSwitch ?? new AutoSwitchSettings(), profiles);
        }
        catch (Exception e)
        {
            _m = new AutoSwitchModel(new AutoSwitchSettings(), []);
            ShowError(e.Message);
        }
        Fill(0);
        ShowLastSwitch();
    }

    public bool Save()
    {
        var edited = _m.Build();
        if (edited == null)
        {
            ShowError(AutoSwitchModel.ThresholdProblem);
            ThresholdBox.Focus();
            return false;
        }
        try
        {
            ResultText.Text = "";
            _s.Write(() => ConfigStore.Update(_s.Pm.Paths, fresh =>
            {
                // Read again inside the config lock: the tray or the CLI may have changed it meanwhile.
                edited.Extra = fresh.AutoSwitch?.Extra; // fields this version doesn't know survive the save
                fresh.AutoSwitch = edited;
            }));
        }
        catch (Exception e)
        {
            ShowError(e.Message);
            return false;
        }
        _m.Accept(edited);
        SyncFromModel();
        ResultText.Text = TrayText.AutoSwitchSummary(edited);
        try { _s.AutoSwitchChanged?.Invoke(); }
        catch (Exception e) { ShowError(e.Message); }
        _s.ProfilesChanged();
        DirtyChanged?.Invoke();
        return true;
    }

    public void Revert()
    {
        _m.Revert();
        ResultText.Text = "";
        Fill(_selected);
        DirtyChanged?.Invoke();
    }

    // ---------- the controls ----------

    /// <summary>The "Last switch" line, only when the engine has recorded one (autoswitch.json).</summary>
    private void ShowLastSwitch()
    {
        try
        {
            var state = new AutoSwitchStore(_s.Pm.Paths).Load();
            if (state.LastSwitch is { } at)
            {
                var from = string.IsNullOrEmpty(state.SwitchedFrom) ? "" : $" away from {state.SwitchedFrom}";
                LastSwitchText.Text = $"Last switch:{from} at {at.ToLocalTime():g}.";
                LastSwitchText.Visibility = Visibility.Visible;
                return;
            }
        }
        catch (Exception) { /* no state to show */ }
        LastSwitchText.Visibility = Visibility.Collapsed;
    }

    private void SyncFromModel()
    {
        _filling = true;
        try
        {
            EnabledSwitch.IsChecked = _m.Enabled;
            ThresholdBox.Text = _m.ThresholdText;
        }
        finally { _filling = false; }
    }

    private void Fill(int select)
    {
        SyncFromModel();
        _selected = _m.Items.Count == 0 ? -1 : Math.Clamp(select, 0, _m.Items.Count - 1);
        BuildRows();
        UpdateMoveButtons();
    }

    private void BuildRows()
    {
        OrderPanel.Children.Clear();
        _rows.Clear();
        for (var i = 0; i < _m.Items.Count; i++)
        {
            var index = i;
            var (name, on) = _m.Items[i];
            var avatar = new ContentControl { Style = (Style)FindResource("Avatar"), Content = name, Margin = new Thickness(0, 0, 10, 0) };
            avatar.Background = ProfileColors.Brush(name);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new System.Windows.Controls.TextBlock { Text = name, Foreground = (WpfBrush)FindResource("Strong") });
            text.Children.Add(new System.Windows.Controls.TextBlock { Text = _m.Provider(name), FontSize = 11.5, Foreground = (WpfBrush)FindResource("Sub") });
            var box = new System.Windows.Controls.CheckBox
            {
                Content = text, IsChecked = on, VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch, MinWidth = 0,
            };
            System.Windows.Automation.AutomationProperties.SetName(box, _m.Display(name));
            box.Checked += (_, _) => OnTick(index, true);
            box.Unchecked += (_, _) => OnTick(index, false);
            box.GotKeyboardFocus += (_, _) => Select(index);
            var dock = new DockPanel();
            DockPanel.SetDock(avatar, Dock.Left);
            dock.Children.Add(avatar);
            dock.Children.Add(box);
            var row = new Border { Style = (Style)FindResource("SettingRow"), Padding = new Thickness(12, 6, 12, 6), MinHeight = 0, Child = dock };
            row.MouseLeftButtonDown += (_, _) => Select(index);
            OrderPanel.Children.Add(row);
            _rows.Add((row, box));
        }
        OrderLabel.Target = _rows.Count > 0 ? _rows[0].Box : null;
        ShowSelection();
    }

    private void ShowSelection()
    {
        for (var i = 0; i < _rows.Count; i++)
            _rows[i].Row.SetResourceReference(Border.BorderBrushProperty, i == _selected ? "Acc" : "Bd");
    }

    private void Select(int index)
    {
        if (index == _selected) return;
        _selected = index;
        ShowSelection();
        UpdateMoveButtons();
    }

    private void UpdateMoveButtons()
    {
        UpButton.IsEnabled = _selected > 0;
        DownButton.IsEnabled = _selected >= 0 && _selected < _m.Items.Count - 1;
    }

    private void OnMove(int delta)
    {
        if (_selected < 0) return;
        var to = _m.Move(_selected, delta);
        Fill(to);
        _rows[to].Box.Focus();
        DirtyChanged?.Invoke();
    }

    private void OnMoveUp(object sender, RoutedEventArgs e) => OnMove(-1);
    private void OnMoveDown(object sender, RoutedEventArgs e) => OnMove(+1);

    private void OnTick(int index, bool on)
    {
        if (_filling) return;
        _m.SetChecked(index, on);
        DirtyChanged?.Invoke();
    }

    private void OnEdited(object sender, RoutedEventArgs e)
    {
        if (_filling) return;
        _m.Enabled = EnabledSwitch.IsChecked == true;
        DirtyChanged?.Invoke();
    }

    private void OnThresholdChanged(object sender, TextChangedEventArgs e)
    {
        if (_filling) return;
        _m.ThresholdText = ThresholdBox.Text;
        DirtyChanged?.Invoke();
    }

    /// <summary>A number outside 6 to 100 is brought into it when the box is left, as the old spin box did.</summary>
    private void OnThresholdLostFocus(object sender, RoutedEventArgs e)
    {
        if (!AutoSwitchModel.TryThreshold(ThresholdBox.Text, out var n)) return;
        var text = n.ToString(CultureInfo.InvariantCulture);
        if (ThresholdBox.Text != text) ThresholdBox.Text = text;
    }

    // ---------- test access ----------

    internal System.Windows.Controls.TextBox ThresholdForTest => ThresholdBox;
    internal Wpf.Ui.Controls.ToggleSwitch EnabledForTest => EnabledSwitch;
    internal IReadOnlyList<System.Windows.Controls.CheckBox> BoxesForTest => _rows.Select(r => r.Box).ToList();
    internal System.Windows.Controls.Button UpForTest => UpButton;
    internal System.Windows.Controls.Button DownForTest => DownButton;
    internal int SelectedForTest => _selected;
    internal void SelectForTest(int i) => Select(i);
    internal string ResultForTest => ResultText.Text;
    internal bool LastSwitchShownForTest => LastSwitchText.Visibility == Visibility.Visible;
    internal string LastSwitchTextForTest => LastSwitchText.Text;
}
