using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Clauderoo.Tray;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using CharacterCasing = System.Windows.Controls.CharacterCasing;
using RadioButton = System.Windows.Controls.RadioButton;

namespace Clauderoo.Core.Tests;

/// <summary>The New profile dialog: today's name rules and messages, the four sign-in choices, Create and Cancel.</summary>
[Collection(WpfCollection.Name)]
public class NewProfileDialogTests
{
    // ---------- model (UI-free) ----------

    [Theory]
    [InlineData("work", null)]
    [InlineData("my-work2", null)]
    [InlineData("work-", null)]
    [InlineData("_x", "Names starting with _ are reserved.")]
    [InlineData("-x", "Names can't start with -.")]
    [InlineData("a b", "Use only lowercase letters, digits and - (no spaces).")]
    [InlineData("..", "Use only lowercase letters, digits and - (no spaces).")]
    [InlineData("personal", "There is already a profile named 'personal'.")]
    public void Name_Validation_SameMessagesAsToday(string typed, string? message)
    {
        var m = new NewProfileModel(["personal", "ci"]) { Name = typed };
        Assert.Equal(message, m.Error);
        Assert.Equal(message == null, m.CanCreate);
    }

    [Fact]
    public void Name_Validation_EmptyIsNotAcceptableAndSilent()
    {
        var m = new NewProfileModel([]) { Name = "   " };
        Assert.Equal("", m.Error);
        Assert.False(m.CanCreate);
        Assert.Null(m.Result);
    }

    [Fact]
    public void Name_Validation_TrimmedAndLowercasedAndCaseInsensitiveDuplicate()
    {
        var m = new NewProfileModel(["Work"]) { Name = " Work " };
        Assert.Equal("There is already a profile named 'work'.", m.Error);
        m.Name = " Client-A ";
        Assert.Equal("client-a", m.Result!.Name);
    }

    [Fact]
    public void Hint_IsTodaysHelpLine() =>
        Assert.Equal("Lowercase letters, digits and -, e.g. work or client-a.", new NewProfileModel([]).Hint);

    [Fact]
    public void Choices_AreTheProvidersCoreSupports_WithTheNamesShownElsewhere()
    {
        Assert.Equal([Providers.Login, Providers.Vertex, Providers.ApiKey, Providers.Token],
            NewProfileModel.Choices.Select(c => c.Provider));
        Assert.Equal(["Claude login", "Google Vertex AI", "API key", "Claude token"],
            NewProfileModel.Choices.Select(c => c.Name));
        Assert.All(NewProfileModel.Choices, c => Assert.Equal(Providers.DisplayName(c.Provider), c.Name));
    }

    [Fact]
    public void FollowUp_Login_StartASession_ForBothCallers()
    {
        const string today = "Profile 'client-x' created. Start a session in it to sign in.";
        Assert.Equal(today, NewProfileModel.FollowUp("client-x", Providers.Login, canOpenSettings: true));
        Assert.Equal(today, NewProfileModel.FollowUp("client-x", Providers.Login, canOpenSettings: false));
    }

    [Theory]
    [InlineData(Providers.Vertex, "Google Vertex AI")]
    [InlineData(Providers.ApiKey, "API key")]
    [InlineData(Providers.Token, "Claude token")]
    public void FollowUp_OtherProviders_OpenSettingsInProfiles_PointToProfilesInTheTray(string provider, string shown)
    {
        Assert.Equal($"Profile 'client-x' created. Enter its {shown} details, then save.",
            NewProfileModel.FollowUp("client-x", provider, canOpenSettings: true));
        Assert.Equal($"Profile 'client-x' created. Open Profiles to set up {shown} for it.",
            NewProfileModel.FollowUp("client-x", provider, canOpenSettings: false));
    }

