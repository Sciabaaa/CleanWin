; Installer of CleanWin, built with Inno Setup.
; It packs the file produced by "dotnet publish" in C:\Dev\CleanUninstaller-Test.

[Setup]
AppId={{7B2E6C41-3D9A-4F57-9C2B-5A1E8D0F4B93}
AppName=CleanWin
AppVersion=1.7.0
AppPublisher=CleanWin
DefaultDirName={autopf}\CleanWin
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=installer
OutputBaseFilename=CleanWin-Setup
SetupIconFile=app.ico
UninstallDisplayIcon={app}\CleanWin.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "..\CleanUninstaller-Test\CleanWin.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\CleanWin"; Filename: "{app}\CleanWin.exe"
Name: "{autodesktop}\CleanWin"; Filename: "{app}\CleanWin.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\CleanWin.exe"; Description: "Start CleanWin"; Flags: nowait postinstall skipifsilent shellexec

[InstallDelete]
; the old name: leftovers of versions before CleanWin
Type: files; Name: "{app}\CleanUninstaller.exe"
Type: files; Name: "{autoprograms}\Clean Uninstaller.lnk"
Type: files; Name: "{autodesktop}\Clean Uninstaller.lnk"
