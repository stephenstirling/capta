; Capta setup (Inno Setup 6): a thin installer around the self-signed MSIX bundle.
;
; It doesn't copy Capta anywhere itself. If this PC doesn't already trust the certificate that signed this
; release's bundle, it adds it (Windows asks for administrator approval for that step only), then installs the
; bundle for the user who ran setup. Releases signed with the repository's one certificate need the approval
; once; setup is otherwise quiet, which lets Integra update Capta without a prompt. See docs/releasing.md.
;
; Build: ISCC /DAppVersion=1.1.0 /DBundlePath=<signed .msixbundle> /DCertPath=<.cer> /O<dir> installer\Capta.iss
; (.github/workflows/release.yml does this.)

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PackageName
  #define PackageName "StephenStirling.Capta"
#endif
#ifndef BundlePath
  #error Pass /DBundlePath=<the signed .msixbundle>
#endif
#ifndef CertPath
  #error Pass /DCertPath=<the .cer that signed it>
#endif

[Setup]
AppId={{5E2E4DB3-3976-4DE2-B9CB-C09231475273}
AppName=Capta
AppVersion={#AppVersion}
AppVerName=Capta {#AppVersion}
AppPublisher=Stephen Stirling
AppPublisherURL=https://github.com/stephenstirling/capta
AppSupportURL=https://github.com/stephenstirling/capta/issues
CreateAppDir=no
DisableProgramGroupPage=yes
DisableDirPage=yes
Uninstallable=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22621
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\src\Stirling.Shared\Assets\Capta\Capta.ico
OutputBaseFilename=Capta-Setup-{#AppVersion}-x64

[Messages]
WelcomeLabel1=Install Capta {#AppVersion}
WelcomeLabel2=Capta is a fast, HDR-correct screen-capture app.%n%nThis setup isn't signed by a certificate Windows already trusts. If this PC doesn't trust its certificate yet, Windows asks for administrator approval to add it to the Trusted People store, then Capta installs for your account.%n%nOnly continue if you downloaded it from github.com/stephenstirling/capta.
FinishedHeadingLabel=Capta is installed
FinishedLabel=Capta is running in the notification area. Press Print Screen to take a capture. To remove it later, use Installed apps in Windows Settings.

[Files]
Source: "{#BundlePath}"; DestDir: "{tmp}"; DestName: "Capta.msixbundle"; Flags: ignoreversion
Source: "{#CertPath}"; DestDir: "{tmp}"; DestName: "Capta.cer"; Flags: ignoreversion
Source: "Install-Capta.ps1"; DestDir: "{tmp}"; Flags: ignoreversion

[Code]
// Runs one step of Install-Capta.ps1. All but 'Trust' run as the user who started setup (the package is
// installed for that user). 'Trust' needs an administrator, so it is started with the "runas" verb: Windows
// asks for approval, and an already-elevated setup (a CI runner, an administrator's console) isn't asked.
function RunStep(const Step: String; Elevated: Boolean): Integer;
var
  Params: String;
  ResultCode: Integer;
  Started: Boolean;
begin
  Params := '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\Install-Capta.ps1') + '"' +
    ' -Step ' + Step + ' -Folder "' + ExpandConstant('{tmp}') + '" -PackageName "{#PackageName}"';
  if Elevated then
    Started := ShellExec('runas', 'powershell.exe', Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode)
  else
    Started := Exec('powershell.exe', Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  if (not Started) and (ResultCode = 0) then
    ResultCode := -1;
  Log('Install-Capta.ps1 ' + Step + ' finished with code ' + IntToStr(ResultCode));
  Result := ResultCode;
end;

// Why Capta is still open, for the codes of Install-Capta.ps1's Close and Install steps.
function StillOpen(const Code: Integer): String;
begin
  case Code of
    4: Result := 'Capta is recording, so setup stopped. Nothing was changed, and the recording goes on.' + #13#10#13#10 +
         'Finish the recording, then run setup again.';
    5: Result := 'Capta''s editor has markup you haven''t kept, so setup stopped. Nothing was changed.' + #13#10#13#10 +
         'Press Done in the editor or close it, then run setup again.';
    6: Result := 'Capta is still running, so setup stopped. Nothing was changed.' + #13#10#13#10 +
         'Right-click Capta''s icon in the notification area and choose Exit, then run setup again.';
  else
    Result := 'Setup couldn''t ask Capta to close (code ' + IntToStr(Code) + '). Nothing was changed. Details: %TEMP%\Capta-Setup.log';
  end;
end;

// Before anything is changed, and before any administrator prompt: Capta is asked to quit, and never forced. A
// message returned here stops setup with exit code 7, also when it runs silently (Integra).
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Result := '';
  ExtractTemporaryFile('Install-Capta.ps1');
  Code := RunStep('Close', False);
  if Code <> 0 then
    Result := StillOpen(Code);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if CurStep <> ssPostInstall then
    Exit;

  // Already trusted (the release's certificate was trusted before): no administrator step at all.
  if RunStep('Check', False) <> 0 then
  begin
    WizardForm.StatusLabel.Caption := 'Trusting this release''s certificate...';
    Code := RunStep('Trust', True);
    if Code <> 0 then
    begin
      SuppressibleMsgBox('Capta could not be installed: the certificate could not be trusted (code ' +
        IntToStr(Code) + '). Details: %TEMP%\Capta-Setup.log', mbCriticalError, MB_OK, IDOK);
      RunStep('Start', False);   // setup closed it
      Abort;
    end;
  end;

  WizardForm.StatusLabel.Caption := 'Installing Capta...';
  Code := RunStep('Install', False);
  if Code = 6 then
  begin
    SuppressibleMsgBox('Capta was opened again while setup was running, so it wasn''t updated.' + #13#10#13#10 +
      'Right-click Capta''s icon in the notification area and choose Exit, then run setup again.', mbError, MB_OK, IDOK);
    Abort;
  end;
  if Code <> 0 then
  begin
    RunStep('Start', False);
    SuppressibleMsgBox('Capta could not be installed (code ' + IntToStr(Code) + '). Details: %TEMP%\Capta-Setup.log',
      mbCriticalError, MB_OK, IDOK);
    Abort;
  end;
end;