    [Fact]
    public void ChosenProvider_DoesNotChangeWhatIsCreated()
    {
        // The dialog only chooses; what is created is today's plain login profile (_pm.Add(name)) whatever was chosen.
        var configs = new List<string>();
        foreach (var choice in NewProfileModel.Choices)
        {
            using var home = new TempHome();
            var pm = new ProfileManager(home.Paths, new FakeEnv(), () => new DateTime(2026, 11, 16, 10, 0, 0));
            pm.Init();
            var made = new NewProfileModel(pm.Config.Profiles.Keys) { Name = "client-x", Provider = choice.Provider }.Result!;
            Assert.Equal(choice.Provider, made.Provider);
            pm.Add(made.Name);
            var e = pm.Config.Profiles["client-x"];
            Assert.False(e.Home);
            Assert.Null(e.Provider);
            Assert.Null(e.Vertex);
            Assert.Empty(e.Env);
            Assert.Empty(e.Overrides);
            Assert.Null(e.StartDir);
            configs.Add(System.Text.Json.JsonSerializer.Serialize(e));
        }
        Assert.Single(configs.Distinct());
    }

    [Fact]
    public void ProviderNote_OnlyForNonLogin()
    {
        var m = new NewProfileModel([]);
        Assert.Null(m.ProviderNote);
        m.Provider = Providers.Vertex;
        Assert.Equal("You'll enter the Google Vertex AI details after the profile is created.", m.ProviderNote);
    }

    [Fact]
    public void ProviderNote_ShownInWindowForNonLogin() => Sta.RunWpf(() =>
    {
        var w = Shown();
        try
        {
            var radios = w.ChoicePanel.Children.OfType<RadioButton>().ToList();
            Assert.Equal(Visibility.Collapsed, w.ProviderNoteText.Visibility);
            radios[3].IsChecked = true;
            Assert.Equal(Visibility.Visible, w.ProviderNoteText.Visibility);
            Assert.Equal("You'll enter the Claude token details after the profile is created.", w.ProviderNoteText.Text);
            radios[0].IsChecked = true;
            Assert.Equal(Visibility.Collapsed, w.ProviderNoteText.Visibility);
        }
        finally { w.Close(); }
    });

    // ---------- window ----------

