using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

// The Auto-switch page (replaces AutoSwitchDialog): the dialog's order tests, and its switch, threshold, list, Move up
// and down, save, and OK and Cancel (now Save and Revert).
[Collection(WpfCollection.Name)]
public class AutoSwitchPageTests
{
    static readonly DateTime Now = new(2026, 11, 19, 10, 0, 0);

    sealed class Rig : IDisposable
    {
        public readonly TempHome Home = new();
        public readonly ProfileManager Pm;
        public readonly ShellServices Services;
        public readonly List<string> Errors = [];
        public int Changed;
        public int ProfilesChanged;
        public WriteGate? Gate;

        public Rig(AutoSwitchSettings? saved = null, bool gate = false)
        {
            Pm = new ProfileManager(Home.Paths, new FakeEnv(), () => Now, new FakeSecretStore(), new FakeGcloud(), new FakeSecretStore())
            { HelperExe = @"C:\x\clauderoo.exe" };
            Pm.Init();
            Pm.Add("work");
            Pm.SetDefault("personal");
            ConfigStore.Update(Home.Paths, c =>
            {
                c.Profiles["vx"] = new ProfileEntry { Provider = Providers.Vertex };
                c.Profiles["key"] = new ProfileEntry { Provider = Providers.ApiKey };
                c.Profiles["ci"] = new ProfileEntry { Provider = Providers.Token };
                c.AutoSwitch = saved;
            });
            if (gate) Gate = new WriteGate();
            Services = new ShellServices(Pm)
            {
                TryRunning = _ => [], Gate = Gate, AutoSwitchChanged = () => Changed++,
            };
            Services.ProfilesChanged = () => ProfilesChanged++;
        }

        public AutoSwitchPage Page()
        {
            var p = new AutoSwitchPage(Services) { ShowError = Errors.Add };
            p.Load(null);
            return p;
        }

        public AutoSwitchSettings? Saved => Pm.Config.AutoSwitch;
        public void Dispose() => Home.Dispose();
    }

    static List<string> Names(AutoSwitchPage p) =>
        p.BoxesForTest.Select(b => System.Windows.Automation.AutomationProperties.GetName(b)).ToList();

    [Fact]
    public void OrderRow_NameAndCaption_ReadOnTheHighlight_InHighContrast() => Sta.RunWpf(() =>
    {
        // In high contrast Sel (and Hover) is the system highlight: the row's name and its caption take the highlight
        // text, not the check box's own colour or Caption's Sub. Outside it the caption stays Sub.
        var saved = ThemeService.HighContrast;
        try
        {
            ThemeService.HighContrast = () => true;
            ThemeService.Apply(AppTheme.Light);
            using var rig = new Rig();
            var page = rig.Page();
            var box = page.BoxesForTest[0];
            var row = (System.Windows.Controls.Border)((FrameworkElement)((FrameworkElement)box.Parent).Parent).Parent;
            var lines = ((StackPanel)box.Content).Children.OfType<TextBlock>().ToList();
            row.Tag = "Selected";
            foreach (var line in lines)
                Assert.Equal(System.Windows.SystemColors.HighlightTextColor, Assert.IsType<System.Windows.Media.SolidColorBrush>(line.Foreground).Color);

            ThemeService.HighContrast = () => false;
            ThemeService.Refresh();
            Assert.Same(System.Windows.Application.Current.FindResource("Sub"), lines[1].Foreground);
        }
        finally
        {
            ThemeService.HighContrast = saved;
            ThemeService.Refresh();
        }
    });

    // ---------- ported from TrayTextTests: the order list ----------

    [Fact]
    public void AutoSwitchOrder_Items_ListedFirstThenTheRest()
    {
        var items = AutoSwitchOrder.Items(["work", "gone", "api"],
            [("personal", Providers.Login), ("api", Providers.ApiKey), ("work", Providers.Login), ("vx", Providers.Vertex)]);
        Assert.Equal([("work", true), ("api", true), ("personal", false), ("vx", false)], items);
        Assert.Equal(["work", "api"], AutoSwitchOrder.ToOrder(items));
        Assert.Empty(AutoSwitchOrder.ToOrder([("personal", false)]));
    }

