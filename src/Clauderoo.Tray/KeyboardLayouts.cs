using System.Runtime.InteropServices;

namespace Clauderoo.Tray;

/// <summary>
/// Windows treats AltGr as Ctrl+Alt, so a Ctrl+Alt hotkey would swallow the character AltGr+key types on some layouts
/// (Polish (Programmers): AltGr+C is "ć"). This asks every installed keyboard layout what the combination types, without
/// loading or activating any layout and without touching the keyboard state of this thread.
/// </summary>
internal static class KeyboardLayouts
{
    const int VkShift = 0x10, VkControl = 0x11, VkMenu = 0x12, VkLShift = 0xA0, VkLControl = 0xA2, VkRMenu = 0xA5;
    const uint MapVkToVsc = 0;
    const uint NoStateChange = 4; // ToUnicodeEx: don't change the keyboard state (no dead key left pending)

    /// <summary>
    /// The character Ctrl+Alt[+Shift]+key types on one of the installed layouts, or null. Only a hotkey with Ctrl and
    /// Alt and without Win can be typed (a Win combination never types).
    /// </summary>
    public static string? TypedCharacter(Hotkey h)
    {
        if (!h.Ctrl || !h.Alt || h.Win) return null;
        try
        {
            var n = GetKeyboardLayoutList(0, null);
            if (n <= 0) return null;
            var layouts = new IntPtr[n];
            n = GetKeyboardLayoutList(n, layouts);
            var state = new byte[256];
            state[VkControl] = state[VkLControl] = state[VkMenu] = state[VkRMenu] = 0x80;
            if (h.Shift) state[VkShift] = state[VkLShift] = 0x80;
            var buf = new char[8];
            for (var i = 0; i < n; i++)
            {
                var scan = MapVirtualKeyEx((uint)h.Key, MapVkToVsc, layouts[i]);
                var got = ToUnicodeEx((uint)h.Key, scan, state, buf, buf.Length, NoStateChange, layouts[i]);
                if (got == 0) continue;
                // -1 is a dead key (it types with the next key): a collision too.
                var text = new string(buf, 0, Math.Min(got < 0 ? 1 : got, buf.Length));
                if (text.Length > 0 && !text.Any(char.IsControl)) return text;
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        return null;
    }

    [DllImport("user32.dll")]
    static extern int GetKeyboardLayoutList(int nBuff, [Out] IntPtr[]? lpList);

    [DllImport("user32.dll")]
    static extern uint MapVirtualKeyEx(uint uCode, uint uMapType, IntPtr dwhkl);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int ToUnicodeEx(uint wVirtKey, uint wScanCode, byte[] lpKeyState, [Out] char[] pwszBuff, int cchBuff,
        uint wFlags, IntPtr dwhkl);
}
