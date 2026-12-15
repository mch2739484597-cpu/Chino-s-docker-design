; Interactive prerequisite for the single verified Windows build shown below.
; Release assets are downloaded from their publishers at install time.
[Setup]
AppId=ChinoMusicPlugins3145
AppName=Chino 网易云音乐联动组件
AppVersion=1.1
AppVerName=Chino 网易云音乐联动组件（仅限网易云 3.1.45.205680 x64）
SetupIconFile=Chino Docker design.ico
DefaultDirName={autopf}\Chino Music Integration
UninstallDisplayName=Chino 网易云音乐联动组件
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=no
UsePreviousAppDir=no
UsePreviousLanguage=no
WizardStyle=modern
CloseApplications=no
RestartApplications=no
OutputDir=..\outputs\v2.3.6
OutputBaseFilename=Chino.NetEase.3.1.45.x64.Setup
MinVersion=10.0

[Languages]
Name: "zh"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Messages]
WelcomeLabel1=网易云音乐实时进度
WelcomeLabel2=仅适用于默认目录的网易云音乐 3.1.45.205680（64 位）。%n%n从 GitHub 下载并校验 BetterNCM 1.3.4 和 InfLink-rs 3.4.0，保留已匹配的插件。%n%n这两个第三方组件会在网易云内运行。BetterNCM 已存档且未签名，InfLink-rs 作者未确认此客户端版本。请了解风险后再继续。
FinishedLabel=文件已安装。请完全退出并重开网易云音乐，播放歌曲后在 Chino 的「网易云音乐联动」中查看时间轴。%n%n如有异常，请先退出网易云音乐，再从 Windows「已安装的应用」卸载「Chino 网易云音乐联动组件」。

[Files]
Source: "{tmp}\BetterNCMII.dll"; DestDir: "{autopf}\NetEase\CloudMusic"; DestName: "msimg32.dll"; Flags: external onlyifdoesntexist; ExternalSize: 1204224
Source: "{tmp}\InfLink-rs.plugin"; DestDir: "C:\betterncm\plugins"; Flags: external onlyifdoesntexist; ExternalSize: 1637976; Check: NeedPlugin

[Code]
const
  ClientDigest = '0d1dc654f65831bcdf5dd6c21650a1440dfc717c5d59366c74dd0f06172bb43c';
  ManagerDigest = 'a7c77af418d7940e63faa58ea036fba1f4baad497947109ea52ed78c8e86608f';
  PluginDigest = '7d0b7b863b072a99b88eb614c788099315e690920889aaca22685d3663661468';
  PluginPath = 'C:\betterncm\plugins\InfLink-rs.plugin';
var
  Page: TDownloadWizardPage;
  Accel: TNewCheckBox;
  DownloadPlugin: Boolean;

function NeedPlugin(): Boolean;
begin
  Result := DownloadPlugin;
end;

function Attrs(Path: String): LongWord;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function Linked(Path: String): Boolean;
var A: LongWord;
begin
  A := Attrs(Path);
  Result := (A <> $FFFFFFFF) and ((A and $400) <> 0);
end;

function ConfirmTarget(): String;
var
  Root, Client, Profile: String;
  Found: TFindRec;
begin
  Root := ExpandConstant('{autopf}\NetEase\CloudMusic');
  Client := Root + '\cloudmusic.exe';
  Result := '仅适用于默认安装位置的 64 位网易云音乐 3.1.45.205680。其他版本请使用独立 InfLink-rs 安装助手。';
  if not FileExists(Client) then exit;
  if CompareText(GetSHA256OfFile(Client),ClientDigest) <> 0 then exit;
  Result := '检测到目录链接或自定义 BetterNCM 目录。请改用独立安装助手。';
  if Linked(ExpandConstant('{autopf}\NetEase')) or Linked(Root) or Linked(Client) or Linked('C:\betterncm') or Linked('C:\betterncm\plugins') or Linked(PluginPath) then exit;
  Profile := GetEnv('BETTERNCM_PROFILE');
  if (Profile <> '') and (CompareText(RemoveBackslashUnlessRoot(Profile),'C:\betterncm') <> 0) then exit;
  Result := '检测到已有目录扩展，已保留原文件。请使用独立助手安装或检查 InfLink-rs。';
  if FileExists(Root + '\msimg32.dll') or Linked(Root + '\msimg32.dll') then exit;
  Result := '发现之前停用的插件。请在联动助手里先处理原有版本。';
  if not FileExists(PluginPath) and FileExists(PluginPath + '.disabled') then exit;
  Result := '发现其他版本的 InfLink，未覆盖。请先通过 BetterNCM 检查已有插件。';
  if FindFirst('C:\betterncm\plugins\*inflink*.plugin',Found) then
  begin
    try
      repeat
        if CompareText(Found.Name,'InfLink-rs.plugin') <> 0 then exit;
        if CompareText(GetSHA256OfFile(PluginPath),PluginDigest) <> 0 then exit;
      until not FindNext(Found);
    finally
      FindClose(Found);
    end;
  end;
  Result := '';
end;

