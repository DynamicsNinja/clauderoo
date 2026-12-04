using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Clauderoo.Cli;
using Clauderoo.Tray;
using static Clauderoo.Core.Tests.MainShellTests;

namespace Clauderoo.Core.Tests;

// The Account tab for the other providers (Vertex, API key, Claude token) and switching provider. Ported from the old
// Profiles window's tests: ProfilesLayoutTests.Vertex_ModelsAreFolded_UnlessOneIsSet and LiveCheckTests' window tests;
// the rest pins the old window's Account-tab behaviour (validation, messages, saved secrets, Check setup, Copy results).
[Collection(WpfCollection.Name)]
public class AccountPageTests
{
    static readonly DateTime Now = new(2026, 11, 19, 10, 0, 0);
    const string Key = "sk-ant-api03-LIVE-KEY-abc";
    const string Token = "sk-ant-oat01-LIVE-TOKEN-xyz";

    sealed class FakeKeyTester : IApiKeyTester
    {
        public (bool? valid, string? error) Result { get; set; } = (true, null);
        public Task<(bool? valid, string? error)> TestAsync(string apiKey, Uri baseUrl, CancellationToken ct) => Task.FromResult(Result);
    }

    static (ProfileManager pm, TempHome home, FakeKeyTester tester) Make()
    {
        var home = new TempHome();
        var tester = new FakeKeyTester();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => Now, new FakeSecretStore(), new FakeGcloud(), new FakeSecretStore())
        { HelperExe = @"C:\x\clauderoo.exe", KeyTester = tester };
        pm.Init();
        pm.Add("work");
        pm.SetDefault("personal");
        return (pm, home, tester);
    }

    sealed class Rig
    {
        public readonly ShellServices Services;
        public readonly SetupChecks Checks = new();
        public readonly List<string> Errors = [];
        public readonly List<string> Confirms = [];
        public bool ConfirmAnswer = true;
        public int ProfilesChanged;

        public Rig(ProfileManager pm, WriteGate? gate = null)
        {
            Services = new ShellServices(pm) { TryRunning = _ => [], Checks = Checks, Gate = gate };
            Services.ProfilesChanged = () => ProfilesChanged++;
        }

        public AccountPage Page(string profile)
        {
            var p = new AccountPage(Services)
            {
                ShowError = Errors.Add,
                ShowInfo = (_, _) => { },
                Confirm = (heading, text) => { Confirms.Add(heading + Environment.NewLine + Environment.NewLine + text); return ConfirmAnswer; },
            };
            p.Load(profile);
            return p;
        }
    }

    // Stands in for the hidden clauderoo.exe: runs the real CLI in-process with the arguments the tray passes.
    static LiveCheck.Runner InProcess(ProfileManager pm, List<ProcessStartInfo>? seen = null) => (psi, ct) =>
    {
        seen?.Add(psi);
        var o = new StringWriter();
        var e = new StringWriter();
        var code = Commands.Run([.. psi.ArgumentList], o, e, pm, _ => 0, _ => 0, wtAvailable: true, claudePath: "claude.cmd");
        return Task.FromResult((code, o.ToString(), e.ToString()));
    };

    static void PumpUntil(Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(20);
        while (!done() && DateTime.UtcNow < until)
        {
            Sta.DoEvents();
            Thread.Sleep(10);
        }
        Assert.True(done(), "timed out");
    }

    static bool Shown(UIElement e) => e.Visibility == Visibility.Visible;

    // ---------- provider switching ----------

    [Fact]
    public void Account_ProviderSwitching_ShowsThatProvidersFields() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        var rig = new Rig(pm);
        var page = rig.Page("work"); // a Claude login

        // The provider box: today's four, in today's order, with the old access key and name.
        Assert.Equal(["Claude login", "Google Vertex AI", "API key", "Claude token"],
            page.ProviderBox.Items.Cast<ComboBoxItem>().Select(i => (string)i.Content));
        Assert.Equal("Provider", AutomationProperties(page.ProviderBox));
        Assert.Equal(Providers.Login, page.SelectedProvider);
        Assert.True(Shown(page.ProviderCard));
        Assert.True(Shown(page.AccountRow));
        Assert.False(Shown(page.VertexFields));
        Assert.False(Shown(page.ApiKeyFields));
        Assert.False(Shown(page.TokenFields));
        Assert.True(Shown(page.CheckSection));
        Assert.False(Shown(page.SignInButton));
        Assert.False(page.IsDirty);

        page.ChooseProvider(Providers.Vertex);
        Assert.True(page.IsDirty);
        Assert.True(Shown(page.VertexFields));
        Assert.True(Shown(page.VertexHelp));
        Assert.True(Shown(page.SignInButton));
        Assert.False(Shown(page.AccountRow));
        Assert.Equal("Enter a project and a region to save.", page.FieldErrorText.Text);

        page.ChooseProvider(Providers.ApiKey);
        Assert.True(Shown(page.ApiKeyFields));
        Assert.False(Shown(page.VertexFields));
        Assert.False(Shown(page.SignInButton));
        Assert.Equal("Paste the API key to save.", page.FieldErrorText.Text);

        page.ChooseProvider(Providers.Token);
        Assert.True(Shown(page.TokenFields));
        Assert.True(Shown(page.TokenHelp));
        Assert.Equal("Paste the token to save.", page.FieldErrorText.Text);

        // Back to what's saved: clean again, nothing missing.
        page.ChooseProvider(Providers.Login);
        Assert.False(page.IsDirty);
        Assert.False(Shown(page.FieldErrorRow));

        // The home profile has no provider to pick.
        var homePage = rig.Page("personal");
        Assert.False(Shown(homePage.ProviderCard));
        Assert.False(Shown(homePage.CheckSection));
        Assert.True(Shown(homePage.HomeRow));
    });

    [Fact]
    public void Account_SwitchToVertex_Save_StoresIt_HeaderFollows() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        home.SignInHome(); // home in use: the Vertex profile doesn't take over as the default
        var rig = new Rig(pm, new WriteGate());
        var page = rig.Page("work");
        page.ChooseProvider(Providers.Vertex);
        page.ProjectBox.Text = "my-gcp-project";
        Assert.Equal("Enter a region to save.", page.FieldErrorText.Text);
        page.RegionBox.Text = "europe-west1";
        Assert.False(Shown(page.FieldErrorRow));

        Assert.True(page.Save());
        var v = pm.Get("work").Vertex!;
        Assert.Equal(Providers.Vertex, Providers.Of(pm.Get("work")));
        Assert.Equal(("my-gcp-project", "europe-west1"), (v.Project, v.Region));
        Assert.Equal("Saved.", page.ResultText.Text);
        Assert.False(page.IsDirty);
        Assert.Equal(Providers.Vertex, page.SelectedProvider);
    });

    [Fact]
    public void Account_Vertex_Validation_EachMessage_AndSaveRefused() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        pm.SetProvider("work", Providers.Vertex, new VertexSettings { Project = "p", Region = "r" });
        var rig = new Rig(pm);
        var page = rig.Page("work");
        Assert.False(Shown(page.FieldErrorRow));

        page.ProjectBox.Text = " ";
        Assert.Equal("Enter a project to save.", page.FieldErrorText.Text);
        page.RegionBox.Text = "";
        Assert.Equal("Enter a project and a region to save.", page.FieldErrorText.Text);
        page.ProjectBox.Text = "p2";
        Assert.Equal("Enter a region to save.", page.FieldErrorText.Text);

        // Save is refused with the old line; nothing is written.
        Assert.False(page.Save());
        Assert.Equal("Not saved: fix the fields marked above first.", page.ResultText.Text);
        Assert.Equal("p", pm.Get("work").Vertex!.Project);
        Assert.True(page.IsDirty);

        // Check setup tests what is saved: with fields missing it says so and runs nothing.
        Assert.Equal(AccountPage.SaveAndCheckText, page.CheckButton.Content);
        page.RunCheck();
        Assert.Equal("Fill in the fields marked above, then Check setup.", page.CheckStatusText.Text);
        Assert.Null(rig.Checks.RunningFor);
    });

    // Ported from ProfilesLayoutTests.Vertex_ModelsAreFolded_UnlessOneIsSet.
    [Fact]
    public void Vertex_ModelsAreFolded_UnlessOneIsSet() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        pm.SetProvider("work", Providers.Vertex, new VertexSettings { Project = "p", Region = "r" });
        var rig = new Rig(pm);
        var page = rig.Page("work");
        Assert.False(Shown(page.ModelsFields));
        Assert.Equal(Wpf.Ui.Controls.SymbolRegular.ChevronRight24, page.ModelsChevron.Symbol);
        Assert.Equal("Models (optional)", System.Windows.Automation.AutomationProperties.GetName(page.ModelsToggle));
        Assert.Equal("Op_us model:", page.OpusLabel.Content);

        // One click opens them, and that isn't an edit.
        Invoke(page.ModelsToggle);
        Assert.True(Shown(page.ModelsFields));
        Assert.Equal(Wpf.Ui.Controls.SymbolRegular.ChevronDown24, page.ModelsChevron.Symbol);
        Assert.False(page.IsDirty);

        pm.SetProvider("work", Providers.Vertex, new VertexSettings { Project = "p", Region = "r", OpusModel = "claude-opus-5-5" });
        page = rig.Page("work");
        Assert.True(Shown(page.ModelsFields));
        Assert.Equal("claude-opus-5-5", page.OpusBox.Text);
        Assert.Equal("e.g. claude-sonnet-5-5", page.SonnetBox.PlaceholderText);
        Assert.Equal("empty = Claude's default", page.OpusBox.PlaceholderText);
        Assert.Equal("e.g. my-gcp-project", page.ProjectBox.PlaceholderText);
        Assert.Equal("e.g. eu or europe-west1", page.RegionBox.PlaceholderText);
    });

    // ---------- dirty, save and revert ----------

    [Fact]
    public void Account_IsDirty_AfterEdit_AndCleanAfterSaveOrRevert() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        pm.SetProvider("work", Providers.Vertex, new VertexSettings { Project = "p", Region = "r" });
        var rig = new Rig(pm);
        var page = rig.Page("work");
        var raised = 0;
        page.DirtyChanged += () => raised++;
        Assert.False(page.IsDirty);
        Assert.Equal(AccountPage.CheckText, page.CheckButton.Content);

        page.RegionBox.Text = "europe-west1";
        Assert.True(page.IsDirty);
        Assert.Equal(1, raised);
        Assert.Equal(AccountPage.SaveAndCheckText, page.CheckButton.Content);

        page.Revert();
        Assert.False(page.IsDirty);
        Assert.Equal("r", page.RegionBox.Text);
        Assert.Equal(2, raised);

        page.SonnetBox.Text = "claude-sonnet-5-5";
        Assert.True(page.IsDirty);
        Assert.True(page.Save());
        Assert.False(page.IsDirty);
        Assert.Equal("claude-sonnet-5-5", pm.Get("work").Vertex!.SonnetModel);
        Assert.Equal(4, raised);
        Assert.Equal(AccountPage.CheckText, page.CheckButton.Content);
    });

    [Fact]
    public void Account_Save_GateBusy_SaysSo_KeepsTheEdit() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        var gate = new WriteGate();
        var rig = new Rig(pm, gate);
        var page = rig.Page("work");
        page.ChooseProvider(Providers.Token);
        page.TokenBox.Password = Token;
        using (gate.TryEnter())
        {
            Assert.False(page.Save());
            Assert.Equal(TrayText.Busy, Assert.Single(rig.Errors));
        }
        Assert.True(page.IsDirty);
        Assert.Equal(Providers.Login, Providers.Of(pm.Get("work")));
        Assert.True(page.Save());
        Assert.Equal(Providers.Token, Providers.Of(pm.Get("work")));
    });

    // ---------- the key and the token ----------

    // Ported from LiveCheckTests.Window_KeptSecret_SaysItWillBeUsed_AndOffersForget.
    [Fact]
    public void Secrets_Masked_NeverPrefilled_KeptOneIsReused_AndForgettable() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        pm.SetProvider("work", Providers.ApiKey, apiKey: Key);
        pm.SetProvider("work", Providers.Login);
        var rig = new Rig(pm);
        var page = rig.Page("work");
        Assert.False(page.ForgetShown); // login is picked
        Assert.IsType<PasswordBox>(page.ApiKeyBox);
        Assert.IsType<PasswordBox>(page.TokenBox);
        Assert.Equal("API key", AutomationProperties(page.ApiKeyBox));
        Assert.Equal("Claude token", AutomationProperties(page.TokenBox));

        page.ChooseProvider(Providers.ApiKey);
        Assert.Equal("", page.ApiKeyBox.Password); // never prefilled with the secret
        Assert.Contains("leave empty to use it", page.ApiKeyCue.Text);
        Assert.Equal(AccountPage.KeySavedCue, page.ApiKeyCue.Text);
        Assert.True(page.ForgetShown);
        Assert.True(Shown(page.ForgetButton));
        Assert.Equal("Forget the saved key", page.ForgetButton.Content);
        Assert.False(Shown(page.FieldErrorRow)); // the saved key will do
        page.ChooseProvider(Providers.Token); // no token saved
        Assert.False(page.ForgetShown);
        Assert.DoesNotContain("leave empty", page.TokenCue.Text);
        Assert.Equal(AccountPage.TokenCueText, page.TokenCue.Text);

        // Saved with the box left empty: the kept key is used.
        page.ChooseProvider(Providers.ApiKey);
        Assert.True(page.Save());
        Assert.Equal(Providers.ApiKey, Providers.Of(pm.Get("work")));
        Assert.True(pm.HasApiKey("work"));

        // Forget asks first (the old question), then deletes it right away.
        rig.ConfirmAnswer = false;
        Invoke(page.ForgetButton);
        Assert.True(pm.HasApiKey("work"));
        rig.ConfirmAnswer = true;
        Invoke(page.ForgetButton);
        Assert.Equal(2, rig.Confirms.Count);
        Assert.Equal("Delete the saved API key for work?" + Environment.NewLine + Environment.NewLine +
                     "work uses it now: its sessions can't sign in until you paste a new one.", rig.Confirms[1]);
        Assert.False(pm.HasApiKey("work"));
        Assert.Equal("Deleted the saved API key for work.", page.ResultText.Text);
        Assert.Equal(AccountPage.KeyCue, page.ApiKeyCue.Text);
        Assert.False(page.ForgetShown);
        Assert.Equal("Paste the API key to save.", page.FieldErrorText.Text);
        Assert.True(rig.ProfilesChanged > 0); // saved right away: the shell re-reads the profiles
    });

    [Fact]
    public void Token_Validation_NeverEchoesWhatWasTyped_SavedTokenKept() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        var rig = new Rig(pm);
        var page = rig.Page("work");
        page.ChooseProvider(Providers.Token);
        Assert.Equal("Paste the token to save.", page.FieldErrorText.Text);
        page.TokenBox.Password = "sk-ant-api03-SECRET";
        Assert.Equal("That doesn't look like a Claude token: it starts with sk-ant-oat.", page.FieldErrorText.Text);
        Assert.False(Shown(page.TokenCue)); // the cue goes while something is typed
        Assert.False(page.Save());
        Assert.DoesNotContain("SECRET", page.ResultText.Text + page.FieldErrorText.Text);
        page.TokenBox.Password = Token;
        Assert.True(page.Save());
        Assert.True(pm.HasToken("work"));
        Assert.Equal(AccountPage.TokenSavedCue, page.TokenCue.Text);
        Assert.Equal("", page.TokenBox.Password);
        Assert.True(page.ForgetShown);
        Assert.Equal("Forget the saved token", page.ForgetButton.Content);

        // Another switch away and back: the saved token is offered again, and an empty box keeps it.
        page.ChooseProvider(Providers.Login);
        Assert.True(page.Save());
        page.ChooseProvider(Providers.Token);
        Assert.False(Shown(page.FieldErrorRow));
        Assert.True(page.Save());
        Assert.True(pm.HasToken("work"));

        rig.ConfirmAnswer = true;
        page.ChooseProvider(Providers.Token);
        Invoke(page.ForgetButton);
        Assert.Contains("Delete the saved Claude token for work?", rig.Confirms.Last());
        Assert.Equal("Deleted the saved Claude token for work.", page.ResultText.Text);
    });

    // ---------- the live check ----------

    // Ported from LiveCheckTests.Window_LiveCheckBox_OnlyForKeyAndTokenProfiles_WithItsNote.
    [Fact]
    public void LiveCheckBox_OnlyForKeyAndTokenProfiles_WithItsNote() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        pm.SetProvider("work", Providers.Token, token: Token);
        var page = new Rig(pm).Page("work");
        Assert.True(page.LiveCheckShown);
        Assert.True(Shown(page.LiveCheckBox));
        Assert.False(page.LiveNoteShown);
        page.LiveCheckBox.IsChecked = true;
        Assert.True(page.LiveNoteShown);
        Assert.True(Shown(page.LiveNote));
        Assert.Contains("tiny prompt", page.LiveNote.Text);
        Assert.Contains("quota", page.LiveNote.Text);
        page.ChooseProvider(Providers.ApiKey);
        Assert.Contains("no quota", page.LiveNote.Text);
        page.ChooseProvider(Providers.Login);
        Assert.False(page.LiveCheckShown);
        Assert.False(page.LiveNoteShown);
        Assert.False(Shown(page.LiveCheckBox));
        page.ChooseProvider(Providers.Vertex);
        Assert.False(page.LiveCheckShown);
    });

    // Ported from LiveCheckTests.Window_LiveCheck_RunsTheCli_AndShowsItsRows.
    [Fact]
    public void LiveCheck_RunsTheCli_AndShowsItsRows() => Sta.RunWpf(() =>
    {
        var (pm, home, tester) = Make();
        using var _h = home;
        pm.SetProvider("work", Providers.ApiKey, apiKey: Key);
        tester.Result = (false, "HTTP 401: the key was rejected");
        var seen = new List<ProcessStartInfo>();
        var rig = new Rig(pm);
        var page = rig.Page("work");
        page.UseLiveCheckRunnerForTest(@"C:\x\clauderoo.exe", InProcess(pm, seen));
        page.LiveCheckBox.IsChecked = true;
        page.RunCheck();
        PumpUntil(() => rig.Checks.RunningFor == null);

        Assert.Equal(["check", "work", "--live", "--json"], Assert.Single(seen).ArgumentList);
        var items = rig.Checks.Last("work")!.Items!;
        Assert.Equal(["saved", "live"], items.Select(i => i.Key));
        Assert.Equal(CheckStatus.Fail, items[1].Status);
        Assert.Equal("1 problem found.", rig.Checks.Last("work")!.Message);
        Assert.DoesNotContain(items, i => (i.Label + i.Hint + i.Detail).Contains(Key));
        // The page shows the rows, problems first.
        Assert.True(Shown(page.CheckList));
        Assert.Equal(CheckStatus.Fail, page.CheckList.RowsForTest[0].Item!.Status);
    });

    // Ported from LiveCheckTests.Window_CheckWithoutLive_StaysOffline.
    [Fact]
    public void CheckWithoutLive_StaysOffline() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        pm.SetProvider("work", Providers.ApiKey, apiKey: Key);
        var seen = new List<ProcessStartInfo>();
        var rig = new Rig(pm);
        var page = rig.Page("work");
        page.UseLiveCheckRunnerForTest(@"C:\x\clauderoo.exe", InProcess(pm, seen));
        page.RunCheck();
        PumpUntil(() => rig.Checks.RunningFor == null);
        Assert.Empty(seen);
        Assert.Null(rig.Checks.Last("work")!.Items);
        Assert.Contains("not verified", rig.Checks.Last("work")!.Message);
        Assert.False(Shown(page.CheckList));
        Assert.StartsWith(rig.Checks.Last("work")!.Message + "  Last checked ", page.CheckStatusText.Text);
    });

    [Fact]
    public void LoginCheck_SaysSignedIn_NotLoggedIn() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        var rig = new Rig(pm);
        var page = rig.Page("work");
        page.PlainCheck = _ => new CheckResult(false, "Not logged in. Logged in elsewhere; logged in.");
        page.RunCheck();
        PumpUntil(() => rig.Checks.RunningFor == null);
        Assert.Equal("Not signed in. Signed in elsewhere; signed in.", rig.Checks.Last("work")!.Message);
        Assert.Equal(CheckStatus.Fail, rig.Checks.Last("work")!.Status);
        Assert.Equal(StateSymbols.Error, page.CheckStatusGlyph.Symbol);
    });

    // ---------- Check setup for Vertex ----------

    [Fact]
    public void Vertex_CheckSetup_RowsFillIn_ThenResult_Copy_SignIn_AndBadge() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        pm.SetProvider("work", Providers.Vertex, new VertexSettings { Project = "my-gcp-project", Region = "eu", OpusModel = "o" });
        var rig = new Rig(pm);
        var page = rig.Page("work");
        Assert.True(Shown(page.ModelsFields));
        Assert.False(page.CopyButton.IsEnabled); // nothing to copy yet
        var release = new TaskCompletionSource();
        IProgress<CheckItem>? report = null;
        page.VertexCheck = async (name, ct, progress) =>
        {
            Assert.Equal("work", name);
            report = progress;
            progress.Report(new CheckItem(CheckStatus.Pending, "gcloud installed", null) { Key = "gcloud" });
            progress.Report(new CheckItem(CheckStatus.Pending, "Vertex AI permission on my-gcp-project", null) { Key = "iam" });
            await release.Task;
            return
            [
                new CheckItem(CheckStatus.Ok, "gcloud installed", null) { Key = "gcloud" },
                new CheckItem(CheckStatus.Fail, "Vertex AI permission on my-gcp-project", "Ask your admin", "403") { Key = "iam" },
            ];
        };
        page.RunCheck();
        PumpUntil(() => rig.Checks.Progress is { Total: 2 });
        Sta.DoEvents();

        // Running: the rows in check order, the count, and Check and Copy off.
        // The count is in the card's title, as the mockup's "Check setup · 5 of 9 done".
        Assert.Equal("Check setup · 0 of 2 done", page.CheckTitle.Text);
        // The status line stays while it runs (a polite live region), so a screen reader hears it.
        Assert.True(Shown(page.CheckStatusRow));
        Assert.Equal("Checking…", page.CheckStatusText.Text);
        Assert.Equal(System.Windows.Automation.AutomationLiveSetting.Polite,
            System.Windows.Automation.AutomationProperties.GetLiveSetting(page.CheckStatusText));
        Assert.True(Shown(page.CheckList));
        Assert.Equal(["gcloud installed", "Vertex AI permission on my-gcp-project"], page.CheckList.RowsForTest.Select(r => r.Label));
        Assert.False(page.CheckButton.IsEnabled);
        Assert.False(page.CopyButton.IsEnabled);
        Assert.False(Shown(page.ModelsFields)); // the list needs the room: the models fold away
        report!.Report(new CheckItem(CheckStatus.Ok, "gcloud installed", null) { Key = "gcloud" });
        PumpUntil(() => page.CheckTitle.Text == "Check setup · 1 of 2 done");

        release.SetResult();
        PumpUntil(() => rig.Checks.RunningFor == null);
        Sta.DoEvents();
        var rec = rig.Checks.Last("work")!;
        Assert.Equal("1 problem found.", rec.Message);
        Assert.Equal($"1 problem found.  Last checked {SetupChecks.When(rec.At)}.", page.CheckStatusText.Text);
        Assert.Equal("Check setup", page.CheckTitle.Text);
        Assert.IsType<Border>(page.CheckSection); // a card, as the mockup
        Assert.Equal(StateSymbols.Error, page.CheckStatusGlyph.Symbol);
        Assert.Equal(CheckStatus.Fail, page.CheckList.RowsForTest[0].Item!.Status); // problems first
        Assert.True(page.CheckButton.IsEnabled);
        Assert.True(page.CopyButton.IsEnabled);
        Assert.True(rig.ProfilesChanged > 0); // the sidebar's badge follows

        // Copy results: the old text, then each row as the CLI prints it.
        string? copied = null;
        page.SetClipboard = t => copied = t;
        Invoke(page.CopyButton);
        Assert.Equal($"work: 1 problem found. (checked {SetupChecks.When(rec.At)})" + Environment.NewLine +
                     string.Join(Environment.NewLine, rec.Items!.Select(CheckItemFormatter.Format)), copied);

        // The sidebar's badge: the check made for the provider in use.
        var info = pm.List().Single(p => p.Name == "work");
        Assert.Equal(new ShellCheck(CheckStatus.Fail, ""), rig.Services.LastCheck!(info));
        Assert.Null(rig.Services.LastCheck!(pm.List().Single(p => p.IsHome)));

        // Another provider picked: that result isn't its; switching back shows it again.
        page.ChooseProvider(Providers.ApiKey);
        Assert.False(Shown(page.CheckStatusRow));
        Assert.False(Shown(page.CheckList));
        Assert.False(page.CopyButton.IsEnabled);
        page.ChooseProvider(Providers.Vertex);
        Assert.True(Shown(page.CheckList));

        // Sign in to Google: Vertex only.
        var signIns = 0;
        page.SignIn = () => signIns++;
        Invoke(page.SignInButton);
        Assert.Equal(1, signIns);
        page.SignIn = () => throw new ClauderooException("gcloud not found");
        Invoke(page.SignInButton);
        Assert.Equal("gcloud not found", Assert.Single(rig.Errors));
    });

    [Fact]
    public void Check_WhenDirty_SavesFirst_ThenChecksWhatIsSaved() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        home.SignInHome(); // home in use: the Vertex profile doesn't take over as the default
        var rig = new Rig(pm);
        var page = rig.Page("work");
        page.ChooseProvider(Providers.Vertex);
        page.ProjectBox.Text = "p";
        page.RegionBox.Text = "r";
        string? checkedProject = null;
        page.VertexCheck = (name, _, _) =>
        {
            checkedProject = pm.Get(name).Vertex?.Project;
            return Task.FromResult<IReadOnlyList<CheckItem>>([new CheckItem(CheckStatus.Ok, "All good", null) { Key = "a" }]);
        };
        Invoke(page.CheckButton);
        PumpUntil(() => rig.Checks.RunningFor == null);
        Assert.Equal("p", checkedProject);
        Assert.False(page.IsDirty);
        Assert.Equal("Saved.", page.ResultText.Text);
        Sta.DoEvents();
        Assert.StartsWith("Setup looks good.  Last checked ", page.CheckStatusText.Text);
        var info = pm.List().Single(p => p.Name == "work");
        Assert.Equal(CheckStatus.Ok, rig.Services.LastCheck!(info)!.Status);
        Assert.Equal(SetupChecks.When(rig.Checks.Last("work")!.At), rig.Services.LastCheck!(info)!.Text);
    });

    [Fact]
    public void Check_KeepsRunning_WhenThePageIsLeft_AndOneAtATime() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        pm.Add("other");
        pm.SetProvider("work", Providers.Vertex, new VertexSettings { Project = "p", Region = "r" });
        var rig = new Rig(pm);
        var page = rig.Page("work");
        var release = new TaskCompletionSource();
        page.VertexCheck = async (_, _, _) =>
        {
            await release.Task;
            return [new CheckItem(CheckStatus.Warn, "Leftover variable", null) { Key = "l" }];
        };
        page.RunCheck();
        Assert.Equal("work", rig.Checks.RunningFor);
        Assert.Equal("Checking… (tests a tiny prompt per model)", page.CheckStatusText.Text);

        // The shell makes a new page on the next visit: it shows the check still running.
        var again = rig.Page("work");
        Assert.Equal("Checking… (tests a tiny prompt per model)", again.CheckStatusText.Text);
        Assert.False(again.CheckButton.IsEnabled);
        // Another profile can't start one meanwhile (one at a time, as before).
        var other = rig.Page("other");
        Assert.False(other.CheckButton.IsEnabled);
        other.RunCheck();
        Assert.Equal("work", rig.Checks.RunningFor);

        release.SetResult();
        PumpUntil(() => rig.Checks.RunningFor == null);
        Sta.DoEvents();
        Assert.StartsWith("Works, with 1 warning.  Last checked ", again.CheckStatusText.Text);
        Assert.Equal(StateSymbols.Warning, again.CheckStatusGlyph.Symbol);
        Assert.True(other.CheckButton.IsEnabled);
    });

    // ---------- the shell's hooks ----------

    [Fact]
    public void Shell_StopsTheCheck_BeforeTheFolderMoves_AndRekeysOnRename() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        home.SignInHome(); // home in use: the Vertex profile doesn't take over as the default
        pm.SetProvider("work", Providers.Vertex, new VertexSettings { Project = "p", Region = "r" });
        var rig = new Rig(pm);
        var prompts = new FakePrompts { ConfirmAnswer = true };
        var model = new MainShellModel(rig.Services, _ => LeaveAnswer.Discard, prompts,
            tab: k => k == "account" ? new AccountPage(rig.Services) : new FakePage(k));
        model.Reload("work");
        var page = Assert.IsType<AccountPage>(model.Page);
        var cancelled = new TaskCompletionSource();
        page.VertexCheck = async (_, ct, progress) =>
        {
            progress.Report(new CheckItem(CheckStatus.Pending, "gcloud installed", null) { Key = "gcloud" });
            ct.Register(() => cancelled.TrySetResult());
            await Task.Delay(Timeout.Infinite, ct);
            return [];
        };
        page.RunCheck();
        PumpUntil(() => rig.Checks.Progress is { Total: 1 });
        var progressModel = rig.Checks.Progress!;

        // Rename: the check is stopped (and waited for) before the folder moves; its result is dropped.
        prompts.Names.Enqueue("job");
        model.Rename();
        Assert.True(cancelled.Task.IsCompleted);
        Assert.Null(rig.Checks.RunningFor);
        Assert.Equal("Cancelled", progressModel.Rows[0].Hint);
        Assert.Null(rig.Checks.Last("job"));
        Assert.Null(rig.Checks.Last("work"));

        // A finished check's record follows a rename, and goes with a remove.
        page = Assert.IsType<AccountPage>(model.Page);
        page.VertexCheck = (_, _, _) => Task.FromResult<IReadOnlyList<CheckItem>>([new CheckItem(CheckStatus.Ok, "ok", null) { Key = "a" }]);
        page.RunCheck();
        PumpUntil(() => rig.Checks.RunningFor == null);
        Assert.NotNull(rig.Checks.Last("job"));
        prompts.Names.Enqueue("job2");
        model.Rename();
        Assert.Null(rig.Checks.Last("job"));
        Assert.Equal("Setup looks good.", rig.Checks.Last("job2")!.Message);
        model.Remove();
        Assert.Null(rig.Checks.Last("job2"));
    });

    [Fact]
    public void NewProfile_OtherSignIn_OpensItsAccountTab_WithThatProviderPicked() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        var rig = new Rig(pm);
        var prompts = new FakePrompts { NewResult = new NewProfileResult("cloud", Providers.Vertex) };
        var model = new MainShellModel(rig.Services, _ => LeaveAnswer.Discard, prompts,
            tab: k => k == "account" ? new AccountPage(rig.Services) : new FakePage(k));
        model.Reload("work");
        model.SelectTab("folders");
        model.NewProfile();

        Assert.Equal("cloud", model.SelectedProfile);
        Assert.Equal("account", model.TabKey);
        var page = Assert.IsType<AccountPage>(model.Page);
        Assert.Equal(Providers.Vertex, page.SelectedProvider);
        Assert.True(Shown(page.VertexFields));
        Assert.True(page.IsDirty); // to be filled in and saved
        Assert.True(model.SaveRevertVisible);
        Assert.Equal("Profile 'cloud' created. Enter its Google Vertex AI details, then save.", model.Status);

        // A Claude login: nothing to fill in, the tab stays.
        prompts.NewResult = new NewProfileResult("plain", Providers.Login);
        model.Revert();
        model.SelectTab("folders");
        model.NewProfile();
        Assert.Equal("plain", model.SelectedProfile);
        Assert.Equal("folders", model.TabKey);
    });

    // ---------- in the window ----------

    [Fact]
    public void Account_TabOrder_AndAccessKeys() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        pm.SetProvider("work", Providers.Vertex, new VertexSettings { Project = "p", Region = "r", SonnetModel = "s" });
        var w = NewWindow(pm);
        try
        {
            Show(w);
            w.Open("work", "account");
            Sta.DoEvents();
            var page = Assert.IsType<AccountPage>(w.Model.Page);
            WpfWindowTestUtil.ActivateUntilActive(w);
            page.ProviderBox.Focus();
            Sta.DoEvents();
            var order = new List<string>();
            for (var i = 0; i < 12; i++)
            {
                if (WpfWindowTestUtil.FocusedIn(w) is not FrameworkElement f) break;
                order.Add(AutomationProperties(f) is { Length: > 0 } n ? n : f.Name);
                WpfWindowTestUtil.TabFrom(f);
            }
            // Reset is off (no start folder), Copy too (nothing checked yet), Live check is for keys and tokens only.
            // The start folder's row is in the profile's row group, above Check setup (B-35): Tab follows that order.
            Assert.Equal(["Provider", "Project", "Region", "Models (optional)", "Sonnet model", "Opus model", "Haiku model",
                "Change the start folder", "Check setup", "Sign in to Google"], order.Take(10));

            // Every field's label moves the focus to it, and no access key is used twice on the page.
            var labels = Visible<System.Windows.Controls.Label>(page);
            Assert.All(labels, l => Assert.NotNull(l.Target));
            var keys = Visible<System.Windows.Controls.ContentControl>(page).Select(c => c.Content as string).OfType<string>()
                .Where(t => t.Contains('_')).Select(t => char.ToLowerInvariant(t[t.IndexOf('_') + 1])).ToList();
            Assert.Equal(keys.Distinct().Count(), keys.Count);
            Assert.Equal(['o', 'p', 'r', 'e', 'u', 'h', 'a', 'c', 'y', 'i'], keys); // the start folder's Ch_ange is above Check setup now (B-35)
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Account_BothThemes_Render() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        pm.Add("ci");
        pm.Add("api");
        pm.SetProvider("work", Providers.Vertex, new VertexSettings { Project = "my-gcp-project", Region = "europe-west1" });
        pm.SetProvider("ci", Providers.Token, token: Token);
        pm.SetProvider("api", Providers.ApiKey, apiKey: Key);
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            var w = NewWindow(pm);
            try
            {
                Show(w);
                foreach (var name in new[] { "work", "ci", "api" })
                {
                    w.Open(name, "account");
                    Sta.DoEvents();
                    var page = Assert.IsType<AccountPage>(w.Model.Page);
                    Assert.True(page.ProviderCard.IsVisible);
                    Assert.True(page.ProviderCard.ActualHeight > 0);
                    Assert.True(page.CheckSection.IsVisible);
                }
            }
            finally { w.Close(); }
        }
        ThemeService.Apply(AppTheme.Light);
    });

    // ---------- fix round 1 ----------

    [Fact]
    public void UnverifiedCheck_ShowsInfoBadge_InTheSidebar() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        pm.SetProvider("work", Providers.ApiKey, apiKey: Key);
        var checks = new SetupChecks();
        var w = new MainWindow(new ShellServices(pm) { TryRunning = _ => [], RunCli = _ => (0, ""), Checks = checks }, new FakePrompts());
        try
        {
            Show(w);
            w.Open("work", "account");
            Sta.DoEvents();
            var page = Assert.IsType<AccountPage>(w.Model.Page);
            page.PlainCheck = _ => new CheckResult(true, "API key saved (not verified: tick Include a live test to try it).", Verified: false);
            page.RunCheck();
            PumpUntil(() => checks.RunningFor == null);
            Sta.DoEvents();

            var info = pm.List().Single(p => p.Name == "work");
            var badge = w.Model.Profiles.Single(p => p.Name == "work").Check!;
            Assert.True(badge.Unverified);
            Assert.Equal(new ShellCheck(null, ""), checks.Badge(info));
            var shown = Visible<DecorativeSymbol>(w.ProfileList).Where(t => t.Name == "CheckGlyph").ToList();
            Assert.Equal(Wpf.Ui.Controls.SymbolRegular.Info24, Assert.Single(shown).Symbol);
            Assert.Equal("", Visible<TextBlock>(w.ProfileList).Single(t => t.Name == "CheckTime").Text);
            Assert.Equal(StateSymbols.Info, page.CheckStatusGlyph.Symbol);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void SaveAndCheck_ShowsTheRestartNote() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        var rig = new Rig(pm);
        var model = new MainShellModel(rig.Services, _ => LeaveAnswer.Discard, new FakePrompts(),
            tab: k => k == "account" ? new AccountPage(rig.Services) : new FakePage(k));
        model.Reload("work");
        model.ApplyRunning([new RunningSession("work", 42, DateTime.UtcNow)]);
        var page = Assert.IsType<AccountPage>(model.Page);
        Assert.Equal("", model.RestartNote);
        page.ChooseProvider(Providers.Token);
        page.TokenBox.Password = Token;
        page.PlainCheck = _ => new CheckResult(true, "ok");
        Invoke(page.CheckButton); // Save and check: saved by the page, not the footer
        PumpUntil(() => rig.Checks.RunningFor == null);
        Assert.Equal(Providers.Token, Providers.Of(pm.Get("work")));
        Assert.Equal("Running sessions pick up changes when restarted.", model.RestartNote);
    });

    [Fact]
    public void RunningCheck_MatchesTheProfile_IgnoringCase() => Sta.RunWpf(() =>
    {
        var (pm, home, _) = Make();
        using var _h = home;
        var rig = new Rig(pm);
        var release = new TaskCompletionSource();
        rig.Checks.StartPlain("WORK", Providers.Login, () => { release.Task.Wait(); return new CheckResult(true, "ok"); });
        var page = rig.Page("work");
        Assert.Equal("Checking…", page.CheckStatusText.Text);
        Assert.False(page.CheckButton.IsEnabled);
        release.SetResult();
        PumpUntil(() => rig.Checks.RunningFor == null);
    });

    [Fact]
    public void WhatsShared_PointsAtTheSharingTab() =>
        Assert.EndsWith("select the profile and open its Sharing tab.", AccountPage.WhatsSharedText);
}
