; Inno Setup 6 script. Per-user install, no admin rights.
#define AppName "EPM Launchpad"
#define AppVersion "1.5.0"
#define AppExe "EpmLaunchpad.exe"

[Setup]
AppId={{5B2B7C1E-3C1D-4D8A-9B7E-4A1C2E8F6D30}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=EPM Tools
DefaultDirName={localappdata}\Programs\EPMLaunchpad
DefaultGroupName={#AppName}
PrivilegesRequired=lowest
OutputDir=..\publish
OutputBaseFilename=EPMLaunchpad-Setup
SetupIconFile=..\src\EpmLaunchpad\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "Desktop shortcut"; Flags: unchecked
Name: "startup"; Description: "Start with Windows (in the tray)"

[Files]
Source: "..\publish\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\SETUP-GUIDE.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\Quick launch ad hoc"; Filename: "{app}\{#AppExe}"; Parameters: "--launch"
Name: "{group}\Setup guide"; Filename: "{app}\SETUP-GUIDE.md"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "EPMLaunchpad"; ValueData: """{app}\{#AppExe}"" --tray"; Tasks: startup; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\epmlaunchpad"; Flags: uninsdeletekey

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent
