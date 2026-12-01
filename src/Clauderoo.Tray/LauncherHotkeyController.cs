namespace Clauderoo.Tray;

/// <summary>
/// The folder-launcher hotkey's life in the tray: registers what the config asks for, says so once when another app
/// already has it, and changes it only when the new one registers. No windows here, so it is tested with a fake listener.
/// </summary>
internal sealed class LauncherHotkeyController
{
    private readonly HotkeyListener _listener;
    private readonly Action<string> _inUse;
    private readonly Action<string?> _changed;
    private Hotkey? _wanted;
    private bool _haveWanted;
    private bool _suspended;

    /// <summary>The hotkey Windows accepted (null: off, or refused).</summary>
    public Hotkey? Registered { get; private set; }

    public LauncherHotkeyController(HotkeyListener listener, Action<string> inUse, Action<string?> changed)
    {
        _listener = listener;
        _inUse = inUse;
        _changed = changed;
    }

    /// <summary>At startup, and when the config names a different hotkey: registers it (or releases it when off).</summary>
    public void Apply(Hotkey? wanted)
    {
        _wanted = wanted;
        _haveWanted = true;
        Registered = null;
        if (wanted is not { } h) { _listener.Unregister(); return; }
        if (!_listener.Available) return; // already logged; the tray runs without the hotkey
        if (_listener.Register(h)) { Registered = h; return; }
        _inUse(h.ToString());
    }

    /// <summary>The config was read again (menu opened, sync): applies it only when it names another hotkey.</summary>
    public void Sync(Hotkey? configured)
    {
        if (_suspended || (_haveWanted && _wanted == configured)) return;
        Apply(configured);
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
    /// saved only when Windows accepts it. When it doesn't, the old hotkey is registered again, nothing is saved and only
    /// the in-use notice is shown. Call between <see cref="Suspend"/> and the end of the dialog.
    /// </summary>
    public async Task<bool> ChangeAsync(string value, Func<string?, Task> save)
    {
        try
        {
            var stored = value == Hotkey.Default ? null : value; // the default is "not set", so it follows future defaults
            var wanted = Hotkey.FromConfig(stored);
            if (wanted is { } h && (!_listener.Available || !_listener.Register(h)))
            {
                _suspended = false;
                if (_listener.Available) _inUse(h.ToString());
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
}
