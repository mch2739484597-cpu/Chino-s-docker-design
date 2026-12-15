[Setup]
AppId=LumaDock
Uninstallable=not PortableUpdate
AppName=Chino Docker design
SetupIconFile=Chino Docker design.ico
AppVerName=Chino Docker design v2.3.6
AppVersion=2.3.6
VersionInfoVersion=2.3.6.0
VersionInfoProductTextVersion=2.3.6
UninstallDisplayName=Chino Docker design v2.3.6
DefaultDirName={autopf}\Chino Docker design
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
UsePreviousPrivileges=no
SetupArchitecture=x86
ArchitecturesAllowed=x86compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
UninstallDisplayIcon={app}\Chino Docker design.exe
DisableProgramGroupPage=yes
DisableDirPage=yes
OutputDir=..\outputs
OutputBaseFilename=Chino Docker design-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ChangesEnvironment=no
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "zh"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
zh.AutoStart=登录时启动 Chino Docker design
en.AutoStart=Start Chino Docker design at sign-in
zh.Glass=启用 Windows 透明效果（用于原生开始菜单等系统界面）
en.Glass=Enable Windows transparency effects for Start and other system surfaces

[Tasks]
Name: "startup"; Description: "{cm:AutoStart}"; Flags: unchecked
Name: "glass"; Description: "{cm:Glass}"; Flags: unchecked

[Files]
Source: "Chino Docker design.exe"; DestDir: "{app}"; Flags: ignoreversion; Check: Use64Files
Source: "x86\Chino Docker design.exe"; DestDir: "{app}"; Flags: ignoreversion; Check: not Use64Files

Source: "ChinoDesktopRecovery.exe"; DestDir: "{app}"; Flags: ignoreversion; Check: Use64Files
Source: "x86\ChinoDesktopRecovery.exe"; DestDir: "{app}"; Flags: ignoreversion; Check: not Use64Files
Source: "Microsoft.Web.WebView2.Core.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "Microsoft.Web.WebView2.Wpf.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "WebView2Loader.dll"; DestDir: "{app}"; Flags: ignoreversion; Check: Use64Files
Source: "x86\WebView2Loader.dll"; DestDir: "{app}"; Flags: ignoreversion; Check: not Use64Files
Source: "LumaGenie.dll"; DestDir: "{app}"; Flags: ignoreversion; Check: Use64Files
Source: "x86\LumaGenie.dll"; DestDir: "{app}"; Flags: ignoreversion; Check: not Use64Files
Source: "ChinoShortcutStyle.exe"; DestDir: "{app}"; Flags: ignoreversion; Check: Use64Files
Source: "x86\ChinoShortcutStyle.exe"; DestDir: "{app}"; Flags: ignoreversion; Check: not Use64Files
Source: "LumaWindowAction.exe"; DestDir: "{app}"; Flags: ignoreversion; Check: Use64Files
Source: "x86\LumaWindowAction.exe"; DestDir: "{app}"; Flags: ignoreversion; Check: not Use64Files
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "tour\tour*.png"; Flags: dontcopy
Source: "..\outputs\Chino Docker design 使用说明.html"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\outputs\Chino Docker design 功能导览.html"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\docs\多屏使用说明.md"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
Type: files; Name: "{autoprograms}\Luma Dock.lnk"; Check: not PortableUpdate
Type: files; Name: "{autoprograms}\Luma Dock 设置.lnk"; Check: not PortableUpdate
Type: files; Name: "{autoprograms}\Luma Dock 使用说明.lnk"; Check: not PortableUpdate
Type: files; Name: "{app}\LumaDock.exe"; Check: not PortableUpdate
Type: files; Name: "{app}\Luma Dock 使用说明.html"; Check: not PortableUpdate

[Icons]
Name: "{autoprograms}\Chino Docker design"; Filename: "{app}\Chino Docker design.exe"; Check: not PortableUpdate
Name: "{autoprograms}\Chino Docker design 设置"; Filename: "{app}\Chino Docker design.exe"; Parameters: "--settings"; Check: not PortableUpdate
Name: "{autoprograms}\Chino Docker design 使用说明"; Filename: "{app}\Chino Docker design 使用说明.html"; Check: not PortableUpdate

[Run]
Filename: "{app}\ChinoShortcutStyle.exe"; Parameters: "restore"; Flags: runhidden waituntilterminated; Check: IsAdminInstallMode and NeedsMachineRepair
Filename: "{app}\ChinoShortcutStyle.exe"; Parameters: "migrate"; Flags: runasoriginaluser waituntilterminated
Filename: "{app}\ChinoShortcutStyle.exe"; Parameters: "refresh"; Flags: runasoriginaluser waituntilterminated; Check: ShouldRefreshIcons
Filename: "{app}\Chino Docker design.exe"; Parameters: "--install-options {code:UserOptions}"; Flags: runasoriginaluser waituntilterminated; Check: ApplyInstallOptions
Filename: "{app}\Chino Docker design.exe"; Parameters: "--from-setup"; Flags: nowait runasoriginaluser

