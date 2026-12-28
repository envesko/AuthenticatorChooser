# Verification findings

On Windows 11 build 26300, the chooser automatically advanced from a newly opened phone and security key list to the security key prompt. The check ended there. It did not establish that authentication completed.

## What changed

Windows grouped the device labels inside each row. Revision `53f9030` cached the raw UI Automation view and missed both devices. Uncached reads and a fresh default control view for each query recognized both. In `f983c92`, the compiled reader identified the phone and key in order on five consecutive reads of one open picker. The automatic transition was a separate check.

## Timing

| What was measured | Result |
| --- | --- |
| First use of localized labels | On demand, the median was 78 ms across 11 fresh processes. With fast sign-in, loading runs in the background. Access took under 1 ms once loading finished. |
| Reading rows on one open picker | Across 21 paired comparisons with alternating order, the median was 3.03 ms for direct reads and 2.10 ms for batched reads. Batching was faster in 20 pairs. |
| Simulated picker with a 25 ms delay before the viewer appeared | With faster initial retries, the median time to selection fell from 109 ms to 31 ms over 15 measured runs. A late key row still took about 436 ms. The simulation excluded rendering and UI Automation. |
| Live picker disappearance | The picker disappeared after about 292 ms on `1520b9f` and 186 ms on `f983c92`. There was one observation per revision. Rendering and polling vary, so these times cannot predict a typical speedup. |

## Other checks

- All 131 offline decision and safeguard checks passed on Windows and Linux using simulated inputs.
- Additional checks covered seven prompt title cases and three device cases.
- Locked restore and both Windows Release builds passed without warnings or errors. Both release packages contained the executable and all three license and notice files.
- The scheduled task restarted the app. Launch at the next sign-in remains untested.

## Review follow-ups

- Check other Windows layouts to confirm selection targets the correct row. Offline tests cannot verify that connection, and the live check covered only the grouped layout.
- Simplify `PickerLabels.Classify` to accept the single verified label directly. Keep rejecting rows with competing labels.
- Remove the six unused localized resource keys in a separate cleanup.

## Before release

- An administrator-protected folder is recommended because the app runs elevated. The app does not enforce the install location.
- Check signing separately. Keep the executable, licenses and notices together and make the corresponding sources available with any redistribution.
- Verify startup at sign-in, both target architectures, legacy and save-location pickers, additional providers and languages, tray controls and Remote Desktop behavior on Windows.
