# ![AuthenticatorChooser for Windows 11, an Envesko fork](.github/readme/authenticator-chooser.svg)

<p align="center">
  <a href="https://github.com/envesko/AuthenticatorChooser/actions/workflows/dotnet.yml"><img alt="Windows build" src="https://github.com/envesko/AuthenticatorChooser/actions/workflows/dotnet.yml/badge.svg"></a>
  <a href="https://github.com/envesko/AuthenticatorChooser/releases"><img alt="Release asset downloads" src="https://badgen.net/github/assets-dl/envesko/AuthenticatorChooser/total?label=downloads&amp;labelColor=303841&amp;color=087f76"></a>
  <a href="https://github.com/envesko/AuthenticatorChooser/stargazers"><img alt="GitHub stars" src="https://img.shields.io/github/stars/envesko/AuthenticatorChooser?label=stars&amp;style=flat&amp;labelColor=303841&amp;color=27689b"></a>
  <a href="https://dotnet.microsoft.com/en-us/download/dotnet/10.0"><img alt=".NET 10 Desktop Runtime" src="https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&amp;logoColor=white&amp;labelColor=303841"></a>
  <a href="License.txt"><img alt="Apache License 2.0" src="https://img.shields.io/badge/license-Apache%202.0-576679?labelColor=303841"></a>
</p>

<p align="center">
  <a href="https://github.com/envesko/AuthenticatorChooser/releases"><strong>Releases</strong></a> ·
  <a href="#quick-start">Quick start</a> ·
  <a href="#start-at-sign-in">Start at sign-in</a> ·
  <a href="#options">Options</a> ·
  <a href="#troubleshooting">Troubleshooting</a> ·
  <a href="Findings.md">Test results</a>
</p>

<p align="center">
  Originally created by <a href="https://github.com/Aldaviva">Ben Hutchison (Aldaviva)</a>.
  <a href="https://github.com/Aldaviva/AuthenticatorChooser">Original project</a> ·
  Fork maintained by <a href="https://envesko.com">Envesko</a>.
</p>

## Quick start

Windows 11 still opens the passkey chooser. If it offers only a **Security key** and the option to pair a new phone, AuthenticatorChooser selects the key. You handle consent, PIN entry and touching the key. The app never reads or submits your PIN.

To choose manually, hold <kbd>Shift</kbd> **before opening the picker** and keep it held until the choices appear.

1. Check [Releases](https://github.com/envesko/AuthenticatorChooser/releases) for a packaged build. If none is available, choose **Code > Download ZIP** on the branch displaying this guide. Extract the ZIP and follow [Build and check](#build-and-check).
2. Install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) that matches the build. Keep the whole package together in an administrator-protected folder such as `C:\Program Files\AuthenticatorChooser`.
3. Exit any other copy, then double-click `AuthenticatorChooser.exe`. Approve the Windows elevation prompt if you trust the build. Look for the tray icon in the notification area, including hidden icons.
4. Plug in your security key and start a passkey sign-in. If the picker includes a paired phone, Windows Hello or another provider, the default settings leave the choice to you.

The app runs with administrator privileges and does not enforce the install location. Anyone who can replace the executable could run code with those privileges.

## Start at sign-in

Exit the app from the tray first. Open PowerShell in the installation folder and run this as the Windows account that should use the app.

```powershell
.\AuthenticatorChooser.exe --autostart-on-logon
```

This starts the app now and creates or updates an elevated task in Task Scheduler. The task belongs to the account that runs the elevated app and starts 15 seconds after that account signs in. If Windows asks for another account's credentials and you enter them, the task is registered for that other account.

To prefer a security key over other providers and enable fast sign-in, run this instead. A provider that appears after the final check can be missed, especially with fast sign-in.

```powershell
.\AuthenticatorChooser.exe --autostart-on-logon --skip-all-non-security-key-options --fast-sign-in
```

- **Change saved options** by exiting and running the command again with the flags you want to keep. Use the first command to restore defaults.
- **Stop automatic startup** by disabling or deleting `Envesko AuthenticatorChooser - <user SID>` in the Task Scheduler Library. Disable older upstream startup entries separately.
- **Move or uninstall the app** by removing the task first, then exiting the app. Move or delete only the app files. After a move, register the task again from the new location if needed.

## Options

For a single run, exit the tray app and launch it from PowerShell without `--autostart-on-logon`. For example, use `.\AuthenticatorChooser.exe --fast-sign-in` to try faster selection with the default provider rules.