[UninstallRun]
Filename: "{app}\Chino Docker design.exe"; Parameters: "--remove-startup"; Flags: runhidden waituntilterminated skipifdoesntexist; RunOnceId: "ChinoDockStartupCleanup"
Filename: "{app}\ChinoShortcutStyle.exe"; Parameters: "restore"; Flags: runhidden waituntilterminated; Check: IsAdminInstallMode and NeedsMachineRepair; RunOnceId: "ChinoShortcutRestore"
Filename: "{app}\ChinoShortcutStyle.exe"; Parameters: "migrate"; Flags: waituntilterminated; RunOnceId: "ChinoShortcutMigrate"
Filename: "{app}\ChinoShortcutStyle.exe"; Parameters: "refresh"; Flags: waituntilterminated; RunOnceId: "ChinoShortcutRefresh"

[Code]
function PortableUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:PORTABLEUPDATE|0}') = '1';
end;

const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  ThemeKey = 'Software\Microsoft\Windows\CurrentVersion\Themes\Personalize';
  StateKey = 'Software\LumaDock\Installer';

var
  TourPages: array[0..6] of TWizardPage;
  Clips: array[0..6] of TPanel;
  Strips: array[0..6] of TBitmapImage;
  Timer: NativeUInt;
  ActiveDemo, FrameIndex: Integer;
  LoadedTasks: Boolean;
  KeepOptions: Boolean;

function Use64Files(): Boolean;
begin
  Result := IsX64Compatible and ((not PortableUpdate) or (ExpandConstant('{param:PORTABLEARCH|64}') = '64'));
end;

function SetTimer(Wnd: HWND; EventID: NativeUInt; Millis: Cardinal; Callback: NativeInt): NativeUInt;
  external 'SetTimer@user32.dll stdcall';
function KillTimer(Wnd: HWND; EventID: NativeUInt): Boolean;
  external 'KillTimer@user32.dll stdcall';

procedure AdvanceDemo(Wnd: HWND; Msg: Cardinal; Id: NativeUInt; Time: Cardinal);
begin
  if ActiveDemo < 0 then Exit;
  FrameIndex := (FrameIndex + 1) mod 16;
  Strips[ActiveDemo].Left := -FrameIndex * Clips[ActiveDemo].ClientWidth;
end;

procedure MakeDemo(I, AfterID: Integer; Title, Body: String);
var LabelText: TNewStaticText;
begin
  TourPages[I] := CreateCustomPage(AfterID, Title, Format('%d / 7', [I+1]));
  Clips[I] := TPanel.Create(TourPages[I]);
  Clips[I].Parent := TourPages[I].Surface;
  Clips[I].Width := TourPages[I].SurfaceWidth;
  Clips[I].Height := Clips[I].Width * 168 div 512;
  Clips[I].BevelOuter := bvNone;
  Strips[I] := TBitmapImage.Create(TourPages[I]);
  Strips[I].Parent := Clips[I];
  Strips[I].AutoSize := False;
  Strips[I].Stretch := True;
  Strips[I].Width := Clips[I].ClientWidth * 16;
  Strips[I].Height := Clips[I].ClientHeight;
  LabelText := TNewStaticText.Create(TourPages[I]);
  LabelText.Parent := TourPages[I].Surface;
  LabelText.Top := Clips[I].Height + ScaleY(12);
  LabelText.Width := TourPages[I].SurfaceWidth;
  LabelText.AutoSize := False;
  LabelText.WordWrap := True;
  LabelText.Height := TourPages[I].SurfaceHeight - LabelText.Top;
  LabelText.Caption := Body;
end;

var RefreshOldIcons: Boolean;
function NeedsMachineRepair(): Boolean;
var Code: Integer;
begin
  Result := Exec(ExpandConstant('{app}\ChinoShortcutStyle.exe'), 'check', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 10);
  if Result then RefreshOldIcons := True;
end;

function ShouldRefreshIcons(): Boolean;
begin
  Result := RefreshOldIcons;
end;

procedure InitializeWizard();
begin
  ActiveDemo := -1;
  MakeDemo(0, wpWelcome, 'Dock 与窗口预览', '把应用拖进 Dock 即可固定。按住栏内图标拖动可调整顺序。右键打开应用任务、固定或关闭窗口。悬停查看预览，“…”菜单可以切换窗口。');
  MakeDemo(1, TourPages[0].ID, '开始菜单与启动台', '按 Windows 键或点击开始图标，输入应用名称即可搜索。点字母跳转到分组，点九宫格进入启动台。');
  MakeDemo(2, TourPages[1].ID, '启动、最小化与还原', '固定应用从对应图标展开。点击最小化时窗口收向 Dock，再点图标即可还原。可在设置中切回 Windows 动画。');
  MakeDemo(3, TourPages[2].ID, '顶部栏与控制中心', '从顶部栏打开网络、蓝牙、音频、亮度、电源和日历，点击箭头展开系统托盘。支持音量提示和聊天提醒。');
  MakeDemo(4, TourPages[3].ID, '灵动岛', '点按灵动岛展开播放控件。右键或长按打开更多工具，使用控制中心、天气和 AI 助手。');
  MakeDemo(5, TourPages[4].ID, '桌面图标与留白', '为 Dock 留出桌面空间并居中显示长标签。双击桌面空白处可隐藏或显示图标，菜单中可恢复原排列。');
  MakeDemo(6, TourPages[5].ID, '独立开关与登录启动', '从 Dock 中的“…”打开“设置”，可分别调整四个面板的玻璃外观，并在“启动与维护”选择普通或优先启动。关闭 Dock 后仍可从开始菜单打开设置。');
