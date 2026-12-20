; NEXCORE 2.1 — Windows x64 Installer Script (Inno Setup 6)
; Conforms to docs/08_RELEASE.md, docs/16_SIGNING.md, and Section 15 of Master Protocol.
; Does NOT install kernel drivers, does NOT alter Windows Defender/SmartScreen/Security settings.

#define MyAppName "NEXCORE"
#define MyAppVersion "2.2.0"
#define MyAppPublisher "NEXCORE Project (Dev Build — Unsigned)"
#define MyAppExeName "NEXCORE.exe"
#define MyBrokerExeName "Nexcore.AdminBroker.exe"
#define PublishDir "..\artifacts\publish\win-x64"

[Setup]
AppId={{8D6E4A21-3C1B-4F8B-A19E-210022000022}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=..\LICENSE.txt
OutputDir=..\artifacts\installer
OutputBaseFilename=NEXCORE_Setup_x64
SetupIconFile=..\src\Nexcore.Desktop\Assets\nexcore.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName} — Windows Performance Engine ({#MyAppVersion})
Compression=lzma2/normal
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19044
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
DisableProgramGroupPage=yes
CloseApplications=yes
RestartApplications=no
SetupLogging=yes
VersionInfoVersion=2.2.0.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoProductName={#MyAppName} — Windows Performance Engine
VersionInfoDescription=Instalador oficial de desenvolvimento NEXCORE 2.2 (x64, driver-free)

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Comment: "NEXCORE — Windows Performance Engine"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; Comment: "NEXCORE — Windows Performance Engine"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallDelete]
; Only remove app installation files — NEVER delete user personal files or recovery journal without consent!
Type: filesandordirs; Name: "{app}\catalog"

[Code]
function InitializeSetup(): Boolean;
begin
  Result := True;
  if not IsWin64 then
  begin
    MsgBox('NEXCORE 2.1 requer Windows 64 bits (x64).', mbCriticalError, MB_OK);
    Result := False;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{localappdata}\NEXCORE');
    if DirExists(DataDir) then
    begin
      if MsgBox('Deseja preservar as preferências locais e o journal de recuperação do NEXCORE em ' + DataDir + '?' + #13#10 +
                'Clique em SIM para preservar (recomendado) ou NÃO para remover os dados locais do aplicativo.',
                mbConfirmation, MB_YESNO or MB_DEFBUTTON1) = IDNO then
      begin
        DelTree(DataDir, True, True, True);
      end;
    end;
  end;
end;
