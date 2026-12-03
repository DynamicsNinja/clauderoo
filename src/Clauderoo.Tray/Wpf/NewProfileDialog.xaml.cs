using Clauderoo.Core;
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
/// <see cref="Ask"/>; the tray's "New profile..." and the main window's both call it.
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
            var help = new TextBlock { Text = c.Description };
            help.SetResourceReference(StyleProperty, "Caption");
            var radio = new RadioButton
            {
                GroupName = "SignIn", Tag = ChoiceGlyph(c.Provider), IsChecked = c.Provider == Model.Provider,
                Style = (Style)FindResource("ChoiceRow"), Content = new StackPanel { Children = { name, help } },
            };
            AutomationProperties.SetName(radio, c.Name);
            AutomationProperties.SetHelpText(radio, c.Description);
            var provider = c.Provider;
            radio.Checked += (_, _) => { Model.Provider = provider; Update(); };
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

    /// <summary>A sign-in choice's leading symbol: a person, a cloud, a key, a lock (C-13).</summary>
    internal static Wpf.Ui.Controls.SymbolRegular ChoiceGlyph(string provider) => provider switch
    {
        Providers.Login => Wpf.Ui.Controls.SymbolRegular.Person24,
        Providers.Vertex => Wpf.Ui.Controls.SymbolRegular.Cloud24,
        Providers.ApiKey => Wpf.Ui.Controls.SymbolRegular.Key24,
        _ => Wpf.Ui.Controls.SymbolRegular.LockClosed24,
    };

    private bool _shownAsDialog; // set by ShowAsDialog: only a modal window can set DialogResult

    /// <summary>Shows the window as a modal dialog owned by <paramref name="owner"/>; true when Create was clicked.</summary>
    internal bool? ShowAsDialog(IntPtr owner = default, Backdrop backdrop = Backdrop.Mica)
    {
        _shownAsDialog = true;
        return WpfHost.ShowDialog(this, owner, backdrop);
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
    internal string MessageText => Message.Content as string ?? "";
    internal Panel ChoicePanel => Choices;

    private void Update()
    {
        Model.Name = NameBox.Text;
        var error = Model.Error;
        if (string.IsNullOrEmpty(error)) FieldMessage.Show(Message, Model.Hint, FieldMessage.Hint);
        else FieldMessage.Show(Message, error, FieldMessage.Error);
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
        return dlg.ShowAsDialog(owner) == true ? dlg.Model.Result : null;
    }
}
