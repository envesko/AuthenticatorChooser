using AuthenticatorChooser;
using static AuthenticatorChooser.Choice;
using static AuthenticatorChooser.PickerKind;

var labels = new PickerLabels(["Sign in with your passkey", "Shared"], ["Choose a passkey", "Shared"],
    ["Choose where to save this passkey"], ["Choose where to save your passkey", "Speicherort auswählen"],
    ["Security key", "Sicherheitsschlüssel"], ["iPhone, iPad, or Android device"]);
var defaults = new ChooserOptions();
var prefer = new ChooserOptions(true, false);
var save = new ChooserOptions(false, true);
const string oldIcon = "WindowLogo", newIcon = "WindowSecurityLogo";
int checks = 0;
void Check(bool ok, string description) {
    if (!ok) throw new InvalidOperationException(description);
    checks++;
}

Check(labels.Identify(oldIcon, "Shared", false) == LegacySignIn && labels.Identify(newIcon, "Shared", false) == SignIn, "layout collision");
Check(labels.Identify(null, "Choose a passkey", true) == null, "missing raw child");
Check(labels.Identify("unknown", "Choose a passkey", true) == null, "unknown layout");
Check(labels.Identify(newIcon, null, true) == null, "missing title");
foreach (string title in new[] { "Save your passkey", "Making sure it’s you", "Sign in with a passkey", "Choose a passkey now", "Set up encryption" }) {
    Check(labels.Identify(newIcon, title, true) == null, "unrelated or confirmation screen");
}
Check(labels.Identify(newIcon, "Choose where to save your passkey", false) == null, "registration opt-in");
Check(labels.Identify(oldIcon, "Choose where to save this passkey", true) == SaveLocation, "old save picker");
Check(labels.Identify(newIcon, "Speicherort auswählen", true) == SaveLocation, "localized save picker");
Check(labels.Classify("Security key manager", []) == Other, "provider substring");
Check(labels.Classify("Sicherheitsschlüssel", []) == Key, "localized exact key");
Check(labels.Classify("1. Security key", ["Security key"]) == Key, "decorated label");
Check(labels.Classify("Security key", ["Other provider"]) == Other, "conflicting label");
Check(labels.Classify("Wrapper", ["Provider", "Security key"]) == Other, "ambiguous labels");
Check(labels.Classify("iPhone, iPad, or Android device (paired)", []) == Other, "paired phone");
Check(new ChooserOptions(true, true).StartupArguments == "--skip-all-non-security-key-options --choose-save-location", "persist only chooser flags");

bool shift = false;
var failures = new List<Exception>();
using var session = new ChooserSession(() => shift, () => false, failures.Add);
List<string> actions = [];
Picker Model(PickerKind kind, params Choice[] rows) => new(kind, rows, () => actions.Add($"select {Picker.UniqueKey(rows)}"), () => actions.Add("next"), () => true);

async Task Expect(ChooserOptions options, Picker picker, params string[] expected) {
    actions.Clear();
    await session.RunAsync(1, token => {
        session.Choose(() => picker, options, token);
        return Task.CompletedTask;
    });
    Check(actions.SequenceEqual(expected), $"{picker.Kind} with {string.Join(',', picker.Rows)}: {string.Join(',', actions)}");
}

foreach (var kind in new[] { LegacySignIn, SignIn }) {
    string[] normal = kind == LegacySignIn ? ["select 1", "next"] : ["select 1"];
    await Expect(defaults, Model(kind, Phone, Key), normal);
    await Expect(defaults, Model(kind, Phone, Key, Other));
    await Expect(defaults, Model(kind, Key, Other));
    await Expect(defaults, Model(kind, Key));
    await Expect(prefer, Model(kind, Other, Key, Phone), normal);
    await Expect(prefer, Model(kind, Key, Key, Other));
    await Expect(prefer, Model(kind, Other, Phone));
    shift = true;
    await Expect(prefer, Model(kind, Phone, Key));
    shift = false;
}
await Expect(prefer, Model(SaveLocation, Phone, Key));
await Expect(save, Model(SaveLocation, Phone, Key), "select 1");
await Expect(save, Model(SaveLocation, Other, Key));
await Expect(new(true, true), Model(SaveLocation, Other, Key), "select 1");

