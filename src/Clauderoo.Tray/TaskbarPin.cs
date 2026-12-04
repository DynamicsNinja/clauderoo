using System.Diagnostics;
using System.Runtime.InteropServices;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>What became of a request to pin a shortcut to the taskbar.</summary>
internal enum PinOutcome { Pinned, Declined, NotAllowed, Unsupported, Failed }

/// <summary>
/// Pins one shortcut to the taskbar the supported way: Windows' TaskbarManager, which shows its own "Pin to taskbar?"
/// prompt, pins "the current app" (the process's AppUserModelID) and needs that app to have a Start menu entry. So the
/// tray writes the shortcut into the Start menu with the shortcut's own identity, runs <c>clauderoow.exe --pin</c>
/// (which takes that identity, comes to the foreground and asks), then removes the Start entry again: the taskbar keeps
/// its own copy of what it pinned. TaskbarManager is reached through COM rather than the Windows SDK projection, which
/// would add about 25 MB to the exe for one class.
/// </summary>
internal static class TaskbarPin
{
    public const string PinArgument = "--pin";

    // Taskbar pinning by desktop apps without a Limited Access token: Windows 11 builds 26100/26200.7705 and later.
    private static readonly Guid StaticsIid = new("db32ab74-de52-4fe6-b7b6-95ff9f8395df");          // ITaskbarManagerStatics
    private static readonly Guid DesktopSupportIid = new("cdfefd63-e879-4134-b9a7-8283f05f9480");   // ITaskbarManagerDesktopAppSupportStatics
    private static readonly Guid AsyncInfoIid = new("00000036-0000-0000-C000-000000000046");        // IAsyncInfo

