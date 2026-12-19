; Inno Setup script for ListeningIsNotLinger (LINL).
; Required ISCC /D defines:
;   AppVersion, VariantName, SourceDir, OutputDir, OutputBaseFilename,
;   ArchAllowed, ArchMode, IconFile, LicenseFile
; CI compiles light/full variants for win-x64 and win-arm64.

[Setup]
AppId={{9F2A7C1E-4B3D-4E5A-8C6B-7D1F2E3A4B5C}
AppName=ListeningIsNotLinger
AppVersion={#AppVersion}
AppVerName=ListeningIsNotLinger {#AppVersion} ({#VariantName})
AppPublisher=ListeningIsNotLinger
AppPublisherURL=https://github.com/love-code-yeyixiao/ListeningIsNotLinger
AppSupportURL=https://github.com/love-code-yeyixiao/ListeningIsNotLinger/issues
AppUpdatesURL=https://github.com/love-code-yeyixiao/ListeningIsNotLinger/releases
VersionInfoVersion={#AppVersion}.0
VersionInfoProductVersion={#AppVersion}
VersionInfoProductName=ListeningIsNotLinger
VersionInfoDescription=ListeningIsNotLinger {#AppVersion} ({#VariantName}) Setup
DefaultDirName={autopf}\ListeningIsNotLinger
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseFilename}
SetupIconFile={#IconFile}
UninstallDisplayIcon={app}\LINL.exe
UninstallDisplayName=ListeningIsNotLinger {#AppVersion} ({#VariantName})
Compression=lzma2/normal
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed={#ArchAllowed}
ArchitecturesInstallIn64BitMode={#ArchMode}
LicenseFile={#LicenseFile}

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\ListeningIsNotLinger"; Filename: "{app}\LINL.exe"
Name: "{autodesktop}\ListeningIsNotLinger"; Filename: "{app}\LINL.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\LINL.exe"; Description: "{cm:LaunchProgram,ListeningIsNotLinger}"; Flags: nowait postinstall skipifsilent
