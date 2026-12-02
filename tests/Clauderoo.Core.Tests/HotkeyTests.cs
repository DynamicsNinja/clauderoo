using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

public class HotkeyTests
{
    [Theory]
    [InlineData("Ctrl+Alt+C", "Ctrl+Alt+C")]
    [InlineData("ctrl + alt + c", "Ctrl+Alt+C")]
    [InlineData("Alt+Ctrl+C", "Ctrl+Alt+C")]
    [InlineData("Ctrl+Shift+F12", "Ctrl+Shift+F12")]
    [InlineData("Win+Alt+K", "Alt+Win+K")]
    public void TryParse_Valid_RoundTripsCanonical(string s, string canonical)
    {
        Assert.True(Hotkey.TryParse(s, out var h));
        Assert.Equal(canonical, h.ToString());
        Assert.True(Hotkey.TryParse(h.ToString(), out var again));
        Assert.Equal(h, again);
    }

    [Theory]
    [InlineData("C"), InlineData("Ctrl+Alt"), InlineData("Ctrl+Alt+C+D"), InlineData("Ctrl+Bogus"), InlineData("")]
    [InlineData(null), InlineData("Ctrl+Ctrl+C"), InlineData("Ctrl+A,B"), InlineData("Ctrl++C"), InlineData("Ctrl+7000")]
    public void TryParse_Invalid(string? s) => Assert.False(Hotkey.TryParse(s, out _));

    [Fact]
    public void TryParse_Digits_UseTheDigitName()
    {
        Assert.True(Hotkey.TryParse("Ctrl+Alt+5", out var h));
        Assert.Equal(Keys.D5, h.Key);
        Assert.Equal("Ctrl+Alt+5", h.ToString());
    }

    [Fact]
    public void FromConfig_MissingDefault_EmptyOff_InvalidDefault()
    {
        Assert.Equal(Hotkey.Default, Hotkey.FromConfig(null)!.Value.ToString());
        Assert.Null(Hotkey.FromConfig(""));
        Assert.Equal(Hotkey.Default, Hotkey.FromConfig("nonsense")!.Value.ToString());
        Assert.Equal("Ctrl+Shift+F12", Hotkey.FromConfig("shift+ctrl+f12")!.Value.ToString());
    }

    sealed class Fake
    {
        public readonly List<string> Calls = [];
        public bool Result = true;
        public HotkeyListener Make() => new(
            (_, id, mods, vk) => { Calls.Add($"reg {mods}:{vk}"); return Result; },
            (_, id) => { Calls.Add($"unreg {id}"); return true; });
    }

    static Hotkey Parse(string s) { Assert.True(Hotkey.TryParse(s, out var h)); return h; }

    // The keyboard-layout seam: no installed layout types anything (tests never depend on this PC's layouts).
    static string? NoLayoutTypesIt(Hotkey _) => null;

    // Polish (Programmers): AltGr+C types "ć".
    static string? PolishProgrammers(Hotkey h) => h is { Key: Keys.C, Ctrl: true, Alt: true, Shift: false, Win: false } ? "ć" : null;

    [Fact]
    public void Listener_RegisterFails_ReturnsFalse()
    {
        var f = new Fake { Result = false };
        using var l = f.Make();
        Assert.False(l.Register(Parse("Ctrl+Alt+C")));
        l.Dispose();
        Assert.DoesNotContain(f.Calls, c => c.StartsWith("unreg"));
    }

    [Fact]
    public void Listener_Reregister_UnregistersOld()
    {
        var f = new Fake();
        var l = f.Make();
        Assert.True(l.Register(Parse("Ctrl+Alt+C")));
        Assert.True(l.Register(Parse("Ctrl+Alt+K")));
        l.Dispose();
        Assert.Equal(4, f.Calls.Count);
        Assert.StartsWith("reg ", f.Calls[0]);
        Assert.StartsWith("unreg", f.Calls[1]);
        Assert.StartsWith("reg ", f.Calls[2]);
        Assert.StartsWith("unreg", f.Calls[3]);
        // Register(A) used Ctrl|Alt|NoRepeat and 'C'; Register(B) used 'K'.
        Assert.EndsWith(":" + (int)Keys.C, f.Calls[0]);
        Assert.EndsWith(":" + (int)Keys.K, f.Calls[2]);
    }

