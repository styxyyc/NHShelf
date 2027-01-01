#define Product "NHShelf"
#define Ver "6.1.1"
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
WizardImageFile=StudioWin\Native.png
WizardImageFileDynamicDark=StudioWin\NativeDark.png
WizardSmallImageFile=StudioWin\Native.png
WizardSmallImageFileDynamicDark=StudioWin\NativeDark.png
DisableReadyPage=yes
DisableWelcomePage=no
DisableDirPage=no
DisableProgramGroupPage=yes
AllowNoIcons=yes
OutputDir=dist6
OutputBaseFilename=NHShelf-{#Ver}-Windows-x64-Setup
Compression=lzma2/fast
SolidCompression=no
ChangesAssociations=yes
ShowLanguageDialog=auto

[Languages]
Name: zh; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: en; MessagesFile: "compiler:Default.isl"

[Messages]
zh.WelcomeLabel2=仅限年满 18 周岁的成年人使用。%n%n可在下一步选择 NHShelf {#Ver} 的安装位置。请先从系统托盘退出正在运行的 NHShelf。%n%n安装和卸载都会保留你的书库、设置和下载文件。
en.WelcomeLabel2=For adults aged 18 or older only.%n%nChoose the installation folder for NHShelf {#Ver} on the next page. Please quit any running copy from the system tray first.%n%nSetup and uninstall preserve your library, settings and downloads.

[CustomMessages]
zh.OpenWith=将 NHShelf 添加到 CBZ 和 ZIP 的“打开方式”（不更改默认应用）
en.OpenWith=Add NHShelf to Open with for CBZ and ZIP (keep default apps)
zh.OpenNow=运行 NHShelf
en.OpenNow=Launch NHShelf

#define Shortcut "NHShelf"
#include "ShelfWizard.iss"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked
Name: "openwith"; Description: "{cm:OpenWith}"; Flags: unchecked

[Registry]
Root: HKCU; Subkey: "Software\Classes\NHShelf6.Archive"; ValueType: string; ValueData: "NHShelf"; Flags: uninsdeletekey; Tasks: openwith
Root: HKCU; Subkey: "Software\Classes\NHShelf6.Archive\DefaultIcon"; ValueType: string; ValueData: """{app}\NHShelf.exe"",0"; Tasks: openwith
Root: HKCU; Subkey: "Software\Classes\NHShelf6.Archive\shell\open\command"; ValueType: string; ValueData: """{app}\NHShelf.exe"" ""%1"""; Tasks: openwith
Root: HKCU; Subkey: "Software\Classes\.cbz\OpenWithProgids"; ValueType: string; ValueData: ""; ValueName: "NHShelf6.Archive"; Flags: uninsdeletevalue; Tasks: openwith
Root: HKCU; Subkey: "Software\Classes\.zip\OpenWithProgids"; ValueType: string; ValueData: ""; ValueName: "NHShelf6.Archive"; Flags: uninsdeletevalue; Tasks: openwith

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
Type: files; Name: "{group}\NHShelf 离线演示.lnk"

Type: files; Name: "{group}\NHShelf Offline demo.lnk"
[Icons]
Name: "{group}\NHShelf"; Filename: "{app}\NHShelf.exe"; WorkingDir: "{app}"; Tasks: startmenu
Name: "{userdesktop}\NHShelf"; Filename: "{app}\NHShelf.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\NHShelf.exe"; Description: "{cm:OpenNow}"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent unchecked


