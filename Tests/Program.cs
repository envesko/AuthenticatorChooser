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
using var session = new ChooserSession(() => shift, failures.Add);
List<string> actions = [];
Picker Model(PickerKind kind, params Choice[] rows) => new(kind, rows, () => actions.Add($"select {Picker.UniqueKey(rows)}"), () => actions.Add("next"));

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

int attempts = 0;
await session.RunAsync(1, async token => {
    var viewer = await session.WaitAsync(() => ++attempts == 3 ? legacy : null, TimeSpan.FromSeconds(3), token);
    session.Choose(() => viewer, defaults, token);
});
Check(attempts == 3 && actions.SequenceEqual(["select 1", "next"]), "delayed outer viewer");
Check(await session.WaitAsync<Picker>(() => null, TimeSpan.FromMilliseconds(20), default) == null, "missing viewer timeout");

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
