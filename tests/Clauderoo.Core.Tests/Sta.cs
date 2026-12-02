using System.Runtime.ExceptionServices;
using System.Windows.Threading;
using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

/// <summary>
/// Runs test code on an STA thread, as WinForms and WPF need, and rethrows what it throws (assertions included).
/// <para>
/// <b>WPF window tests use <see cref="RunWpf"/></b>, inside <c>[Collection(WpfCollection.Name)]</c>:
/// <code>
/// [Collection(WpfCollection.Name)]
/// public class MyWindowTests
/// {
///     [Fact]
///     public void Opens() => Sta.RunWpf(() =>
///     {
///         ThemeService.Apply(AppTheme.Dark);
///         var w = new MyWindow(...);
///         WpfHost.ShowModeless(w);
///         Sta.DoEvents();                 // let layout, bindings and loaded handlers run
///         Assert.Equal(..., w.Something);
///         w.Close();                      // always close what the test opened
///     });
/// }
/// </code>
/// A WPF <c>Application</c> exists once per process and its resources (the theme dictionaries, tokens and styles)
/// belong to the thread that created it. So every WPF test runs on one shared, long-lived STA thread that owns the
/// Application (started by <see cref="WpfHost.EnsureStarted"/>) and runs a WPF dispatcher; <see cref="RunWpf"/>
/// hands the test body to that thread and waits. Tests that only need STA without the shared Application (plain
/// models, WinForms menus) use <see cref="Run"/>, which uses a fresh thread each time.
/// </para>
/// <para>
/// Shared state: the theme (<see cref="ThemeService.Setting"/>) carries over between tests, so a test that depends
/// on it applies the theme it wants first. Windows a test opens must be closed by that test.
/// </para>
/// </summary>
public static class Sta
{
    /// <summary>Runs <paramref name="body"/> on a fresh STA thread, waits, and rethrows its exception.</summary>
    public static void Run(Action body)
    {
        ExceptionDispatchInfo? error = null;
        var t = new Thread(() =>
        {
            try { body(); }
            catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        error?.Throw();
    }

    /// <summary>
    /// Runs <paramref name="body"/> on the shared WPF thread (the one that owns the WPF Application, created and
    /// started on first use), waits, and rethrows its exception.
    /// </summary>
    public static void RunWpf(Action body)
    {
        var dispatcher = WpfThread.Value;
        ExceptionDispatchInfo? error = null;
        dispatcher.Invoke(() =>
        {
            try { body(); }
            catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
        });
        error?.Throw();
    }

    /// <summary>
    /// On the WPF thread: runs everything queued on the dispatcher down to background priority (layout, render,
    /// bindings, Loaded), so a shown window is ready to be inspected.
    /// </summary>
    public static void DoEvents() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

    private static readonly Lazy<Dispatcher> WpfThread = new(StartWpfThread, LazyThreadSafetyMode.ExecutionAndPublication);

    private static Dispatcher StartWpfThread()
    {
        Dispatcher? dispatcher = null;
        ExceptionDispatchInfo? error = null;
        using var ready = new ManualResetEventSlim();
        var t = new Thread(() =>
        {
            try
            {
                dispatcher = Dispatcher.CurrentDispatcher;
                WpfHost.EnsureStarted();
            }
            catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
            finally { ready.Set(); }
            if (error == null) Dispatcher.Run(); // until the test process ends
        })
        {
            IsBackground = true, // never keeps the test host alive
            Name = "WPF tests",
        };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        ready.Wait();
        error?.Throw();
        return dispatcher!;
    }
}