actions.Clear();
var legacy = Model(LegacySignIn, Phone, Key);
int reads = 0;
session.Choose(() => ++reads == 1 ? legacy : null, defaults, default);
Check(actions.SequenceEqual(["select 1"]), "window replaced before Next");
actions.Clear();
session.Choose(() => legacy with { Next = null }, defaults, default);
Check(actions.SequenceEqual(["select 1"]), "missing Next");
actions.Clear();
reads = 0;
session.Choose(() => ++reads == 1 ? legacy : Model(SaveLocation, Phone, Key), defaults, default);
Check(actions.SequenceEqual(["select 1"]), "legacy content changed to save picker");
actions.Clear();
reads = 0;
session.Choose(() => ++reads == 1 ? legacy : Model(LegacySignIn, Key, Phone), defaults, default);
Check(actions.SequenceEqual(["select 1"]), "list changed before Next");
actions.Clear();
await session.RunAsync(1, token => {
    session.Choose(() => { shift = true; return legacy; }, defaults, token);
    return Task.CompletedTask;
});
Check(actions.Count == 0, "Shift just before selection");
shift = false;
await session.RunAsync(1, token => {
    session.Choose(() => legacy with { Select = () => shift = true }, defaults, token);
    return Task.CompletedTask;
});
Check(actions.Count == 0, "Shift between Select and Next");
shift = false;
await session.RunAsync(1, token => {
    session.Choose(() => legacy with { IsKeySelected = () => {
        shift = true;
        return true;
    } }, defaults, token);
    return Task.CompletedTask;
});
Check(actions.SequenceEqual(["select 1"]) && failures.Count == 0, "Shift during live selection check must suppress Next");
shift = false;
actions.Clear();

int attempts = 0;
await session.RunAsync(1, async token => {
    var viewer = await session.WaitAsync(() => ++attempts == 3 ? legacy : null, TimeSpan.FromSeconds(3), token);
    session.Choose(() => viewer, defaults, token);
});
Check(attempts == 3 && actions.SequenceEqual(["select 1", "next"]), "delayed outer viewer");
Check(await session.WaitAsync<Picker>(() => null, TimeSpan.FromMilliseconds(20), default) == null, "missing viewer timeout");

// Feed the same sequence of list snapshots that a gradually rendered picker exposes.
async Task Staged(string description, ChooserOptions options, Picker?[] snapshots, params string[] expected) {
    actions.Clear();
    int index = 0;
    await session.RunAsync(1, token => session.ChooseWhenStableAsync(
        () => snapshots[Math.Min(index++, snapshots.Length - 1)], options, TimeSpan.FromSeconds(3), token));
    Check(actions.SequenceEqual(expected) && index >= snapshots.Length && failures.Count == 0, description);
}

var pair = Model(SignIn, Phone, Key);
var plugin = Model(SignIn, Phone, Key, Other);
await Staged("phone arrives before key", defaults,
    [new Picker(SignIn, []), new Picker(SignIn, [Phone]), pair with { Select = null }, pair], "select 1");
await Staged("late provider stays manual", defaults, [pair, pair, pair, plugin]);
await Staged("late provider with preference waits for new rows", prefer,
    [pair, pair, plugin, plugin, plugin, plugin, plugin], "select 1");
await Staged("changed rows on final read", prefer, [pair, pair, pair, pair, plugin]);
await Staged("unrelated dialog ends the wait", defaults, [pair, null]);
await Staged("selection changed before Next", defaults, [legacy, legacy, legacy, legacy, legacy, legacy with { IsKeySelected = () => false }], "select 1");
actions.Clear();
await session.ChooseWhenStableAsync(() => new Picker(SignIn, [Other]), defaults, TimeSpan.FromMilliseconds(150), default)
    .WaitAsync(TimeSpan.FromSeconds(3));
