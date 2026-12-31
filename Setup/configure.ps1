# Called only after install.bat validates the licence, username, URL and elevation.
$ErrorActionPreference = 'Stop'
$root = 'C:\ProgramData\Praxiom'
$service = 'Praxiom.App'
$status = "$PSScriptRoot\install.status"
$helper = "$PSScriptRoot\setup-helper.exe"
$backup = "$root\_db_backup"
$work = "$backup\setup-$([Guid]::NewGuid())"
$stage = "$work\new"
$previous = "$work\previous"
$changed = [Collections.Generic.List[string]]::new()
$keep = $false
$created = $false
$reconfigured = $false
$stopped = $false
$oldBrowser = [Environment]::GetEnvironmentVariable('PLAYWRIGHT_BROWSERS_PATH','Machine')

function Write-Phase([string]$marker) {
    if ($env:PRAXIOM_WIZARD -eq '1') {
        try { [IO.File]::AppendAllText("$PSScriptRoot\install.progress", $marker + [Environment]::NewLine) }
        catch { Write-Warning 'Progress unavailable' }
    } else { Write-Output $marker }
}

function Check-Database($path) {
    & $helper check-db $path "$stage\secrets\encryption-key.json"
    if ($LASTEXITCODE -ne 0) { throw 'Database incompatible' }
}

function Stop-InstalledService {
    $processId = (Get-CimInstance Win32_Service -Filter "Name='$service'").ProcessId
    $worker = if ($processId) { Get-Process -Id $processId -ErrorAction SilentlyContinue }
    Stop-Service $service -Force
    (Get-Service $service).WaitForStatus('Stopped',[TimeSpan]::FromSeconds(60))
    if ($worker -and !$worker.WaitForExit(60000)) { throw 'Service process still active.' }
}

function Set-ServiceCommand([string]$command) {
    $instance = Get-CimInstance Win32_Service -Filter "Name='$service'"
    $result = Invoke-CimMethod -InputObject $instance -MethodName Change -Arguments @{ PathName = $command }
    if ($result.ReturnValue -ne 0) { throw "Service configuration failed ($($result.ReturnValue))" }
}

function Wait-Ready([uri]$endpoint) {
    $addresses = [Net.Dns]::GetHostAddresses($endpoint.DnsSafeHost).IPAddressToString
    $limit = [DateTime]::UtcNow.AddSeconds(60)
    do {
        $process = Get-CimInstance Win32_Service -Filter "Name='$service'"
        if (!$process.ProcessId) { break }
        $listeners = Get-NetTCPConnection -State Listen -LocalPort $endpoint.Port -OwningProcess $process.ProcessId -ErrorAction SilentlyContinue
        if ($listeners | Where-Object { $_.LocalAddress -in $addresses -or $_.LocalAddress -in '0.0.0.0','::' }) {
            # Probe the requested scheme and host without sending credentials or following redirects.
            $request = [Net.HttpWebRequest]::Create($endpoint)
            $request.Proxy = $null
            $request.AllowAutoRedirect = $false
            $request.Timeout = 3000
            $response = $null
            try { $response = $request.GetResponse() }
            catch [Net.WebException] { $response = $_.Exception.Response }
            if ($response) {
                $code = [int]$response.StatusCode
                $response.Dispose()
                $current = Get-CimInstance Win32_Service -Filter "Name='$service'"
                if ($current.State -eq 'Running' -and $current.ProcessId -eq $process.ProcessId -and
                    ($code -in 200,301,302,307,308,401,403)) { return }
            }
        }
        Start-Sleep -Milliseconds 300
    } while ([DateTime]::UtcNow -lt $limit)
    throw 'Service did not become ready at the requested URL.'
}