    /// <summary>The Start entry needs a moment to be picked up before Windows will pin its app.</summary>
    internal static TimeSpan StartMenuSettle { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Tray side: pins the shortcut <paramref name="spec"/> with identity <paramref name="appId"/>. The Start entry is
    /// removed whatever happens. The process runner is a seam for tests.
    /// </summary>
    public static async Task<PinOutcome> PinAsync(ShortcutLocations at, string name, ShortcutSpec spec, string? iconPath,
        string appId, string trayExe, Func<string, IReadOnlyList<string>, Task<int>>? run = null)
    {
        var start = DesktopShortcut.PathFor(at.StartMenu, name);
        try
        {
            DesktopShortcut.Write(start, spec.Kind, spec.Profile, spec.Dir, trayExe, spec.StartClaude, iconPath, spec.Previous,
                spec.Terminal, spec.Shell, appId);
            await Task.Delay(StartMenuSettle);
            var code = await (run ?? RunHelper)(trayExe, [PinArgument, start]);
            return code switch
            {
                0 => PinOutcome.Pinned,
                1 => PinOutcome.Declined,
                3 => PinOutcome.NotAllowed,
                4 => PinOutcome.Unsupported,
                _ => PinOutcome.Failed,
            };
        }
        catch (ClauderooException e) { AppLog.Warn($"Pin to taskbar: {e.Message}"); return PinOutcome.Failed; }
        finally
        {
            try
            {
                File.Delete(start);
                if (Directory.Exists(at.StartMenu) && !Directory.EnumerateFileSystemEntries(at.StartMenu).Any()) Directory.Delete(at.StartMenu);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppLog.Warn($"Pin to taskbar: couldn't remove {start}: {e.Message}"); }
        }
    }

    private static async Task<int> RunHelper(string exe, IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        if (p is null) return 2;
        await p.WaitForExitAsync();
        return p.ExitCode;
    }

    /// <summary>What the outcome means, for the result line.</summary>
    public static string Describe(PinOutcome outcome, string name) => outcome switch
    {
        PinOutcome.Pinned => $"Pinned {name} to the taskbar.",
        PinOutcome.Declined => $"{name} wasn't pinned to the taskbar.",
        PinOutcome.NotAllowed => $"Windows didn't allow pinning {name} right now (it doesn't ask again straight after a No). Right-click it on the desktop to pin it.",
        PinOutcome.Unsupported => "This version of Windows doesn't let apps pin to the taskbar. Right-click the shortcut on the desktop to pin it.",
        _ => $"Couldn't pin {name} to the taskbar.",
    };

    // ---------- helper side: clauderoow.exe --pin <start .lnk> ----------

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    /// <summary>
    /// Runs in its own process: takes the shortcut's identity, shows a small window (the request needs the foreground)
    /// and asks Windows. Exit code 0 pinned, 1 declined, 3 not allowed now, 4 unsupported, 2 failed.
    /// </summary>
    public static int RunHelperProcess(string[] args)
    {
        if (args.Length != 2) return 2;
        string? appId;
        try { appId = DesktopShortcut.Read(args[1]).AppUserModelId; }
        catch (ClauderooException) { return 2; }
        if (string.IsNullOrEmpty(appId)) return 2;
        SetCurrentProcessExplicitAppUserModelID(appId);
        ApplicationConfiguration.Initialize();

        var name = Path.GetFileNameWithoutExtension(args[1]);
        var exit = 2;
        using var form = new Form
        {
            Text = "clauderoo", Width = 380, Height = 110, StartPosition = FormStartPosition.CenterScreen, TopMost = true,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = true,
        };
        form.Controls.Add(new Label
        {
            Text = $"Asking Windows to pin {name} to the taskbar…", Dock = DockStyle.Fill,
            TextAlign = System.Drawing.ContentAlignment.MiddleCenter,
        });
        form.Shown += async (_, _) =>
        {
            form.Activate();
            exit = await RequestAsync();
            form.Close();
        };
        Application.Run(form);
        return exit;
    }

    private static async Task<int> RequestAsync()
    {
        IntPtr statics = IntPtr.Zero, manager = IntPtr.Zero, op = IntPtr.Zero;
        try
        {
            statics = Factory(StaticsIid);
            if (statics == IntPtr.Zero || !Supports(DesktopSupportIid)) return 4;
            Check(Call<GetPtr>(statics, 6)(statics, out manager));                 // ITaskbarManagerStatics.GetDefault
            Check(Call<GetBool>(manager, 6)(manager, out var supported));          // get_IsSupported
            if (supported == 0) return 4;
            Check(Call<GetBool>(manager, 7)(manager, out var allowed));            // get_IsPinningAllowed
            if (allowed == 0) return 3;
            Check(Call<GetPtr>(manager, 10)(manager, out op));                     // RequestPinCurrentAppAsync
            return await ResultAsync(op) ? 0 : 1;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or EntryPointNotFoundException or DllNotFoundException)
        {
            AppLog.Warn($"Pin to taskbar: {e.Message}");
            return 2;
        }
        finally
        {
            foreach (var p in new[] { op, manager, statics }) if (p != IntPtr.Zero) Marshal.Release(p);
        }
    }

    // Polls the IAsyncOperation<bool> while the UI thread keeps pumping (Windows' prompt runs meanwhile).
    private static async Task<bool> ResultAsync(IntPtr op)
    {
        var iid = AsyncInfoIid;
        Check(Marshal.QueryInterface(op, in iid, out var info));
        try
        {
            while (true)
            {
                Check(Call<GetInt>(info, 7)(info, out var status));               // IAsyncInfo.get_Status
                if (status == 1) break;                                           // Completed
                if (status != 0) return false;                                    // Canceled or Error
                await Task.Delay(100);
            }
        }
        finally { Marshal.Release(info); }
        Check(Call<GetBool>(op, 8)(op, out var result));                           // IAsyncOperation<bool>.GetResults
        return result != 0;
    }

    private static IntPtr Factory(Guid iid)
    {
        const string cls = "Windows.UI.Shell.TaskbarManager";
        Check(WindowsCreateString(cls, cls.Length, out var hstring));
        try { return RoGetActivationFactory(hstring, ref iid, out var factory) == 0 ? factory : IntPtr.Zero; }
        finally { WindowsDeleteString(hstring); }
    }

    private static bool Supports(Guid iid)
    {
        var f = Factory(iid);
        if (f == IntPtr.Zero) return false;
        Marshal.Release(f);
        return true;
    }

    private static T Call<T>(IntPtr obj, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size));

    private static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetPtr(IntPtr self, out IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetBool(IntPtr self, out byte value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetInt(IntPtr self, out int value);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, int length, out IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);
}
