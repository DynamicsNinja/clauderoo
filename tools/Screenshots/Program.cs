// Screenshots: re-renders the README and docs screenshots (docs/images/*.png) from a made-up sample world.
//
//   dotnet run --project tools/Screenshots               -> writes docs/images/*.png: the main window, the tray flyout,
//                                                           the launcher, the shortcut dialog and the conversations, each
//                                                           in the light theme (name.png) and the dark one (name-dark.png)
//   dotnet run --project tools/Screenshots -- <out dir>  -> writes to another directory
//   dotnet run --project tools/Screenshots -- --wpf <out dir>
//                                                        -> every WPF window, in both themes at 100%, 150% and 200%
//                                                           (name-light.png, name-light@150.png, ...), for checking the look
//   dotnet run --project tools/Screenshots -- --promo [<out dir>]
//                                                        -> the promo video's state frames (hovered, pressed, typed...) at
//                                                           2x, with no shadow, and frames.json: each frame's file, size in
//                                                           DIP and the rectangles of its controls (default out dir:
//                                                           tools/promo-video/frames, which git ignores)
//
// Every picture is the window alone: its rounded corners on a transparent surround, with the 1 px edge Windows draws
// (Compose.cs). The docs pictures add one soft shadow on transparent padding, so they read on GitHub's light and dark
// pages. Hover and press are the windows' own triggers, evaluated as if the pointer were there (Simulate.cs).
//
// The tool exits non-zero when a window fails to render or an expected picture is missing.
//
// Safety: nothing here touches your own clauderoo or Claude setup. The tool creates a fresh temp "home" folder, then
// re-runs itself as a child process whose USERPROFILE, HOME, HOMEDRIVE/HOMEPATH, APPDATA and LOCALAPPDATA point into
// it. The child builds every clauderoo object from that folder explicitly (ClauderooPaths(tempHome)), with fake
// environment, secret, gcloud, IAM and claude seams (no network, no user environment variables, no registry, no
// Windows Terminal fragment, no desktop shortcut), and aborts before showing anything unless every path it uses is
// under the temp home. The temp home is deleted afterwards. The real tray is never started.
//
// Rendering: the child starts exactly like the tray (ApplicationConfiguration.Initialize: visual styles, the tray's
// DPI mode), shows each WPF window off-screen, lets it paint and renders it with RenderTargetBitmap at the scale asked
// for. The WinForms tray menu is captured with PrintWindow at the display's scaling; menus are kept on the screen, so it
// flashes up briefly at the top left.
//
// Times (usage "as of", resets, conversation dates) are relative to when the tool runs.

using System.Diagnostics;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using Clauderoo.Core;
using Clauderoo.Tray;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length is 3 or 4 && args[0] == "--render") return Renderer.Run(args[1], args[2], mode: args.Length == 4 ? args[3] : "");

        var mode = args.Length > 0 && args[0] is "--wpf" or "--promo" ? args[0] : "";
        if (mode != "") args = args[1..];
        if (mode == "--wpf" && args.Length == 0) { Console.Error.WriteLine("--wpf needs an output folder."); return 2; }
        var outDir = Path.GetFullPath(args.Length > 0 ? args[0]
            : mode == "--promo" ? Path.Combine(RepoRoot(), "tools", "promo-video", "frames")
            : Path.Combine(RepoRoot(), "docs", "images"));
        var home = Path.Combine(Path.GetTempPath(), "clauderoo-shots-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(home);
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            psi.ArgumentList.Add("--render");
            psi.ArgumentList.Add(home);
            psi.ArgumentList.Add(outDir);
            if (mode != "") psi.ArgumentList.Add(mode);
            psi.Environment["USERPROFILE"] = home;
            psi.Environment["HOME"] = home;
            psi.Environment["HOMEDRIVE"] = Path.GetPathRoot(home)!.TrimEnd('\\');
            psi.Environment["HOMEPATH"] = home[Path.GetPathRoot(home)!.TrimEnd('\\').Length..];
            psi.Environment["APPDATA"] = Path.Combine(home, "AppData", "Roaming");
            psi.Environment["LOCALAPPDATA"] = Path.Combine(home, "AppData", "Local");
            psi.Environment.Remove("CLAUDE_CONFIG_DIR");
            using var child = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start the renderer.");
            child.WaitForExit();
            return child.ExitCode;
        }
        finally { DeleteTree(home); }
    }

    static string RepoRoot()
    {
        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "clauderoo.slnx"))) return d.FullName;
        throw new InvalidOperationException("Run from inside the clauderoo repo, or pass an output folder.");
    }

    // Junctions (shared folders) are removed on their own first, so the delete never follows one.
    static void DeleteTree(string dir)
    {
        try
        {
            void Unlink(string d)
            {
                foreach (var sub in Directory.GetDirectories(d))
                    if (new DirectoryInfo(sub).LinkTarget != null) Directory.Delete(sub);
                    else Unlink(sub);
            }
            Unlink(dir);
            Directory.Delete(dir, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Couldn't delete the temp folder {dir}: {e.Message}");
        }
    }
}

