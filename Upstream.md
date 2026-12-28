# Upstream decisions

This fork builds on [the upstream source](https://github.com/Aldaviva/AuthenticatorChooser/tree/4a5d26317f4f5f11731400e4da7540a289e596a3). The table records decisions for this fork. See [verification findings](Findings.md) for completed checks and their limits.

| Item | Fork behavior | Windows verification still needed |
| --- | --- | --- |
| [#66 Slow viewer](https://github.com/Aldaviva/AuthenticatorChooser/issues/66) | Adapted the [delayed viewer diagnosis](https://github.com/omry/AuthenticatorChooser/commit/7d84c8e3f999df4b67901f9d7bdd9b39c61b7d0a). Allow up to five seconds each for the outer viewer and title, then 30 seconds for actionable rows. A changed dialog stops the wait. Actions are never retried. | Test a slow picker, closing midway and reopening. A synchronous Windows API call can outlast the polling deadline. |
| [#40 Startup](https://github.com/Aldaviva/AuthenticatorChooser/issues/40) | Runtime OS description and architecture replace WMI queries. System.Management stays pinned for mwinapi. | Launch with WMI unavailable. |
| [#57 Tray](https://github.com/Aldaviva/AuthenticatorChooser/issues/57) | Pause blocks new actions and cancels queued work immediately. The tray displays Pausing until any selection, Next or foreground request in progress finishes. Resume accepts new windows. Shift suppresses both layouts, including highlighting and legacy Next. | Hold either Shift key, pause during loading, resume and reopen. A stalled Windows call can delay Resume. Exit remains available. |
| [PR #58 Tray controls](https://github.com/Aldaviva/AuthenticatorChooser/pull/58) | Adapted the tray controls with the application icon, status, exit and listener cleanup. | Check menu keyboard access, tooltip, exit, relaunch, session end and startup at the next sign-in. |
| [#63 Plugins](https://github.com/Aldaviva/AuthenticatorChooser/issues/63) | Require the system broker, expected icon, exact localized title, list and unique key label. Accept exact row names or a single exact TextBlock directly on the row or inside one NamedContainerAutomationPeer group, as observed on build 26300. Extra choices require `--skip-all-non-security-key-options`. | Test plugin layouts, paired phones and more languages. Unknown layouts stay manual. |
| [#47 Remote Desktop](https://github.com/Aldaviva/AuthenticatorChooser/issues/47) | A suppressible startup tip uses session type. No event logs or detection of actual redirection. | Local and remote logon, notification suppression and preference persistence. |
| [#29 Foreground](https://github.com/Aldaviva/AuthenticatorChooser/issues/29) | Tray action only. Recheck a single populated picker, even without a selectable key, and call [SetForegroundWindow](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setforegroundwindow) once. | Test zero, one and several pickers, a list without a key and a denied request. No topmost changes or simulated input. |
| [#39 Registration](https://github.com/Aldaviva/AuthenticatorChooser/issues/39) | Opt in with `--choose-save-location`. Only the location lists from webauthn.dll.mui IDs 52 and 1056 qualify. No registration button clicks, consent, PIN handling or touch. ID 1036 and challenge screens stay manual. | Verify live save-location lists, translations and transitions. Matching a title alone cannot verify the device list. |
| [PR #52 mwinapi](https://github.com/Aldaviva/AuthenticatorChooser/pull/52) | Version 0.3.0.6 was already in both project and lock. Exclude its unused native hook helper. | Verify window discovery across both supported architectures. |
| [PR #62 Privileges](https://github.com/Aldaviva/AuthenticatorChooser/pull/62) | Retain requireAdministrator and uiAccess=false. [Microsoft reserves UIAccess for assistive technology](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-securityoverview) and requires signing and protected installation. Defer that proposal and signing. | Check elevation and broker visibility under different account policies. |

The old [foreground](https://github.com/Aldaviva/AuthenticatorChooser/tree/foreground-prompt) and [RDP](https://github.com/Aldaviva/AuthenticatorChooser/tree/rdp-tunnel-warning) experiments informed the scope. This fork uses neither forced focus nor event monitoring.

## Detection and selection

[Fast sign-in](Readme.md#options) preloads localized labels in the background. Each initial viewer or title lookup uses three 15 ms retries before returning to the normal 100 ms interval.

The chooser requires four matching observations and a fresh check before selection. Normally it waits 100 ms between observations. With fast sign-in it yields instead for a ready modern sign-in list with a new phone option first and Security key second. An incomplete list, a different order or a change disables this shortcut for that picker. Legacy and save-location lists keep the normal interval.

## Windows 11 grouped label regression check

Keep the raw-view broker icon check separate from row queries. Each row or label query uses a fresh default control-view cache for structural properties only. Read names live from the row and its single verified text label. The [offline checks](Tests/Program.cs) exercise classification with simulated rows. Use the compiled reader to check the Windows UI Automation behavior.

1. With automatic selection paused, use a test picker with the phone first and security key second. Verify the broker, icon, exact localized title and unique list before inspecting rows.
2. In a read-only .NET 10 Windows test harness, call the compiled `WindowsSecurityKeyChooser.ReadRows` on that list by reflection five times. Compare each result with uncached classification on the same list. Expect two items and `[Phone, Key]` every time, including when each label is inside a `NamedContainerAutomationPeer`.
3. Check that the second item is enabled, onscreen and exposes the current selection pattern. Do not invoke it or record names. Repeat on a newly opened picker to check that no prior result is reused.
