using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

// T17: every entry point opens the one main window (UiWindows), with the services the tray made at start.
[Collection(WpfCollection.Name)]
public class UiWindowsTests
{
    static readonly DateTime Now = new(2026, 12, 2, 10, 0, 0);

    static (ProfileManager, TempHome) Make()
    {
        var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => Now, new FakeSecretStore(), new FakeGcloud(), new FakeSecretStore())
        { HelperExe = @"C:\x\clauderoo.exe" };
        pm.Init();
        pm.Add("work");
        pm.SetDefault("personal");
        return (pm, home);
    }

    static void Close()
    {
        UiWindows.Main?.Close();
        UiWindows.Main = null;
    }

    [Fact]
    public void ShowProfiles_OpensTheMainWindow_OnTheDefault_OrOnAProfilesTab() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        UiWindows.Init(new ShellServices(pm) { TryRunning = _ => [] });
        try
        {
            var ready = 0;
            // Manage profiles…: no profile shown yet, so the default.
            UiWindows.ShowProfiles(null, () => { ready++; return true; });
            Sta.DoEvents();
            var w = Assert.IsType<MainWindow>(UiWindows.Main);
            Assert.True(w.IsVisible);
            Assert.Equal("personal", w.Model.SelectedProfile);

            // A tile's Profile settings…: that profile's Account tab, in the same window.
            UiWindows.ShowProfiles("work", () => { ready++; return true; }, tab: "account");
            Sta.DoEvents();
            Assert.Same(w, UiWindows.Main);
            Assert.Equal(("work", "account"), (w.Model.SelectedProfile, w.Model.TabKey));
            Assert.IsType<AccountPage>(w.Model.Page);

            // Manage profiles… again: the profile shown stays, and the list is read again (as the old window did).
            pm.Add("ci");
            UiWindows.ShowProfiles(null, () => { ready++; return true; });
            Sta.DoEvents();
            Assert.Equal("work", w.Model.SelectedProfile);
            Assert.Contains("ci", w.Model.Profiles.Select(p => p.Name));

            // From an app page: back to the default profile.
            UiWindows.ShowMain(null, "settings", () => { ready++; return true; });
            UiWindows.ShowProfiles(null, () => { ready++; return true; });
            Sta.DoEvents();
            Assert.Equal("personal", w.Model.SelectedProfile);
            Assert.Equal(1, ready); // asked only before the window existed
        }
        finally { Close(); }
    });

    [Fact]
    public void ShowProfiles_ConfigNotReady_OpensNothing() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        UiWindows.Init(new ShellServices(pm) { TryRunning = _ => [] });
        UiWindows.ShowProfiles("work", () => false, tab: "account");
        Assert.Null(UiWindows.Main);
    });

    [Fact]
    public void TheTraysNewProfile_ShownInTheMainWindow_AnotherSignInOnItsAccountTab() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        UiWindows.Init(new ShellServices(pm) { TryRunning = _ => [] });
        try
        {
            // The tray's dialog said "api", with an API key; the tray made it (Add) and hands it over.
            var report = pm.Add("api");
            Assert.True(UiWindows.ShowNewProfile(new NewProfileResult("api", Providers.ApiKey), report, () => true));
            Sta.DoEvents();
            var w = Assert.IsType<MainWindow>(UiWindows.Main);
            Assert.Equal(("api", "account"), (w.Model.SelectedProfile, w.Model.TabKey));
            var account = Assert.IsType<AccountPage>(w.Model.Page);
            Assert.Equal(Providers.ApiKey, account.SelectedProvider); // picked, to be filled in and saved
            Assert.True(account.IsDirty);
            Assert.StartsWith("Profile 'api' created. Enter its API key details, then save.", w.Model.Status);

            // Another one while that page has unsaved edits: the question first. Cancel keeps the page; the list
            // gains the new profile, and the tray says it instead (false).
            var asked = new List<string>();
            w.AskLeave = q => { asked.Add(q); return LeaveAnswer.Cancel; };
            var ci = pm.Add("ci");
            Assert.False(UiWindows.ShowNewProfile(new NewProfileResult("ci", Providers.Login), ci, () => true));
            Assert.Equal(["Save changes to api?"], asked);
            Assert.Same(account, w.Model.Page);
            Assert.Contains("ci", w.Model.Profiles.Select(p => p.Name));

            // No: the edits go, and a Claude login is shown with its own words.
            w.AskLeave = _ => LeaveAnswer.Discard;
            Assert.True(UiWindows.ShowNewProfile(new NewProfileResult("ci", Providers.Login), ci, () => true));
            Assert.Equal("ci", w.Model.SelectedProfile);
            Assert.StartsWith("Profile 'ci' created. Start a session in it to sign in.", w.Model.Status);
        }
        finally { Close(); }
    });

    [Fact]
    public void RefreshProfilesList_TheOpenMainWindowFollows() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        UiWindows.Init(new ShellServices(pm) { TryRunning = _ => [] });
        try
        {
            UiWindows.RefreshProfilesList(); // nothing open: nothing to do
            UiWindows.ShowProfiles("work", () => true);
            Sta.DoEvents();
            var w = UiWindows.Main!;
            pm.SetDefault("work"); // the tray's Set default, or an automatic switch
            UiWindows.RefreshProfilesList();
            Assert.True(w.Model.Profiles.Single(p => p.Name == "work").IsDefault);
            Assert.Contains("Default", w.Model.Labels);
        }
        finally { Close(); }
    });

    [Fact]
    public void WithoutTheTraysServices_NoWindowIsMade_ItSaysWhy() => Sta.RunWpf(() =>
    {
        var before = UiWindows.ServicesForTest;
        UiWindows.ServicesForTest = null;
        try
        {
            var e = Assert.Throws<InvalidOperationException>(() => UiWindows.ShowMain(null, "settings", () => true));
            Assert.Contains("UiWindows.Init", e.Message);
            Assert.Null(UiWindows.Main);
        }
        finally { UiWindows.ServicesForTest = before; }
    });

    /// <summary>A main window on fake pages and dialogs, made the one <see cref="UiWindows.Main"/>, shown off screen.</summary>
    static (MainWindow W, Dictionary<string, FakePage> Pages, FakePrompts Prompts) FakeMain(ProfileManager pm)
    {
        UiWindows.Init(new ShellServices(pm) { TryRunning = _ => [] });
        var pages = new Dictionary<string, FakePage>();
        var prompts = new FakePrompts();
        var w = new MainWindow(UiWindows.Services, prompts, tab: k => pages[k] = new FakePage(k));
        UiWindows.Main = w;
        MainShellTests.Show(w);
        return (w, pages, prompts);
    }

    [Fact]
    public void CloseForExit_DirtyMainWindow_CancelKeepsIt_DiscardClosesIt() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var (w, pages, _) = FakeMain(pm);
        var answer = LeaveAnswer.Cancel;
        var asked = new List<string>();
        w.AskLeave = q => { asked.Add(q); return answer; };
        var closed = false;
        w.Closed += (_, _) => closed = true;
        try
        {
            w.Open("work");
            Sta.DoEvents();
            pages["account"].IsDirty = true;

            // Cancel: the tray keeps running, and the window with its edits.
            Assert.False(UiWindows.CloseForExit());
            Sta.DoEvents();
            Assert.Equal(["Save changes to work?"], asked);
            Assert.True(w.IsVisible);
            Assert.False(closed);
            Assert.True(pages["account"].IsDirty);

            // Discard: the edits go and the window closes, so the tray may exit.
            answer = LeaveAnswer.Discard;
            Assert.True(UiWindows.CloseForExit());
            Assert.True(closed);
            Assert.False(w.IsVisible);
            Assert.Equal(1, pages["account"].Reverts);
        }
        finally
        {
            answer = LeaveAnswer.Discard; // a failed assertion above still closes it
            if (!closed) w.Close();
            UiWindows.Main = null;
        }
    });

    [Fact]
    public void ShowMain_AfterTheMainWindowClosed_OpensANewVisibleOne() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        UiWindows.Init(new ShellServices(pm) { TryRunning = _ => [] });
        try
        {
            UiWindows.ShowMain(null, "settings", () => true);
            Sta.DoEvents();
            var first = Assert.IsType<MainWindow>(UiWindows.Main);
            first.Close();
            Sta.DoEvents();
            Assert.Null(UiWindows.Main);

            UiWindows.ShowMain(null, "settings", () => true);
            Sta.DoEvents();
            var second = Assert.IsType<MainWindow>(UiWindows.Main);
            Assert.NotSame(first, second);
            Assert.True(second.IsVisible);
            Assert.Equal("settings", second.Model.PageKey);
        }
        finally { Close(); }
    });

    [Fact]
    public void NewProfileInMain_AsksInTheOpenWindow_CancelDoesNothing_ANameIsCreatedAndSelected() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        UiWindows.Main = null;
        Assert.False(UiWindows.NewProfileInMain()); // no window: the tray opens its own dialog

        var (w, _, prompts) = FakeMain(pm);
        try
        {
            w.Open("work");
            Sta.DoEvents();

            // Cancelled (null): nothing is made, the profile shown stays.
            prompts.NewResult = null;
            Assert.True(UiWindows.NewProfileInMain());
            Assert.Equal(["personal", "work"], prompts.NewAsks.Single());
            Assert.Equal(["personal", "work"], pm.List().Select(p => p.Name));
            Assert.Equal("work", w.Model.SelectedProfile);

            // A name: the profile is made and shown.
            prompts.NewResult = new NewProfileResult("ci", Providers.Login);
            Assert.True(UiWindows.NewProfileInMain());
            Sta.DoEvents();
            Assert.Contains("ci", pm.List().Select(p => p.Name));
            Assert.Equal("ci", w.Model.SelectedProfile);
            Assert.Contains("ci", w.Model.Profiles.Select(p => p.Name));
        }
        finally { Close(); }
    });
}
