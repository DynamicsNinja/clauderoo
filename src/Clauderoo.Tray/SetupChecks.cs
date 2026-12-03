using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>A profile's last setup check: when, for which provider, its result, and its rows (a checklist check).</summary>
internal sealed record CheckRecord(DateTime At, string Provider, CheckStatus? Status, string Message, IReadOnlyList<CheckItem>? Items);

/// <summary>
/// The setup checks of the Account page, kept apart from the page (the shell makes a new page on every visit): the last
/// check of each profile, kept for the life of the tray process as the old window's LastChecks, and the one check that
/// runs at a time, which keeps running while the page is left and files its result under the profile it was started for.
/// <para>UI-free. A check reports back on the thread that started it (its <see cref="SynchronizationContext"/>), in
/// order: each live row, then the result; <see cref="Changed"/> is raised there after each.</para>
/// </summary>
internal sealed class SetupChecks
{
    /// <summary>The tray's own: what <see cref="ShellServices.Checks"/> is unless a test gives its own.</summary>
    public static SetupChecks Shared { get; } = new();

    private readonly Dictionary<string, CheckRecord> _records = new(StringComparer.OrdinalIgnoreCase);
    private int _seq;                       // bumped when a check is cancelled: its result is dropped
    private CancellationTokenSource? _cts;  // the running checklist check, if any
    private Task? _task;                    // its background task (completes once its claude process is killed)

    /// <summary>The time a record was made (tests set it).</summary>
    public Func<DateTime> Now { get; init; } = () => DateTime.Now;

    /// <summary>Raised (on the starting thread) when a check started, reported a row, finished or was stopped.</summary>
    public event Action? Changed;

    /// <summary>The profile a check is running for (one at a time); null when none runs.</summary>
    public string? RunningFor { get; private set; }

    /// <summary>The provider the running checklist check (Vertex, live check) is for.</summary>
    public string? RunningProvider { get; private set; }

    /// <summary>The running checklist check's rows so far (null for the plain check).</summary>
    public CheckProgressModel? Progress { get; private set; }

    /// <summary>The profile's last check, any provider.</summary>
    public CheckRecord? Last(string name) => _records.GetValueOrDefault(name);

    /// <summary>The profile's last check, if it was made for <paramref name="provider"/> (the one it uses, or shows).</summary>
    public CheckRecord? RecordFor(string name, string provider) =>
        _records.TryGetValue(name, out var r) && r.Provider == provider ? r : null;

    /// <summary>The sidebar's badge (<see cref="ShellServices.LastCheck"/>): the check made for the provider in use.</summary>
    public ShellCheck? Badge(ProfileInfo info) =>
        info.IsHome || RecordFor(info.Name, info.Provider) is not { } r ? null
            : new ShellCheck(r.Status, r.Status == CheckStatus.Ok ? When(r.At) : "");

    /// <summary>"14:05" today, else "3 Dec 14:05", as the old window.</summary>
    public static string When(DateTime at) => at.Date == DateTime.Today ? at.ToString("HH:mm") : at.ToString("d MMM HH:mm");

    /// <summary>
    /// The plain check (<see cref="ProfileManager.Check"/>), off the UI thread. Its result is filed under
    /// <paramref name="name"/>; <paramref name="finished"/> runs after it (on the starting thread).
    /// </summary>
    public void StartPlain(string name, string provider, Func<CheckResult> check, Action? finished = null)
    {
        if (RunningFor != null) return;
        var seq = _seq;
        var post = Poster();
        RunningFor = name;
        RunningProvider = provider;
        Progress = null;
        Changed?.Invoke();
        Task.Run(() =>
        {
            CheckResult result;
            try { result = check(); }
            catch (Exception e) { result = new CheckResult(false, e.Message); }
            post(() =>
            {
                if (seq != _seq) return; // cancelled (profile renamed or removed, window closing)
                _records[name] = new CheckRecord(Now(), provider,
                    !result.Ok ? CheckStatus.Fail : result.Warning != null ? CheckStatus.Warn : result.Verified ? CheckStatus.Ok : null,
                    SignInWords(result.Message), null);
                Finish(name, finished);
            });
        });
    }