static partial class Renderer
{
    const string Email = "someone@example.com";
    static string _out = "";

    public static int Run(string home, string outDir, string mode)
    {
        var wpf = mode == "--wpf";
        _out = outDir;
        home = Path.GetFullPath(home);
        var paths = new ClauderooPaths(home);

        // ---- safety: everything this process uses must live in the temp home ----
        bool Under(string p) => Path.GetFullPath(p).StartsWith(home.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        var tempRoot = Path.GetFullPath(Path.GetTempPath());
        if (!home.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(home).StartsWith("clauderoo-shots-"))
            return Abort($"{home} isn't a clauderoo-shots folder in the temp directory.");
        if (!string.Equals(Environment.GetEnvironmentVariable("USERPROFILE"), home, StringComparison.OrdinalIgnoreCase))
            return Abort("USERPROFILE doesn't point at the temp home.");
        foreach (var p in new[] { paths.Root, paths.DefaultHomeDir, paths.DefaultHomeJson, paths.IconsDir })
            if (!Under(p)) return Abort($"{p} is outside the temp home.");
        // Environment.GetFolderPath asks Windows for the profile folder and ignores USERPROFILE, so ForCurrentUser()
        // still names the real home. Nothing below calls it (every object gets `paths`); say so rather than pretend.
        var current = ClauderooPaths.ForCurrentUser().Root;
        Console.WriteLine(Under(current)
            ? $"ForCurrentUser() is in the temp home: {current}"
            : $"Note: ForCurrentUser() still names {current} (GetFolderPath ignores USERPROFILE); it is never used here.");

        // ---- start like the tray ----
        // One culture for every picture, whatever this PC's is: English numbers ("2,807 icons"), day-first dates.
        var culture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture;
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        ApplicationConfiguration.Initialize();
        Directory.CreateDirectory(outDir);

        _docs = mode == "";
        if (wpf) WpfScales = [1.0, 1.5, 2.0];
        var world = World.Create(paths);
        if (!Under(world.Pm.Paths.Root)) return Abort("The profile manager isn't in the temp home.");

        if (mode == "--promo")
        {
            PromoFrames(world);
            Console.WriteLine(_failures == 0 ? $"Done: {outDir}" : $"{_failures} frame(s) failed: {outDir}");
            return _failures == 0 ? 0 : 1;
        }

        ShortcutShots(paths);
        ConversationsWindow(world);
        LauncherShot(world);
        if (wpf)
        {
            MainWindowShots(world, only: null);
            OtherWindowShots(world, only: null);
            TrayMenuShots(world);
            FluentIcoFrames();
        }
        else
        {
            MainWindowShots(world, only: ["main-account", "main-vertex", "main-folders", "main-auto-switch"]);
            CheckSetupShot(world);
            OtherWindowShots(world, only: ["flyout", "icon-picker"]);
            TrayMenuImages(world);
            IconStrip();
            foreach (var expected in DocImages.Where(f => !File.Exists(Path.Combine(outDir, f))))
            {
                Console.Error.WriteLine($"Missing: {expected}");
                _failures++;
            }
        }
        Console.WriteLine(_failures == 0 ? $"Done: {outDir}" : $"{_failures} picture(s) failed: {outDir}");
        return _failures == 0 ? 0 : 1;
    }

    /// <summary>Everything the README and the docs show (docs/images): light as name.png, dark as name-dark.png.</summary>
    static readonly string[] DocImages =
    [
        .. new[] { "main-window", "main-vertex", "main-folders", "main-auto-switch", "check-setup-progress", "conversations",
            "launcher", "shortcut-dialog", "tray-flyout", "tray-menu", "icon-picker" }.SelectMany(n => new[] { n + ".png", n + "-dark.png" }),
        "shortcut-icons.png",
    ];

    static bool _docs;
    static int _failures;

    static int Abort(string why)
    {
        Console.Error.WriteLine("Aborted: " + why);
        return 2;
    }

    // ---------- windows ----------

    // The Desktop shortcut dialog is WPF: both themes at 100%, 150% and 200%.
    static void ShortcutShots(ClauderooPaths paths)
    {
        var desktop = Path.Combine(paths.UserProfile, "Desktop");
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            WpfHost.EnsureStarted();
            var suffix = theme == AppTheme.Dark ? "dark" : "light";
            foreach (var scale in WpfScales)
            {
                var d = new ShortcutWindow("work", @"C:\src\api", desktop, (_, _) => false, () => "clauderoow.exe", () => { },
                    _ => null, _ => TasksResult.AlreadyThere, (_, _) => false, paths, (_, _, _) => throw new IOException("not here"));
                d.KindForTest = ShortcutKind.VsCode;
                d.StartClaudeForTest = true;
                d.PreviousForTest = "last";
                d.PictureForTest = "code";
                d.ColourForTest = "ocean";
                // The sample folder isn't on this PC, so Create would be greyed; in real use it exists.
                ShootWpf(d, $"shortcut-dialog-{suffix}.png", () =>
                    ((System.Windows.UIElement)typeof(ShortcutWindow).GetField("CreateButton", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .GetValue(d)!).IsEnabled = true, scale);
            }
            if (_docs) continue;
            // A Fluent icon from More icons…: its own tile, selected, and the preview.
            var f = new ShortcutWindow("work", @"C:\src\api", desktop, (_, _) => false, () => "clauderoow.exe", () => { },
                _ => null, _ => TasksResult.AlreadyThere, (_, _) => false, paths, (_, _, _) => throw new IOException("not here"));
            FluentIcons.TryGet("FolderOpen", out var open);
            f.PickIcon = _ => open;
            f.MoreIconsForTest();
            f.ColourForTest = "plum";
            ShootWpf(f, $"shortcut-dialog-fluent-{suffix}.png", () => { }, 1.0);
        }
    }

    static void ConversationsWindow(World world)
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
        // WPF: the main window on its Conversations page, both themes at 100%, 150% and 200%.
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            WpfHost.EnsureStarted();
            var suffix = theme == AppTheme.Dark ? "dark" : "light";
            foreach (var scale in WpfScales)
            {
                var services = new ShellServices(world.Pm)
                {
                    LoadConversations = () => Task.FromResult(list),
                    ContinueConversation = (_, _) => Task.FromResult(CopyOutcome.Copied),
                    TryRunning = _ => [],
                };
                var w = new MainWindow(services);
                ShootWpf(w, $"conversations-{suffix}.png", () =>
                {
                    w.Open(page: "conversations");
                    Pump(() => false, 600);
                    if (w.Model.Page is ConversationsPage page) page.Select(1);
                }, scale);
            }
        }
    }

    /// <summary>The main window on each profile tab and app page, both themes at 100%, 150% and 200% (main-*.png).</summary>
    const string GoneFolder = @"C:\src\old-prototype";

    static void MainWindowShots(World world, string[]? only)
    {
        (string File, string? Profile, string Page)[] views =
        [
            ("main-account", "personal", "account"),
            ("main-vertex", "work", "account"),
            ("main-folders", "work", "folders"),
            ("main-env", "api", "env"),
            ("main-sharing", "work", "sharing"),
            ("main-folders-launcher", null, "folders-launcher"),
            ("main-auto-switch", null, "auto-switch"),
            ("main-settings", null, "settings"),
            ("main-folders-missing", null, "folders-launcher"), // --wpf only: a mapped folder that's gone
        ];
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            WpfHost.EnsureStarted();
            var suffix = theme == AppTheme.Dark ? "dark" : "light";
            foreach (var (file, profile, page) in views.Where(v => only == null ? !_docs || v.File != "main-folders-missing" : only.Contains(v.File)))
                foreach (var scale in WpfScales)
                {
                    // As the tray makes it (UiWindows.Init), with sample seams: nothing runs, nothing is fetched. The
                    // missing-folder view maps a folder its DirExists says is gone, and waits for the page's checks.
                    var missing = file == "main-folders-missing";
                    if (missing && !world.Pm.Config.Folders.ContainsKey(GoneFolder)) world.Pm.Map("personal", GoneFolder);
                    var w = new MainWindow(new ShellServices(world.Pm)
                    {
                        Usage = world.Usage,
                        TryRunning = _ => [],
                        RunCli = _ => (0, ""),
                        DirExists = d => !string.Equals(d, GoneFolder, StringComparison.OrdinalIgnoreCase),
                    });
                    ShootWpf(w, $"{file}-{suffix}.png", () =>
                    {
                        w.Open(profile, page);
                        if (missing) Pump(() => false, 600);
                    }, scale);
                    if (missing) world.Pm.Unmap(GoneFolder);
                }
        }
    }

    /// <summary>Check setup running on the Vertex profile's Account page (check-setup-progress.png): the real check, with
    /// sample seams that never answer, so the rows stay as they are while it runs.</summary>
    static void CheckSetupShot(World world)
    {
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            WpfHost.EnsureStarted();
            var suffix = theme == AppTheme.Dark ? "dark" : "light";
            foreach (var scale in WpfScales)
            {
                var w = new MainWindow(new ShellServices(world.Pm)
                {
                    Usage = world.Usage, TryRunning = _ => [], RunCli = _ => (0, ""), DirExists = _ => true,
                })
                { Height = 1000 }; // taller than the usual 640, so the whole checklist is in the picture
                ShootWpf(w, $"check-setup-progress-{suffix}.png", () =>
                {
                    w.Open("work", "account");
                    Pump(() => false, 400);
                    if (w.Model.Page is AccountPage page)
                    {
                        page.CheckList.MaxContentHeight = 440; // every row, not the first ones and a scrollbar
                        page.RunCheck();
                    }
                    Pump(() => false, 1500);
                }, scale);
            }
        }
    }

    /// <summary>The other WPF windows and dialogs, both themes at 100%, 150% and 200%.</summary>
    static void OtherWindowShots(World world, string[]? only)
    {
        var pm = world.Pm;
        var removed = new RemovedCopy("old", "1", DateTime.Now.AddDays(-2), 12_345_678, Path.Combine(pm.Paths.Root, "removed", "old"), null);
        (string File, Func<System.Windows.Window> Make)[] windows =
        [
            ("problems", () =>
            {
                var f = new ProblemsForm(_ => Task.FromResult(new FixOutcome(true, "Fixed.")), () => { });
                f.SetProblems([new Problem("work", "work keeps its own copy of skills", "Detail.", null)]);
                f.AddRecent(["Default is now work. New terminals will use it."]);
                return f;
            }),
            ("doctor", () => new DoctorForm(pm.Paths, pm.Env)),
            ("new-profile", () => new NewProfileDialog(pm.Config.Profiles.Keys)),
            ("removed-profiles", () => RemovedProfilesDialog.CreateForTest(() => [removed], _ => Task.FromResult(new PurgeResult([], [], 0)))),
            ("import-link", () => new ImportLinkWindow((_, _, _) => Task.FromResult(""), (_, _) => throw new InvalidOperationException("not here"),
                (_, _) => throw new InvalidOperationException("not here"))),
            ("use-from-claude", () => new UseFromClaudeDialog("claude mcp add clauderoo -- clauderoo mcp", _ => true)),
            // The destructive confirmation every Remove uses now (Message.Confirm(…, "_Remove", destructive: true)).
            ("message", () => new MessageWindow("Remove profile “work”?",
                "You can undo this here until you do something else, or restore it later in Settings › Restore removed profiles.",
                MessageWindow.AppCaption, "_Remove", "Cancel", true, System.Windows.MessageBoxImage.Warning)),
            ("exclusion-picker", () => ExclusionPicker.CreateForTest("skills", ["a", "b", "c"], ["b"])),
            // More icons… (the shortcut dialog's picker): every icon, and a search.
            ("icon-picker", () => new IconPickerWindow()),
            ("icon-picker-folder", () => new IconPickerWindow { SearchForTest = "folder" }),
            ("hotkey", () => Private<HotkeyDialog>("Ctrl+Alt+C")),
            ("input", () => Private<InputDialog>("Rename profile", "New name for 'work':", null, InputDialog.ProfileNameHint, true)),
            ("update", () => new UpdateForm("example/clauderoo", () => true, askFirst: true) { AutoStart = false }),
            ("flyout", () =>
            {
                var f = new TrayFlyout();
                f.Bind(TrayFlyoutModel.From(new TrayMenuState(pm.List(), [], new Dictionary<string, int> { ["personal"] = 1 }, true,
                    Usage: world.Usage.Readings, Now: DateTimeOffset.Now, AutoSwitch: pm.Config.AutoSwitch, Config: pm.Config)));
                return f;
            }),
        ];
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            WpfHost.EnsureStarted();
            var suffix = theme == AppTheme.Dark ? "dark" : "light";
            foreach (var (file, make) in windows.Where(w => only == null || only.Contains(w.File)))
                foreach (var scale in WpfScales)
                {
                    try { ShootWpf(make(), $"{file}-{suffix}.png", () => { }, scale); }
                    catch (Exception e)
                    {
                        Console.Error.WriteLine($"{file}-{suffix}: {e.GetType().Name}: {e.Message}");
                        _failures++;
                    }
                }
        }
    }

    // A Fluent icon's small .ico frames (More icons…), as the shortcut gets them: 16, 24 and 32 px, each blown up 8 times
    // with no smoothing so the pixels can be judged. Star has a 12 px design; Code and FolderOpen don't.
    static void FluentIcoFrames()
    {
        foreach (var name in new[] { "Star", "Code", "FolderOpen" })
            foreach (var size in new[] { 16, 24, 32 })
            {
                using var frame = ShortcutIcons.Render("fluent:" + name, "ocean", size, ShortcutIcons.LoadPicture);
                using var big = new Bitmap(size * 8, size * 8);
                using (var g = Graphics.FromImage(big))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                    g.Clear(Color.White);
                    g.DrawImage(frame, new Rectangle(0, 0, big.Width, big.Height));
                }
                Save(big, $"ico-{name}-{size}.png");
            }
    }

    // A dialog whose constructor is private (it's shown through its static Ask).
    static T Private<T>(params object?[] args) =>
        (T)Activator.CreateInstance(typeof(T), BindingFlags.Instance | BindingFlags.NonPublic, null, args, null)!;

    static void LauncherShot(World world)
    {
        // Extra sample folders for this picture only (in memory: the other windows keep showing one mapped folder).
        var paths = world.Pm.Paths;
        var cfg = ConfigStore.Load(paths) ?? throw new InvalidOperationException("No sample config.");
        cfg.Folders[@"C:\src\upload-client"] = "personal";
        cfg.Folders[@"C:\src\website"] = "personal";
        cfg.Folders[@"C:\src\api"] = "work";
        cfg.Folders[@"C:\src\photo-tools"] = "ci";
        var now = DateTimeOffset.Now;
        var state = new LauncherState();
        state.MarkUsed(@"C:\src\company", now.AddMinutes(-20));
        state.MarkUsed(@"C:\src\upload-client", now.AddHours(-3));
        state.MarkUsed(@"C:\src\api", now.AddDays(-1).AddHours(-2));
        state.Save(paths); // launcher.json in the temp home
        // The sample folders aren't on this PC; in real use they exist.
        // WPF: both themes at 100%, 150% and 200% (launcher-light.png, launcher-dark@150.png, ...).
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            WpfHost.EnsureStarted();
            var suffix = theme == AppTheme.Dark ? "dark" : "light";
            foreach (var scale in WpfScales)
            {
                var f = new LauncherWindow(cfg, paths, world.Usage.Readings, _ => (0, ""), () => now, _ => true);
                ShootWpf(f, $"launcher-{suffix}.png", () => f.SelectRowForTest(0), scale);
            }
        }
    }

    /// <summary>The docs' right-click menu, in each theme (tray-menu.png, tray-menu-dark.png).</summary>
    static void TrayMenuImages(World world)
    {
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            TrayMenuImage(world, theme == AppTheme.Dark ? "tray-menu-dark.png" : "tray-menu.png");
        }
    }

    /// <summary>
    /// The right-click menu as the tray shows it; <paramref name="hover"/>: with its first item under the pointer (the Sel
    /// pill). Captured at the display's scaling, cut to the menu's small rounded corners with its Bd2 edge (as DWM draws
    /// them for the tray), on transparent. Returns the menu's items' rectangles in DIP, by their text.
    /// </summary>
    static Dictionary<string, System.Windows.Rect> TrayMenuImage(World world, string file, bool hover = false, bool shadow = true)
    {
        var state = new TrayMenuState(world.Pm.List(), [], new Dictionary<string, int> { ["personal"] = 1 }, AutoStartOn: true,
            Usage: world.Usage.Readings, Now: DateTimeOffset.Now, AutoSwitch: world.Pm.Config.AutoSwitch);
        using var host = new Form { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000), Size = new Size(10, 10) };
        host.Show();
        using var menu = new ContextMenuStrip();
        // The right-click menu: the short one (the profiles are the flyout's, the settings the main window's).
        TrayMenu.BuildShort(menu, state, new TrayMenuActions());
        menu.Show(new Point(0, 0));
        Pump(() => false, 500);
        if (hover)
        {
            menu.Items[1].Select();
            menu.Invalidate();
            Pump(() => false, 200);
        }

        var scale = menu.DeviceDpi / 96.0;
        var items = new Dictionary<string, System.Windows.Rect>();
        foreach (ToolStripItem item in menu.Items)
            if (item.Available && item is not ToolStripSeparator && !string.IsNullOrWhiteSpace(item.Text))
                items.TryAdd(item.Text.Replace("&", ""), new System.Windows.Rect(item.Bounds.X / scale, item.Bounds.Y / scale, item.Bounds.Width / scale, item.Bounds.Height / scale));
        var edge = MenuPalette.Current().Border;
        using var main = Capture(menu.Handle, crop: false);
        menu.Close();
        Pump(() => false, 100);
        host.Close();

        var done = Compose.Finish(Compose.FromGdi(main, scale), scale, Compose.MenuRadius,
            System.Windows.Media.Color.FromRgb(edge.R, edge.G, edge.B), shadow && _docs);
        Compose.SavePng(done, Path.Combine(_out, file));
        Console.WriteLine($"{file}  {done.PixelWidth}x{done.PixelHeight}");
        _lastScale = scale;
        return items;
    }

    static double _lastScale = 1;

    /// <summary>--wpf: the right-click menu in each theme with an item hovered, and in high contrast (forced on).</summary>
    static void TrayMenuShots(World world)
    {
        var hc = ThemeService.HighContrast;
        try
        {
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                ThemeService.Apply(theme);
                TrayMenuImage(world, $"tray-menu-{(theme == AppTheme.Dark ? "dark" : "light")}.png", hover: true);
            }
            ThemeService.HighContrast = () => true;
            ThemeService.Apply(AppTheme.Light);
            TrayMenuImage(world, "tray-menu-hc.png", hover: true);
        }
        finally
        {
            ThemeService.HighContrast = hc;
            ThemeService.Refresh();
        }
    }

    static void IconStrip()
    {
        (string Picture, string Colour)[] icons =
        [
            ("code", "ocean"), ("rocket", "terracotta"), ("leaf", "forest"), ("cat", "plum"),
            ("coffee", "cocoa"), ("game", "indigo"), ("book", "teal"), ("heart", "rose"),
        ];
        const int size = 128, gap = 24, pad = 24;
        using var canvas = new Bitmap(pad * 2 + icons.Length * size + (icons.Length - 1) * gap, pad * 2 + size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.Transparent); // on GitHub's light or dark page, as the desktop shows them
            for (var i = 0; i < icons.Length; i++)
            {
                var color = ShortcutIcons.Colors.Single(c => c.Id == icons[i].Colour).Color;
                using var icon = ShortcutIcons.Thumbnail(icons[i].Picture, color, size);
                g.DrawImage(icon, pad + i * (size + gap), pad, size, size);
            }
        }
        Save(canvas, "shortcut-icons.png");
    }

    // ---------- WPF windows ----------

    // The docs pictures are rendered at 150%: sharp on a high-DPI screen, shown at the width the page gives them.
    static double[] WpfScales = [1.5];

    /// <summary>
    /// Shows <paramref name="w"/> off screen as the tray does (WpfHost.ShowModeless), runs <paramref name="setUp"/>,
    /// renders it at <paramref name="dpiScale"/> (1.0, 1.5 or 2.0: file, file@150, file@200) and closes it. Rendered with
    /// RenderTargetBitmap, which can't see the Mica or Acrylic material, so the window is shown on the plain bg token.
    /// It's the window's client area, title bar included for a FluentWindow, cut to Windows 11's corners with its edge
    /// (Compose.Finish); the docs add the shadow.
    /// </summary>
    static void ShootWpf(System.Windows.Window w, string file, Action setUp, double dpiScale)
    {
        ShowOffScreen(w);
        setUp();
        Pump(() => false, 400);
        var done = Compose.Finish(Compose.RenderWindow(w, dpiScale), dpiScale, Compose.WindowRadius, Compose.WindowEdge(ThemeService.IsDark), shadow: _docs);
        var name = _docs ? DocName(file)
            : dpiScale == 1.0 ? file
            : Path.GetFileNameWithoutExtension(file) + "@" + (int)Math.Round(dpiScale * 100) + Path.GetExtension(file);
        Compose.SavePng(done, Path.Combine(_out, name));
        Console.WriteLine($"{name}  {done.PixelWidth}x{done.PixelHeight}");
        w.Close();
        Pump(() => false, 100);
    }

    /// <summary>Shows <paramref name="w"/> off screen as the tray does (WpfHost.ShowModeless), not activated, and lets it paint.</summary>
    static void ShowOffScreen(System.Windows.Window w)
    {
        UseWpfContext();
        w.ShowInTaskbar = false;
        w.ShowActivated = false;
        w.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
        w.Left = -20000;
        w.Top = -20000;
        WpfHost.ShowModeless(w, Backdrop.None);
        Pump(() => false, 300);
    }

    /// <summary>
    /// Await continuations come back on the WPF thread, as in the tray: a page's background work (the Folders page's
    /// folder checks, the Conversations list) resumes there and updates the page before the picture is taken. Set
    /// before every WPF picture, since a WinForms control made in between (the tray menu) installs its own context.
    /// </summary>
    static void UseWpfContext()
    {
        WpfHost.EnsureStarted();
        if (SynchronizationContext.Current is System.Windows.Threading.DispatcherSynchronizationContext) return;
        SynchronizationContext.SetSynchronizationContext(
            new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
    }

    /// <summary>The docs' name for a picture: the light one has no suffix, the dark one keeps "-dark".</summary>
    static string DocName(string file)
    {
        var stem = Path.GetFileNameWithoutExtension(file);
        if (stem.EndsWith("-light")) stem = stem[..^"-light".Length];
        stem = stem.Replace("main-account", "main-window").Replace("flyout", "tray-flyout");
        return stem + ".png";
    }

    // ---------- capture ----------

    static Bitmap Capture(IntPtr hwnd, bool crop)
    {
        // Square corners, as in the other screenshots (Windows 11 would otherwise leave dark corner pixels).
        var pref = DWMWCP_DONOTROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, sizeof(int));
        GetWindowRect(hwnd, out var wr);
        using var full = new Bitmap(wr.Right - wr.Left, wr.Bottom - wr.Top, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(full))
        {
            var hdc = g.GetHdc();
            try
            {
                if (!PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT)) throw new InvalidOperationException("PrintWindow failed.");
            }
            finally { g.ReleaseHdc(hdc); }
        }
        var visible = new Rectangle(0, 0, full.Width, full.Height);
        if (crop && DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var fr, Marshal.SizeOf<RECT>()) == 0)
            visible = Rectangle.Intersect(visible, new Rectangle(fr.Left - wr.Left, fr.Top - wr.Top, fr.Right - fr.Left, fr.Bottom - fr.Top));
        var bmp = full.Clone(visible, PixelFormat.Format24bppRgb);
        return bmp;
    }

    static void Save(Bitmap bmp, string file)
    {
        var path = Path.Combine(_out, file);
        bmp.Save(path, ImageFormat.Png);
        Console.WriteLine($"{file}  {bmp.Width}x{bmp.Height}");
    }

    static int Scale(int v)
    {
        using var g = Graphics.FromHwnd(IntPtr.Zero);
        return (int)Math.Round(v * g.DpiX / 96);
    }

    /// <summary>Runs the message loop until <paramref name="done"/> or the time is up.</summary>
    static void Pump(Func<bool> done, int ms)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            Application.DoEvents();
            if (done()) return;
            Thread.Sleep(15);
        }
    }

    const int PW_RENDERFULLCONTENT = 2, DWMWA_EXTENDED_FRAME_BOUNDS = 9,
        DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_DONOTROUND = 1;
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, int flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RECT value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
}