    private static NewProfileDialog Shown(params string[] existing)
    {
        var w = new NewProfileDialog(existing) { Left = -20000, Top = -20000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        WpfHost.ShowModeless(w);
        Sta.DoEvents();
        return w;
    }

    [Fact]
    public void Create_Disabled_UntilValid() => Sta.RunWpf(() =>
    {
        var w = Shown("personal");
        try
        {
            Assert.False(w.CreateAction.IsEnabled); // nothing typed
            Assert.Equal(w.Model.Hint, w.MessageText);

            w.NameField.Text = "Bad Name";
            Assert.False(w.CreateAction.IsEnabled);
            Assert.Equal("Use only lowercase letters, digits and - (no spaces).", w.MessageText);

            w.NameField.Text = "personal";
            Assert.False(w.CreateAction.IsEnabled);
            Assert.Equal("There is already a profile named 'personal'.", w.MessageText);

            w.NameField.Text = "client-x";
            Assert.True(w.CreateAction.IsEnabled);
            Assert.Equal(w.Model.Hint, w.MessageText);

            w.NameField.Text = "";
            Assert.False(w.CreateAction.IsEnabled);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Window_Behaviour_EnterEscAccessKeysAndNames() => Sta.RunWpf(() =>
    {
        var w = Shown();
        try
        {
            Assert.True(w.CreateAction.IsDefault);
            Assert.True(w.CancelAction.IsCancel);
            Assert.Equal(CharacterCasing.Lower, w.NameField.CharacterCasing);
            Assert.Equal("Profile name", System.Windows.Automation.AutomationProperties.GetName(w.NameField));
            Assert.Equal("_Create", w.CreateAction.Content);
            Assert.Equal("Cancel", w.CancelAction.Content);
            var radios = w.ChoicePanel.Children.OfType<RadioButton>().ToList();
            Assert.Equal(["Claude login", "Google Vertex AI", "API key", "Claude token"],
                radios.Select(System.Windows.Automation.AutomationProperties.GetName));
            Assert.True(radios[0].IsChecked); // today's profiles sign in with a Claude login
        }
        finally { w.Close(); }
    });

    [Fact]
    public void ChoosingAProvider_IsReturnedWithTheName() => Sta.RunWpf(() =>
    {
        var w = Shown();
        try
        {
            w.NameField.Text = "client-x";
            var radios = w.ChoicePanel.Children.OfType<RadioButton>().ToList();
            radios[2].IsChecked = true;
            Assert.False(radios[0].IsChecked);
            Assert.Equal(new NewProfileResult("client-x", Providers.ApiKey), w.Model.Result);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Create_ClosesWithTheResult() => Sta.RunWpf(() =>
    {
        var dlg = new NewProfileDialog(["personal"]) { Left = -20000, Top = -20000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        Dispatcher.CurrentDispatcher.BeginInvoke(() =>
        {
            dlg.NameField.Text = "client-x";
            dlg.ChoicePanel.Children.OfType<RadioButton>().ElementAt(1).IsChecked = true;
            dlg.CreateAction.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }, DispatcherPriority.Background);
        Assert.True(dlg.ShowAsDialog());
        Assert.Equal(new NewProfileResult("client-x", Providers.Vertex), dlg.Model.Result);
    });

    [Fact]
    public void Esc_Cancels_NothingCreated() => Sta.RunWpf(() =>
    {
        var dlg = new NewProfileDialog(["personal"]) { Left = -20000, Top = -20000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        var closedByEsc = false;
        var keySent = false;
        var esc_did_nothing = false;
        dlg.Closed += (_, _) => closedByEsc = keySent;
        Dispatcher.CurrentDispatcher.BeginInvoke(() =>
        {
            dlg.NameField.Text = "client-x"; // even with a valid name typed
            dlg.NameField.Focus();
            var esc = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(dlg), 0, System.Windows.Input.Key.Escape)
            { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent };
            keySent = true;
            dlg.NameField.RaiseEvent(esc);
            // If Esc did nothing the dialog is still open: close it so the test ends (and fails below).
            Dispatcher.CurrentDispatcher.BeginInvoke(() => { if (dlg.IsVisible) { esc_did_nothing = true; dlg.Close(); } }, DispatcherPriority.Background);
        }, DispatcherPriority.Background);
        Assert.NotEqual(true, dlg.ShowAsDialog());
        Assert.False(esc_did_nothing, "Esc closed the dialog");
        Assert.True(closedByEsc);
    });

    [Fact]
    public void ChoiceRows_LeadWithTheDotAndAGlyph_TheChosenOneHasA2pxEdge() => Sta.RunWpf(() =>
    {
        var w = Shown();
        try
        {
            var radios = w.ChoicePanel.Children.OfType<RadioButton>().ToList();
            Assert.Equal(NewProfileModel.Choices.Select(c => NewProfileDialog.ChoiceGlyph(c.Provider)), radios.Select(r => (Wpf.Ui.Controls.SymbolRegular)r.Tag));
            Assert.Equal(4, radios.Select(r => r.Tag).Distinct().Count());
            System.Windows.Controls.Border Face(RadioButton r) => (System.Windows.Controls.Border)r.Template.FindName("Face", r);
            Assert.Equal(new Thickness(2), Face(radios[0]).BorderThickness); // chosen
            Assert.Equal(new Thickness(1), Face(radios[1]).BorderThickness);
            // The extra pixel of edge comes out of the padding: the content doesn't move.
            Assert.Equal(Face(radios[0]).BorderThickness.Left + Face(radios[0]).Padding.Left,
                Face(radios[1]).BorderThickness.Left + Face(radios[1]).Padding.Left);
        }
        finally { w.Close(); }
    });
}
