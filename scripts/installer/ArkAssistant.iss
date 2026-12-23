#ifndef ReleaseDir
  #error ReleaseDir must name verified application files.
#endif
#ifndef RuntimeVersion
  #error Runtime metadata must be supplied by package-installer.ps1.
#endif

[Setup]
AppId={{F1446AE4-95D2-4D97-A4E6-2116ED613818}
PrivilegesRequired=admin
AppName=方舟助手
AppVersion={#AppVersion}
VersionInfoVersion={#FileVersion}
DefaultDirName=D:\Program Files\ArkAssistant
UsePreviousAppDir=yes
UsePreviousTasks=yes
DisableDirPage=no
DisableProgramGroupPage=yes
DisableWelcomePage=yes
AlwaysShowDirOnReadyPage=yes
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
MinVersion=10.0.17763
WizardStyle=modern
WizardResizable=yes
UninstallDisplayIcon={app}\ArkAssistant.exe
UninstallDisplayName=方舟助手 {#AppVersion}
Compression=lzma2
SolidCompression=yes
OutputDir={#OutputDir}
OutputBaseFilename={#OutputName}
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "chinesesimp"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Messages]
ButtonBack=< 上一步(&B)
ButtonNext=下一步(&N) >
ButtonInstall=安装(&I)
ButtonCancel=取消(&C)
ButtonFinish=完成(&F)
ButtonOK=确定(&O)
ButtonWizardBrowse=浏览(&R)...
ButtonBrowse=浏览(&R)...
ButtonStopDownload=停止下载(&S)
SelectDirBrowseLabel=安装目录(&D)：可以直接输入路径，或选择“浏览”。
FinishedLabelNoIcons=方舟助手已安装完成。

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式(&D)"

[Files]
Source: "{#ReleaseDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,docs\*,docs,开始使用.*,README*,AGENTS.md,notes\*,notes,manifest.json,*provenance.json,data\*,data,installed.flag"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "installed.flag"; DestDir: "{app}"; Flags: ignoreversion
Source: "runtime.ps1"; Flags: dontcopy
Source: "runtime.json"; Flags: dontcopy

[Icons]
Name: "{autodesktop}\方舟助手"; Filename: "{app}\ArkAssistant.exe"; WorkingDir: "{app}"; Tasks: desktopicon
Name: "{autoprograms}\方舟助手"; Filename: "{app}\ArkAssistant.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\ArkAssistant.exe"; Description: "运行方舟助手(&R)"; WorkingDir: "{app}"; Flags: postinstall unchecked nowait skipifsilent runasoriginaluser

[InstallDelete]
Type: files; Name: "{app}\开始使用.md"; Check: PreviousInstallation
Type: files; Name: "{app}\manifest.json"; Check: PreviousInstallation
Type: files; Name: "{app}\tools\provenance.json"; Check: PreviousInstallation
Type: files; Name: "{app}\tools\ve-provenance.json"; Check: PreviousInstallation
Type: files; Name: "{app}\tools\keyapi-provenance.json"; Check: PreviousInstallation
Type: files; Name: "{app}\docs\acceptance-audit.md"; Check: PreviousInstallation
Type: files; Name: "{app}\docs\installer-guide.md"; Check: PreviousInstallation
Type: files; Name: "{app}\docs\portable-readme.md"; Check: PreviousInstallation
Type: files; Name: "{app}\docs\project-structure.md"; Check: PreviousInstallation
Type: files; Name: "{app}\docs\support-matrix.md"; Check: PreviousInstallation
Type: files; Name: "{app}\docs\user-guide.md"; Check: PreviousInstallation
Type: files; Name: "{app}\docs\validation.md"; Check: PreviousInstallation
Type: dirifempty; Name: "{app}\docs"; Check: PreviousInstallation

[Code]
var
  RuntimeDownload: TDownloadWizardPage;
  RuntimeProgress: TOutputMarqueeProgressWizardPage;
  RuntimeReady, RuntimeNeedsRestart: Boolean;

function PreviousInstallation: Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\installed.flag')) and FileExists(ExpandConstant('{app}\ArkAssistant.exe'));
end;

function RuntimeHelper(const Mode: String): Integer;
var
  Parameters: String;
begin
  if not FileExists(ExpandConstant('{tmp}\runtime.ps1')) then ExtractTemporaryFile('runtime.ps1');
  if not FileExists(ExpandConstant('{tmp}\runtime.json')) then ExtractTemporaryFile('runtime.json');
  Parameters := '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
    ExpandConstant('{tmp}\runtime.ps1') + '" -Mode ' + Mode;
  if Mode = 'Verify' then
    Parameters := Parameters + ' -PackagePath "' + ExpandConstant('{tmp}\windowsdesktop-runtime.exe') + '"';
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Parameters,
      '', SW_HIDE, ewWaitUntilTerminated, Result) then
    Result := -1;
end;

procedure InitializeWizard;
begin
  WizardForm.DirEdit.TabOrder := 0;
  WizardForm.DirBrowseButton.TabOrder := 1;
  WizardForm.SelectDirBrowseLabel.FocusControl := WizardForm.DirEdit;
  RuntimeDownload := CreateDownloadPage('下载运行环境', '正在从微软官方下载 .NET {#RuntimeVersion} 桌面运行时（x64）。', nil);
  RuntimeProgress := CreateOutputMarqueeProgressPage('准备运行环境', '请稍候。');
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Code: Integer;
begin
  Result := True;
  if CurPageID = wpSelectDir then begin
    if not DirExists(ExtractFileDrive(WizardDirValue) + '\') then begin
      MsgBox('所选磁盘不可用，请输入或浏览选择其他安装目录。', mbError, MB_OK);
      Result := False;
    end;
    exit;
  end;
  if (CurPageID <> wpReady) or RuntimeReady then exit;
  Result := False;
  RuntimeProgress.SetText('正在检查 .NET 10 桌面运行时（x64）...', '');
  RuntimeProgress.Show;
  try
    Code := RuntimeHelper('Check');
  finally
    RuntimeProgress.Hide;
  end;
  if Code = 0 then begin
    RuntimeReady := True;
    Result := True;
    exit;
  end;
  if Code <> 10 then begin
    MsgBox('运行环境检查失败。请检查 Windows PowerShell 是否可用，然后点击“安装”重试。', mbError, MB_OK);
    exit;
  end;
  if WizardSilent then begin
    Log('Missing desktop runtime; unattended downloads are not authorized.');
    exit;
  end;
  if MsgBox('方舟助手需要 .NET 10 桌面运行时（x64）。是否从微软官方下载并安装？' + #13#10 +
      '下载版本：{#RuntimeVersion}。选择“否”可返回，已有选项会保留。', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) <> IDYES then exit;
  RuntimeDownload.Clear;
  RuntimeDownload.Add('{#RuntimeUrl}', 'windowsdesktop-runtime.exe', '{#RuntimeSha256}');
  RuntimeDownload.Show;
  try
    try
      RuntimeDownload.Download;
    except
      if not RuntimeDownload.AbortedByUser then
        MsgBox('运行环境下载失败：' + GetExceptionMessage + #13#10 + '可点击“安装”重试，或取消安装。', mbError, MB_OK);
      exit;
    end;
  finally
    RuntimeDownload.Hide;
  end;
  RuntimeProgress.SetText('正在验证运行环境的完整性和微软签名...', '');
  RuntimeProgress.Show;
  try
    Code := RuntimeHelper('Verify');
  finally
    RuntimeProgress.Hide;
  end;
  if Code <> 0 then begin
    MsgBox('运行环境文件校验或微软签名验证失败，未运行此文件。请检查网络及系统时间后重试。', mbError, MB_OK);
    exit;
  end;
  RuntimeProgress.SetText('正在安装 .NET 桌面运行时，请等待安装程序结束...', '');
  RuntimeProgress.Show;
  try
    if not Exec(ExpandConstant('{tmp}\windowsdesktop-runtime.exe'), '/install /quiet /norestart',
        '', SW_HIDE, ewWaitUntilTerminated, Code) then Code := -1;
  finally
    RuntimeProgress.Hide;
  end;
  if (Code <> 0) and (Code <> 3010) then begin
    MsgBox('运行环境安装失败，错误码：' + IntToStr(Code) + '。可点击“安装”重试，或取消安装。', mbError, MB_OK);
    exit;
  end;
  RuntimeNeedsRestart := Code = 3010;
  if RuntimeHelper('Check') <> 0 then begin
    MsgBox('运行环境仍未通过检查。请重启电脑后重试；若设置过 DOTNET_ROOT，请检查其指向的运行环境。', mbError, MB_OK);
    exit;
  end;
  RuntimeReady := True;
  Result := True;
end;

function NeedRestart: Boolean;
begin
  Result := RuntimeNeedsRestart;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if RuntimeHelper('Check') <> 0 then
    Result := '缺少可用的 .NET 10 桌面运行时（x64）。请先安装运行环境，再重试方舟助手安装。';
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpFinished then WizardForm.NoRadio.Checked := True;
end;
