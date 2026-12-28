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

    private readonly ChooserSession session = new(ShiftDown, AltTabActive, ex =>
        Logger.Warn("Skipping Windows Security dialog after {0}", ex.GetType().Name));

    public bool Paused => session.Paused;
    public Task PauseAsync() => session.PauseAsync();
    public bool TryResume() => session.TryResume();

    private static Condition Class(string name) => new PropertyCondition(AutomationElement.ClassNameProperty, name);

    private static bool ShiftDown() => GetAsyncKeyState(0x10) < 0; // VK_SHIFT, either physical Shift key
    private static bool AltTabActive() => SystemWindow.ForegroundWindow?.ClassName == "XamlExplorerHostIslandWindow";

    public static bool IsCandidate(SystemWindow window) => window.ClassName == "Credential Dialog Xaml Host";

    public void OnWindowOpened(object? sender, SystemWindow window) {
        if (Paused || !IsCandidate(window)) return;
        _ = session.RunAsync(window.HWnd, token => HandleAsync(window, token));
    }

    private async Task HandleAsync(SystemWindow window, CancellationToken token) {
        if (GetBroker(window) is not { } root) return;

        // #66 and #21. The shell can announce the window before XAML has rendered its children.
        var viewer = await session.WaitAsync(() => root.FindFirst(TreeScope.Children, Viewer),
            TimeSpan.FromSeconds(5), token, fastDetection: options.FastSignIn);
        if (viewer == null) {
            Logger.Debug("No outer ScrollViewer within five seconds");
            return;
        }
        var title = await session.WaitAsync(() => {
            string? name = viewer.FindFirst(TreeScope.Children, Text)?.Current.Name;
            return string.IsNullOrEmpty(name) ? null : name;
        }, TimeSpan.FromSeconds(5), token, fastDetection: options.FastSignIn);
        if (title == null || Identify(root, title) is not { } kind) return;

        await session.ChooseWhenStableAsync(() => ReadPicker(window, root, kind), options, TimeSpan.FromSeconds(30), token);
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

    private Picker? ReadPicker(SystemWindow window, AutomationElement? original = null, PickerKind? expected = null, bool forForeground = false) {
        if (GetBroker(window) is not { } root || (original != null && !Automation.Compare(root, original))) return null;
        var viewer = UniqueChild(root, Viewer);
        var title = viewer?.FindFirst(TreeScope.Children, Text);
        if (viewer == null || title == null || Identify(root, title.Current.Name) is not { } kind ||
            (expected != null && kind != expected)) return null;

        if (UniqueChild(viewer, List) is not { } list) return new Picker(kind, []);

        if (ReadRows(list) is not { } snapshot) return null;
        var (items, rows) = snapshot;
        if (forForeground) {
            // Foreground requests need a verified list only. Do not fetch action patterns.
            return Identify(root, viewer.FindFirst(TreeScope.Children, Text)?.Current.Name) == kind ? new Picker(kind, rows) : null;
        }
        int key = Picker.UniqueKey(rows);
        if (key < 0) return new Picker(kind, rows);

        var target = items[key];
        if (!Available(target) || !target.TryGetCurrentPattern(SelectionItemPattern.Pattern, out object pattern) ||
            pattern is not SelectionItemPattern selection) return new Picker(kind, rows);

        Action? next = null;
        if (kind == PickerKind.LegacySignIn &&
            UniqueChild(root, Next) is { } button && Available(button) &&
            button.TryGetCurrentPattern(InvokePattern.Pattern, out object action) && action is InvokePattern invoke) {
            next = invoke.Invoke;
        }
        if (Identify(root, viewer.FindFirst(TreeScope.Children, Text)?.Current.Name) != kind) return null;
        return new Picker(kind, rows, selection.Select, next, () => selection.Current.IsSelected);
    }

    private static (AutomationElement[] Items, Choice[] Rows)? ReadRows(AutomationElement list) {
        // Batch shape only. ClassifyRow decides which exact names may be read live.
        var itemRequest = new CacheRequest { TreeScope = TreeScope.Element, TreeFilter = Automation.RawViewCondition };
        itemRequest.Add(AutomationElement.ControlTypeProperty);
        var items = ReadChildren(list, itemRequest);
        if (items.Any(item => item.Cached.ControlType != ControlType.ListItem)) return null;

        var labelRequest = new CacheRequest { TreeScope = TreeScope.Element, TreeFilter = Automation.RawViewCondition };
        labelRequest.Add(AutomationElement.ControlTypeProperty);
        labelRequest.Add(AutomationElement.ClassNameProperty);
        var rows = items.Select(item => I18N.Labels.ClassifyRow(item,
            element => ReadChildren(element, labelRequest), DescribeLabel, element => element.Current.Name)).ToArray();
        return (items, rows);
    }

    private static AutomationElement[] ReadChildren(AutomationElement parent, CacheRequest request) {
        using var scope = request.Activate();
        return parent.FindAll(TreeScope.Children, Condition.TrueCondition).Cast<AutomationElement>().ToArray();
    }

    private static (string ClassName, LabelRole Role) DescribeLabel(AutomationElement element) {
        var type = element.Cached.ControlType;
        return (element.Cached.ClassName, type == ControlType.Text ? LabelRole.Text :
            type == ControlType.Image ? LabelRole.Image :
            type == ControlType.Group ? LabelRole.Group : LabelRole.Other);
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
                window => Picker.CanShow(ReadPicker(window, forForeground: true)),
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
