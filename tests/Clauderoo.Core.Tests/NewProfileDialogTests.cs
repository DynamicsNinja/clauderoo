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
    public void EachProvider_CreatesSameConfigAsToday()
    {
        foreach (var choice in NewProfileModel.Choices)
        {
            using var home = new TempHome();
            var pm = new ProfileManager(home.Paths, new FakeEnv(), () => new DateTime(2026, 11, 16, 10, 0, 0));
            pm.Init();
            var m = new NewProfileModel(pm.Config.Profiles.Keys) { Name = "client-x", Provider = choice.Provider };
            var made = m.Result!;
            Assert.Equal(choice.Provider, made.Provider);

            // The dialog only chooses; what is created is today's: _pm.Add(name), a plain login profile. The other
            // sign-ins are set up afterwards in the Profiles window, where their secrets are entered.
            pm.Add(made.Name);
            var entry = pm.Config.Profiles["client-x"];
            Assert.False(entry.Home);
            Assert.Null(entry.Provider);
            Assert.Null(entry.Vertex);
            Assert.Empty(entry.Env);
            Assert.Empty(entry.Overrides);
            Assert.Null(entry.StartDir);
        }
    }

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
            Assert.Equal(w.Model.Hint, w.MessageText.Text);

            w.NameField.Text = "Bad Name";
            Assert.False(w.CreateAction.IsEnabled);
            Assert.Equal("Use only lowercase letters, digits and - (no spaces).", w.MessageText.Text);

            w.NameField.Text = "personal";
            Assert.False(w.CreateAction.IsEnabled);
            Assert.Equal("There is already a profile named 'personal'.", w.MessageText.Text);

            w.NameField.Text = "client-x";
            Assert.True(w.CreateAction.IsEnabled);
            Assert.Equal(w.Model.Hint, w.MessageText.Text);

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
            Assert.Equal("C_reate", w.CreateAction.Content);
            Assert.Equal("_Cancel", w.CancelAction.Content);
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
        Assert.True(WpfHost.ShowDialog(dlg));
        Assert.Equal(new NewProfileResult("client-x", Providers.Vertex), dlg.Model.Result);
    });

    [Fact]
    public void Esc_Cancels_NothingCreated() => Sta.RunWpf(() =>
    {
        var dlg = new NewProfileDialog(["personal"]) { Left = -20000, Top = -20000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false };
        Dispatcher.CurrentDispatcher.BeginInvoke(() =>
        {
            dlg.NameField.Text = "client-x"; // even with a valid name typed
            // Esc is the cancel button's key (IsCancel): clicking it is what the key does.
            dlg.CancelAction.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }, DispatcherPriority.Background);
        Assert.NotEqual(true, WpfHost.ShowDialog(dlg));
    });
}
