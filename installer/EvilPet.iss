; Evil Pet installer (Inno Setup 6)
; Payload: self-contained win-x64 publish of src/NeuroPet.App, including the
; .NET 10 runtime and the curated assets\NeuroPet tree. The target machine
; needs no .NET SDK/runtime and no Java.
; Build via tools/Build-Installer.ps1 (publishes + compiles this script).

#ifndef MyAppVersion
  #define MyAppVersion "2027.1.13"
#endif
#ifndef StageDir
  #define StageDir "..\installer_output\stage"
#endif

[Setup]
AppId={{7F3A9C21-4B5E-4D8A-9C2F-1E6B8A0D5F34}
AppName=Evil Pet
AppVersion={#MyAppVersion}
AppPublisher=Evil Pet
AppPublisherURL=https://github.com/arifdemirel/Evil-Overlord
DefaultDirName={autopf}\Evil Pet
DefaultGroupName=Evil Pet
PrivilegesRequired=lowest
OutputDir=..\installer_output
OutputBaseFilename=EvilPet-Setup-{#MyAppVersion}-win-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\NeuroPet.App.exe
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Code signing (optional): Build-Installer.ps1 -Sign registers an "evilpet"
; sign tool via ISCC's -s option and passes /DMySign. Signs the installer and
; the generated uninstaller (SHA-256 + RFC3161 timestamp, so signatures stay
; valid after cert expiry).
#if defined(MySign)
SignTool=evilpet
SignedUninstaller=yes
#endif
; A fresh publish contains no user data, so upgrades leave settings.json,
; companion.json and user-added artwork in {app} untouched.

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
; English is the built-in .NET fallback. Omit localized framework satellite assemblies.
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion; Excludes: "*.pdb,*.resources.dll"

[Icons]
Name: "{group}\Evil Pet"; Filename: "{app}\NeuroPet.App.exe"
Name: "{group}\Uninstall Evil Pet"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Evil Pet"; Filename: "{app}\NeuroPet.App.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\NeuroPet.App.exe"; Description: "Launch Evil Pet"; Flags: nowait postinstall unchecked
