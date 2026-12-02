namespace Clauderoo.Tray;

/// <summary>
/// The folder-launcher hotkey's life in the tray: registers what the config asks for, says so once when it can't (another
/// app or Windows has it, or it types a character on an installed keyboard layout), retries a refused one quietly, and
/// changes it only when the new one registers. No windows here, so it is tested with a fake listener and layout check.
/// </summary>
internal sealed class LauncherHotkeyController
{
    private readonly HotkeyListener _listener;
    private readonly Action<string> _notice;
    private readonly Action<string?> _changed;
    private readonly Func<Hotkey, string?> _typedCharacter;
    private Hotkey? _wanted;
    private bool _haveWanted;
    private bool _suspended;

    /// <summary>The hotkey Windows accepted (null: off, or refused).</summary>
    public Hotkey? Registered { get; private set; }

    /// <param name="notice">Shows a refusal (the whole text: in use, or types a character).</param>
    /// <param name="changed">Announces a hotkey changed from the dialog (null: off).</param>
    /// <param name="typedCharacter">What the hotkey types on an installed keyboard layout, or null (default: <see cref="KeyboardLayouts.TypedCharacter"/>).</param>
    public LauncherHotkeyController(HotkeyListener listener, Action<string> notice, Action<string?> changed,
        Func<Hotkey, string?>? typedCharacter = null)
    {
        _listener = listener;
        _notice = notice;
        _changed = changed;
        _typedCharacter = typedCharacter ?? KeyboardLayouts.TypedCharacter;
    }

    /// <summary>At startup, and when the config names a different hotkey: registers it (or releases it when off).</summary>
    public void Apply(Hotkey? wanted) => Apply(wanted, notify: true);

    private void Apply(Hotkey? wanted, bool notify)
    {
        _wanted = wanted;
        _haveWanted = true;
        Registered = null;
        if (wanted is not { } h) { _listener.Unregister(); return; }
        if (!_listener.Available) return; // already logged; the tray runs without the hotkey
        if (_typedCharacter(h) is { } ch)
        {
            _listener.Unregister();
            if (notify) _notice(TrayText.HotkeyTypesCharacter(h.ToString(), ch));
            return;
        }
        if (_listener.Register(h)) { Registered = h; return; }
        if (notify) _notice(TrayText.HotkeyInUse(h.ToString()));
    }

    /// <summary>
    /// The config was read again (menu opened, sync): applies it when it names another hotkey; when it names the same
    /// one and that was refused, tries it again without a second notice (the other app may have let it go).
    /// </summary>
    public void Sync(Hotkey? configured)
    {
        if (_suspended) return;
        if (!_haveWanted || _wanted != configured) Apply(configured, notify: true);
        else if (Registered == null && configured != null) Apply(configured, notify: false);
    }

    /// <summary>Releases the hotkey while its dialog is open (pressing it would otherwise open the launcher).</summary>
    public void Suspend()
    {
        _suspended = true;
        _listener.Unregister();
    }

    /// <summary>Puts back what was registered before <see cref="Suspend"/>, without a notice.</summary>
    public void Resume()
    {
        _suspended = false;
        if (Registered is { } h) _listener.Register(h);
    }

    /// <summary>
    /// Switches to <paramref name="value"/> (a hotkey, "" for off, or <see cref="Hotkey.Default"/>): registered first,
    /// saved only when Windows accepts it. When it doesn't (or it types a character), the old hotkey is registered again,
    /// nothing is saved and only the notice is shown. Call between <see cref="Suspend"/> and the end of the dialog.
    /// </summary>
    public async Task<bool> ChangeAsync(string value, Func<string?, Task> save)
    {
        try
        {
            var stored = value == Hotkey.Default ? null : value; // the default is "not set", so it follows future defaults
            var wanted = Hotkey.FromConfig(stored);
            if (wanted is { } h && _listener.Available && _typedCharacter(h) is { } ch)
            {
                _suspended = false;
                _notice(TrayText.HotkeyTypesCharacter(h.ToString(), ch));
                Resume();
                return false;
            }
            if (wanted is { } w && (!_listener.Available || !_listener.Register(w)))
            {
                _suspended = false;
                if (_listener.Available) _notice(TrayText.HotkeyInUse(w.ToString()));
                Resume();
                return false;
            }
            try { await save(stored); }
            catch { _suspended = false; Resume(); throw; }
            _wanted = wanted;
            _haveWanted = true;
            Registered = wanted;
            if (wanted == null) _listener.Unregister();
            _suspended = false;
            _changed(wanted?.ToString());
            return true;
        }
        finally { _suspended = false; }
    }

    /// <summary>
    /// Folder launcher hotkey…: suspends the hotkey (or pressing it would open the launcher instead of being captured),
    /// asks (<paramref name="ask"/> gets the current hotkey and <paramref name="owner"/>, the window the dialog is
    /// modal to, 0 for none; the default is <see cref="HotkeyDialog.Ask"/>), then registers and saves the answer
    /// (<see cref="ChangeAsync"/>). True only when the hotkey actually changed: false when cancelled, when the same one
    /// was picked again, or when the new one couldn't be registered (then the notice says why).
    /// </summary>
    public async Task<bool> ChooseAsync(Hotkey? current, IntPtr owner, Func<string?, Task> save,
        Func<string?, IntPtr, string?>? ask = null)
    {
        ask ??= AskDialog;
        Suspend();
        string? value;
        try { value = ask(current?.ToString(), owner); }
        catch { Resume(); throw; }
        if (value == null) { Resume(); return false; }
        var wanted = Hotkey.FromConfig(value == Hotkey.Default ? null : value);
        // Applied either way (the same one again retries a registration that failed), but only a new one is a change.
        return await ChangeAsync(value, save) && wanted != current;
    }

    /// <summary>The real dialog: centred on and modal to <paramref name="owner"/> when there is one.</summary>
    internal static string? AskDialog(string? current, IntPtr owner) =>
        HotkeyDialog.Ask(current, owner == IntPtr.Zero ? null : new WindowHandle(owner));

    private sealed class WindowHandle(IntPtr handle) : System.Windows.Forms.IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }
}
