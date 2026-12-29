# Run inside a disposable, licensed Windows Sandbox with seeded synthetic data only.
param([Parameter(Mandatory)][string]$ExpectedSandbox)
$ErrorActionPreference = 'Stop'
if ($env:USERNAME -ne 'WDAGUtilityAccount' -or $env:COMPUTERNAME -ne $ExpectedSandbox) {
    throw 'Run only in the designated Windows Sandbox'
}
$root = 'C:\ProgramData\Praxiom'
$helper = "$root\_setup\setup-helper.exe"
$restore = "$root\restore_script.ps1"
$secret = "$root\secrets\encryption-key.json"
$dir = New-Item -ItemType Directory -Path "$env:TEMP\$([Guid]::NewGuid())"
function Snapshot($target) {
    Stop-Service Praxiom.App
    try {
        Copy-Item "$root\app.db" $target
        if (Test-Path "$root\app.db-wal") { Copy-Item "$root\app.db-wal" "$target-wal" }
        & $helper check-db $target $secret
        if ($LASTEXITCODE) { throw 'Snapshot invalid' }
    } finally { Start-Service Praxiom.App }
}
try {
    Snapshot "$dir\good.db"
    Copy-Item "$dir\good.db" "$dir\bad.db"
    $file = [IO.File]::OpenWrite("$dir\bad.db")
    try { $file.SetLength(1024) } finally { $file.Dispose() }
    # Create a valid, unrelated DPAPI fixture entirely inside the disposable guest.
    Add-Type -AssemblyName System.Security
    $wrong = [Text.Encoding]::UTF8.GetBytes([Guid]::NewGuid().ToString('N'))
    try {
        $protected = [Security.Cryptography.ProtectedData]::Protect($wrong, $null, 'LocalMachine')
        @{Format='v1'; Protection='DPAPI-LocalMachine'; Payload=[Convert]::ToBase64String($protected)} |
            ConvertTo-Json | Set-Content "$dir\wrong.json" -Encoding ASCII
    } finally { [Array]::Clear($wrong, 0, $wrong.Length) }
    & $helper check-db "$dir\good.db" "$dir\wrong.json"
    if (!$LASTEXITCODE) { throw 'Wrong key accepted' }
    $before = (Get-CimInstance Win32_Service -Filter "Name='Praxiom.App'").ProcessId
    try { & $restore -BackupPath "$dir\bad.db"; throw 'Corrupt backup accepted' }
    catch { if ($_ -notmatch 'integrity or compatibility') { throw } }
    if (!$before -or $before -ne (Get-CimInstance Win32_Service -Filter "Name='Praxiom.App'").ProcessId) {
        throw 'Preflight interrupted the service'
    }
    $held = [IO.File]::Open("$root\app.db",'Open','Read','ReadWrite')
    try {
        try { & $restore -BackupPath "$dir\good.db"; throw 'Locked file replaced' }
        catch { if ($_ -notmatch 'Previous state recovered') { throw } }
    } finally { $held.Dispose() }
    if ((Get-Service Praxiom.App).Status -ne 'Running') { throw 'Locked-file recovery failed' }
    # Fail exactly the first start after replacement. Recovery must start the real service.
    $attempts = @{ Count = 0 }
    function Start-Service($Name) {
        if (++$attempts.Count -eq 1) { throw 'Injected startup failure' }
        Microsoft.PowerShell.Management\Start-Service -Name $Name
    }
    try { & $restore -BackupPath "$dir\good.db"; throw 'Startup failure ignored' }
    catch { if ($_ -notmatch 'Previous state recovered.*Injected startup failure') { throw } }
    if ($attempts.Count -ne 2 -or (Get-Service Praxiom.App).Status -ne 'Running') { throw 'Rollback failed' }
    & $restore -BackupPath "$dir\good.db"
    Snapshot "$dir\restored.db"
    Write-Host 'Corruption, key mismatch, rollback, service restart and restore passed.'
} finally {
    Remove-Item -LiteralPath $dir.FullName -Recurse -Force
}
