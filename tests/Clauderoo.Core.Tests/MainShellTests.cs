using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Clauderoo.Tray;
using WpfButton = System.Windows.Controls.Button;
using WpfProgressBar = System.Windows.Controls.ProgressBar;

namespace Clauderoo.Core.Tests;

/// <summary>A page that records what the shell does to it.</summary>
internal sealed class FakePage(string title) : IShellPage
{
    private bool _dirty;
    public string Title { get; } = title;
    public bool IsDirty
    {
        get => _dirty;
        set { _dirty = value; DirtyChanged?.Invoke(); }
    }
    public List<string?> Loads { get; } = [];
    public int Saves { get; private set; }
    public int Reverts { get; private set; }
    public bool SaveSucceeds { get; set; } = true;
    public event Action? DirtyChanged;
    public void Load(string? profile) => Loads.Add(profile);
    public bool Save()
    {
        Saves++;
        if (SaveSucceeds) IsDirty = false;
        return SaveSucceeds;
    }
    public void Revert()
    {
        Reverts++;
        IsDirty = false;
    }
}

/// <summary>The shell's dialogs, answered by the test.</summary>
internal sealed class FakePrompts : IShellPrompts
{
    public readonly Queue<string?> Names = new();
    public readonly List<(string Title, string Prompt, string? Initial, Func<string, string?> Rule)> NameAsks = [];
    public bool ConfirmAnswer = true;
    public readonly List<string> Confirms = [], Verbs = [];
    public readonly List<string> Infos = [];
    public NewProfileResult? NewResult;
    public readonly List<IReadOnlyList<string>> NewAsks = [];

    public string? AskName(string title, string prompt, string? initial, Func<string, string?> rule)
    {
        NameAsks.Add((title, prompt, initial, rule));
        return Names.Count > 0 ? Names.Dequeue() : null;
    }

    // Recorded as the box reads: the heading, a blank line, the text.
    public bool Confirm(string? heading, string text, string verb)
    {
        Verbs.Add(verb);
        Confirms.Add(heading == null ? text : heading + Environment.NewLine + Environment.NewLine + text);
        return ConfirmAnswer;
    }

    public void Inform(string text) => Infos.Add(text);

    public NewProfileResult? AskNewProfile(IReadOnlyList<string> existing)
    {
        NewAsks.Add(existing);
        return NewResult;
    }
}

// The main window: the sidebar and header (MainShellModel), the dirty-page guard, keys, usage and the Account page.
// Replaces ProfilesLayoutTests' and ProfilesFormMinorTests' assertions about the list, the header and the home tab.
[Collection(WpfCollection.Name)]
public class MainShellTests
{
    static readonly DateTime Now = new(2026, 11, 19, 10, 0, 0);

    static (ProfileManager, TempHome) Make(bool signedIn = false)
    {
        var home = new TempHome();
        if (signedIn)
            File.WriteAllText(Path.Combine(home.Dir, ".claude.json"), """{"oauthAccount":{"emailAddress":"someone@example.com"}}""");
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => Now, new FakeSecretStore(), new FakeGcloud(), new FakeSecretStore())
        { HelperExe = @"C:\x\clauderoo.exe" };
        pm.Init();
        pm.Add("work");
        pm.SetDefault("personal");
        return (pm, home);
    }

    /// <summary>A model whose pages are fakes, kept by key (the last one made for each).</summary>
    sealed class Rig
    {
        public readonly List<string> Asked = [];
        public LeaveAnswer Answer = LeaveAnswer.Cancel;
        public readonly Dictionary<string, FakePage> Pages = new();
        public readonly MainShellModel Model;

        public readonly FakePrompts Prompts = new();
        public readonly ShellServices Services;
        public readonly List<string> Started = [];

        public Rig(ProfileManager pm, UsageView? usage = null, WriteGate? gate = null)
        {
            Services = new ShellServices(pm) { Usage = usage, Gate = gate, StartSession = Started.Add, TryRunning = _ => [] };
            Model = new MainShellModel(Services, q => { Asked.Add(q); return Answer; }, Prompts,
                tab: k => Pages[k] = new FakePage(k), app: k => Pages[k] = new FakePage(k));
        }

        public FakePage Page => (FakePage)Model.Page!;
    }

    // ---------- the list ----------

    [Fact]
    public void Shell_ListsProfiles_DefaultAndRunningMarked()
    {
        var (pm, home) = Make();
        using var _h = home;
        var rig = new Rig(pm);
        rig.Model.Reload(null);
        rig.Model.ApplyRunning([new RunningSession("work", 42, DateTime.UtcNow)]);

        var items = rig.Model.Profiles;
        Assert.Equal(["personal", "work"], items.Select(i => i.Name));
        Assert.True(items[0].IsDefault);
        Assert.True(items[0].IsHome);
        Assert.False(items[0].IsRunning);
        Assert.False(items[1].IsDefault);
        Assert.True(items[1].IsRunning);
        Assert.Equal(1, items[1].Running);
        // The row's accessible name, as the old list's.
        Assert.Equal("personal, default, home — Claude login · not signed in", items[0].AccessibleName);
        Assert.Equal("work — Claude login · not signed in", items[1].AccessibleName);
        // The sidebar's app section.
        Assert.Equal(["folders-launcher", "conversations", "auto-switch", "settings"], rig.Model.AppItems.Select(a => a.Key));
        Assert.Equal(["Folders & launcher", "Conversations", "Auto-switch", "Settings"], rig.Model.AppItems.Select(a => a.Title));
    }

    [Fact]
    public void Shell_SelectProfile_LoadsTabs_TitleAndSubline()
    {
        var (pm, home) = Make();
        using var _h = home;
        var dir = Path.Combine(home.Paths.Root, "proj");
        Directory.CreateDirectory(dir);
        pm.Map("work", dir);
        pm.SetEnv("work", [new("A", "1"), new("B", "2")], []);
        var rig = new Rig(pm);
        rig.Model.Reload(null);

        // The first profile is shown first; home has no Environment tab.
        Assert.Equal("personal", rig.Model.SelectedProfile);
        Assert.Equal(["Account", "Folders", "Sharing"], rig.Model.Tabs.Select(t => t.Caption));
        Assert.Equal(["account", "folders", "sharing"], rig.Model.Tabs.Select(t => t.Key));
        Assert.Equal(["Default", "Home"], rig.Model.Labels);

        Assert.True(rig.Model.SelectProfile("work"));
        Assert.Equal(["Account", "Folders (1)", "Environment (2)", "Sharing"], rig.Model.Tabs.Select(t => t.Caption));
        Assert.Equal("account", rig.Model.TabKey);
        Assert.Equal(["work"], rig.Pages["account"].Loads);
        Assert.Equal("work", rig.Model.HeaderName);
        Assert.Equal("Claude login · not signed in", rig.Model.HeaderSubline);
        Assert.Empty(rig.Model.Labels);
        Assert.True(rig.Model.CanSetDefault);
        Assert.True(rig.Model.CanStart);

        rig.Model.ApplyRunning([new RunningSession("work", 1, DateTime.UtcNow)]);
        Assert.Equal("Claude login · not signed in · ● 1 running", rig.Model.HeaderSubline);

        // A tab stays picked across profiles that have it; home falls back to Account for Environment.
        Assert.True(rig.Model.SelectTab("env"));
        Assert.Equal(["work"], rig.Pages["env"].Loads);
        Assert.True(rig.Model.SelectProfile("personal"));
        Assert.Equal("account", rig.Model.TabKey);
        Assert.True(rig.Model.SelectTab("folders"));
        Assert.True(rig.Model.SelectProfile("work"));
        Assert.Equal("folders", rig.Model.TabKey);

        // An app page replaces the profile view: no profile selected, its title in the header.
        Assert.True(rig.Model.OpenPage("settings"));
        Assert.Null(rig.Model.SelectedProfile);
        Assert.Equal("settings", rig.Model.PageKey);
        Assert.Equal("Settings", rig.Model.HeaderName);
        Assert.Equal([null], rig.Pages["settings"].Loads);
        Assert.False(rig.Model.CanStart);
        Assert.Empty(rig.Model.Tabs);
    }

    [Fact]
    public void Shell_Open_ProfileAndPage()
    {
        var (pm, home) = Make();
        using var _h = home;
        var rig = new Rig(pm);
        rig.Model.Open("work", "sharing");
        Assert.Equal("work", rig.Model.SelectedProfile);
        Assert.Equal("sharing", rig.Model.TabKey);
        rig.Model.Open(null, "conversations");
        Assert.Equal("conversations", rig.Model.PageKey);
        rig.Model.Open("personal", null);
        Assert.Equal("personal", rig.Model.SelectedProfile);
        Assert.Throws<ArgumentException>(() => rig.Model.Open(null, "nope"));
    }

    // ---------- the guard ----------

    [Fact]
    public void Shell_DirtyPage_NavigateAway_AsksAndRespectsCancel()
    {
        var (pm, home) = Make();
        using var _h = home;
        var rig = new Rig(pm);
        rig.Model.Open("work", null);
        var page = rig.Page;
        page.IsDirty = true;

        // Cancel: nothing moves, whatever the way out.
        rig.Answer = LeaveAnswer.Cancel;
        Assert.False(rig.Model.SelectProfile("personal"));
        Assert.False(rig.Model.SelectTab("folders"));
        Assert.False(rig.Model.OpenPage("settings"));
        Assert.False(rig.Model.CanClose());
        Assert.False(rig.Model.StartSession());
        Assert.Equal("work", rig.Model.SelectedProfile);
        Assert.Equal("account", rig.Model.TabKey);
        Assert.Same(page, rig.Model.Page);
        Assert.True(page.IsDirty);
        Assert.Equal(0, page.Saves + page.Reverts);
        // Today's ConfirmLeave question, once per attempt.
        Assert.Equal(Enumerable.Repeat("Save changes to work?", 5), rig.Asked);
        Assert.Equal("clauderoo", MainShellModel.LeaveCaption);

        // Save, and it fails: stays.
        rig.Answer = LeaveAnswer.Save;
        page.SaveSucceeds = false;
        Assert.False(rig.Model.SelectTab("folders"));
        Assert.Equal(1, page.Saves);
        Assert.Same(page, rig.Model.Page);

        // Save, and it works: moves on.
        page.SaveSucceeds = true;
        Assert.True(rig.Model.SelectTab("folders"));
        Assert.Equal(2, page.Saves);
        Assert.Equal("folders", rig.Model.TabKey);

        // Don't save: the edits are thrown away, then it moves on.
        var folders = rig.Page;
        folders.IsDirty = true;
        rig.Answer = LeaveAnswer.Discard;
        Assert.True(rig.Model.SelectProfile("personal"));
        Assert.Equal(1, folders.Reverts);
        Assert.Equal("personal", rig.Model.SelectedProfile);

        // A clean page never asks.
        rig.Asked.Clear();
        Assert.True(rig.Model.OpenPage("settings"));
        Assert.True(rig.Model.CanClose());
        Assert.Empty(rig.Asked);

        // An app page asks with its own title.
        rig.Page.IsDirty = true;
        rig.Answer = LeaveAnswer.Cancel;
        Assert.False(rig.Model.SelectProfile("work"));
        Assert.Equal(["Save changes to settings?"], rig.Asked);
    }

    [Fact]
    public void Shell_DirtyPage_ClosingTheWindow_AsksAndRespectsCancel() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var pages = new Dictionary<string, FakePage>();
        var w = NewWindow(pm, tab: k => pages[k] = new FakePage(k));
        var asked = new List<string>();
        var answer = LeaveAnswer.Cancel;
        w.AskLeave = q => { asked.Add(q); return answer; };
        try
        {
            Show(w);
            w.Open("work");
            Sta.DoEvents();
            pages["account"].IsDirty = true;
            w.Close();
            Sta.DoEvents();
            Assert.True(w.IsVisible);
            Assert.Equal(["Save changes to work?"], asked);
            answer = LeaveAnswer.Discard;
        }
        finally { w.Close(); }
        Assert.False(w.IsVisible);
        Assert.Equal(1, pages["account"].Reverts);

        // The message box: Yes saves, No throws the changes away, anything else cancels.
        Assert.Equal(LeaveAnswer.Save, MainWindow.ToLeaveAnswer(MessageBoxResult.Yes));
        Assert.Equal(LeaveAnswer.Discard, MainWindow.ToLeaveAnswer(MessageBoxResult.No));
        Assert.Equal(LeaveAnswer.Cancel, MainWindow.ToLeaveAnswer(MessageBoxResult.Cancel));
        Assert.Equal(LeaveAnswer.Cancel, MainWindow.ToLeaveAnswer(MessageBoxResult.None));
    });

    [Fact]
    public void Shell_DirtyPage_WindowsEndingTheSession_ClosesWithoutAsking() => Sta.RunWpf(() =>
    {
        // Signing out or shutting down: nobody is there to answer "Save changes?", so the window just closes.
        var (pm, home) = Make();
        using var _h = home;
        var pages = new Dictionary<string, FakePage>();
        var w = NewWindow(pm, tab: k => pages[k] = new FakePage(k));
        var asked = new List<string>();
        w.AskLeave = q => { asked.Add(q); return LeaveAnswer.Cancel; };
        try
        {
            Show(w);
            w.Open("work");
            Sta.DoEvents();
            pages["account"].IsDirty = true;
            w.OnSessionEnding(null, new Microsoft.Win32.SessionEndingEventArgs(Microsoft.Win32.SessionEndReasons.SystemShutdown));
            w.Close();
            Sta.DoEvents();
            Assert.False(w.IsVisible);
            Assert.Empty(asked);
            Assert.Equal(0, pages["account"].Saves);
        }
        finally { if (w.IsVisible) { w.AskLeave = _ => LeaveAnswer.Discard; w.Close(); } }
    });

    [Fact]
    public void Shell_SessionEndCancelled_ClosingAsksAgain() => Sta.RunWpf(() =>
    {
        // Another app refused the shutdown (WM_ENDSESSION with wParam 0): the edits are still there, so ask again.
        var (pm, home) = Make();
        using var _h = home;
        var pages = new Dictionary<string, FakePage>();
        var w = NewWindow(pm, tab: k => pages[k] = new FakePage(k));
        var asked = new List<string>();
        var answer = LeaveAnswer.Cancel;
        w.AskLeave = q => { asked.Add(q); return answer; };
        try
        {
            Show(w);
            w.Open("work");
            Sta.DoEvents();
            pages["account"].IsDirty = true;
            w.OnSessionEnding(null, new Microsoft.Win32.SessionEndingEventArgs(Microsoft.Win32.SessionEndReasons.Logoff));
            SendMessage(new System.Windows.Interop.WindowInteropHelper(w).Handle, 0x16 /* WM_ENDSESSION */, IntPtr.Zero, IntPtr.Zero);
            w.Close();
            Sta.DoEvents();
            Assert.Equal(["Save changes to work?"], asked);
            Assert.True(w.IsVisible); // Cancel kept it
            answer = LeaveAnswer.Discard;
        }
        finally { w.Close(); }
        Assert.False(w.IsVisible);
    });

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [Fact]
    public void Shell_SaveRevert_VisibleOnlyWhenDirty() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var pages = new Dictionary<string, FakePage>();
        var w = NewWindow(pm, tab: k => pages[k] = new FakePage(k));
        try
        {
            Show(w);
            w.Open("work");
            Sta.DoEvents();
            var model = w.Model;
            Assert.False(model.SaveRevertVisible);
            Assert.Equal(Visibility.Collapsed, w.SaveButton.Visibility);
            Assert.Equal(Visibility.Collapsed, w.RevertButton.Visibility);

            var changed = new List<string?>();
            model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
            pages["account"].IsDirty = true;
            Sta.DoEvents();
            Assert.Contains(nameof(MainShellModel.SaveRevertVisible), changed);
            Assert.True(model.SaveRevertVisible);
            Assert.Equal(Visibility.Visible, w.SaveButton.Visibility);
            Assert.Equal(Visibility.Visible, w.RevertButton.Visibility);
            Assert.Equal("_Save", w.SaveButton.Content);
            Assert.Equal("Revert", w.RevertButton.Content);

            Invoke(w.SaveButton);
            Sta.DoEvents();
            Assert.Equal(1, pages["account"].Saves);
            Assert.Equal(Visibility.Collapsed, w.SaveButton.Visibility);

            pages["account"].IsDirty = true;
            Invoke(w.RevertButton);
            Sta.DoEvents();
            Assert.Equal(1, pages["account"].Reverts);
            Assert.Equal(Visibility.Collapsed, w.RevertButton.Visibility);

            // Ctrl+S saves, as today.
            pages["account"].IsDirty = true;
            Binding(w, Key.S, ModifierKeys.Control).Command.Execute(null);
            Assert.Equal(2, pages["account"].Saves);

            // Saved while a session of it runs: the old restart note.
            Assert.Equal("", model.RestartNote);
            model.ApplyRunning([new RunningSession("work", 1, DateTime.UtcNow)]);
            Assert.Equal("Running sessions pick up changes when restarted.", model.RestartNote);
            model.SelectProfile("personal");
            Assert.Equal("", model.RestartNote);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void RefreshList_Dirty_RefreshesOnlyTheDefaultMarker()
    {
        var (pm, home) = Make();
        using var _h = home;
        var rig = new Rig(pm);
        rig.Model.Open("work", null);
        var page = rig.Page;
        page.IsDirty = true; // an unsaved edit
        Assert.True(rig.Model.CanSetDefault);

        pm.SetDefault("work"); // e.g. auto-switch, or the tray's own Set default
        rig.Model.RefreshList();

        // The unsaved edit is still there (the same page, not loaded again) ...
        Assert.Same(page, rig.Model.Page);
        Assert.True(page.IsDirty);
        Assert.Equal(["work"], page.Loads);
        Assert.Empty(rig.Asked);
        // ... and the star moved: work is the default, personal isn't, and Set default is off for work.
        var infos = rig.Model.Profiles.ToDictionary(i => i.Name);
        Assert.True(infos["work"].IsDefault);
        Assert.False(infos["personal"].IsDefault);
        Assert.Contains("Default", rig.Model.Labels);
        Assert.False(rig.Model.CanSetDefault);

        // Clean: the list is read again and the page reloaded.
        page.IsDirty = false;
        pm.Add("ci");
        rig.Model.RefreshList();
        Assert.Equal(["personal", "work", "ci"], rig.Model.Profiles.Select(p => p.Name));
        Assert.Equal("work", rig.Model.SelectedProfile);
    }

    [Fact]
    public async Task Shell_SetDefault_MovesTheStar()
    {
        var (pm, home) = Make();
        using var _h = home;
        var rig = new Rig(pm);
        rig.Model.Open("work", null);
        await rig.Model.SetDefaultAsync();
        Assert.Equal("work", pm.Config.DefaultProfile);
        Assert.False(rig.Model.CanSetDefault);
        Assert.Equal("Default is now work. New terminals will use it.", rig.Model.Status);
        Assert.True(rig.Model.Profiles.Single(p => p.Name == "work").IsDefault);
    }

    // ---------- keys ----------

    [Fact]
    public void Shell_StartSession_Enter_StartsSelected() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var started = new List<string>();
        var w = NewWindow(pm, startSession: started.Add);
        try
        {
            Show(w);
            w.Open("work");
            Sta.DoEvents();
            Assert.False(w.StartButton.IsDefault); // Enter is the window's: see Enter_OnListOrHeader_Starts_InAPageField_Saves
            Assert.Equal("Start session", AutomationProperties(w.StartButton));
            Invoke(w.StartButton);
            Assert.Equal(["work"], started);
            // Ctrl+Enter still starts it, as in the old window.
            Binding(w, Key.Enter, ModifierKeys.Control).Command.Execute(null);
            Assert.Equal(["work", "work"], started);

            // An app page has nothing to start.
            w.Open(page: "settings");
            Sta.DoEvents();
            Assert.False(w.StartButton.IsEnabled);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Shell_CtrlN_OpensNewProfile() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var prompts = new FakePrompts { NewResult = new NewProfileResult("client-x", Providers.Login) };
        var pages = new Dictionary<string, FakePage>();
        var w = NewWindow(pm, prompts: prompts, tab: k => pages[k] = new FakePage(k));
        var asked = new List<string>();
        w.AskLeave = q => { asked.Add(q); return LeaveAnswer.Cancel; };
        try
        {
            Show(w);
            w.Open("work");
            Sta.DoEvents();

            // Unsaved edits: the question first; Cancel and nothing is asked or made.
            pages["account"].IsDirty = true;
            Binding(w, Key.N, ModifierKeys.Control).Command.Execute(null);
            Assert.Equal(["Save changes to work?"], asked);
            Assert.Empty(prompts.NewAsks);
            pages["account"].IsDirty = false;

            // The dialog gets the names that exist; the profile is made, shown, and the old message says what's next.
            Binding(w, Key.N, ModifierKeys.Control).Command.Execute(null);
            Assert.Equal(["personal", "work"], Assert.Single(prompts.NewAsks));
            Assert.True(pm.Config.Profiles.ContainsKey("client-x"));
            Assert.Equal("client-x", w.Model.SelectedProfile);
            Assert.StartsWith("Profile 'client-x' created. Start a session in it to sign in.", w.Model.Status);

            // Another sign-in: the old window's words for it.
            prompts.NewResult = new NewProfileResult("api", Providers.ApiKey);
            Invoke(w.NewProfileButton); // the sidebar's New profile
            Assert.Equal(2, prompts.NewAsks.Count);
            Assert.StartsWith("Profile 'api' created. Enter its API key details, then save.", w.Model.Status);

            // Cancelled: nothing.
            prompts.NewResult = null;
            Binding(w, Key.N, ModifierKeys.Control).Command.Execute(null);
            Assert.Equal(4, pm.Config.Profiles.Count); // personal, work, client-x, api
        }
        finally { w.Close(); }
    });

    // ---------- usage ----------

    [Fact]
    public void Shell_Usage_BarsInLight_TilesInDark() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make(signedIn: true);
        using var _h = home;
        var view = new UsageView();
        var at = DateTimeOffset.Now;
        view.Seed(new Dictionary<string, UsageReading>
        {
            ["personal"] = new("personal", at, "Max", [new UsageWindow("5h", 42, null), new UsageWindow("7d", 63, null)]),
        });
        var w = NewWindow(pm, usage: view);
        try
        {
            ThemeService.Apply(AppTheme.Light);
            Show(w);
            w.Open("personal");
            Sta.DoEvents();
            Assert.True(w.Model.UsageVisible);
            Assert.Equal(["5-hour", "7-day"], w.Model.UsageRows.Select(r => r.Name));
            Assert.Equal("5-hour usage: 42%", w.Model.UsageRows[0].AccessibleName);
            Assert.True(w.UsageBars.IsVisible);
            Assert.False(w.UsageTiles.IsVisible);
            Assert.Equal(2, Visible<WpfProgressBar>(w.UsageBars).Count);

            ThemeService.Apply(AppTheme.Dark);
            Sta.DoEvents();
            Assert.False(w.UsageBars.IsVisible);
            Assert.True(w.UsageTiles.IsVisible);
            Assert.Equal(2, Visible<WpfProgressBar>(w.UsageTiles).Count);
        }
        finally
        {
            w.Close();
            ThemeService.Apply(AppTheme.Light);
        }
    });

    [Fact]
    public void SignedOut_ShowsNoUsage_AndSaysItOnce() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var view = new UsageView();
        view.Seed(new Dictionary<string, UsageReading> { ["work"] = new("work", DateTimeOffset.Now, "pro", [new UsageWindow("5h", 50, null)]) });
        var w = NewWindow(pm, usage: view);
        try
        {
            Show(w);
            w.Open("work"); // never signed in
            Sta.DoEvents();
            Assert.False(w.Model.UsageVisible);
            Assert.Empty(Visible<WpfProgressBar>(w));
            // Said once in the header and the page together (the sidebar is a list of its own).
            var said = Visible<TextBlock>(w.MainArea).Where(t => t.Text.Contains("ot signed in", StringComparison.Ordinal)).ToList();
            Assert.True(said.Count == 1, string.Join(" | ", said.Select(t => t.Text)));
        }
        finally { w.Close(); }
    });

    // ---------- the Account page ----------

    [Fact]
    public void Account_Home_ShowsSharedExplanationAndAccount() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make(signedIn: true);
        using var _h = home;
        var page = new AccountPage(new ShellServices(pm) { TryRunning = _ => [] });
        var shown = new List<(string Text, string Caption)>();
        page.ShowInfo = (text, caption) => shown.Add((text, caption));
        page.Load("personal");

        Assert.Equal("Account", page.Title);
        Assert.False(page.IsDirty);
        Assert.Equal("personal is your home profile", page.HomeHeading.Text);
        Assert.StartsWith("This is your own Claude setup (", page.HomeText.Text);
        Assert.Contains("shares its settings, plugins, skills, hooks, agents, commands and MCP servers with your other profiles",
            page.HomeText.Text);
        Assert.Equal("Signed in as someone@example.com", page.AccountText.Text);
        Assert.Equal(Visibility.Visible, page.HomeRow.Visibility);

        Invoke(page.WhatsSharedButton);
        var (text, caption) = Assert.Single(shown);
        Assert.Equal("What's shared?", caption);
        Assert.StartsWith("Your home profile is your normal Claude setup.", text);
        Assert.Contains("•  MCP servers", text);

        // Not signed in: says what to do.
        File.WriteAllText(Path.Combine(home.Dir, ".claude.json"), "{}");
        page.Load("personal");
        Assert.Equal("Not signed in — start a session to sign in.", page.AccountText.Text);

        // A Claude-login profile: no home explanation; its account, or how to sign in.
        page.Load("work");
        Assert.Equal(Visibility.Collapsed, page.HomeRow.Visibility);
        Assert.Equal("Start a session to sign in.", page.AccountText.Text);
        Assert.True(page.Save());
        page.Revert();
        Assert.False(page.IsDirty);
    });

    [Fact]
    public void Account_StartFolder_ChangeAndReset_SavedRightAway() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var dir = Path.Combine(home.Paths.Root, "start");
        Directory.CreateDirectory(dir);
        var page = new AccountPage(new ShellServices(pm) { TryRunning = _ => [] });
        string? title = null;
        page.PickFolder = (t, _) => { title = t; return dir; };
        page.Load("work");
        Assert.Equal("Your user folder", page.StartDirText.Text);
        Assert.False(page.ResetStartDirButton.IsEnabled);

        Invoke(page.ChangeStartDirButton);
        Assert.Equal("Choose the folder work's sessions start in", title);
        Assert.Equal(dir, pm.Get("work").StartDir);
        Assert.Equal(dir, page.StartDirText.Text);
        Assert.Equal($"work's sessions now start in {dir}.", page.ResultText.Text);
        Assert.True(page.ResetStartDirButton.IsEnabled);

        Invoke(page.ResetStartDirButton);
        Assert.Null(pm.Get("work").StartDir);
        Assert.Equal("work's sessions now start in your user folder.", page.ResultText.Text);

        // Cancelled: nothing changes.
        page.PickFolder = (_, _) => null;
        Invoke(page.ChangeStartDirButton);
        Assert.Null(pm.Get("work").StartDir);
    });

    [Fact]
    public void ShellPages_EveryKey_HasAPage()
    {
        foreach (var key in ShellPages.ProfileTabKeys) Assert.NotNull(ShellPages.ProfileTab(key));
        foreach (var key in ShellPages.AppPageKeys) Assert.NotNull(ShellPages.AppPage(key));
        Assert.Equal(["account", "folders", "env", "sharing"], ShellPages.ProfileTabKeys);
        Assert.Equal(["folders-launcher", "conversations", "auto-switch", "settings"], ShellPages.AppPageKeys);
        Assert.Throws<ArgumentException>(() => ShellPages.ProfileTab("nope"));
        Assert.Throws<ArgumentException>(() => ShellPages.AppPage("nope"));
    }

    [Fact]
    public void Shell_BothThemes_Render() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make(signedIn: true);
        using var _h = home;
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            var w = NewWindow(pm);
            try
            {
                Show(w);
                w.Open("personal");
                Sta.DoEvents();
                Assert.True(w.ActualWidth > 0);
                Assert.IsType<AccountPage>(w.Model.Page);
            }
            finally { w.Close(); }
        }
        ThemeService.Apply(AppTheme.Light);
    });

    // ---------- helpers ----------

    internal static MainWindow NewWindow(ProfileManager pm, Action<string>? startSession = null, FakePrompts? prompts = null,
        UsageView? usage = null, Func<string, IShellPage>? tab = null, WriteGate? gate = null,
        Func<IReadOnlyList<string>, (int, string)>? runCli = null)
    {
        var services = new ShellServices(pm)
        {
            TryRunning = _ => [],
            StartSession = startSession ?? (_ => { }),
            Usage = usage,
            Gate = gate,
            RunCli = runCli ?? (_ => (0, "")),
            Checks = new SetupChecks(), // its own, not the process's shared one, so tests don't see each other's checks
        };
        return new MainWindow(services, prompts ?? new FakePrompts(), tab: tab);
    }

    /// <summary>
    /// A key as the keyboard sends it: through the input manager to the focused element (PreviewKeyDown, then KeyDown,
    /// key bindings and access keys), on the shown, active window.
    /// </summary>
    internal static void Press(Key key)
    {
        var focused = Keyboard.FocusedElement as Visual ?? throw new InvalidOperationException("Nothing has keyboard focus.");
        var source = PresentationSource.FromVisual(focused)!;
        InputManager.Current.ProcessInput(new System.Windows.Input.KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });
        Sta.DoEvents();
    }

    /// <summary>Activates the off-screen window (keyboard focus needs it) and focuses <paramref name="e"/>.</summary>
    internal static void FocusIn(Window w, IInputElement e)
    {
        WpfWindowTestUtil.ActivateUntilActive(w);
        Keyboard.Focus(e);
        Sta.DoEvents();
        Assert.Same(e, Keyboard.FocusedElement);
    }

    internal static void Show(Window w)
    {
        w.ShowInTaskbar = false;
        w.ShowActivated = false;
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Left = -20000;
        w.Top = -20000;
        WpfHost.ShowModeless(w, Backdrop.None);
        Sta.DoEvents();
    }

    // The automation Invoke clicks on the dispatcher (Input priority): run it before returning.
    internal static void Invoke(WpfButton b)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)!).Invoke();
        Sta.DoEvents();
    }

    internal static string AutomationProperties(UIElement e) => System.Windows.Automation.AutomationProperties.GetName(e);

    internal static KeyBinding Binding(Window w, Key key, ModifierKeys mods) =>
        w.InputBindings.OfType<KeyBinding>().Single(b => b.Key == key && b.Modifiers == mods);

    internal static List<T> Visible<T>(DependencyObject root, bool needLoaded = true) where T : FrameworkElement
    {
        var found = new List<T>();
        void Walk(DependencyObject d)
        {
            if (d is FrameworkElement fe && (needLoaded ? !fe.IsVisible : fe.Visibility != Visibility.Visible)) return;
            if (d is T t) found.Add(t);
            var n = d is Visual ? VisualTreeHelper.GetChildrenCount(d) : 0;
            if (n == 0 && d is FrameworkElement f && !needLoaded)
                foreach (var c in LogicalTreeHelper.GetChildren(f).OfType<DependencyObject>()) Walk(c);
            for (var i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(d, i));
        }
        Walk(root);
        return found;
    }
}
