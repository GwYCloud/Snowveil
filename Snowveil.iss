#define MyAppName "Snowveil"
#define MyAppVersion "1.2"
#define MyAppPublisher "轨外有云"
#define MyAppExeName "Snowveil.exe"

[Setup]
AppId={{C4D0F5D0-2E1A-4E8A-9BC4-7E9A2E4F8A01}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL=
DefaultDirName=D:\Snowveil
UsePreviousAppDir=no
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\installers
OutputBaseFilename=Snowveil-Setup-{#MyAppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
SetupIconFile=Assets\ZenSnow.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
ArchitecturesInstallIn64BitMode=x64
ArchitecturesAllowed=x64
VersionInfoVersion={#MyAppVersion}.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} 桌面下雪
VersionInfoProductName={#MyAppName}

[Files]
Source: "publish\Snowveil.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userdesktop}\Snowveil"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{userappdata}\Microsoft\Windows\Start Menu\Programs\Snowveil\Snowveil"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{userappdata}\Microsoft\Windows\Start Menu\Programs\Snowveil\卸载 Snowveil"; Filename: "{uninstallexe}"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "启动 Snowveil"; Flags: postinstall nowait skipifsilent


