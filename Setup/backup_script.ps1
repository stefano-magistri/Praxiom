$ErrorActionPreference = "Stop"

# Manual/emergency fallback only.
# Routine backups are online backups handled by:
#   C:\ProgramData\Praxiom\Praxiom.App.exe --online-backup
# This script performs stop-service cold copy and should not be used for routine daytime scheduling.

$isAdmin = ([Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    throw "This script must run in an elevated PowerShell session (Run as Administrator)."
}

$serviceName = "Praxiom.App"
$appRoot = "C:\ProgramData\Praxiom"
$localBackupRoot = Join-Path $appRoot "_db_backup"
$retentionCount = 360

function Get-DatabasePath {
    param(
        [Parameter(Mandatory = $true)]
        [string]$AppRoot
    )

    $encryptedPath = Join-Path $AppRoot "app.db"
    $unencryptedPath = Join-Path $AppRoot "app_unencrypted.db"
    $preferredPath = if (!(Test-Path -LiteralPath (Join-Path $AppRoot 'secrets\encryption-key.json') -PathType Leaf)) {
        $unencryptedPath
    }
    else {
        $encryptedPath
    }

    if (Test-Path -Path $preferredPath -PathType Leaf) {
        return $preferredPath
    }

    $fallbackPath = if ($preferredPath -eq $encryptedPath) { $unencryptedPath } else { $encryptedPath }
    if (Test-Path -Path $fallbackPath -PathType Leaf) {
        Write-Warning "Preferred database file '$preferredPath' was not found. Falling back to '$fallbackPath'."
        return $fallbackPath
    }

    throw "Database file not found. Checked '$preferredPath' and '$fallbackPath'."
}

function Get-OneDriveRoot {
    $candidates = @(
        $env:OneDriveConsumer,
        $env:OneDriveCommercial,
        $env:OneDrive,
        (Join-Path $env:USERPROFILE "OneDrive")
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }

    foreach ($candidate in ($candidates | Select-Object -Unique)) {
        if (Test-Path $candidate -PathType Container) {
            return $candidate
        }
    }

    return $null
}

$oneDriveRoot = Get-OneDriveRoot
$oneDriveBackupRoot = if ($null -ne $oneDriveRoot) {
    Join-Path $oneDriveRoot "Praxiom\_db_backup"
} else {
    $null
}
$sourcePath = Get-DatabasePath -AppRoot $appRoot

$timestamp = Get-Date -Format "yyyyMMddHHmmss"
$backupFileName = "app_backup_$timestamp.db"
$localBackupPath = Join-Path $localBackupRoot $backupFileName
$oneDriveBackupPath = if ($null -ne $oneDriveBackupRoot) {
    Join-Path $oneDriveBackupRoot $backupFileName
} else {
    $null
}

if (-not (Test-Path $sourcePath -PathType Leaf)) {
    throw "Database file not found: $sourcePath"
}

if (-not (Test-Path $localBackupRoot -PathType Container)) {
    New-Item -Path $localBackupRoot -ItemType Directory | Out-Null
}

$service = Get-Service -Name $serviceName
$serviceWasRunning = $service.Status -ne "Stopped"

try {
    if ($serviceWasRunning) {
        Stop-Service -Name $serviceName -Force
        $service.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Stopped, [TimeSpan]::FromSeconds(60))
    }

    # Publish only a verified standalone copy, including any committed WAL pages.
    $stage = Join-Path $localBackupRoot "$([Guid]::NewGuid()).db"
    try {
        if (Test-Path "$sourcePath-journal") { throw 'Unresolved rollback journal.' }
        Copy-Item $sourcePath $stage
        if (Test-Path "$sourcePath-wal") { Copy-Item "$sourcePath-wal" "$stage-wal" }
        $secret = if ($sourcePath -eq "$appRoot\app.db") { "$appRoot\secrets\encryption-key.json" } else { '-' }
        & "$appRoot\_setup\setup-helper.exe" check-db $stage $secret
        if ($LASTEXITCODE -ne 0) { throw 'Cold backup verification failed.' }
        [IO.File]::Move($stage,$localBackupPath)
    } finally {
        Remove-Item -LiteralPath $stage,"$stage-wal","$stage-shm" -ErrorAction SilentlyContinue
    }
    Get-ChildItem -Path $localBackupRoot -Filter "app_backup_*.db" -File |
        Sort-Object LastWriteTime -Descending |
        Select-Object -Skip $retentionCount |
        Remove-Item -Force

    if ($null -ne $oneDriveBackupRoot) {
        if (-not (Test-Path $oneDriveBackupRoot -PathType Container)) {
            New-Item -Path $oneDriveBackupRoot -ItemType Directory | Out-Null
        }

        Copy-Item -Path $localBackupPath -Destination $oneDriveBackupPath
        Get-ChildItem -Path $oneDriveBackupRoot -Filter "app_backup_*.db" -File |
            Sort-Object LastWriteTime -Descending |
            Select-Object -Skip $retentionCount |
            Remove-Item -Force
    }
    else {
        Write-Warning "OneDrive path not available. Local backup still created."
    }
}
finally {
    if ($serviceWasRunning) {
        Start-Service -Name $serviceName
        $service.WaitForStatus([System.ServiceProcess.ServiceControllerStatus]::Running, [TimeSpan]::FromSeconds(60))
    }
}

Write-Host "Backup completed: $localBackupPath"
