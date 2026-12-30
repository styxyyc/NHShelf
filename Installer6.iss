#define Product "NHShelf"
#define Ver "6.0.0"
#define Payload "dist6\" + Product + "-" + Ver
#define Project "https://github.com/styxyyc/NHShelf"

[Setup]
AppId={{7A7D663D-0DC0-435A-8530-55C5890839BD}
AppName={#Product}
AppVersion={#Ver}
AppVerName={#Product} {#Ver}
AppPublisher=styxyyc
AppPublisherURL={#Project}
AppSupportURL={#Project}/issues
AppUpdatesURL={#Project}/releases
VersionInfoVersion={#Ver}.0
VersionInfoProductName={#Product}
VersionInfoDescription=NHShelf Setup
SetupIconFile=App\Native.ico
UninstallDisplayIcon={app}\NHShelf.exe
UninstallDisplayName={#Product} {#Ver}
DefaultDirName={localappdata}\Programs\NHShelf
DefaultGroupName=NHShelf
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
CloseApplications=yes
CloseApplicationsFilter=NHShelf.exe
RestartApplications=no
WizardStyle=modern dynamic
DisableWelcomePage=no
DisableDirPage=no
DisableProgramGroupPage=yes
AllowNoIcons=yes
OutputDir=dist6
OutputBaseFilename=NHShelf-{#Ver}-Windows-x64-Setup
Compression=lzma2/fast
SolidCompression=no
ChangesAssociations=no
ShowLanguageDialog=auto

[Languages]
Name: zh; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: en; MessagesFile: "compiler:Default.isl"

[Messages]
zh.WelcomeLabel2=仅限年满 18 周岁的成年人使用。%n%n安装向导会将 NHShelf {#Ver} 安装到当前 Windows 用户的个人目录。请先从系统托盘退出正在运行的 NHShelf。%n%n安装和卸载都会保留你的书库、设置和下载文件。
en.WelcomeLabel2=For adults aged 18 or older only.%n%nSetup installs NHShelf {#Ver} for your Windows account. Please quit any running copy from the system tray first.%n%nSetup and uninstall preserve your library, settings and downloads.

[CustomMessages]
zh.OpenNow=运行 NHShelf
en.OpenNow=Launch NHShelf

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
Type: files; Name: "{group}\NHShelf 离线演示.lnk"

Type: files; Name: "{group}\NHShelf Offline demo.lnk"
[Icons]
Name: "{group}\NHShelf"; Filename: "{app}\NHShelf.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\NHShelf"; Filename: "{app}\NHShelf.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\NHShelf.exe"; Description: "{cm:OpenNow}"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent unchecked


