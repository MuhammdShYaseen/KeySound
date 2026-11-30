#define MyAppName "KeySound"
#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

[Setup]
AppId={{8F3C2A71-5B4E-4D2A-9C61-2E7B5A9D4F10}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher=Muhammad Yaseen
AppPublisherURL=https://github.com/MuhammdShYaseen/KeySound
DefaultDirName={autopf}\{#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=KeySound-Setup-{#MyAppVersion}
SetupIconFile=..\KeySound\keysound.ico
UninstallDisplayIcon={app}\KeySound.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
AppMutex=KeySound_SingleInstance

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startup"; Description: "Start KeySound with Windows"; GroupDescription: "Other:"

[Files]
Source: "..\publish\KeySound.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\Sounds\*"; DestDir: "{app}\Sounds"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\KeySound.exe"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\KeySound.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "KeySound"; ValueData: """{app}\KeySound.exe"""; Tasks: startup
Root: HKCU; Subkey: "Software\KeySound"; Flags: uninsdeletekey

[Run]
Filename: "{app}\KeySound.exe"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\reg.exe"; Parameters: "delete ""HKCU\Software\Microsoft\Windows\CurrentVersion\Run"" /v KeySound /f"; Flags: runhidden; RunOnceId: "RemoveStartup"