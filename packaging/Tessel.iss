#ifndef AppVersion
  #define AppVersion "0.5.1"
#endif
#ifndef PublishDir
  #define PublishDir "..\dist\_staging\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif
#ifndef IsFrameworkDependent
  #define IsFrameworkDependent 0
#endif

#define MyAppId "{{8D4F6E2A-9B3C-4E1D-A7F5-2C8B6D1E9A04}"

[Setup]
AppId={#MyAppId}
AppName=Tessel
AppVersion={#AppVersion}
AppPublisher=Tessel
DefaultDirName={autopf}\Tessel
DefaultGroupName=Tessel
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=..\src\Tessel.App\Assets\Tessel.ico
UninstallDisplayIcon={app}\Tessel.exe
UninstallDisplayName=Tessel
OutputDir={#OutputDir}
OutputBaseFilename=Tessel-Setup
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=commandline

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Tessel"; Filename: "{app}\Tessel.exe"; IconFilename: "{app}\Tessel.exe"
Name: "{autodesktop}\Tessel"; Filename: "{app}\Tessel.exe"; IconFilename: "{app}\Tessel.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Tessel.exe"; Description: "{cm:LaunchProgram,Tessel}"; Flags: nowait postinstall skipifsilent shellexec

[Code]
function HasPawnIOUninstallDisplayName(RootKey: Integer): Boolean;
var
  Subkeys: TArrayOfString;
  I: Integer;
  DisplayName: String;
  BaseKey: String;
begin
  Result := False;
  BaseKey := 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall';
  if RegGetSubkeyNames(RootKey, BaseKey, Subkeys) then
  begin
    for I := 0 to GetArrayLength(Subkeys) - 1 do
    begin
      if RegQueryStringValue(RootKey, BaseKey + '\' + Subkeys[I], 'DisplayName', DisplayName) then
      begin
        if Pos('pawnio', Lowercase(DisplayName)) > 0 then
        begin
          Result := True;
          Exit;
        end;
      end;
    end;
  end;
end;

function IsPawnIOInstalled(): Boolean;
begin
  Result := False;

  if RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\PawnIO') then
  begin
    Result := True;
    Exit;
  end;

  if RegKeyExists(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO') or
     RegKeyExists(HKLM32, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO') then
  begin
    Result := True;
    Exit;
  end;

  if HasPawnIOUninstallDisplayName(HKLM64) or HasPawnIOUninstallDisplayName(HKLM32) then
  begin
    Result := True;
    Exit;
  end;

  if FileExists(ExpandConstant('{commonpf64}\PawnIO\PawnIOLib.dll')) or
     FileExists(ExpandConstant('{commonpf64}\PawnIO\PawnIOUtil.exe')) or
     FileExists(ExpandConstant('{sys}\drivers\PawnIO.sys')) then
  begin
    Result := True;
    Exit;
  end;
end;

function HasCommandLineFlag(FlagName: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
  begin
    if CompareText(ParamStr(I), FlagName) = 0 then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

function FindWingetExecutable(): String;
var
  Candidate: String;
  PathEnv: String;
  SemiPos: Integer;
  Segment: String;
begin
  Result := '';

  Candidate := ExpandConstant('{localappdata}\Microsoft\WindowsApps\winget.exe');
  if FileExists(Candidate) then
  begin
    Result := Candidate;
    Exit;
  end;

  PathEnv := GetEnv('PATH');
  while Length(PathEnv) > 0 do
  begin
    SemiPos := Pos(';', PathEnv);
    if SemiPos > 0 then
    begin
      Segment := Copy(PathEnv, 1, SemiPos - 1);
      PathEnv := Copy(PathEnv, SemiPos + 1, Length(PathEnv) - SemiPos);
    end
    else
    begin
      Segment := PathEnv;
      PathEnv := '';
    end;

    Segment := RemoveBackslashUnlessRoot(Trim(Segment));
    if Length(Segment) > 0 then
    begin
      Candidate := Segment + '\winget.exe';
      if FileExists(Candidate) then
      begin
        Result := Candidate;
        Exit;
      end;
    end;
  end;
end;

procedure TryInstallPawnIO();
var
  WingetPath: String;
  ResultCode: Integer;
  InstalledOk: Boolean;
  DownloadFile: String;
  PsCommand: String;
  PsArgs: String;
begin
  InstalledOk := False;
  WingetPath := FindWingetExecutable();

  if WingetPath <> '' then
  begin
    Log('Attempting PawnIO install via winget: ' + WingetPath);
    if Exec(WingetPath, 'install --id namazso.PawnIO --exact --accept-package-agreements --accept-source-agreements', '', SW_SHOWNORMAL, ewWaitUntilTerminated, ResultCode) then
    begin
      Log('winget install namazso.PawnIO exited with code ' + IntToStr(ResultCode));
      if ResultCode = 0 then
        InstalledOk := True;
    end
    else
    begin
      Log('Failed to launch winget.exe for PawnIO install.');
    end;
  end
  else
  begin
    Log('winget.exe not found; falling back to direct PawnIO_setup.exe download.');
  end;

  if not InstalledOk then
  begin
    DownloadFile := ExpandConstant('{tmp}\PawnIO_setup.exe');
    PsCommand :=
      '[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12; ' +
      'Invoke-WebRequest -Uri ''https://github.com/namazso/PawnIO.Setup/releases/latest/download/PawnIO_setup.exe'' -OutFile ''' + DownloadFile + ''' -UseBasicParsing';
    PsArgs := '-NoProfile -ExecutionPolicy Bypass -Command "' + PsCommand + '"';

    Log('Downloading PawnIO_setup.exe via PowerShell fallback...');
    if Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), PsArgs, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and
       (ResultCode = 0) and FileExists(DownloadFile) then
    begin
      Log('Launching downloaded PawnIO_setup.exe...');
      if Exec(DownloadFile, '', '', SW_SHOWNORMAL, ewWaitUntilTerminated, ResultCode) then
      begin
        Log('PawnIO_setup.exe exited with code ' + IntToStr(ResultCode));
        if ResultCode = 0 then
          InstalledOk := True;
      end
      else
      begin
        Log('Failed to execute downloaded PawnIO_setup.exe.');
      end;
    end
    else
    begin
      Log('PowerShell download of PawnIO_setup.exe failed or was offline (code ' + IntToStr(ResultCode) + ').');
    end;
  end;

  if not InstalledOk then
  begin
    Log('PawnIO installation did not complete; continuing Tessel setup non-fatally.');
    if not WizardSilent then
    begin
      MsgBox(
        'PawnIO was not installed (cancelled, offline, or setup returned an error).' + #13#10 + #13#10 +
        'Tessel will still run normally, and unavailable temperature/wattage sensors will display as "—".' + #13#10 +
        'You can install PawnIO anytime from https://pawnio.eu/.',
        mbInformation,
        MB_OK
      );
    end;
  end;
end;

#if Int(IsFrameworkDependent) == 1
function HasDotNet10ValuePrefix(RootKey: Integer; SubKey: String): Boolean;
var
  ValueNames: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RegGetValueNames(RootKey, SubKey, ValueNames) then
  begin
    for I := 0 to GetArrayLength(ValueNames) - 1 do
    begin
      if Pos('10.', ValueNames[I]) = 1 then
      begin
        Result := True;
        Exit;
      end;
    end;
  end;
end;

function IsDotNet10DesktopInstalled(): Boolean;
var
  SharedHostVersion: String;
  FindRec: TFindRec;
begin
  Result := False;

  if HasDotNet10ValuePrefix(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App') or
     HasDotNet10ValuePrefix(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App') then
  begin
    Result := True;
    Exit;
  end;

  if RegQueryStringValue(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedhost', 'Version', SharedHostVersion) or
     RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedhost', 'Version', SharedHostVersion) then
  begin
    if Pos('10.', SharedHostVersion) = 1 then
    begin
      if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), FindRec) then
      begin
        FindClose(FindRec);
        Result := True;
        Exit;
      end;
    end;
  end;

  if FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\10.*'), FindRec) then
  begin
    FindClose(FindRec);
    Result := True;
    Exit;
  end;
end;
#endif

procedure CurStepChanged(CurStep: TSetupStep);
var
  ShouldInstallPawnIO: Boolean;
begin
  if CurStep = ssPostInstall then
  begin
    if IsPawnIOInstalled() then
    begin
      Log('PawnIO check: installed');
    end
    else
    begin
      Log('PawnIO check: missing');
      ShouldInstallPawnIO := False;

      if not WizardSilent then
      begin
        ShouldInstallPawnIO := (MsgBox(
          'Tessel uses the signed PawnIO kernel driver (https://pawnio.eu/) to read CPU, GPU, and SSD temperatures, wattage, and fan speeds.' + #13#10 + #13#10 +
          'PawnIO was not detected on this PC. Would you like to install PawnIO now?',
          mbConfirmation,
          MB_YESNO
        ) = IDYES);
      end
      else if HasCommandLineFlag('/INSTALLPAWNIO') then
      begin
        ShouldInstallPawnIO := True;
      end;

      if ShouldInstallPawnIO then
        TryInstallPawnIO();
    end;

#if Int(IsFrameworkDependent) == 1
    if IsDotNet10DesktopInstalled() then
    begin
      Log('.NET 10 WindowsDesktop runtime check: installed');
    end
    else
    begin
      Log('.NET 10 WindowsDesktop runtime check: missing');
      if not WizardSilent then
      begin
        MsgBox(
          'This framework-dependent build of Tessel requires the .NET 10 Desktop Runtime (x64), which was not detected on this PC.' + #13#10 + #13#10 +
          'If Tessel prompts on launch, please download and install .NET 10 Desktop Runtime (x64) from:' + #13#10 +
          'https://dotnet.microsoft.com/download/dotnet/10.0',
          mbInformation,
          MB_OK
        );
      end;
    end;
#endif
  end;
end;
