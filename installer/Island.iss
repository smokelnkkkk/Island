#ifndef PayloadDir
  #define PayloadDir "..\artifacts\installer\payload"
#endif
#ifndef BuildVersion
  #define BuildVersion "1.0.0"
#endif

[Setup]
AppId={{6AAA01A9-2E7A-48D0-8C32-83B676FE44E7}
AppName=Island
AppVersion={#BuildVersion}
AppPublisher=smokelnk
VersionInfoVersion={#BuildVersion}
VersionInfoCompany=smokelnk
VersionInfoDescription=Island Setup
VersionInfoCopyright=Copyright (c) 2026 smokelnk
DefaultDirName={localappdata}\Programs\Island
DefaultGroupName=Island
DisableDirPage=auto
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=lowest
MinVersion=10.0.22000
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
CloseApplications=yes
RestartApplications=no
SetupMutex=Local\Island.Setup.6AAA01A9
UninstallDisplayIcon={app}\Island.exe
SetupIconFile=..\Assets\Island.ico
LicenseFile={#PayloadDir}\setup-license.txt
WizardStyle=modern dark
WizardImageFile={#PayloadDir}\wizard.png
WizardSmallImageFile={#PayloadDir}\wizard-small.png
Compression=lzma2
SolidCompression=yes
OutputDir=..\artifacts\installer
OutputBaseFilename=Island-Setup-{#BuildVersion}-x64
VersionInfoProductName=Island
UninstallFilesDir={app}

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[Types]
Name: "custom"; Description: "{cm:SelectOptional}"; Flags: iscustom

[Components]
Name: "island"; Description: "Island"; Types: custom; Flags: fixed
Name: "timely"; Description: "{cm:TimelyComponent}"
Name: "mousebattery"; Description: "{cm:MouseBatteryComponent}"

[Tasks]
Name: "autostart"; Description: "{cm:Autostart}"; Flags: unchecked
Name: "desktopicon"; Description: "{cm:DesktopShortcut}"; Flags: unchecked

[Files]
Source: "{#PayloadDir}\Island.exe"; DestDir: "{app}"; Flags: ignoreversion; Components: island
Source: "{#PayloadDir}\Timely.exe"; DestDir: "{app}\components\Timely"; Flags: ignoreversion; Components: timely
Source: "{#PayloadDir}\TimelyWidget.exe"; DestDir: "{app}\components\Timely"; Flags: ignoreversion; Components: timely
Source: "{#PayloadDir}\MouseBattery.exe"; DestDir: "{app}\components\MouseBattery"; Flags: ignoreversion; Components: mousebattery
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{group}\Island"; Filename: "{app}\Island.exe"; WorkingDir: "{app}"; Flags: uninsneveruninstall; Check: CanWriteLink('{group}\Island.lnk', '{app}\Island.exe')
Name: "{group}\Timely"; Filename: "{app}\components\Timely\Timely.exe"; WorkingDir: "{app}\components\Timely"; Components: timely; Flags: uninsneveruninstall; Check: CanWriteLink('{group}\Timely.lnk', '{app}\components\Timely\Timely.exe')
Name: "{group}\Timely Widget"; Filename: "{app}\components\Timely\TimelyWidget.exe"; WorkingDir: "{app}\components\Timely"; Components: timely; Flags: uninsneveruninstall; Check: CanWriteLink('{group}\Timely Widget.lnk', '{app}\components\Timely\TimelyWidget.exe')
Name: "{group}\MouseBattery"; Filename: "{app}\components\MouseBattery\MouseBattery.exe"; WorkingDir: "{app}\components\MouseBattery"; Components: mousebattery; Flags: uninsneveruninstall; Check: CanWriteLink('{group}\MouseBattery.lnk', '{app}\components\MouseBattery\MouseBattery.exe')
Name: "{userdesktop}\Island"; Filename: "{app}\Island.exe"; WorkingDir: "{app}"; Tasks: desktopicon; Flags: uninsneveruninstall; Check: CanWriteLink('{userdesktop}\Island.lnk', '{app}\Island.exe')

[InstallDelete]
Type: files; Name: "{app}\components\Timely\Timely.exe"; Check: DropTimely
Type: files; Name: "{app}\components\Timely\TimelyWidget.exe"; Check: DropTimely
Type: files; Name: "{app}\components\MouseBattery\MouseBattery.exe"; Check: DropMouseBattery

[Run]
Filename: "{app}\Island.exe"; Description: "{cm:LaunchIsland}"; WorkingDir: "{app}"; Flags: postinstall nowait skipifsilent unchecked

[CustomMessages]
en.SelectOptional=Optional components
ru.SelectOptional=Дополнительные компоненты
en.TimelyComponent=Timely (schedule and desktop widget)
ru.TimelyComponent=Timely (расписание и виджет рабочего стола)
en.MouseBatteryComponent=MouseBattery (Attack Shark R1 receiver)
ru.MouseBatteryComponent=MouseBattery (ресивер Attack Shark R1)
en.Autostart=Start Island when I sign in to Windows
ru.Autostart=Запускать Island при входе в Windows
en.DesktopShortcut=Create an Island desktop shortcut
ru.DesktopShortcut=Создать ярлык Island на рабочем столе
en.LaunchIsland=Launch Island
ru.LaunchIsland=Запустить Island
en.KeepData=Keep the Island settings and weather cache? Timely and MouseBattery data will be kept.
ru.KeepData=Сохранить настройки и кеш погоды Island? Данные Timely и MouseBattery будут сохранены.
en.UsePreviousFolder=Island is already installed in this folder. Use the existing folder for maintenance, or uninstall Island first.%n%n%1
ru.UsePreviousFolder=Island уже установлен. Для обслуживания используйте существующую папку или сначала удалите Island.%n%n%1
en.PickOtherFolder=This folder already contains Island or another copy of a component. Choose a different installation folder.
ru.PickOtherFolder=В этой папке уже находится Island или другой экземпляр компонента. Выберите другую папку установки.
en.RunningApp=Close the installed copy of %1 from its window or notification area, then start the uninstaller again.
ru.RunningApp=Закройте установленную копию %1 через её окно или системный трей, затем снова запустите удаление.

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6AAA01A9-2E7A-48D0-8C32-83B676FE44E7}_is1';
  IslandExe = '{app}\Island.exe';
  TimelyExe = '{app}\components\Timely\Timely.exe';
  TimelyWidgetExe = '{app}\components\Timely\TimelyWidget.exe';
  MouseBatteryExe = '{app}\components\MouseBattery\MouseBattery.exe';

var
  RemoveIslandData: Boolean;
  RestoredStartupTask: Boolean;

function SamePath(const First, Second: String): Boolean;
begin
  Result := CompareText(RemoveBackslashUnlessRoot(First), RemoveBackslashUnlessRoot(Second)) = 0;
end;

function IsMaintenance: Boolean;
var
  Prior: String;
begin
  Result := RegQueryStringValue(HKCU64, UninstallKey, 'InstallLocation', Prior) and
    SamePath(Prior, ExpandConstant('{app}'));
end;

function DropTimely: Boolean;
begin
  Result := IsMaintenance and not WizardIsComponentSelected('timely');
end;

function DropMouseBattery: Boolean;
begin
  Result := IsMaintenance and not WizardIsComponentSelected('mousebattery');
end;

function OwnsLink(const FileName, Target: String): Boolean;
var
  Shell, Link: Variant;
begin
  Result := False;
  if not FileExists(ExpandConstant(FileName)) then Exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Link := Shell.CreateShortcut(ExpandConstant(FileName));
    Result := SamePath(Link.TargetPath, ExpandConstant(Target));
  except
    Log('Preserved a shortcut whose target could not be read.');
  end;
end;

function CanWriteLink(const FileName, Target: String): Boolean;
begin
  Result := not FileExists(ExpandConstant(FileName)) or OwnsLink(FileName, Target);
end;

procedure RemoveLink(const FileName, Target: String);
begin
  if OwnsLink(FileName, Target) then DeleteFile(ExpandConstant(FileName));
end;

function RunCommand(const Target: String): String;
begin
  Result := '"' + ExpandConstant(Target) + '" --startup';
end;

function OwnsStartup(const Name, Target: String): Boolean;
var
  Command: String;
begin
  Result := RegQueryStringValue(HKCU, RunKey, Name, Command) and
    (CompareText(Command, RunCommand(Target)) = 0);
end;

procedure RemoveStartup(const Name, Target: String);
begin
  if OwnsStartup(Name, Target) then RegDeleteValue(HKCU, RunKey, Name);
end;

function TaskOptionsSpecified: Boolean;
var
  I: Integer;
  Arg: String;
begin
  Result := True;
  for I := 1 to ParamCount do
  begin
    Arg := Uppercase(ParamStr(I));
    if (Pos('/TASKS=', Arg) = 1) or (Pos('/MERGETASKS=', Arg) = 1) then Exit;
  end;
  Result := False;
end;

procedure CurPageChanged(CurPageID: Integer);
var
  Tasks: String;
begin
  if (CurPageID <> wpSelectTasks) or RestoredStartupTask or WizardSilent then Exit;
  RestoredStartupTask := True;
  if not IsMaintenance or TaskOptionsSpecified then Exit;
  Tasks := '';
  if OwnsStartup('Island', IslandExe) then Tasks := 'autostart';
  if WizardIsTaskSelected('desktopicon') then
  begin
    if Tasks <> '' then Tasks := Tasks + ',';
    Tasks := Tasks + 'desktopicon';
  end;
  WizardSelectTasks(Tasks);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Prior: String;
begin
  Result := '';
  if RegQueryStringValue(HKCU64, UninstallKey, 'InstallLocation', Prior) then
  begin
    if not SamePath(Prior, ExpandConstant('{app}')) then
      Result := FmtMessage(CustomMessage('UsePreviousFolder'), [Prior]);
    Exit;
  end;
  if FileExists(ExpandConstant(IslandExe)) or FileExists(ExpandConstant(TimelyExe)) or
    FileExists(ExpandConstant(TimelyWidgetExe)) or FileExists(ExpandConstant(MouseBatteryExe)) then
    Result := CustomMessage('PickOtherFolder');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then Exit;
  if not WizardSilent or TaskOptionsSpecified then
  begin
    if WizardIsTaskSelected('autostart') then
    begin
      if not RegValueExists(HKCU, RunKey, 'Island') or OwnsStartup('Island', IslandExe) then
        RegWriteStringValue(HKCU, RunKey, 'Island', RunCommand(IslandExe));
    end
    else RemoveStartup('Island', IslandExe);
  end;
  if not WizardIsTaskSelected('desktopicon') then
    RemoveLink('{userdesktop}\Island.lnk', IslandExe);
  if not WizardIsComponentSelected('timely') then
  begin
    RemoveLink('{group}\Timely.lnk', TimelyExe);
    RemoveLink('{group}\Timely Widget.lnk', TimelyWidgetExe);
  end;
  if not WizardIsComponentSelected('mousebattery') then
  begin
    RemoveStartup('MouseBattery', MouseBatteryExe);
    RemoveLink('{group}\MouseBattery.lnk', MouseBatteryExe);
  end;
end;

function RunningCopy(const Name, Target: String): Boolean;
var
  Locator, Service, Processes, Process: Variant;
  I: Integer;
begin
  Result := False;
  if not FileExists(ExpandConstant(Target)) then Exit;
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Service := Locator.ConnectServer('.', 'root\CIMV2');
    Processes := Service.ExecQuery('SELECT ExecutablePath FROM Win32_Process WHERE Name = "' + Name + '"');
    for I := 0 to Processes.Count - 1 do
    begin
      Process := Processes.ItemIndex(I);
      if not VarIsNull(Process.ExecutablePath) and SamePath(Process.ExecutablePath, ExpandConstant(Target)) then
      begin
        Result := True;
        Exit;
      end;
    end;
  except
    Log('Windows process information is unavailable.');
  end;
end;

function InitializeUninstall: Boolean;
var
  Running: String;
begin
  Running := '';
  if RunningCopy('Island.exe', IslandExe) then Running := 'Island'
  else if RunningCopy('Timely.exe', TimelyExe) then Running := 'Timely'
  else if RunningCopy('TimelyWidget.exe', TimelyWidgetExe) then Running := 'Timely Widget'
  else if RunningCopy('MouseBattery.exe', MouseBatteryExe) then Running := 'MouseBattery';
  Result := Running = '';
  if not Result then
  begin
    SuppressibleMsgBox(FmtMessage(CustomMessage('RunningApp'), [Running]), mbInformation, MB_OK, IDOK);
    Exit;
  end;
  RemoveIslandData := False;
  if not UninstallSilent then
    RemoveIslandData := SuppressibleMsgBox(CustomMessage('KeepData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON1, IDYES) = IDNO;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep <> usUninstall then Exit;
  RemoveStartup('Island', IslandExe);
  RemoveStartup('MouseBattery', MouseBatteryExe);
  RemoveLink('{group}\Island.lnk', IslandExe);
  RemoveLink('{group}\Timely.lnk', TimelyExe);
  RemoveLink('{group}\Timely Widget.lnk', TimelyWidgetExe);
  RemoveLink('{group}\MouseBattery.lnk', MouseBatteryExe);
  RemoveLink('{userdesktop}\Island.lnk', IslandExe);
  if RemoveIslandData then
  begin
    DeleteFile(ExpandConstant('{localappdata}\Island\settings.json'));
    DeleteFile(ExpandConstant('{localappdata}\Island\weather.json'));
    RemoveDir(ExpandConstant('{localappdata}\Island'));
  end;
end;
