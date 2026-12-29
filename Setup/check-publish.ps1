# Inspect the actual staging tree before archiving. Never print file contents.
param([Parameter(Mandatory)][string]$Directory)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Directory).Path
if (!(Test-Path -LiteralPath "$root\Praxiom.App.exe" -PathType Leaf)) { throw 'Missing application.' }

foreach ($item in Get-ChildItem -LiteralPath $root -Recurse -Force) {
    $name = [IO.Path]::GetRelativePath($root, $item.FullName).Replace('\','/')
    if ($name -in 'Demo/app_old.db','Demo/app_unencrypted.db') { continue }
    if ($item.Name -match '^(secrets|_db_backup|license\.dat|encryption-key\.json|activation-request\.json)$|\.(pem|key|pfx|p12|recovery|db|sqlite3?)(-wal|-shm|-journal)?$') {
        throw 'Unexpected local data, key material or customer file in application publish output.'
    }
    if ($item.Name -like 'appsettings*.json') {
        if ($name -notin 'appsettings.json','appsettings.Production.json','appsettings.Azure.json') {
            throw 'Unexpected local configuration in application publish output.'
        }
        try { $config = [IO.File]::ReadAllText($item.FullName) | ConvertFrom-Json -AsHashtable }
        catch { throw 'Invalid application configuration in publish output.' }
        if ($config.EncryptionKey) { throw 'Database key found in published configuration.' }
    }
}
Write-Host 'Application publish layout and encryption settings verified.'
