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
        TrayMenu.Build(menu, new TrayMenuState([Login("work")], [], new Dictionary<string, int>(), false, LauncherHotkey: hotkey),
            new TrayMenuActions { OpenLauncher = () => opened++ });
        var item = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "Open a folder…");
        Assert.Equal(hotkey ?? "", item.ShortcutKeyDisplayString ?? "");
        item.PerformClick();
        Assert.Equal(1, opened);
    }

    [Fact]
    public void Menu_Settings_HasFolderLauncherHotkey()
    {
        var clicked = 0;
        using var menu = new ContextMenuStrip();
        TrayMenu.Build(menu, new TrayMenuState([Login("work")], [], new Dictionary<string, int>(), false),
            new TrayMenuActions { ChooseLauncherHotkey = () => clicked++ });
        var settings = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == TrayMenu.SettingsMenu);
        settings.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Folder launcher &hotkey…").PerformClick();
        Assert.Equal(1, clicked);
    }

    [Fact]
    public void InUseNotice_Text() =>
        Assert.Equal("Ctrl+Alt+C is already used by another app. Choose another under Settings › Folder launcher hotkey.",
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
}
