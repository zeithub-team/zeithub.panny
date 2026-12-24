; zeithub.panny setup, for the current user, no administrator rights.
; iscc /DExe=path\to\zeithub.panny.exe installer\panny.iss   (publish.ps1 does it)
; /DTest builds a copy that does not touch the real dock, to try the setup itself
#ifndef Exe
  #define Exe "..\dist\zeithub.panny.exe"
#endif
#define Ver GetStringFileInfo(Exe, "ProductVersion")
#if Pos("+", Ver) > 0
  #define Ver Copy(Ver, 1, Pos("+", Ver) - 1)
#endif
#ifdef Test
  #define Name "zeithub.panny.test"
  #define Id "zeithub.panny.test"
#else
  #define Name "zeithub.panny"
  #define Id "{{6B0C6A53-6C0E-4C1B-9A55-2D7C4E1B7F10}"
#endif

[Setup]
AppId={#Id}
AppName={#Name}
AppVersion={#Ver}
AppPublisher=zeithub.team
AppPublisherURL=https://github.com/zeithub-team/zeithub.panny
VersionInfoVersion={#Ver}
DefaultDirName={localappdata}\Programs\{#Name}
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
SetupIconFile=..\Assets\panny.ico
UninstallDisplayIcon={app}\zeithub.panny.exe
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir=..\dist
OutputBaseFilename={#Name}-setup-{#Ver}
CloseApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"

[CustomMessages]
en.AutoStart=Start with Windows
ru.AutoStart=Запускать вместе с Windows
en.StillOpen=zeithub.panny is still running. Close it from its menu and try again.
ru.StillOpen=zeithub.panny ещё работает. Закройте его через меню дока и повторите.

[Tasks]
Name: "autostart"; Description: "{cm:AutoStart}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#Exe}"; DestDir: "{app}"; DestName: "zeithub.panny.exe"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\{#Name}"; Filename: "{app}\zeithub.panny.exe"
Name: "{userdesktop}\{#Name}"; Filename: "{app}\zeithub.panny.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#Name}"; ValueData: """{app}\zeithub.panny.exe"""; Flags: uninsdeletevalue; Tasks: autostart
#ifndef Test
; written by the program itself at its start
Root: HKCU; Subkey: "Software\Classes\DesktopBackground\Shell\zeithub.panny"; Flags: uninsdeletekey dontcreatekey
#endif

[Run]
Filename: "{app}\zeithub.panny.exe"; Description: "{cm:LaunchProgram,{#Name}}"; Flags: nowait postinstall skipifsilent

[Code]
function OpenEvent(Access: Cardinal; Inherit: Boolean; Name: String): THandle; external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(H: THandle): Boolean; external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(H: THandle): Boolean; external 'CloseHandle@kernel32.dll stdcall';

// the same name as in App.xaml.cs
function InstanceId: String;
begin
  Result := ExpandConstant('{userappdata}\{#Name}');
  StringChangeEx(Result, '\', '/', True);
  Result := 'zeithub.panny.' + Lowercase(Result);
end;

// ask the running dock to close, whatever folder it was started from
function CloseDock: Boolean;
var H: THandle; I: Integer;
begin
  H := OpenEvent(2, False, InstanceId + '.quit');
  if H <> 0 then begin SetEvent(H); CloseHandle(H); end;
  for I := 1 to 50 do begin
    if not CheckForMutexes(InstanceId) then Break;
    Sleep(200);
  end;
  Result := not CheckForMutexes(InstanceId);
  if H <> 0 then Sleep(500); // the exe is let go a moment after the mutex
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if not CloseDock then Result := CustomMessage('StillOpen');
end;

function InitializeUninstall: Boolean;
begin
  Result := CloseDock;
  if not Result then MsgBox(CustomMessage('StillOpen'), mbError, MB_OK);
end;
