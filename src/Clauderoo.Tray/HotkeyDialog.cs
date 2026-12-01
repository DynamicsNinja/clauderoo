using System.Runtime.InteropServices;

namespace Clauderoo.Tray;

/// <summary>
/// "Press a new shortcut": the box records the key combination pressed in it. OK saves it, Turn off clears it, Default
/// goes back to <see cref="Hotkey.Default"/>. Layout is auto-sized, so it fits at any display scaling.
/// </summary>
internal sealed class HotkeyDialog : Form
{
    private readonly TextBox _box = new() { Dock = DockStyle.Fill, ReadOnly = true, ShortcutsEnabled = false, TextAlign = HorizontalAlignment.Center };
    private readonly Button _ok;
    private Hotkey? _captured;
    private readonly Label _hint = new() { AutoSize = true, Margin = new Padding(0), UseMnemonic = false };
    private static HotkeyDialog? _open;

    /// <summary>The canonical hotkey, "" for off, or null when cancelled.</summary>
    public string? ResultValue { get; private set; }

    private HotkeyDialog(string? current)
    {
        Text = "Folder launcher hotkey";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        ShowIcon = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = Scaled(12, 12, 12, 12);

        var width = LogicalToDeviceUnits(340);
        _ok = new Button { Text = "OK", AutoSize = true, MinimumSize = new Size(LogicalToDeviceUnits(80), 0), Enabled = false };
        var cancel = new Button
        {
            Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true,
            MinimumSize = new Size(LogicalToDeviceUnits(80), 0), Margin = Scaled(6, 0, 0, 0),
        };
        var off = new Button { Text = "Turn off", AutoSize = true, Margin = Scaled(0, 0, 6, 0) };
        var def = new Button { Text = "Default", AutoSize = true, Margin = Scaled(0, 0, 6, 0) };
        _ok.Click += (_, _) => Finish(_captured?.ToString());
        off.Click += (_, _) => Finish("");
        def.Click += (_, _) => Finish(Hotkey.Default);

        var buttons = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty };
        var left = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        left.Controls.AddRange([off, def]);
        var right = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Right, Margin = Padding.Empty, WrapContents = false,
        };
        right.Controls.AddRange([cancel, _ok]);
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buttons.Controls.Add(left, 0, 0);
        buttons.Controls.Add(right, 1, 0);

        var prompt = "Press the shortcut you want to use. It needs Ctrl, Alt, Shift or Win, plus one other key.";
        _box.Margin = Scaled(0, 6, 0, 3);
        _hint.Margin = Scaled(0, 0, 0, 12);
        _hint.MaximumSize = new Size(width, 0);
        _hint.MinimumSize = new Size(0, TextRenderer.MeasureText("Ag", Font).Height);
        _hint.ForeColor = StatusColors.Fail;
        _box.AccessibleName = "Press a new shortcut";
        _box.Text = string.IsNullOrEmpty(current) ? "(off)" : current;
        _box.KeyDown += OnBoxKeyDown;
        _box.PreviewKeyDown += (_, e) => e.IsInputKey = Classify(e.KeyCode, e.Modifiers, WinDown()).Action != KeyAction.PassThrough;

        var layout = new TableLayoutPanel
        {
            ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill,
            MinimumSize = new Size(width, 0),
        };
        layout.Controls.Add(new Label { Text = prompt, AutoSize = true, MaximumSize = new Size(width, 0), Margin = Padding.Empty, UseMnemonic = false });
        layout.Controls.Add(_box);
        layout.Controls.Add(_hint);
        layout.Controls.Add(buttons);
        Controls.Add(layout);

        CancelButton = cancel;
        ActiveControl = _box;
    }

    private Padding Scaled(int l, int t, int r, int b) =>
        new(LogicalToDeviceUnits(l), LogicalToDeviceUnits(t), LogicalToDeviceUnits(r), LogicalToDeviceUnits(b));

    private void Finish(string? value)
    {
        if (value == null) return;
        ResultValue = value;
        DialogResult = DialogResult.OK;
        Close();
    }

    /// <summary>Records <paramref name="h"/> as the new shortcut (what a key press in the box does).</summary>
    internal void Record(Hotkey h)
    {
        _hint.Text = "";
        _captured = h;
        _box.Text = h.ToString();
        _ok.Enabled = true;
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

    private void OnBoxKeyDown(object? sender, KeyEventArgs e)
    {
        var r = Classify(e.KeyCode, e.Modifiers, WinDown());
        if (r.Action == KeyAction.PassThrough) return;
        e.SuppressKeyPress = e.Handled = true;
        if (r.Action == KeyAction.Accept) Record(r.Hotkey!.Value);
        else if (r.Action == KeyAction.Reject) _hint.Text = r.Hint ?? "";
    }

    private static bool WinDown() => IsDown(0x5B) || IsDown(0x5C);

    private static bool IsDown(int vk) => (GetKeyState(vk) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int vk);

    /// <param name="current">The hotkey now in use, shown first; null or "" when it is off.</param>
    /// <returns>The canonical hotkey, "" for off, or null when cancelled.</returns>
    public static string? Ask(string? current, IWin32Window? owner = null)
    {
        using var dlg = new HotkeyDialog(current);
        _open = dlg;
        try
        {
            if (owner == null)
            {
                dlg.TopMost = true;
                dlg.ShowDialog();
            }
            else
            {
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.ShowDialog(owner);
            }
            return dlg.ResultValue;
        }
        finally { _open = null; }
    }

    /// <summary>True (after bringing it to the front) when the dialog is already open.</summary>
    public static bool ActivateOpen()
    {
        if (_open is not { IsDisposed: false } d) return false;
        d.Activate();
        return true;
    }
}
