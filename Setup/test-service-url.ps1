# Run only in a fresh Windows Sandbox with two installers built using the same disposable key.
param([Parameter(Mandatory)][string]$ExpectedSandbox,
      [Parameter(Mandatory)][string]$Installer,
      [Parameter(Mandatory)][string]$Upgrade)
$ErrorActionPreference = 'Stop'
$root = 'C:\ProgramData\Praxiom'
$service = 'Praxiom.App'
if ($env:USERNAME -ne 'WDAGUtilityAccount' -or $env:COMPUTERNAME -ne $ExpectedSandbox -or
    (Test-Path $root) -or (Get-Service $service -ErrorAction SilentlyContinue)) {
    throw 'Requires a clean, designated Windows Sandbox.'
}
function Invoke-Setup($file, $port, $expectFailure = $false) {
    $arguments = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
    if ($port) { $arguments += " /PORT=$port" }
    $process = Start-Process $file -ArgumentList $arguments -Wait -PassThru
    $status = (Get-Content "$root\_setup\install.status" -Raw).Trim()
    if ($expectFailure) {
        if (!$process.ExitCode -or $status -notlike 'ERROR: Avvio del servizio*' -or $status -like '*Recupero manuale*') {
            throw "Expected failed startup with successful rollback. Exit $($process.ExitCode), $status"
        }
    } elseif ($process.ExitCode -or $status -ne 'SUCCESS') {
        throw "Setup failed. Exit $($process.ExitCode), $status"
    }
}
function Assert-Endpoint($port) {
    $url = "http://localhost:$port"
    $instance = Get-CimInstance Win32_Service -Filter "Name='$service'"
    if ($instance.State -ne 'Running' -or $instance.PathName -ne ('"{0}\Praxiom.App.exe" --urls "{1}"' -f $root,$url)) {
        throw "Incorrect service configuration for $url"
    }
    if (!(Get-NetTCPConnection -State Listen -LocalPort $port -OwningProcess $instance.ProcessId)) {
        throw "Service does not own port $port"
    }
    if ((Invoke-WebRequest $url -UseBasicParsing -UseDefaultCredentials -TimeoutSec 20).StatusCode -ne 200) {
        throw "Unexpected HTTP status at $url"
    }
    foreach ($shortcut in "$env:PUBLIC\Desktop\Praxiom Web.url","$env:ProgramData\Microsoft\Windows\Start Menu\Programs\Praxiom\Praxiom Web.url") {
        if ("URL=$url" -notin (Get-Content -LiteralPath $shortcut)) { throw "Wrong URL in $shortcut" }
    }
    Write-Output "Verified SCM, PID $($instance.ProcessId), HTTP and both web shortcuts at $url"
}
Invoke-Setup $Installer 0
Assert-Endpoint 5000
Invoke-Setup $Installer 5001
Assert-Endpoint 5001
if (Get-NetTCPConnection -LocalPort 5000 -State Listen -ErrorAction SilentlyContinue) { throw 'Old port still active' }
Invoke-Setup $Installer 5001
Assert-Endpoint 5001
if ([version](Get-Item $Upgrade).VersionInfo.FileVersion -le [version](Get-Item $Installer).VersionInfo.FileVersion) {
    throw 'The second installer must be a newer version.'
}
$previous = (Get-FileHash "$root\Praxiom.App.exe").Hash
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,5000)
$listener.Start()
try {
    Invoke-Setup $Upgrade 5000 $true
    Assert-Endpoint 5001
    if ((Get-FileHash "$root\Praxiom.App.exe").Hash -ne $previous) { throw 'Previous executable changed' }
} finally { $listener.Stop() }
Write-Output 'Occupied port and failed upgrade rollback passed.'