try {
    Write-Phase 'PRAXIOM:PREPARE'
    $step = 'Preparazione della configurazione protetta'
    if (Test-Path -LiteralPath "$root\secrets" -PathType Leaf) { throw 'Invalid secrets directory' }
    New-Item -ItemType Directory -Path "$stage\secrets",$previous -Force | Out-Null
    # DPAPI LocalMachine relies on filesystem access control. Protect rollback copies too.
    & icacls $work /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null
    if ($LASTEXITCODE) { throw 'Cannot secure staging directory' }
    Write-Phase 'PRAXIOM:EXTRACT'
    $step = 'Estrazione del pacchetto'
    & "$PSScriptRoot\7z.exe" x "$PSScriptRoot\Service.7z" "-o$stage" -y | Out-Null
    if ($LASTEXITCODE -ne 0 -or !(Test-Path "$stage\Praxiom.App.exe")) { throw 'Package extraction failed' }

    Write-Phase 'PRAXIOM:CONFIG'
    $step = 'Configurazione utente'
    $config = "$stage\appsettings.Production.json"
    $settings = Get-Content -Raw -Encoding UTF8 $config | ConvertFrom-Json
    $settings.Authentication.AllowedUsername = $env:allowedUsername
    $settings | ConvertTo-Json -Depth 32 | Set-Content -Encoding UTF8 $config
    Write-Phase 'PRAXIOM:VERIFY'
    $step = 'Verifica del database locale e della configurazione protetta'
    & $helper setup-stage $env:allowedUsername $stage
    if ($LASTEXITCODE -ne 0) { throw 'Provisioning failed' }
    Copy-Item "$PSScriptRoot\backup_script.ps1","$PSScriptRoot\restore_script.ps1" $stage

    if ($env:newDatabase -eq '1' -or $env:skipAutoDbRestore -eq '1') {
        if (!(Test-Path "$stage\license.dat" -PathType Leaf)) { throw 'Licence required' }
        if ((Test-Path "$root\secrets\encryption-key.json") -and !(Test-Path "$root\license.dat")) {
            throw 'Preserve trial data during conversion'
        }
    }
    if ($env:newDatabase -eq '1' -and !(Test-Path "$root\license.dat")) { throw 'Existing licence required' }

    if ($env:skipAutoDbRestore -eq '1') {
        Write-Phase 'PRAXIOM:BACKUP'
        $step = 'Verifica del backup selezionato'
        $source = (Resolve-Path -LiteralPath $env:PRAXIOM_RESTORE_SOURCE).Path
        if ($source -eq "$root\app.db") { throw 'Choose a separate offline backup' }
        if (Test-Path -LiteralPath "$source-journal") { throw 'Unresolved backup journal' }
        Copy-Item -LiteralPath $source -Destination "$work\restore.db"
        if (Test-Path -LiteralPath "$source-wal") {
            Copy-Item -LiteralPath "$source-wal" -Destination "$work\restore.db-wal"
        }
        Check-Database "$work\restore.db"
    }

    Write-Phase 'PRAXIOM:STOP'
    $step = 'Arresto del servizio precedente'
    $old = Get-CimInstance Win32_Service -Filter "Name='$service'"
    if ($old -and $old.State -ne 'Stopped') {
        if ($old.PathName -notmatch '\s--urls(?:\s+|=)"?(https?://[^"\s]+)') {
            throw 'Cannot identify the existing service URL for rollback.'
        }
        $oldUrl = [uri]$Matches[1]
        $stopped = $true
        Stop-InstalledService
    }

    # Never overlay stale backup sidecars on a live database, or replace a good
    # local copy with a fresh trial while an explicit restore is pending.
    $databaseResult = 'CREATED'
    Write-Phase 'PRAXIOM:VERIFY'
    $step = 'Verifica del database locale e della chiave'
    foreach ($name in 'app.db','app_unencrypted.db') {
        $source = "$root\$name"
        if (!(Test-Path $source)) { $source = "$backup\$name" }
        if (!(Test-Path $source)) { continue }
        if ($env:newDatabase -ne '1') { $databaseResult = 'PRESERVED' }
        if (Test-Path "$source-journal") { throw 'Unresolved journal' }
        Copy-Item $source "$stage\$name"
        if (Test-Path "$source-wal") { Copy-Item "$source-wal" "$stage\$name-wal" }
        if ($name -eq 'app.db') { Check-Database "$stage\$name" }
        else {
            & $helper check-db "$stage\$name" '-'
            if ($LASTEXITCODE -ne 0) { throw 'Invalid local database' }
        }
    }

    if ($env:newDatabase -eq '1') {
        # Only move validated, checkpointed staging copies. The originals stay in the rollback set.
        foreach ($name in 'app.db','app_unencrypted.db') {
            $candidate = "$stage\$name"
            if (!(Test-Path -LiteralPath $candidate)) { continue }
            if ((Test-Path "$candidate-wal") -and (Get-Item "$candidate-wal").Length) { throw 'Incomplete checkpoint' }
            $snapshot = Join-Path $backup "$([IO.Path]::GetFileNameWithoutExtension($name))_pre_new_$([guid]::NewGuid()).db"
            [IO.File]::Move($candidate, $snapshot)
            foreach ($suffix in '-wal','-shm') { [IO.File]::Delete("$candidate$suffix") }
        }
    }

    if (!(Test-Path -LiteralPath "$root\secrets")) {
        New-Item -ItemType Directory -Path "$root\secrets" | Out-Null
        & icacls "$root\secrets" /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' "${env:allowedUsername}:(OI)(CI)RX" | Out-Null
        if ($LASTEXITCODE) { throw 'Cannot secure key directory' }
    }

    # Keep the original bytes of every affected file until service startup and restore succeed.
    Write-Phase 'PRAXIOM:FILES'
    $files = @(Get-ChildItem $stage -Recurse -File -Force | ForEach-Object { $_.FullName.Substring($stage.Length+1) })
    $files += 'license.dat','app.db','app.db-wal','app.db-shm','app_unencrypted.db','app_unencrypted.db-wal','app_unencrypted.db-shm'
    foreach ($name in ($files | Sort-Object -Unique)) {
        $step = 'Installazione dei file'
        $target = "$root\$name"
        if ([IO.File]::Exists($target)) {
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName("$previous\$name")) | Out-Null
            [IO.File]::Copy($target,"$previous\$name")
        }
        $changed.Add($name)
        if ([IO.File]::Exists("$stage\$name")) {
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
            [IO.File]::Copy("$stage\$name",$target,$true)
        } else { [IO.File]::Delete($target) }
    }

    Write-Phase 'PRAXIOM:BROWSER'
    $step = 'Configurazione Playwright'
    $env:PLAYWRIGHT_BROWSERS_PATH = "$root\ms-playwright"
    [Environment]::SetEnvironmentVariable('PLAYWRIGHT_BROWSERS_PATH',$env:PLAYWRIGHT_BROWSERS_PATH,'Machine')
    & powershell -NoProfile -ExecutionPolicy Bypass -File "$root\playwright.ps1" install chromium
    if ($LASTEXITCODE -ne 0) { Write-Warning 'Chromium installation failed' }

    Write-Phase 'PRAXIOM:SERVICE'
    $step = 'Creazione del servizio'
    $command = '"{0}\Praxiom.App.exe" --urls "{1}"' -f $root,$env:appUrl
    if (!$old) {
        New-Service -Name $service -DisplayName 'Praxiom App' -StartupType Automatic -Description 'Praxiom medical management application' -BinaryPathName $command | Out-Null
        $created = $true
    } elseif ($old.PathName -cne $command) {
        Write-Phase 'PRAXIOM:SERVICE'
        $step = 'Aggiornamento del servizio'
        Set-ServiceCommand $command
        $reconfigured = $true
    }
    Write-Phase 'PRAXIOM:START'
    $step = 'Avvio del servizio'
    Start-Service $service
    Wait-Ready $env:appUrl
    if ($env:skipAutoDbRestore -eq '1') {
        Write-Phase 'PRAXIOM:RESTORE'
        $step = 'Ripristino del database'
        & "$PSScriptRoot\restore_script.ps1" -BackupPath "$work\restore.db"
        Wait-Ready $env:appUrl
        $databaseResult = 'RESTORED'
    }

    Write-Phase 'PRAXIOM:TASK'
    $step = 'Registrazione del backup pianificato'
    & schtasks /Create /TN 'Praxiom Online Backup' /TR "$root\Praxiom.App.exe --online-backup" /SC DAILY /ST 20:00 /RU $env:allowedUsername /RL HIGHEST /IT /F
    if ($LASTEXITCODE -ne 0) { throw 'Backup task registration failed' }
    if (Get-ScheduledTask -TaskName 'DottoressaIorio Daily Backup' -ErrorAction SilentlyContinue) {
        & schtasks /Delete /TN 'DottoressaIorio Daily Backup' /F
    }
    if ($env:PRAXIOM_WIZARD -eq '1') {
        $step = 'Verifica finale'
        if ((Get-Service $service).Status -ne 'Running' -or (Get-Item -LiteralPath "$root\app.db").Length -eq 0) {
            throw 'Database or service not ready'
        }
        $licenseResult = if (Test-Path -LiteralPath "$root\license.dat" -PathType Leaf) { 'LICENSED' } else { 'TRIAL' }
        Set-Content "$PSScriptRoot\install.outcome" "$licenseResult|$databaseResult" -Encoding ASCII
    }
    Set-Content $status 'SUCCESS' -Encoding ASCII
} catch {
    $message = "ERROR: $step ($($_.Exception.GetType().Name))"
    Write-Phase 'PRAXIOM:RECOVERY'
    $outcome = 'BEFORE_CHANGE'
    try {
        if ($changed.Count) {
            if (Get-Service $service -ErrorAction SilentlyContinue) { Stop-InstalledService }
            if ($reconfigured) { Set-ServiceCommand $old.PathName }
            if ($created) {
                & sc.exe delete $service
                if ($LASTEXITCODE -ne 0) { throw 'Service cleanup failed' }
            }
            foreach ($name in $changed) {
                if ([IO.File]::Exists("$previous\$name")) { [IO.File]::Copy("$previous\$name","$root\$name",$true) }
                else { [IO.File]::Delete("$root\$name") }
            }
            foreach ($name in $changed) {
                if ([IO.File]::Exists("$previous\$name")) {
                    if ((Get-FileHash -LiteralPath "$previous\$name").Hash -ne (Get-FileHash -LiteralPath "$root\$name").Hash) {
                        throw 'Rollback verification failed'
                    }
                } elseif ([IO.File]::Exists("$root\$name")) { throw 'Unexpected file after rollback' }
            }
            [Environment]::SetEnvironmentVariable('PLAYWRIGHT_BROWSERS_PATH',$oldBrowser,'Machine')
        }
        if ($stopped) { Start-Service $service; Wait-Ready $oldUrl }
        if ($changed.Count -and $stopped) { $outcome = 'RECOVERED' }
        elseif ($changed.Count) { $outcome = 'FILES_VERIFIED' }
        elseif ($stopped) { $outcome = 'SERVICE_VERIFIED' }
    } catch {
        $keep = $true
        $outcome = 'PARTIAL'
        $message += " - Recupero manuale necessario: $previous"
    }
    Set-Content $status "$message|$outcome" -Encoding ASCII
    exit 1
} finally {
    if (!$keep -and (Test-Path $work)) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
}
