#define Product "NHShelf"
#define Ver "5.6.2"
#define Payload "dist\" + Product + "-" + Ver + "-LAN"
#define Project "https://github.com/styxyyc/NHShelf"

[Setup]
AppId={{7A7D663D-0DC0-435A-8530-55C5890839BD}
AppName={#Product}
AppVersion={#Ver}
AppVerName={#Product} {#Ver} LAN
AppPublisher=styxyyc
AppPublisherURL={#Project}
AppSupportURL={#Project}/issues
AppUpdatesURL={#Project}/releases
VersionInfoVersion={#Ver}.0
VersionInfoProductName={#Product}
VersionInfoDescription=NHShelf LAN Setup
SetupIconFile=App\Native.ico
UninstallDisplayIcon={app}\NHShelf.exe
UninstallDisplayName={#Product} {#Ver} LAN
DefaultDirName={localappdata}\Programs\NHShelf
DefaultGroupName=NHShelf
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
CloseApplications=yes
CloseApplicationsFilter=NHShelf.exe
RestartApplications=no
WizardStyle=modern dynamic
DisableWelcomePage=no
DisableDirPage=no
DisableProgramGroupPage=yes
AllowNoIcons=yes
OutputDir=dist
OutputBaseFilename=NHShelf-{#Ver}-LAN-Windows-x64-Setup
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
zh.Demo=离线演示
en.Demo=Offline demo
zh.OpenNow=运行 NHShelf
en.OpenNow=Launch NHShelf

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Payload}\NHShelf.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\aspnetcorev2_inprocess.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\D3DCompiler_47_cor3.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\PenImc_cor3.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\PresentationNative_cor3.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\vcruntime140_cor3.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\wpfgfx_cor3.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\nhshelf_core.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\nhshelf_pixels.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\licenses\NHShelf-Core.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#Payload}\licenses\NHShelf-Pixels.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#Payload}\Demo.cmd"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\GUIDE.zh-CN.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\GUIDE.en.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\THIRD-PARTY.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\icons\NHShelf.ico"; DestDir: "{app}\icons"; Flags: ignoreversion
Source: "{#Payload}\icons\NHShelf-Dark.ico"; DestDir: "{app}\icons"; Flags: ignoreversion
Source: "{#Payload}\licenses\microsoft.aspnetcore.app.runtime.win-x64-LICENSE.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#Payload}\licenses\microsoft.aspnetcore.app.runtime.win-x64-THIRD-PARTY-NOTICES.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#Payload}\licenses\microsoft.netcore.app.runtime.win-x64-LICENSE.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#Payload}\licenses\microsoft.netcore.app.runtime.win-x64-THIRD-PARTY-NOTICES.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#Payload}\licenses\microsoft.windowsdesktop.app.runtime.win-x64-LICENSE.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#Payload}\licenses\sixlabors.imagesharp-LICENSE.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion

[Icons]
Name: "{group}\NHShelf"; Filename: "{app}\NHShelf.exe"; WorkingDir: "{app}"
Name: "{group}\NHShelf {cm:Demo}"; Filename: "{app}\NHShelf.exe"; Parameters: "--demo"; WorkingDir: "{app}"
Name: "{userdesktop}\NHShelf"; Filename: "{app}\NHShelf.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\NHShelf.exe"; Description: "{cm:OpenNow}"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent unchecked
