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
  AcceptLicense: Boolean;
function ValidateSelectedLicense(): Boolean;
begin
  Result := AcceptLicense;
end;

'@
    foreach ($name in 'CopyFingerprint','ShowFingerprint','ExportActivation','ResetRestoreSelection','HasValidatedLicense','InitializeWizard','GetMachineId',
            'GetAllowedUsername','ShouldRestoreDatabase','GetRestoreBackupPath','NextButtonClick',
            'ShouldSkipPage','GetConfiguredUrl','GetInstallParams') {
        $routine = [regex]::Match($source, "(?ms)^(function|procedure) $name\b(?![^\r\n]*forward;).*?^end;")
        if (!$routine.Success) { throw "Missing wizard routine $name" }
        $script += "`r`n" + $routine.Value.Replace('procedure InitializeWizard;', 'procedure BuildPages;')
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
  LicensePage.Values[0] := '';
  Check(NextButtonClick(LicensePage.ID), 'Return to trial');
  CheckRestore(False, False);
  SaveStringToFile(ExpandConstant('{src}\result.txt'), 'PASS', False);
  Abort;
end;
'@
    Set-Content "$temp\check.iss" $script -Encoding UTF8
    & $compiler /Q "$temp\check.iss"
    if ($LASTEXITCODE) { throw 'Test compilation failed' }
    Start-Process "$temp\CheckRestore.exe" -ArgumentList '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /PORT=5001' -Wait
    $result = Get-Content "$temp\result.txt"
    if ($result -ne 'PASS') { throw "Wizard regression: $result" }
    Write-Host 'Restore wizard and automatic preservation decisions passed.'
}
finally {
    foreach ($file in 'check.iss','CheckRestore.exe','result.txt') {
        Remove-Item -LiteralPath "$temp\$file" -ErrorAction SilentlyContinue
    }
    Remove-Item -LiteralPath $temp.FullName
}
