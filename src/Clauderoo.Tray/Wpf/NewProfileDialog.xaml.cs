using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Button = System.Windows.Controls.Button;
using Panel = System.Windows.Controls.Panel;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBox = System.Windows.Controls.TextBox;

namespace Clauderoo.Tray;

/// <summary>
/// New profile: the name (today's rules and messages), how it signs in, Create and Cancel. The one entry point is
/// <see cref="Ask"/>; the tray's "New profile..." and the Profiles window's both call it.
/// </summary>
internal partial class NewProfileDialog : ClauderooWindow
{
    internal NewProfileDialog(IEnumerable<string> existingNames)
    {
        Model = new NewProfileModel(existingNames);
        InitializeComponent();
        foreach (var c in NewProfileModel.Choices)
        {
            var name = new TextBlock { Text = c.Name, FontWeight = FontWeights.SemiBold };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Strong");
            var help = new TextBlock { Text = c.Description, FontSize = 12 };
            help.SetResourceReference(TextBlock.ForegroundProperty, "Sub");
            var radio = new RadioButton
            {
                GroupName = "SignIn", Tag = c.Provider, IsChecked = c.Provider == Model.Provider,
                Style = (Style)FindResource("ChoiceRow"), Content = new StackPanel { Children = { name, help } },
            };
            AutomationProperties.SetName(radio, c.Name);
            AutomationProperties.SetHelpText(radio, c.Description);
            radio.Checked += (_, _) => { Model.Provider = (string)radio.Tag; Update(); };
            Choices.Children.Add(radio);
        }
        NameBox.TextChanged += (_, _) => Update();
        CreateButton.Click += (_, _) =>
        {
            // Belt and braces: Create is disabled while the name is invalid; never close with a bad one.
            if (Model.CanCreate) Finish(true);
        };
        CancelButton.Click += (_, _) => Finish(false); // also Esc: IsCancel clicks it
        Loaded += (_, _) => NameBox.Focus();
        Update();
    }

    private bool _shownAsDialog; // set when the window opens modally: only then can DialogResult be set

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        _shownAsDialog = System.Windows.Interop.ComponentDispatcher.IsThreadModal; // ShowDialog has pushed its modal state
    }

    // Esc cancels from anywhere in the window (the Cancel button's IsCancel does the same); handled here so it runs once.
    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape && !e.Handled)
        {
            e.Handled = true;
            Finish(false);
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    private bool _finished;

    private void Finish(bool ok)
    {
        if (_finished) return;
        _finished = true;
        if (_shownAsDialog) DialogResult = ok; // closes a window shown with ShowDialog
        else Close(); // not shown as a dialog (a test)
    }

    internal NewProfileModel Model { get; }
    internal TextBlock ProviderNoteText => ProviderNote;
    internal TextBox NameField => NameBox;
    internal Button CreateAction => CreateButton;
    internal Button CancelAction => CancelButton;
    internal TextBlock MessageText => Message;
    internal Panel ChoicePanel => Choices;

    private void Update()
    {
        Model.Name = NameBox.Text;
        var error = Model.Error;
        Message.Text = string.IsNullOrEmpty(error) ? Model.Hint : error;
        Message.SetResourceReference(TextBlock.ForegroundProperty, string.IsNullOrEmpty(error) ? "Sub" : "Bad");
        CreateButton.IsEnabled = Model.CanCreate;
        if (ProviderNote == null) return; // during InitializeComponent
        ProviderNote.Text = Model.ProviderNote ?? "";
        ProviderNote.Visibility = Model.ProviderNote == null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// Asks for a new profile's name and sign-in. Null when cancelled. <paramref name="existingNames"/> are the
    /// profiles that exist (a name can't repeat); <paramref name="owner"/> is the WinForms window to stack above, or
    /// zero from the tray menu (then the dialog stays on top, as the old one did).
    /// </summary>
    public static NewProfileResult? Ask(IEnumerable<string> existingNames, IntPtr owner = default)
    {
        var dlg = new NewProfileDialog(existingNames);
        if (owner == IntPtr.Zero) dlg.Topmost = true;
        else dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        return WpfHost.ShowDialog(dlg, owner) == true ? dlg.Model.Result : null;
    }
}
