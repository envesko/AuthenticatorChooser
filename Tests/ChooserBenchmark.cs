using AuthenticatorChooser;
using System.Diagnostics;

// Synthetic dispatch-to-selection latency. No Windows UIA, browser or device access.
internal static class ChooserBenchmark {
    public static async Task RunAsync(ChooserOptions options) {
        const int warmups = 3, samples = 15;
        using var session = new ChooserSession(() => false, () => false, ex => throw ex);
        Console.WriteLine($"{options.StartupArguments} ({warmups} warmups, {samples} samples per case)");
        foreach (string scenario in new[] { "ready", "viewer at 25 ms", "title at 25 ms", "key at 25 ms" }) {
            double[] times = new double[samples];
            for (int i = -warmups; i < samples; i++) {
                int reads = 0, selections = 0;
                double elapsed = 0;
                long start = Stopwatch.GetTimestamp();
                await session.RunAsync(1, async token => {
                    bool Loading() => Stopwatch.GetElapsedTime(start).TotalMilliseconds < 25;
                    var viewer = await session.WaitAsync(() => scenario == "viewer at 25 ms" && Loading() ? null : "viewer",
                        TimeSpan.FromSeconds(5), token, fastDetection: options.FastSignIn);
                    if (viewer == null) throw new InvalidOperationException("Missing viewer");
                    var title = await session.WaitAsync(() => scenario == "title at 25 ms" && Loading() ? null : "title",
                        TimeSpan.FromSeconds(5), token, fastDetection: options.FastSignIn);
                    if (title == null) throw new InvalidOperationException("Missing title");
                    await session.ChooseWhenStableAsync(() => {
                        if (scenario == "key at 25 ms" && Loading()) return new Picker(PickerKind.SignIn, [Choice.Phone]);
                        reads++;
                        return new Picker(PickerKind.SignIn, [Choice.Phone, Choice.Key], () => {
                            elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                            selections++;
                        });
                    }, options, TimeSpan.FromSeconds(3), token);
                });
                if (reads != 5 || selections != 1) throw new InvalidOperationException("Expected five ready reads and one selection");
                if (i >= 0) times[i] = elapsed;
            }
            Array.Sort(times);
            Console.WriteLine($"{scenario} median {times[samples / 2]:F3} ms (range {times[0]:F3} to {times[^1]:F3} ms)");
        }
    }
}
