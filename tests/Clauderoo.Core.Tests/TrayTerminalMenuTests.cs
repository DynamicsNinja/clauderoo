using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

public class TrayTerminalMenuTests
{
    static ProfileInfo Login(string name, bool isDefault = false) =>
        new(name, false, isDefault, name + "@example.com", [], @"C:\x\" + name, Providers.Login);

    // The old full menu is gone: its profile submenus are the flyout's tiles, its Settings submenu the main window's
    // Settings page (SettingsPageTests). What remains here is ported to the flyout and the short menu.

    [Fact]
    public void TileMenu_HasOpenInVsCode()
    {
        string? opened = null;
        var m = TrayFlyoutModel.From(new TrayMenuState([Login("work", isDefault: true)], [], new Dictionary<string, int>(), false),
            new TrayMenuActions { OpenInCode = n => opened = n });
        var code = Assert.Single(m.TileMenu(m.Tiles.Single(t => t.Name == "work")), i => i.Text == "Open in &VS Code…");
        code.Run!();
        Assert.Equal("work", opened);
    }

    [Fact]
    public void RefreshUsage_StaysOpen_AndSaysItIsRefreshing()
    {
        var refreshed = 0;
        using var menu = new ContextMenuStrip();
        TrayMenu.BuildShort(menu, new TrayMenuState([Login("work", isDefault: true)], [], new Dictionary<string, int>(), false),
            new TrayMenuActions { RefreshUsage = () => refreshed++ });
        var refresh = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "Refresh &usage");
        refresh.PerformClick();
        Assert.Equal(1, refreshed);
        Assert.Equal("Refreshing usage…", refresh.Text);
        Assert.False(refresh.Enabled);
    }

    [Fact]
    public void ShortMenu_StartsWithTheUpdate_ThenStartDefault()
    {
        string? started = null;
        using var menu = new ContextMenuStrip();
        TrayMenu.BuildShort(menu, new TrayMenuState([Login("personal", isDefault: true), Login("work")], [], new Dictionary<string, int>(), false,
            UpdateVersion: "9.9.9", UpdateChecksAvailable: true), new TrayMenuActions { Start = n => started = n });
        var texts = menu.Items.Cast<ToolStripItem>().Select(i => i is ToolStripSeparator ? "---" : i.Text).ToList();
        // The "all good" status is the flyout's (TrayFlyoutTests: "clauderoo · all good"); the short menu starts with the update.
        Assert.Equal("&Update to v9.9.9", texts[0]);
        Assert.Equal("---", texts[1]);
        Assert.Equal("&Start personal", texts[2]);
        Assert.Equal("E&xit clauderoo", texts[^1]);
        Assert.DoesNotContain(texts, t => t == "&Advanced");
        menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "&Start personal").PerformClick();
        Assert.Equal("personal", started);
    }

    [Fact]
    public void About_ShowsTheVersion_AndWhereItComesFrom()
    {
        Assert.StartsWith("clauderoo 1.2.3\n", TrayText.About("1.2.3", "me/clauderoo"));
        Assert.EndsWith("https://github.com/me/clauderoo", TrayText.About("1.2.3", "me/clauderoo"));
        Assert.Contains("wasn't made from a GitHub release", TrayText.About("0.0.0-dev", null));
    }

    [Fact]
    public void UsageColours_OneRule_ForMenuAndWindow()
    {
        Assert.Equal(UsageLevel.Ok, TrayText.UsageLevelOf(69));
        Assert.Equal(UsageLevel.Warn, TrayText.UsageLevelOf(78));
        Assert.Equal(UsageLevel.High, TrayText.UsageLevelOf(90));
        // The menu's parts use the same function: 78 % is amber there too.
        var r = new UsageReading("p", DateTimeOffset.Now, null, [new UsageWindow("5h", 78, null)]);
        Assert.Contains(("5h 78%", UsageLevel.Warn), TrayText.UsageSuffixParts(r, TrayText.WarnThreshold(null)));
        Assert.StartsWith("Refresh &usage (as of ", TrayText.RefreshUsage(DateTimeOffset.Now));
    }
}