// --promo: the state frames the promo video animates between (tools/promo-video): each window in the states the cursor
// takes it through, hovered, pressed and typed into, at 2x, transparent, with no shadow (the video draws its own). And
// frames.json: for each frame and theme, its file, its size in DIP and the rectangles of its controls (window-relative
// DIP), so the video can aim the cursor at them.
//
// Every frame is a fresh window in one state, so a frame never inherits another's. Hover and press are the windows' own
// triggers (Simulate.Hover); a text box "clicked into" is Simulate.Focus plus the caret, drawn where WPF puts it (a
// window that isn't active has no caret, and activating one would take the foreground from whoever uses this PC).

using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Clauderoo.Core;
using Clauderoo.Tray;
using WpfButton = System.Windows.Controls.Button;
using WpfTextBox = System.Windows.Controls.TextBox;
using WpfWindow = System.Windows.Window;
using RadioButton = System.Windows.Controls.RadioButton;
using ComboBox = System.Windows.Controls.ComboBox;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using Brushes = System.Windows.Media.Brushes;

static partial class Renderer
{
    const double PromoScale = 2.0;

    sealed record FrameInfo(string File, double Width, double Height, double Scale, SortedDictionary<string, double[]> Anchors);

    static readonly SortedDictionary<string, SortedDictionary<string, FrameInfo>> _frames = new(StringComparer.Ordinal);

    static void PromoFrames(World world)
    {
        _docs = false;
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            WpfHost.EnsureStarted();
            var t = theme == AppTheme.Dark ? "dark" : "light";
            Guarded(t, () => TrayFrames(world, t));
            Guarded(t, () => MainFrames(world, t));
            Guarded(t, () => LauncherFrames(world, t));
            Guarded(t, () => ShortcutFrames(world, t));
            Guarded(t, () => ConversationFrames(world, t));
            Guarded(t, () => DialogFrames(world, t));
        }
        // The shortcut's icon as the desktop shows it: the rendered .ico's 256 px frame (no theme).
        using (var ico = ShortcutIcons.Render(FluentIcons.Key(Rocket()), PromoColour, 256, ShortcutIcons.LoadPicture))
        {
            ico.Save(Path.Combine(_out, "shortcut-ico-256.png"), System.Drawing.Imaging.ImageFormat.Png);
            Record("shortcut-ico-256", "any", "shortcut-ico-256.png", 256, 256, 1, new());
            Console.WriteLine("shortcut-ico-256.png  256x256");
        }

        var json = JsonSerializer.Serialize(new
        {
            note = "Promo state frames from tools/Screenshots --promo. Per frame and theme: the PNG, its size in DIP, the scale its " +
                   "pixels were rendered at, and anchors: control name -> [x, y, width, height] in DIP from the window's top left.",
            frames = _frames,
        }, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        File.WriteAllText(Path.Combine(_out, "frames.json"), json);
        Console.WriteLine($"frames.json  {_frames.Count} frames");
    }

