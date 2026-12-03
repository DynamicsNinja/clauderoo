using System.Runtime.InteropServices;
using System.Windows.Input;
using Keys = System.Windows.Forms.Keys;

namespace Clauderoo.Tray;

/// <summary>
/// "Press a new shortcut": the box records the key combination pressed in it. OK saves it, Turn off clears it, Default
/// goes back to <see cref="Hotkey.Default"/>.
/// </summary>
internal sealed partial class HotkeyDialog : ClauderooWindow
{
    /// <summary>What the box shows while no shortcut is set.</summary>
    internal const string OffText = "Off";

    private Hotkey? _captured;
    private bool _modal;
    private static HotkeyDialog? _open;

    /// <summary>The canonical hotkey, "" for off, or null when cancelled.</summary>
    public string? ResultValue { get; private set; }

    private HotkeyDialog(string? current)
    {
        InitializeComponent();
        if (string.IsNullOrEmpty(current))
        {
            Box.Text = OffText;
            Box.SetResourceReference(ForegroundProperty, "Mute");
        }
        else Box.Text = current;
        Loaded += (_, _) => Box.Focus();
    }

    private void OnOk(object sender, System.Windows.RoutedEventArgs e) => Finish(_captured?.ToString());
    private void OnOff(object sender, System.Windows.RoutedEventArgs e) => Finish("");
    private void OnDefault(object sender, System.Windows.RoutedEventArgs e) => Finish(Hotkey.Default);

    private void Finish(string? value)
    {
        if (value == null) return;
        ResultValue = value;
        if (_modal) DialogResult = true;
        else Close();
    }

    /// <summary>Records <paramref name="h"/> as the new shortcut (what a key press in the box does).</summary>
    internal void Record(Hotkey h)
    {
        FieldMessage.Show(Hint, "", FieldMessage.Error);
        _captured = h;
        Box.Text = h.ToString();
        Box.ClearValue(ForegroundProperty); // the implicit style's text colour, no longer the "Off" placeholder's
        Ok.IsEnabled = true;
    }

    internal enum KeyAction { Ignore, PassThrough, Reject, Accept }

    /// <summary>What a key press in the box means: <paramref name="Hint"/> says why a combination is refused.</summary>
    internal readonly record struct KeyResult(KeyAction Action, Hotkey? Hotkey = null, string? Hint = null);

    /// <summary>
    /// Decides what pressing <paramref name="keyCode"/> with <paramref name="modifiers"/> (Control, Alt, Shift flags) and
    /// the Windows key does in the box. Escape, and Tab with Ctrl or Shift, keep working for the dialog; a lone modifier or a
    /// key with none is ignored; a hotkey needs Ctrl, Alt or Win (Shift alone would take over typing) and must be
    /// a name that is read back from the config, and must not be AltGr+key that types a character on an installed keyboard
    /// layout (<paramref name="typedCharacter"/>; default: <see cref="KeyboardLayouts.TypedCharacter"/>).
    /// </summary>
    internal static KeyResult Classify(Keys keyCode, Keys modifiers, bool win = false, Func<Hotkey, string?>? typedCharacter = null)
    {
        var ctrl = (modifiers & Keys.Control) != 0;
        var alt = (modifiers & Keys.Alt) != 0;
        var shift = (modifiers & Keys.Shift) != 0;
        if (keyCode == Keys.Escape && !ctrl && !alt && !shift && !win) return new(KeyAction.PassThrough);
        if (keyCode == Keys.Tab && !alt && !win) return new(KeyAction.PassThrough); // Tab, Shift+Tab, Ctrl+Tab: moving around the dialog
        if (Hotkey.IsModifierKeyCode(keyCode) || keyCode == Keys.None || !(ctrl || alt || shift || win)) return new(KeyAction.Ignore);
        if (!(ctrl || alt || win)) return new(KeyAction.Reject, null, "Add Ctrl, Alt or Win: Shift alone would break typing.");
        if (alt && keyCode == Keys.F4) return new(KeyAction.Reject, null, "Alt+F4 closes windows. Choose another shortcut.");
        var h = new Hotkey(keyCode, ctrl, alt, shift, win);
        if (!Hotkey.TryParse(h.ToString(), out var back) || back != h) return new(KeyAction.Reject, null, "That key can't be used in a shortcut.");
        if ((typedCharacter ?? KeyboardLayouts.TypedCharacter)(h) is { } ch)
            return new(KeyAction.Reject, null, TrayText.HotkeyTypesCharacterHint(h.ToString(), ch));
        return new(KeyAction.Accept, h);
    }

    /// <summary>The box's text, the reason shown under it and whether OK can be pressed (for tests).</summary>
    internal string BoxText => Box.Text;
    internal string HintText => Hint.Content as string ?? "";
    internal bool OkEnabled => Ok.IsEnabled;

    private void OnBoxPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // Alt+key arrives as Key.System, with the key itself in SystemKey; keys an input method took are ignored.
        var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, Key.DeadCharProcessed => e.DeadCharProcessedKey, _ => e.Key };
        var mods = Keys.None;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) mods |= Keys.Control;
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0) mods |= Keys.Alt;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) mods |= Keys.Shift;
        if (HandleKey((Keys)KeyInterop.VirtualKeyFromKey(key), mods, WinDown())) e.Handled = true;
    }

    /// <summary>What a key press in the box does; true when the box consumes it (Esc and Tab are left to the dialog).</summary>
    internal bool HandleKey(Keys keyCode, Keys modifiers, bool win)
    {
        var r = Classify(keyCode, modifiers, win);
        if (r.Action == KeyAction.PassThrough) return false;
        if (r.Action == KeyAction.Accept) Record(r.Hotkey!.Value);
        else if (r.Action == KeyAction.Reject) FieldMessage.Show(Hint, r.Hint, FieldMessage.Error);
        return true;
    }

    private static bool WinDown() => IsDown(0x5B) || IsDown(0x5C);

    private static bool IsDown(int vk) => (GetKeyState(vk) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int vk);

    /// <param name="current">The hotkey now in use, shown first; null or "" when it is off.</param>
    /// <returns>The canonical hotkey, "" for off, or null when cancelled.</returns>
    public static string? Ask(string? current, IWin32Window? owner = null)
    {
        var dlg = new HotkeyDialog(current) { _modal = true };
        _open = dlg;
        try
        {
            if (owner == null || owner.Handle == IntPtr.Zero)
            {
                dlg.Topmost = true;
                WpfHost.ShowDialog(dlg);
            }
            else
            {
                dlg.WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner;
                WpfHost.ShowDialog(dlg, owner.Handle);
            }
            return dlg.ResultValue;
        }
        finally { _open = null; }
    }

    /// <summary>True (after bringing it to the front) when the dialog is already open.</summary>
    public static bool ActivateOpen()
    {
        if (_open is not { } d) return false;
        d.Activate();
        return true;
    }
}
