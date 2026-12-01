namespace Clauderoo.Tray;

/// <summary>A global shortcut: one key plus at least one modifier. Written "Ctrl+Alt+C" (modifiers in the order Ctrl, Alt, Shift, Win).</summary>
internal readonly record struct Hotkey(Keys Key, bool Ctrl, bool Alt, bool Shift, bool Win)
{
    public const string Default = "Ctrl+Alt+C";

    /// <summary>Case-insensitive; tokens joined by +, spaces allowed, modifiers in any order; one or more modifiers and exactly one other key.</summary>
    public static bool TryParse(string? s, out Hotkey h)
    {
        h = default;
        if (string.IsNullOrWhiteSpace(s)) return false;
        bool ctrl = false, alt = false, shift = false, win = false;
        Keys? key = null;
        foreach (var raw in s.Split('+'))
        {
            var t = raw.Trim();
            if (t.Length == 0) return false;
            switch (t.ToLowerInvariant())
            {
                case "ctrl" or "control": if (ctrl) return false; ctrl = true; continue;
                case "alt": if (alt) return false; alt = true; continue;
                case "shift": if (shift) return false; shift = true; continue;
                case "win" or "windows": if (win) return false; win = true; continue;
            }
            if (key != null || !TryKey(t, out var k)) return false;
            key = k;
        }
        if (key == null || !(ctrl || alt || shift || win)) return false;
        h = new Hotkey(key.Value, ctrl, alt, shift, win);
        return true;
    }

    static bool TryKey(string t, out Keys key)
    {
        key = Keys.None;
        if (CharKeys.TryGetValue(t, out var ck)) { key = ck; return true; }
        if (t.Length == 1 && char.IsAsciiDigit(t[0])) { key = Keys.D0 + (t[0] - '0'); return true; }
        // Names only: a number or a "A, B" list would parse as raw or combined flags.
        if (!char.IsLetter(t[0]) || t.Contains(',') || !Enum.TryParse(t, true, out Keys k) || !Enum.IsDefined(k)) return false;
        if (IsModifierKey(k) || k == Keys.None) return false;
        key = k;
        return true;
    }

    /// <summary>Keys shown as the character on them; parsed back from it too (the plain names, e.g. Oemcomma, also work).</summary>
    static readonly Dictionary<string, Keys> CharKeys = new()
    {
        [","] = Keys.Oemcomma, ["."] = Keys.OemPeriod, ["-"] = Keys.OemMinus, ["="] = Keys.Oemplus, ["/"] = Keys.OemQuestion,
        ["\\"] = Keys.Oem5, ["`"] = Keys.Oemtilde, ["["] = Keys.OemOpenBrackets, ["]"] = Keys.Oem6, [";"] = Keys.Oem1, ["'"] = Keys.Oem7,
    };

    static string KeyName(Keys k)
    {
        if (k is >= Keys.D0 and <= Keys.D9) return ((int)(k - Keys.D0)).ToString();
        foreach (var (name, key) in CharKeys) if (key == k) return name;
        return k switch { Keys.Return => "Enter", Keys.Next => "PageDown", Keys.Prior => "PageUp", _ => k.ToString() };
    }

    static bool IsModifierKey(Keys k) => k is Keys.ControlKey or Keys.LControlKey or Keys.RControlKey or Keys.ShiftKey
        or Keys.LShiftKey or Keys.RShiftKey or Keys.Menu or Keys.LMenu or Keys.RMenu or Keys.LWin or Keys.RWin
        or Keys.Control or Keys.Shift or Keys.Alt or Keys.Modifiers or Keys.KeyCode;

    public static bool IsModifierKeyCode(Keys k) => IsModifierKey(k);

    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        if (Win) parts.Add("Win");
        parts.Add(KeyName(Key));
        return string.Join('+', parts);
    }

    /// <summary>The configured hotkey: missing is the default, "" is off (null), anything unreadable is the default (logged).</summary>
    public static Hotkey? FromConfig(string? configValue) => FromConfig(configValue, Core.AppLog.Warn);

    static string? _warnedAbout; // the config is read on every menu opening: one warning per unreadable value

    /// <summary><see cref="FromConfig(string?)"/> with the warning about an unreadable value going to <paramref name="warn"/>.</summary>
    internal static Hotkey? FromConfig(string? configValue, Action<string> warn)
    {
        if (configValue == null) return Parse(Default);
        if (configValue.Length == 0) return null;
        if (TryParse(configValue, out var h)) return h;
        if (configValue != _warnedAbout)
        {
            _warnedAbout = configValue;
            warn($"Tray: the folder launcher hotkey \"{configValue}\" in config.json isn't a shortcut clauderoo can read; using {Default}.");
        }
        return Parse(Default);
    }

    static Hotkey Parse(string s) => TryParse(s, out var h) ? h : throw new InvalidOperationException(s);
}
