; TapIsle Inno Setup script
; Build: iscc installer\TapIsle.iss
; Note: the produced installer is NOT code-signed. Sign it separately if you have
; a code-signing certificate, otherwise Windows SmartScreen may warn.

#define MyAppName "TapIsle · 键屿"
#define MyAppVersion "1.1.0"
#define MyAppPublisher "Sandy2157"
#define MyAppExeName "TapIsle.exe"

[Setup]
SetupIconFile=..\windows\TapIsle.Win\app.ico
AppId={{7C2E4B0A-5F3D-4A1E-9C6B-2D8E7F1A4B3C}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\TapIsle
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=TapIsle_v{#MyAppVersion}_Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#MyAppExeName}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} 安装程序
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoVersion=1.1.0.0
VersionInfoCopyright=Copyright (c) 2026 {#MyAppPublisher}

ShowLanguageDialog=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Files]
Source: "..\dist\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\TapIsle.Headless.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\QRCoder.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\web\index.html"; DestDir: "{app}\web"; Flags: ignoreversion
Source: "..\assets\*.png"; DestDir: "{app}\assets"; Flags: ignoreversion
Source: "..\docs\hero.png"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\docs\rules.png"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\docs\quick.png"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\docs\quick-en.png"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\docs\rules-en.png"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\docs\android-air.png"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\docs\android.png"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\docs\mobile-web.png"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\README.en.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\PUBLISH.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\protocol.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\SECURITY.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\docs\icon.png"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion

[InstallDelete]
Type: files; Name: "{group}\KeyDeck.lnk"; Check: FileExists(ExpandConstant('{app}\KeyDeck.exe'))
Type: files; Name: "{autodesktop}\KeyDeck.lnk"; Check: FileExists(ExpandConstant('{app}\KeyDeck.exe'))
; Flat layout left behind by the 1.0.0 installer
Type: files; Name: "{app}\index.html"

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent
