using System.Diagnostics;

namespace AuthenticatorChooser;

internal enum PollStep { Finish, Delay, Yield }

// Each window gets its own observation history. A changed or incomplete list
// must settle at the normal cadence, even if the original pair comes back.
internal sealed class PickerStability(ChooserOptions options) {
    private Picker? previous;
    private int consecutive;
    private bool fast = options.FastSignIn;

    public PollStep Observe(Picker? current) {
        if (current == null || (!options.PreferKey && current.Rows.Length > 2)) return PollStep.Finish;
        if (current is not { Kind: PickerKind.SignIn, Rows: [Choice.Phone, Choice.Key], Select: not null }) fast = false;
        if (!current.CanChoose(options)) {
            previous = null;
            return PollStep.Delay;
        }
        consecutive = current.SameRows(previous) ? consecutive + 1 : 1;
        previous = current;
        if (consecutive >= 4) return PollStep.Finish;
        return fast ? PollStep.Yield : PollStep.Delay;
    }
}

// One job per window. Each job owns its cancellation source until its worker exits.
// Resuming accepts new windows only, even when a previous UIA call is still returning.
internal sealed class ChooserSession(Func<bool> shiftDown, Func<bool> altTabActive, Action<Exception> report) : IDisposable {
    private readonly Lock gate = new();
    private readonly Dictionary<nint, CancellationTokenSource> jobs = [];
    private int inFlight;
    private TaskCompletionSource? drained;
    private bool pauseRequested;
    private bool disposed;

    public bool Paused {
        get { lock (gate) return pauseRequested && inFlight == 0; }
    }

    // Close admission immediately. Only effects already admitted can delay acknowledgement.
    public Task PauseAsync() {
        lock (gate) {
            if (!pauseRequested) {
                pauseRequested = true;
                if (inFlight != 0) drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
                CancelJobs();
            }
            return drained?.Task ?? Task.CompletedTask;
        }
    }

    public bool TryResume() {
        lock (gate) {
            if (disposed || !pauseRequested || inFlight != 0) return false;
            pauseRequested = false;
            drained = null;
            return true;
        }
    }

    public async Task RunAsync(nint handle, Func<CancellationToken, Task> work) {
        CancellationTokenSource job;
        lock (gate) {
            if (disposed || pauseRequested || jobs.ContainsKey(handle)) return;
            job = new CancellationTokenSource();
            jobs.Add(handle, job);
        }

        // Capture Shift at dispatch as well as on the worker. No Windows calls under gate.
        try {
            Check(job.Token);
            await Task.Run(() => {
                Check(job.Token);
                return work(job.Token);
            }).ConfigureAwait(false);
        } catch (OperationCanceledException ex) when (job.IsCancellationRequested || ex.CancellationToken == job.Token) {
            // Paused, exiting or bypassed with Shift.
        } catch (Exception ex) when (ex is not OutOfMemoryException) {
            report(ex);
        } finally {
            lock (gate) {
                if (jobs.GetValueOrDefault(handle) == job) jobs.Remove(handle);
                job.Dispose();
            }
        }
    }

    private void Check(CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (shiftDown() || altTabActive()) throw new OperationCanceledException(token);
        // Pause can cancel the job while the foreground or Shift check is in progress.
        token.ThrowIfCancellationRequested();
    }

    private void Dispatch(CancellationToken token, Action effect) {
        lock (gate) {
            if (disposed || pauseRequested || token.IsCancellationRequested) throw new OperationCanceledException(token);
            inFlight++;
        }

        try {
            // Keep the last Shift and cancellation checks after admission. In particular,
            // do not repeat the foreground lookup after the live key selection query.
            if (shiftDown()) throw new OperationCanceledException(token);
            token.ThrowIfCancellationRequested();
            effect();
        } finally {
            lock (gate) {
                if (--inFlight == 0) drained?.TrySetResult();
            }
        }
    }

    // Only initial viewer/title discovery gets short retries. Row settling has its own policy.
    internal static int RetryDelayMilliseconds(bool fastDetection, int retry) =>
        fastDetection && retry < 3 ? 15 : 100;

    public async Task<T?> WaitAsync<T>(Func<T?> find, TimeSpan timeout, CancellationToken token,
        Func<T?, PollStep>? observe = null, bool fastDetection = false) where T : class {
        long start = Stopwatch.GetTimestamp();
        int retry = 0;
        do {
            Check(token);
            T? found = find();
            Check(token);
            TimeSpan left = timeout - Stopwatch.GetElapsedTime(start);
            if (left <= TimeSpan.Zero) return null;
            var step = observe?.Invoke(found) ?? (found == null ? PollStep.Delay : PollStep.Finish);
            if (step == PollStep.Finish) return found;
            if (step == PollStep.Yield) {
                await Task.Yield();
            } else {
                int delay = RetryDelayMilliseconds(fastDetection && observe == null, retry++);
                await Task.Delay((int)Math.Min(delay, Math.Ceiling(left.TotalMilliseconds)), token);
            }
        } while (Stopwatch.GetElapsedTime(start) < timeout);
        return null;
    }

    // A user request applies to exactly one verified window. Recheck it after enumeration.
    public void RequestForeground<T>(IEnumerable<T> windows, Func<T, bool> verify, Action<T> show, CancellationToken token) where T : class {
        T? match = null;
        foreach (var window in windows) {
            Check(token);
            if (!verify(window)) continue;
            if (match != null) return;
            match = window;
        }
        Check(token);
        if (match == null || !verify(match)) return;
        Check(token);
        Dispatch(token, () => show(match));
    }

    public async Task ChooseWhenStableAsync(Func<Picker?> read, ChooserOptions options, TimeSpan timeout, CancellationToken token) {
        var stability = new PickerStability(options);
        var stable = await WaitAsync(read, timeout, token, stability.Observe);
        if (stable?.CanChoose(options) == true) Choose(read, options, token, stable);
    }

    // Only observations are retried. Each effect uses a fresh read and the job's own
    // cancellation token, without waiting behind a different window's UIA call.
    public void Choose(Func<Picker?> read, ChooserOptions options, CancellationToken token, Picker? stable = null) {
        Check(token);
        if (read() is not { Select: { } select } picker || !picker.CanChoose(options) ||
            (stable != null && !picker.SameRows(stable))) return;
        Check(token);
        Dispatch(token, select);

        // Only the old sign-in picker needs Next. Windows can replace the content
        // or the user can change selection without closing the window.
        if (picker.Kind != PickerKind.LegacySignIn) return;
        Check(token);
        if (read() is { Next: { } next, IsKeySelected: { } isKeySelected } current && current.SameRows(picker)) {
            Check(token);
            if (isKeySelected()) Dispatch(token, next);
        }
    }

    private void CancelJobs() {
        foreach (var job in jobs.Values) job.Cancel();
        jobs.Clear();
    }

    public void Dispose() {
        lock (gate) {
            disposed = true;
            CancelJobs();
        }
    }
}
