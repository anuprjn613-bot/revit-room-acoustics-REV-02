; Inno Setup script. Expects built files in installer\staging\<year>\ (done by the GitHub workflow).
; Per-user install, no admin rights needed. Revit year pages are optional checkboxes.
#define AppName "Room Acoustics for Revit"
#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif

[Setup]
AppId={{B3C1D9A0-5E64-4F0B-9C77-2A1E6D0F4A11}
AppName={#AppName}
AppVersion={#AppVersion}
DefaultDirName={userappdata}\RoomAcoustics
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=output
OutputBaseFilename=RoomAcoustics-Revit-Setup-{#AppVersion}
Compression=lzma
SolidCompression=yes
WizardStyle=modern
UninstallFilesDir={userappdata}\RoomAcoustics\uninstall

[Types]
Name: "full"; Description: "Install for all Revit versions listed"; Flags: iscustom

[Components]
Name: "r2024"; Description: "Revit 2024"; Types: full
Name: "r2025"; Description: "Revit 2025"; Types: full
Name: "r2026"; Description: "Revit 2026"; Types: full

[Files]
Source: "staging\2024\*"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2024\RoomAcoustics"; Components: r2024; Flags: ignoreversion
Source: "RoomAcoustics.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2024"; Components: r2024; Flags: ignoreversion
Source: "staging\2025\*"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2025\RoomAcoustics"; Components: r2025; Flags: ignoreversion
Source: "RoomAcoustics.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2025"; Components: r2025; Flags: ignoreversion
Source: "staging\2026\*"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2026\RoomAcoustics"; Components: r2026; Flags: ignoreversion
Source: "RoomAcoustics.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2026"; Components: r2026; Flags: ignoreversion

[Code]
// Tick only the Revit versions that are actually installed.
function RevitInstalled(Year: string): Boolean;
begin
  Result := DirExists(ExpandConstant('{commonpf64}\Autodesk\Revit ' + Year));
end;

procedure CurPageChanged(CurPageID: Integer);
var i: Integer;
begin
  if CurPageID = wpSelectComponents then
  begin
    WizardForm.ComponentsList.Checked[0] := RevitInstalled('2024');
    WizardForm.ComponentsList.Checked[1] := RevitInstalled('2025');
    WizardForm.ComponentsList.Checked[2] := RevitInstalled('2026');
  end;
end;
