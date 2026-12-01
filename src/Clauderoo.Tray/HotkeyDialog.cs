using System.Runtime.InteropServices;

namespace Clauderoo.Tray;

/// <summary>
/// "Press a new shortcut": the box records the key combination pressed in it. OK saves it, Turn off clears it, Default
/// goes back to <see cref="Hotkey.Default"/>. Layout is auto-sized, so it fits at any display scaling.
/// </summary>
sealed class HotkeyDialog : Form
{
    private readonly TextBox _box = new() { Dock = DockStyle.Fill, ReadOnly = true, ShortcutsEnabled = false, TextAlign = HorizontalAlignment.Center };
    private readonly Button _ok;
    private Hotkey? _captured;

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
        _box.Margin = Scaled(0, 6, 0, 12);
        _box.AccessibleName = "Press a new shortcut";
        _box.Text = string.IsNullOrEmpty(current) ? "(off)" : current;
        _box.KeyDown += OnBoxKeyDown;
        _box.PreviewKeyDown += (_, e) => e.IsInputKey = true;

        var layout = new TableLayoutPanel
        {
            ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill,
            MinimumSize = new Size(width, 0),
        };
        layout.Controls.Add(new Label { Text = prompt, AutoSize = true, MaximumSize = new Size(width, 0), Margin = Padding.Empty, UseMnemonic = false });
        layout.Controls.Add(_box);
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
        _captured = h;
        _box.Text = h.ToString();
        _ok.Enabled = true;
    }

    private void OnBoxKeyDown(object? sender, KeyEventArgs e)
    {
        // Escape alone cancels the dialog, and Tab leaves the box: only a combination with a modifier is captured.
        var win = IsDown(0x5B) || IsDown(0x5C);
        if (!(e.Control || e.Alt || e.Shift || win))
        {
            if (e.KeyCode is Keys.Escape or Keys.Tab) return;
            e.SuppressKeyPress = e.Handled = true;
            return;
        }
        e.SuppressKeyPress = e.Handled = true;
        if (Hotkey.IsModifierKeyCode(e.KeyCode) || e.KeyCode == Keys.None) return; // still holding the modifiers
        Record(new Hotkey(e.KeyCode, e.Control, e.Alt, e.Shift, win));
    }

    private static bool IsDown(int vk) => (GetKeyState(vk) & 0x8000) != 0;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int vk);

    /// <param name="current">The hotkey now in use, shown first; null or "" when it is off.</param>
    /// <returns>The canonical hotkey, "" for off, or null when cancelled.</returns>
    public static string? Ask(string? current, IWin32Window? owner = null)
    {
        using var dlg = new HotkeyDialog(current);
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
}