    [Fact]
    public void AutoSwitchOrder_Move()
    {
        var items = new List<(string, bool)> { ("a", true), ("b", false), ("c", true) };
        Assert.Equal(0, AutoSwitchOrder.Move(items, 1, -1));
        Assert.Equal([("b", false), ("a", true), ("c", true)], items);
        Assert.Equal(0, AutoSwitchOrder.Move(items, 0, -1)); // already first: unchanged
        Assert.Equal(2, AutoSwitchOrder.Move(items, 1, +1));
        Assert.Equal([("b", false), ("c", true), ("a", true)], items);
    }

    // ---------- what the dialog showed ----------

    [Fact]
    public void AutoSwitch_Load_ShowsSwitchThresholdAndTheOrder() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Enabled = true, Threshold = 85, Order = ["vx", "work", "gone"] });
        var p = rig.Page();
        Assert.True(p.EnabledForTest.IsChecked);
        Assert.Equal("85", p.ThresholdForTest.Text);
        // Ticked first, in order; then the rest in list order. Token profiles have no usage to switch on: not listed.
        var boxes = p.BoxesForTest;
        Assert.Equal("vx — Google Vertex AI", System.Windows.Automation.AutomationProperties.GetName(boxes[0]));
        Assert.Equal("work — Claude login", System.Windows.Automation.AutomationProperties.GetName(boxes[1]));
        Assert.True(boxes[0].IsChecked);
        Assert.True(boxes[1].IsChecked);
        Assert.Contains("key — API key", Names(p));
        Assert.DoesNotContain(Names(p), n => n.StartsWith("ci"));
        Assert.DoesNotContain(Names(p), n => n.StartsWith("gone"));
        Assert.All(boxes.Skip(2), b => Assert.False(b.IsChecked));
        Assert.False(p.IsDirty);
    });

    [Fact]
    public void AutoSwitch_Off_DisablesThresholdAndOrder_KeepingTheirValues() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Enabled = false, Threshold = 85, Order = ["work"] });
        var p = rig.Page();
        Assert.False(p.OptionsEnabledForTest);
        Assert.False(p.ThresholdForTest.IsEnabled);
        Assert.All(p.BoxesForTest, b => Assert.False(b.IsEnabled));
        Assert.False(p.UpForTest.IsEnabled || p.DownForTest.IsEnabled);

        p.EnabledForTest.IsChecked = true;
        Assert.True(p.OptionsEnabledForTest);
        Assert.True(p.ThresholdForTest.IsEnabled);
        Assert.Equal("85", p.ThresholdForTest.Text);

        p.Revert(); // back to the saved "off"
        Assert.False(p.OptionsEnabledForTest);
    });

    [Fact]
    public void AutoSwitch_NoSettingsSaved_ShowsTheDefaults() => Sta.RunWpf(() =>
    {
        using var rig = new Rig();
        var p = rig.Page();
        Assert.False(p.EnabledForTest.IsChecked);
        Assert.Equal("90", p.ThresholdForTest.Text);
        Assert.All(p.BoxesForTest, b => Assert.False(b.IsChecked));
    });

    [Fact]
    public void AutoSwitch_Hint_ExplainsVertexAndApiKeyProfiles()
    {
        Assert.Contains("Tick the profiles to switch to, in order.", AutoSwitchModel.OrderHint);
        Assert.Contains("With none ticked, every Claude-login profile is tried in list order.", AutoSwitchModel.OrderHint);
        Assert.Contains("Google Vertex AI and API-key profiles have no limits to check, so they're used only when ticked.",
            AutoSwitchModel.OrderHint);
    }

    // ---------- the threshold ----------

    [Theory]
    [InlineData("6", 6)]
    [InlineData("100", 100)]
    [InlineData(" 90 ", 90)]
    [InlineData("5", 6)]       // below the range: brought up, as the spin box did
    [InlineData("0", 6)]
    [InlineData("101", 100)]
    [InlineData("9.5", 10)]    // a decimal rounds, as the spin box did
    [InlineData("89.4", 89)]
    [InlineData("-3", 6)]
    public void AutoSwitch_Threshold_AllowedRange_Is6To100(string typed, int expected)
    {
        Assert.True(AutoSwitchModel.TryThreshold(typed, out var n));
        Assert.Equal(expected, n);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1,5x")]
    [InlineData("1e2")]
    public void AutoSwitch_Threshold_NotANumber_IsRefused(string typed) =>
        Assert.False(AutoSwitchModel.TryThreshold(typed, out _));

    [Fact]
    public void AutoSwitch_Save_NotANumber_RefusesAndSavesNothing() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Threshold = 80 });
        var p = rig.Page();
        p.ThresholdForTest.Text = "abc";
        Assert.True(p.IsDirty);
        Assert.False(p.Save());
        Assert.Equal([AutoSwitchModel.ThresholdProblem], rig.Errors);
        Assert.Equal(80, rig.Saved!.Threshold);
        Assert.Equal(0, rig.Changed);
        Assert.True(p.IsDirty);
    });

    [Fact]
    public void AutoSwitch_Save_OutOfRange_IsBroughtIntoRange() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Threshold = 80 });
        var p = rig.Page();
        p.ThresholdForTest.Text = "250";
        Assert.True(p.Save());
        Assert.Equal(100, rig.Saved!.Threshold);
        Assert.Equal("100", p.ThresholdForTest.Text);
        p.ThresholdForTest.Text = "2";
        Assert.True(p.Save());
        Assert.Equal(6, rig.Saved!.Threshold);
        Assert.False(p.IsDirty);
    });

    [Fact]
    public void AutoSwitch_Threshold_BoxIsNamedAndHasAnAccessKey() => Sta.RunWpf(() =>
    {
        using var rig = new Rig();
        var p = rig.Page();
        Assert.Equal("Switch at, percent of a limit", System.Windows.Automation.AutomationProperties.GetName(p.ThresholdForTest));
    });

    // ---------- dirty, Save and Revert (OK and Cancel) ----------

    [Fact]
    public void AutoSwitch_IsDirty_AfterEdit_AndCleanAfterSaveOrRevert() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Enabled = false, Threshold = 90, Order = ["work"] });
        var p = rig.Page();
        var raised = 0;
        p.DirtyChanged += () => raised++;
        Assert.False(p.IsDirty);

        p.EnabledForTest.IsChecked = true;
        Assert.True(p.IsDirty);
        Assert.True(raised > 0);
        p.EnabledForTest.IsChecked = false; // back to what is saved
        Assert.False(p.IsDirty);

        p.ThresholdForTest.Text = "75";
        Assert.True(p.IsDirty);
        p.Revert();
        Assert.False(p.IsDirty);
        Assert.Equal("90", p.ThresholdForTest.Text);

        p.BoxesForTest[1].IsChecked = true;
        Assert.True(p.IsDirty);
        Assert.True(p.Save());
        Assert.False(p.IsDirty);

        Click(p.DownForTest, p); // moving a ticked row is an edit too
        Assert.True(p.IsDirty);
        p.Revert();
        Assert.False(p.IsDirty);
        Assert.Equal(rig.Saved!.Order, Names(p).Where((_, i) => p.BoxesForTest[i].IsChecked == true).Select(n => n.Split(' ')[0]).ToList());
    });

    [Fact]
    public void AutoSwitch_Revert_IsTheDialogsCancel_NothingIsWritten() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Enabled = true, Threshold = 70, Order = ["work"] });
        var p = rig.Page();
        p.EnabledForTest.IsChecked = false;
        p.ThresholdForTest.Text = "99";
        p.BoxesForTest[0].IsChecked = false;
        p.Revert();
        Assert.True(p.EnabledForTest.IsChecked);
        Assert.Equal("70", p.ThresholdForTest.Text);
        Assert.True(p.BoxesForTest[0].IsChecked);
        Assert.True(rig.Saved!.Enabled);
        Assert.Equal(70, rig.Saved.Threshold);
        Assert.Equal(["work"], rig.Saved.Order);
        Assert.Equal(0, rig.Changed);
    });

    // ---------- the save (the dialog's OK) ----------

    [Fact]
    public void AutoSwitch_Save_WritesTheSettings_KeepsUnknownFields_AndTellsTheTray() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings
        {
            Enabled = false, Threshold = 90,
            Extra = new Dictionary<string, JsonElement> { ["future"] = JsonDocument.Parse("42").RootElement.Clone() },
        });
        var p = rig.Page();
        p.EnabledForTest.IsChecked = true;
        p.ThresholdForTest.Text = "80";
        var idx = Names(p).IndexOf("vx — Google Vertex AI");
        p.BoxesForTest[idx].IsChecked = true;
        p.SelectForTest(idx);
        Click(p.UpForTest, p); // to the top
        Assert.True(p.Save());

        var s = rig.Saved!;
        Assert.True(s.Enabled);
        Assert.Equal(80, s.Threshold);
        Assert.Equal(["vx"], s.Order);
        Assert.Equal(42, s.Extra!["future"].GetInt32());
        Assert.Equal(1, rig.Changed);
        Assert.Equal(1, rig.ProfilesChanged);
        Assert.Equal(TrayText.AutoSwitchSummary(s), p.ResultForTest);
        Assert.Empty(rig.Errors);
    });

    [Fact]
    public void AutoSwitch_Save_WhileTheGateIsBusy_SaysSo_AndStaysDirty() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Threshold = 90 }, gate: true);
        var p = rig.Page();
        p.ThresholdForTest.Text = "60";
        using (rig.Gate!.TryEnter())
        {
            Assert.False(p.Save());
        }
        Assert.Equal([TrayText.Busy], rig.Errors);
        Assert.Equal(90, rig.Saved!.Threshold);
        Assert.True(p.IsDirty);
        Assert.True(p.Save()); // the gate is free again
        Assert.Equal(60, rig.Saved!.Threshold);
    });

    [Fact]
    public void AutoSwitch_Save_ReadsTheConfigAgain_SoOtherChangesSurvive() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Threshold = 90 });
        var p = rig.Page();
        ConfigStore.Update(rig.Home.Paths, c => c.DefaultProfile = "work"); // the tray or the CLI, while the page was open
        p.ThresholdForTest.Text = "60";
        Assert.True(p.Save());
        Assert.Equal("work", rig.Pm.Config.DefaultProfile);
    });

    // ---------- the list: ticks and Move up / Move down ----------

    [Fact]
    public void AutoSwitch_MoveUpDown_ReordersAndFollowsTheRow() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Enabled = true, Order = ["work", "vx"] });
        var p = rig.Page();
        Assert.Equal(0, p.SelectedForTest);
        Assert.False(p.UpForTest.IsEnabled);
        Assert.True(p.DownForTest.IsEnabled);

        Click(p.DownForTest, p);
        Assert.Equal(1, p.SelectedForTest);
        Assert.StartsWith("vx", Names(p)[0]);
        Assert.StartsWith("work", Names(p)[1]);
        Assert.True(p.UpForTest.IsEnabled);

        Click(p.UpForTest, p);
        Assert.Equal(0, p.SelectedForTest);
        Assert.StartsWith("work", Names(p)[0]);

        p.SelectForTest(p.BoxesForTest.Count - 1);
        Assert.False(p.DownForTest.IsEnabled); // the last row can't go down
        Assert.True(p.UpForTest.IsEnabled);
    });

    [Fact]
    public void AutoSwitch_TickingOneRow_KeepsTheOthers_AndMovingKeepsTicks() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Order = ["work"] });
        var p = rig.Page();
        p.BoxesForTest[1].IsChecked = true;
        Click(p.DownForTest, p);
        // Ticks travel with their rows.
        var model = p.BoxesForTest.Select(b => b.IsChecked == true).ToList();
        Assert.Equal(2, model.Count(x => x));
        Assert.True(p.Save());
        Assert.Equal(2, rig.Saved!.Order.Count);
        Assert.Contains("work", rig.Saved.Order);
    });

    [Fact]
    public void AutoSwitch_List_EachRowIsATabStop_AndSpaceToggles() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Enabled = true, Order = ["work"] });
        var p = rig.Page();
        var w = new Window { Content = p, Width = 600, Height = 600, ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000 };
        try
        {
            w.Show();
            Sta.DoEvents();
            Assert.All(p.BoxesForTest, b => { Assert.True(b.Focusable); Assert.True(b.IsTabStop); });

            // Tab order: the switch, the threshold, the rows (top to bottom), Move down (Move up is off on the first row).
            // In this window, made the active one: the walk follows its focused element, not the global focus.
            WpfWindowTestUtil.ActivateUntilActive(w);
            var order = new List<string>();
            p.EnabledForTest.Focus();
            for (var i = 0; i < 3 + p.BoxesForTest.Count; i++)
            {
                if (WpfWindowTestUtil.FocusedIn(w) is FrameworkElement f)
                {
                    order.Add(f.Name is { Length: > 0 } n ? n : System.Windows.Automation.AutomationProperties.GetName(f));
                    WpfWindowTestUtil.TabFrom(f);
                }
            }
            Assert.Equal("EnabledSwitch", order[0]);
            Assert.Equal("ThresholdBox", order[1]);
            Assert.Equal(Names(p), order.Skip(2).Take(p.BoxesForTest.Count).ToList());
            Assert.Contains(order[2 + p.BoxesForTest.Count], new[] { "UpButton", "DownButton" }); // whichever the selected row allows

            var second = p.BoxesForTest[1];
            var before = second.IsChecked;
            second.Focus();
            WpfWindowTestUtil.PressKey(second, Key.Space);
            Assert.NotEqual(before, second.IsChecked);
        }
        finally { w.Close(); }
    });

    // ---------- last switch: only when the engine recorded one ----------

    [Fact]
    public void AutoSwitch_LastSwitch_HiddenWithoutData_ShownWithIt() => Sta.RunWpf(() =>
    {
        using var rig = new Rig();
        Assert.False(rig.Page().LastSwitchShownForTest);

        var at = new DateTimeOffset(2026, 11, 18, 14, 2, 0, TimeSpan.Zero);
        File.WriteAllText(Path.Combine(rig.Home.Paths.Root, "autoswitch.json"),
            JsonSerializer.Serialize(new { lastSwitch = at, switchedFrom = "personal" }));
        var p = rig.Page();
        Assert.True(p.LastSwitchShownForTest);
        Assert.Contains("away from personal", p.LastSwitchTextForTest);
    });

    // ---------- the tray changes the settings meanwhile ----------

    [Fact]
    public void AutoSwitch_Save_WritesOnlyWhatTheUserChanged() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Enabled = false, Threshold = 90, Order = ["work"] });
        var p = rig.Page();
        ConfigStore.Update(rig.Home.Paths, c => c.AutoSwitch!.Enabled = true); // the tray's toggle, page not told
        p.ThresholdForTest.Text = "60";
        Assert.True(p.Save());
        Assert.True(rig.Saved!.Enabled);          // not overwritten by the page's stale switch
        Assert.Equal(60, rig.Saved.Threshold);
        Assert.Equal(["work"], rig.Saved.Order);
        Assert.True(p.EnabledForTest.IsChecked);  // and the page shows what is saved
        Assert.False(p.IsDirty);
    });

    [Fact]
    public void AutoSwitch_Save_OrderChangedHere_KeepsTheTraysThreshold() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Enabled = true, Threshold = 90, Order = ["work"] });
        var p = rig.Page();
        ConfigStore.Update(rig.Home.Paths, c => c.AutoSwitch!.Threshold = 75);
        p.BoxesForTest[1].IsChecked = true;
        Assert.True(p.Save());
        Assert.Equal(75, rig.Saved!.Threshold);
        Assert.Equal(2, rig.Saved.Order.Count);
    });

    [Fact]
    public void AutoSwitch_ConfigChanged_CleanPage_ShowsTheNewState_LastSwitchToo() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Enabled = false, Threshold = 90 });
        var p = rig.Page();
        Assert.False(p.LastSwitchShownForTest);
        ConfigStore.Update(rig.Home.Paths, c => c.AutoSwitch!.Enabled = true);
        File.WriteAllText(Path.Combine(rig.Home.Paths.Root, "autoswitch.json"),
            JsonSerializer.Serialize(new { lastSwitch = DateTimeOffset.Now, switchedFrom = "personal" }));
        var raised = 0;
        p.DirtyChanged += () => raised++;
        rig.Services.RaiseConfigChanged();
        Sta.DoEvents();
        Assert.True(p.EnabledForTest.IsChecked);
        Assert.True(p.LastSwitchShownForTest);
        Assert.False(p.IsDirty);
        Assert.True(raised > 0);
    });

    [Fact]
    public void AutoSwitch_ConfigChanged_DirtyPage_KeepsTheEdits() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Enabled = false, Threshold = 90 });
        var p = rig.Page();
        p.ThresholdForTest.Text = "70";
        ConfigStore.Update(rig.Home.Paths, c => c.AutoSwitch!.Enabled = true);
        rig.Services.RaiseConfigChanged();
        Sta.DoEvents();
        Assert.Equal("70", p.ThresholdForTest.Text);
        Assert.True(p.IsDirty);
        Assert.False(p.EnabledForTest.IsChecked); // the page's own view, until Save
        Assert.True(p.Save());
        Assert.True(rig.Saved!.Enabled);          // the tray's change survives the save
        Assert.Equal(70, rig.Saved.Threshold);
    });

    // ---------- leaving the threshold box ----------

    [Theory]
    [InlineData("abc", "80")]   // not a number: back to the last valid value
    [InlineData("", "80")]
    [InlineData("9.5", "10")]   // a decimal rounds
    [InlineData("250", "100")]
    [InlineData("3", "6")]
    public void AutoSwitch_Threshold_LeavingTheBox_FixesTheText(string typed, string shown) => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Threshold = 80 });
        var p = rig.Page();
        p.ThresholdForTest.Text = typed;
        p.ThresholdForTest.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        Assert.Equal(shown, p.ThresholdForTest.Text);
    });

    [Fact]
    public void AutoSwitch_Threshold_RevertsToTheLastValidNumberTyped() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Threshold = 80 });
        var p = rig.Page();
        p.ThresholdForTest.Text = "55";
        p.ThresholdForTest.Text = "55x";
        p.ThresholdForTest.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
        Assert.Equal("55", p.ThresholdForTest.Text);
    });

    // ---------- keys ----------

    [Fact]
    public void AutoSwitch_AccessKeys_AreRegisteredToTheRightTargets_AndMoveTheRow() => Sta.RunWpf(() =>
    {
        using var rig = new Rig(new AutoSwitchSettings { Enabled = true, Order = ["work", "vx"] });
        var p = rig.Page();
        var w = new Window { Content = p, Width = 600, Height = 700, ShowActivated = false, ShowInTaskbar = false, Left = -20000, Top = -20000 };
        try
        {
            w.Show();
            Sta.DoEvents();
            WpfWindowTestUtil.ActivateUntilActive(w); // the focus checks below read this window's focus
            // _Order and Switch _at point at the list's first row and the threshold box.
            Assert.Same(p.BoxesForTest[0], p.OrderLabelForTest.Target);
            Assert.Same(p.ThresholdForTest, p.ThresholdLabelForTest.Target);
            Assert.Equal("Move _up", p.UpForTest.Content);
            Assert.Equal("Move _down", p.DownForTest.Content);
            Assert.Equal("_Order", p.OrderLabelForTest.Content);
            Assert.Equal("Switch _at:", p.ThresholdLabelForTest.Content);
            Assert.True(AccessKeyManager.IsKeyRegistered(PresentationSource.FromVisual(w), "D"), "key D");
            Assert.True(AccessKeyManager.IsKeyRegistered(PresentationSource.FromVisual(w), "O"), "key O");
            Assert.True(AccessKeyManager.IsKeyRegistered(PresentationSource.FromVisual(w), "A"), "key A");

            // Alt+D: the first row goes down, and focus is on its checkbox (now second).
            var first = Names(p)[0];
            AccessKeyManager.ProcessKey(PresentationSource.FromVisual(w), "D", false);
            Sta.DoEvents();
            Assert.Equal(first, Names(p)[1]);
            Assert.Equal(1, p.SelectedForTest);
            Assert.Same(p.BoxesForTest[1], WpfWindowTestUtil.FocusedIn(w));

            Assert.True(AccessKeyManager.IsKeyRegistered(PresentationSource.FromVisual(w), "U"), "key U"); // enabled now
            // Alt+U: back up.
            AccessKeyManager.ProcessKey(PresentationSource.FromVisual(w), "U", false);
            Sta.DoEvents();
            Assert.Equal(first, Names(p)[0]);
            Assert.Same(p.BoxesForTest[0], WpfWindowTestUtil.FocusedIn(w));

            // Space on the focused Move down button does the same.
            p.DownForTest.Focus();
            WpfWindowTestUtil.PressKey(p.DownForTest, Key.Space);
            Sta.DoEvents();
            Assert.Equal(first, Names(p)[1]);
            Assert.Same(p.BoxesForTest[1], WpfWindowTestUtil.FocusedIn(w));
        }
        finally { w.Close(); }
    });

    // ---------- the page in the window ----------

    [Fact]
    public void AutoSwitch_InTheMainWindow_SaveRevertAppearWhileDirty_AndBothThemesRender() => Sta.RunWpf(() =>
    {
        var before = ThemeService.Setting;
        try
        {
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                ThemeService.Apply(theme);
                using var rig = new Rig(new AutoSwitchSettings { Enabled = true, Threshold = 90, Order = ["work", "vx"] });
                var w = new MainWindow(rig.Services);
                WpfWindowTestUtil.ShowOffScreen(w);
                w.Open(page: "auto-switch");
                Sta.DoEvents();
                try
                {
                    var page = Assert.IsType<AutoSwitchPage>(w.Model.Page);
                    Assert.True(page.ActualWidth > 0 && page.ActualHeight > 0);
                    Assert.True(page.BoxesForTest.Count >= 3);
                    Assert.False(w.Model.SaveRevertVisible);
                    page.EnabledForTest.IsChecked = false;
                    Assert.True(w.Model.SaveRevertVisible);
                    w.Model.Save();
                    Assert.False(w.Model.SaveRevertVisible);
                    Assert.False(rig.Saved!.Enabled);
                }
                finally { w.Close(); }
            }
        }
        finally { ThemeService.Apply(before); }
    });

    [Fact]
    public void AutoSwitch_AppPage_IsRegistered()
    {
        Assert.True(ShellPages.IsAppPage("auto-switch"));
        Assert.Equal("Auto-switch", ShellPages.AppPageTitle("auto-switch"));
    }

    // Raised the way a click does.
    static void Click(System.Windows.Controls.Button b, AutoSwitchPage _) => WpfWindowTestUtil.Click(b);
}