Check(actions.Count == 0, "provider without a key times out");
using var settling = new CancellationTokenSource();
var settlingTask = session.ChooseWhenStableAsync(() => pair, defaults, TimeSpan.FromSeconds(30), settling.Token);
settling.Cancel();
try {
    await settlingTask.WaitAsync(TimeSpan.FromSeconds(3));
    throw new InvalidOperationException("settling ignored cancellation");
} catch (OperationCanceledException) when (settling.IsCancellationRequested) {
    Check(actions.Count == 0, "cancellation during list settling");
}

actions.Clear();
var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var pending = session.RunAsync(1, async token => {
    await session.WaitAsync<Picker>(() => { started.TrySetResult(); return null; }, TimeSpan.FromSeconds(30), token);
    session.Choose(() => legacy, defaults, token);
});
await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
await session.RunAsync(1, _ => throw new Exception("duplicate"));
session.Paused = true;
await session.RunAsync(2, _ => throw new Exception("paused"));
session.Paused = false;
await pending.WaitAsync(TimeSpan.FromSeconds(3));
Check(actions.Count == 0 && failures.Count == 0, "pause cancels retries and resume cannot revive them");
await Expect(defaults, Model(SignIn, Key, Phone), "select 0");

actions.Clear();
await session.RunAsync(1, token => {
    session.Choose(() => legacy with { Select = () => { session.Paused = true; session.Paused = false; } }, defaults, token);
    return Task.CompletedTask;
});
Check(actions.Count == 0 && failures.Count == 0, "pause between Select and Next");
await session.RunAsync(1, token => {
    session.Choose(() => legacy with { IsKeySelected = () => {
        session.Paused = true;
        session.Paused = false;
        return true;
    } }, defaults, token);
    return Task.CompletedTask;
});
Check(actions.SequenceEqual(["select 1"]) && failures.Count == 0, "pause during final selection check");
actions.Clear();

// Two jobs are already live when the first UIA Select call stops returning.
// Pause must complete and cancel both before Windows returns control to us.
var queued = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var competitor = session.RunAsync(2, async token => {
    queued.SetResult();
    await go.Task;
    session.Choose(() => legacy, defaults, token);
});
await queued.Task.WaitAsync(TimeSpan.FromSeconds(3));
using var release = new ManualResetEventSlim();
var selecting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var stalled = session.RunAsync(1, token => {
    session.Choose(() => legacy with { Select = () => {
        selecting.SetResult();
        release.Wait(TimeSpan.FromSeconds(10));
    } }, defaults, token);
    return Task.CompletedTask;
});
await selecting.Task.WaitAsync(TimeSpan.FromSeconds(3));
try {
    var pause = Task.Run(() => { session.Paused = true; session.Paused = false; });
    Check(await Task.WhenAny(pause, Task.Delay(3000)) == pause, "pause blocked by competing UIA action");
    await pause;
    go.SetResult();
    await competitor.WaitAsync(TimeSpan.FromSeconds(3));
} finally {
    release.Set();
    go.TrySetResult();
}
await stalled.WaitAsync(TimeSpan.FromSeconds(3));
Check(actions.Count == 0 && failures.Count == 0, "no queued selection or stale Next after resume");

session.RequestForeground(["unrelated"], _ => false, actions.Add, default);
session.RequestForeground(["one", "two"], _ => true, actions.Add, default);
int probes = 0;
session.RequestForeground(["stale"], _ => ++probes == 1, actions.Add, default);
Check(actions.Count == 0, "missing, multiple or stale foreground candidates");
session.RequestForeground(["unrelated", "picker"], window => window == "picker", actions.Add, default);
Check(actions.SequenceEqual(["picker"]), "single verified foreground request");
actions.Clear();
await session.RunAsync(1, async token => {
    await Task.Yield();
    throw new InvalidOperationException("synthetic stale UI element");
});
Check(failures is [InvalidOperationException], "worker failure observed");
await session.RunAsync(1, token => {
    session.Dispose();
    session.RequestForeground(["picker"], _ => true, actions.Add, token);
    return Task.CompletedTask;
});
await session.RunAsync(1, _ => throw new Exception("disposed"));
Check(actions.Count == 0 && failures.Count == 1, "exit stops pending and new work");
Console.WriteLine($"Passed {checks} offline chooser checks.");
