; Build via python tools/package.py. The payload contains only verified publish output.
[Setup]
AppId=Gagnofish.LumaPlayer
AppName=Luma Player
AppVersion={#PlayerVersion}
AppPublisher=Gagnofish
AppPublisherURL=https://github.com/Gagnofish/LumaPlayer
AppSupportURL=https://github.com/Gagnofish/LumaPlayer/issues
AppUpdatesURL=https://github.com/Gagnofish/LumaPlayer/releases/latest
VersionInfoVersion={#PlayerVersion}.0
VersionInfoDescription=Luma Player Setup
MinVersion=10.0.22000
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\LumaPlayer
DisableDirPage=yes
DisableProgramGroupPage=yes
ChangesAssociations=yes
UninstallDisplayIcon={app}\LumaPlayer.exe
SetupIconFile={#Payload}\Assets\Luma.ico
WizardStyle=modern
LanguageDetectionMethod=uilanguage
UsePreviousLanguage=no
ShowLanguageDialog=no
CloseApplications=yes
RestartApplications=no
Compression=lzma2/fast
SolidCompression=yes
OutputBaseFilename=LumaPlayer-Setup-x64

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimp"; MessagesFile: "{#ChineseMessages}"

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

; Only remove launchers from the prior per-user installation. Leave user files,
; any other Start menu links and the separate media/cache directory untouched.
[InstallDelete]
Type: files; Name: "{userprograms}\Luma Player\Luma Player.lnk"; Check: IsPlayerUpgrade
Type: files; Name: "{userprograms}\Luma Player\Luma Player (Compat).lnk"; Check: IsPlayerUpgrade
Type: dirifempty; Name: "{userprograms}\Luma Player"; Check: IsPlayerUpgrade
Type: files; Name: "{app}\LumaPlayer-Compat.exe"; Check: IsPlayerUpgrade

[Icons]
Name: "{userprograms}\Luma Player"; Filename: "{app}\LumaPlayer.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\Luma Player"; Filename: "{app}\LumaPlayer.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\LumaPlayer.exe"; Description: "{cm:LaunchProgram,Luma Player}"; WorkingDir: "{app}"; Flags: postinstall nowait skipifsilent

[Code]
function IsPlayerUpgrade: Boolean;
var
  PreviousLocation: String;
begin
  Result := RegQueryStringValue(HKCU,
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\Gagnofish.LumaPlayer_is1',
    'InstallLocation', PreviousLocation) and
    (CompareText(AddBackslash(PreviousLocation), AddBackslash(ExpandConstant('{app}'))) = 0);
end;

#include FileAssociations
