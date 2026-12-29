; Separate qualification build. No installation or upgrade of existing MaxTool.
#ifndef PayloadRoot
  #error Call package-053.ps1 with -Iscc.
#endif
#ifndef AppIcon
  #error AppIcon must be provided by package-053.ps1.
#endif

[Setup]
AppId=MaxTool-053-Isolated-Qualification
AppName=MaxTool 0.53
AppVersion=0.53
AppVerName=MaxTool 0.53
AppPublisher=MaxTool
DefaultDirName={localappdata}\Programs\MaxTool-0.53
PrivilegesRequired=lowest
UsePreviousAppDir=no
UsePreviousTasks=no
DisableDirPage=no
DisableProgramGroupPage=yes
SetupIconFile={#AppIcon}
UninstallDisplayIcon={app}\MaxTool.exe
OutputBaseFilename=MaxTool-0.53-Setup
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22621
VersionInfoVersion=0.5.3.0
VersionInfoProductVersion=0.53
CloseApplications=no
RestartApplications=no

[Files]
Source: "{#PayloadRoot}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs onlyifdoesntexist

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if DirExists(ExpandConstant('{app}')) or FileExists(ExpandConstant('{app}')) then
    Result := 'Choose an unused folder. Existing installations cannot be upgraded here.';
end;
