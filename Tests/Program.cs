using AuthenticatorChooser;
using static AuthenticatorChooser.Choice;
using static AuthenticatorChooser.PickerKind;

if (args is ["--benchmark"] or ["--benchmark", ChooserOptions.FastSignInFlag]) {
    await ChooserBenchmark.RunAsync(new(true, false, FastSignIn: args.Length == 2));
    return;
}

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
Check(new ChooserOptions(false, false, true).StartupArguments == "--fast-sign-in", "fast sign-in alone does not imply other options");
Check(new ChooserOptions(true, true, true).StartupArguments == "--skip-all-non-security-key-options --choose-save-location --fast-sign-in", "persist fast sign-in with both chooser options");

bool shift = false;
var failures = new List<Exception>();
using var session = new ChooserSession(() => shift, () => false, failures.Add);
List<string> actions = [];
Picker Model(PickerKind kind, params Choice[] rows) => new(kind, rows, () => actions.Add($"select {Picker.UniqueKey(rows)}"), () => actions.Add("next"), () => true);

var noKey = new Picker(SignIn, [Phone, Other]);
session.RequestForeground([noKey], Picker.CanShow, _ => actions.Add("show"), default);
Check(actions.SequenceEqual(["show"]), "show a populated picker without a selectable security key");
actions.Clear();
Check(!Picker.CanShow(null) && !Picker.CanShow(new Picker(SignIn, [])), "reject unrecognized, missing or ambiguous lists");
session.RequestForeground([noKey, Model(SignIn, Phone, Key)], Picker.CanShow, _ => actions.Add("show"), default);
Check(actions.Count == 0, "picker without a key still counts when checking window uniqueness");
session.RequestForeground([Model(LegacySignIn, Phone, Key)], Picker.CanShow, _ => actions.Add("show"), default);
Check(actions.SequenceEqual(["show"]), "foreground never selects or submits");
actions.Clear();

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

int[] DetectionDelays(bool fastDetection) => Enumerable.Range(0, 5)
    .Select(retry => ChooserSession.RetryDelayMilliseconds(fastDetection, retry)).ToArray();
Check(DetectionDelays(true) is [15, 15, 15, 100, 100], "initial detection returns to normal polling after three short delays");
Check(DetectionDelays(false) is [100, 100, 100, 100, 100], "ordinary detection keeps its original cadence");
Check(await session.WaitAsync<string>(() => null, TimeSpan.FromMilliseconds(20), default, fastDetection: true) == null,
    "fast title lookup still times out");
actions.Clear();
attempts = 0;
await session.RunAsync(1, async token => {
    var title = await session.WaitAsync(() => {
        if (++attempts == 1) return null;
        shift = true;
        return "Choose a passkey";
    }, TimeSpan.FromSeconds(3), token, fastDetection: true);
    if (title != null) actions.Add("continued");
});
Check(attempts == 2 && actions.Count == 0 && failures.Count == 0, "Shift during a short title retry stops detection");
shift = false;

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
var fast = prefer with { FastSignIn = true };
var fastOnly = defaults with { FastSignIn = true };
var duplicate = Model(SignIn, Phone, Key, Key);
var reversed = Model(SignIn, Key, Phone);

// Assert the actual polling decisions without relying on wall-clock timing.
PollStep[] Steps(ChooserOptions options, params Picker[] observations) =>
    observations.Select(new PickerStability(options).Observe).ToArray();
Check(Steps(fast, pair, pair, pair, pair) is [PollStep.Yield, PollStep.Yield, PollStep.Yield, PollStep.Finish],
    "fast sign-in must yield three times and require four matching observations");
foreach (var normal in new[] { defaults, prefer }) {
    Check(Steps(normal, pair, pair, pair, pair) is [PollStep.Delay, PollStep.Delay, PollStep.Delay, PollStep.Finish],
        "normal sign-in keeps all three delays");
}
foreach (var other in new[] { legacy, Model(SaveLocation, Phone, Key), plugin, reversed, Model(SignIn, Key),
    Model(SignIn, Other, Key), duplicate, new Picker(SignIn, []), new Picker(SignIn, [Phone]), pair with { Select = null } }) {
    Check(Steps(fast with { ChooseSaveLocation = true }, other, pair, pair, pair, pair) is
        [PollStep.Delay, PollStep.Delay, PollStep.Delay, PollStep.Delay, PollStep.Finish], "unexpected initial rows retain normal timing");
}
Check(Steps(fast, pair, pair, duplicate, pair, pair, pair, pair) is
    [PollStep.Yield, PollStep.Yield, PollStep.Delay, PollStep.Delay, PollStep.Delay, PollStep.Delay, PollStep.Finish],
    "a transient duplicate permanently disables rapid reads for this picker");
