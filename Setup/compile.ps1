param([Parameter(Mandatory)][string]$Compiler, [Parameter(Mandatory)][version]$Version)
$ErrorActionPreference = 'Stop'
$official = $env:GITHUB_REF -like 'refs/tags/*' -or $env:PRAXIOM_OFFICIAL_RELEASE -eq '1'
if ($official) { & "$PSScriptRoot\check-release-key.ps1" }
try {
    $key = $env:PRAXIOM_ENCRYPTION_KEY
    if (!$official -and [string]::IsNullOrWhiteSpace($key)) {
        $key = (Get-Content -Raw -Encoding UTF8 "$PSScriptRoot\..\Praxiom.App\appsettings.Development.json" | ConvertFrom-Json).EncryptionKey
    }
    if ([string]::IsNullOrWhiteSpace($key)) { throw 'Missing key' }
    # Encoding only prevents quoting/encoding problems. The offline installer remains sensitive.
    $env:PRAXIOM_SETUP_KEY = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($key))
    $env:PRAXIOM_ENCRYPTION_KEY = $null
    # Compiler diagnostics may contain expanded preprocessor expressions.
    & $Compiler "/DAppVersion=$Version" "$PSScriptRoot\PraxiomInstaller.iss" *> $null
    exit $LASTEXITCODE
} catch {
    throw 'Cannot read installer configuration or run Inno Setup.'
}
