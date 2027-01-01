#define MyAppName "JamesDSP for Windows"
#define MyAppVersion "1.1.1"
#define MyAppPublisher "JamesDSP Windows Port"
#define MyAppExeName "JamesDSP.App.exe"
#define MyCfgExeName "JamesDSP.Configurator.exe"

[Setup]
AppId={{9E8A7C21-4B5D-4F12-A3E9-7C1D8A5B4E01}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\JamesDSP
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
CloseApplications=force
CloseApplicationsFilter={#MyAppExeName}
OutputDir=..\release
OutputBaseFilename=JamesDSP_Windows_Setup_{#MyAppVersion}_x64
SetupIconFile=app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
LicenseFile=..\third_party\libjamesdsp\LICENSE
VersionInfoVersion={#MyAppVersion}.0
VersionInfoProductName={#MyAppName}
VersionInfoDescription={#MyAppName} Setup

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
chinesesimplified.TaskDesktopIcon=创建桌面快捷方式
chinesesimplified.TaskAutoStart=开机自动启动（最小化至系统托盘）
chinesesimplified.TaskHookDefault=安装后自动启用默认音频设备的 APO 音效（智能自动匹配并实时验证）
chinesesimplified.StatusRegisterApo=正在注册 Windows 原生 APO 音频引擎...
chinesesimplified.StatusHookDefault=正在为默认音频设备启用 JamesDSP APO...
chinesesimplified.LaunchApp=立即启动 JamesDSP for Windows
chinesesimplified.RemoveUserDataPrompt=是否同时删除已保存的预设、脚本和配置文件（%ProgramData%\JamesDSP）？
chinesesimplified.AudioRestartFailed=无法自动重启 Windows Audio 服务（Audiosrv，错误码 %1）。请在“服务”中手动启动 Windows Audio 或重启计算机。
chinesesimplified.GroupAdditional=附加选项：
english.TaskDesktopIcon=Create a desktop shortcut
english.TaskAutoStart=Start automatically with Windows (minimized to tray)
english.TaskHookDefault=Automatically enable APO on the default audio device (auto-detect and live-verify)
english.StatusRegisterApo=Registering native Windows APO audio engine...
english.StatusHookDefault=Enabling JamesDSP APO on the default playback device...
english.LaunchApp=Launch JamesDSP for Windows now
english.RemoveUserDataPrompt=Do you also want to remove saved presets, scripts, and configuration files (%ProgramData%\JamesDSP)?
english.AudioRestartFailed=Could not automatically restart the Windows Audio service (Audiosrv, code %1). Please start Windows Audio manually in Services or reboot your PC.
english.GroupAdditional=Additional options:

[Tasks]
Name: "desktopicon"; Description: "{cm:TaskDesktopIcon}"; GroupDescription: "{cm:GroupAdditional}"
Name: "autostart"; Description: "{cm:TaskAutoStart}"; GroupDescription: "{cm:GroupAdditional}"; Flags: unchecked
Name: "hookdefault"; Description: "{cm:TaskHookDefault}"; GroupDescription: "{cm:GroupAdditional}"; Flags: unchecked

[Files]
Source: "..\build\installer_stage\*"; DestDir: "{app}"; Excludes: "JamesDSPAPO.dll"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\build\installer_stage\JamesDSPAPO.dll"; DestDir: "{app}"; Flags: ignoreversion restartreplace

[Icons]
Name: "{autoprograms}\{#MyAppName}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{autoprograms}\{#MyAppName}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "JamesDSP"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyCfgExeName}"; Parameters: "--register-dll ""{app}\JamesDSPAPO.dll"""; StatusMsg: "{cm:StatusRegisterApo}"; Flags: runhidden waituntilterminated
Filename: "{app}\{#MyCfgExeName}"; Parameters: "--install-default-device --mode auto"; StatusMsg: "{cm:StatusHookDefault}"; Flags: runhidden waituntilterminated; Tasks: hookdefault; BeforeInstall: EnsureAudioServiceRunning
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#MyAppExeName}"; Flags: runhidden waituntilterminated; RunOnceId: "KillApp"
Filename: "{app}\{#MyCfgExeName}"; Parameters: "--uninstall-all-devices"; Flags: runhidden waituntilterminated; RunOnceId: "UninstallAllDevices"
Filename: "{app}\{#MyCfgExeName}"; Parameters: "--unregister-dll"; Flags: runhidden waituntilterminated; RunOnceId: "UnregisterDll"

[Code]
var
  AudioServiceStopped: Boolean;

procedure CleanupOldApoDlls(const AppDir: String);
var
  FindRec: TFindRec;
begin
  if FindFirst(AppDir + '\JamesDSPAPO.dll.old_*', FindRec) then
  begin
    try
      repeat
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) = 0 then
        begin
          DeleteFile(AppDir + '\' + FindRec.Name);
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

function IsAudioServiceRunning(): Boolean;
var
  ResultCode: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\cmd.exe'), '/C sc.exe query Audiosrv | find.exe "RUNNING" >nul', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
end;

procedure EnsureAudioServiceRunning();
var
  ResultCode: Integer;
  Ok: Boolean;
begin
  if not AudioServiceStopped then
    Exit;

  Ok := IsAudioServiceRunning();
  if not Ok then
  begin
    Ok := Exec(ExpandConstant('{sys}\net.exe'), 'start Audiosrv', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
    if not Ok then
      Ok := IsAudioServiceRunning();
  end;

  if not Ok then
  begin
    Sleep(500);
    Ok := Exec(ExpandConstant('{sys}\net.exe'), 'start Audiosrv', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0);
    if not Ok then
      Ok := IsAudioServiceRunning();
  end;

  if not Ok then
  begin
    Log('Failed to restart Audiosrv service; exit code=' + IntToStr(ResultCode));
    if not WizardSilent then
      MsgBox(FmtMessage(CustomMessage('AudioRestartFailed'), [IntToStr(ResultCode)]), mbError, MB_OK);
  end;

  AudioServiceStopped := False;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  AppDir: String;
  DllPath: String;
  ResultCode: Integer;
  Retries: Integer;
begin
  if CurStep = ssInstall then
  begin
    AppDir := ExpandConstant('{app}');
    DllPath := AppDir + '\JamesDSPAPO.dll';
    CleanupOldApoDlls(AppDir);
    if FileExists(DllPath) then
    begin
      if Exec(ExpandConstant('{sys}\net.exe'), 'stop Audiosrv /y', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0) then
      begin
        AudioServiceStopped := True;
      end;

      Retries := 0;
      while (Retries < 6) and FileExists(DllPath) do
      begin
        if not DeleteFile(DllPath) then
        begin
          Sleep(350);
        end;
        Retries := Retries + 1;
      end;

      if FileExists(DllPath) then
      begin
        RenameFile(DllPath, DllPath + '.old_' + GetDateTimeString('yyyymmddhhnnss', '', ''));
      end;
    end;
  end
  else if CurStep = ssPostInstall then
  begin
    EnsureAudioServiceRunning();
  end;
end;

procedure DeinitializeSetup();
begin
  EnsureAudioServiceRunning();
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if (CurUninstallStep = usPostUninstall) then
  begin
    CleanupOldApoDlls(ExpandConstant('{app}'));
    if not UninstallSilent then
    begin
      DataDir := ExpandConstant('{commonappdata}\JamesDSP');
      if DirExists(DataDir) then
      begin
        if MsgBox(ExpandConstant('{cm:RemoveUserDataPrompt}'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        begin
          DelTree(DataDir, True, True, True);
        end;
      end;
    end;
  end;
end;
