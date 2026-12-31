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
if ($preflight -lt 0 -or $preflight -gt $configuration.IndexOf("Write-Phase 'PRAXIOM:STOP'")) {
    throw 'Selected backup must be checked before service interruption.'
}
foreach ($marker in [regex]::Matches($configuration, "Write-Output '(PRAXIOM:[A-Z]+)'")) {
    if (!$source.Contains("'" + $marker.Groups[1].Value + "': Phase(")) { throw 'Missing progress message.' }
}
# Exercise only the staging block, never the service or installed paths.
$errors = $null
$tree = [Management.Automation.Language.Parser]::ParseInput($configuration, [ref]$null, [ref]$errors)
if ($errors) { throw $errors[0] }
$block = $tree.Find({
    param($node)
    $node -is [Management.Automation.Language.IfStatementAst] -and
        $node.Clauses[0].Item1.Extent.Text -eq '$env:newDatabase -eq ''1'''
}, $false)
if (!$block) { throw 'Missing new database recovery step' }
$save = [scriptblock]::Create($block.Clauses[0].Item2.Statements[0].Extent.Text)
$lab = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
try {
    $stage = $lab.CreateSubdirectory('stage').FullName
    $backup = $lab.CreateSubdirectory('backup').FullName
    [IO.File]::WriteAllText("$stage\app.db", 'synthetic')
    [IO.File]::WriteAllText("$stage\app.db-wal", 'pending')
    try { & $save; throw 'Pending WAL was accepted' }
    catch { if ($_.Exception.Message -ne 'Incomplete checkpoint') { throw } }
    if (![IO.File]::Exists("$stage\app.db")) { throw 'Staged database lost' }
    [IO.File]::WriteAllText("$stage\app.db-wal", '')
    & $save
    $saved = @(Get-ChildItem -LiteralPath $backup -Filter 'app_pre_new_*.db')
    if ($saved.Count -ne 1 -or [IO.File]::ReadAllText($saved[0].FullName) -ne 'synthetic' -or
        (Get-ChildItem -LiteralPath $stage)) { throw 'Invalid pre-replacement recovery copy' }
} finally { $lab.Delete($true) }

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
[Files]
Source: "test.bin.*"; Flags: dontcopy
[Code]
'@
    $script += "`r`n" + $source.Substring($source.IndexOf('[Code]') + 6,
        $source.IndexOf('function InitializeSetup') - $source.IndexOf('[Code]') - 6)
    # Only the validator result is simulated. Use existing files for the wizard's path checks.
    $script += @'
  AcceptLicense, AcceptBackup: Boolean;
  ChildCode: Integer;
  CancelTest, ConfirmTest: Boolean;
function ValidateBackup(): Boolean;
begin
  Result := AcceptBackup;
end;
function ValidateSelectedLicense(): Boolean;
begin
  Result := AcceptLicense;
end;