    static void Guarded(string theme, Action a)
    {
        try { a(); }
        catch (Exception e)
        {
            Console.Error.WriteLine($"{theme}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            _failures++;
        }
    }

    // ---------- the tray ----------

    static void TrayFrames(World world, string t)
    {
        var pm = world.Pm;
        TrayFlyout Flyout()
        {
            var f = new TrayFlyout();
            f.Bind(TrayFlyoutModel.From(new TrayMenuState(pm.List(), [], new Dictionary<string, int> { ["personal"] = 1 }, true,
                Usage: world.Usage.Readings, Now: DateTimeOffset.Now, AutoSwitch: pm.Config.AutoSwitch, Config: pm.Config)));
            return f;
        }
        FrameworkElement Tile(TrayFlyout f, string profile) =>
            Find<Border>(f.TileList, b => b.DataContext is TrayFlyout.TileView v && v.Tile.Name == profile && b.Style != null).First();
        WpfButton Go(TrayFlyout f, string profile) =>
            Find<WpfButton>(f.TileList, b => AutomationProperties.GetName(b) == $"Start {profile}").First();

        Frame("tray-flyout", t, Flyout(), _ => { });
        Frame("tray-flyout-hover-personal", t, Flyout(), f => Simulate.Hover(Tile(f, "personal")));
        Frame("tray-flyout-press-personal", t, Flyout(), f => Simulate.Hover(Go(f, "personal"), pressed: true));
        foreach (var q in new[] { "a", "ap" })
            Frame($"tray-flyout-search-{q}", t, Flyout(), f => Type(f.SearchBox, q), caret: f => f.SearchBox);

        // The right-click menu (WinForms): captured at the display's scaling, not 2x (see frames.json "scale").
        foreach (var (name, hover) in new[] { ("tray-menu", false), ("tray-menu-hover", true) })
        {
            var file = $"{name}-{t}.png";
            var items = TrayMenuImage(world, file, hover, shadow: false);
            var size = PngSize(Path.Combine(_out, file));
            Record(name, t, file, size.Width / _lastScale, size.Height / _lastScale, _lastScale,
                items.ToDictionary(kv => kv.Key, kv => kv.Value));
        }
    }

    // ---------- the main window ----------

    static void MainFrames(World world, string t)
    {
        MainWindow Main() => new(new ShellServices(world.Pm)
        {
            Usage = world.Usage,
            TryRunning = _ => [],
            RunCli = _ => (0, ""),
            DirExists = _ => true,
        });
        FoldersPage Folders(MainWindow w) => (FoldersPage)w.Model.Page!;

        Frame("main-account", t, Main(), w => w.Open("personal", "account"));
        Frame("main-work", t, Main(), w => w.Open("work", "account"));
        Frame("main-folders-hover", t, Main(), w =>
        {
            w.Open("work", "folders");
            Pump(() => false, 400);
            Simulate.Hover(Container(Folders(w).FolderList, 0));
        });
        Frame("main-folders-code-hover", t, Main(), w =>
        {
            w.Open("work", "folders");
            Pump(() => false, 400);
            Folders(w).SelectForTest(0);
            Pump(() => false, 100);
            Simulate.Hover(Folders(w).CodeButton);
        });
        Frame("main-settings", t, Main(), w => w.Open(null, "settings"));
        Frame("main-cmdk", t, Main(), w =>
        {
            w.Open("personal", "account");
            Pump(() => false, 200);
            w.OpenCommandBar();
            Simulate.Focus(w.CommandBarSearch);
        }, caret: w => w.CommandBarSearch);
        foreach (var q in new[] { "w", "work" })
            Frame($"main-cmdk-{q}", t, Main(), w =>
            {
                w.Open("personal", "account");
                Pump(() => false, 200);
                w.OpenCommandBar();
                Type(w.CommandBarSearch, q);
            }, caret: w => w.CommandBarSearch);
        Frame("main-auto-switch", t, Main(), w => w.Open(null, "auto-switch"));
    }

    // ---------- the launcher ----------

    static void LauncherFrames(World world, string t)
    {
        var paths = world.Pm.Paths;
        var cfg = ConfigStore.Load(paths) ?? throw new InvalidOperationException("No sample config.");
        cfg.Folders[@"C:\src\upload-client"] = "personal";
        cfg.Folders[@"C:\src\website"] = "personal";
        cfg.Folders[@"C:\src\api"] = "work";
        cfg.Folders[@"C:\src\photo-tools"] = "ci";
        var now = DateTimeOffset.Now;
        LauncherWindow Make() => new(cfg, paths, world.Usage.Readings, _ => (0, ""), () => now, _ => true);

        Frame("launcher", t, Make(), w => { Simulate.Focus(w.Search); w.SelectRowForTest(0); }, caret: w => w.Search);
        foreach (var q in new[] { "a", "ap", "api" })
            Frame($"launcher-{q}", t, Make(), w => { Type(w.Search, q); w.SelectRowForTest(0); }, caret: w => w.Search);
        Frame("launcher-api-hover", t, Make(), w =>
        {
            Type(w.Search, "api");
            w.SelectRowForTest(0);
            Pump(() => false, 100);
            Simulate.Hover(Container(w.Folders, 0));
        }, caret: w => w.Search);
    }

    // ---------- the desktop shortcut and More icons… ----------

    const string PromoColour = "terracotta";

    static FluentIcon Rocket() =>
        FluentIcons.TryGet("Rocket", out var r) ? r : throw new InvalidOperationException("No Rocket in the Fluent catalogue.");

    static void ShortcutFrames(World world, string t)
    {
        var paths = world.Pm.Paths;
        var desktop = Path.Combine(paths.UserProfile, "Desktop");
        ShortcutWindow Dialog()
        {
            var d = new ShortcutWindow("work", @"C:\src\api", desktop, (_, _) => false, () => "clauderoow.exe", () => { },
                _ => null, _ => TasksResult.AlreadyThere, (_, _) => false, paths, (_, _, _) => throw new IOException("not here"));
            d.KindForTest = ShortcutKind.VsCode;
            d.StartClaudeForTest = true;
            d.PreviousForTest = "last";
            d.PictureForTest = "code";
            d.ColourForTest = "ocean";
            return d;
        }
        // The sample folder isn't on this PC, so Create would be greyed; in real use it exists.
        void Ready(ShortcutWindow d) => d.CreateButton.IsEnabled = true;
        RadioButton Dot(ShortcutWindow d, string colour) =>
            d.Swatches.Children.OfType<RadioButton>().First(r => AutomationProperties.GetName(r) ==
                ShortcutIcons.Colors.Single(c => c.Id == colour).Name);
        ShortcutWindow WithRocket()
        {
            var d = Dialog();
            d.ColourForTest = PromoColour;
            d.PickIcon = _ => Rocket();
            d.MoreIconsForTest();
            return d;
        }

        Frame("shortcut", t, Dialog(), Ready);
        Frame("shortcut-dot-hover", t, Dialog(), d => { Ready(d); Simulate.Hover(Dot(d, PromoColour)); });
        Frame("shortcut-dot-picked", t, Dialog(), d => { Ready(d); d.ColourForTest = PromoColour; Pump(() => false, 100); Simulate.Hover(Dot(d, PromoColour)); });
        Frame("shortcut-more-hover", t, Dialog(), d => { Ready(d); d.ColourForTest = PromoColour; Pump(() => false, 100); Simulate.Hover(d.MoreIconsButton); });

        Frame("picker", t, new IconPickerWindow(), p => Simulate.Focus(p.SearchBox), caret: p => p.SearchBox);
        foreach (var q in new[] { "r", "ro", "rock", "rocket" })
            Frame($"picker-{q}", t, new IconPickerWindow(), p => Type(p.SearchBox, q), caret: p => p.SearchBox);
        Frame("picker-rocket-chosen", t, new IconPickerWindow(), p =>
        {
            Type(p.SearchBox, "rocket");
            p.IconList.SelectedItem = Rocket();
            Pump(() => false, 100);
            if (p.IconList.ItemContainerGenerator.ContainerFromItem(Rocket()) is FrameworkElement item) Simulate.Hover(item);
        }, caret: p => p.SearchBox);

        Frame("shortcut-rocket", t, WithRocket(), Ready);
        Frame("shortcut-create-hover", t, WithRocket(), d => { Ready(d); Simulate.Hover(d.CreateButton); });
    }

    // ---------- conversations ----------

    static void ConversationFrames(World world, string t)
    {
        var now = DateTime.Now;
        DateTimeOffset At(int daysAgo, int h, int m) => new(now.Date.AddDays(-daysAgo).AddHours(h).AddMinutes(m));
        Conversation C(string profile, string cwd, DateTimeOffset when, string prompt) =>
            new(Guid.NewGuid().ToString(), profile, false, "sample", cwd, when, prompt, Path.Combine(world.Pm.Paths.Root, Guid.NewGuid() + ".jsonl"));
        IReadOnlyList<Conversation> list =
        [
            C("personal", @"C:\src\upload-client", At(1, 23, 50), "Add retry logic to the upload client"),
            C("work", @"C:\src\api", At(1, 21, 15), "Why does the health check time out behind the proxy?"),
            C("personal", @"C:\src\website", At(15, 22, 15), "Write a README section on running the tests"),
            C("ci", @"C:\src\photo-tools", At(17, 0, 15), "Rename the thumbnail helpers and update the callers"),
        ];
        MainWindow Main() => new(new ShellServices(world.Pm)
        {
            LoadConversations = () => Task.FromResult(list),
            ContinueConversation = (_, _) => Task.FromResult(CopyOutcome.Copied),
            TryRunning = _ => [],
        });
        ConversationsPage Page(MainWindow w) => (ConversationsPage)w.Model.Page!;
        void Open(MainWindow w, bool select)
        {
            w.Open(page: "conversations");
            Pump(() => false, 600);
            if (select) Page(w).Select(1);
        }

        Frame("conversations", t, Main(), w => Open(w, select: false));
        Frame("conversations-row-hover", t, Main(), w => { Open(w, select: false); Simulate.Hover(Container(Page(w).List, 1)); });
        Frame("conversations-continue-hover", t, Main(), w => { Open(w, select: true); Pump(() => false, 100); Simulate.Hover(Page(w).GoButton); });
    }

    // ---------- dialogs ----------

    static void DialogFrames(World world, string t)
    {
        Frame("dialog-new-profile-vertex", t, new NewProfileDialog(world.Pm.Config.Profiles.Keys), d =>
        {
            var i = NewProfileModel.Choices.ToList().FindIndex(c => c.Provider == Providers.Vertex);
            ((RadioButton)d.ChoicePanel.Children[i]).IsChecked = true;
        });
        Frame("dialog-remove", t, new MessageWindow("Remove profile “work”?",
            "You can undo this here until you do something else, or restore it later in Settings › Restore removed profiles.",
            MessageWindow.AppCaption, "_Remove", "Cancel", true, MessageBoxImage.Warning), _ => { });
    }

    // ---------- shooting a frame ----------

    /// <summary>
    /// Shows <paramref name="w"/> off screen, puts it in its state, renders it at 2x on transparent (no shadow), draws the
    /// caret of <paramref name="caret"/>'s text box where WPF would, and records the frame with its anchors.
    /// </summary>
    static void Frame<T>(string name, string theme, T w, Action<T> setUp, Func<T, WpfTextBox>? caret = null) where T : WpfWindow
    {
        var file = $"{name}-{theme}.png";
        try
        {
            ShowOffScreen(w);
            setUp(w);
            Pump(() => false, 400);
            w.UpdateLayout();
            var raw = Compose.RenderWindow(w, PromoScale);
            var anchors = Anchors(w);
            if (caret?.Invoke(w) is { } box && CaretRect(w, box) is { } c)
            {
                raw = DrawCaret(raw, c, box);
                anchors["caret"] = Round(c);
            }
            var done = Compose.Finish(raw, PromoScale, Compose.WindowRadius, Compose.WindowEdge(ThemeService.IsDark), shadow: false);
            Compose.SavePng(done, Path.Combine(_out, file));
            Record(name, theme, file, w.ActualWidth, w.ActualHeight, PromoScale, anchors.ToDictionary(kv => kv.Key, kv => ToRect(kv.Value)));
            Console.WriteLine($"{file}  {done.PixelWidth}x{done.PixelHeight}  {anchors.Count} anchors");
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"{file}: {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            _failures++;
        }
        finally
        {
            w.Close();
            Pump(() => false, 100);
        }
    }

    static void Record(string name, string theme, string file, double width, double height, double scale, Dictionary<string, Rect> anchors)
    {
        if (!_frames.TryGetValue(name, out var byTheme)) _frames[name] = byTheme = new(StringComparer.Ordinal);
        byTheme[theme] = new FrameInfo(file, Math.Round(width, 2), Math.Round(height, 2), scale,
            new SortedDictionary<string, double[]>(anchors.ToDictionary(kv => kv.Key, kv => Round(kv.Value)), StringComparer.Ordinal));
    }

    static Rect ToRect(double[] r) => new(r[0], r[1], r[2], r[3]);
    static double[] Round(Rect r) => [Math.Round(r.X, 1), Math.Round(r.Y, 1), Math.Round(r.Width, 1), Math.Round(r.Height, 1)];

    /// <summary>
    /// The controls the cursor can aim at, by their accessible name (else x:Name, else their text): buttons, toggles, text
    /// boxes and list rows that are visible and inside the window, in window-relative DIP.
    /// </summary>
    static Dictionary<string, double[]> Anchors(WpfWindow w)
    {
        var result = new Dictionary<string, double[]>(StringComparer.Ordinal);
        var bounds = new Rect(0, 0, w.ActualWidth, w.ActualHeight);
        foreach (var e in Find<FrameworkElement>(w, e => e is ButtonBase or WpfTextBox or PasswordBox or ListBoxItem or ComboBox))
        {
            if (!e.IsVisible || e.ActualWidth < 1 || e.ActualHeight < 1) continue;
            var name = AutomationProperties.GetName(e);
            if (string.IsNullOrWhiteSpace(name)) name = e.Name;
            if (string.IsNullOrWhiteSpace(name)) name = e switch
            {
                ContentControl { Content: string s } => s,
                ContentControl { Content: AccessText a } => a.Text,
                _ => e.DataContext?.GetType().GetProperty("Title")?.GetValue(e.DataContext) as string
                     ?? e.DataContext?.GetType().GetProperty("Name")?.GetValue(e.DataContext) as string,
            };
            if (string.IsNullOrWhiteSpace(name)) continue;
            name = name.Replace("_", "");
            Rect r;
            try { r = e.TransformToAncestor(w).TransformBounds(new Rect(0, 0, e.ActualWidth, e.ActualHeight)); }
            catch (InvalidOperationException) { continue; }
            if (!bounds.Contains(new System.Windows.Point(r.X + r.Width / 2, r.Y + r.Height / 2))) continue;
            // Clipped by a scroll viewer: only what shows.
            if (Clip(e, w) is { } clip) { r.Intersect(clip); if (r.IsEmpty || r.Width < 1 || r.Height < 1) continue; }
            var key = name;
            for (var n = 2; result.ContainsKey(key); n++) key = $"{name} #{n}";
            result[key] = Round(r);
        }
        return result;
    }

    static Rect? Clip(FrameworkElement e, WpfWindow w)
    {
        for (var d = VisualTreeHelper.GetParent(e); d != null && d != w; d = VisualTreeHelper.GetParent(d))
            if (d is ScrollContentPresenter p)
                return p.TransformToAncestor(w).TransformBounds(new Rect(0, 0, p.ActualWidth, p.ActualHeight));
        return null;
    }

    /// <summary>Where WPF draws the caret at the end of the text, in window DIP: 1 device pixel wide, the line's height.</summary>
    static Rect? CaretRect(WpfWindow w, WpfTextBox box)
    {
        var r = box.GetRectFromCharacterIndex(box.Text.Length);
        if (r.IsEmpty || double.IsInfinity(r.X) || r.Height <= 0) return null;
        var p = box.TransformToAncestor(w).Transform(new System.Windows.Point(r.X, r.Y));
        return new Rect(p.X, p.Y, 1 / PromoScale, r.Height);
    }

    static BitmapSource DrawCaret(BitmapSource raw, Rect caret, WpfTextBox box)
    {
        var brush = box.CaretBrush ?? box.Foreground ?? Brushes.Black;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawImage(raw, new Rect(0, 0, raw.PixelWidth / PromoScale, raw.PixelHeight / PromoScale));
            dc.DrawRectangle(brush, null, caret);
        }
        var rtb = new RenderTargetBitmap(raw.PixelWidth, raw.PixelHeight, 96 * PromoScale, 96 * PromoScale, PixelFormats.Pbgra32);
        rtb.Render(dv);
        rtb.Freeze();
        return rtb;
    }

    // ---------- helpers ----------

    /// <summary>Types <paramref name="text"/> into the box (TextChanged runs, as for keys) and gives it the focus look.</summary>
    static void Type(WpfTextBox box, string text)
    {
        box.Text = text;
        box.CaretIndex = text.Length;
        Pump(() => false, 150);
        Simulate.Focus(box);
    }

    static FrameworkElement Container(ItemsControl list, int index)
    {
        list.UpdateLayout();
        return list.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement
            ?? throw new InvalidOperationException($"No row {index} in {list.Name}.");
    }

    static IEnumerable<T> Find<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        var n = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t && match(t)) yield return t;
            foreach (var d in Find(child, match)) yield return d;
        }
    }

    static (int Width, int Height) PngSize(string path)
    {
        var frame = BitmapFrame.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        return (frame.PixelWidth, frame.PixelHeight);
    }
}
