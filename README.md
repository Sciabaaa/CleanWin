# CleanWin

Uninstall apps on Windows 11 and remove what they leave behind, without breaking the system. Also installs and updates apps, limits Windows telemetry, cleans temporary files and checks the health of the PC.

![Release](https://img.shields.io/github/v/release/Sciabaaa/CleanWin) ![License](https://img.shields.io/github/license/Sciabaaa/CleanWin) ![Platform](https://img.shields.io/badge/platform-Windows%2011-0078D4) ![.NET](https://img.shields.io/badge/.NET-10-512BD4)

**[Download the latest release](https://github.com/Sciabaaa/CleanWin/releases/latest)**

## Screenshots

![Installed apps](docs/screenshots/01-installed-apps.png)

![Leftovers with risk levels](docs/screenshots/02-leftovers.png)

![Cleanup](docs/screenshots/03-temp-files.png)

![Repair](docs/screenshots/04-system-repair.png)

## Features

**Uninstall**
- Runs the official uninstaller first, then scans for leftovers
- Uninstalls inside CleanWin: a full-window screen shows the programs at work and the files removed. Windows Installer, Inno Setup and NSIS uninstallers run silently; the others open their own window
- Uninstall several apps in one go (Ctrl/Shift + click), silently when possible
- Microsoft Store apps, and "broken" apps whose uninstaller is missing (Broken, Orphaned, Offline)
- Closes the app's running processes before uninstalling

**Leftovers**
- Scans files, folders, registry, services, scheduled tasks, firewall rules, PATH entries, shortcuts and game launcher data (Steam and others)
- Every item has a risk dot: green = safe, yellow = check, red = careful. You see why each item was found
- Only the items you tick are removed (there is a "Select all"), after a confirmation. Personal data is never removed without a copy unless you ask

**Safe Vault**
- Removed items are moved, not copied, and their registry data is saved first
- Restore any app, or delete permanently; open a removal to restore or delete single items. Items expire after 7, 14, 30 or 90 days (your choice)

**Privacy**
- 32 switches that limit what Windows and Edge collect and suggest, each with a risk dot and the list of what it changes
- Three presets: Essential (green only), Balanced (green and yellow), Strict (everything)
- Nothing is removed from Windows and security features (Defender, Windows Update) are not touched; switching off puts back the previous settings, and "Undo CleanWin changes" reverts everything the page changed

**More tools**
- Install & Update: install and update apps with winget, from a catalog of over 600 popular apps grouped by category, or a search of the whole winget source; a full-window screen shows each installation with download progress, a live network and disk graph, winget's messages, the programs at work and the files that change, and the queue; Installed Apps shows which apps can be updated
- While it installs, winget is told to download directly instead of through Delivery Optimization (its settings are put back afterwards)
- Bloatware: preinstalled Store apps, each with a risk level
- Find Files: instant search by name over your drives, from an in-memory index (file contents are never read)
- Cleanup: temporary files, caches, crash dumps, shader caches
- Startup: turn startup apps and services on or off, with the original value saved
- Repair: disk health, Windows Update health, DISM, SFC and CHKDSK in one click

## Guided and Expert

Nothing disappears in Guided mode: what needs Expert mode is shown with a lock and cannot be used.

| | Guided (default) | Expert |
|---|---|---|
| Store apps and Bloatware pages | Locked | Available |
| App filters (Standard, Drivers and runtimes, Broken) | Locked | Available |
| Drivers, runtimes, locked apps | Listed, locked | Can be uninstalled, with a risk warning |
| Broken apps | Not listed | Listed |
| Windows services (Startup page) | Locked | Available |
| Red privacy switches and the Strict preset | Locked | Available |
| Technical details and registry items | Hidden or behind a button | Visible |

## Safety

- A safety check runs again right before every removal and refuses system folders, Windows services, drivers, Windows registry keys and folders of other installed apps
- Nothing is deleted in the background: you always see the full path and confirm first
- CleanWin does not collect or send any data. The internet is used only through winget: to look for updates when the app starts, and in Install & Update (while installing, CleanWin also asks the installer's server how big the file is, to show the progress)

## Requirements

Windows 11 and an administrator account (the app asks for permission at startup). Install & Update needs winget (App Installer), which comes with Windows 11.

## Install

1. Download `CleanWin-Setup.exe` from the [Releases page](https://github.com/Sciabaaa/CleanWin/releases/latest).
2. Run it. The installer is not code-signed, so Windows SmartScreen will warn you: click More info, then Run anyway.
3. You can check the file with the SHA-256 shown in the release notes.

## Known limitations

- Restore of services, scheduled tasks, firewall rules and PATH entries has not been fully tested yet
- Changes to services, firewall rules and PATH are complete only after a restart
- Store apps and bloatware cannot be restored from the Safe Vault (reinstall them from the Store)
- The search for leftovers is by name: false positives are possible, which is why nothing risky is preselected
- Privacy: a Windows update can put some settings back (the switch shows off again: turn it on again); some effects appear only after signing out or restarting; with some switches Windows or Edge may say "managed by your organization". Uninstalling CleanWin does not undo the privacy switches: use "Undo CleanWin changes" first
- Install & Update depends on winget: a few installers (for example Chrome) can fail or be slow for reasons outside CleanWin
- Some antivirus tools may flag unsigned programs that delete files and registry keys

## Warning

CleanWin deletes files and registry entries. Review what it proposes before confirming and use it at your own risk. Try new versions in Windows Sandbox first.

## Build from source

Requires the .NET 10 SDK.

    dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true

The project file is still called `CleanUninstaller.csproj` (the app's former name); the output is `CleanWin.exe`.

## Contributing

Bug reports and ideas are welcome: open an [issue](https://github.com/Sciabaaa/CleanWin/issues). See [CONTRIBUTING.md](CONTRIBUTING.md).

## Notes

CleanWin is an independent project, not affiliated with Microsoft or with any other software that shares the name CleanWin.

## License

[MIT](LICENSE). The app logos in `Icons/` belong to their owners: see [Third-party material](THIRD-PARTY-NOTICES.md).

