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
UninstallDisplayIcon={app}\LumaPlayer.exe
SetupIconFile={#Payload}\Assets\Luma.ico
WizardStyle=modern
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

[Icons]
Name: "{userprograms}\Luma Player\Luma Player"; Filename: "{app}\LumaPlayer.exe"; WorkingDir: "{app}"
Name: "{userprograms}\Luma Player\Luma Player (Compat)"; Filename: "{app}\LumaPlayer-Compat.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\Luma Player"; Filename: "{app}\LumaPlayer.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\LumaPlayer.exe"; Description: "{cm:LaunchProgram,Luma Player}"; WorkingDir: "{app}"; Flags: postinstall nowait skipifsilent
