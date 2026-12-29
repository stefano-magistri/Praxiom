# Requires a clean disposable Sandbox. No existing data, installation or service allowed.
param([Parameter(Mandatory)][string]$ExpectedSandbox, [Parameter(Mandatory)][string]$Installer)
$ErrorActionPreference = 'Stop'
$root = 'C:\ProgramData\Praxiom'
if ($env:USERNAME -ne 'WDAGUtilityAccount' -or $env:COMPUTERNAME -ne $ExpectedSandbox -or
    (Test-Path $root) -or (Get-Service Praxiom.App -ErrorAction SilentlyContinue)) {
    throw 'Requires an empty, designated Windows Sandbox'
}
function Invoke-SetupFailure($expected) {
    $process = Start-Process $Installer '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait -PassThru
    if (!$process.ExitCode -or (Get-Content "$root\_setup\install.status" -Raw) -notmatch $expected) {
        throw "Expected setup failure during $expected"
    }
    if ((Get-Service Praxiom.App -ErrorAction SilentlyContinue) -or (Test-Path "$root\Praxiom.App.exe") -or
        (Test-Path "$root\secrets\encryption-key.json")) {
        throw 'Incomplete installation left behind'
    }
}
New-Item -ItemType Directory -Path $root | Out-Null
$blocker = New-Item -ItemType File -Path "$root\secrets"
try { Invoke-SetupFailure 'configurazione protetta' }
finally { Remove-Item -LiteralPath $blocker.FullName }
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,5000)
$listener.Start()
try { Invoke-SetupFailure 'Avvio del servizio' }
finally { $listener.Stop() }
Write-Host 'Secret directory and service startup failure checks passed.'
