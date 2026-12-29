# Run on a working Sandbox installation with the generic installer and disposable data.
param([Parameter(Mandatory)][string]$ExpectedSandbox,[Parameter(Mandatory)][string]$Installer)
$ErrorActionPreference = 'Stop'
if ($env:USERNAME -ne 'WDAGUtilityAccount' -or $env:COMPUTERNAME -ne $ExpectedSandbox) {
    throw 'Requires the designated Windows Sandbox'
}
$root = 'C:\ProgramData\Praxiom'
function Get-InstalledState {
    $registration = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{A53D1775-E8B2-4E8D-9FB3-52312AA1E7A4}_is1'
    (Get-ItemProperty $registration).DisplayVersion
    foreach ($name in 'Praxiom.App.exe','_setup\setup-helper.exe','secrets\encryption-key.json','appsettings.Production.json') {
        (Get-FileHash "$root\$name").Hash
    }
    if ((Get-Service Praxiom.App).Status -ne 'Running' -or !(Test-Path "$root\app.db")) {
        throw 'Missing service or database'
    }
    (Get-ScheduledTask -TaskName 'Praxiom Online Backup').Actions.Execute
    (Invoke-WebRequest http://localhost:5000 -UseBasicParsing -UseDefaultCredentials).StatusCode
}
$before = Get-InstalledState
$secret = "$root\secrets\encryption-key.json"
$held = "$secret.$([guid]::NewGuid()).held"
[IO.File]::Move($secret, $held)
try {
    $process = Start-Process $Installer '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
} finally {
    if (Test-Path $secret) { throw "Installer replaced missing key. Original retained at $held" }
    [IO.File]::Move($held, $secret)
}
if (!$process.ExitCode -or (Get-Content "$root\_setup\install.status" -Raw) -notmatch 'Verifica del database locale') {
    throw 'Expected the missing-key repair to fail preflight'
}
if (Compare-Object $before (Get-InstalledState)) { throw 'Existing installation changed' }
Write-Host 'Failed repair or upgrade preserved the installed service, settings, task and binaries.'
