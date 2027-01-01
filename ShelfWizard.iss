[Setup]
WizardSizePercent=120,105

[LangOptions]
zh.DialogFontName=Microsoft YaHei UI
zh.WelcomeFontName=Microsoft YaHei UI

[Messages]
zh.WizardSelectTasks=快捷方式与文件关联
zh.SelectTasksDesc=选择打开 NHShelf 的方式
zh.SelectTasksLabel2=“打开方式”仅添加选项，保留当前默认应用。
zh.FinishedLabel=[name] 已准备就绪。
en.FinishedLabel=[name] is ready to use.
zh.WelcomeLabel1=安装 NHShelf
en.WelcomeLabel1=Install NHShelf
zh.FinishedHeadingLabel=NHShelf 已安装
en.FinishedHeadingLabel=NHShelf is ready
zh.UninstallStatusLabel=正在卸载 %1。书库、设置和下载文件会保留。
en.UninstallStatusLabel=Removing %1. Your library, settings and downloads will be kept.

[CustomMessages]
zh.StartEntry=在开始菜单中添加 NHShelf 快捷方式
en.StartEntry=Add NHShelf to the Start menu
zh.PinHelp=显示快捷方式，右键选择“固定到‘开始’屏幕”
en.PinHelp=Show shortcut to right-click and select Pin to Start

[Tasks]
Name: "startmenu"; Description: "{cm:StartEntry}"

[Run]
Filename: "{win}\explorer.exe"; Parameters: "/select,""{group}\{#Shortcut}.lnk"""; Description: "{cm:PinHelp}"; Tasks: startmenu; Check: HasStartLink; Flags: postinstall nowait skipifsilent unchecked

[Code]
function HasStartLink: Boolean;
begin
  Result := FileExists(ExpandConstant('{group}\{#Shortcut}.lnk'));
end;

procedure StyleHeading(Title: TNewStaticText);
begin
  if IsDarkInstallMode then Title.Font.Color := $A596FF
  else Title.Font.Color := $4821BF;
end;

procedure BrandPage(Logo: TBitmapImage; Title: TNewStaticText);
var
  Mark: TNewStaticText;
  W: Integer;
begin
  StyleHeading(Title);
  W := Logo.Width;
  Logo.Anchors := [akLeft, akTop];
  Logo.SetBounds((W - ScaleX(76)) div 2, ScaleY(78), ScaleX(76), ScaleX(76));
  Mark := TNewStaticText.Create(WizardForm);
  Mark.Parent := Logo.Parent;
  Mark.AutoSize := False;
  Mark.Alignment := taCenter;
  Mark.Font.Style := [fsBold];
  Mark.Font.Color := Title.Font.Color;
  Mark.SetBounds(0, Logo.Top + Logo.Height + ScaleY(14), W, ScaleY(26));
  Mark.Caption := 'NHShelf  {#Ver}';
end;

procedure InitializeWizard;
begin
  StyleHeading(WizardForm.PageNameLabel);
  with WizardForm.WizardSmallBitmapImage do
    SetBounds(Left + (Width - ScaleX(32)) div 2, Top + (Height - ScaleX(32)) div 2, ScaleX(32), ScaleX(32));
  BrandPage(WizardForm.WizardBitmapImage, WizardForm.WelcomeLabel1);
  BrandPage(WizardForm.WizardBitmapImage2, WizardForm.FinishedHeadingLabel);
end;

procedure InitializeUninstallProgressForm;
begin
  StyleHeading(UninstallProgressForm.PageNameLabel);
end;