'@
    foreach ($name in 'PageText','ChooseJourney','FormatJourney','CopyDetails','ToggleDetails','Phase','BeginWork','EndWork','ReportFailure','SetupOutput','FailureText','EnsureHelper','RecordExport','CancelButtonClick','ExportActivation','ResetRestoreSelection','HasValidatedLicense','StartFresh','InitializeWizard','GetMachineId',
            'GetAllowedUsername','ShouldRestoreDatabase','GetRestoreBackupPath','NextButtonClick',
            'ShouldSkipPage','GetConfiguredUrl','GetInstallParams','UpdateReadyMemo','VerifyOutcome','ShouldOpenInstalledApplication') {
        $routine = [regex]::Match($source, "(?ms)^(function|procedure) $name\b(?![^\r\n]*forward;).*?^end;")
        if (!$routine.Success) { throw "Missing wizard routine $name" }
        if ($name -eq 'EnsureHelper') { $script += "`r`n" + (Get-Content -Raw "$PSScriptRoot\Responsive.iss") }
        $script += "`r`n" + $routine.Value.Replace('{#HelperParts}','1').Replace('procedure InitializeWizard;', 'procedure BuildPages;').Replace('{commonappdata}', '{src}').Replace('{app}', '{src}')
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
    Check(Journey.CheckListBox.Items[2] = 'Aggiorna o ripara Praxiom', 'Licensed repair');
    Check(RestoreOptionPage.CheckListBox.Items[0] = 'Mantieni il database esistente', 'Keep local data');
  end else begin
    Check(Journey.CheckListBox.Items[2] = 'Prova gratuitamente Praxiom', 'Clean installation');
    Check(RestoreOptionPage.CheckListBox.Items[0] = 'Crea un nuovo database', 'New database');
  end;
  Check(GetConfiguredUrl('') = 'http://localhost:5001', 'Requested shortcut and launch URL');
  Check(Pos('--app-url ' + AddQuotes(GetConfiguredUrl('')), GetInstallParams('')) > 0, 'Service URL');
  MachineId := 'test-machine';
  AllowedUsername := 'test-user';
  Journey.SelectedValueIndex := 1;
  Check(not ShouldSkipPage(RequestPage.ID) and ShouldSkipPage(LicensePage.ID), 'Request only');
  Check(not RecordExport(ExpandConstant('{srcexe}'), 1) and ShouldSkipPage(SavedPage.ID), 'Failed export');
  Check(RecordExport(ExpandConstant('{srcexe}'), 0) and not ShouldSkipPage(SavedPage.ID), 'Export success');
  Check((SavedName.Caption = 'CheckRestore.exe') and (SavedLocation.Text = ExpandConstant('{src}')), 'Saved filename and folder');
  CancelTest := True;
  ConfirmTest := True;
  CancelButtonClick(SavedPage.ID, CancelTest, ConfirmTest);
  Check(CancelTest and not ConfirmTest, 'Successful close without cancellation warning');
  Check(NextButtonClick(SavedPage.ID) and not ShouldSkipPage(LicensePage.ID), 'Licence received');
  Journey.SelectedValueIndex := 2;
  Check(NextButtonClick(Journey.ID) and ShouldSkipPage(LicensePage.ID), 'Trial or silent preservation');
  RestoreOptionPage.SelectedValueIndex := 1;
  CheckRestore(False, False);
  Journey.SelectedValueIndex := 0;
  LicensePage.Values[0] := ExpandConstant('{srcexe}');
  Check(not NextButtonClick(LicensePage.ID), 'Invalid licence');
  CheckRestore(False, False);
  AcceptLicense := True;
  Check(NextButtonClick(LicensePage.ID), 'Valid licence');
  CheckRestore(True, False);
  RestoreOptionPage.SelectedValueIndex := 1;
  RestoreFilePage.Values[0] := 'backup.db';
  CheckRestore(True, True);
  Check(Pos('backup.db', UpdateReadyMemo(' ', #13#10, '', '', '', '', '', '')) > 0, 'Summary shows selected backup');
  Check(SummaryValues[3].Caption = 'backup.db', 'Backup summary row');
  Check(not VerifyOutcome('LICENSED|CREATED') and not VerifyOutcome('TRIAL|RESTORED') and
    VerifyOutcome('LICENSED|RESTORED'), 'Fail closed on missing restore or licence');
  Check(not ShouldOpenInstalledApplication(), 'No launch before success');
  Configured := True;
  Check(ShouldOpenInstalledApplication(), 'Launch after success');
  InstallFailed := True;
  Check(not ShouldOpenInstalledApplication(), 'No launch after failure');
  Check(Pos('recuperata', FailureText('ERROR: Avvio|RECOVERED')) > 0, 'Verified recovery');
  Check(Pos('recuperata', FailureText('ERROR: Avvio|PARTIAL')) = 0, 'Unverified recovery');
  RestoreFilePage.Values[0] := ExpandConstant('{srcexe}');
  Check(not NextButtonClick(RestoreFilePage.ID), 'Reject incompatible backup');
  AcceptBackup := True;
  Check(NextButtonClick(RestoreFilePage.ID), 'Retry valid backup');
  Check(not Details.Visible and Details.ReadOnly, 'Hidden read-only diagnostics');
  SetupOutput('confidential', False, True);
  Check(Details.Lines.Count = 0, 'Untrusted output excluded');
  BeginWork('Verifica', 'Test');
  Check(not NextButtonClick(LicensePage.ID), 'Busy wizard rejects navigation');
  Unpack('test.bin', 2);
  Check(GetSHA256OfFile(ExpandConstant('{tmp}\test.bin')) = GetSHA256OfFile(ExpandConstant('{src}\original.bin')), 'Exact binary reassembly');
  PostMessage(DetailsButton.Handle, $00F5, 0, 0);
  Check(RunBatch(ExpandConstant('{src}\progress.bat'), '', ChildCode) and (ChildCode = 0), 'Progress child');
  Check(Details.Visible and CopyButton.Visible, 'Expand during process wait');
  PostMessage(DetailsButton.Handle, $00F5, 0, 0);
  Check((Details.Lines.Count = 3) and (Pos('Ripristino', Details.Text) > 0) and
    (Pos('confidential', Details.Text) = 0), 'Progress allowlist');
  Check(RunChild(ExpandConstant('{cmd}'), '/D /C exit 23', ExpandConstant('{src}'), '', ChildCode)
    and (ChildCode = 23), 'Failure exit code');
  Check(not Details.Visible and not CopyButton.Visible, 'Collapse during process wait');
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
  if ExistingLicense then begin
    RestoreOptionPage.SelectedValueIndex := 2;
    Check(StartFresh() and (Pos('--new-database', GetInstallParams('')) > 0), 'Explicit new database');
    UsingInstalled := True;
    ValidatedLicensePath := '';
    RestoreOptionPage.SelectedValueIndex := 1;
    CheckRestore(True, True);
  end;
  ExistingTrial := True;
  ExistingLicense := False;
  CheckRestore(False, False);
  Journey.SelectedValueIndex := 2;
  Check(NextButtonClick(Journey.ID), 'Return to trial');
  CheckRestore(False, False);
  SaveStringToFile(ExpandConstant('{src}\result.txt'), 'PASS', False);
  Abort;
end;
'@
    $binary = [byte[]](0..255)
    [IO.File]::WriteAllBytes("$temp\original.bin", $binary)
    [IO.File]::WriteAllBytes("$temp\test.bin.0", $binary[0..99])
    [IO.File]::WriteAllBytes("$temp\test.bin.1", $binary[100..255])
    Set-Content "$temp\progress.bat" @('@echo off','>install.progress echo PRAXIOM:VERIFY','>>install.progress echo confidential','>>install.progress echo PRAXIOM:RESTORE') -Encoding ASCII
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
    foreach ($file in 'check.iss','CheckRestore.exe','result.txt','progress.bat','install.progress','test.bin.0','test.bin.1','original.bin') {
        Remove-Item -LiteralPath "$temp\$file" -ErrorAction SilentlyContinue
    }
    foreach ($file in 'app.db','license.dat') {
        Remove-Item -LiteralPath "$temp\Praxiom\$file" -ErrorAction SilentlyContinue
    }
    Remove-Item -LiteralPath "$temp\Praxiom" -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $temp.FullName
}