    /// <summary>
    /// A checklist check: Vertex's full setup (gcloud, sign-in, IAM, leftover vars, a tiny prompt per model), or the live
    /// check of a key or token. Rows fill in as reported; the result is filed under the profile and provider.
    /// </summary>
    public void StartChecklist(string name, string provider,
        Func<CancellationToken, IProgress<CheckItem>, Task<IReadOnlyList<CheckItem>>> run, Action? finished = null)
    {
        if (RunningFor != null) return;
        var seq = _seq;
        var post = Poster();
        RunningProvider = provider;
        var cts = _cts = new CancellationTokenSource();
        var ct = cts.Token;
        var live = Progress = new CheckProgressModel();
        // Each row fills in as its check finishes; posted through the same queue as the final result, so in order.
        var progress = new PostedProgress(post, item =>
        {
            if (seq != _seq) return; // cancelled
            live.Apply(item);
            Changed?.Invoke();
        });
        RunningFor = name;
        Changed?.Invoke();
        _task = Task.Run(async () =>
        {
            IReadOnlyList<CheckItem>? items = null;
            string? error = null;
            try { items = await run(ct, progress).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception e) { error = e.Message; }
            post(() =>
            {
                // The CTS is only touched on the starting thread, so cancelling and disposing never race.
                if (_cts == cts) _cts = null;
                cts.Dispose();
                if (seq != _seq) return; // cancelled: drop the result
                if (Progress == live) Progress = null;
                if (items != null) _records[name] = Summarise(items, provider, Now());
                else if (error != null) _records[name] = new CheckRecord(Now(), provider, CheckStatus.Fail, error, null);
                Finish(name, finished);
            });
        });
    }

    private void Finish(string name, Action? finished)
    {
        if (RunningFor == name) RunningFor = null;
        Changed?.Invoke();
        finished?.Invoke();
    }

    /// <summary>
    /// Cancels a check running for <paramref name="name"/> and waits (at most ~3 s) for its task to end; on cancellation
    /// the claude runner kills its process tree before the task completes, so the profile folder is released. Called
    /// before Rename and Remove move the folder (<see cref="ShellServices.BeforeProfileMoves"/>).
    /// </summary>
    public void StopAndWait(string name)
    {
        if (!string.Equals(RunningFor, name, StringComparison.OrdinalIgnoreCase)) return;
        var running = _cts != null ? _task : null;
        _seq++;
        _cts?.CancelAsync(); // callbacks run off the UI thread
        _cts = null;
        Progress?.Cancel(); // rows still waiting read "Cancelled", never stuck on "Checking…"
        RunningFor = null;
        Changed?.Invoke();
        if (running == null) return;
        // The task never needs the starting thread to finish (ConfigureAwait(false); results are posted).
        try { running.Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException) { /* the task catches its own exceptions; nothing to report */ }
    }

    /// <summary>Stops a running check without waiting (the window is going away).</summary>
    public void Abort()
    {
        _seq++;
        _cts?.CancelAsync();
        _cts = null;
        Progress?.Cancel();
        RunningFor = null;
    }

    /// <summary>A rename succeeded: the record moves to the new name (<see cref="ShellServices.AfterProfileRenamed"/>).</summary>
    public void Rename(string oldName, string newName)
    {
        if (!_records.Remove(oldName, out var rec)) return;
        _records[newName] = rec;
        Changed?.Invoke();
    }

    /// <summary>A profile was removed: its record goes too (<see cref="ShellServices.AfterProfileRemoved"/>).</summary>
    public void Forget(string name)
    {
        if (_records.Remove(name)) Changed?.Invoke();
    }

    /// <summary>A checklist's result: problems, then warnings, else "Setup looks good." (the old window's words).</summary>
    public static CheckRecord Summarise(IReadOnlyList<CheckItem> items, string provider, DateTime at)
    {
        var fails = items.Count(i => i.Status == CheckStatus.Fail);
        var warns = items.Count(i => i.Status == CheckStatus.Warn);
        var (status, message) =
            fails > 0 ? (CheckStatus.Fail, fails == 1 ? "1 problem found." : $"{fails} problems found.")
            : warns > 0 ? (CheckStatus.Warn, warns == 1 ? "Works, with 1 warning." : $"Works, with {warns} warnings.")
            : (CheckStatus.Ok, "Setup looks good.");
        return new CheckRecord(at, provider, status, message, items);
    }

    /// <summary>Core's login check says "logged in"; the window says "signed in" everywhere.</summary>
    public static string SignInWords(string s) =>
        s.Replace("Not logged in", "Not signed in").Replace("Logged in", "Signed in").Replace("logged in", "signed in");

    // Posts to the starting thread's context (FIFO), or runs inline where there is none.
    private static Action<Action> Poster()
    {
        var ctx = SynchronizationContext.Current;
        return ctx == null ? a => a() : a => ctx.Post(_ => a(), null);
    }

    private sealed class PostedProgress(Action<Action> post, Action<CheckItem> apply) : IProgress<CheckItem>
    {
        public void Report(CheckItem value) => post(() => apply(value));
    }
}