function InitializeSetup(): Boolean;
var Error: String;
begin
  Result := False;
  if WizardSilent then exit;
  Error := ConfirmTarget();
  if Error <> '' then begin MsgBox(Error,mbInformation,MB_OK);exit;end;
  Result := True;
end;

procedure InitializeWizard();
var Pref: Cardinal; Mode: String;
begin
  Page := CreateDownloadPage('正在下载网易云联动组件','正在核对上游发布文件的 SHA-256，请稍候。',nil);
  Page.ShowBaseNameInsteadOfUrl := True;
  Accel := TNewCheckBox.Create(WizardForm);
  Accel.Parent := WizardForm.WelcomePage;
  Accel.Left := WizardForm.WelcomeLabel2.Left;
  Accel.Width := WizardForm.WelcomeLabel2.Width;
  Accel.Height := ScaleY(26);
  Accel.Top := WizardForm.WelcomePage.Height - Accel.Height - ScaleY(8);
  WizardForm.WelcomeLabel2.Height := Accel.Top - WizardForm.WelcomeLabel2.Top - ScaleY(4);
  Accel.Caption := '下载加速（GitHub、GH-Proxy、GHFast）';
  Mode := ExpandConstant('{param:ChinoAccel|auto}');
  if not RegQueryDWordValue(HKCU,'Software\LumaDock\Updates','Accelerate',Pref) then Pref := 1;
  Accel.Checked := (Mode = '1') or ((Mode = 'auto') and (Pref <> 0));
end;

function DownloadMode(): String;
begin
  if Accel.Checked then Result := '自动换线（GitHub、GH-Proxy、GHFast）'
  else Result := '仅使用 GitHub 官方线路';
end;

function UpdateReadyMemo(Space,NewLine,MemoUserInfoInfo,MemoDirInfo,MemoTypeInfo,MemoComponentsInfo,MemoGroupInfo,MemoTasksInfo: String): String;
begin
  Result := '即将安装两个第三方组件。点击「安装」表示同意让它们随网易云音乐运行。' + NewLine + NewLine +
    'BetterNCM 1.3.4（未签名，已存档）' + NewLine + 'github.com/std-microblock/chromatic' + NewLine +
    ExpandConstant('{autopf}\NetEase\CloudMusic\msimg32.dll') + NewLine + NewLine +
    'InfLink-rs 3.4.0' + NewLine + 'github.com/apoint123/inflink-rs' + NewLine + PluginPath + NewLine + NewLine +
    DownloadMode() + NewLine + '每个文件均校验 SHA-256。已安装的同版本插件将保留。';
end;

{ Route hints are identifiers. URLs and expected hashes never come from the command line. }
function DownloadVerified(URL, FileName, Digest, Preferred: String): String;
var I, N: Integer; Routes: array[0..2] of String; Prefix, Tmp: String;
begin
  Result := '';
  Routes[0] := '';
  Routes[1] := 'https://gh-proxy.org/';
  Routes[2] := 'https://ghfast.top/';
  N := 0;
  if Accel.Checked then begin
    N := 2;
    if Preferred = 'proxy' then begin Routes[0] := Routes[1]; Routes[1] := ''; end
    else if Preferred = 'fast' then begin Routes[0] := Routes[2]; Routes[2] := ''; end;
  end;
  Tmp := ExpandConstant('{tmp}\') + FileName;
  for I := 0 to N do begin
    Prefix := Routes[I];
    Page.Clear;
    Page.Add(Prefix + URL, FileName, Digest);
    try
      Page.Download;
      if CompareText(GetSHA256OfFile(Tmp),Digest) <> 0 then RaiseException('SHA-256 校验失败');
      Result := '';
      exit;
    except
      Result := GetExceptionMessage;
      if Page.AbortedByUser then begin Result := '已取消下载，未安装组件。'; exit; end;
      Log('Download failed for ' + FileName + ' on route ' + IntToStr(I) + '.');
      if FileExists(Tmp) then DeleteFile(Tmp);
    end;
  end;
  Result := FileName + ' 下载或校验失败。请检查网络或切换下载加速设置后重试。' + #13#10 + Result;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := ConfirmTarget();
  if Result <> '' then exit;
  DownloadPlugin := not FileExists(PluginPath);
  Page.Show;
  try
    try
      Result := DownloadVerified('https://github.com/std-microblock/chromatic/releases/download/1.3.4/BetterNCMII.dll',
        'BetterNCMII.dll',ManagerDigest,ExpandConstant('{param:ManagerRoute|github}'));
      if Result <> '' then exit;
      if DownloadPlugin then begin
        Result := DownloadVerified('https://github.com/apoint123/inflink-rs/releases/download/v3.4.0/InfLink-rs.plugin',
          'InfLink-rs.plugin',PluginDigest,ExpandConstant('{param:PluginRoute|github}'));
        if Result <> '' then exit;
      end;
      Result := ConfirmTarget();
      if (not DownloadPlugin) and (not FileExists(PluginPath)) then Result := '已有插件发生变化，请重新检测。';
    except
      Result := GetExceptionMessage;
    end;
  finally
    Page.Hide;
  end;
end;