/// <summary>The sample profiles, usage cache and sessions, all under the temp home.</summary>
sealed class World
{
    public required ProfileManager Pm { get; init; }
    public required UsageView Usage { get; init; }

    public static World Create(ClauderooPaths paths)
    {
        Directory.CreateDirectory(paths.DefaultHomeDir);
        // The home profile's account line; no credentials file is needed (usage comes from the cache below).
        File.WriteAllText(paths.DefaultHomeJson, $$"""{ "oauthAccount": { "emailAddress": "someone@example.com" } }""");

        var pm = new ProfileManager(paths, new MemoryEnv(), () => DateTime.Now, new MemorySecrets(), new SampleGcloud(),
            new SampleMachineEnv(), new PendingIam(), new PendingClaude())
        {
            HelperExe = Path.Combine(paths.UserProfile, "AppData", "Local", "clauderoo", "clauderoo.exe"),
        };
        pm.Init("personal");
        foreach (var n in new[] { "work", "ci", "api" }) pm.Add(n);
        pm.SetProvider("work", Providers.Vertex, new VertexSettings
        {
            Project = "my-gcp-project", Region = "europe-west1",
            SonnetModel = "claude-sonnet-5-5", OpusModel = "claude-opus-5-5", HaikuModel = "claude-haiku-5-5",
        });
        pm.SetProvider("ci", Providers.Token, token: "sk-ant-oat01-sample-not-a-real-token");
        pm.SetProvider("api", Providers.ApiKey, apiKey: "sk-ant-api03-sample-not-a-real-key");
        pm.Map("work", @"C:\src\company");
        ConfigStore.Update(paths, c => c.AutoSwitch = new AutoSwitchSettings { Enabled = true, Threshold = 90, Order = ["personal", "work"] });

        // Usage, from a sample cache (never the API).
        var now = DateTimeOffset.Now;
        var at = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, now.Offset);
        var fiveHour = at.AddMinutes(Math.Min(180, (int)(at.Date.AddDays(1) - at).TotalMinutes - 1));
        var cache = new UsageCache(paths);
        cache.Put(new UsageReading("personal", at, "max",
        [
            new UsageWindow("5h", 42, fiveHour), new UsageWindow("7d", 63, at.AddDays(2)), new UsageWindow("Opus", 18, at.AddDays(4)),
        ]));
        var usage = new UsageView();
        usage.Seed(cache.Load());

