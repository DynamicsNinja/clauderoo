using System.Reflection;
using System.Windows;
using System.Windows.Input;
using Clauderoo.Tray;
using Application = System.Windows.Forms.Application;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Forms.MouseEventArgs;
using Point = System.Drawing.Point;
using Size = System.Drawing.Size;
using WpfButton = System.Windows.Controls.Button;
using WpfMenuItem = System.Windows.Controls.MenuItem;
using WpfSeparator = System.Windows.Controls.Separator;

namespace Clauderoo.Core.Tests;

/// <summary>Sample profiles and states for the flyout and the short menu.</summary>
internal static class FlyoutSamples
{
    public static ProfileInfo Login(string name, string? email = null, bool isDefault = false, bool home = false) =>
        new(name, home, isDefault, email ?? name.Replace("personal", "someone") + "@example.com", [], @"C:\x\" + name, Providers.Login);

    public static ProfileInfo Vertex(string name, string project, bool isDefault = false) =>
        new(name, false, isDefault, null, [], @"C:\x\" + name, Providers.Vertex, project);

    public static ProfileInfo Token(string name) => new(name, false, false, null, [], @"C:\x\" + name, Providers.Token);

    public static ProfileInfo ApiKey(string name) => new(name, false, false, null, [], @"C:\x\" + name, Providers.ApiKey);

    public static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 34, 0, TimeSpan.Zero);

    public static UsageReading Reading(string profile, double five, double seven) =>
        new(profile, Now, "Max", [new UsageWindow("5h", five, Now.AddHours(3)), new UsageWindow("7d", seven, Now.AddDays(1))]);

    /// <summary>personal (Claude login, 1 running, usage), work (Vertex, the default), ci (token), api (API key).</summary>
    public static TrayMenuState Four(IReadOnlyList<Problem>? problems = null, ClauderooConfig? cfg = null) =>
        new([Login("personal"), Vertex("work", "my-gcp-project", isDefault: true), Token("ci"), ApiKey("api")],
            problems ?? [], new Dictionary<string, int> { ["personal"] = 1 }, false,
            Usage: new Dictionary<string, UsageReading>
            {
                ["personal"] = Reading("personal", 42, 63),
                ["ci"] = Reading("ci", 8, 31), // stored under its name from before it became a token profile: not shown
            },
            Now: Now, LauncherHotkey: "Ctrl+Alt+C", Config: cfg);

    public static ClauderooConfig Config() => new()
    {
        Profiles = new()
        {
            ["personal"] = new ProfileEntry { Home = true },
            ["work"] = new ProfileEntry(),
        },
        Folders = new()
        {
            [@"C:\src\api"] = "work",
            [@"C:\src\web"] = "personal",
        },
    };
}

/// <summary>The flyout's model and window, the click wiring, and the anchor.</summary>
[Collection(WpfCollection.Name)]
public class TrayFlyoutTests
{
    // ---------- model ----------

    [Fact]
    public void Flyout_Tiles_MatchProfiles_DefaultFirstAndMarked()
    {
        var m = TrayFlyoutModel.From(FlyoutSamples.Four());
        Assert.Equal(["work", "personal", "ci", "api"], m.Tiles.Select(t => t.Name));
        Assert.Equal([true, false, false, false], m.Tiles.Select(t => t.IsDefault));
        Assert.All(m.Tiles, t => Assert.Equal(WtFragment.TabColor(t.Name), t.Colour));
        Assert.Equal([0, 1, 0, 0], m.Tiles.Select(t => t.Running));
        var resets = TrayText.UsageTime(FlyoutSamples.Now.AddHours(3), FlyoutSamples.Now);
        Assert.Equal(["Google Vertex AI · my-gcp-project", "1 running · resets " + resets, "Claude token", "API key"],
            m.Tiles.Select(t => t.Subline));
        Assert.False(m.ShowsSetupCard);
        Assert.Null(m.Banner);
        Assert.Equal("clauderoo · all good", m.Status);
        Assert.Equal(UsageLevel.Ok, m.StatusLevel);

        // No default set: config order.
        var none = TrayFlyoutModel.From(new TrayMenuState([FlyoutSamples.Login("a"), FlyoutSamples.Login("b")], [],
            new Dictionary<string, int>(), false));
        Assert.Equal(["a", "b"], none.Tiles.Select(t => t.Name));
        Assert.DoesNotContain(none.Tiles, t => t.IsDefault);
    }

    [Fact]
    public void Flyout_UsageBars_OnlyForProfilesWithReadings()
    {
        var s = FlyoutSamples.Four() with
        {
            Profiles = [.. FlyoutSamples.Four().Profiles, FlyoutSamples.Login("fresh"), FlyoutSamples.Login("out", email: "")],
            Usage = new Dictionary<string, UsageReading>
            {
                ["personal"] = FlyoutSamples.Reading("personal", 42, 63),
                ["ci"] = FlyoutSamples.Reading("ci", 8, 31),
                ["work"] = FlyoutSamples.Reading("work", 50, 50),
                ["out"] = FlyoutSamples.Reading("out", 10, 10),
            },
        };
        var tiles = TrayFlyoutModel.From(s).Tiles.ToDictionary(t => t.Name);
        Assert.Equal(42, tiles["personal"].FiveHour);
        Assert.Equal(63, tiles["personal"].SevenDay);
        foreach (var name in new[] { "work", "ci", "api", "fresh", "out" })
        {
            Assert.Null(tiles[name].FiveHour);
            Assert.Null(tiles[name].SevenDay);
        }
        // The old submenu's rows live on in the tile's details: the windows with reset times, or why there's none.
        Assert.Contains("5-hour: 42%", tiles["personal"].Details);
        Assert.Contains("Usage isn't tracked for Claude token.", tiles["ci"].Details);
        Assert.DoesNotContain("8%", tiles["ci"].Details);
        Assert.Contains("1 session running", tiles["personal"].Details);
    }

    [Theory]
    [InlineData((int)ConfigIssue.Missing)]
    [InlineData((int)ConfigIssue.Damaged)]
    [InlineData((int)ConfigIssue.Unreadable)]
    public void Flyout_ProblemState_ShowsBanner_WithFallbackActions(int issueValue)
    {
        var issue = (ConfigIssue)issueValue;
        var ran = new List<string>();
        var a = new TrayMenuActions
        {
            SetUp = () => ran.Add("setup"), Retry = () => ran.Add("retry"),
            CopyConfigDetails = () => ran.Add("copy"), ShowConfigFile = () => ran.Add("file"),
        };
        var (headline, detail) = TrayText.ConfigProblem(issue, "bad json");
        var s = new TrayMenuState([], [], new Dictionary<string, int>(), false, Fallback: new TrayFallback(issue, headline, detail));
        var m = TrayFlyoutModel.From(s, a);

        var banner = Assert.IsType<Banner>(m.Banner);
        Assert.Equal(headline, banner.Headline);
        Assert.Equal(detail, banner.Detail);
        Assert.Empty(m.Tiles);
        Assert.False(m.ShowsSetupCard);
        Assert.False(m.Ready);
        Assert.Equal("clauderoo", m.Status); // the banner says what's wrong
        Assert.Equal(UsageLevel.High, m.StatusLevel);

        // The same items, in the same order, as the fallback menu (its enabled items, Exit aside).
        List<string> menuItems = [];
        Sta.Run(() =>
        {
            using var menu = new ContextMenuStrip();
            TrayMenu.BuildFallback(menu, issue, headline, detail, a);
            menuItems = menu.Items.OfType<ToolStripMenuItem>().Where(i => i.Enabled && i.Text != "E&xit clauderoo")
                .Select(i => i.Text!).ToList();
        });
        Assert.Equal(menuItems, banner.Actions.Select(x => x.Text));
        Assert.Equal(issue switch
        {
            ConfigIssue.Missing => ["&Set up clauderoo", "&Retry"],
            ConfigIssue.Damaged => ["&Copy details", "Show the settings &file", "&Retry"],
            _ => new[] { "&Retry" },
        }, banner.Actions.Select(x => x.Text));
        foreach (var (_, run) in banner.Actions) run();
        Assert.Equal(issue switch
        {
            ConfigIssue.Missing => ["setup", "retry"],
            ConfigIssue.Damaged => ["copy", "file", "retry"],
            _ => new[] { "retry" },
        }, ran);
    }

    [Fact]
    public void Flyout_SyncProblems_ShowBanner_ThatOpensProblems()
    {
        var shown = 0;
        var problems = new[] { new Problem("work", "Its shared skills folder is a real folder", "raw", ProblemFix.ShareAgain) };
        var m = TrayFlyoutModel.From(FlyoutSamples.Four(problems), new TrayMenuActions { ShowProblems = () => shown++ });
        var banner = Assert.IsType<Banner>(m.Banner);
        Assert.Equal("1 problem needs attention", banner.Headline);
        Assert.Contains("work", banner.Detail);
        var (text, run) = Assert.Single(banner.Actions);
        Assert.Equal("&Show problems…", text);
        run();
        Assert.Equal(1, shown);
        Assert.Equal(4, m.Tiles.Count); // the tiles stay below the banner
        Assert.Equal("clauderoo · 1 problem", m.Status);
        Assert.Equal(UsageLevel.Warn, m.StatusLevel);

        var severe = TrayFlyoutModel.From(FlyoutSamples.Four([new Problem("work", "A file is blocking", "raw", null)]));
        Assert.Equal(UsageLevel.High, severe.StatusLevel);
    }

    [Fact]
    public void Flyout_RecentMessages_UpdateAndRefresh_StayReachable()
    {
        var m = TrayFlyoutModel.From(FlyoutSamples.Four() with { RecentCount = 2, UpdateVersion = "1.2.0" });
        Assert.True(m.ShowsRecentMessages);
        Assert.Equal("&Update to v1.2.0", m.UpdateText);
        Assert.True(m.CanRefreshUsage);
        Assert.Equal("Ctrl+Alt+C", m.LauncherHotkey);
        Assert.False(TrayFlyoutModel.From(FlyoutSamples.Four([new Problem("w", "t", "d", null)]) with { RecentCount = 2 }).ShowsRecentMessages);
        Assert.False(TrayFlyoutModel.From(new TrayMenuState([FlyoutSamples.ApiKey("api")], [], new Dictionary<string, int>(), false))
            .CanRefreshUsage);
    }

    [Fact]
    public void Flyout_NoProfiles_ShowsSetupCard() => Sta.RunWpf(() =>
    {
        var m = TrayFlyoutModel.From(new TrayMenuState([], [], new Dictionary<string, int>(), false));
        Assert.True(m.ShowsSetupCard);
        Assert.Equal("clauderoo", m.Status); // the setup card says it (A-13)
        Assert.Null(m.Banner);
        Assert.Empty(m.Tiles);

        var newProfile = 0;
        var w = Shown(TrayFlyoutModel.From(new TrayMenuState([], [], new Dictionary<string, int>(), false),
            new TrayMenuActions { NewProfile = () => newProfile++ }));
        try
        {
            Assert.Equal(Visibility.Visible, w.SetupCard.Visibility);
            Assert.Equal(Visibility.Collapsed, w.BannerCard.Visibility);
            Assert.Empty(w.TileList.Items);
            // Nothing to search or open yet: only the card's way on, which has the focus (A-13).
            Assert.Equal(Visibility.Collapsed, w.SearchBox.Visibility);
            Assert.Equal(Visibility.Collapsed, w.Footer.Visibility);
            Assert.Equal(Visibility.Visible, w.GearButton.Visibility);
            Assert.Same(w.SetupNewButton, w.FirstFocus);
            Assert.True(w.SetupNewButton.IsFocused);
            w.SetupNewButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.Equal(1, newProfile);
            Assert.False(w.IsVisible); // opening a window hides the flyout
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Flyout_Search_MatchesFolders()
    {
        var started = new List<string>();
        var a = new TrayMenuActions
        {
            Start = n => started.Add(n),
            StartFolder = (n, dir) => started.Add(n + " in " + dir),
        };
        var m = TrayFlyoutModel.From(FlyoutSamples.Four(cfg: FlyoutSamples.Config()), a);

        var api = m.Search("api");
        // The api profile first (its name matches), then the folder whose path matches.
        Assert.Equal([SearchHitKind.Profile, SearchHitKind.Folder], api.Select(h => h.Kind));
        Assert.Equal(@"C:\src\api", api[1].Dir);
        Assert.Equal("work", api[1].Profile);
        m.Run(api[1]);
        Assert.Equal([@"work in C:\src\api"], started);

        // A profile's name matches the profile and its folders (as the launcher's search does).
        var personal = m.Search("PERS");
        Assert.Equal("personal", personal[0].Title);
        Assert.Contains(personal, h => h.Dir == @"C:\src\web");
        Assert.Empty(m.Search("   "));
        Assert.Empty(m.Search("nothing-like-it"));
    }

    [Fact]
    public void Flyout_Search_EnterStartsTopMatch() => Sta.RunWpf(() =>
    {
        var started = new List<string>();
        var a = new TrayMenuActions { Start = n => started.Add(n), StartFolder = (n, d) => started.Add(n + " in " + d) };
        var m = TrayFlyoutModel.From(FlyoutSamples.Four(cfg: FlyoutSamples.Config()), a);
        Assert.Equal("work", m.TopMatch("wo")!.Title);
        Assert.Equal("work", m.TopMatch("")!.Title); // an empty box: the default

        var w = Shown(m);
        try
        {
            w.SearchBox.Text = "web";
            Sta.DoEvents();
            Assert.Equal(Visibility.Visible, w.HitScroller.Visibility);
            Assert.Equal(Visibility.Collapsed, w.TileScroller.Visibility);
            Assert.Single(w.HitList.Items);
            // The hit Enter starts carries the ↵ key cap; hits use the tiles' surface and padding (A-15).
            var hit = (TrayFlyout.HitView)w.HitList.Items[0];
            Assert.Equal(Visibility.Visible, hit.TopVisibility);
            Assert.Equal(Visibility.Visible, hit.GlyphVisibility); // a folder: the folder glyph in the avatar's slot
            Assert.Equal(Visibility.Hidden, hit.AvatarVisibility);
            var hitButton = FindAll<WpfButton>(w.HitList).Single();
            Assert.Equal(new Thickness(10, 8, 10, 8), hitButton.Padding);
            Press(w.SearchBox, Key.Enter);
            Assert.Equal([@"personal in C:\src\web"], started);
            Assert.False(w.IsVisible);
            Assert.Equal("", w.SearchBox.Text); // cleared for the next open

            w.ShowAt(new System.Drawing.Rectangle(0, 0, 1, 1), new System.Drawing.Rectangle(0, 0, 1920, 1040));
            Sta.DoEvents();
            Assert.Equal(Visibility.Visible, w.TileScroller.Visibility);
            Press(w.SearchBox, Key.Enter);
            Assert.Equal("work", started[^1]);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Flyout_Search_OnlyTheTopHitHasTheEnterKeyCap_AndProfileHitsShowTheirAvatar()
    {
        var m = TrayFlyoutModel.From(FlyoutSamples.Four(cfg: FlyoutSamples.Config()));
        var hits = m.Search("api").Select((h, i) => new TrayFlyout.HitView(h, i == 0)).ToList();
        Assert.True(hits.Count >= 2);
        Assert.Equal([Visibility.Visible, .. Enumerable.Repeat(Visibility.Collapsed, hits.Count - 1)], hits.Select(h => h.TopVisibility));
        Assert.Equal(Visibility.Visible, hits[0].AvatarVisibility); // the api profile
        Assert.Equal(Visibility.Collapsed, hits[0].GlyphVisibility);
    }

    [Fact]
    public void Flyout_LongProfileName_Trims_AndKeepsTheDefaultPill() => Sta.RunWpf(() =>
    {
        // A-10: the name trims with an ellipsis; the Default pill stays in view.
        var name = "client-experiments-2026-and-a-much-longer-name";
        var w = Shown(TrayFlyoutModel.From(new TrayMenuState([FlyoutSamples.Login(name, isDefault: true)], [],
            new Dictionary<string, int>(), false)));
        try
        {
            w.UpdateLayout();
            var tile = FindAll<System.Windows.Controls.TextBlock>(w.TileList).First(t => t.Name == "TileName");
            var pill = FindAll<System.Windows.Controls.Border>(w.TileList)
                .First(b => b.Child is System.Windows.Controls.TextBlock { Text: "Default" });
            Assert.True(pill.IsVisible && pill.ActualWidth > 0);
            Assert.True(tile.ActualWidth < tile.DesiredSize.Width + 0.5 && tile.ActualWidth > 0);
            var tileRight = pill.TranslatePoint(new System.Windows.Point(pill.ActualWidth, 0), w.TileList).X;
            Assert.True(tileRight <= w.TileList.ActualWidth, "the pill isn't pushed off the tile");
            var typeface = new System.Windows.Media.Typeface(tile.FontFamily, tile.FontStyle, tile.FontWeight, tile.FontStretch);
            var full = new System.Windows.Media.FormattedText(name, System.Globalization.CultureInfo.CurrentCulture,
                System.Windows.FlowDirection.LeftToRight, typeface, tile.FontSize, System.Windows.Media.Brushes.Black, 1.0).Width;
            Assert.True(tile.ActualWidth < full, "the name trims");
        }
        finally { w.Close(); }
    });

    [Theory, InlineData("Ctrl+Alt+C"), InlineData("Ctrl+Shift+Alt+F12")]
    public void Flyout_Footer_NeverClipsManage_BothThemes(string hotkey) => Sta.RunWpf(() =>
    {
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            var w = Shown(TrayFlyoutModel.From(FlyoutSamples.Four() with { LauncherHotkey = hotkey }));
            try
            {
                w.UpdateLayout();
                var manage = w.Footer.Children.OfType<WpfButton>().Last();
                var right = manage.TranslatePoint(new System.Windows.Point(manage.ActualWidth, 0), w.Footer).X;
                Assert.True(right <= w.Footer.ActualWidth + 0.5, $"Manage ends at {right} of {w.Footer.ActualWidth} ({theme}, {hotkey})");
                manage.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.True(manage.ActualWidth >= manage.DesiredSize.Width - 0.5, $"Manage is whole ({theme}, {hotkey})");
                Assert.Equal($"Open a folder ({hotkey})", w.FoldersButton.ToolTip);
                // The default hotkey's key cap fits in both themes; a long one goes, and stays in the tooltip.
                Assert.Equal(hotkey == "Ctrl+Alt+C" ? Visibility.Visible : Visibility.Collapsed, w.HotkeyChip.Visibility);
            }
            finally { w.Close(); }
        }
        ThemeService.Apply(AppTheme.Light);
    });

    [Fact]
    public void Flyout_Banner_IsTintedInTheStatesColour() => Sta.RunWpf(() =>
    {
        ThemeService.Apply(AppTheme.Light);
        var w = Shown(TrayFlyoutModel.From(FlyoutSamples.Four([new Problem("work", "t", "d", ProblemFix.Resync)])));
        try
        {
            var warn = (System.Windows.Media.Brush)System.Windows.Application.Current.FindResource("Warn");
            var bad = (System.Windows.Media.Brush)System.Windows.Application.Current.FindResource("Bad");
            var level = w.Model!.StatusLevel == UsageLevel.High ? bad : warn;
            Assert.Same(level, w.BannerBar.Background);
            Assert.Same(level, w.BannerTint.Background);
            Assert.Same(level, w.BannerIcon.Foreground);
            // The wrapping buttons' trailing 6 px row gap is cancelled, so the card's 12 px bottom padding holds.
            Assert.Equal(-6, w.BannerActions.Margin.Bottom);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Flyout_Esc_And_Deactivate_Close() => Sta.RunWpf(() =>
    {
        var w = Shown(TrayFlyoutModel.From(FlyoutSamples.Four()));
        try
        {
            Assert.True(w.IsVisible);
            Press(w.SearchBox, Key.Escape);
            Assert.False(w.IsVisible);
            Assert.True(w.JustHidden); // the click on the icon that closed it doesn't reopen it

            w.ShowAt(new System.Drawing.Rectangle(0, 0, 1, 1), new System.Drawing.Rectangle(0, 0, 1920, 1040));
            Sta.DoEvents();
            Assert.True(w.IsVisible);
            Assert.False(w.JustHidden);
            typeof(Window).GetMethod("OnDeactivated", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(w, [EventArgs.Empty]);
            Assert.False(w.IsVisible);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Flyout_Window_ShowsTilesBannerAndFooter() => Sta.RunWpf(() =>
    {
        ThemeService.Apply(AppTheme.Light);
        var started = new List<string>();
        var problems = new[] { new Problem("work", "t", "d", ProblemFix.Resync) };
        var w = Shown(TrayFlyoutModel.From(FlyoutSamples.Four(problems) with { UpdateVersion = "1.2.0" },
            new TrayMenuActions { Start = n => started.Add(n) }));
        try
        {
            Assert.Equal(4, w.TileList.Items.Count);
            Assert.Equal(Visibility.Visible, w.BannerCard.Visibility);
            Assert.Equal(Visibility.Visible, w.UpdateButton.Visibility);
            Assert.Equal("Ctrl+Alt+C", w.HotkeyText.Text);
            Assert.Equal("clauderoo · 1 problem", w.StatusText.Text);
            var banner = Assert.Single(w.BannerActions.Children.OfType<WpfButton>());
            Assert.Equal("_Show problems…", ((System.Windows.Controls.AccessText)banner.Content).Text);
            Assert.Equal("Show problems…", System.Windows.Automation.AutomationProperties.GetName(banner));

            // The default's tile: its start button names it, and starts it.
            var go = FindAll<WpfButton>(w.TileList).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Start work");
            go.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.Equal(["work"], started);
            Assert.False(w.IsVisible);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Flyout_Gear_OpensSettings_AndHides() => Sta.RunWpf(() =>
    {
        var w = Shown(TrayFlyoutModel.From(FlyoutSamples.Four()));
        try
        {
            System.Drawing.Point? at = null;
            w.OpenSettings = p => at = p;
            w.GearButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.NotNull(at);
            Assert.False(w.IsVisible);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void TileMenu_Items() => Sta.RunWpf(() =>
    {
        var ran = new List<string>();
        var a = new TrayMenuActions
        {
            Start = n => ran.Add("start " + n), StartIsolated = n => ran.Add("isolated " + n),
            StartInFolder = n => ran.Add("folder " + n), OpenInCode = n => ran.Add("code " + n),
            SetDefault = n => ran.Add("default " + n), ProfileSettings = n => ran.Add("settings " + n),
        };
        var m = TrayFlyoutModel.From(FlyoutSamples.Four(), a);
        var personal = m.Tiles.Single(t => t.Name == "personal");
        var items = m.TileMenu(personal);
        Assert.Equal(["&Start session", "Start &isolated session", "Start in &folder…", "Open in &VS Code…", "Set as &default", "",
            "Profile &settings…"], items.Select(i => i.Text));
        Assert.True(items[5].IsSeparator);
        foreach (var i in items.Where(i => !i.IsSeparator)) i.Run!();
        Assert.Equal(["start personal", "isolated personal", "folder personal", "code personal", "default personal",
            "settings personal"], ran);
        Assert.True(items[4].KeepsOpen); // Set as default: the tile moves when it's saved
        Assert.DoesNotContain(items.Where(i => i != items[4]), i => i.KeepsOpen);

        // On the default: "Already the default", disabled.
        var work = m.TileMenu(m.Tiles[0]);
        Assert.Equal("Already the default", work[4].Text);
        Assert.False(work[4].Enabled);

        // The WPF menu: access keys as _, the separator, the disabled item.
        var w = new TrayFlyout();
        try
        {
            var menu = w.BuildTileMenu(m, m.Tiles[0]);
            Assert.Equal(["_Start session", "Start _isolated session", "Start in _folder…", "Open in _VS Code…", "Already the default",
                null, "Profile _settings…"], menu.Items.Cast<object>().Select(o => (o as WpfMenuItem)?.Header as string));
            Assert.IsType<WpfSeparator>(menu.Items[5]);
            Assert.False(((WpfMenuItem)menu.Items[4]).IsEnabled);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Flyout_AccessKeys_FromMenuText() =>
        Assert.Equal(["_Retry", "Show the settings _file", "Tom & Jerry", "snake__case"],
            new[] { "&Retry", "Show the settings &file", "Tom && Jerry", "snake_case" }.Select(TrayFlyout.ToWpf));

    // ---------- the tray icon ----------

    [Fact]
    public void LeftClick_OpensFlyoutImmediately_NoTimer() => Sta.RunWpf(() =>
    {
        WithTray(context =>
        {
            // No click timer waiting out the double-click time any more.
            Assert.DoesNotContain(typeof(TrayContext).GetFields(BindingFlags.Instance | BindingFlags.NonPublic),
                f => f.FieldType == typeof(System.Windows.Forms.Timer) && f.Name.Contains("click", StringComparison.OrdinalIgnoreCase));

            TimeSpan? shown = null;
            TrayContext.FlyoutShown = t => shown = t;
            try
            {
                RaiseIconClick(context, "OnMouseClick", MouseButtons.Left);
                // Synchronously, before any timer or message runs.
                Assert.NotNull(shown);
                var flyout = Flyout(context);
                Assert.True(flyout.IsVisible);
                Assert.Equal("clauderoo", flyout.StatusText.Text);

                // A right click isn't the flyout's: the NotifyIcon shows the short menu.
                flyout.HideFlyout();
                shown = null;
                Thread.Sleep(450); // past JustHidden
                RaiseIconClick(context, "OnMouseClick", MouseButtons.Right);
                Assert.Null(shown);
                Assert.False(flyout.IsVisible);
            }
            finally { TrayContext.FlyoutShown = null; }
        });
    });

    [Fact]
    public void DoubleClick_NoLongerStartsDefault() => Sta.RunWpf(() =>
    {
        WithTray(context =>
        {
            var started = new List<string>();
            TrayContext.StartSessionForTests = (name, _, _) => started.Add(name);
            try
            {
                // A double-click: the first click opens the flyout, the second's mouse-down takes its activation
                // (it hides), then Windows sends the double-click in place of a second click.
                RaiseIconClick(context, "OnMouseClick", MouseButtons.Left);
                var flyout = Flyout(context);
                Assert.True(flyout.IsVisible);
                flyout.HideFlyout();
                Assert.True(flyout.JustHidden);
                RaiseIconClick(context, "OnMouseDoubleClick", MouseButtons.Left);
                Sta.DoEvents();
                Assert.True(flyout.IsVisible); // ends shown, not flashed and closed
                Assert.Empty(started);         // and the default (personal) didn't start
                Assert.Null(typeof(TrayContext).GetMethod("StartDefault", BindingFlags.Instance | BindingFlags.NonPublic));
                Assert.NotNull(Icon(context).ContextMenuStrip); // the right click's short menu
            }
            finally { TrayContext.StartSessionForTests = null; }
        }, withProfile: true);
    });

    [Fact]
    public void OpenFlyout_ShowsNewRunningCountAndUsage() => Sta.RunWpf(() =>
    {
        WithTray(context =>
        {
            RaiseIconClick(context, "OnMouseClick", MouseButtons.Left);
            Sta.DoEvents();
            var flyout = Flyout(context);
            Assert.Equal(0, flyout.Model!.Tiles.Single().Running);
            Assert.Null(flyout.Model.Tiles.Single().FiveHour);

            // A session starts while the flyout is open: the 15 s count finds it.
            new SessionTracker(HomeOf(context)).Record("personal", System.Diagnostics.Process.GetCurrentProcess());
            var count = (Task)typeof(TrayContext).GetMethod("RefreshRunningInBackground", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(context, null)!;
            Pump(() => count.IsCompleted);
            Assert.Equal(1, flyout.Model!.Tiles.Single().Running);

            // New readings arrive (the poller's Updated, raised on a worker thread).
            var poller = typeof(TrayContext).GetField("_poller", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(context)!;
            var updated = (Action<IReadOnlyDictionary<string, UsageResult>>)poller.GetType()
                .GetField("Updated", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(poller)!;
            // Fresh readings (an old one adds "As of" to the details), the same reset times each poll.
            var resets = DateTimeOffset.Now.AddHours(3);
            UsageResult Fresh(double five, double seven) => new UsageResult.Ok(new UsageReading("personal", DateTimeOffset.Now, "Max",
                [new UsageWindow("5h", five, resets), new UsageWindow("7d", seven, resets.AddDays(1))]));
            var results = new Dictionary<string, UsageResult> { ["personal"] = Fresh(42, 63) };
            Task.Run(() => updated(results)).Wait();
            Pump(() => flyout.Model!.Tiles.Single().FiveHour != null);
            Assert.Equal(42, flyout.Model!.Tiles.Single().FiveHour);

            // A later poll with the same numbers: nothing it shows changed, so no rebind (focus stays put).
            var bound = flyout.Model;
            Thread.Sleep(20);
            results = new Dictionary<string, UsageResult> { ["personal"] = Fresh(42, 63) };
            Task.Run(() => updated(results)).Wait();
            Pump(() => false, 300);
            Assert.Same(bound, flyout.Model);

            // Not while a tile's ⋯ menu is open: the menu would lose its tile.
            var before = flyout.Model;
            typeof(TrayFlyout).GetProperty(nameof(TrayFlyout.IsTileMenuOpen))!.SetValue(flyout, true);
            results = new Dictionary<string, UsageResult> { ["personal"] = Fresh(50, 63) };
            Task.Run(() => updated(results)).Wait();
            Pump(() => false, 300);
            Assert.Same(before, flyout.Model);

            // Closing the menu catches up once.
            flyout.OnTileMenuClosed();
            Assert.NotSame(before, flyout.Model);
            Assert.Equal(50, flyout.Model!.Tiles.Single().FiveHour);
            var caughtUp = flyout.Model;
            flyout.OnTileMenuClosed(); // nothing changed since: no second rebind
            Assert.Same(caughtUp, flyout.Model);
        }, withProfile: true);
    });

    [Fact]
    public void LauncherState_Save_KeepsAnotherWritersLastUsed()
    {
        using var home = new TempHome();
        Directory.CreateDirectory(home.Paths.Root);
        var x = @"C:\src\x";
        var y = @"C:\src\y";
        var t0 = FlyoutSamples.Now;
        var older = new LauncherState();
        older.MarkUsed(y, t0.AddDays(-1));
        older.Save(home.Paths);

        var a = LauncherState.Load(home.Paths); // the tray flyout
        var b = LauncherState.Load(home.Paths); // the launcher window, loaded before A's launch
        a.MarkUsed(x, t0);
        a.Save(home.Paths);
        b.Previous = "new";
        b.MarkUsed(y, t0.AddHours(-1)); // later than what's on disk
        b.Save(home.Paths);

        var on = LauncherState.Load(home.Paths);
        Assert.Equal(t0, on.LastUsed[LauncherModel.Key(x)]);               // A's launch survives B's save
        Assert.Equal(t0.AddHours(-1), on.LastUsed[LauncherModel.Key(y)]);  // the later time wins
        Assert.Equal("new", on.Previous);                                  // the last writer's choice

        // An older time never replaces a newer one on disk.
        var stale = new LauncherState();
        stale.MarkUsed(x, t0.AddDays(-3));
        stale.Save(home.Paths);
        Assert.Equal(t0, LauncherState.Load(home.Paths).LastUsed[LauncherModel.Key(x)]);
    }

    [Fact]
    public void Flyout_FolderFromSearch_UsesTheLauncherPath_AndReportsAFailure() => Sta.RunWpf(() =>
    {
        WithTray(context =>
        {
            var dir = Path.Combine(HomeOf(context).Root, "proj");
            Directory.CreateDirectory(dir);
            var cli = new List<string>();
            var balloons = new List<string>();
            var cliBefore = TrayContext.FolderCli;
            TrayContext.FolderCli = args => { cli.Add(string.Join(" ", args)); return (0, ""); };
            TrayContext.BalloonForTests = balloons.Add;
            try
            {
                RaiseIconClick(context, "OnMouseClick", MouseButtons.Left);
                var flyout = Flyout(context);
                flyout.Model!.Actions.StartFolder("personal", dir);
                Pump(() => cli.Count > 0);
                Assert.Equal($"run personal {dir} --tab --previous last", cli.Single());
                Pump(() => LauncherState.Load(HomeOf(context)).LastUsed.Count > 0);

                // A folder that's gone: no CLI, a balloon.
                Directory.Delete(dir);
                flyout.Model.Actions.StartFolder("personal", dir);
                Pump(() => balloons.Count > 0);
                Assert.Equal(LauncherWindow.MissingText, balloons.Single());
                Assert.Single(cli);
            }
            finally
            {
                TrayContext.FolderCli = cliBefore;
                TrayContext.BalloonForTests = null;
            }
        }, withProfile: true);
    });

    [Fact]
    public async Task FolderStart_RunsTheLaunchersCli_WithSavedPrevious_AndMarksUsed()
    {
        using var home = new TempHome();
        Directory.CreateDirectory(home.Paths.Root);
        new LauncherState { Previous = "ask" }.Save(home.Paths);
        var dir = @"C:\src\api";
        IReadOnlyList<string>? ran = null;
        var now = FlyoutSamples.Now;
        var error = await FolderStart.RunAsync("work", dir, new FolderChecks(_ => true), home.Paths,
            args => { ran = args; return (0, ""); }, () => now);
        Assert.Null(error);
        Assert.Equal(["run", "work", dir, "--tab", "--previous", "ask"], ran);
        var state = LauncherState.Load(home.Paths);
        Assert.Equal(now, state.LastUsed[LauncherModel.Key(dir)]);
        Assert.Equal("ask", state.Previous); // kept
    }

    [Fact]
    public async Task FolderStart_MissingFolder_NoCli_SaysSo()
    {
        using var home = new TempHome();
        var ran = false;
        var error = await FolderStart.RunAsync("work", @"C:\gone", new FolderChecks(_ => false), home.Paths,
            _ => { ran = true; return (0, ""); }, () => FlyoutSamples.Now);
        Assert.Equal(LauncherWindow.MissingText, error);
        Assert.False(ran);
        Assert.Empty(LauncherState.Load(home.Paths).LastUsed);
    }

    [Fact]
    public async Task FolderStart_CliFails_ReturnsItsError_NotMarked()
    {
        using var home = new TempHome();
        var error = await FolderStart.RunAsync("work", @"C:\src\api", new FolderChecks(_ => true), home.Paths,
            _ => (1, "  Unknown profile 'work'.  "), () => FlyoutSamples.Now);
        Assert.Equal("Unknown profile 'work'.", error);
        Assert.Empty(LauncherState.Load(home.Paths).LastUsed);
        Assert.Equal("Claude couldn't be started.", await FolderStart.RunAsync("work", @"C:\src\api", new FolderChecks(_ => true),
            home.Paths, _ => (1, ""), () => FlyoutSamples.Now));
    }

    [Fact]
    public async Task Flyout_Search_ListsOnlyFoldersThatExist()
    {
        var checks = new FolderChecks(d => !d.EndsWith("api", StringComparison.Ordinal));
        await checks.Prime([@"C:\src\api", @"C:\src\web"]);
        Assert.False(checks.Exists(@"C:\src\api"));
        Assert.True(checks.Exists(@"C:\src\web"));
        Assert.True(checks.Exists(@"C:\not\checked")); // unknown counts as present, as in the launcher
        var m = TrayFlyoutModel.From(FlyoutSamples.Four(cfg: FlyoutSamples.Config()), dirExists: checks.Exists);
        Assert.DoesNotContain(m.Search("src"), h => h.Dir == @"C:\src\api");
        Assert.Contains(m.Search("src"), h => h.Dir == @"C:\src\web");

        // A check that doesn't answer in time counts as present.
        var slow = new FolderChecks(_ => { Thread.Sleep(2000); return false; }, TimeSpan.FromMilliseconds(50));
        Assert.True(await slow.CheckAsync(@"\\dead\share"));
    }

    [Fact]
    public void Flyout_TabOrder_FollowsWhatIsDrawn() => Sta.RunWpf(() =>
    {
        var w = Shown(TrayFlyoutModel.From(FlyoutSamples.Four() with { RecentCount = 1, Profiles = [.. FlyoutSamples.Four().Profiles.Take(2)] }));
        try
        {
            WpfWindowTestUtil.ActivateUntilActive(w);
            w.SearchBox.Focus();
            var names = new List<string>();
            var start = (DependencyObject)System.Windows.Input.FocusManager.GetFocusedElement(w)!;
            var current = start;
            for (var i = 0; i < 30; i++)
            {
                ((UIElement)current).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                var next = (DependencyObject)System.Windows.Input.FocusManager.GetFocusedElement(w)!;
                if (next == current || IsWithin(next, w.SearchBox)) break;
                current = next;
                names.Add(System.Windows.Automation.AutomationProperties.GetName(next) is { Length: > 0 } n ? n
                    : next is FrameworkElement { Name.Length: > 0 } fe ? fe.Name : next.GetType().Name);
            }
            Assert.Equal(["More for work", "Start work", "More for personal", "Start personal",
                "Open a folder", "Continue a conversation", "Manage profiles",
                "RecentButton", "Refresh usage", "Settings"], names);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void ClauderooWindow_StartsWpf_BeforeItsBaseConstructors() => Sta.RunWpf(() =>
    {
        // WPF is already started in the test host, so the order is checked through a seam: when StartedToken runs,
        // the window isn't in Application.Windows yet (Window's constructor adds it there).
        var app = System.Windows.Application.Current;
        var before = app.Windows.Count;
        int? seen = null;
        WpfHost.StartedTokenRan = () => seen ??= app.Windows.Count;
        TrayFlyout? w = null;
        try
        {
            w = new TrayFlyout();
            Assert.Equal(before, seen);
            Assert.Equal(before + 1, app.Windows.Count);
            Assert.Contains(w, app.Windows.Cast<Window>());
            Assert.NotNull(w.Template); // FluentWindow's, found in the app's resources
            Assert.True(w.ApplyTemplate() || w.Template != null);
        }
        finally
        {
            WpfHost.StartedTokenRan = null;
            w?.Close();
        }
    });

    [Fact]
    public void Flyout_NoDefault_EnterInAnEmptyBox_StartsNothing() => Sta.RunWpf(() =>
    {
        var started = new List<string>();
        var m = TrayFlyoutModel.From(new TrayMenuState([FlyoutSamples.Login("a"), FlyoutSamples.Login("b")], [],
            new Dictionary<string, int>(), false), new TrayMenuActions { Start = started.Add });
        Assert.Null(m.TopMatch(""));
        var w = Shown(m);
        try
        {
            Press(w.SearchBox, Key.Enter);
            Assert.Empty(started);
            Assert.True(w.IsVisible);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Flyout_Prebuild_LaysOutOffScreen_AndStaysHidden() => Sta.RunWpf(() =>
    {
        WithTray(context =>
        {
            context.PrebuildFlyout();
            var flyout = Flyout(context);
            Assert.True(flyout.IsVisible); // off screen, until its first render is done
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            Assert.False(flyout.IsVisible);
            Assert.True(flyout.ActualWidth > 0); // laid out
            Assert.NotEqual(IntPtr.Zero, new System.Windows.Interop.WindowInteropHelper(flyout).Handle);
            Assert.True(WpfHost.HasKeyboardInterop(flyout));
        });
    });

    // ---------- anchor ----------

    [Theory]
    // taskbar at the bottom: above the icon, centred on it
    [InlineData(0, 0, 1920, 1032, 1700, 1040, (int)TaskbarEdge.Bottom, 1532, 520)]
    // bottom, icon in the corner: kept inside
    [InlineData(0, 0, 1920, 1032, 1890, 1040, (int)TaskbarEdge.Bottom, 1548, 520)]
    // taskbar on top
    [InlineData(0, 48, 1920, 1032, 1700, 12, (int)TaskbarEdge.Top, 1532, 60)]
    // taskbar on the left: right of it, centred on the icon, kept inside
    [InlineData(48, 0, 1872, 1080, 12, 900, (int)TaskbarEdge.Left, 60, 568)]
    // taskbar on the right
    [InlineData(0, 0, 1872, 1080, 1884, 500, (int)TaskbarEdge.Right, 1500, 262)]
    // a second monitor at negative X, taskbar at the bottom
    [InlineData(-1920, 0, 1920, 1040, -400, 1045, (int)TaskbarEdge.Bottom, -568, 528)]
    // a monitor above and left of the main one
    [InlineData(-1280, -1024, 1280, 984, -40, -36, (int)TaskbarEdge.Bottom, -1280 + 1280 - 360 - 12, -1024 + 984 - 500 - 12)]
    // the icon inside the work area (an overflow area): the nearest edge
    [InlineData(0, 0, 1920, 1032, 1800, 980, (int)TaskbarEdge.Bottom, 1548, 520)]
    public void TrayAnchor_PlacesFlyoutInsideWorkArea_ForEachEdge(int wx, int wy, int ww, int wh, int ix, int iy,
        int edgeValue, int x, int y)
    {
        var edge = (TaskbarEdge)edgeValue;
        var work = new Rectangle(wx, wy, ww, wh);
        var icon = new Rectangle(ix, iy, 24, 24);
        var size = new Size(360, 500);
        Assert.Equal(edge, TrayAnchor.EdgeOf(icon, work));
        var at = TrayAnchor.Place(icon, work, size);
        Assert.Equal(new Point(x, y), at);
        var placed = new Rectangle(at, size);
        Assert.True(work.Contains(placed), $"{placed} is outside {work}");
        // Next to the icon: TrayAnchor.Gap from the taskbar's side of the work area.
        switch (edge)
        {
            case TaskbarEdge.Bottom: Assert.Equal(work.Bottom - TrayAnchor.Gap, placed.Bottom); break;
            case TaskbarEdge.Top: Assert.Equal(work.Top + TrayAnchor.Gap, placed.Top); break;
            case TaskbarEdge.Left: Assert.Equal(work.Left + TrayAnchor.Gap, placed.Left); break;
            case TaskbarEdge.Right: Assert.Equal(work.Right - TrayAnchor.Gap, placed.Right); break;
        }
    }

    [Fact]
    public void TrayAnchor_TooBigForTheWorkArea_StaysOnIt()
    {
        var work = new Rectangle(0, 0, 800, 400);
        var at = TrayAnchor.Place(new Rectangle(700, 410, 24, 24), work, new Size(360, 600));
        Assert.Equal(0, at.Y); // its top stays on screen
        Assert.InRange(at.X, 0, 800 - 360);
    }

    [Fact]
    public void TrayAnchor_FindsTheIconIdentity() => Sta.Run(() =>
    {
        // WinForms keeps the icon's window and id private; Shell_NotifyIconGetRect needs them.
        using var icon = new NotifyIcon { Icon = SystemIcons.Application };
        icon.Visible = true; // the icon is registered (and its window made) when it is shown
        var id = TrayAnchor.Identity(icon);
        Assert.NotNull(id);
        Assert.NotEqual(IntPtr.Zero, id!.Value.Hwnd);
        var rect = TrayAnchor.IconRect(icon); // null when Windows keeps it in a closed overflow area
        Assert.True(rect == null || rect.Value.Width > 0);
        icon.Visible = false;
    });

    // ---------- tooltip ----------

    [Fact]
    public void Tooltip_DoesNotMentionDoubleClick()
    {
        foreach (var p in new[] { FlyoutSamples.Login("personal", isDefault: true), FlyoutSamples.Vertex("work", "acme-prod"), FlyoutSamples.ApiKey("api") })
        foreach (var problems in new[] { 0, 2 })
        {
            var t = TrayText.Tooltip(p, problems, 1);
            Assert.DoesNotContain("double", t, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("click", t, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith("clauderoo — default: " + p.Name + "\n", t);
        }
        Assert.Equal("clauderoo — default: work\nGoogle Vertex AI · acme-prod\n⚠ 2 problems · ● 1 session running",
            TrayText.Tooltip(FlyoutSamples.Vertex("work", "acme-prod"), 2, 1));
    }

    // ---------- helpers ----------

    /// <summary>A flyout bound to <paramref name="m"/>, shown off screen without activation.</summary>
    private static TrayFlyout Shown(TrayFlyoutModel m)
    {
        TrayFlyout.OffScreenForTests = true;
        var w = new TrayFlyout();
        w.Bind(m);
        w.ShowAt(new System.Drawing.Rectangle(0, 0, 1, 1), new System.Drawing.Rectangle(0, 0, 1920, 1040));
        Sta.DoEvents();
        return w;
    }

    private static void Press(UIElement target, Key key)
    {
        var source = PresentationSource.FromVisual(target)!;
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Sta.DoEvents();
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in FindAll<T>(child)) yield return d;
        }
    }

    // ---------- T17: the tray's entry points open the one main window ----------

    [Fact]
    public void Tray_ManageProfiles_ProfileSettings_Settings_Conversations_ShareTheOneMainWindow() => Sta.RunWpf(() =>
    {
        WithTray(context =>
        {
            // The services were made once, at start, and set in one place (the shell's pages use the same ones).
            var services = Assert.IsType<ShellServices>(UiWindows.ServicesForTest);
            Assert.Same(services, ShellPages.Services);
            Assert.Same(services, Private(context, "_services"));
            Assert.Same(Private(context, "_gate"), services.Gate);
            Assert.Same(Private(context, "_usage"), services.Usage);
            var actions = (TrayMenuActions)typeof(TrayContext).GetMethod("MenuActions", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(context, null)!;
            try
            {
                actions.ShowProfiles(); // Manage profiles…
                Sta.DoEvents();
                var w = Assert.IsType<MainWindow>(UiWindows.Main);
                Assert.Equal("personal", w.Model.SelectedProfile);

                Assert.True(w.Model.SelectTab("folders"));
                actions.ProfileSettings("personal"); // a tile's ⋯ Profile settings…: its Account tab
                Sta.DoEvents();
                Assert.Same(w, UiWindows.Main);
                Assert.Equal(("personal", "account"), (w.Model.SelectedProfile, w.Model.TabKey));

                actions.OpenSettings();
                Sta.DoEvents();
                Assert.Same(w, UiWindows.Main);
                Assert.Equal("settings", w.Model.PageKey);

                actions.ContinueConversation();
                Sta.DoEvents();
                Assert.Same(w, UiWindows.Main);
                Assert.Equal("conversations", w.Model.PageKey);
            }
            finally
            {
                UiWindows.Main?.Close();
                UiWindows.Main = null;
            }
        }, withProfile: true);
    });

    [Fact]
    public void Tray_HandEditedTheme_RaisesConfigChanged_ForTheOpenPages() => Sta.RunWpf(() =>
    {
        WithTray(context =>
        {
            var services = (ShellServices)Private(context, "_services");
            var raised = 0;
            services.ConfigChanged += () => raised++;
            var sync = typeof(TrayContext).GetMethod("SyncOnOpen", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var cfg = ConfigStore.Load(HomeOf(context))!;
            var before = ThemeService.Setting;
            try
            {
                cfg.Theme = before == AppTheme.Dark ? "light" : "dark"; // as a hand edit of config.json
                sync.Invoke(context, [cfg]);
                Assert.Equal(1, raised);
                sync.Invoke(context, [cfg]); // nothing changed since
                Assert.Equal(1, raised);
            }
            finally { ThemeService.Apply(before); }
        }, withProfile: true);
    });

    [Fact]
    public void RestartSelf_LeaveQuestionCancelled_StartsNothing_Discard_StartsTheNewTrayAndExits() => Sta.RunWpf(() =>
    {
        WithTray(context =>
        {
            var started = new List<string>();
            TrayContext.StartRestartForTests = started.Add;
            var exited = 0;
            context.ThreadExit += (_, _) => exited++;
            var services = new ShellServices(UiWindows.Services.Pm) { TryRunning = _ => [] };
            var page = new FakePage("account");
            var w = new MainWindow(services, new FakePrompts(), tab: _ => page);
            var answer = LeaveAnswer.Cancel;
            var asked = 0;
            w.AskLeave = _ => { asked++; return answer; };
            var closed = false;
            w.Closed += (_, _) => closed = true;
            UiWindows.Main = w;
            try
            {
                MainShellTests.Show(w);
                w.Open("personal");
                Sta.DoEvents();
                page.IsDirty = true;

                // Cancel: the old tray keeps running, so no new one may start (it would wait for the lock forever).
                Assert.False(context.RestartSelf()); // the update window then says the new version runs next time
                Sta.DoEvents();
                Assert.Equal(1, asked);
                Assert.Empty(started);
                Assert.Equal(0, exited);
                Assert.True(w.IsVisible);

                // Discard: the window closes first, then the new tray starts and this one exits.
                answer = LeaveAnswer.Discard;
                Assert.True(context.RestartSelf());
                Assert.Equal(2, asked);
                Assert.False(w.IsVisible);
                Assert.EndsWith("clauderoow.exe", Assert.Single(started));
                Assert.Equal(1, exited);
            }
            finally
            {
                TrayContext.StartRestartForTests = null;
                answer = LeaveAnswer.Discard;
                if (!closed) w.Close();
                UiWindows.Main = null;
            }
        }, withProfile: true);
    });

    private static object Private(TrayContext c, string field) =>
        typeof(TrayContext).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c)!;

    /// <summary>A tray on a throwaway home (as the start-time measurement runs it), its flyout off screen.</summary>
    private static void WithTray(Action<TrayContext> body, bool withProfile = false)
    {
        using var home = new TempHome();
        Directory.CreateDirectory(home.Paths.Root);
        if (withProfile) // signed in, so its usage shows
            File.WriteAllText(home.Paths.DefaultHomeJson, "{\"oauthAccount\":{\"emailAddress\":\"someone@example.com\"}}");
        File.WriteAllText(home.Paths.ConfigFile, withProfile
            ? System.Text.Json.JsonSerializer.Serialize(new
            {
                schemaVersion = 1, terminal = "wt", launcherHotkey = "", homeDir = home.Paths.DefaultHomeDir,
                homeJson = home.Paths.DefaultHomeJson, defaultProfile = "personal",
                profiles = new { personal = new { home = true } }, folders = new { },
            })
            : System.Text.Json.JsonSerializer.Serialize(new
            {
                schemaVersion = 1, terminal = "wt", launcherHotkey = "", homeDir = home.Paths.DefaultHomeDir,
                homeJson = home.Paths.DefaultHomeJson, profiles = new { }, folders = new { },
            }));
        var delay = TrayContext.WpfWarmUpDelayMs;
        TrayContext.WpfWarmUpDelayMs = 0;
        TrayFlyout.OffScreenForTests = true;
        var context = new TrayContext(openProfiles: false, isolatedHome: home.Paths);
        try { body(context); }
        finally
        {
            context.Dispose();
            TrayContext.WpfWarmUpDelayMs = delay;
        }
    }

    private static ClauderooPaths HomeOf(TrayContext c) =>
        (ClauderooPaths)typeof(TrayContext).GetField("_paths", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c)!;

    /// <summary>Runs the WPF thread's queue until <paramref name="done"/>, or the time is up.</summary>
    private static void Pump(Func<bool> done, int ms = 5000)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done() && clock.ElapsedMilliseconds < ms)
        {
            Sta.DoEvents();
            Thread.Sleep(10);
        }
    }

    private static bool IsWithin(DependencyObject d, DependencyObject ancestor)
    {
        for (var x = d; x != null; x = System.Windows.Media.VisualTreeHelper.GetParent(x))
            if (x == ancestor) return true;
        return false;
    }

    private static NotifyIcon Icon(TrayContext c) =>
        (NotifyIcon)typeof(TrayContext).GetField("_icon", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c)!;

    private static TrayFlyout Flyout(TrayContext c) =>
        (TrayFlyout)typeof(TrayContext).GetField("_flyout", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(c)!;

    private static void RaiseIconClick(TrayContext c, string method, MouseButtons button) =>
        typeof(NotifyIcon).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic, [typeof(MouseEventArgs)])!
            .Invoke(Icon(c), [new MouseEventArgs(button, 1, 0, 0, 0)]);
}

/// <summary>The short right-click menu and the gear's Settings menu: real WinForms menus.</summary>
[Collection(WinFormsCollection.Name)]
public class TrayShortMenuTests
{
    static TrayMenuState State(string? hotkey = "Ctrl+Alt+C", IReadOnlyList<Problem>? problems = null, string? update = null) =>
        new([FlyoutSamples.Login("personal"), FlyoutSamples.Vertex("work", "my-gcp-project", isDefault: true)],
            problems ?? [], new Dictionary<string, int>(), false, LauncherHotkey: hotkey, UpdateVersion: update,
            UpdateChecksAvailable: true);

    [Fact]
    public void ShortMenu_ItemsInOrder() => Sta.Run(() =>
    {
        var ran = new List<string>();
        var a = new TrayMenuActions
        {
            Start = n => ran.Add("start " + n), StartIsolated = n => ran.Add("isolated " + n), OpenLauncher = () => ran.Add("folder"),
            ContinueConversation = () => ran.Add("conversation"), ShowProfiles = () => ran.Add("manage"),
            NewProfile = () => ran.Add("new"), RefreshUsage = () => ran.Add("refresh"), OpenSettings = () => ran.Add("settings"),
            Exit = () => ran.Add("exit"),
        };
        using var menu = new ContextMenuStrip();
        TrayMenu.BuildShort(menu, State(), a);
        Assert.Equal(["&Start work", "Start &isolated session", "Open a &folder…", "Continue a &conversation…", "-",
                "&Manage profiles…", "&New profile…", "Refresh &usage", "-", "Se&ttings…", "E&xit clauderoo"],
            menu.Items.Cast<ToolStripItem>().Select(i => i is ToolStripSeparator ? "-" : i.Text));
        Assert.Equal("Ctrl+Alt+C", ((ToolStripMenuItem)menu.Items[2]).ShortcutKeyDisplayString);
        Assert.True(menu.Items[0].Font.Bold);
        foreach (var item in menu.Items.OfType<ToolStripMenuItem>()) item.PerformClick();
        Assert.Equal(["start work", "isolated work", "folder", "conversation", "manage", "new", "refresh", "settings", "exit"], ran);
        Assert.Equal(TrayMenu.SettingsItem, menu.Items[^2].Text); // just above Exit
        // No submenus and no profile list: the profiles are the flyout's, the settings the main window's Settings page.
        Assert.DoesNotContain(menu.Items.OfType<ToolStripMenuItem>(), i => i.HasDropDownItems);
    });

    [Fact]
    public void ShortMenu_FollowsTheTheme_BothThemes() => Sta.RunWpf(() =>
    {
        // A-16: the menu in the theme's tokens, not the WinForms professional colours; dark in the dark theme.
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            System.Drawing.Color Token(string key)
            {
                var c = ((System.Windows.Media.SolidColorBrush)System.Windows.Application.Current.FindResource(key)).Color;
                return System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);
            }
            using var menu = new ContextMenuStrip();
            TrayMenu.BuildShort(menu, State(), new TrayMenuActions());
            Assert.Equal(Token("Bg"), menu.BackColor);
            Assert.Equal(Token("Tx"), menu.ForeColor);
            Assert.IsNotType<ToolStripProfessionalRenderer>(menu.Renderer, exactMatch: true);
            var palette = MenuPalette.Current();
            Assert.Equal((Token("Bg"), Token("Sel"), Token("Bd2"), Token("Sub")), (palette.Bg, palette.Sel, palette.Border, palette.Sub));
            // The glyphs are drawn in the text colour (MenuText would be black on the dark menu).
            var glyph = (System.Drawing.Bitmap)menu.Items[0].Image!;
            var ink = Enumerable.Range(0, glyph.Width).SelectMany(x => Enumerable.Range(0, glyph.Height).Select(y => glyph.GetPixel(x, y)))
                .Where(p => p.A == 255).ToList();
            Assert.NotEmpty(ink);
            Assert.Contains(ink, p => p.ToArgb() == Token("Tx").ToArgb());
        }
        ThemeService.Apply(AppTheme.Light);
    });

    [Fact]
    public void ShortMenu_HighContrast_TheHoveredItemIsHighlightTextOnHighlight() => Sta.RunWpf(() =>
    {
        // On the Sel pill the text is SelItemTx: in high contrast, the highlight text on the highlight (not WindowText).
        var saved = ThemeService.HighContrast;
        ThemeService.HighContrast = () => true;
        try
        {
            ThemeService.Apply(AppTheme.Light);
            using var menu = new ContextMenuStrip();
            TrayMenu.BuildShort(menu, State(), new TrayMenuActions());
            var p = MenuPalette.Current();
            Assert.Equal(System.Drawing.SystemColors.Highlight.ToArgb(), p.Sel.ToArgb());
            Assert.Equal(System.Drawing.SystemColors.HighlightText.ToArgb(), p.SelText.ToArgb());
            Assert.Equal(p.SelText, TrayMenu.TextColorFor(p, enabled: true, selected: true, AccessibleRole.MenuItem));
            Assert.Equal(p.Text, TrayMenu.TextColorFor(p, enabled: true, selected: false, AccessibleRole.MenuItem));
            Assert.Equal(p.Sub, TrayMenu.TextColorFor(p, enabled: false, selected: false, AccessibleRole.StaticText));
            Assert.Equal(p.Mute, TrayMenu.TextColorFor(p, enabled: false, selected: true, AccessibleRole.MenuItem));
        }
        finally
        {
            ThemeService.HighContrast = saved;
            ThemeService.Apply(AppTheme.Light);
        }
    });

    [Fact]
    public void FallbackMenu_DetailIsStaticText_SoItIsDrawnInSub() => Sta.Run(() =>
    {
        using var menu = new ContextMenuStrip();
        TrayMenu.BuildFallback(menu, ConfigIssue.Damaged, "Settings damaged", "Line 3 is broken.", new TrayMenuActions());
        var detail = menu.Items.Cast<ToolStripItem>().Single(i => i.Text == "Line 3 is broken.");
        Assert.Equal(AccessibleRole.StaticText, detail.AccessibleRole);
        Assert.False(detail.Enabled);
    });

    [Theory, InlineData("Ctrl+Alt+C"), InlineData(null)]
    public void ShortMenu_OpenAFolder_ShowsHotkey(string? hotkey) => Sta.Run(() =>
    {
        using var menu = new ContextMenuStrip();
        TrayMenu.BuildShort(menu, State(hotkey), new TrayMenuActions());
        var item = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "Open a &folder…");
        Assert.Equal(hotkey ?? "", item.ShortcutKeyDisplayString ?? "");
    });

    [Fact]
    public void ShortMenu_ProblemsAndUpdate_ComeFirst() => Sta.Run(() =>
    {
        var shown = 0;
        var updated = 0;
        using var menu = new ContextMenuStrip();
        TrayMenu.BuildShort(menu, State(problems: [new Problem("work", "t", "d", null)], update: "1.2.0"),
            new TrayMenuActions { ShowProblems = () => shown++, UpdateNow = () => updated++ });
        var items = menu.Items.Cast<ToolStripItem>().ToList();
        Assert.Equal("1 &problem…", items[0].Text);
        Assert.Equal("1 problem, show them", items[0].AccessibleName);
        Assert.Equal("&Update to v1.2.0", items[1].Text);
        Assert.IsType<ToolStripSeparator>(items[2]);
        Assert.Equal("&Start work", items[3].Text);
        items[0].PerformClick();
        items[1].PerformClick();
        Assert.Equal((1, 1), (shown, updated));
    });

    [Fact]
    public void ShortMenu_NoDefault_NoStartItems_NoTrackedProfile_NoRefresh() => Sta.Run(() =>
    {
        using var menu = new ContextMenuStrip();
        TrayMenu.BuildShort(menu, new TrayMenuState([FlyoutSamples.ApiKey("api")], [], new Dictionary<string, int>(), false),
            new TrayMenuActions());
        var texts = menu.Items.OfType<ToolStripMenuItem>().Select(i => i.Text).ToList();
        Assert.Equal("Open a &folder…", texts[0]);
        Assert.DoesNotContain(texts, t => t!.StartsWith("Refresh"));
    });

    // Ported from TrayMenuKeepOpenTests: a real, shown menu; setting items leave it open, other items close it.

    static ContextMenuStrip ShownShort()
    {
        var menu = new ContextMenuStrip();
        TrayMenu.BuildShort(menu, State(), new TrayMenuActions());
        menu.Show(new Point(10, 10));
        Application.DoEvents();
        Assert.True(menu.Visible);
        return menu;
    }

    [Fact]
    public void ShortMenu_RefreshUsage_LeavesTheMenuOpen() => Sta.Run(() =>
    {
        using var menu = ShownShort();
        var refresh = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "Refresh &usage");
        refresh.PerformClick();
        Application.DoEvents();
        Assert.True(menu.Visible);
        Assert.Equal("Refreshing usage…", refresh.Text);
        Assert.False(refresh.Enabled);
        menu.Close();
    });

    [Fact]
    public void ShortMenu_WindowItem_ClosesTheMenu() => Sta.Run(() =>
    {
        using var menu = ShownShort();
        menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "&Manage profiles…").PerformClick();
        Application.DoEvents();
        Assert.False(menu.Visible);
    });

    [Fact]
    public void ShortMenu_Settings_ClosesTheMenu_AndOpensTheSettingsPage() => Sta.Run(() =>
    {
        var opened = 0;
        using var menu = new ContextMenuStrip();
        TrayMenu.BuildShort(menu, State(), new TrayMenuActions { OpenSettings = () => opened++ });
        menu.Show(new Point(10, 10));
        Application.DoEvents();
        menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == TrayMenu.SettingsItem).PerformClick();
        Application.DoEvents();
        Assert.False(menu.Visible);
        Assert.Equal(1, opened);
    });
}