    [Fact]
    public void Listener_WmHotkey_RaisesPressed()
    {
        var f = new Fake();
        using var l = f.Make();
        var pressed = 0;
        l.Pressed += () => pressed++;
        Assert.False(l.HandleMessage(0x0312, (IntPtr)HotkeyListener.HotkeyId)); // nothing registered yet
        l.Register(Parse("Ctrl+Alt+C"));
        Assert.True(l.HandleMessage(0x0312, (IntPtr)HotkeyListener.HotkeyId));
        Assert.Equal(1, pressed);
        Assert.False(l.HandleMessage(0x0312, (IntPtr)(HotkeyListener.HotkeyId + 1)));
        Assert.False(l.HandleMessage(0x0100, (IntPtr)HotkeyListener.HotkeyId));
        Assert.Equal(1, pressed);
    }

    static ProfileInfo Login(string name) =>
        new(name, false, true, name + "@example.com", [], @"C:\x\" + name, Providers.Login);

    [Theory, InlineData("Ctrl+Alt+C"), InlineData(null)]
    public void Menu_OpenAFolder_ShowsHotkey(string? hotkey)
    {
        var opened = 0;
        using var menu = new ContextMenuStrip();
        TrayMenu.BuildShort(menu, new TrayMenuState([Login("work")], [], new Dictionary<string, int>(), false, LauncherHotkey: hotkey),
            new TrayMenuActions { OpenLauncher = () => opened++ });
        var item = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "Open a &folder…");
        Assert.Equal(hotkey ?? "", item.ShortcutKeyDisplayString ?? "");
        item.PerformClick();
        Assert.Equal(1, opened);
    }

    [Fact]
    public void InUseNotice_Text() =>
        Assert.Equal("Ctrl+Alt+C is reserved by Windows or used by another app. Choose another under Settings › Folder launcher hotkey.",
            TrayText.HotkeyInUse("Ctrl+Alt+C"));

