#define Product "NHShelf"
#define Ver "6.1.2"
#define Project "https://github.com/styxyyc/NHShelf"

[Setup]
AppId=NHShelf.Preview.{#BuildTag}
AppName={#Product} Preview {#BuildTag}
AppVersion={#Ver}
AppVerName={#Product} Preview {#BuildTag} {#Ver}
AppPublisher=styxyyc
AppPublisherURL={#Project}
AppSupportURL={#Project}/issues
AppUpdatesURL={#Project}/releases
VersionInfoVersion={#Ver}.0
VersionInfoProductName={#Product}
VersionInfoDescription=NHShelf Setup
SetupIconFile=App\Native.ico
UninstallDisplayIcon={app}\NHShelf.exe
UninstallDisplayName={#Product} Preview {#BuildTag} {#Ver}
DefaultDirName={localappdata}\Programs\NHShelf-Preview-{#BuildTag}
DefaultGroupName=NHShelf Preview {#BuildTag}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
CloseApplications=no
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
UsePreviousTasks=no
UsePreviousAppDir=no
UsePreviousGroup=no
AllowNoIcons=yes
OutputBaseFilename=NHShelf-Preview-{#BuildTag}-Setup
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
zh.Occupied=请为体验版选择新的或空的文件夹。不会覆盖已有安装或文件。
en.Occupied=Choose a new or empty folder. Existing installations and files will not be overwritten.
zh.OpenWith=将 NHShelf 添加到 CBZ 和 ZIP 的“打开方式”（不更改默认应用）
en.OpenWith=Add NHShelf to Open with for CBZ and ZIP (keep default apps)

#define Shortcut "NHShelf Preview " + BuildTag
#include "ShelfWizard.iss"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked
Name: "openwith"; Description: "{cm:OpenWith}"; Flags: unchecked

[Registry]
Root: HKCU; Subkey: "Software\Classes\NHShelfPreview{#BuildTag}.Archive"; ValueType: string; ValueData: "NHShelf Preview {#BuildTag}"; Flags: uninsdeletekey; Tasks: openwith
Root: HKCU; Subkey: "Software\Classes\NHShelfPreview{#BuildTag}.Archive\DefaultIcon"; ValueType: string; ValueData: """{app}\NHShelf.exe"",0"; Tasks: openwith
Root: HKCU; Subkey: "Software\Classes\NHShelfPreview{#BuildTag}.Archive\shell\open\command"; ValueType: string; ValueData: """{app}\NHShelf.exe"" ""%1"""; Tasks: openwith
Root: HKCU; Subkey: "Software\Classes\.cbz\OpenWithProgids"; ValueType: string; ValueData: ""; ValueName: "NHShelfPreview{#BuildTag}.Archive"; Flags: uninsdeletevalue; Tasks: openwith
Root: HKCU; Subkey: "Software\Classes\.zip\OpenWithProgids"; ValueType: string; ValueData: ""; ValueName: "NHShelfPreview{#BuildTag}.Archive"; Flags: uninsdeletevalue; Tasks: openwith

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: onlyifdoesntexist recursesubdirs createallsubdirs

[Icons]
Name: "{group}\NHShelf Preview {#BuildTag}"; Filename: "{app}\NHShelf.exe"; WorkingDir: "{app}"; Tasks: startmenu
Name: "{userdesktop}\NHShelf Preview {#BuildTag}"; Filename: "{app}\NHShelf.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Code]
function TargetAvailable: Boolean;
var
  Path: String;
  Entry: TFindRec;
begin
  Path := WizardDirValue;
  Result := False;
  if FileExists(Path) then exit;
  if not DirExists(Path) then begin
    Result := True;
    exit;
  end;
  if not FindFirst(AddBackslash(Path) + '*', Entry) then exit;
  try
    repeat
      if (Entry.Name <> '.') and (Entry.Name <> '..') then exit;
    until not FindNext(Entry);
    Result := True;
  finally
    FindClose(Entry);
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = wpSelectDir then begin
    Result := TargetAvailable;
    if not Result then
      SuppressibleMsgBox(CustomMessage('Occupied'), mbError, MB_OK, IDOK);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not TargetAvailable then Result := CustomMessage('Occupied');
end;
