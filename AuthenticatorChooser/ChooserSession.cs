using System.Diagnostics;

namespace AuthenticatorChooser;

// One job per window. Each job owns its cancellation source until its worker exits.
// Resuming accepts new windows only, even when a previous UIA call is still returning.
internal sealed class ChooserSession(Func<bool> bypass, Action<Exception> report) : IDisposable {
    private readonly Lock gate = new();
    private readonly Dictionary<nint, CancellationTokenSource> jobs = [];
    private bool paused;
    private bool disposed;

    public bool Paused {
        get { lock (gate) return paused; }
        set {
            lock (gate) {
                paused = value;
                if (paused) CancelJobs();
            }
        }
    }

    public Task RunAsync(nint handle, Func<CancellationToken, Task> work) {
        lock (gate) {
            if (disposed || paused || jobs.ContainsKey(handle) || bypass()) return Task.CompletedTask;
            var job = new CancellationTokenSource();
            jobs.Add(handle, job);
            return Task.Run(async () => {
                try {
                    Check(job.Token);
                    await work(job.Token);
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
            });
        }
    }

    public void Check(CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (bypass()) throw new OperationCanceledException(token);
    }

    // Serialize only the final action with Pause and Exit. Never hold the gate during a retry.
    private void Act(CancellationToken token, Action action) {
        lock (gate) {
            if (paused || disposed) return;
            Check(token);
            action();
        }
    }

    public async Task<T?> WaitAsync<T>(Func<T?> find, TimeSpan timeout, CancellationToken token) where T : class {
        long start = Stopwatch.GetTimestamp();
        do {
            Check(token);
            T? found = find();
            Check(token);
            TimeSpan left = timeout - Stopwatch.GetElapsedTime(start);
            if (left <= TimeSpan.Zero) return null;
            if (found != null) return found;
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(100, left.TotalMilliseconds)), token);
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
        if (match != null && verify(match)) Act(token, () => show(match));
    }

    public void Choose(Func<Picker?> read, ChooserOptions options, CancellationToken token) {
        Check(token);
        if (read() is not { } picker) return;
        if (picker.Kind == PickerKind.SaveLocation && !options.ChooseSaveLocation) return;
        int key = picker.KeyIndex(options.PreferKey);
        if (key < 0) return;
        Act(token, picker.Select);

        // Only the old sign-in picker needs Next. Re-read after selection because Windows
        // can replace the content of the same window with a completely different step.
        if (picker.Kind != PickerKind.LegacySignIn) return;
        Check(token);
        if (read() is { Kind: PickerKind.LegacySignIn, Next: { } next } current &&
            current.Rows.SequenceEqual(picker.Rows)) {
            Act(token, next);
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
