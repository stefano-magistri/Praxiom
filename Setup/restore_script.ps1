param(
    [Parameter(Mandatory = $true)]
    [string]$BackupPath,
    [string]$ServiceName = "Praxiom.App",
    [string]$AppRoot = "C:\ProgramData\Praxiom"
)

$ErrorActionPreference = "Stop"

$isAdmin = ([Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    throw "This script must run in an elevated PowerShell session (Run as Administrator)."
}

# Explicit restores can also be launched manually. Validate before touching data or the service.
$licensePath = Join-Path $AppRoot "license.dat"
$validator = Join-Path $AppRoot "_setup\setup-helper.exe"
if ($PSScriptRoot -ne $AppRoot) { $validator = Join-Path $PSScriptRoot 'setup-helper.exe' }
if (-not (Test-Path -LiteralPath $licensePath -PathType Leaf) -or
    -not (Test-Path -LiteralPath $validator -PathType Leaf)) {
    throw "Database restore requires an installed licence and the Praxiom setup helper."
}
$allowedUsername = [Security.Principal.WindowsIdentity]::GetCurrent().Name
& $validator validate --license-file $licensePath --allowed-username $allowedUsername | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw "Database restore requires a valid Praxiom licence for this machine and Windows user."
}

$expandedBackupPath = [Environment]::ExpandEnvironmentVariables($BackupPath)
if (-not (Test-Path -LiteralPath $expandedBackupPath -PathType Leaf)) {
    throw "Backup file not found: $BackupPath"
}
$resolvedBackupPath = (Resolve-Path -LiteralPath $expandedBackupPath).Path

$backupRoot = Join-Path $AppRoot "_db_backup"
if (-not (Test-Path -Path $backupRoot -PathType Container)) {
    New-Item -Path $backupRoot -ItemType Directory | Out-Null
}

$secret = Join-Path $AppRoot 'secrets\encryption-key.json'
$database = Join-Path $AppRoot 'app.db'
if (!(Test-Path -LiteralPath $secret -PathType Leaf)) {
    if (Test-Path -LiteralPath $database) { throw 'Missing installed encryption secret.' }
    $secret = '-'
    $database = Join-Path $AppRoot 'app_unencrypted.db'
}
if ($resolvedBackupPath -eq $database) { throw 'Choose a separate offline backup.' }

function Copy-CheckedDatabase($Source, $Target) {
    [IO.File]::Copy($Source, $Target)
    # Only a cold backup can be copied as files. SHM is a disposable index rebuilt by SQLite.
    if (Test-Path -LiteralPath "$Source-wal") { [IO.File]::Copy("$Source-wal", "$Target-wal") }
    if (Test-Path -LiteralPath "$Source-journal") { throw 'Unresolved rollback journal.' }
    & $validator check-db $Target $secret
    if ($LASTEXITCODE -ne 0 -or ((Test-Path -LiteralPath "$Target-wal" -PathType Leaf) -and
        (Get-Item -LiteralPath "$Target-wal").Length -gt 0)) {
        throw "Database integrity or compatibility check failed ($LASTEXITCODE)."
    }
}

function Stop-DatabaseService {
    $processId = (Get-CimInstance Win32_Service -Filter "Name='$ServiceName'").ProcessId
    $worker = if ($processId) { Get-Process -Id $processId -ErrorAction SilentlyContinue }
    $service.Refresh()
    if ($service.Status -ne 'Stopped') { Stop-Service -Name $ServiceName -Force }
    $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
    if ($worker -and !$worker.WaitForExit(60000)) { throw 'Service process still active.' }
}

function Start-DatabaseService {
    Start-Service -Name $ServiceName
    $service.WaitForStatus('Running', [TimeSpan]::FromSeconds(60))
    # SCM Running precedes Kestrel readiness and can be followed by a startup crash.
    $limit = [DateTime]::UtcNow.AddSeconds(60)
    do {
        $process = Get-CimInstance Win32_Service -Filter "Name='$ServiceName'"
        if (!$process.ProcessId) { break }
        if (Get-NetTCPConnection -State Listen -OwningProcess $process.ProcessId -ErrorAction SilentlyContinue) { return }
        Start-Sleep -Milliseconds 300
    } while ([DateTime]::UtcNow -lt $limit)
    throw 'Service failed to open its listener.'
}

function Clear-Sidecars {
    foreach ($suffix in '-wal','-shm','-journal') { [IO.File]::Delete("$database$suffix") }
}

$id = [Guid]::NewGuid().ToString('N')
$candidate = Join-Path $AppRoot "$id.db"
$snapshot = Join-Path $backupRoot "$([IO.Path]::GetFileNameWithoutExtension($database))_pre_restore_$(Get-Date -Format yyyyMMddHHmmss)_$id.db"
$lock = [IO.File]::Open("$AppRoot\restore.lock",'OpenOrCreate','ReadWrite','None')
try {
    Copy-CheckedDatabase $resolvedBackupPath $candidate
    $service = Get-Service -Name $ServiceName
    $running = $service.Status -ne 'Stopped'
    $replacing = $false
    try {
        Stop-DatabaseService
        $original = Test-Path -LiteralPath $database -PathType Leaf
        if ($original) {
            # SCM can report Stopped before SQLCipher releases its final handle.
            [IO.File]::Open($database,'Open','ReadWrite','None').Dispose()
            Copy-CheckedDatabase $database $snapshot
            Write-Host "Validated pre-restore snapshot: $snapshot"
        }
        if ($original -and (Test-Path -LiteralPath "$database-wal")) { $replacing = $true }
        Clear-Sidecars
        if ($original) { [IO.File]::Replace($candidate,$database,"$candidate.old") }
        else { [IO.File]::Move($candidate,$database) }
        $replacing = $true
        if ($running) { Start-DatabaseService }
    } catch {
        $failure = $_
        try {
            if ($replacing) {
                Stop-DatabaseService
                Clear-Sidecars
                if ($original) {
                    Copy-CheckedDatabase $snapshot "$candidate.rollback"
                    [IO.File]::Replace("$candidate.rollback",$database,"$candidate.failed")
                } else { [IO.File]::Delete($database) }
            }
            if ($running) { Start-DatabaseService }
        } catch {
            throw "Restore failed ($failure). Recovery needs attention: $_. Check snapshot $snapshot"
        }
        throw "Restore failed. Previous state recovered. $failure"
    }
    Write-Host "Restore completed: $database"
} finally {
    $lock.Dispose()
    foreach ($suffix in '','-wal','-shm','.old','.failed','.rollback','.rollback-wal','.rollback-shm') {
        Remove-Item -LiteralPath "$candidate$suffix" -Force -ErrorAction SilentlyContinue
    }
}
