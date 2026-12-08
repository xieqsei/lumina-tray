; Lumina Tray 安装包脚本（Inno Setup 6）
; 编译：ISCC.exe scripts\installer.iss
; 前置：scripts\publish.ps1 -SelfContained 或 dotnet publish 输出到 ..\publish

#define AppName "Lumina Tray"
#define AppVersion "1.0.0"
#define AppExeName "LuminaTray.exe"
#define SourceDir "..\publish"

[Setup]
AppId={{4F1E7C2A-9D3B-4A8E-9E71-2C6B5D8A1F30}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Lumina Tray
AppPublisherURL=https://github.com/xieqsei/lumina-tray
AppSupportURL=https://github.com/xieqsei/lumina-tray
DefaultDirName={autopf}\Lumina Tray
DefaultGroupName=Lumina Tray
DisableProgramGroupPage=yes
OutputDir=..\installer
OutputBaseFilename=LuminaTray-{#AppVersion}-setup
SetupIconFile=..\src\LuminaTray.App\Assets\app.ico
UninstallDisplayIcon={app}\{#AppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
CloseApplications=yes
RestartApplications=no
MinVersion=10.0.17763
; 中文用户直接进中文向导：系统语言能匹配就匹配，匹配不上也用第一个（简体中文），不弹选择框
ShowLanguageDialog=no

[Languages]
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务："; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{group}\卸载 {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "立即运行 {#AppName}"; Flags: nowait postinstall skipifsilent
