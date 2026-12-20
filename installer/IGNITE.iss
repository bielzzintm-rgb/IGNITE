; IGNITE 6.0 — Windows x64 Installer Script (Inno Setup 6)
; Conforms to docs/01-24 (IGNITE 6.0 Revisão Fontes), AC01-AC245, SRC6-01..17, DR6-01..08.
; Driver-free: does NOT install kernel drivers and NEVER alters Windows Defender, SmartScreen, or Security policies.
; Security: NEVER performs elevated recursive deletion of %LOCALAPPDATA%\IGNITE or the Quarantine Vault (AC144).

#define MyAppName "IGNITE"
#define MyAppVersion "6.0.4"
#ifndef MyAppPublisher
  #define MyAppPublisher "IGNITE Project (Dev Build — Unsigned)"
#endif
#define MyAppExeName "IGNITE.exe"
#define PublishDir "..\artifacts\publish\win-x64"

[Setup]
; Stable RFC 4122 AppId preserved from 3.1 for seamless in-place upgrade
AppId={{9E7F5B32-4D2C-4A9C-B2AF-310031000031}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=..\LICENSE.txt
OutputDir=..\artifacts\installer
OutputBaseFilename=IGNITE_Setup_x64
SetupIconFile=..\src\Nexcore.Desktop\Assets\ignite.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName} ({#MyAppVersion})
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
#ifdef SIGN_TOOL_NAME
; When compiling a signed production release via scripts/sign.ps1 (Microsoft Artifact Signing or OV/EV cert),
; Inno Setup signs BOTH IGNITE_Setup_x64.exe AND its embedded unins000.exe for Windows 11 Smart App Control compatibility.
SignTool={#SIGN_TOOL_NAME}
SignedUninstaller=yes
#endif
VersionInfoVersion=6.0.4.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoProductName={#MyAppName}
VersionInfoDescription=Instalador IGNITE 6.0.4 (x64, driver-free, manifestos Windows 11, pronto para Microsoft Artifact Signing)

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "render_audit\*,idle_bench*.txt,compat_audit*.json,stress_optimize*.json"; Flags: ignoreversion restartreplace recursesubdirs createallsubdirs
Source: "..\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion

[UninstallDelete]
; Only remove application installation catalog files — user data & recovery journal in %LOCALAPPDATA%\IGNITE are preserved safely
Type: filesandordirs; Name: "{app}\catalog"

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Comment: "IGNITE 6.0.4"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; Comment: "IGNITE 6.0.4"

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
function InitializeSetup(): Boolean;
begin
  Result := True;
  if not IsWin64 then
  begin
    MsgBox('IGNITE 6.0.4 requer Windows 64 bits (x64).', mbCriticalError, MB_OK);
    Result := False;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    // Clean up optional HKCU Run startup value ONLY during uninstall (never touch HKCU\Run during install)
    if RegValueExists(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'IGNITE') then
      RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'IGNITE');

    if not UninstallSilent then
    begin
      MsgBox('O IGNITE 6.0.4 foi desinstalado com sucesso.' + #13#10 +
             'Por segurança (AC144), suas preferências locais, o histórico de recuperação e o Cofre de Quarentena em %LOCALAPPDATA%\IGNITE foram preservados e nunca são apagados silenciosamente.',
             mbInformation, MB_OK);
    end;
  end;
end;
