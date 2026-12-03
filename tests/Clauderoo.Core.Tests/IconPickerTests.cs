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
                    if (p.A > 200 && p.R > 220 && p.G > 220 && p.B > 220) white++;
                    if (p.A == 255 && Math.Abs(p.R - ocean.R) + Math.Abs(p.G - ocean.G) + Math.Abs(p.B - ocean.B) <= 12) tile++;
                }
            Assert.True(tile >= f.Width * f.Width / 6, $"{f.Width} px: only {tile} pixels in the colour");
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

    // ---------- the shortcut dialog ----------

    private ShortcutWindow Shortcut(Func<string, string, string>? ensureIcon = null) =>
        new("work", Path.Combine(_root, "app"), _root, (_, _) => true, () => Path.Combine(_root, "clauderoow.exe"), () => { },
            _ => null, _ => TasksResult.AlreadyThere, (_, _) => true, new ClauderooPaths(_root), ensureIcon);

    [Fact]
    public void Shortcut_MoreIcons_ChosenIconIsTheSelectedTile_InThePreview_AndCreateUsesIt() => Sta.RunWpf(() =>
    {
        (string, string)? asked = null;
        var ico = Path.Combine(_root, "made.ico");
        File.WriteAllText(ico, "x");
        var dlg = Shortcut((p, c) => { asked = (p, c); return ico; });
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
