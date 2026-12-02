using System.Windows;
using Clauderoo.Core;
using WpfMessageBox = System.Windows.MessageBox;

namespace Clauderoo.Tray;

/// <summary>
/// The Account tab for a Claude-login or home profile: the same information and actions as the old Profiles window's
/// Account tab (the home explanation and What's shared?, the signed-in account), plus where Start session opens, saved
/// right away as before. Nothing here waits for Save, so the page is never dirty. T10 adds the other providers.
/// </summary>
internal partial class AccountPage : System.Windows.Controls.UserControl, IShellPage
{
    /// <summary>What's shared? (the old window's text, word for word).</summary>
    internal const string WhatsSharedText =
        "Your home profile is your normal Claude setup. clauderoo shares these from it with every other profile and " +
        "keeps them in step while it runs:\n\n" +
        "•  settings (settings.json), CLAUDE.md and keybindings\n" +
        "•  plugins, skills, hooks, agents, commands and output styles\n" +
        "•  MCP servers\n\n" +
        "Each profile keeps its own sign-in, provider and environment variables. Change a shared thing in your home " +
        "profile and every profile gets it.\n\n" +
        "To give a profile its own copy of something, or leave single skills, MCP servers or plugins out of it, select " +
        "the profile and choose Sharing….";

    private readonly ShellServices _s;
    private string? _name;
    private string? _startDir;

    public AccountPage(ShellServices services)
    {
        _s = services;
        InitializeComponent();
    }

    /// <summary>Shows an information message (text, caption); tests replace it.</summary>
    internal Action<string, string> ShowInfo { get; set; } = (text, caption) =>
        WpfMessageBox.Show(text, caption, MessageBoxButton.OK, MessageBoxImage.Information);

    /// <summary>Shows a failure; tests replace it.</summary>
    internal Action<string> ShowError { get; set; } = text =>
        WpfMessageBox.Show(text, "clauderoo", MessageBoxButton.OK, MessageBoxImage.Warning);

    /// <summary>Asks for a folder (title, initial folder); null when cancelled. Tests replace it.</summary>
    internal Func<string, string?, string?> PickFolder { get; set; } = (title, initial) =>
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = title };
        if (initial != null && Directory.Exists(initial)) dlg.InitialDirectory = initial;
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    };

    // ---------- IShellPage ----------

    public string Title => "Account";
    public bool IsDirty => false;
    public bool Save() => true;
    public void Revert() { }

    // Nothing here waits for Save (see the class comment), so it's never raised.
    public event Action? DirtyChanged { add { } remove { } }

    public void Load(string? profile)
    {
        _name = profile;
        ResultText.Text = "";
        try
        {
            var info = profile == null ? null : _s.Pm.List().FirstOrDefault(p => p.Name == profile);
            Fill(info);
        }
        catch (Exception e)
        {
            Fill(null);
            ShowError(e.Message);
        }
    }

    private void Fill(ProfileInfo? info)
    {
        var home = info?.IsHome == true;
        HomeRow.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        ProviderRow.Visibility = info != null && !home ? Visibility.Visible : Visibility.Collapsed;
        var login = info != null && (home || info.Provider == Providers.Login);
        AccountRow.Visibility = login ? Visibility.Visible : Visibility.Collapsed;
        StartDirRow.Visibility = info != null ? Visibility.Visible : Visibility.Collapsed;
        if (info == null) return;

        if (home)
        {
            var where = string.Equals(info.Dir.TrimEnd('\\'), _s.Pm.Paths.DefaultHomeDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                ? "~/.claude"
                : info.Dir;
            HomeHeading.Text = $"{info.Name} is your home profile";
            HomeText.Text = $"This is your own Claude setup ({where}). clauderoo shares its settings, plugins, skills, hooks, " +
                            "agents, commands and MCP servers with your other profiles; it always uses your Claude login.";
        }
        else
        {
            ProviderText.Text = TrayText.ProviderName(info.Provider); // as the old Provider box
        }

        AccountTitle.Text = "Account";
        // The header already says "not signed in": here, what to do about it.
        AccountText.Text = home
            ? info.Email != null ? $"Signed in as {info.Email}" : "Not signed in — start a session to sign in."
            : info.Email ?? "Start a session to sign in.";
        AccountText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, info.Email != null ? "Sub" : "Mute");

        LoadStartDir(info.Name);
    }

    // ---------- What's shared? ----------

    private void OnWhatsShared(object sender, RoutedEventArgs e) => ShowInfo(WhatsSharedText, "What's shared?");

    // ---------- start folder: takes effect right away, like a folder mapping; it only tells Start session where to open ----------

    private void LoadStartDir(string name)
    {
        _startDir = _s.Pm.Get(name).StartDir;
        StartDirText.Text = string.IsNullOrEmpty(_startDir) ? "Your user folder" : _startDir;
        // A path is mono in Dark; "Your user folder" is words.
        if (string.IsNullOrEmpty(_startDir)) StartDirText.ClearValue(System.Windows.Controls.TextBlock.FontFamilyProperty);
        else StartDirText.SetResourceReference(System.Windows.Controls.TextBlock.FontFamilyProperty, "MonoFont");
        ResetStartDirButton.IsEnabled = !string.IsNullOrEmpty(_startDir);
    }

    private void OnChangeStartDir(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (_name is not { } name) return;
        var picked = PickFolder($"Choose the folder {name}'s sessions start in", _startDir);
        if (picked == null) return;
        ResultText.Text = "";
        _s.Write(() => _s.Pm.SetStartDir(name, picked));
        LoadStartDir(name);
        ResultText.Text = $"{name}'s sessions now start in {StartDirText.Text}.";
        _s.ProfilesChanged();
    });

    private void OnResetStartDir(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (_name is not { } name) return;
        ResultText.Text = "";
        _s.Write(() => _s.Pm.SetStartDir(name, null));
        LoadStartDir(name);
        ResultText.Text = $"{name}'s sessions now start in your user folder.";
        _s.ProfilesChanged();
    });

    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception e) { ShowError(e.Message); }
    }
}
