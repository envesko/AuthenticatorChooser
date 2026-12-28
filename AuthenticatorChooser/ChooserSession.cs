using System.Diagnostics;

namespace AuthenticatorChooser;

// One job per window. Each job owns its cancellation source until its worker exits.
// Resuming accepts new windows only, even when a previous UIA call is still returning.
internal sealed class ChooserSession(Func<bool> shiftDown, Func<bool> altTabActive, Action<Exception> report) : IDisposable {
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

    public async Task RunAsync(nint handle, Func<CancellationToken, Task> work) {
        CancellationTokenSource job;
        lock (gate) {
            if (disposed || paused || jobs.ContainsKey(handle)) return;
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

    public async Task<T?> WaitAsync<T>(Func<T?> find, TimeSpan timeout, CancellationToken token,
        Func<T?, bool>? finished = null) where T : class {
        long start = Stopwatch.GetTimestamp();
        do {
            Check(token);
            T? found = find();
            Check(token);
            TimeSpan left = timeout - Stopwatch.GetElapsedTime(start);
            if (left <= TimeSpan.Zero) return null;
            if (finished?.Invoke(found) ?? (found != null)) return found;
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
        if (match == null || !verify(match)) return;
        Check(token);
        show(match);
    }

    public async Task ChooseWhenStableAsync(Func<Picker?> read, ChooserOptions options, TimeSpan timeout, CancellationToken token) {
        Picker? previous = null;
        int consecutive = 0;

        bool Finished(Picker? current) {
            // Null means the original dialog is gone. An incomplete list can still load.
            if (current == null || (!options.PreferKey && current.Rows.Length > 2)) return true;
            if (!current.CanChoose(options)) {
                previous = null;
                return false;
            }
            consecutive = current.SameRows(previous) ? consecutive + 1 : 1;
            previous = current;
            return consecutive >= 4; // Three 100 ms polling intervals for late providers.
        }

        var stable = await WaitAsync(read, timeout, token, Finished);
        if (stable?.CanChoose(options) == true) Choose(read, options, token, stable);
    }

    // Only observations are retried. Each effect uses a fresh read and the job's own
    // cancellation token, without waiting behind a different window's UIA call.
    public void Choose(Func<Picker?> read, ChooserOptions options, CancellationToken token, Picker? stable = null) {
        Check(token);
        if (read() is not { Select: { } select } picker || !picker.CanChoose(options) ||
            (stable != null && !picker.SameRows(stable))) return;
        Check(token);
        select();

        // Only the old sign-in picker needs Next. Windows can replace the content
        // or the user can change selection without closing the window.
        if (picker.Kind != PickerKind.LegacySignIn) return;
        Check(token);
        if (read() is { Next: { } next, IsKeySelected: { } isKeySelected } current && current.SameRows(picker)) {
            Check(token);
            // UIA can stall. Recheck Shift without another foreground lookup.
            if (!isKeySelected() || shiftDown()) return;
            token.ThrowIfCancellationRequested();
            next();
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
