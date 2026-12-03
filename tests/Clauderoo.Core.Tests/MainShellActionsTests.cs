using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Clauderoo.Tray;
using static Clauderoo.Core.Tests.MainShellTests;
using WpfMenuItem = System.Windows.Controls.MenuItem;
using WpfTextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;
using Point = System.Windows.Point;

namespace Clauderoo.Core.Tests;

/// <summary>A page with one text field: dirty once it's typed in.</summary>
internal sealed class TextBoxPage : UserControl, IShellPage
{
    public readonly WpfTextBox Field = new() { Name = "PageField" };
    private bool _dirty;
    public TextBoxPage() { Content = Field; Field.TextChanged += (_, _) => { _dirty = true; DirtyChanged?.Invoke(); }; }
    public string Title => "Account";
    public bool IsDirty => _dirty;
    public int Saves { get; private set; }
    public void Load(string? profile) { }
    public bool Save() { Saves++; _dirty = false; DirtyChanged?.Invoke(); return true; }
    public void Revert() { _dirty = false; DirtyChanged?.Invoke(); }
    public event Action? DirtyChanged;
}

// Fix round 1: the profile actions in the shell (Rename, Remove with Undo, Duplicate), the keys (Enter, F2, Delete),
// tab order, the title-bar search button's hit test, colours, the check badge, ProfilesChanged and in-place updates.
[Collection(WpfCollection.Name)]
public class MainShellActionsTests
{
    static (ProfileManager, TempHome) Make(bool signedIn = false)
    {
        var home = new TempHome();
        if (signedIn)
            File.WriteAllText(Path.Combine(home.Dir, ".claude.json"), """{"oauthAccount":{"emailAddress":"someone@example.com"}}""");
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => DateTime.Now, new FakeSecretStore(), new FakeGcloud(), new FakeSecretStore())
        { HelperExe = @"C:\x\clauderoo.exe" };
        pm.Init();
        pm.Add("work");
        pm.SetDefault("personal");
        return (pm, home);
    }

    static (MainShellModel Model, FakePrompts Prompts, List<string> Asked, Func<FakePage> Page, Action<LeaveAnswer> Answer)
        Rig(ProfileManager pm, WriteGate? gate = null, Func<string?, IReadOnlyList<RunningSession>?>? running = null,
            Action<string, string>? renamed = null)
    {
        var prompts = new FakePrompts();
        var asked = new List<string>();
        var answer = LeaveAnswer.Cancel;
        FakePage? last = null;
        var services = new ShellServices(pm) { Gate = gate, TryRunning = running ?? (_ => []), AfterProfileRenamed = renamed };
        var model = new MainShellModel(services, q => { asked.Add(q); return answer; }, prompts,
            tab: k => last = new FakePage(k), app: k => last = new FakePage(k));
        return (model, prompts, asked, () => last!, a => answer = a);
    }

    // ---------- Rename ----------

    [Fact]
    public void Rename_AsksANewName_ThenShowsIt()
    {
        var (pm, home) = Make();
        using var _h = home;
        var renamed = new List<(string, string)>();
        var (m, prompts, _, _, _) = Rig(pm, renamed: (a, b) => renamed.Add((a, b)));
        m.Open("work");
        prompts.Names.Enqueue("job");
        m.Rename();
        Assert.Equal([("work", "job")], renamed); // T10 re-keys its check records

        var (title, prompt, initial, rule) = Assert.Single(prompts.NameAsks);
        Assert.Equal(("Rename profile", "New name for “work”", "work"), (title, prompt, initial));
        Assert.Equal("", rule("work")); // unchanged: OK stays off, nothing to say
        Assert.Equal("There is already a profile named 'personal'.", rule("personal"));
        Assert.True(pm.Config.Profiles.ContainsKey("job"));
        Assert.False(pm.Config.Profiles.ContainsKey("work"));
        Assert.Equal("job", m.SelectedProfile);
        Assert.StartsWith("Profile 'work' renamed to 'job'.", m.Status);

        // Cancelled: nothing changes.
        m.Rename();
        Assert.True(pm.Config.Profiles.ContainsKey("job"));
    }

    [Fact]
    public void Rename_And_Remove_RefusedWhileASessionRuns()
    {
        var (pm, home) = Make();
        using var _h = home;
        var reads = 0;
        IReadOnlyList<RunningSession> Work(string? name)
        {
            reads++;
            return name is null or "work" ? [new RunningSession("work", 1, DateTime.Now)] : [];
        }
        var (m, prompts, _, _, _) = Rig(pm, running: Work);
        m.Open("work");
        m.Rename();
        m.Remove();
        // ShowBlocked reads the sessions again, as the old window did: the sidebar's count is right at once.
        Assert.True(reads >= 4);
        Assert.True(m.Profiles.Single(p => p.Name == "work").IsRunning);
        Assert.Empty(prompts.NameAsks);
        Assert.Empty(prompts.Confirms);
        var nl = Environment.NewLine;
        Assert.Equal(
        [
            $"work can't be renamed while a Claude session started from clauderoo is running in it.{nl}{nl}Close it, then try again.",
            $"work can't be removed while a Claude session started from clauderoo is running in it.{nl}{nl}Close it, then try again.",
        ], prompts.Infos);
        Assert.True(pm.Config.Profiles.ContainsKey("work"));
    }

    [Fact]
    public void Rename_CantTellWhatRuns_SaysSo()
    {
        var (pm, home) = Make();
        using var _h = home;
        var (m, prompts, _, _, _) = Rig(pm, running: _ => null);
        m.Open("work");
        m.Rename();
        Assert.Equal(["clauderoo couldn't check for running sessions — try again in a moment."], prompts.Infos);
        Assert.Empty(prompts.NameAsks);
    }

    [Fact]
    public void WithoutCli_DropsTheCommandLineHint()
    {
        Assert.Equal("work has a running session.", MainShellModel.WithoutCli("work has a running session, or run 'clauderoo remove work --force'."));
        Assert.Equal("Plain.", MainShellModel.WithoutCli("Plain."));
    }

    // ---------- Remove and Undo ----------

    [Fact]
    public void Remove_Asks_ThenOffersUndo()
    {
        var (pm, home) = Make();
        using var _h = home;
        var (m, prompts, _, _, _) = Rig(pm);

        // Not the home profile, not the default: the old reasons.
        m.Open("personal");
        Assert.False(m.CanRemove);
        Assert.Equal("The home profile can't be removed.", m.RemoveWhy);
        m.Remove();
        Assert.Empty(prompts.Confirms);

        m.Open("work");
        Assert.True(m.CanRemove);
        Assert.Null(m.RemoveWhy);
        prompts.ConfirmAnswer = false;
        m.Remove();
        var nl = Environment.NewLine;
        Assert.Equal($"Remove profile “work”?{nl}{nl}You can undo this here until you do something else, or restore it later in Settings › Restore removed profiles.",
            Assert.Single(prompts.Confirms));
        Assert.Equal("_Remove", Assert.Single(prompts.Verbs)); // the verb on the button, not Yes (Message.Confirm)
        Assert.True(pm.Config.Profiles.ContainsKey("work"));

        prompts.ConfirmAnswer = true;
        m.Remove();
        Assert.False(pm.Config.Profiles.ContainsKey("work"));
        Assert.Equal("personal", m.SelectedProfile);
        Assert.Equal("Removed work.", m.Status);
        Assert.Equal("Undo", m.StatusLink);
        Assert.Equal("work", m.UndoName);

        m.RunStatusLink(); // Undo
        Assert.True(pm.Config.Profiles.ContainsKey("work"));
        Assert.Equal("work", m.SelectedProfile);
        Assert.StartsWith("Restored work.", m.Status);
        Assert.Equal("", m.StatusLink);
        Assert.Null(m.UndoName);

        // The default can't be removed either.
        pm.SetDefault("work");
        m.RefreshList();
        Assert.Equal("Choose another default first.", m.RemoveWhy);
    }

    [Fact]
    public void Remove_UndoEndsWithTheNextAction()
    {
        var (pm, home) = Make();
        using var _h = home;
        var (m, _, _, _, _) = Rig(pm);
        m.Open("work");
        m.Remove();
        Assert.Equal("Undo", m.StatusLink);
        m.SelectTab("folders"); // looking around keeps it (as the old list did) ...
        Assert.Equal("Undo", m.StatusLink);
        m.StartSession(); // ... doing something ends it
        Assert.Equal("", m.StatusLink);
        Assert.Null(m.UndoName);
    }

    // Ported from ProfilesFormMinorTests.UndoRemove_GateBusy_KeepsUndoLink_ThenRetries.
    [Fact]
    public void UndoRemove_GateBusy_KeepsUndoLink_ThenRetries()
    {
        var (pm, home) = Make();
        using var _h = home;
        var gate = new WriteGate();
        var (m, _, _, _, _) = Rig(pm, gate);
        m.Open("work");
        m.Remove();

        using (gate.TryEnter())
        {
            var e = Assert.Throws<ClauderooException>(m.UndoRemove);
            Assert.Equal(TrayText.Busy, e.Message);
            // Not restored, and Undo is still offered.
            Assert.False(pm.Config.Profiles.ContainsKey("work"));
            Assert.Equal("work", m.UndoName);
            Assert.Equal("Undo", m.StatusLink);
        }

        m.UndoRemove(); // the retry goes through
        Assert.True(pm.Config.Profiles.ContainsKey("work"));
        Assert.Null(m.UndoName);
    }

    // ---------- Duplicate ----------

    [Fact]
    public void Duplicate_AsksANameForTheCopy_ThenSaysWhatWasCopied()
    {
        var (pm, home) = Make();
        using var _h = home;
        var (m, prompts, _, _, _) = Rig(pm);
        m.Open("work");
        prompts.Names.Enqueue("work-2");
        m.Duplicate();
        var (title, prompt, initial, rule) = Assert.Single(prompts.NameAsks);
        Assert.Equal(("Duplicate profile", "Name for the copy of “work”", (string?)null), (title, prompt, initial));
        Assert.Equal("There is already a profile named 'work'.", rule("work"));
        Assert.True(pm.Config.Profiles.ContainsKey("work-2"));
        Assert.Equal("work-2", m.SelectedProfile);
        Assert.StartsWith(TrayText.Duplicated("work", "work-2", null), m.Status);
    }

    [Fact]
    public void ProfileActions_GoThroughTheGuard()
    {
        var (pm, home) = Make();
        using var _h = home;
        var (m, prompts, asked, page, answer) = Rig(pm);
        m.Open("work");
        var shown = page();
        shown.IsDirty = true;
        prompts.Names.Enqueue("x");
        m.Rename();
        m.Duplicate();
        m.Remove();
        m.NewProfile();
        Assert.Equal(Enumerable.Repeat("Save changes to work?", 4), asked);
        Assert.Empty(prompts.NameAsks);
        Assert.Empty(prompts.Confirms);
        Assert.Empty(prompts.NewAsks);

        // Saved first, then renamed.
        answer(LeaveAnswer.Save);
        m.Rename();
        Assert.Equal(1, shown.Saves);
        Assert.True(pm.Config.Profiles.ContainsKey("x"), "not renamed; said: " + string.Join(" | ", prompts.Infos));
    }

    // ---------- the window: menus and keys ----------

    [Fact]
    public void ProfileMenu_FromTheHeaderAndARightClick() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var prompts = new FakePrompts();
        var pages = new Dictionary<string, FakePage>();
        var w = NewWindow(pm, prompts: prompts, tab: k => pages[k] = new FakePage(k));
        var asked = new List<string>();
        w.AskLeave = q => { asked.Add(q); return LeaveAnswer.Cancel; };
        try
        {
            Show(w);
            w.Open("personal");
            Sta.DoEvents();
            Invoke(w.MoreButton);
            var menu = w.MoreMenu!;
            Assert.True(menu.IsOpen);
            var items = menu.Items.OfType<WpfMenuItem>().ToList();
            Assert.Equal(["Rena_me…", "_Duplicate…", "Remo_ve"], items.Select(i => (string)i.Header));
            Assert.Equal(["F2", "", "Del"], items.Select(i => i.InputGestureText ?? ""));
            Assert.All(items, i => Assert.Equal(w.FontSize, i.FontSize)); // the window's UI size, not WPF-UI's smaller menu
            Assert.True(items[0].IsEnabled);
            Assert.False(items[2].IsEnabled); // home
            Assert.Equal("The home profile can't be removed.", items[2].ToolTip);
            menu.IsOpen = false;

            // The list's menu is the same. As it opens (ContextMenuOpening), the profile under it is picked first.
            Assert.NotNull(w.ProfileList.ContextMenu);
            Assert.False(OpenMenuOn(w, "work")); // not handled: the menu opens
            Assert.Equal("work", w.Model.SelectedProfile);
            Assert.True(w.ProfileList.ContextMenu!.Items.OfType<WpfMenuItem>().Last().IsEnabled); // work can be removed

            // Unsaved edits: Cancel → handled, no menu, nothing moves.
            var workPage = pages["account"];
            workPage.IsDirty = true;
            Assert.True(OpenMenuOn(w, "personal"));
            Assert.Equal(["Save changes to work?"], asked);
            Assert.Equal("work", w.Model.SelectedProfile);

            // No (or Yes): the profile is picked and the menu opens in the same gesture.
            w.AskLeave = q => { asked.Add(q); return LeaveAnswer.Discard; };
            Assert.False(OpenMenuOn(w, "personal"));
            Assert.Equal("personal", w.Model.SelectedProfile);
            Assert.Equal(1, workPage.Reverts);
            pages["account"].IsDirty = true;
            w.AskLeave = q => { asked.Add(q); return LeaveAnswer.Save; };
            Assert.False(OpenMenuOn(w, "work"));
            Assert.Equal("work", w.Model.SelectedProfile);
            Assert.Equal(["Save changes to work?", "Save changes to work?", "Save changes to personal?"], asked);
            w.AskLeave = _ => LeaveAnswer.Cancel;

            // F2 and Delete on the list.
            FocusIn(w, (IInputElement)w.ProfileList.ItemContainerGenerator.ContainerFromItem(w.ProfileList.SelectedItem));
            Press(Key.F2);
            Assert.Equal("Rename profile", Assert.Single(prompts.NameAsks).Title);
            prompts.ConfirmAnswer = false;
            Press(Key.Delete);
            Assert.StartsWith("Remove profile “work”?", Assert.Single(prompts.Confirms));
        }
        finally { w.Close(); }
    });

    // Raises ContextMenuOpening on the profile's row, as a right click (or the menu key) does; true when it was handled
    // (no menu).
    static bool OpenMenuOn(MainWindow w, string name)
    {
        var item = w.Model.Profiles.Single(p => p.Name == name);
        var row = (UIElement)w.ProfileList.ItemContainerGenerator.ContainerFromItem(item);
        var args = (ContextMenuEventArgs)Activator.CreateInstance(typeof(ContextMenuEventArgs),
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, [row, true], null)!;
        args.RoutedEvent = FrameworkElement.ContextMenuOpeningEvent;
        row.RaiseEvent(args);
        Sta.DoEvents();
        return args.Handled;
    }

    [Fact]
    public void Enter_OnListOrHeader_Starts_InAPageField_Saves() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var started = new List<string>();
        TextBoxPage? page = null;
        var w = NewWindow(pm, startSession: started.Add, tab: _ => page = new TextBoxPage());
        try
        {
            Show(w);
            w.Open("work");
            Sta.DoEvents();

            // On the profile list: Start session.
            FocusIn(w, (IInputElement)w.ProfileList.ItemContainerGenerator.ContainerFromItem(w.ProfileList.SelectedItem));
            Press(Key.Enter);
            Assert.Equal(["work"], started);

            // On the header (its Start button).
            FocusIn(w, w.StartButton);
            Press(Key.Enter);
            Assert.Equal(["work", "work"], started);

            // In a page's field, clean: nothing. Dirty: Save, as the old window's Enter; never a session.
            FocusIn(w, page!.Field);
            Press(Key.Enter);
            Assert.Equal(0, page.Saves);
            page.Field.Text = "edited";
            Press(Key.Enter);
            Assert.Equal(1, page.Saves);
            Assert.Equal(2, started.Count);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void TabOrder_Sidebar_NewProfile_Header_Tabs_Page_Footer() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make(signedIn: true);
        using var _h = home;
        var view = new UsageView();
        view.Seed(new Dictionary<string, UsageReading> { ["personal"] = new("personal", DateTimeOffset.Now, "Max", [new UsageWindow("5h", 42, null)]) });
        TextBoxPage? page = null;
        var w = NewWindow(pm, usage: view, tab: _ => page = new TextBoxPage());
        try
        {
            Show(w);
            w.Open("personal");
            Sta.DoEvents();
            page!.Field.Text = "edited"; // Revert and Save show
            Sta.DoEvents();
            var first = (UIElement)w.ProfileList.ItemContainerGenerator.ContainerFromItem(w.ProfileList.SelectedItem);
            FocusIn(w, first);

            var seen = new List<object>();
            for (var i = 0; i < 60; i++)
            {
                if (!((UIElement)WpfWindowTestUtil.FocusedIn(w)!).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next))) break;
                Sta.DoEvents();
                var now = WpfWindowTestUtil.FocusedIn(w);
                if (ReferenceEquals(now, first)) break;
                seen.Add(now!);
            }
            int At(Func<object, bool> match, string what)
            {
                var i = seen.FindIndex(o => match(o));
                Assert.True(i >= 0, $"{what} isn't in the tab order: " + string.Join(", ", seen.Select(Describe)));
                return i;
            }
            int Inside(DependencyObject owner, string what) => At(o => MainWindow.IsInside(o as DependencyObject, owner), what);
            var order = new[]
            {
                Inside(w.AppList, "the app list"),
                At(o => o == w.NewProfileButton, "New profile"),
                At(o => o == w.StartButton, "Start session"),
                At(o => o == w.MoreButton, "⋯"),
                At(o => o == w.UsageRefreshButton, "Refresh"),
                Inside(w.TabList, "the tabs"),
                At(o => o == page.Field, "the page"),
                At(o => o == w.RevertButton, "Revert"),
                At(o => o == w.SaveButton, "Save"),
            };
            Assert.True(order.SequenceEqual(order.Order()), string.Join(", ", seen.Select(Describe)));
            Assert.DoesNotContain(w.DefaultButton, seen); // personal is the default: the button is off, so skipped
            Assert.DoesNotContain(seen, o => MainWindow.IsInside(o as DependencyObject, w.CommandBarPanel)); // closed: not in the order
        }
        finally
        {
            page?.Revert();
            w.Close();
        }
    });

    static string Describe(object? o) =>
        o is FrameworkElement { Name.Length: > 0 } fe ? fe.Name : o is FrameworkElement f ? f.GetType().Name + "(" + f.DataContext?.GetType().Name + ")" : o?.GetType().Name ?? "-";

    // ---------- the title-bar search button is clickable: Windows hit-tests it as client, not caption ----------

    [Fact]
    public void CommandBarButton_IsHitTestedAsClient_NotCaption() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var w = NewWindow(pm);
        try
        {
            w.ShowInTaskbar = false;
            w.ShowActivated = false;
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = -20000;
            w.Top = -20000;
            WpfHost.ShowModeless(w, Backdrop.None);
            w.Open("personal");
            Sta.DoEvents();
            var hwnd = new WindowInteropHelper(w).Handle;
            var b = w.CommandBarButton;
            var centre = b.PointToScreen(new Point(b.ActualWidth / 2, b.ActualHeight / 2));
            var caption = w.PointToScreen(new Point(w.ActualWidth - 200, 12)); // between the button and the caption buttons
            Assert.Equal(HtClient, HitTest(hwnd, centre));
            Assert.Equal(HtCaption, HitTest(hwnd, caption)); // the test can tell the two apart

            // And a click there opens the bar.
            Invoke(b);
            Assert.True(w.IsCommandBarOpen);
        }
        finally { w.Close(); }
    });

    const int HtClient = 1, HtCaption = 2, WmNcHitTest = 0x0084;

    static int HitTest(IntPtr hwnd, Point screen)
    {
        var lp = ((int)screen.Y << 16) | ((int)screen.X & 0xFFFF);
        return (int)SendMessage(hwnd, WmNcHitTest, IntPtr.Zero, (IntPtr)lp);
    }

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    // ---------- title, names, colours, the check badge ----------

    [Fact]
    public void Title_DefaultName_Colours_AndCheckBadge() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var pages = new Dictionary<string, FakePage>();
        var services = new ShellServices(pm)
        {
            TryRunning = _ => [],
            LastCheck = i => i.Name == "work" ? new ShellCheck(CheckStatus.Ok, "10:00") : null,
            RunCli = _ => (0, ""),
        };
        var w = new MainWindow(services, new FakePrompts(), tab: k => pages[k] = new FakePage(k));
        try
        {
            Show(w);
            w.Open("work");
            Sta.DoEvents();
            Assert.Equal("clauderoo", w.Title);
            pages["account"].IsDirty = true;
            Sta.DoEvents();
            Assert.Equal("clauderoo •", w.Title);
            pages["account"].IsDirty = false;
            Sta.DoEvents();
            Assert.Equal("clauderoo", w.Title);

            Assert.Equal("Set as default", AutomationProperties(w.DefaultButton));
            w.Open("personal");
            Sta.DoEvents();
            Assert.Equal("Default", AutomationProperties(w.DefaultButton));

            // Avatars in each profile's colour, in the list and the header.
            var avatars = Visible<ContentControl>(w.ProfileList).Where(c => c.Content is string).ToList();
            Assert.Equal(["personal", "work"], avatars.Select(a => (string)a.Content));
            Assert.All(avatars, a => Assert.Equal(((SolidColorBrush)ProfileColors.Brush((string)a.Content)).Color, ((SolidColorBrush)a.Background).Color));
            var header = Visible<ContentControl>(w.HeaderPanel).Single(c => c.Content is string);
            Assert.Equal(((SolidColorBrush)ProfileColors.Brush("personal")).Color, ((SolidColorBrush)header.Background).Color);

            // The check badge: data from LastCheck (T10), never for home.
            var items = w.Model.Profiles.ToDictionary(p => p.Name);
            Assert.Equal(new ShellCheck(CheckStatus.Ok, "10:00"), items["work"].Check);
            Assert.Null(items["personal"].Check);
            Assert.Contains(Visible<StackPanel>(w.ProfileList), t => t.Name == "CheckBadge");
            Assert.Contains(Visible<DecorativeSymbol>(w.ProfileList),
                g => g.Name == "CheckGlyph" && g.Symbol == Wpf.Ui.Controls.SymbolRegular.CheckmarkCircle24);
            Assert.Contains(Visible<TextBlock>(w.ProfileList), t => t.Name == "CheckTime" && t.Text == "10:00");
        }
        finally { w.Close(); }
    });

    // ---------- ProfilesChanged, and updates in place ----------

    [Fact]
    public void ProfilesChanged_UpdatesCountsAndHeader_KeepsThePage() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var pages = new Dictionary<string, FakePage>();
        var services = new ShellServices(pm) { RunCli = _ => (0, ""), TryRunning = _ => [] };
        var w = new MainWindow(services, new FakePrompts(), tab: k => pages[k] = new FakePage(k));
        try
        {
            Show(w);
            w.Open("work", "folders");
            Sta.DoEvents();
            var page = w.Model.Page!;
            ((FakePage)page).IsDirty = true; // an unsaved edit elsewhere on it stays
            var dir = Path.Combine(home.Paths.Root, "proj");
            Directory.CreateDirectory(dir);
            pm.Map("work", dir); // what a page saves right away
            services.ProfilesChanged();
            Sta.DoEvents();
            Assert.Contains(w.Model.Tabs, t => t.Caption == "Folders (1)");
            Assert.Equal(["Account", "Folders (1)", "Environment", "Sharing"], w.TabList.Items.Cast<ShellTab>().Select(t => t.Caption));
            Assert.Same(page, w.Model.Page);
            Assert.True(((FakePage)page).IsDirty);
            Assert.Equal("1", w.Model.AppItems[0].Meta);
            ((FakePage)page).IsDirty = false;
        }
        finally { w.Close(); }
    });

    [Fact]
    public void UsageAndRunning_UpdateRowsInPlace_FocusStays() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make(signedIn: true);
        using var _h = home;
        var view = new UsageView();
        var w = NewWindow(pm, usage: view);
        try
        {
            Show(w);
            w.Open("personal");
            Sta.DoEvents();
            var list = w.Model.Profiles;
            var row = list[0];
            var container = (IInputElement)w.ProfileList.ItemContainerGenerator.ContainerFromItem(row);
            FocusIn(w, container);
            var tabs = w.Model.Tabs;

            view.Seed(new Dictionary<string, UsageReading> { ["personal"] = new("personal", DateTimeOffset.Now, "Max", [new UsageWindow("5h", 42, null)]) });
            w.Model.ApplyRunning([new RunningSession("personal", 1, DateTime.UtcNow)]);
            Sta.DoEvents();

            Assert.Same(list, w.Model.Profiles);           // the same list ...
            Assert.Same(row, w.Model.Profiles[0]);         // ... and row, updated
            Assert.Equal("someone@example.com · 5h 42%", row.Subline);
            Assert.True(row.IsRunning);
            Assert.Same(tabs, w.Model.Tabs);               // no tab counts worked out again
            Assert.Same(w.Model.Profiles, w.ProfileList.ItemsSource);
            Assert.Same(container, WpfWindowTestUtil.FocusedIn(w));
        }
        finally { w.Close(); }
    });
}