        // One running session of personal: this process (alive, with a known start time).
        pm.Sessions.Record("personal", Process.GetCurrentProcess());
        return new World { Pm = pm, Usage = usage };
    }
}

// ---------- seams: nothing reaches the user's environment, the network, gcloud or claude ----------

sealed class MemoryEnv : IEnvStore
{
    readonly Dictionary<string, string> _user = new(StringComparer.OrdinalIgnoreCase);
    public string? GetProcess(string name) => null;
    public string? GetUser(string name) => _user.GetValueOrDefault(name);
    public void SetUser(string name, string? value) { if (value == null) _user.Remove(name); else _user[name] = value; }
}

sealed class MemorySecrets : ISecretStore
{
    readonly Dictionary<string, string> _s = new(StringComparer.OrdinalIgnoreCase);
    public void Save(string profileDir, string secret) => _s[profileDir] = secret;
    public string? Load(string profileDir) => _s.GetValueOrDefault(profileDir);
    public void Delete(string profileDir) => _s.Remove(profileDir);
    public bool Exists(string profileDir) => _s.ContainsKey(profileDir);
    public DateTimeOffset? SavedAt(string profileDir) => null;
}

/// <summary>gcloud "installed" and signed in (a made-up token); never runs anything.</summary>
sealed class SampleGcloud : IGcloud
{
    public string? Find() => @"C:\Program Files\Google\Cloud SDK\google-cloud-sdk\bin\gcloud.cmd";
    public (int exit, string stdout, string stderr) Run(params string[] args) => (0, "ya29.sample-not-a-real-token\n", "");
}

