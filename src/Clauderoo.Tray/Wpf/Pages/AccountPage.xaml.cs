using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using Clauderoo.Core;
using ThemedMessage = Clauderoo.Tray.Themed.Message;
using UserControl = System.Windows.Controls.UserControl;
using Clipboard = System.Windows.Clipboard;

namespace Clauderoo.Tray;

/// <summary>A page that can pick a provider for a profile just made (the shell's New profile follow-up).</summary>
internal interface IProviderChooser
{
    /// <summary>Picks <paramref name="provider"/>, as an unsaved edit: its fields are offered, to be filled in and saved.</summary>
    void ChooseProvider(string provider);
}

/// <summary>
/// The Account tab, as the old Profiles window's Account tab. The home profile: its explanation, What's shared? and
/// the signed-in account. Any other profile: the provider and its fields (Vertex project, region and the folded
/// models; an API key or Claude token, masked, with a saved one reused when it's left empty), the account of a Claude
/// login, and Check setup, with its results as check rows, Copy results and Sign in to Google. The provider and its
/// fields wait for Save (the shell's footer); the start folder and Forget are saved right away.
/// <para>The setup checks live in <see cref="ShellServices.Checks"/>, not here: the shell makes a new page on every
/// visit, and a check keeps running (and files its result) when the page is left.</para>
/// </summary>
internal partial class AccountPage : UserControl, IShellPage, IProviderChooser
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
        "the profile and open its Sharing tab.";

    internal const string CheckText = "_Check setup";
    internal const string SaveAndCheckText = "Save and _check";
    internal const string KeyCue = "Paste the key (sk-ant-…)";
    internal const string KeySavedCue = "•••• saved — leave empty to use it, or paste a new one";
    internal const string TokenCueText = "Paste the token (sk-ant-oat…)";
    internal const string TokenSavedCue = "(saved — leave empty to use it, or paste a new one)";

    /// <summary>The provider box's order, as the old window's.</summary>
    internal static readonly string[] ProviderOrder = [Providers.Login, Providers.Vertex, Providers.ApiKey, Providers.Token];

    // Windows whose closing already stops a running check (the old window's AbortCheck on close).
    private static readonly ConditionalWeakTable<Window, object> HookedWindows = new();

    private readonly ShellServices _s;
    private string? _name;
    private ProfileInfo? _info;     // the profile as saved
    private bool _home;
    private string? _startDir;
    private bool _hasSavedKey;      // the profile has an API key stored
    private bool _hasSavedToken;    // the profile has a Claude token stored
    private bool _modelsOpen;       // Vertex's optional model names are shown
    private bool _loading;          // suppresses change handlers while filling the fields
    private string _loadedState = "";
    private bool _wasDirty;
    private Action? _resultLink;

    public AccountPage(ShellServices services)
    {
        _s = services;
        ShowInfo = (text, caption) => ThemedMessage.Show(Owner, text, caption, MessageBoxButton.OK, MessageBoxImage.Information);
        ShowError = text => ThemedMessage.Show(Owner, text, "clauderoo", MessageBoxButton.OK, MessageBoxImage.Warning);
        Confirm = (heading, text) => ThemedMessage.Confirm(Owner, heading, text, "_Delete", destructive: true);
        InitializeComponent();
        AlignCues();
        Loaded += (_, _) => AlignCues(); // the theme's padding, once the page is in the window
        foreach (var p in ProviderOrder) ProviderBox.Items.Add(new ComboBoxItem { Content = TrayText.ProviderName(p) });
        ProviderBox.SelectedIndex = 0;
        Loaded += (_, _) => OnLoaded();
        Unloaded += (_, _) => StopListening();
    }

    // ---------- seams (tests replace them) ----------

    /// <summary>Shows an information message (text, caption).</summary>
    internal Action<string, string> ShowInfo { get; set; }

    /// <summary>Shows a failure.</summary>
    internal Action<string> ShowError { get; set; }

    /// <summary>A Yes/No question with a warning sign; true for Yes.</summary>
    internal Func<string, string, bool> Confirm { get; set; }

    /// <summary>Asks for a folder (title, initial folder); null when cancelled.</summary>
    internal Func<string, string?, string?> PickFolder { get; set; } = (title, initial) =>
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = title };
        if (initial != null && Directory.Exists(initial)) dlg.InitialDirectory = initial;
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    };

    /// <summary>Opens a console running the Google sign-in.</summary>
    internal Action SignIn { get; set; } = () => new Gcloud().OpenSignIn();

    /// <summary>Puts text on the clipboard.</summary>
    internal Action<string> SetClipboard { get; set; } = text =>
    {
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) { /* clipboard busy */ }
    };

    /// <summary>Vertex's full setup check (gcloud, sign-in, IAM, leftover vars, a tiny prompt per model).</summary>
    internal Func<string, CancellationToken, IProgress<CheckItem>, Task<IReadOnlyList<CheckItem>>>? VertexCheck { get; set; }

    /// <summary>The plain check of a profile (no live test).</summary>
    internal Func<string, CheckResult>? PlainCheck { get; set; }

    private string? _liveExe;           // the exe the live check runs (null: the installed clauderoo.exe)
    private LiveCheck.Runner? _liveRun; // how it runs (null: a hidden process)

    internal void UseLiveCheckRunnerForTest(string exe, LiveCheck.Runner run) => (_liveExe, _liveRun) = (exe, run);

    // ---------- IShellPage ----------

    public string Title => "Account";

    public bool IsDirty => _name != null && !_home && State() != _loadedState;

    /// <summary>A profile's provider fields save through the footer; home has none.</summary>
    public bool HasFooterSave => _name != null && !_home;

    public event Action? DirtyChanged;

    public void Load(string? profile)
    {
        _name = profile;
        ClearResult();
        StartListening();
        Refill();
    }

    /// <summary>Saves the provider and its fields; false (after showing why) when nothing was saved.</summary>
    public bool Save()
    {
        if (_name == null || _home || !IsDirty) return true; // as the old Save button: only with edits to save
        ClearResult();
        var name = _name;
        var provider = SelectedProvider;
        // Validate before the write, so a failure changes nothing. The message is under the fields already.
        if (!ValidateFields())
        {
            SetResult("Not saved: fix the fields marked above first.", bad: true);
            return false;
        }
        SyncReport report;
        try
        {
            var vertex = provider == Providers.Vertex
                ? new VertexSettings
                {
                    Project = ProjectBox.Text, Region = RegionBox.Text,
                    SonnetModel = SonnetBox.Text, OpusModel = OpusBox.Text, HaikuModel = HaikuBox.Text,
                }
                : null;
            var apiKey = provider == Providers.ApiKey && !string.IsNullOrWhiteSpace(ApiKeyBox.Password) ? ApiKeyBox.Password.Trim() : null;
            // An empty token box keeps the saved token (Core keeps it when none is given).
            var token = provider == Providers.Token && !string.IsNullOrWhiteSpace(TokenBox.Password) ? TokenBox.Password.Trim() : null;
            // Switching provider keeps a saved key or token (Forget deletes one), so there is nothing to confirm.
            report = _s.Write(() => _s.Pm.SetProvider(name, provider, vertex, apiKey, token));
        }
        catch (Exception e) // file and sync errors too, not only ClauderooException: never let them reach the tray
        {
            ShowError(e.Message);
            return false;
        }
        Refill();
        ShowReport([report.Problems.Count > 0 ? "Saved, with problems:" : "Saved.", .. report.Notices.Distinct()], report.Problems);
        _s.PageSaved(); // the restart note, also when Save and check saved (not the footer)
        return true;
    }

    /// <summary>Throws the edits away: the saved provider and fields again.</summary>
    public void Revert() => Refill();

    /// <summary>Picks <paramref name="provider"/> (an unsaved edit), as the old window's ChooseProvider.</summary>
    public void ChooseProvider(string provider)
    {
        var i = Array.IndexOf(ProviderOrder, provider);
        ProviderBox.SelectedIndex = i < 0 ? 0 : i;
    }

    internal string SelectedProvider =>
        ProviderBox.SelectedIndex is >= 0 and var i && i < ProviderOrder.Length ? ProviderOrder[i] : Providers.Login;

    // ---------- filling ----------

    // Reads the profile again and shows it as saved (Load, Revert, after Save).
    private void Refill()
    {
        ProfileInfo? info;
        try { info = _name == null ? null : _s.Pm.List().FirstOrDefault(p => p.Name == _name); }
        catch (Exception e)
        {
            info = null;
            ShowError(e.Message);
        }
        _loading = true;
        try { Fill(info); }
        catch (Exception e) { ShowError(e.Message); }
        finally { _loading = false; }
        _loadedState = State();
        ShowCheckRecord();
        OnEdited();
    }

    private void Fill(ProfileInfo? info)
    {
        _info = info;
        _home = info?.IsHome == true;
        ProjectBox.Text = RegionBox.Text = SonnetBox.Text = OpusBox.Text = HaikuBox.Text = "";
        ApiKeyBox.Password = TokenBox.Password = "";
        _hasSavedKey = _hasSavedToken = false;
        _modelsOpen = false;

        if (info != null && !_home)
        {
            var v = _s.Pm.Get(info.Name).Vertex;
            _modelsOpen = v is { } m && !string.IsNullOrWhiteSpace((m.SonnetModel ?? "") + m.OpusModel + m.HaikuModel);
            if (v != null)
            {
                ProjectBox.Text = v.Project;
                RegionBox.Text = v.Region;
                SonnetBox.Text = v.SonnetModel ?? "";
                OpusBox.Text = v.OpusModel ?? "";
                HaikuBox.Text = v.HaikuModel ?? "";
            }
            // Kept across provider switches, so a key or token saved earlier is reused when its provider is picked
            // again. The secret itself is never read here: only whether there is one.
            _hasSavedKey = _s.Pm.HasApiKey(info.Name);
            _hasSavedToken = _s.Pm.HasToken(info.Name);
        }
        ShowSavedCues();
        ChooseProvider(info == null || _home ? Providers.Login : info.Provider);

        if (info != null)
        {
            if (_home)
            {
                var where = string.Equals(info.Dir.TrimEnd('\\'), _s.Pm.Paths.DefaultHomeDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                    ? "~/.claude"
                    : info.Dir;
                HomeHeading.Text = $"{info.Name} is your home profile";
                HomeText.Text = $"This is your own Claude setup ({where}). clauderoo shares its settings, plugins, skills, hooks, " +
                                "agents, commands and MCP servers with your other profiles; it always uses your Claude login.";
            }
            AccountTitle.Text = "Account";
            // The header already says "not signed in": here, what to do about it.
            AccountText.Text = _home
                ? info.Email != null ? $"Signed in as {info.Email}" : "Not signed in — start a session to sign in."
                : info.Email ?? "Start a session to sign in.";
            AccountText.SetResourceReference(TextBlock.ForegroundProperty, info.Email != null ? "Sub" : "Mute");
            LoadStartDir(info.Name);
        }
        UpdateProviderPanels();
    }

    // Shows what fits the profile and the provider picked: the home explanation, or the provider's fields and checks.
    private void UpdateProviderPanels()
    {
        var editable = _info != null && !_home;
        var p = SelectedProvider;
        HomeRow.Visibility = Vis(_info != null && _home);
        ProviderCard.Visibility = Vis(editable);
        ProviderIcon.Symbol = NewProfileDialog.ChoiceGlyph(p);
        VertexFields.Visibility = Vis(editable && p == Providers.Vertex);
        ModelsFields.Visibility = Vis(editable && p == Providers.Vertex && _modelsOpen);
        ModelsChevron.Symbol = _modelsOpen ? Wpf.Ui.Controls.SymbolRegular.ChevronDown24 : Wpf.Ui.Controls.SymbolRegular.ChevronRight24;
        ApiKeyFields.Visibility = Vis(editable && p == Providers.ApiKey);
        TokenFields.Visibility = Vis(editable && p == Providers.Token);
        AccountRow.Visibility = Vis(_info != null && (_home || p == Providers.Login));
        StartDirRow.Visibility = Vis(_info != null);
        CheckSection.Visibility = Vis(editable);
        SignInButton.Visibility = Vis(p == Providers.Vertex);
        LiveCheckBox.Visibility = Vis(LiveCheckShown);
        UpdateLiveNote();
        UpdateForgetLink();
        if (!_loading) ShowCheckRecord(); // a running check keeps running; its result is filed under its profile
    }

    private static Visibility Vis(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;

    // Everything the user can edit here, as one comparable string (dirty tracking).
    private string State() => string.Join("\u0001", SelectedProvider, ProjectBox.Text, RegionBox.Text, SonnetBox.Text,
        OpusBox.Text, HaikuBox.Text, ApiKeyBox.Password, TokenBox.Password);

    // After any edit: what's missing, the Check button, and the shell's Save and Revert (DirtyChanged).
    private void OnEdited()
    {
        if (_loading) return;
        ValidateFields();
        var dirty = IsDirty;
        CheckButton.Content = dirty ? SaveAndCheckText : CheckText;
        CheckButton.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, dirty ? "Save and check" : "Check setup");
        UpdateActionStates();
        if (dirty != _wasDirty)
        {
            _wasDirty = dirty;
            DirtyChanged?.Invoke();
        }
    }

    // Required provider fields; shows what's missing under them.
    private bool ValidateFields()
    {
        string? missing = null;
        if (_info != null && !_home)
        {
            if (SelectedProvider == Providers.Vertex)
            {
                var noProject = string.IsNullOrWhiteSpace(ProjectBox.Text);
                var noRegion = string.IsNullOrWhiteSpace(RegionBox.Text);
                if (noProject || noRegion)
                    missing = noProject && noRegion ? "Enter a project and a region to save."
                        : noProject ? "Enter a project to save." : "Enter a region to save.";
            }
            else if (SelectedProvider == Providers.ApiKey && string.IsNullOrWhiteSpace(ApiKeyBox.Password) && !_hasSavedKey)
                missing = "Paste the API key to save.";
            else if (SelectedProvider == Providers.Token)
            {
                var token = TokenBox.Password.Trim();
                if (token.Length == 0 && !_hasSavedToken) missing = "Paste the token to save.";
                // Never echoes what was typed.
                else if (token.Length > 0 && !token.StartsWith("sk-ant-oat", StringComparison.Ordinal))
                    missing = "That doesn't look like a Claude token: it starts with sk-ant-oat.";
            }
        }
        FieldErrorText.Text = missing ?? "";
        FieldErrorRow.Visibility = Vis(missing != null);
        return missing == null;
    }

    private void OnProviderChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateProviderPanels();
        OnEdited();
    }

    private void OnFieldChanged(object sender, TextChangedEventArgs e) => OnEdited();

    private void OnSecretChanged(object sender, RoutedEventArgs e)
    {
        UpdateCueVisibility();
        OnEdited();
    }

    private void OnModelsToggle(object sender, RoutedEventArgs e)
    {
        _modelsOpen = !_modelsOpen;
        UpdateProviderPanels();
    }

    // ---------- saved key / token ----------

    // The key and token boxes say when a saved one will be used (also one kept from before a provider switch).
    private void ShowSavedCues()
    {
        ApiKeyCue.Text = _hasSavedKey ? KeySavedCue : KeyCue;
        TokenCue.Text = _hasSavedToken ? TokenSavedCue : TokenCueText;
        UpdateCueVisibility();
    }

    private void UpdateCueVisibility()
    {
        ApiKeyCue.Visibility = Vis(ApiKeyBox.Password.Length == 0);
        TokenCue.Visibility = Vis(TokenBox.Password.Length == 0);
    }

    // "Forget the saved key/token": under the picked provider's box when one is saved.
    private void UpdateForgetLink()
    {
        ForgetButton.Content = SelectedProvider == Providers.Token ? "Forget the saved token" : "Forget the saved key";
        ForgetButton.Visibility = Vis(ForgetShown);
    }

    internal bool ForgetShown => _info != null && !_home &&
                                 ((SelectedProvider == Providers.ApiKey && _hasSavedKey) || (SelectedProvider == Providers.Token && _hasSavedToken));

    // Deletes the saved key or token right away (not part of Save), after asking.
    private void OnForget(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (_name is not { } name || _home) return;
        var kind = SelectedProvider;
        if (kind is not (Providers.ApiKey or Providers.Token)) return;
        var word = kind == Providers.Token ? "Claude token" : "API key";
        var inUse = _info?.Provider == kind;
        var detail = inUse ? $"{name} uses it now: its sessions can't sign in until you paste a new one."
                           : "You'll need to paste it again to use it.";
        if (!Confirm($"Delete the saved {word} for {name}?", detail)) return;
        ClearResult();
        _s.Write(() => _s.Pm.ForgetSecret(name, kind));
        if (kind == Providers.Token) _hasSavedToken = false; else _hasSavedKey = false;
        ShowSavedCues();
        UpdateForgetLink();
        OnEdited(); // an API-key profile now needs a key to save
        SetResult($"Deleted the saved {word} for {name}.");
        _s.ProfilesChanged();
    });

    // ---------- the live check's note ----------

    private void OnLiveChanged(object sender, RoutedEventArgs e) => UpdateLiveNote();

    // What the live check does with the secret, and what it costs.
    private void UpdateLiveNote()
    {
        LiveNote.Text = SelectedProvider == Providers.Token
            ? "Live check sends one tiny prompt with the token, so it uses a little of its quota."
            : "Live check tries the key against the Anthropic API (it uses no quota).";
        LiveNote.Visibility = Vis(LiveNoteShown);
    }

    internal bool LiveCheckShown => _info != null && !_home && SelectedProvider is Providers.ApiKey or Providers.Token;
    internal bool LiveNoteShown => LiveCheckShown && LiveCheckBox.IsChecked == true;

    // ---------- checks ----------

    private SetupChecks Checks => _s.Checks;

    private void OnCheck(object sender, RoutedEventArgs e) => Guard(RunCheck);

    /// <summary>Check setup: saves first when there are edits (it tests what is saved), then starts the check.</summary>
    internal void RunCheck()
    {
        if (_name is not { } name || _home || Checks.RunningFor != null) return;
        ClearResult();
        if (IsDirty)
        {
            if (!ValidateFields())
            {
                ShowStatus(null, "Fill in the fields marked above, then Check setup.");
                return;
            }
            if (!Save()) return;
            _s.ProfilesChanged(); // saved here, not by the footer: the header and the list follow
        }
        var provider = SelectedProvider;
        var s = _s;
        Action finished = () => s.ProfilesChanged(); // the sidebar's badge; the page may be gone by then
        if (provider == Providers.Vertex)
        {
            var run = VertexCheck ?? ((n, ct, p) => s.Pm.CheckSetupAsync(n, ct, p));
            Checks.StartChecklist(name, provider, (ct, progress) => run(name, ct, progress), finished);
        }
        else if (LiveCheckBox.IsChecked == true && provider is Providers.ApiKey or Providers.Token)
        {
            var (exe, runner) = (_liveExe, _liveRun); // captured: the running check doesn't keep the page alive
            Checks.StartChecklist(name, provider, (ct, progress) => LiveCheckAsync(name, provider, exe, runner, ct, progress), finished);
        }
        else
        {
            var check = PlainCheck ?? s.Pm.Check;
            Checks.StartPlain(name, provider, () => check(name), finished);
        }
    }

    // The live check of an API key or token, through the hidden CLI (the tray never reads a secret itself). The CLI
    // reports at the end only, so the planned rows wait as Pending and the test itself as Running until then.
    private static async Task<IReadOnlyList<CheckItem>> LiveCheckAsync(string name, string provider, string? exe,
        LiveCheck.Runner? runner, CancellationToken ct,
        IProgress<CheckItem> progress)
    {
        var plan = ProfileManager.SecretCheckPlan(provider);
        foreach (var (key, label) in plan)
            progress.Report(new CheckItem(key == "live" ? CheckStatus.Running : CheckStatus.Pending, label, null) { Key = key });
        var (items, error) = await LiveCheck.RunAsync(name, ct, exe, runner).ConfigureAwait(false);
        if (items == null) throw new ClauderooException(error ?? "The check couldn't run.");
        foreach (var item in items) progress.Report(item);
        return items;
    }

    // The profile's check: running, or the last result if it was made for the provider now picked.
    private void ShowCheckRecord()
    {
        if (_name == null || _home)
        {
            ShowStatus(null, "", none: true);
            ShowCheckList(null);
            return;
        }
        var c = Checks;
        CheckTitle.Text = "Check setup";
        if (IsCheckingHere(c))
        {
            if (SelectedProvider == c.RunningProvider && c.Progress is { Total: > 0 } live)
            {
                // The count is in the card's title, as the mockup: "Check setup · 5 of 9 done". The status line
                // stays, so a screen reader hears that a check is running.
                CheckTitle.Text = $"Check setup · {live.Done} of {live.Total} done";
                ShowStatus(null, "Checking…");
                ShowCheckList(live.Rows, live: true);
            }
            else
            {
                ShowStatus(null, SelectedProvider == Providers.Vertex ? "Checking… (tests a tiny prompt per model)" : "Checking…");
                ShowCheckList(null);
            }
            UpdateActionStates();
            return;
        }
        if (c.RecordFor(_name, SelectedProvider) is not { } rec)
        {
            ShowStatus(null, "", none: true);
            ShowCheckList(null);
            UpdateActionStates();
            return;
        }
        ShowStatus(rec.Status, $"{rec.Message}  Last checked {SetupChecks.When(rec.At)}.");
        ShowCheckList(rec.Items);
        UpdateActionStates();
    }

    // The status line: the check rows' state symbol by status (Info for none), coloured as they are.
    private void ShowStatus(CheckStatus? status, string text, bool none = false)
    {
        var changed = CheckStatusText.Text != text;
        CheckStatusText.Text = text;
        CheckStatusRow.Visibility = Vis(!none && text.Length > 0);
        var (glyph, brush) = status switch
        {
            CheckStatus.Ok => (StateSymbols.Success, "Ok"),
            CheckStatus.Warn => (StateSymbols.Warning, "Warn"),
            CheckStatus.Fail => (StateSymbols.Error, "Bad"),
            _ => (StateSymbols.Info, "Mute"),
        };
        CheckStatusGlyph.Symbol = glyph;
        CheckStatusGlyph.SetResourceReference(Wpf.Ui.Controls.IconElement.ForegroundProperty, brush);
        // The line is a polite live region: say the new text (WPF doesn't raise the event by itself).
        if (changed && text.Length > 0 && !none)
            System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(CheckStatusText)?
                .RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }

    private void ShowCheckList(IReadOnlyList<CheckItem>? items, bool live = false)
    {
        var show = items is { Count: > 0 } && _name != null && !_home;
        // The check list needs the room: fold the optional model names away (one click brings them back).
        if (show && CheckList.Visibility != Visibility.Visible && _modelsOpen)
        {
            _modelsOpen = false;
            ModelsFields.Visibility = Visibility.Collapsed;
            ModelsChevron.Symbol = Wpf.Ui.Controls.SymbolRegular.ChevronRight24;
        }
        if (show) CheckList.SetItems(items!, live);
        CheckList.Visibility = Vis(show);
    }

    // Profile names are case-insensitive, as the checks' records.
    private bool IsCheckingHere(SetupChecks c) =>
        c.RunningFor != null && string.Equals(c.RunningFor, _name, StringComparison.OrdinalIgnoreCase);

    private void UpdateActionStates()
    {
        var c = Checks;
        var checkingHere = IsCheckingHere(c);
        CheckButton.IsEnabled = LiveCheckBox.IsEnabled = c.RunningFor == null;
        CopyButton.IsEnabled = _name != null && !checkingHere && c.RecordFor(_name, SelectedProvider) != null;
    }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        if (_name == null || Checks.RecordFor(_name, SelectedProvider) is not { } rec) return;
        var text = $"{_name}: {rec.Message} (checked {SetupChecks.When(rec.At)})";
        if (rec.Items is { Count: > 0 } items)
            text += Environment.NewLine + string.Join(Environment.NewLine, items.Select(CheckItemFormatter.Format));
        SetClipboard(text);
    }

    private void OnSignIn(object sender, RoutedEventArgs e) => Guard(SignIn);

    private void OnChecksChanged()
    {
        if (_loading) return;
        ShowCheckRecord();
    }

    private Action? _relay;

    // Follows the setup checks while the page is in use. Weakly: a page the shell replaced before it was ever shown
    // (so never unloaded) doesn't stay alive through the tray's long-lived checks, and goes quietly. Changes reported
    // on another thread come over to the page's own.
    private void StartListening()
    {
        if (_relay != null) return;
        var weak = new WeakReference<AccountPage>(this);
        var checks = Checks;
        Action? relay = null;
        relay = () =>
        {
            if (!weak.TryGetTarget(out var page))
            {
                checks.Changed -= relay;
                return;
            }
            if (page.Dispatcher.CheckAccess()) page.OnChecksChanged();
            else page.Dispatcher.BeginInvoke(page.OnChecksChanged);
        };
        _relay = relay;
        checks.Changed += relay;
    }

    private void StopListening()
    {
        if (_relay == null) return;
        Checks.Changed -= _relay;
        _relay = null;
    }

    private void OnLoaded()
    {
        if (_name != null) StartListening();
        ShowCheckRecord(); // what happened while the page was away
        // Closing the window stops a running check, as the old window's did; once per window.
        if (Window.GetWindow(this) is { } w && !HookedWindows.TryGetValue(w, out _))
        {
            HookedWindows.Add(w, new object());
            var checks = Checks;
            w.Closed += (_, _) => checks.Abort();
        }
    }

    // ---------- What's shared? ----------

    private void OnWhatsShared(object sender, RoutedEventArgs e) => ShowInfo(WhatsSharedText, "What's shared?");

    // ---------- start folder: takes effect right away, like a folder mapping; it only tells Start session where to open ----------

    private void LoadStartDir(string name)
    {
        _startDir = _s.Pm.Get(name).StartDir;
        StartDirText.Text = string.IsNullOrEmpty(_startDir) ? "Your user folder" : _startDir;
        // A path is mono in Dark; "Your user folder" is words.
        if (string.IsNullOrEmpty(_startDir)) StartDirText.ClearValue(TextBlock.FontFamilyProperty);
        else StartDirText.SetResourceReference(TextBlock.FontFamilyProperty, "MonoFont");
        ResetStartDirButton.IsEnabled = !string.IsNullOrEmpty(_startDir);
    }

    private void OnChangeStartDir(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (_name is not { } name) return;
        var picked = PickFolder($"Choose the folder {name}'s sessions start in", _startDir);
        if (picked == null) return;
        ClearResult();
        _s.Write(() => _s.Pm.SetStartDir(name, picked));
        LoadStartDir(name);
        SetResult($"{name}'s sessions now start in {StartDirText.Text}.");
        _s.ProfilesChanged();
    });

    private void OnResetStartDir(object sender, RoutedEventArgs e) => Guard(() =>
    {
        if (_name is not { } name) return;
        ClearResult();
        _s.Write(() => _s.Pm.SetStartDir(name, null));
        LoadStartDir(name);
        SetResult($"{name}'s sessions now start in your user folder.");
        _s.ProfilesChanged();
    });

    // ---------- the result line ----------

    /// <summary>
    /// The result line: <paramref name="lines"/>, then each problem's plain title (never the raw text, which speaks to
    /// the command line), with Open Problems… when the tray has its Problems window.
    /// </summary>
    private void ShowReport(IEnumerable<string> lines, IReadOnlyCollection<string> problems)
    {
        var titles = TrayText.ProblemTitles(problems);
        SetResult(string.Join(Environment.NewLine, lines.Concat(titles)), bad: titles.Count > 0,
            link: titles.Count > 0 ? _s.ShowProblems : null);
    }

    private void SetResult(string text, bool bad = false, Action? link = null)
    {
        ResultText.Text = text;
        ResultText.SetResourceReference(TextBlock.ForegroundProperty, bad ? "Bad" : "Tx");
        _resultLink = link;
        ResultLink.Visibility = Vis(link != null);
        PageResult.Show(_s, this, ResultBlock, text, bad, link); // the shell's footer, when hosted (B-21)
    }

    private void ClearResult() => SetResult("");

    // The cues start where typed text does: the box's padding plus its edge (B-38).
    private void AlignCues()
    {
        if (TryFindResource("InputPadding") is not Thickness pad) return;
        var margin = new Thickness(pad.Left + 1, 0, 0, 0);
        ApiKeyCue.Margin = TokenCue.Margin = margin;
    }

    private void OnResultLink(object sender, RoutedEventArgs e) => _resultLink?.Invoke();

    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception e) { ShowError(e.Message); }
    }

    // The themed message box, over the window the page is in.
    private object? Owner => Window.GetWindow(this);
}
