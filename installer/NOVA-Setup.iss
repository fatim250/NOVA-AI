; NOVA 5.0.1 Hotfix Edition — Per-User Windows Installer (Inno Setup 6+)
; Builds ONE official installer: NOVA-Setup-v5.0.1-win-x64.exe
; Installs unified NOVA.exe + NovaUpdater.exe without requiring admin elevation.
; Preserves %LocalAppData%\NOVA user settings, encrypted keys, and memories on upgrade/uninstall.

#define MyAppName "NOVA"
#ifndef MyAppVersion
  #define MyAppVersion "5.0.1"
#endif
#define MyAppPublisher "NOVA-AI Contributors"
#define MyAppURL "https://github.com/fatim250/NOVA-AI"
#define MyAppExeName "NOVA.exe"
#ifndef SourceDistDir
  #define SourceDistDir "..\dist\NOVA-v5.0.1-win-x64"
#endif

[Setup]
AppId={{8F64D4B0-A5B2-46C3-9E0F-1D69B9D44600}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion} (Unified Edition)
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={localappdata}\Programs\NOVA
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\dist
OutputBaseFilename=NOVA-Setup-v{#MyAppVersion}-win-x64
SetupIconFile=..\WindowsNotchPro\icon.ico
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#MyAppExeName}
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startup"; Description: "Launch NOVA when Windows starts"; GroupDescription: "Startup:"

[Files]
Source: "{#SourceDistDir}\NOVA.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDistDir}\NovaUpdater.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDistDir}\icon.ico"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#SourceDistDir}\LICENSE"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#SourceDistDir}\RELEASE_NOTES_v5.0.1.md"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#SourceDistDir}\docs\*"; DestDir: "{app}\docs"; Flags: ignoreversion recursesubdirs createallsubdirs skipifsourcedoesntexist

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "NOVA_Desktop"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: startup

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
