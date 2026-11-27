; The installer: dist\TuckIn-<version>-setup.exe. Built by tools\Build-Release.ps1 with Inno Setup 6:
;   ISCC.exe /DAppVersion=0.3.0 /DSourceExe=<path to TuckIn.exe> packaging\TuckIn.iss
;
; - Installs for the current user without administrator rights (%LOCALAPPDATA%\Programs\TuckIn),
;   or for all users (Program Files) when chosen at the start.
; - Japanese or English, following the language of Windows.
; - TuckIn updates itself by running this installer with
;   /SILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER (or /ALLUSERS) [/RELAUNCH=1]:
;   it waits until TuckIn has closed, installs into the same place and, with /RELAUNCH=1, starts TuckIn again.
; - Settings (%APPDATA%\TuckIn) are kept when TuckIn is uninstalled.

#ifndef AppVersion
  #error Pass /DAppVersion=x.y.z
#endif
#ifndef SourceExe
  #error Pass /DSourceExe=<path to TuckIn.exe>
#endif

[Setup]
AppId={{1284AEFD-3582-4A48-BE53-F93A98BE3D6D}
AppName=TuckIn
AppVersion={#AppVersion}
AppVerName=TuckIn {#AppVersion}
AppPublisher=Nobuyoshi NIHONGI
AppPublisherURL=https://github.com/nihongi/tuckin
AppSupportURL=https://github.com/nihongi/tuckin/issues
AppUpdatesURL=https://github.com/nihongi/tuckin/releases
AppCopyright=Copyright (c) 2026 Nobuyoshi NIHONGI
VersionInfoVersion={#AppVersion}.0
DefaultDirName={autopf}\TuckIn
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\dist
OutputBaseFilename=TuckIn-{#AppVersion}-setup
SetupIconFile=..\assets\TuckIn.ico
UninstallDisplayIcon={app}\TuckIn.exe
UninstallDisplayName=TuckIn
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
ShowLanguageDialog=auto

[Languages]
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; DestName: "TuckIn.exe"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\TuckIn"; Filename: "{app}\TuckIn.exe"
Name: "{autodesktop}\TuckIn"; Filename: "{app}\TuckIn.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\TuckIn.exe"; Description: "{cm:LaunchProgram,TuckIn}"; Flags: nowait postinstall skipifsilent
; After an update started from TuckIn: start it again, as the user (not as administrator).
Filename: "{app}\TuckIn.exe"; Flags: nowait runasoriginaluser; Check: ShouldRelaunch

[Code]
function ShouldRelaunch: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:RELAUNCH|0}') = '1');
end;

function InitializeSetup: Boolean;
var
  Tries: Integer;
begin
  // Started by TuckIn to update it: wait (up to 30 seconds) until TuckIn has closed.
  // TuckIn holds the mutex "TuckIn.Running" while it runs.
  Tries := 0;
  while WizardSilent and CheckForMutexes('TuckIn.Running') and (Tries < 60) do
  begin
    Sleep(500);
    Tries := Tries + 1;
  end;
  Result := True;
end;
