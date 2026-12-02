using System.Runtime.ExceptionServices;
using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

/// <summary>Quitting the tray: its context is disposed by Application.Run, and a second Dispose must not throw.</summary>
public class TrayExitTests
{
    [Fact]
    public void UsagePoller_DisposeTwice_DoesNotThrow()
    {
        using var home = new TempHome();
        var poller = new UsagePoller((_, _) => Task.FromResult<UsageResult>(new UsageResult.NotSignedIn()),
            new UsageCache(home.Paths), () => DateTimeOffset.UtcNow);
        poller.Start();
        poller.Dispose();
        poller.Dispose(); // threw ObjectDisposedException (Cancel on a disposed token source)
    }

    [Fact]
    public void ApplicationRun_DisposesTheContext_WhenItsThreadExits()
    {
        // Why Program.Main has no `using` around the TrayContext: Run already disposes it.
        var disposed = 0;
        OnSta(() =>
        {
            var context = new CountingContext(() => disposed++);
            var timer = new System.Windows.Forms.Timer { Interval = 10 };
            timer.Tick += (_, _) => { timer.Stop(); timer.Dispose(); context.ExitThread(); };
            timer.Start();
            Application.Run(context);
        });
        Assert.Equal(1, disposed);
    }

    private sealed class CountingContext(Action onDispose) : ApplicationContext
    {
        protected override void Dispose(bool disposing)
        {
            if (disposing) onDispose();
            base.Dispose(disposing);
        }
    }

    private static void OnSta(Action body)
    {
        ExceptionDispatchInfo? error = null;
        var t = new Thread(() =>
        {
            try { body(); }
            catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        Assert.True(t.Join(TimeSpan.FromSeconds(30)), "the message loop didn't end");
        error?.Throw();
    }
}