end;

procedure CurPageChanged(CurPageID: Integer);
var I: Integer; Pic, Tasks: String;
begin
  if Timer <> 0 then begin KillTimer(0, Timer); Timer := 0; end;
  ActiveDemo := -1;
  if WizardSilent then Exit;
  if (CurPageID = wpSelectTasks) and not LoadedTasks then begin
    LoadedTasks := True;
    if (FileExists(ExpandConstant('{app}\Chino Docker design.exe')) or FileExists(ExpandConstant('{app}\LumaDock.exe'))) and
       (ExpandConstant('{param:TASKS|}') = '') and (ExpandConstant('{param:MERGETASKS|}') = '') then begin
      if RegValueExists(HKCU, RunKey, 'LumaDock') or RegValueExists(HKCU, 'Software\LumaDock\Startup', 'PriorityPath')
        then Tasks := 'startup' else Tasks := '!startup';
      if WizardIsTaskSelected('glass') then Tasks := Tasks + ',glass' else Tasks := Tasks + ',!glass';
      WizardSelectTasks(Tasks);
    end;
  end;
  for I := 0 to 6 do if CurPageID = TourPages[I].ID then begin
    Pic := Format('tour%d.png', [I]);
    if not FileExists(ExpandConstant('{tmp}\') + Pic) then ExtractTemporaryFile(Pic);
    Strips[I].PngImage.LoadFromFile(ExpandConstant('{tmp}\') + Pic);
    ActiveDemo := I; FrameIndex := 0; Strips[I].Left := 0;
    Timer := SetTimer(0, 0, 130, CreateCallback(@AdvanceDemo));
    Break;
  end;
end;

procedure DeinitializeSetup();
begin
  ActiveDemo := -1;
  if Timer <> 0 then KillTimer(0, Timer);
end;

function StopDock(): Boolean;
var Code: Integer; Exe: String;
begin
  Exe := ExpandConstant('{app}\Chino Docker design.exe');
  if not FileExists(Exe) then Exe := ExpandConstant('{app}\LumaDock.exe');
  Result := True;
  if FileExists(Exe) and CheckForMutexes('Local\LumaDock.73B119') then
    Result := Exec(Exe, '--stop', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  RefreshOldIcons := FileExists(ExpandConstant('{app}\Chino Docker design.exe')) or
    RegValueExists(HKLM32, 'SOFTWARE\Chino Docker design\Shortcut overlay', 'Owned');
  if IsWin64 then RefreshOldIcons := RefreshOldIcons or
    RegValueExists(HKLM64, 'SOFTWARE\Chino Docker design\Shortcut overlay', 'Owned');
  KeepOptions := (ExpandConstant('{param:KEEPSETTINGS|0}') = '1') and
    FileExists(ExpandConstant('{app}\Chino Docker design.exe'));
  if not StopDock() then Result := '请先从 Dock 菜单退出 Chino Docker design，再重试。';
end;

function ApplyInstallOptions(): Boolean;
begin
  Result := not KeepOptions;
end;

function UserOptions(Param: String): String;
begin
  if WizardIsTaskSelected('startup') then Result := 'startup' else Result := 'manual';
  if WizardIsTaskSelected('glass') then Result := Result + ' glass';
end;

function InitializeUninstall(): Boolean;
begin
  Result := StopDock();
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var Prior, Current: Cardinal; Value: String;
begin
  if Step <> usUninstall then Exit;
  if RegQueryStringValue(HKCU, RunKey, 'LumaDock', Value) and
     ((Value = '"' + ExpandConstant('{app}\Chino Docker design.exe') + '"') or
      (Value = '"' + ExpandConstant('{app}\Chino Docker design.exe') + '" --startup')) then
    RegDeleteValue(HKCU, RunKey, 'LumaDock');
  if RegQueryDWordValue(HKCU, StateKey, 'PriorTransparency', Prior) and
     RegQueryDWordValue(HKCU, ThemeKey, 'EnableTransparency', Current) and (Current = 1) then begin
    if Prior = 2 then RegDeleteValue(HKCU, ThemeKey, 'EnableTransparency')
    else RegWriteDWordValue(HKCU, ThemeKey, 'EnableTransparency', Prior);
    SendBroadcastMessage($001A, 0, 0);
  end;
  RegDeleteValue(HKCU, StateKey, 'PriorTransparency');
  RegDeleteKeyIfEmpty(HKCU, StateKey);
end;
