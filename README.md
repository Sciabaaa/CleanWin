# CleanWin

A Windows 11 app that uninstalls programs and removes their leftovers, without breaking the system.

## Features
- Official uninstaller, then a scan for leftovers (files, registry, services, tasks, firewall rules)
- Risk levels for every leftover: green (safe), yellow (check), red (careful)
- Safe Vault: removed items can be restored for a set number of days
- Multiple apps at once, Store apps, broken uninstalls, bloatware removal
- Search files, temp files cleaner, startup manager, system repair (DISM, SFC, CHKDSK)
- Guided mode for everyday use, Expert mode for everything else

## Requirements
Windows 11, administrator rights (the app asks at startup).

## Install
Download `CleanWin-Setup.exe` from the Releases page. The installer is not code-signed, so Windows SmartScreen will show a warning.

## Warning
CleanWin deletes files and registry entries. Review what it proposes before confirming, and use it at your own risk. Test new versions in Windows Sandbox first.

## Build
Requires the .NET 10 SDK.

    dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true

## License
MIT

## Note
This project is not affiliated with any other software that shares the name CleanWin.