    [Fact]
    public void SetLauncherHotkey_Persists()
    {
        using var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => DateTime.Now);
        pm.Init();
        Assert.Null(pm.Config.LauncherHotkey);
        pm.SetLauncherHotkey("");
        Assert.Equal("", pm.Config.LauncherHotkey);
        pm.SetLauncherHotkey("Ctrl+Alt+K");
        Assert.Equal("Ctrl+Alt+K", pm.Config.LauncherHotkey);
        pm.SetLauncherHotkey(null);
        Assert.Null(pm.Config.LauncherHotkey);
        Assert.DoesNotContain("auncherHotkey", File.ReadAllText(home.Paths.ConfigFile));
    }

    [Theory]
    [InlineData("Ctrl+Alt+Enter", Keys.Return, "Ctrl+Alt+Enter")]
    [InlineData("Ctrl+Alt+Return", Keys.Return, "Ctrl+Alt+Enter")]
    [InlineData("Ctrl+Next", Keys.Next, "Ctrl+PageDown")]
    [InlineData("Ctrl+PageUp", Keys.Prior, "Ctrl+PageUp")]
    [InlineData("Ctrl+Alt+,", Keys.Oemcomma, "Ctrl+Alt+,")]
    [InlineData("Ctrl+Alt+Oemcomma", Keys.Oemcomma, "Ctrl+Alt+,")]
    [InlineData("Win+/", Keys.OemQuestion, "Win+/")]
    [InlineData("Ctrl+=", Keys.Oemplus, "Ctrl+=")]
    public void KeyNames_FriendlyAndBothFormsParse(string s, Keys key, string canonical)
    {
        Assert.True(Hotkey.TryParse(s, out var h));
        Assert.Equal(key, h.Key);
        Assert.Equal(canonical, h.ToString());
        Assert.True(Hotkey.TryParse(canonical, out var again));
        Assert.Equal(h, again);
    }

    [Theory]
    [InlineData(Keys.C, Keys.None, false, HotkeyDialog.KeyAction.Ignore)]
    [InlineData(Keys.ControlKey, Keys.Control, false, HotkeyDialog.KeyAction.Ignore)]
    [InlineData(Keys.ShiftKey, Keys.Shift, false, HotkeyDialog.KeyAction.Ignore)]
    [InlineData(Keys.Escape, Keys.None, false, HotkeyDialog.KeyAction.PassThrough)]
    [InlineData(Keys.Tab, Keys.None, false, HotkeyDialog.KeyAction.PassThrough)]
    [InlineData(Keys.Tab, Keys.Shift, false, HotkeyDialog.KeyAction.PassThrough)]
    [InlineData(Keys.Tab, Keys.Control, false, HotkeyDialog.KeyAction.PassThrough)]
    [InlineData(Keys.A, Keys.Shift, false, HotkeyDialog.KeyAction.Reject)]
    [InlineData(Keys.F4, Keys.Alt, false, HotkeyDialog.KeyAction.Reject)]
    [InlineData(Keys.C, Keys.Control | Keys.Alt, false, HotkeyDialog.KeyAction.Accept)]
    [InlineData(Keys.K, Keys.None, true, HotkeyDialog.KeyAction.Accept)]
    [InlineData(Keys.F12, Keys.Control | Keys.Shift, false, HotkeyDialog.KeyAction.Accept)]
    internal void Dialog_Classify(Keys key, Keys mods, bool win, HotkeyDialog.KeyAction expected)
    {
        var r = HotkeyDialog.Classify(key, mods, win, NoLayoutTypesIt);
        Assert.Equal(expected, r.Action);
        Assert.Equal(expected == HotkeyDialog.KeyAction.Reject, !string.IsNullOrEmpty(r.Hint));
        if (expected == HotkeyDialog.KeyAction.Accept) Assert.True(Hotkey.TryParse(r.Hotkey!.Value.ToString(), out _));
    }

    [Fact]
    public void Dialog_Classify_RejectsKeysThatDontRoundTrip() =>
        Assert.Equal(HotkeyDialog.KeyAction.Reject, HotkeyDialog.Classify((Keys)0xE8, Keys.Control, typedCharacter: NoLayoutTypesIt).Action);

    [Fact]
    public void Listener_WindowCreationFails_StaysOff()
    {
        using var l = new HotkeyListener(_ => throw new InvalidOperationException("no window"));
        Assert.False(l.Available);
        Assert.False(l.Register(Parse("Ctrl+Alt+C")));
    }

    // A fake desktop: Windows refuses the combinations in Taken.
    sealed class Desktop
    {
        public readonly HashSet<uint> Taken = [];
        public readonly List<string> Registered = [];
        public HotkeyListener Make() => new(
            (_, _, _, vk) => { if (Taken.Contains(vk)) return false; Registered.Add(((Keys)vk).ToString()); return true; },
            (_, _) => true);
    }

    [Fact]
    public async Task Controller_NewHotkeyRefused_KeepsOldAndSavesNothing()
    {
        var d = new Desktop();
        using var l = d.Make();
        var inUse = new List<string>(); var changed = new List<string?>(); var saved = new List<string?>();
        var c = new LauncherHotkeyController(l, inUse.Add, changed.Add, NoLayoutTypesIt);
        c.Apply(Parse("Ctrl+Alt+C"));
        d.Taken.Add((uint)Keys.K);
        c.Suspend();
        var ok = await c.ChangeAsync("Ctrl+Alt+K", s => { saved.Add(s); return Task.CompletedTask; });
        Assert.False(ok);
        Assert.Empty(saved);
        Assert.Empty(changed);
        Assert.Equal([TrayText.HotkeyInUse("Ctrl+Alt+K")], inUse);
        Assert.Equal("Ctrl+Alt+C", c.Registered!.Value.ToString());
        Assert.Equal("C", d.Registered[^1]); // the old one is back
    }

    [Fact]
    public async Task Controller_NewHotkeyAccepted_SavesAndAnnounces()
    {
        var d = new Desktop();
        using var l = d.Make();
        var inUse = new List<string>(); var changed = new List<string?>(); var saved = new List<string?>();
        var c = new LauncherHotkeyController(l, inUse.Add, changed.Add, NoLayoutTypesIt);
        c.Apply(Parse("Ctrl+Alt+C"));
        c.Suspend();
        Assert.True(await c.ChangeAsync("Ctrl+Alt+K", s => { saved.Add(s); return Task.CompletedTask; }));
        Assert.Equal(["Ctrl+Alt+K"], saved);
        Assert.Equal(["Ctrl+Alt+K"], changed);
        Assert.Empty(inUse);
        c.Suspend();
        Assert.True(await c.ChangeAsync(Hotkey.Default, s => { saved.Add(s); return Task.CompletedTask; }));
        Assert.Null(saved[^1]); // the default is stored as "not set"
        c.Suspend();
        Assert.True(await c.ChangeAsync("", s => { saved.Add(s); return Task.CompletedTask; }));
        Assert.Equal("", saved[^1]);
        Assert.Null(c.Registered);
        Assert.Null(changed[^1]);
    }

    [Fact]
    public async Task Controller_SaveFails_RestoresOld()
    {
        var d = new Desktop();
        using var l = d.Make();
        var c = new LauncherHotkeyController(l, _ => { }, _ => { }, NoLayoutTypesIt);
        c.Apply(Parse("Ctrl+Alt+C"));
        c.Suspend();
        await Assert.ThrowsAsync<IOException>(() => c.ChangeAsync("Ctrl+Alt+K", _ => throw new IOException()));
        Assert.Equal("C", d.Registered[^1]);
        Assert.Equal("Ctrl+Alt+C", c.Registered!.Value.ToString());
    }

    [Fact]
    public async Task Controller_Choose_Cancel_ReturnsFalse_KeepsTheOld_AndPassesTheOwner()
    {
        var d = new Desktop();
        using var l = d.Make();
        var saved = new List<string?>();
        var c = new LauncherHotkeyController(l, _ => { }, _ => { }, NoLayoutTypesIt);
        c.Apply(Parse("Ctrl+Alt+C"));
        (string? Current, IntPtr Owner)? asked = null;
        var changed = await c.ChooseAsync(Parse("Ctrl+Alt+C"), (IntPtr)0x1234, s => { saved.Add(s); return Task.CompletedTask; },
            (current, owner) => { asked = (current, owner); return null; });
        Assert.False(changed);
        Assert.Equal(("Ctrl+Alt+C", (IntPtr)0x1234), asked); // the dialog gets the current one and its owner
        Assert.Empty(saved);
        Assert.Equal("Ctrl+Alt+C", c.Registered!.Value.ToString());
        Assert.Equal("C", d.Registered[^1]); // resumed after the dialog
    }

    [Fact]
    public async Task Controller_Choose_NewOne_ReturnsTrue_SameOne_ReturnsFalse()
    {
        var d = new Desktop();
        using var l = d.Make();
        var saved = new List<string?>();
        var c = new LauncherHotkeyController(l, _ => { }, _ => { }, NoLayoutTypesIt);
        c.Apply(Parse("Ctrl+Alt+C"));
        Task Save(string? s) { saved.Add(s); return Task.CompletedTask; }

        Assert.True(await c.ChooseAsync(Parse("Ctrl+Alt+C"), IntPtr.Zero, Save, (_, _) => "Ctrl+Alt+K"));
        Assert.Equal(["Ctrl+Alt+K"], saved);
        Assert.Equal("Ctrl+Alt+K", c.Registered!.Value.ToString());

        // The same one again: applied (a failed registration would be retried), but nothing changed.
        Assert.False(await c.ChooseAsync(Parse("Ctrl+Alt+K"), IntPtr.Zero, Save, (_, _) => "Ctrl+Alt+K"));
        // Refused (in use): not a change either.
        d.Taken.Add((uint)Keys.J);
        Assert.False(await c.ChooseAsync(Parse("Ctrl+Alt+K"), IntPtr.Zero, Save, (_, _) => "Ctrl+Alt+J"));
        Assert.Equal("Ctrl+Alt+K", c.Registered!.Value.ToString());
        // Off is a change.
        Assert.True(await c.ChooseAsync(Parse("Ctrl+Alt+K"), IntPtr.Zero, Save, (_, _) => ""));
        Assert.Null(c.Registered);
    }

    [Fact]
    public void Controller_Startup_RefusedNotifiesOnce_SyncOnlyOnChange()
    {
        var d = new Desktop();
        d.Taken.Add((uint)Keys.C);
        using var l = d.Make();
        var inUse = new List<string>();
        var c = new LauncherHotkeyController(l, inUse.Add, _ => { }, NoLayoutTypesIt);
        c.Apply(Parse("Ctrl+Alt+C"));
        c.Sync(Parse("Ctrl+Alt+C")); // config re-read, unchanged: no second notice
        Assert.Single(inUse);
        c.Sync(Parse("Ctrl+Alt+K")); // hand-edited
        Assert.Equal("Ctrl+Alt+K", c.Registered!.Value.ToString());
        c.Sync(null);
        Assert.Null(c.Registered);
    }

    // ---------- final fixes ----------

    [Fact]
    public void Dialog_Classify_RefusesAltGrCharacter()
    {
        var r = HotkeyDialog.Classify(Keys.C, Keys.Control | Keys.Alt, typedCharacter: PolishProgrammers);
        Assert.Equal(HotkeyDialog.KeyAction.Reject, r.Action);
        Assert.Equal("Ctrl+Alt+C types \"ć\" on your keyboard; choose another.", r.Hint);
        // Another key on the same layout is fine.
        Assert.Equal(HotkeyDialog.KeyAction.Accept, HotkeyDialog.Classify(Keys.K, Keys.Control | Keys.Alt, typedCharacter: PolishProgrammers).Action);
    }

    [Fact]
    public void KeyboardLayouts_OnlyCtrlAltWithoutWin_CanType()
    {
        // Read-only on this PC's layouts; these combinations never type, whatever is installed.
        Assert.Null(KeyboardLayouts.TypedCharacter(Parse("Ctrl+C")));
        Assert.Null(KeyboardLayouts.TypedCharacter(Parse("Alt+C")));
        Assert.Null(KeyboardLayouts.TypedCharacter(Parse("Ctrl+Alt+Win+C")));
        Assert.Null(KeyboardLayouts.TypedCharacter(Parse("Ctrl+Alt+F12")));
    }

    [Fact]
    public void Controller_Startup_TypesCharacter_NotRegistered_NoticeOnce()
    {
        var d = new Desktop();
        using var l = d.Make();
        var notices = new List<string>();
        var c = new LauncherHotkeyController(l, notices.Add, _ => { }, PolishProgrammers);
        c.Apply(Parse("Ctrl+Alt+C"));
        Assert.Null(c.Registered);
        Assert.Empty(d.Registered); // never handed to Windows
        Assert.Equal(["Ctrl+Alt+C types \"ć\" on your keyboard. Choose another under Settings › Folder launcher hotkey."], notices);
        c.Sync(Parse("Ctrl+Alt+C")); // the menu opened again: retried quietly, still refused
        c.Sync(Parse("Ctrl+Alt+C"));
        Assert.Single(notices);
        Assert.Null(c.Registered);
        c.Sync(Parse("Ctrl+Alt+K")); // hand-edited to one that doesn't type
        Assert.Equal("Ctrl+Alt+K", c.Registered!.Value.ToString());
        Assert.Single(notices);
    }

    [Fact]
    public async Task Controller_Change_TypesCharacter_KeepsOldAndSavesNothing()
    {
        var d = new Desktop();
        using var l = d.Make();
        var notices = new List<string>(); var saved = new List<string?>();
        var c = new LauncherHotkeyController(l, notices.Add, _ => { }, PolishProgrammers);
        c.Apply(Parse("Ctrl+Alt+K"));
        c.Suspend();
        Assert.False(await c.ChangeAsync(Hotkey.Default, s => { saved.Add(s); return Task.CompletedTask; })); // the Default button
        Assert.Empty(saved);
        Assert.Equal([TrayText.HotkeyTypesCharacter("Ctrl+Alt+C", "ć")], notices);
        Assert.Equal("Ctrl+Alt+K", c.Registered!.Value.ToString());
        Assert.Equal("K", d.Registered[^1]); // the old one is back
    }

    [Fact]
    public void Controller_RefusedHotkey_RetriedSilentlyOnSync()
    {
        var d = new Desktop();
        d.Taken.Add((uint)Keys.C);
        using var l = d.Make();
        var notices = new List<string>();
        var c = new LauncherHotkeyController(l, notices.Add, _ => { }, NoLayoutTypesIt);
        c.Apply(Parse("Ctrl+Alt+C"));
        Assert.Null(c.Registered);
        c.Sync(Parse("Ctrl+Alt+C")); // still taken: no second notice
        Assert.Null(c.Registered);
        d.Taken.Clear(); // the other app let it go
        c.Sync(Parse("Ctrl+Alt+C"));
        Assert.Equal("Ctrl+Alt+C", c.Registered!.Value.ToString());
        Assert.Equal([TrayText.HotkeyInUse("Ctrl+Alt+C")], notices);
    }

    [Fact]
    public void Menu_ShowsTheRegisteredHotkey_NotJustTheConfiguredOne()
    {
        var d = new Desktop();
        d.Taken.Add((uint)Keys.C);
        using var l = d.Make();
        var c = new LauncherHotkeyController(l, _ => { }, _ => { }, NoLayoutTypesIt);
        c.Apply(Hotkey.FromConfig(null)); // the default, refused
        string Shown()
        {
            using var menu = new ContextMenuStrip();
            // What TrayContext.RebuildMenu passes.
            TrayMenu.BuildShort(menu, new TrayMenuState([Login("work")], [], new Dictionary<string, int>(), false,
                LauncherHotkey: c.Registered?.ToString()), new TrayMenuActions());
            return menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "Open a &folder…").ShortcutKeyDisplayString ?? "";
        }
        Assert.Equal("", Shown());
        d.Taken.Clear();
        c.Sync(Hotkey.FromConfig(null));
        Assert.Equal("Ctrl+Alt+C", Shown());
    }

    [Fact]
    public void Menu_OpenAFolder_AccessKeyIsUniqueInItsMenu()
    {
        using var menu = new ContextMenuStrip();
        TrayMenu.BuildShort(menu, new TrayMenuState([Login("work")], [], new Dictionary<string, int>(), false, RecentCount: 1,
            UpdateVersion: "9.9.9", UpdateChecksAvailable: true), new TrayMenuActions());
        var keys = menu.Items.OfType<ToolStripMenuItem>()
            .Select(i => System.Text.RegularExpressions.Regex.Match(i.Text ?? "", "&([^&])"))
            .Where(m => m.Success).Select(m => char.ToUpperInvariant(m.Groups[1].Value[0])).ToList();
        Assert.Single(keys, k => k == 'F');
    }

    [Fact]
    public void FromConfig_Unreadable_WarnsOnceNamingTheValue()
    {
        var warnings = new List<string>();
        var value = "Ctrl+Bogus" + Guid.NewGuid().ToString("N")[..6];
        Assert.Equal(Hotkey.Default, Hotkey.FromConfig(value, warnings.Add)!.Value.ToString());
        Assert.Equal(Hotkey.Default, Hotkey.FromConfig(value, warnings.Add)!.Value.ToString()); // every menu opening reads it
        Assert.Contains($"\"{value}\"", Assert.Single(warnings));
        Assert.Contains(Hotkey.Default, warnings[0]);
        Hotkey.FromConfig("Ctrl+Alt+K", warnings.Add);
        Hotkey.FromConfig(null, warnings.Add);
        Hotkey.FromConfig("", warnings.Add);
        Assert.Single(warnings); // readable values, missing and off never warn
    }
}
