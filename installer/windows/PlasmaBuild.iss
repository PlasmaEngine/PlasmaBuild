; The version is defined once, in Directory.Build.props. scripts/Build-WindowsInstaller.ps1 and CI pass it as
; /DAppVersion=<version> from: dotnet msbuild src/PlasmaBuild.CLI/PlasmaBuild.CLI.csproj -getProperty:Version
#ifndef AppVersion
  #error Pass /DAppVersion=<version>; read it with: dotnet msbuild src/PlasmaBuild.CLI/PlasmaBuild.CLI.csproj -getProperty:Version
#endif
#ifndef CliPublishDir
  #define CliPublishDir "..\..\artifacts\publish\win-x64"
#endif
#ifndef VsixPath
  #define VsixPath "..\..\src\PlasmaBuild.VisualStudio\bin\Release\net472\PlasmaBuild.VisualStudio.vsix"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\artifacts\installer"
#endif

[Setup]
AppId={{48BEFE4B-13D2-4938-B328-D551FA4F0803}
AppName=PlasmaBuild
AppVersion={#AppVersion}
AppPublisher=Plasma Technology
DefaultDirName={localappdata}\Programs\PlasmaBuild
DefaultGroupName=PlasmaBuild
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=PlasmaBuild-{#AppVersion}-Windows-x64-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\..\assets\branding\plasmabuild.ico
WizardImageFile=assets\wizard-image.png
WizardSmallImageFile=assets\wizard-small.png
WizardImageStretch=no
ChangesEnvironment=yes
UninstallDisplayIcon={app}\PlasmaBuildUI.exe
CloseApplications=yes

[Files]
Source: "{#CliPublishDir}\PlasmaBuildUI.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#CliPublishDir}\PlasmaBuild.Distributed.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#CliPublishDir}\PlasmaBuildNet.Dashboard.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#CliPublishDir}\*"; DestDir: "{app}"; Excludes: "IDE\VisualStudio\PlasmaBuild.VisualStudio.vsix,PlasmaBuildUI.exe,PlasmaBuild.Distributed.dll,PlasmaBuildNet.Dashboard.exe"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#VsixPath}"; DestDir: "{app}\IDE\VisualStudio"; DestName: "PlasmaBuild.VisualStudio.vsix"; Flags: ignoreversion
Source: "Set-PlasmaBuildEnvironment.ps1"; DestDir: "{app}\Installer"; Flags: ignoreversion
Source: "Install-VisualStudioExtension.ps1"; DestDir: "{app}\Installer"; Flags: ignoreversion

[InstallDelete]
; The Workbench links PlasmaUI statically since PlasmaUI 0.5; remove the DLLs older versions installed.
Type: files; Name: "{app}\plFoundation.dll"
Type: files; Name: "{app}\plUi*.dll"
Type: files; Name: "{app}\TracyClient.dll"

[Tasks]
Name: "visualstudioextension"; Description: "Install the PlasmaBuild Visual Studio extension"; GroupDescription: "Visual Studio integration:"
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Icons]
Name: "{group}\PlasmaBuild"; Filename: "{app}\PlasmaBuildUI.exe"; WorkingDir: "{userdocs}"; Comment: "Open the PlasmaBuild Workbench"
Name: "{group}\PlasmaBuild Coordinator + Local Agent"; Filename: "{app}\plasmabuild.exe"; Parameters: "coordinator start --dashboard"; WorkingDir: "{userdocs}"; Comment: "Start the distributed-build coordinator, dashboard, and local build agent"
Name: "{group}\Uninstall PlasmaBuild"; Filename: "{uninstallexe}"
Name: "{autodesktop}\PlasmaBuild"; Filename: "{app}\PlasmaBuildUI.exe"; WorkingDir: "{userdocs}"; Comment: "Open the PlasmaBuild Workbench"; Tasks: desktopicon

[Run]
Filename: "{sysnative}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""{app}\Installer\Set-PlasmaBuildEnvironment.ps1"" -InstallDirectory ""{app}"""; StatusMsg: "Configuring PlasmaBuild..."; Check: ShouldConfigureIntegration; Flags: runhidden waituntilterminated
Filename: "{app}\IDE\VisualStudio\PlasmaBuild.VisualStudio.vsix"; StatusMsg: "Waiting for the Visual Studio Extension Installer..."; Tasks: visualstudioextension; Check: ShouldUseStandardVisualStudioExtensionInstaller; Flags: shellexec waituntilterminated
Filename: "{sysnative}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""{app}\Installer\Install-VisualStudioExtension.ps1"" -VsixPath ""{app}\IDE\VisualStudio\PlasmaBuild.VisualStudio.vsix"""; StatusMsg: "Installing the Visual Studio extension..."; Check: ShouldInstallVisualStudioExtensionSilently; Flags: runhidden waituntilterminated
Filename: "{app}\PlasmaBuildUI.exe"; Description: "Launch PlasmaBuild Workbench"; WorkingDir: "{userdocs}"; Check: ShouldLaunchWorkbench; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sysnative}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-WindowStyle Hidden -NoProfile -ExecutionPolicy Bypass -File ""{app}\Installer\Install-VisualStudioExtension.ps1"" -VsixPath ""{app}\IDE\VisualStudio\PlasmaBuild.VisualStudio.vsix"" -Interactive -Uninstall -SilentMarkerPath ""{app}\Installer\.silent-uninstall"""; RunOnceId: "RemovePlasmaBuildVisualStudioExtension"; Check: ShouldConfigureIntegration; Flags: waituntilterminated
Filename: "{sysnative}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File ""{app}\Installer\Set-PlasmaBuildEnvironment.ps1"" -InstallDirectory ""{app}"" -Uninstall"; RunOnceId: "RemovePlasmaBuildEnvironment"; Check: ShouldConfigureIntegration; Flags: runhidden waituntilterminated

[Code]
function IsSmokeTest: Boolean;
var
  Index: Integer;
begin
  Result := False;
  for Index := 1 to ParamCount do
  begin
    if CompareText(ParamStr(Index), '/SMOKETEST') = 0 then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

function HasCommandLineParameter(Name: String): Boolean;
var
  Index: Integer;
begin
  Result := False;
  for Index := 1 to ParamCount do
  begin
    if CompareText(ParamStr(Index), Name) = 0 then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

function ShouldConfigureIntegration: Boolean;
begin
  Result := not IsSmokeTest and
    not FileExists(ExpandConstant('{app}\Installer\.smoke-test'));
end;

function ShouldUseStandardVisualStudioExtensionInstaller: Boolean;
begin
  Result := ShouldConfigureIntegration and not WizardSilent;
end;

function ShouldInstallVisualStudioExtensionSilently: Boolean;
begin
  Result := ShouldConfigureIntegration and WizardSilent and
    HasCommandLineParameter('/INSTALLVSIX');
end;

function ShouldLaunchWorkbench: Boolean;
begin
  Result := not IsSmokeTest;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and IsSmokeTest then
  begin
    SaveStringToFile(
      ExpandConstant('{app}\Installer\.smoke-test'),
      'Installer integration actions intentionally skipped.',
      False);
  end;
end;

function InitializeUninstall(): Boolean;
var
  SilentMarkerPath: String;
begin
  SilentMarkerPath := ExpandConstant('{app}\Installer\.silent-uninstall');
  if UninstallSilent then
  begin
    SaveStringToFile(
      SilentMarkerPath,
      'Use unattended Visual Studio extension removal.',
      False);
  end
  else if FileExists(SilentMarkerPath) then
  begin
    DeleteFile(SilentMarkerPath);
  end;

  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  MarkerPath: String;
  SilentMarkerPath: String;
  WasSmokeTest: Boolean;
begin
  MarkerPath := ExpandConstant('{app}\Installer\.smoke-test');
  SilentMarkerPath := ExpandConstant('{app}\Installer\.silent-uninstall');
  if CurUninstallStep = usPostUninstall then
  begin
    WasSmokeTest := FileExists(MarkerPath);
    if WasSmokeTest then
      DeleteFile(MarkerPath);
    if FileExists(SilentMarkerPath) then
      DeleteFile(SilentMarkerPath);
    if WasSmokeTest then
    begin
      RemoveDir(ExpandConstant('{app}\Installer'));
      RemoveDir(ExpandConstant('{app}'));
    end;
  end;
end;