Check(Steps(fast, pair, plugin, plugin, plugin, plugin) is
    [PollStep.Yield, PollStep.Delay, PollStep.Delay, PollStep.Delay, PollStep.Finish], "new provider restarts normal settling");
await Staged("fast sign-in still checks the final snapshot", fastOnly, [pair, pair, pair, pair, pair], "select 1");
await Staged("fast sign-in does not opt into providers", fastOnly, [pair, pair, plugin]);
await Staged("duplicate key on final read stops fast selection", fast, [pair, pair, pair, pair, duplicate]);
await Staged("reordered pair on final read stops fast selection", fast, [pair, pair, pair, pair, reversed]);
await Staged("fast sign-in never follows a changed dialog", fast, [pair, null]);
actions.Clear();
int fastReads = 0;
await session.RunAsync(1, token => session.ChooseWhenStableAsync(() => {
    if (++fastReads == 2) _ = session.PauseAsync();
    return pair;
}, fast, TimeSpan.FromSeconds(3), token));
Check(fastReads == 2 && actions.Count == 0 && session.TryResume(), "pause cancels a rapid observation sequence");
fastReads = 0;
await session.RunAsync(1, token => session.ChooseWhenStableAsync(() => {
    if (++fastReads == 5) shift = true;
    return pair;
}, fast, TimeSpan.FromSeconds(3), token));
Check(fastReads == 5 && actions.Count == 0 && failures.Count == 0, "Shift on the final fast read suppresses selection");
shift = false;

// Windows 11 build 26300 exposes the exact device text inside a single group.
LabelNode Text(string value) => new("TextBlock", LabelRole.Text, value);
LabelNode Group(params LabelNode[] children) => new("NamedContainerAutomationPeer", LabelRole.Group, null, children);
Choice ReadRow(string name, params LabelNode[] children) => labels.ClassifyRow(
    new LabelNode("ListViewItem", LabelRole.Other, name, children),
    node => node.Children, node => (node.ClassName, node.Role),
    node => node.Name ?? throw new InvalidOperationException("unexpected name read"));
const string phone = "iPhone, iPad, or Android device";
var nativeRows = Model(SignIn, ReadRow("1. " + phone, Group(Text(phone))),
    ReadRow("2. Security key", Group(Text("Security key"))));
await Staged("decorated Windows rows must select only the second row", prefer, [nativeRows], "select 1");
await Staged("wrapped phone and key also work by default", defaults, [nativeRows], "select 1");
var keyLabel = Text("Security key");
var wrappedKey = Group(keyLabel);
var image = new LabelNode("Image", LabelRole.Image, null);
var decoratedKey = ReadRow("2. Security key", image, keyLabel);
await Expect(prefer, Model(SignIn, ReadRow("Security key"), decoratedKey));
Check(decoratedKey == Key && ReadRow("2. Security key", keyLabel, image) == Key, "direct label with decorative image");
Check(ReadRow("Security key", image) == Key, "exact row with only an image");
Check(ReadRow("2. Security key", image, wrappedKey) == Key, "group with decorative sibling");
Check(ReadRow("2. Security key", image, keyLabel, Text(phone)) == Other, "image does not mask conflicting text");
Check(ReadRow("2. Security key", image, keyLabel, wrappedKey) == Other, "image does not mask competing group");
Check(ReadRow("2. Security key", keyLabel, image with { Role = LabelRole.Other }) == Other, "image class alone is insufficient");
Check(ReadRow("Security key") == Key && ReadRow("2. Security key", keyLabel) == Key, "exact row and direct label");
Check(ReadRow("2. Schlüssel", Group(Text("Sicherheitsschlüssel"))) == Key, "exact localized group label");
Check(ReadRow(phone, wrappedKey) == Other, "row and group disagree");
Check(ReadRow("2. Security key", Group(Text("Security key provider"))) == Other, "group substring");
Check(ReadRow("Security key", wrappedKey with { Role = LabelRole.Other }) == Other, "wrong container role");
Check(ReadRow("Security key", wrappedKey with { ClassName = "OtherGroup" }) == Other, "wrong container class");
Check(ReadRow("2. Security key", Group(keyLabel with { Role = LabelRole.Other, Name = null })) == Other, "wrong label role");
Check(ReadRow("2. Security key", Group(keyLabel with { ClassName = "OtherText", Name = null })) == Other, "wrong label class");
Check(ReadRow("Security key", Group()) == Other && ReadRow("Security key", Group(wrappedKey)) == Other, "empty or deeper group");
Check(ReadRow("2. Security key", Group(keyLabel, Text(phone))) == Other, "competing labels in one group");
Check(ReadRow("2. Security key", keyLabel, wrappedKey) == Other, "direct and grouped labels compete");
Check(ReadRow("2. Security key", wrappedKey, wrappedKey) == Other, "duplicate groups");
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
await session.PauseAsync().WaitAsync(TimeSpan.FromSeconds(3));
await session.RunAsync(2, _ => throw new Exception("paused"));
Check(session.Paused && session.TryResume(), "a pending retry does not delay pause");
await pending.WaitAsync(TimeSpan.FromSeconds(3));
Check(actions.Count == 0 && failures.Count == 0, "pause cancels retries and resume cannot revive them");
await Expect(defaults, Model(SignIn, Key, Phone), "select 0");

