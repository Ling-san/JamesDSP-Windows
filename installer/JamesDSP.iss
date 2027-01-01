#define MyAppName "JamesDSP for Windows"
#define MyAppVersion "1.1.0"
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
chinesesimplified.GroupAdditional=附加选项：
english.TaskDesktopIcon=Create a desktop shortcut
english.TaskAutoStart=Start automatically with Windows (minimized to tray)
english.TaskHookDefault=Automatically enable APO on the default audio device (auto-detect and live-verify)
english.StatusRegisterApo=Registering native Windows APO audio engine...
english.StatusHookDefault=Enabling JamesDSP APO on the default playback device...
english.LaunchApp=Launch JamesDSP for Windows now
english.RemoveUserDataPrompt=Do you also want to remove saved presets, scripts, and configuration files (%ProgramData%\JamesDSP)?
english.GroupAdditional=Additional options:

[Tasks]
Name: "desktopicon"; Description: "{cm:TaskDesktopIcon}"; GroupDescription: "{cm:GroupAdditional}"
Name: "autostart"; Description: "{cm:TaskAutoStart}"; GroupDescription: "{cm:GroupAdditional}"; Flags: unchecked
Name: "hookdefault"; Description: "{cm:TaskHookDefault}"; GroupDescription: "{cm:GroupAdditional}"; Flags: unchecked

[Files]
Source: "..\build\installer_stage\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"
Name: "{autoprograms}\{#MyAppName}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "JamesDSP"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyCfgExeName}"; Parameters: "--register-dll ""{app}\JamesDSPAPO.dll"""; StatusMsg: "{cm:StatusRegisterApo}"; Flags: runhidden waituntilterminated
Filename: "{app}\{#MyCfgExeName}"; Parameters: "--install-default-device --mode auto"; StatusMsg: "{cm:StatusHookDefault}"; Flags: runhidden waituntilterminated; Tasks: hookdefault
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#MyAppExeName}"; Flags: runhidden waituntilterminated; RunOnceId: "KillApp"
Filename: "{app}\{#MyCfgExeName}"; Parameters: "--uninstall-all-devices"; Flags: runhidden waituntilterminated; RunOnceId: "UninstallAllDevices"
Filename: "{app}\{#MyCfgExeName}"; Parameters: "--unregister-dll"; Flags: runhidden waituntilterminated; RunOnceId: "UnregisterDll"

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent) then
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