| Option | What it does |
| --- | --- |
| `--fast-sign-in` | Shortens the wait on a ready modern sign-in list with the new-phone option first and Security key second. It does not change which providers can be skipped. |
| `--skip-all-non-security-key-options` | Selects a unique security key even alongside a plugin, paired phone or Windows Hello. |
| `--choose-save-location` | Applies the same device preference when Windows asks where to save a passkey. You still handle Next and any registration confirmation. |
| `--autostart-on-logon` | Saves the supplied chooser flags for [startup at sign-in](#start-at-sign-in) and runs now. |
| `--log` or `--log=filename` | Writes diagnostics for this run only. The default file is `%TEMP%\AuthenticatorChooser.log`. Picker names, form contents and event log records are excluded. |
| `--help` | Shows a summary of the available options. |

## Tray controls

Right-click the tray icon to open the menu.

| Command | What to expect |
| --- | --- |
| **Pause** | Cancels queued work and blocks new actions immediately. During **Pausing**, an action already in progress can finish. |
| **Resume** | Available once the tray says **Paused**. Only newly opened pickers are handled. |
| **Show open chooser** | Asks Windows once to bring a single recognized, populated picker forward, even without a key option. Windows can decline. This never selects or submits a choice and is disabled while pausing or paused. |
| **Warn in Remote Desktop** | Toggles a startup tip for the current user. |
| **Exit** | Closes the app even while pausing. The sign-in task stays in place. |

## Troubleshooting

**The picker stays open.** Check the tray icon and make sure the app is running and unpaused. It checks existing windows at startup and listens for new ones. After resuming, close and reopen the picker. If the layout is unfamiliar or the key is ambiguous, choose manually.

**Windows asks for a PIN or Windows Hello first.** Open the device list yourself if Windows offers that choice. AuthenticatorChooser leaves challenge screens alone.

**The prompt appears on the local PC during Remote Desktop.** Run the app where the prompt appears. The warning setting is stored as the `ShowRemoteDesktopWarning` DWORD under `HKCU\Software\Envesko\AuthenticatorChooser`.

**An old shortcut reports an invalid option.** Delete `--autosubmit-pin-length` from the shortcut. This fork no longer supports automatic PIN entry. Run `.\AuthenticatorChooser.exe --help` to check supported flags.

## Build and check

From the repository root, use the .NET SDK specified in [global.json](global.json). This keeps the single-file build tooling aligned with the [NuGet lock file](AuthenticatorChooser/packages.lock.json).

```powershell
dotnet run --project Tests -c Release
dotnet restore AuthenticatorChooser --locked-mode -p:EnableWindowsTargeting=true
dotnet publish AuthenticatorChooser --no-restore -p:EnableWindowsTargeting=true -c Release -r win-x64
dotnet publish AuthenticatorChooser --no-restore -p:EnableWindowsTargeting=true -c Release -r win-arm64
```

Copy the entire `AuthenticatorChooser/bin/Release/net10.0-windows/<rid>/publish/` folder for the build target you need, `win-x64` or `win-arm64`. Both require the matching Desktop Runtime.

The [verification findings](Findings.md) cover 131 offline checks at `f983c92` and a separate live check on Windows 11 build 26300. The live check confirmed automatic key selection only. See [upstream decisions](Upstream.md) for recognition rules and remaining Windows checks.

<details>
<summary>Compare offline timing</summary>

Run both commands in the same environment.

```powershell
dotnet run --project Tests -c Release -- --benchmark
dotnet run --project Tests -c Release -- --benchmark --fast-sign-in
```

Each case reports median time from dispatch to simulated selection after three warmups and 15 measured runs. Both modes prefer hardware and require five ready reads and one selection. Cases include a ready picker and a 25 ms delay in the viewer, title or key row. Timings exclude localization, Windows UI Automation and rendering.

</details>

## License and credits

[Original AuthenticatorChooser](https://github.com/Aldaviva/AuthenticatorChooser) · Copyright © 2026 Ben Hutchison. Envesko modified this fork for tray controls and device selection.

Keep the [Apache License 2.0](License.txt), [notices](NOTICE.txt) and [LGPL 2.1 text](ThirdParty/LGPL-2.1.txt) with the executable. Make corresponding sources available with any redistribution.

To relink with a modified mwinapi, replace its package reference in the project with a reference to your compatible build. Restore without locked mode to regenerate the lock file and rebuild.
