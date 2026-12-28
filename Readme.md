# AuthenticatorChooser for Windows 11

Envesko fork of [Aldaviva/AuthenticatorChooser](https://github.com/Aldaviva/AuthenticatorChooser), modified for tray controls and device selection only.

When Windows Security offers a choice between pairing a phone and using a **Security key**, this utility picks the key. Plug in your key and complete Windows prompts yourself. The app never reads or submits a PIN, approves registration, or simulates touch. It leaves Windows Hello, other challenge screens and unsupported layouts alone.

## Run

1. Install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) for Windows x64 or arm64, matching the build.
2. [Build this fork](#build-and-check) or use a trusted build of it. Keep the executable and license files together. For automatic startup, use an administrator-protected folder such as `C:\Program Files\AuthenticatorChooser`. The app requests elevation, so anyone able to replace the executable could run code with those privileges.
3. Exit other copies, run `AuthenticatorChooser.exe` and check the notification area, including hidden icons. The app checks existing windows once and listens for new ones. It does not continuously rescan an open dialog.

Hold **Shift** before opening a picker to choose manually. Right-click the tray icon for these commands.

| Command | Effect |
| --- | --- |
| Pause / Resume | Pause cancels queued work and blocks new actions immediately. During **Pausing**, an action already in progress can still finish. **Resume** becomes available once the tray says **Paused** and applies to new windows only. |
| Show open chooser | Ask Windows once to bring a single recognized, populated picker forward, even without a security key option. This command never selects or submits a choice. Windows can decline. Disabled while pausing or paused. |
| Warn in Remote Desktop | Toggle a per-user startup tip. If Windows redirects passkeys, run the utility on the client where the prompt appears. |
| Exit | Stop the listener and close the tray app, even while pausing. This leaves any logon task in place. |

## Options

Exit the running copy before changing options. From PowerShell in the installation folder, run `.\AuthenticatorChooser.exe --help` for a summary.

| Option | Effect |
| --- | --- |
| No options | Only select when exactly one Security key and one new-phone choice are present in a recognized sign-in picker. Leave paired phones, extra providers and unknown alternatives to the user. |
| `--skip-all-non-security-key-options` | Choose one unambiguous key even alongside a plugin, paired phone or Windows Hello option. If Windows starts on a challenge, open the device list yourself. |
| `--fast-sign-in` | Skip the three 100 ms waits only when the modern sign-in picker is ready with a new phone option first and Security key second. The shorter observation window can miss options that appear later. Hold Shift before opening the picker to choose manually. |
| `--choose-save-location` | Also select the device in a recognized save-location picker, using the same rules. Combine with `--skip-all-non-security-key-options` to prefer hardware over other providers. Any Next or confirmation step for registration stays manual. |
| `--autostart-on-logon` | Create or update an elevated, interactive Task Scheduler task for the account running the app, save the supplied chooser flags, and run now. |
| `--log` or `--log=filename` | Write diagnostics for this run. The default destination is `%TEMP%\AuthenticatorChooser.log`. No picker names, form contents or event log records are logged. |

Fast sign-in loads the same localized labels in the background at startup. When the outer viewer or title takes time to appear, each lookup retries three times at 15 ms intervals before returning to 100 ms intervals. Each lookup still has a five-second timeout.

The chooser checks the list four times, then reads it again before selection. An incomplete list, a different order or any change during those checks disables fast settling for that picker. Legacy and save-location lists keep their usual settling time. The flag does not change which providers can be skipped.

To prefer hardware and enable fast sign-in at logon, run this once as the intended account. Omit `--fast-sign-in` to restore the usual timing.

```powershell
.\AuthenticatorChooser.exe --autostart-on-logon --skip-all-non-security-key-options --fast-sign-in
```

The task is named `Envesko AuthenticatorChooser - <user SID>` in the Task Scheduler Library. Disable or remove it there before moving or uninstalling the app. Older upstream startup entries are left alone. Disable them separately to avoid duplicate launches. The old `--autosubmit-pin-length` option has been removed. The remote warning preference is a DWORD named `ShowRemoteDesktopWarning` under `HKCU\Software\Envesko\AuthenticatorChooser`.

## Build and check

From the repository root, use the .NET SDK in [global.json](global.json). This pins the SDK-supplied single-file tooling in the [NuGet lock file](AuthenticatorChooser/packages.lock.json).

```powershell
dotnet run --project Tests -c Release
dotnet restore AuthenticatorChooser --locked-mode -p:EnableWindowsTargeting=true
dotnet publish AuthenticatorChooser --no-restore -p:EnableWindowsTargeting=true -c Release -r win-x64
dotnet publish AuthenticatorChooser --no-restore -p:EnableWindowsTargeting=true -c Release -r win-arm64
```

Use the entire `AuthenticatorChooser/bin/Release/net10.0-windows/<rid>/publish/` directory. The executable is framework-dependent. The tests exercise production logic with synthetic inputs and no Windows UI or account access. Cross-building does not validate Windows behavior. See [upstream decisions and Windows checks](Upstream.md).

### Offline timing check

Compare the two commands below in the same environment. Each reports the median time from dispatch to synthetic selection after three warmups and 15 measured runs per case. The cases cover a ready picker and a 25 ms delay in the viewer, title or key row. The benchmark uses the hardware preference in both modes and verifies five ready reads and one selection. It excludes localization, Windows UI Automation and rendering time.

```powershell
dotnet run --project Tests -c Release -- --benchmark
dotnet run --project Tests -c Release -- --benchmark --fast-sign-in
```

## License

[Apache License 2.0](License.txt). Retain [NOTICE.txt](NOTICE.txt) and the [LGPL 2.1 text](ThirdParty/LGPL-2.1.txt) with the executable. To relink with a modified mwinapi, replace its package reference in the project with a reference to your compatible build, restore without locked mode to regenerate the lock file and rebuild. Keep corresponding sources available with any redistribution.
