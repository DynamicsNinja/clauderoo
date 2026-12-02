namespace Clauderoo.Tray;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // The scheduled auto-switch task (cr auto --schedule on): run `clauderoo auto --once` without a console window.
        if (args.Length == 1 && string.Equals(args[0], Clauderoo.Core.AutoSchedule.TrayArgument, StringComparison.OrdinalIgnoreCase))
            return HiddenAutoOnce.Run();

        // A desktop shortcut: `--launch terminal|code <profile> <dir>`. Before the mutex, so it works with or without a running tray.
        if (args.Length > 0 && string.Equals(args[0], Clauderoo.Core.DesktopShortcut.LaunchArgument, StringComparison.OrdinalIgnoreCase))
        {
            ApplicationConfiguration.Initialize();
            return ShortcutLaunch.RunHidden(args);
        }

        var manage = args.Any(a => string.Equals(a, "--manage", StringComparison.OrdinalIgnoreCase));

        var restarted = args.Any(a => string.Equals(a, Clauderoo.Core.TrayInstance.RestartedArgument, StringComparison.OrdinalIgnoreCase));

        using var mutex = new Mutex(true, Clauderoo.Core.TrayInstance.MutexName, out var createdNew);
        // After an update the old tray starts this one and then exits: wait for it to let go instead of giving up.
        if (!createdNew && restarted && WaitFor(mutex, TimeSpan.FromMinutes(10))) createdNew = true;
        if (!createdNew)
        {
            // The tray is already running: ask it to open the Profiles window.
            if (manage) ManageSignal.Send();
            return 0;
        }

        Clauderoo.Core.AppLog.Start(Clauderoo.Core.ClauderooPaths.ForCurrentUser(), "tray");
        ApplicationConfiguration.Initialize();
        StartWpf();
        using var context = new TrayContext(openProfiles: manage);
        Application.Run(context);
        return 0;
    }

    /// <summary>
    /// The WPF side (see WpfHost), on this thread, in the saved theme. A failure is logged and the tray carries on:
    /// the WinForms windows don't need it.
    /// </summary>
    private static void StartWpf()
    {
        string? theme = null;
        try { theme = Clauderoo.Core.ConfigStore.Load(Clauderoo.Core.ClauderooPaths.ForCurrentUser())?.Theme; }
        catch (Exception e) when (e is Clauderoo.Core.ClauderooException or IOException or UnauthorizedAccessException) { /* System */ }
        try
        {
            ThemeService.Apply(ThemeService.Parse(theme));
            WpfHost.EnsureStarted();
        }
        catch (Exception e) { Clauderoo.Core.AppLog.Warn($"Tray: starting WPF failed: {e.GetType().Name}: {e.Message}"); }
    }

    private static bool WaitFor(Mutex mutex, TimeSpan timeout)
    {
        try { return mutex.WaitOne(timeout); }
        catch (AbandonedMutexException) { return true; } // the old tray exited without releasing it: ours now
    }
}

/// <summary>Runs clauderoo.exe (next to this exe) as `auto --once` with no window and returns its exit code.</summary>
internal static class HiddenAutoOnce
{
    public static int Run()
    {
        var cli = Path.Combine(AppContext.BaseDirectory, "clauderoo.exe");
        if (!File.Exists(cli)) return 1;
        var psi = new System.Diagnostics.ProcessStartInfo(cli)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetTempPath(),
        };
        psi.ArgumentList.Add("auto");
        psi.ArgumentList.Add("--once");
        try
        {
            using var p = System.Diagnostics.Process.Start(psi);
            if (p == null) return 1;
            // Drained so the child never blocks on a full pipe; the result is its exit code (Task Scheduler's Last Run Result).
            var o = p.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(TimeSpan.FromMinutes(5)))
            {
                try { p.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                return 1;
            }
            Task.WaitAll(o, e);
            return p.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception) { return 1; }
    }
}
