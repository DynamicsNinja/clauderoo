using System.Runtime.InteropServices;

namespace Clauderoo.Tray;

/// <summary>
/// Owns one global hotkey (RegisterHotKey) on a message-only window and raises <see cref="Pressed"/> on the UI thread
/// when it is pressed. Registering again replaces the old hotkey.
/// </summary>
internal sealed class HotkeyListener : IDisposable
{
    internal const int HotkeyId = 0x434C;
    const int WmHotkey = 0x0312;
    const uint ModAlt = 1, ModControl = 2, ModShift = 4, ModWin = 8, ModNoRepeat = 0x4000;
    static readonly IntPtr HwndMessage = new(-3);

    readonly Func<IntPtr, int, uint, uint, bool> _register;
    readonly Func<IntPtr, int, bool> _unregister;
    readonly NativeWindow? _window;
    bool _registered;

    public event Action? Pressed;

    /// <summary>The real thing: a message-only window and the Windows API.</summary>
    public HotkeyListener() : this(l => new MessageWindow(l)) { }

    /// <summary>
    /// The real Windows API with a window made by <paramref name="makeWindow"/>. When that throws, the listener stays
    /// unavailable (and logs it) rather than keeping the tray from starting.
    /// </summary>
    internal HotkeyListener(Func<HotkeyListener, NativeWindow> makeWindow)
    {
        _register = RegisterHotKey;
        _unregister = UnregisterHotKey;
        try { _window = makeWindow(this); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Core.AppLog.Warn($"Tray: the folder launcher hotkey is off: its window couldn't be created ({e.Message})");
            Available = false;
        }
    }

    /// <summary>False when the hotkey window couldn't be created: <see cref="Register"/> then always fails.</summary>
    public bool Available { get; private set; } = true;

    /// <summary>For tests: no window, no Windows API (the window handle passed on is zero).</summary>
    internal HotkeyListener(Func<IntPtr, int, uint, uint, bool> register, Func<IntPtr, int, bool> unregister)
    {
        _register = register;
        _unregister = unregister;
    }

    IntPtr Handle => _window?.Handle ?? IntPtr.Zero;

    /// <summary>False when Windows refuses (another app already has it). Any hotkey registered before is released first.</summary>
    public bool Register(Hotkey h)
    {
        Unregister();
        if (!Available) return false;
        var mods = ModNoRepeat | (h.Ctrl ? ModControl : 0) | (h.Alt ? ModAlt : 0) | (h.Shift ? ModShift : 0) | (h.Win ? ModWin : 0);
        _registered = _register(Handle, HotkeyId, mods, (uint)h.Key);
        return _registered;
    }

    public void Unregister()
    {
        if (!_registered) return;
        _registered = false;
        _unregister(Handle, HotkeyId);
    }

    /// <summary>Handles a window message; true when it was our hotkey (and <see cref="Pressed"/> was raised).</summary>
    internal bool HandleMessage(int msg, IntPtr wParam)
    {
        if (msg != WmHotkey || !_registered || (int)wParam != HotkeyId) return false;
        Pressed?.Invoke();
        return true;
    }

    public void Dispose()
    {
        Unregister();
        _window?.DestroyHandle();
    }

    sealed class MessageWindow : NativeWindow
    {
        readonly HotkeyListener _owner;

        public MessageWindow(HotkeyListener owner)
        {
            _owner = owner;
            CreateHandle(new CreateParams { Caption = "clauderoo-hotkey", Parent = HwndMessage });
        }

        protected override void WndProc(ref Message m)
        {
            if (!_owner.HandleMessage(m.Msg, m.WParam)) base.WndProc(ref m);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