actions.Clear();
await session.RunAsync(1, token => {
    session.Choose(() => legacy with { Select = () => {
        _ = session.PauseAsync();
        Check(!session.TryResume(), "cannot resume during selection");
    } }, defaults, token);
    return Task.CompletedTask;
});
Check(actions.Count == 0 && failures.Count == 0, "pause between Select and Next");
Check(session.Paused && session.TryResume(), "resume after selection drains");
await session.RunAsync(1, token => {
    session.Choose(() => legacy with { IsKeySelected = () => {
        Check(session.PauseAsync().IsCompleted && session.TryResume(), "live reads do not delay pause");
        return true;
    } }, defaults, token);
    return Task.CompletedTask;
});
Check(actions.SequenceEqual(["select 1"]) && failures.Count == 0, "pause during final selection check");
actions.Clear();

// Two jobs are already live when the first UIA Select call stops returning.
// Pause must return promptly, but acknowledgement waits for Windows to return.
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
    Task? drained = null;
    var pause = Task.Run(() => { drained = session.PauseAsync(); });
    Check(await Task.WhenAny(pause, Task.Delay(3000)) == pause, "pause blocked by competing UIA action");
    await pause;
    Check(!session.Paused, "tray acknowledged Paused before the stalled action returned");
    Check(drained is { IsCompleted: false } && !session.TryResume(), "resume blocked while dispatch drains");
    await session.RunAsync(3, _ => throw new Exception("started while pausing"));
    release.Set();
    await drained!.WaitAsync(TimeSpan.FromSeconds(3));
    Check(session.Paused && session.TryResume(), "resume after the stalled action returns");
} finally {
    release.Set();
    go.TrySetResult();
}
await Task.WhenAll(stalled, competitor).WaitAsync(TimeSpan.FromSeconds(3));
Check(actions.Count == 0 && failures.Count == 0, "no queued selection or stale Next after resume");

// Pause at the last fast Shift check, after Next has been admitted but before dispatch.
Action? onFinalShiftCheck = null;
using (var cancelling = new ChooserSession(() => { onFinalShiftCheck?.Invoke(); return false; }, () => false, failures.Add)) {
    Task? cancelledDrain = null;
    await cancelling.RunAsync(1, token => {
        cancelling.Choose(() => legacy with { IsKeySelected = () => {
            onFinalShiftCheck = () => {
                cancelledDrain = cancelling.PauseAsync();
                Check(!cancelledDrain.IsCompleted, "admitted Next delays acknowledgement");
            };
            return true;
        } }, defaults, token);
        return Task.CompletedTask;
    });
    Check(cancelledDrain is { IsCompletedSuccessfully: true } && actions.SequenceEqual(["select 1"]) &&
        failures.Count == 0 && cancelling.TryResume(), "cancelled Next releases admission without invoking");
}
actions.Clear();

// A foreground call fails while another admitted action is still outstanding.
var expectedErrors = new List<Exception>();
using (var nested = new ChooserSession(() => false, () => false, expectedErrors.Add)) {
    Task? drain = null;
    await nested.RunAsync(1, token => {
        nested.Choose(() => legacy with { Next = () => {
            try {
                nested.RequestForeground([noKey], Picker.CanShow, _ => {
                    drain = nested.PauseAsync();
                    throw new InvalidOperationException("synthetic foreground failure");
                }, token);
            } finally {
                Check(drain is { IsCompleted: false }, "foreground failure cannot finish a pending Next");
            }
        } }, defaults, token);
        return Task.CompletedTask;
    });
    Check(expectedErrors is [InvalidOperationException { Message: "synthetic foreground failure" }] &&
        drain is { IsCompletedSuccessfully: true } && nested.TryResume(), "Next and foreground exceptions release both admissions");
}
actions.Clear();
await Expect(defaults, Model(SignIn, Key, Phone), "select 0");
actions.Clear();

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

record LabelNode(string ClassName, LabelRole Role, string? Name, params LabelNode[] Children);
