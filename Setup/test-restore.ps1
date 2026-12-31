# Exercise the installer's Pascal routines without packaging or running any install/uninstall actions.
$ErrorActionPreference = 'Stop'
$compiler = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source
if (!$compiler) { $compiler = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" }
$source = Get-Content -Raw (Join-Path $PSScriptRoot 'PraxiomInstaller.iss')
foreach ($file in 'build-installer.bat','install.bat','backup_script.ps1','restore_script.ps1','PraxiomInstaller.iss') {
    if ((Get-Content -Raw (Join-Path $PSScriptRoot $file)) -match '/DEncryptionKey|--encryption-key|read-secret|--value|RedirectStandardOutput') {
        throw "Unsafe secret transport in $file"
    }
}
$configuration = Get-Content -Raw (Join-Path $PSScriptRoot 'configure.ps1')
$preflight = $configuration.IndexOf('Check-Database "$work\restore.db"')
if ($preflight -lt 0 -or $preflight -gt $configuration.IndexOf("Write-Output 'PRAXIOM:STOP'")) {
    throw 'Selected backup must be checked before service interruption.'
}
foreach ($marker in [regex]::Matches($configuration, "Write-Output '(PRAXIOM:[A-Z]+)'")) {
    if (!$source.Contains("'" + $marker.Groups[1].Value + "': Phase(")) { throw 'Missing progress message.' }
}
$temp = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
try {
    $script = @'

[Setup]
AppName=Praxiom restore tests
AppVersion=1
PrivilegesRequired=lowest
CreateAppDir=no
Uninstallable=no
OutputDir=.
OutputBaseFilename=CheckRestore
[Code]
'@
    $script += "`r`n" + $source.Substring($source.IndexOf('[Code]') + 6,
        $source.IndexOf('function InitializeSetup') - $source.IndexOf('[Code]') - 6)
    # Only the validator result is simulated. Use existing files for the wizard's path checks.
    $script += @'
  AcceptLicense, AcceptBackup: Boolean;
  ChildCode: Integer;
function ValidateBackup(): Boolean;
begin
  Result := AcceptBackup;
end;
function ValidateSelectedLicense(): Boolean;
begin
  Result := AcceptLicense;
end;

'@
    foreach ($name in 'ChoosePreserve','ToggleDetails','Phase','BeginWork','EndWork','ReportFailure','SetupOutput','FailureText','CopyFingerprint','ShowFingerprint','ExportActivation','ResetRestoreSelection','HasValidatedLicense','InitializeWizard','GetMachineId',
            'GetAllowedUsername','ShouldRestoreDatabase','GetRestoreBackupPath','NextButtonClick',
            'ShouldSkipPage','GetConfiguredUrl','GetInstallParams') {
        $routine = [regex]::Match($source, "(?ms)^(function|procedure) $name\b(?![^\r\n]*forward;).*?^end;")
        if (!$routine.Success) { throw "Missing wizard routine $name" }
        $script += "`r`n" + $routine.Value.Replace('procedure InitializeWizard;', 'procedure BuildPages;').Replace('{commonappdata}', '{src}')
    }
    $script += @'

procedure Check(OK: Boolean; Scenario: string);
begin
  if not OK then begin
    SaveStringToFile(ExpandConstant('{src}\result.txt'), Scenario, False);
    Abort;
  end;
end;

procedure CheckRestore(Options, Restore: Boolean);
begin
  Check(ShouldSkipPage(RestoreOptionPage.ID) <> Options, 'Restore choice visibility');
  Check(ShouldSkipPage(RestoreFilePage.ID) <> Restore, 'Backup picker visibility');
  Check(ShouldRestoreDatabase() = Restore, 'Restore execution');
  Check((Pos('--skip-auto-db-restore', GetInstallParams('')) > 0) = Restore, 'Local preservation');
end;

procedure InitializeWizard;
begin
  BuildPages;
  if FileExists(ExpandConstant('{src}\Praxiom\app.db')) then begin
    Check(Preserve.Caption = 'Mantieni la licenza esistente', 'Licensed repair');
    Check(RestoreOptionPage.CheckListBox.Items[0] = 'Mantieni il database esistente', 'Keep local data');
  end else begin
    Check(Preserve.Caption = 'Inizia una prova gratuita', 'Clean installation');
    Check(RestoreOptionPage.CheckListBox.Items[0] = 'Crea un nuovo database', 'New database');
  end;
  Check(GetConfiguredUrl('') = 'http://localhost:5001', 'Requested shortcut and launch URL');
  Check(Pos('--app-url ' + AddQuotes(GetConfiguredUrl('')), GetInstallParams('')) > 0, 'Service URL');
  LicenseMachineIdEdit.Text := 'test-machine';
  LicenseAllowedUserEdit.Text := 'test-user';
  Check(NextButtonClick(LicensePage.ID), 'Trial');
  RestoreOptionPage.SelectedValueIndex := 1;
  CheckRestore(False, False);
  LicensePage.Values[0] := ExpandConstant('{srcexe}');
  Check(not NextButtonClick(LicensePage.ID), 'Invalid licence');
  CheckRestore(False, False);
  AcceptLicense := True;
  Check(NextButtonClick(LicensePage.ID), 'Valid licence');
  CheckRestore(True, False);
  RestoreOptionPage.SelectedValueIndex := 1;
  RestoreFilePage.Values[0] := 'backup.db';
  CheckRestore(True, True);
  RestoreFilePage.Values[0] := ExpandConstant('{srcexe}');
  Check(not NextButtonClick(RestoreFilePage.ID), 'Reject incompatible backup');
  AcceptBackup := True;
  Check(NextButtonClick(RestoreFilePage.ID), 'Retry valid backup');
  Check(not Details.Visible and Details.ReadOnly, 'Hidden read-only diagnostics');
  SetupOutput('confidential', False, True);
  Check(Details.Lines.Count = 0, 'Untrusted output excluded');
  BeginWork('Verifica', 'Test');
  Check(not NextButtonClick(LicensePage.ID), 'Busy wizard rejects navigation');
  Check(ExecAndLogOutput(ExpandConstant('{src}\progress.bat'), '', '', SW_HIDE,
    ewWaitUntilTerminated, ChildCode, @SetupOutput) and (ChildCode = 0), 'Progress child');
  Check((Details.Lines.Count = 3) and (Pos('Ripristino', Details.Text) > 0) and
    (Pos('confidential', Details.Text) = 0), 'Progress allowlist');
  EndWork;
  Check(Pos('parziale', FailureText('unknown')) > 0, 'Unknown status');
  Check(Pos('Ripristino non riuscito', FailureText('ERROR: Ripristino del database|PARTIAL')) > 0, 'Restore failure');
  Check(Pos('verificato', FailureText('ERROR: Avvio del servizio|FILES_VERIFIED')) > 0, 'Verified recovery');
  AcceptLicense := False;
  Check(not NextButtonClick(LicensePage.ID), 'Same path failed revalidation');
  CheckRestore(False, False);
  AcceptLicense := True;
  Check(NextButtonClick(LicensePage.ID), 'Retry');
  CheckRestore(True, False);
  RestoreOptionPage.SelectedValueIndex := 1;
  RestoreFilePage.Values[0] := 'backup.db';
  LicensePage.Values[0] := ExpandConstant('{sys}\cmd.exe');
  CheckRestore(False, False);
  Check(GetRestoreBackupPath() = '', 'Stale backup');
  Check(NextButtonClick(LicensePage.ID), 'Changed licence');
  CheckRestore(True, False);
  RestoreOptionPage.SelectedValueIndex := 1;
  Preserve.Checked := True;
  Check(NextButtonClick(LicensePage.ID), 'Return to trial');
  CheckRestore(False, False);
  SaveStringToFile(ExpandConstant('{src}\result.txt'), 'PASS', False);
  Abort;
end;
'@
    Set-Content "$temp\progress.bat" @('@echo off','echo PRAXIOM:VERIFY','echo confidential','echo PRAXIOM:RESTORE') -Encoding ASCII
    Set-Content "$temp\check.iss" $script -Encoding UTF8
    & $compiler /Q "$temp\check.iss"
    if ($LASTEXITCODE) { throw 'Test compilation failed' }
    foreach ($repair in $false,$true) {
        if ($repair) {
            $null = $temp.CreateSubdirectory('Praxiom')
            New-Item -ItemType File -Path "$temp\Praxiom\app.db","$temp\Praxiom\license.dat" | Out-Null
        }
        Set-Content "$temp\result.txt" 'Not completed'
        Start-Process "$temp\CheckRestore.exe" -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /PORT=5001' -Wait
        $result = Get-Content "$temp\result.txt"
        if ($result -ne 'PASS') { throw "Wizard regression: $result" }
    }
    Write-Host 'Restore wizard and automatic preservation decisions passed.'
}
finally {
    foreach ($file in 'check.iss','CheckRestore.exe','result.txt','progress.bat') {
        Remove-Item -LiteralPath "$temp\$file" -ErrorAction SilentlyContinue
    }
    foreach ($file in 'app.db','license.dat') {
        Remove-Item -LiteralPath "$temp\Praxiom\$file" -ErrorAction SilentlyContinue
    }
    Remove-Item -LiteralPath "$temp\Praxiom" -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $temp.FullName
}
