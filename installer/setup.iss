; Inno Setup script - built by .github/workflows/build.yml
#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif
#define MyAppName "iPhone Photo Transfer"
#define MyAppExe  "iPhonePhotoTransfer.exe"

[Setup]
AppId={{B7E1B8D2-6A0F-4C77-9E0B-3A1D5B0C9F21}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher=iPhone Photo Transfer
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=..\artifacts\installer
OutputBaseFilename=iPhonePhotoTransfer-{#MyAppVersion}-Setup
SetupIconFile=..\src\iPhonePhotoTransfer\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExe}
LicenseFile=..\LICENSE
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExe}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent
