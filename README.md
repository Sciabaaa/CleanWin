# CleanWin

Uninstall apps on Windows 11 and remove what they leave behind, without breaking the system.

![Release](https://img.shields.io/github/v/release/Sciabaaa/CleanWin) ![License](https://img.shields.io/github/license/Sciabaaa/CleanWin) ![Platform](https://img.shields.io/badge/platform-Windows%2011-0078D4) ![.NET](https://img.shields.io/badge/.NET-10-512BD4)

**[Download the latest release](https://github.com/Sciabaaa/CleanWin/releases/latest)**

## Screenshots

![Installed apps](docs/screenshots/01-installed-apps.png)

![Leftovers with risk levels](docs/screenshots/02-leftovers.png)

![Temp files](docs/screenshots/03-temp-files.png)

![System Repair](docs/screenshots/04-system-repair.png)

## Features

**Uninstall**
- Runs the official uninstaller first, then scans for leftovers
- Uninstall several apps in one go (Ctrl/Shift + click), silently when possible
- Microsoft Store apps, and "broken" apps whose uninstaller is missing (Broken, Orphaned, Offline)
- Closes the app's running processes before uninstalling

**Leftovers**
- Scans files, folders, registry, services, scheduled tasks, firewall rules, PATH entries, shortcuts and game launcher data (Steam and others)
- Every item has a risk dot: green = safe, yellow = check, red = careful. You see why each item was found
- Only the items you tick are removed, after a confirmation. Personal data is never removed without a copy unless you ask

**Safe Vault**
- Removed items are moved, not copied, and their registry data is saved first
- Restore any app, or delete permanently. Items expire after 7, 14, 30 or 90 days (your choice)

**More tools**
- Bloatware: preinstalled Store apps, each with a risk level
- Search files: instant search by name over your drives, from an in-memory index (file contents are never read)
- Temp files: temporary files, caches, crash dumps, shader caches
- Startup: turn startup apps and services on or off, with the original value saved
- System Repair: disk health, Windows Update health, DISM, SFC and CHKDSK in one click

## Guided and Expert

| | Guided (default) | Expert |
|---|---|---|
| Drivers, runtimes, locked apps | Locked | Can be uninstalled, with a risk warning |
| Broken apps, Store apps, Bloatware | Hidden | Visible |
| Technical details and registry items | Hidden | Visible |

## Safety

- A safety check runs again right before every removal and refuses system folders, Windows services, drivers, Windows registry keys and folders of other installed apps
- Nothing is deleted in the background: you always see the full path and confirm first
- 100% offline: CleanWin does not send any data anywhere

## Requirements

Windows 11 and an administrator account (the app asks for permission at startup).

## Install

1. Download `CleanWin-Setup.exe` from the [Releases page](https://github.com/Sciabaaa/CleanWin/releases/latest).
2. Run it. The installer is not code-signed, so Windows SmartScreen will warn you: click More info, then Run anyway.
3. You can check the file with the SHA-256 shown in the release notes.

## Known limitations

- Restore of services, scheduled tasks, firewall rules and PATH entries has not been fully tested yet
- Changes to services, firewall rules and PATH are complete only after a restart
- Store apps and bloatware cannot be restored from the Safe Vault (reinstall them from the Store)
- The search for leftovers is by name: false positives are possible, which is why nothing risky is preselected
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

[MIT](LICENSE)

