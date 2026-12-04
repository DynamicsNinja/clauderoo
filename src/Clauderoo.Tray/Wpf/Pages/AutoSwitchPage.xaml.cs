using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Controls;
using Clauderoo.Core;
using ThemedMessage = Clauderoo.Tray.Themed.Message;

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
    private string _lastValid = "90"; // the threshold box reverts to this when left holding something that is not a number
    private readonly List<(Border Row, System.Windows.Controls.CheckBox Box)> _rows = [];

    public AutoSwitchPage(ShellServices services)
    {
        _s = services;
        _m = new AutoSwitchModel(new AutoSwitchSettings(), []);
        InitializeComponent();
        MovePanel.Margin = new Thickness((double)FindResource("SpaceL"), 0, 0, 0);
        Unloaded += (_, _) => _s.ConfigChanged -= OnConfigChanged;
    }

    /// <summary>Shows a failure; tests replace it.</summary>
    internal Action<string> ShowError { get; set; } = text =>
        ThemedMessage.Show(null, text, "clauderoo", MessageBoxButton.OK, MessageBoxImage.Warning);

    // ---------- IShellPage ----------

    public string Title => "Auto-switch";
    public bool IsDirty => _m.IsDirty;

    /// <summary>The settings save through the footer.</summary>
    public bool HasFooterSave => true;

    // The result line: the shell footer's when hosted (B-21).
    private void SetResult(string text)
    {
        ResultText.Text = text;
        PageResult.Show(_s, this, ResultText, text);
    }
    public event Action? DirtyChanged;

    public void Load(string? profile)
    {
        SetResult("");
        LoadModel();
        Fill(0);
        ShowLastSwitch();
        _s.ConfigChanged -= OnConfigChanged; // once, however often it's loaded
        _s.ConfigChanged += OnConfigChanged;
    }

    /// <summary>Reads the saved settings and the profiles into a fresh model.</summary>
    private void LoadModel()
    {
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
    }

    /// <summary>
    /// The tray changed the settings (its toggle): a clean page shows the new state, Last switch included; a page with
    /// edits keeps them (Save then writes only what was changed here).
    /// </summary>
    private void OnConfigChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(OnConfigChanged);
            return;
        }
        if (!IsDirty)
        {
            LoadModel();
            Fill(_selected);
            DirtyChanged?.Invoke();
        }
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
        // Only what was changed here is written: the rest keeps the fresh value (the tray may have toggled the switch).
        var (setEnabled, setThreshold, setOrder) = (_m.EnabledChanged, _m.ThresholdChanged, _m.OrderChanged);
        AutoSwitchSettings merged = edited;
        try
        {
            SetResult("");
            _s.Write(() => ConfigStore.Update(_s.Pm.Paths, fresh =>
            {
                // Read again inside the config lock: the tray or the CLI may have changed it meanwhile.
                var cur = fresh.AutoSwitch ??= new AutoSwitchSettings(); // unknown fields stay with it
                if (setEnabled) cur.Enabled = edited.Enabled;
                if (setThreshold) cur.Threshold = edited.Threshold;
                if (setOrder) cur.Order = [.. edited.Order];
                merged = new AutoSwitchSettings { Enabled = cur.Enabled, Threshold = cur.Threshold, Order = [.. cur.Order] };
            }));
        }
        catch (Exception e)
        {
            ShowError(e.Message);
            return false;
        }
        LoadModel(); // what is saved now, other changes included
        Fill(_selected);
        SetResult(TrayText.AutoSwitchSummary(merged));
        try { _s.AutoSwitchChanged?.Invoke(); }
        catch (Exception e) { ShowError(e.Message); }
        _s.ProfilesChanged();
        DirtyChanged?.Invoke();
        return true;
    }


    public void Revert()
    {
        _m.Revert();
        SetResult("");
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
            _lastValid = _m.ThresholdText;
        }
        finally { _filling = false; }
        ShowEnabled();
    }

    // Off, the threshold and the order don't apply: disabled (which reaches every control in them) and dimmed. They keep
    // their values, so switching back on finds them as they were.
    private void ShowEnabled()
    {
        var on = EnabledSwitch.IsChecked == true;
        foreach (var part in new FrameworkElement[] { ThresholdRow, OrderCard })
        {
            part.IsEnabled = on;
            part.Opacity = on ? 1 : 0.5;
        }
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
            var title = new System.Windows.Controls.TextBlock { Text = name };
            text.Children.Add(title);
            var caption = new System.Windows.Controls.TextBlock { Text = _m.Provider(name), Style = (Style)FindResource("OrderRowCaption") };
            text.Children.Add(caption);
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
            // A flat row in the card (B-24): hairline, Hover, Sel and the Light accent bar come from OrderRow and OrderBar.
            var bar = new Border { Style = (Style)FindResource("OrderBar"), Margin = new Thickness(-12, 8, 0, 8) };
            var cell = new Grid();
            cell.Children.Add(dock);
            cell.Children.Add(bar);
            var row = new Border { Style = (Style)FindResource("OrderRow"), Child = cell };
            if (i == _m.Items.Count - 1) row.BorderThickness = new Thickness(0);
            // The name takes the row's colour (OrderRow: Strong, or SelItemTx when picked, for high contrast), not the
            // check box's own.
            title.SetBinding(System.Windows.Controls.TextBlock.ForegroundProperty,
                new System.Windows.Data.Binding { Path = new PropertyPath(TextElement.ForegroundProperty), Source = row });
            // The caption too, in high contrast (OrderRowCaption): there Hover and Sel are the highlight.
            caption.SetBinding(FrameworkElement.TagProperty,
                new System.Windows.Data.Binding { Path = new PropertyPath(TextElement.ForegroundProperty), Source = row });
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
            _rows[i].Row.Tag = i == _selected ? "Selected" : null;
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
        ShowEnabled();
        DirtyChanged?.Invoke();
    }

    private void OnThresholdChanged(object sender, TextChangedEventArgs e)
    {
        if (_filling) return;
        _m.ThresholdText = ThresholdBox.Text;
        if (AutoSwitchModel.TryThreshold(ThresholdBox.Text, out var n)) _lastValid = n.ToString(CultureInfo.InvariantCulture);
        DirtyChanged?.Invoke();
    }

    /// <summary>
    /// Leaving the box, as the old spin box did: a decimal is rounded, a number outside 6 to 100 is brought into it, and
    /// anything that isn't a number goes back to the last valid value.
    /// </summary>
    private void OnThresholdLostFocus(object sender, RoutedEventArgs e)
    {
        var text = AutoSwitchModel.TryThreshold(ThresholdBox.Text, out var n) ? n.ToString(CultureInfo.InvariantCulture) : _lastValid;
        if (ThresholdBox.Text != text) ThresholdBox.Text = text;
    }

    // ---------- test access ----------

    internal System.Windows.Controls.TextBox ThresholdForTest => ThresholdBox;
    internal Wpf.Ui.Controls.ToggleSwitch EnabledForTest => EnabledSwitch;
    internal bool OptionsEnabledForTest => ThresholdRow.IsEnabled && OrderCard.IsEnabled;
    internal IReadOnlyList<System.Windows.Controls.CheckBox> BoxesForTest => _rows.Select(r => r.Box).ToList();
    internal System.Windows.Controls.Button UpForTest => UpButton;
    internal System.Windows.Controls.Button DownForTest => DownButton;
    internal int SelectedForTest => _selected;
    internal System.Windows.Controls.Label ThresholdLabelForTest => ThresholdLabel;
    internal System.Windows.Controls.Label OrderLabelForTest => OrderLabel;
    internal void SelectForTest(int i) => Select(i);
    internal string ResultForTest => ResultText.Text;
    internal bool LastSwitchShownForTest => LastSwitchText.Visibility == Visibility.Visible;
    internal string LastSwitchTextForTest => LastSwitchText.Text;
}
