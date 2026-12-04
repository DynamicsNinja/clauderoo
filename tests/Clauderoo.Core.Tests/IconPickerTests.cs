using System.Drawing;
using System.Windows.Input;
using Clauderoo.Tray;
using SymbolRegular = Wpf.Ui.Controls.SymbolRegular;

namespace Clauderoo.Core.Tests;

// The icon pass's More icons…: the Fluent icon catalogue and its search, the picker window's keyboard flow, the chosen
// icon in the Desktop shortcut dialog, its key, and the .ico drawn from it.
[Collection(WpfCollection.Name)]
public class IconPickerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "clauderoo-ip-" + Guid.NewGuid().ToString("N"));

    public IconPickerTests() => Directory.CreateDirectory(Path.Combine(_root, "app"));

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    // ---------- the catalogue and search ----------

    [Fact]
    public void Catalogue_HasEveryIconOnce_PreferringThe24Design()
    {
        var all = FluentIcons.All;
        Assert.True(all.Count > 2000, $"{all.Count} icons");
        Assert.Equal(all.Count, all.Select(i => i.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(all, i => i.Name is "Empty" || char.IsDigit(i.Name[^1]) && i.Name.EndsWith("24"));
        Assert.True(FluentIcons.TryGet("FolderOpen", out var open));
        Assert.Equal(SymbolRegular.FolderOpen24, open.Symbol);
        Assert.Equal(["folder", "open"], open.Words);
        Assert.Equal("Folder open", open.Spoken);
        // A name with no 24 design keeps one of its own (WindowConsole is 20 only); digits of its own stay in the name.
        Assert.True(FluentIcons.TryGet("WindowConsole", out var console));
        Assert.Equal(SymbolRegular.WindowConsole20, console.Symbol);
        Assert.True(FluentIcons.TryGet("Keyboard123", out _));
        Assert.Equal("FolderOpen", FluentIcons.Of(SymbolRegular.FolderOpen16)!.Name);
    }

    [Theory]
    [InlineData("folderopen")]
    [InlineData("folder open")]
    [InlineData("open")]
    [InlineData("FolderOpen24")]
    [InlineData("Folder Open 20")]
    [InlineData("  FOLDER-open ")]
    public void Search_FindsFolderOpen_ByItsWords_IgnoringTheSize(string query)
    {
        var hits = FluentIcons.Search(query);
        Assert.Contains(hits, i => i.Name == "FolderOpen");
        Assert.All(hits, i => Assert.Equal(1, hits.Count(h => h.Name == i.Name))); // each icon once
    }

    [Fact]
    public void Search_RanksTheExactName_First_AndMatchesWordStartsOnly()
    {
        Assert.Equal("FolderOpen", FluentIcons.Search("folder open")[0].Name);
        Assert.Equal("Folder", FluentIcons.Search("folder")[0].Name);
        Assert.DoesNotContain(FluentIcons.Search("pen"), i => i.Name == "FolderOpen"); // inside a word: no
        Assert.Contains(FluentIcons.Search("pen"), i => i.Words.Any(w => w.StartsWith("pen")));
        Assert.Empty(FluentIcons.Search("zzqx"));
        Assert.Same(FluentIcons.All, FluentIcons.Search("  "));
    }

    // ---------- the stored key ----------

    [Fact]
    public void Key_RoundTrips_ThroughTheChoiceAndTheCachedFile()
    {
        Assert.True(FluentIcons.TryGet("FolderOpen", out var icon));
        var key = FluentIcons.Key(icon);
        Assert.Equal("fluent:FolderOpen", key);
        Assert.True(FluentIcons.TryParseKey(key, out var back));
        Assert.Same(icon, back);
        Assert.True(ShortcutIcons.IsPicture(key));

        Assert.Equal("fluent-FolderOpen-ocean.ico", ShortcutIcons.FileName(key, "ocean"));
        Assert.True(ShortcutIcons.TryParseFileName("fluent-FolderOpen-ocean.ico", out var picture, out var colour));
        Assert.Equal((key, "ocean"), (picture, colour));

        // The quick picks keep their names and files, as before.
        Assert.Equal("rocket-ocean.ico", ShortcutIcons.FileName("rocket", "ocean"));
        Assert.True(ShortcutIcons.TryParseFileName("rocket-ocean.ico", out picture, out colour));
        Assert.Equal(("rocket", "ocean"), (picture, colour));

        // Anything else is not a picture: no crash, just no.
        foreach (var bad in new[] { "fluent:", "fluent:NoSuchIcon", "fluent", "FolderOpen", "rocket:x" })
        {
            Assert.False(ShortcutIcons.IsPicture(bad), bad);
            Assert.False(FluentIcons.TryParseKey(bad, out _), bad);
        }
        Assert.False(ShortcutIcons.TryParseFileName("fluent-NoSuchIcon-ocean.ico", out _, out _));
        Assert.False(ShortcutIcons.TryParseFileName("rocket-nocolour.ico", out _, out _));
        Assert.False(ShortcutIcons.TryParseFileName("notes.txt", out _, out _));
    }

    [Fact]
    public void DecorativeSymbol_DrawsSymbolsAboveUFFFF_Whole() => Sta.RunWpf(() =>
    {
        // WPF-UI casts the code point to char, which garbles U+F07AC (FolderOpen28) and every other symbol past U+FFFF.
        foreach (var (symbol, filled) in new[] { (SymbolRegular.FolderOpen28, false), (SymbolRegular.FolderOpen24, false), (SymbolRegular.Star24, true) })
        {
            var g = new DecorativeSymbol { Symbol = symbol, Filled = filled };
            var host = new System.Windows.Controls.StackPanel();
            host.Children.Add(g);
            host.Measure(new System.Windows.Size(100, 100));
            var drawn = DialogChromeTests.Find<System.Windows.Controls.TextBlock>(g).Single().Text;
            Assert.Equal(DecorativeSymbol.GlyphOf(symbol, filled), drawn);
            Assert.Equal(filled ? (int)Wpf.Ui.Extensions.SymbolExtensions.Swap(symbol) : (int)symbol, char.ConvertToUtf32(drawn, 0));
        }
    });

    [Fact]
    public void Guard_NoPlainSymbolIcon_InTheSource()
    {
        // Every icon is a DecorativeSymbol: a plain SymbolIcon is read out by Narrator and garbles symbols past U+FFFF.
        var src = Path.Combine(RepoRoot(), "src");
        var forbidden = new System.Text.RegularExpressions.Regex(
            @"<ui:SymbolIcon\b|\{ui:SymbolIcon\b|new\s+SymbolIcon\s*[({]|new\s+Wpf\.Ui\.Controls\.SymbolIcon\s*[({]");
        var hits = Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs") || f.EndsWith(".xaml"))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                        && Path.GetFileName(f) != "DecorativeSymbol.cs")
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (f, i, line)))
            .Where(x => forbidden.IsMatch(x.line))
            .Select(x => $"{Path.GetFileName(x.f)}:{x.i + 1}: {x.line.Trim()}")
            .ToList();
        Assert.Empty(hits);
        // The scan finds what it is meant to.
        Assert.Matches(forbidden, "Icon=\"{ui:SymbolIcon Search24}\"");
        Assert.Matches(forbidden, "<ui:SymbolIcon Symbol=\"Add24\" />");
        Assert.Matches(forbidden, "var s = new SymbolIcon { Symbol = x };");
        Assert.Matches(forbidden, "new Wpf.Ui.Controls.SymbolIcon()");
    }

    private static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "clauderoo.slnx"))) return d.FullName;
        throw new InvalidOperationException("clauderoo.slnx not found above the test folder.");
    }

    [Fact]
    public void TrayMenuGlyphs_DrawWithTheBundledFluentFont()
    {
        // The WinForms menu draws the windows' icon set: WPF-UI's Fluent font, loaded into GDI+, at each size's design.
        Assert.True(Glyphs.UsesFluentFont);
        foreach (var glyph in Enum.GetValues<Glyph>())
            foreach (var px in new[] { 16, 20, 24 })
            {
                var cp = Glyphs.FluentCodePoint(glyph, px);
                Assert.True(Enum.IsDefined(typeof(SymbolRegular), cp), $"{glyph} at {px}");
                Assert.Matches("(16|20|24)$", ((SymbolRegular)cp).ToString()); // the size's design where there is one
                using var b = Glyphs.Render(glyph, px, 96, Color.Black);
                var ink = 0;
                for (var y = 0; y < b.Height; y++)
                    for (var x = 0; x < b.Width; x++)
                        if (b.GetPixel(x, y).A > 100) ink++;
                Assert.True(ink >= px, $"{glyph} at {px} px is blank");
            }
    }

    [Fact]
    public void Shortcut_AnIconThatCantBeDrawn_SaysSo_AndKeepsTheChoice() => Sta.RunWpf(() =>
    {
        var dlg = Shortcut();
        dlg.PictureForTest = "code";
        Assert.True(FluentIcons.TryGet("Rocket", out var rocket));
        dlg.PickIcon = _ => rocket;
        dlg.DrawTile = _ => throw new NotSupportedException("no imaging here");
        dlg.MoreIconsForTest();
        Assert.Equal("code", dlg.PictureForTest);
        Assert.Null(dlg.FluentTileForTest);
        Assert.Contains("Couldn't draw Rocket", dlg.ErrorForTest);
        Assert.Contains("no imaging here", dlg.ErrorForTest);
    });

    // ---------- the .ico ----------

    [Fact]
    public void FluentIco_HasEverySize_ColouredTile_WithAWhiteGlyphOnTheFrontSquare() => Sta.RunWpf(() =>
    {
        var paths = new ClauderooPaths(_root);
        var file = ShortcutIcons.EnsureIcon(paths, "fluent:FolderOpen", "ocean");
        Assert.Equal(Path.Combine(paths.IconsDir, "fluent-FolderOpen-ocean.ico"), file);
        var frames = IcoFile.Read(File.ReadAllBytes(file));
        Assert.Equal(ShortcutIcons.Sizes, frames.Select(f => f.Width));
        var ocean = ShortcutIcons.Colors.Single(c => c.Id == "ocean").Color;
        foreach (var f in frames)
        {
            using var ms = new MemoryStream(f.Data);
            using var bmp = new Bitmap(ms);
            Assert.Equal((f.Width, f.Width), (bmp.Width, bmp.Height));
            // The tile is the colour (the front square, opaque, as the quick picks) and white ink sits on it: not blank.
            int white = 0, tile = 0;
            for (var y = 0; y < bmp.Height; y++)
                for (var x = 0; x < bmp.Width; x++)
                {
                    var p = bmp.GetPixel(x, y);
                    // White ink, or at 16 px (a 16 design scaled to 12) ink well lighter than the tile.
                    if (p.A > 200 && p.R > ocean.R + 60 && p.G > ocean.G + 60 && p.B > Math.Min(250, ocean.B + 40)) white++;
                    if (p.A == 255 && Math.Abs(p.R - ocean.R) + Math.Abs(p.G - ocean.G) + Math.Abs(p.B - ocean.B) <= 12) tile++;
                }
            Assert.True(tile >= f.Width * f.Width / 8, $"{f.Width} px: only {tile} pixels in the colour");
            Assert.True(white >= f.Width * f.Width / 60, $"{f.Width} px: only {white} white pixels");
        }
        // A second ask reuses the file.
        var stamp = File.GetLastWriteTimeUtc(file);
        Assert.Equal(file, ShortcutIcons.EnsureIcon(paths, "fluent:FolderOpen", "ocean"));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(file));
    });

    [Fact]
    public void FluentPicture_IsCentredOnTheFrontSquare_AsTheQuickPicks() => Sta.RunWpf(() =>
    {
        Assert.True(FluentIcons.TryGet("Star", out var star));
        using var pic = FluentIcons.RenderPicture(star, 256);
        int minX = 256, maxX = 0, minY = 256, maxY = 0;
        for (var y = 0; y < 256; y++)
            for (var x = 0; x < 256; x++)
                if (pic.GetPixel(x, y).A > 40) { minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); }
        // The quick picks' ink is centred at (100, 156) and about 110-120 px across at 256.
        Assert.InRange((minX + maxX) / 2.0, 94, 106);
        Assert.InRange((minY + maxY) / 2.0, 150, 162);
        Assert.InRange(Math.Max(maxX - minX, maxY - minY), 95, 135);
    });

    /// <summary>Of the glyph's drawn pixels (alpha over 20), the share only partly covered (alpha 41 to 214).</summary>
    private static double Soft(string name, int size)
    {
        Assert.True(FluentIcons.TryGet(name, out var icon));
        using var b = FluentIcons.RenderPicture(icon, size);
        int ink = 0, partial = 0;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var a = b.GetPixel(x, y).A;
                if (a > 20) ink++;
                if (a is > 40 and < 215) partial++;
            }
        Assert.True(ink > size, $"{name} at {size} px is blank");
        return (double)partial / ink;
    }

    [Fact]
    public void SmallFrames_DrawTheirOwnDesign_OnWholePixels()
    {
        // FolderOpen has no 12 px design: its 24 frame is the 16 design at 16 px, on the pixel grid; Home's 16 frame is its
        // 12 design at 12 px. Curves and diagonals always leave some soft pixels; a scaled or half-pixel glyph leaves most
        // of them soft (0.75-0.95 measured before this).
        Assert.False(Enum.IsDefined(typeof(SymbolRegular), "FolderOpen12"));
        Assert.InRange(Soft("FolderOpen", 24), 0, 0.5);
        Assert.InRange(Soft("Home", 16), 0, 0.5);
        Assert.InRange(Soft("Home", 24), 0, 0.5);
        // With no 12 or 10 design, the 16 frame is the 16 design scaled to 12 px: soft, but drawn.
        Assert.InRange(Soft("FolderOpen", 16), 0, 1);
    }

    [Fact]
    public void QuickPicks_AreUnchanged() => Sta.RunWpf(() =>
    {
        var paths = new ClauderooPaths(_root);
        var file = ShortcutIcons.EnsureIcon(paths, "rocket", "ocean");
        Assert.Equal(Path.Combine(paths.IconsDir, "rocket-ocean.ico"), file);
        Assert.Equal(ShortcutIcons.Sizes, IcoFile.Read(File.ReadAllBytes(file)).Select(f => f.Width));
        Assert.Throws<ArgumentException>(() => ShortcutIcons.EnsureIcon(paths, "fluent:NoSuchIcon", "ocean"));
        Assert.Throws<ArgumentException>(() => ShortcutIcons.EnsureIcon(paths, "nope", "ocean"));
    });

    // ---------- the picker window ----------

    private static void Type(System.Windows.UIElement target, string text) =>
        target.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, target, text))
        {
            RoutedEvent = TextCompositionManager.PreviewTextInputEvent,
        });

    [Fact]
    public void Picker_TypeToFilter_ArrowsMove_EnterChooses() => Sta.RunWpf(() =>
    {
        var w = new IconPickerWindow();
        var announced = new List<string>();
        w.Announce = e => announced.Add(((System.Windows.Controls.TextBlock)e).Text);
        WpfHost.ShowModeless(w, Backdrop.None);
        try
        {
            Sta.DoEvents();
            WpfWindowTestUtil.ActivateUntilActive(w);
            Assert.Same(w.SearchBoxForTest, WpfWindowTestUtil.FocusedIn(w)); // the search has the focus on open
            Assert.Equal(FluentIcons.All.Count, w.ShownForTest.Count);
            Assert.Contains("icons", w.CountForTest);

            w.SearchForTest = "folder";
            Sta.DoEvents();
            Assert.All(w.ShownForTest, i => Assert.Contains(i.Words, x => x.StartsWith("folder")));
            Assert.Equal("Folder", w.SelectedForTest!.Name); // the best match is chosen, so Enter takes it
            Assert.Equal("Folder", w.NameForTest);
            Assert.EndsWith("icons match", w.CountForTest);
            Assert.Equal([w.CountForTest], announced); // the new count is read out (a polite live region)
            w.SearchForTest = "folder "; // the same count: not read again
            Sta.DoEvents();
            Assert.Single(announced);
            w.SearchForTest = "folder";
            Sta.DoEvents();

            // Down: into the grid; Right, Down: one on, one row down.
            MainShellTests.Press(Key.Down);
            Assert.IsType<System.Windows.Controls.ListBoxItem>(WpfWindowTestUtil.FocusedIn(w));
            MainShellTests.Press(Key.Right);
            Assert.Same(w.ShownForTest[1], w.SelectedForTest);
            var columns = w.ColumnsForTest;
            Assert.True(columns >= 5, $"{columns} columns");
            MainShellTests.Press(Key.Down);
            Assert.Same(w.ShownForTest[1 + columns], w.SelectedForTest);
            MainShellTests.Press(Key.Up);
            MainShellTests.Press(Key.Up); // from the first row: back to the search
            Assert.Same(w.SearchBoxForTest, WpfWindowTestUtil.FocusedIn(w));

            // Typing in the grid goes on in the search.
            MainShellTests.Press(Key.Down);
            Type((System.Windows.UIElement)WpfWindowTestUtil.FocusedIn(w)!, "o");
            Sta.DoEvents();
            Assert.Equal("foldero", w.SearchForTest);
            Assert.Same(w.SearchBoxForTest, WpfWindowTestUtil.FocusedIn(w));
            w.SearchForTest = "folder open";
            Sta.DoEvents();
            Assert.Equal("FolderOpen", w.SelectedForTest!.Name);

            MainShellTests.Press(Key.Enter); // Choose is the default button
            Sta.DoEvents();
            Assert.Equal("FolderOpen", w.Chosen?.Name);
            Assert.False(w.IsVisible);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Picker_EscCancels_AndNoMatchSaysSo() => Sta.RunWpf(() =>
    {
        var w = new IconPickerWindow("Star");
        WpfHost.ShowModeless(w, Backdrop.None);
        try
        {
            Sta.DoEvents();
            Assert.Equal("Star", w.SelectedForTest!.Name); // opens on the icon chosen before
            w.SearchForTest = "zzqx";
            Sta.DoEvents();
            Assert.True(w.EmptyVisibleForTest);
            Assert.Null(w.SelectedForTest);
            WpfWindowTestUtil.ActivateUntilActive(w);
            MainShellTests.Press(Key.Escape);
            Sta.DoEvents();
            Assert.Null(w.Chosen);
            Assert.False(w.IsVisible);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Picker_IconsAreSilent_EachCellIsNamed() => Sta.RunWpf(() =>
    {
        var w = new IconPickerWindow();
        WpfHost.ShowModeless(w, Backdrop.None);
        try
        {
            Sta.DoEvents();
            DialogChromeTests.AssertIconsAreSilent(w, "Choose an icon");
            var cell = (System.Windows.Controls.ListBoxItem)w.ListForTest.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.Equal(FluentIcons.All[0].Spoken, System.Windows.Automation.AutomationProperties.GetName(cell));
            Assert.Equal(FluentIcons.All[0].Name, cell.ToolTip);
            // Virtualised: only what shows is made.
            var made = Enumerable.Range(0, FluentIcons.All.Count).Count(i => w.ListForTest.ItemContainerGenerator.ContainerFromIndex(i) != null);
            Assert.InRange(made, 1, 400);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Windows_AreNeverTallerThanTheWorkArea() => Sta.RunWpf(() =>
    {
        // ClauderooWindow caps every window at its screen's work area (the picker's 560 didn't fit 1080p at 200 %).
        var w = new IconPickerWindow { Height = 5000, MinHeight = 4000 };
        WpfHost.ShowModeless(w, Backdrop.None);
        try
        {
            Sta.DoEvents();
            var handle = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            var work = System.Windows.Forms.Screen.FromHandle(handle).WorkingArea.Height
                       / System.Windows.Media.VisualTreeHelper.GetDpi(w).DpiScaleY;
            Assert.True(w.ActualHeight <= work + 1, $"{w.ActualHeight} > {work}");
            Assert.True(w.MaxHeight <= work + 1);
        }
        finally { w.Close(); }
    });

    // ---------- the shortcut dialog ----------

    private ShortcutWindow Shortcut(Func<string, string, string?, string>? ensureIcon = null) =>
        new("work", Path.Combine(_root, "app"), _root, (_, _) => true, () => Path.Combine(_root, "clauderoow.exe"), () => { },
            _ => null, _ => TasksResult.AlreadyThere, (_, _) => true, new ClauderooPaths(_root), ensureIcon);

    [Fact]
    public void Shortcut_MoreIcons_ChosenIconIsTheSelectedTile_InThePreview_AndCreateUsesIt() => Sta.RunWpf(() =>
    {
        (string, string)? asked = null;
        var ico = Path.Combine(_root, "made.ico");
        File.WriteAllText(ico, "x");
        var dlg = Shortcut((p, c, _) => { asked = (p, c); return ico; });
        string? offered = "unset";
        Assert.True(FluentIcons.TryGet("FolderOpen", out var open));
        dlg.PickIcon = current => { offered = current; return open; };
        var quick = dlg.IconTileNamesForTest.Count;

        dlg.MoreIconsForTest();
        Assert.Null(offered); // nothing chosen before
        Assert.Equal("fluent:FolderOpen", dlg.PictureForTest);
        Assert.Same(dlg.FluentTileForTest, dlg.SelectedTileForTest);
        Assert.Equal(quick + 1, dlg.IconTileNamesForTest.Count); // after the quick picks
        Assert.Equal("Folder open", dlg.IconTileNamesForTest[^1]);
        Assert.True(dlg.ColoursEnabledForTest);
        Assert.True(dlg.PreviewHasImageForTest);

        // Picking again replaces the one tile, and offers the current choice.
        Assert.True(FluentIcons.TryGet("Rocket", out var rocket));
        dlg.PickIcon = current => { offered = current; return rocket; };
        dlg.MoreIconsForTest();
        Assert.Equal("FolderOpen", offered);
        Assert.Equal(quick + 1, dlg.IconTileNamesForTest.Count);
        Assert.Equal("fluent:Rocket", dlg.PictureForTest);

        // A quick pick, then the Fluent tile again: its icon comes back. Cancel in the picker changes nothing.
        dlg.PictureForTest = "code";
        ((System.Windows.Controls.RadioButton)dlg.FluentTileForTest!).IsChecked = true;
        Assert.Equal("fluent:Rocket", dlg.PictureForTest);
        dlg.PickIcon = _ => null;
        dlg.MoreIconsForTest();
        Assert.Equal("fluent:Rocket", dlg.PictureForTest);

        dlg.ColourForTest = "plum";
        dlg.CreateForTest();
        Assert.Equal(("fluent:Rocket", "plum"), asked);
        Assert.Equal(ico, DesktopShortcut.Read(dlg.CreatedPath!).IconPath);
    });

    [Fact]
    public void Shortcut_FluentChoice_DefaultComposer_WritesTheFluentIco() => Sta.RunWpf(() =>
    {
        var dlg = Shortcut();
        Assert.True(FluentIcons.TryGet("Code", out var code));
        dlg.PickIcon = _ => code;
        dlg.MoreIconsForTest();
        dlg.ColourForTest = "ocean";
        dlg.CreateForTest();
        var expected = Path.Combine(new ClauderooPaths(_root).IconsDir, "fluent-Code-ocean.ico");
        Assert.True(File.Exists(expected));
        Assert.Equal(expected, DesktopShortcut.Read(dlg.CreatedPath!).IconPath);
        Assert.False(dlg.IconFellBackForTest);
    });
}
