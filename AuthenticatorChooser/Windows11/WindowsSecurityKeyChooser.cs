// Modified by Envesko. Shared recognition, cancellation and device-only selection for both layouts.
using ManagedWinapi.Windows;
using NLog;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace AuthenticatorChooser.Windows11;

internal sealed partial class WindowsSecurityKeyChooser(ChooserOptions options) : IDisposable {
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();
    private static readonly Condition Viewer = Class("ScrollViewer");
    private static readonly Condition Text = Class("TextBlock");
    private static readonly Condition List = Class("ListView");
    private static readonly Condition Next = new AndCondition(
        new PropertyCondition(AutomationElement.AutomationIdProperty, "OkButton"),
        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));

    private readonly ChooserSession session = new(Bypass, ex =>
        Logger.Warn("Skipping Windows Security dialog after {0}", ex.GetType().Name));

    public bool Paused {
        get => session.Paused;
        set => session.Paused = value;
    }

    private static Condition Class(string name) => new PropertyCondition(AutomationElement.ClassNameProperty, name);

    private static bool Bypass() => GetAsyncKeyState(0x10) < 0 || // VK_SHIFT, including either physical Shift key
        SystemWindow.ForegroundWindow?.ClassName == "XamlExplorerHostIslandWindow";

    public static bool IsCandidate(SystemWindow window) => window.ClassName == "Credential Dialog Xaml Host";

    public void OnWindowOpened(object? sender, SystemWindow window) {
        if (Paused || !IsCandidate(window)) return;
        _ = session.RunAsync(window.HWnd, token => HandleAsync(window, token));
    }

    private async Task HandleAsync(SystemWindow window, CancellationToken token) {
        if (GetBroker(window) is not { } root) return;

        // #66 and #21. The shell can announce the window before XAML has rendered its children.
        var viewer = await session.WaitAsync(() => root.FindFirst(TreeScope.Children, Viewer), TimeSpan.FromSeconds(5), token);
        if (viewer == null) {
            Logger.Debug("No outer ScrollViewer within five seconds");
            return;
        }
        var title = await session.WaitAsync(() => {
            string? name = viewer.FindFirst(TreeScope.Children, Text)?.Current.Name;
            return string.IsNullOrEmpty(name) ? null : name;
        }, TimeSpan.FromSeconds(5), token);
        if (title == null || Identify(root, title) is not { } kind) return;

        var list = await session.WaitAsync(() => {
            var candidate = viewer.FindFirst(TreeScope.Children, List);
            return candidate?.FindFirst(TreeScope.Children, Condition.TrueCondition) != null ? candidate : null;
        }, TimeSpan.FromSeconds(30), token);
        if (list == null) return;

        session.Choose(() => ReadPicker(window, root, kind), options, token);
    }

    // The host class is shared with other credential prompts. Check both the owner and
    // the current layout on each read, including the read between legacy Select and Next.
    private static AutomationElement? GetBroker(SystemWindow window) {
        if (!IsCandidate(window) || GetWindowThreadProcessId(window.HWnd, out int pid) == 0) return null;
        using var owner = Process.GetProcessById(pid);
        if (!string.Equals(owner.MainModule?.FileName, Path.Combine(Environment.SystemDirectory, "CredentialUIBroker.exe"),
            StringComparison.OrdinalIgnoreCase)) return null;
        var root = AutomationElement.FromHandle(window.HWnd);
        return root?.Current.ProcessId == pid ? root : null;
    }

    private PickerKind? Identify(AutomationElement root, string? title) {
        string? icon = TreeWalker.RawViewWalker.GetFirstChild(root)?.Current.AutomationId;
        return I18N.Labels.Identify(icon, title, options.ChooseSaveLocation);
    }

    private Picker? ReadPicker(SystemWindow window, AutomationElement? original = null, PickerKind? expected = null) {
        if (GetBroker(window) is not { } root || (original != null && !Automation.Compare(root, original))) return null;
        var viewer = UniqueChild(root, Viewer);
        var title = viewer?.FindFirst(TreeScope.Children, Text);
        if (viewer == null || title == null || Identify(root, title.Current.Name) is not { } kind ||
            (expected != null && kind != expected) || UniqueChild(viewer, List) is not { } list) return null;

        var items = list.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>().ToArray();
        if (items.Length == 0 || items.Any(item => item.Current.ControlType != ControlType.ListItem)) return null;
        var rows = items.Select(item => I18N.Labels.Classify(item.Current.Name,
            item.FindAll(TreeScope.Children, Text).Cast<AutomationElement>().Select(label => label.Current.Name).ToArray())).ToArray();
        int key = Picker.UniqueKey(rows);
        if (key < 0) return null;

        var target = items[key];
        if (!Available(target) || !target.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object pattern) ||
            pattern is not SelectionItemPattern selection) return null;

        Action? next = null;
        if (kind == PickerKind.LegacySignIn && selection.Current.IsSelected &&
            UniqueChild(root, Next) is { } button && Available(button) &&
            button.TryGetCurrentPattern(InvokePattern.Pattern, out object action) && action is InvokePattern invoke) {
            next = invoke.Invoke;
        }
        if (Identify(root, viewer.FindFirst(TreeScope.Children, Text)?.Current.Name) != kind) return null;
        return new Picker(kind, rows, selection.Select, next);
    }

    private static AutomationElement? UniqueChild(AutomationElement parent, Condition condition) {
        var children = parent.FindAll(TreeScope.Children, condition);
        return children.Count == 1 ? children[0] : null;
    }

    private static bool Available(AutomationElement element) => element.Current.IsEnabled && !element.Current.IsOffscreen;

    // Called only by the tray command. Do not retain handles or retry a denied request.
    public void ShowChooser() {
        _ = session.RunAsync(0, token => {
            session.RequestForeground(SystemWindow.FilterToplevelWindows(IsCandidate),
                window => ReadPicker(window) != null,
                window => {
                    if (!SetForegroundWindow(window.HWnd)) Logger.Debug("Windows declined the foreground request");
                }, token);
            return Task.CompletedTask;
        });
    }

    public void Dispose() => session.Dispose();

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out int processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);
}