sealed class SampleMachineEnv : IMachineEnv
{
    static readonly Dictionary<string, string> None = new();
    public IReadOnlyDictionary<string, string> User() => None;
    public IReadOnlyDictionary<string, string> Machine() => None;
    public string? Process(string name) => null;
}

/// <summary>The IAM test never answers (until cancelled): the screenshot shows it still checking.</summary>
sealed class PendingIam : IIamTester
{
    public async Task<(bool? allowed, string? error)> HasPermissionAsync(string project, string token, string permission, CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct);
        return (true, null);
    }
}

/// <summary>Claude Code "installed"; each model probe keeps running until cancelled.</summary>
sealed class PendingClaude : IClaudeRunner
{
    public string? Find() => @"C:\Users\you\.local\bin\claude.exe";
    public Task<(int exit, string stdout, string stderr)> RunAsync(string claudePath, IReadOnlyList<string> args, string configDir,
        TimeSpan timeout, CancellationToken ct, IReadOnlyDictionary<string, string> extraEnv) => RunAsync(claudePath, args, configDir, timeout, ct);
    public async Task<(int exit, string stdout, string stderr)> RunAsync(string claudePath, IReadOnlyList<string> args, string configDir,
        TimeSpan timeout, CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct);
        return (0, "OK", "");
    }
}
