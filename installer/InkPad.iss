; Inno Setup script. The release build runs it to make InkPadSetup.exe.
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
AppId=InkPad
AppName=InkPad
AppVersion={#AppVersion}
AppPublisher=memunda
DefaultDirName={localappdata}\Programs\InkPad
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\release
OutputBaseFilename=InkPadSetup
SetupIconFile=..\InkPad\Assets\ink.ico
UninstallDisplayIcon={app}\InkPad.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[InstallDelete]
Type: files; Name: "{app}\uninstall.ps1"
; The copy from before the rename, when the app was called Ink Notebook. Notes are not touched.
Type: files; Name: "{localappdata}\Programs\Ink Notebook\InkNotebook.exe"
Type: files; Name: "{localappdata}\Programs\Ink Notebook\uninstall.ps1"
Type: dirifempty; Name: "{localappdata}\Programs\Ink Notebook"
Type: files; Name: "{autoprograms}\Ink Notebook.lnk"
Type: files; Name: "{autodesktop}\Ink Notebook.lnk"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Uninstall\InkNotebook_is1"; ValueType: none; Flags: deletekey

[Icons]
Name: "{autoprograms}\InkPad"; Filename: "{app}\InkPad.exe"
Name: "{autodesktop}\InkPad"; Filename: "{app}\InkPad.exe"; Tasks: desktop

[Tasks]
Name: desktop; Description: "Add a desktop shortcut"

[Run]
Filename: "{app}\InkPad.exe"; Description: "Open InkPad"; Flags: nowait postinstall skipifsilent
; An update runs without windows, so it reopens the app itself.
Filename: "{app}\InkPad.exe"; Flags: nowait; Check: WizardSilent

[Code]
// The app saves and closes when an update starts. Give it a moment before replacing its files.
function InitializeSetup(): Boolean;
var I: Integer;
begin
  I := 0;
  while CheckForMutexes('InkNotebook.OneCopy') and (I < 80) do begin Sleep(250); I := I + 1; end;
  Result := not CheckForMutexes('InkNotebook.OneCopy');
  if not Result then SuppressibleMsgBox('InkPad is open. Close it, then run this again.', mbInformation, MB_OK, IDOK);
end;
