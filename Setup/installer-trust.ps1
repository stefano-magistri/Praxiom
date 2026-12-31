# Public trust anchors only. Without a compiler this is a preflight check.
param([switch]$QA, [string]$Compiler, [version]$Version)
$ErrorActionPreference = 'Stop'
$official = $env:GITHUB_REF -like 'refs/tags/*' -or $env:PRAXIOM_OFFICIAL_RELEASE -eq '1'
if ($official -and ($QA -or $env:PRAXIOM_QA_BUILD -eq '1')) {
    throw 'Disposable trust is forbidden in release installers.'
}

function Get-Anchor([string]$Name) {
    if ($QA) {
        $rsa = [Security.Cryptography.RSA]::Create(3072)
        try { return [Convert]::ToBase64String($rsa.ExportSubjectPublicKeyInfo()) }
        finally { $rsa.Dispose() }
    }

    $file = Join-Path $PSScriptRoot "Trust\$Name.pub"
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing reviewed public key $Name.pub" }
    $pem = [IO.File]::ReadAllText($file).Trim()
    if ($pem -cnotmatch '\A-----BEGIN PUBLIC KEY-----\s+([a-zA-Z0-9+/=\s]+)-----END PUBLIC KEY-----\z') {
        throw "Invalid public key format for $Name"
    }
    $rsa = [Security.Cryptography.RSA]::Create()
    try {
        $rsa.ImportFromPem($pem)
        $spki = [Convert]::ToBase64String($rsa.ExportSubjectPublicKeyInfo())
        if ($rsa.KeySize -lt 3072 -or $spki -cne ($Matches[1] -replace '\s','')) {
            throw 'Unsupported key'
        }
        return $spki
    } catch { throw "Invalid RSA public key for $Name" }
    finally { $rsa.Dispose() }
}

if ($QA -and !$Compiler) { return }
$signer = Get-Anchor provisioning
$recipient = Get-Anchor recovery
if ($signer -ceq $recipient) { throw 'Provisioning and recovery roles require distinct keys.' }
if (!$Compiler) { return }
if (!$Version) { throw 'Missing installer version.' }

$destination = "$PSScriptRoot\tmp\LicenseValidator"
$helper = "$destination\Praxiom.LicenseGenerator.exe"
if (Test-Path -LiteralPath $helper) { throw 'Stale helper in publish directory.' }
dotnet publish "$PSScriptRoot\..\Praxiom.LicenseGenerator\Praxiom.LicenseGenerator.csproj" -c Release -r win-x64 --self-contained true /p:MigrationUI=true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true "/p:PRAXIOM_PROVISIONING_PUBLIC_KEY=$signer" "/p:PRAXIOM_RECOVERY_PUBLIC_KEY=$recipient" -o $destination
if ($LASTEXITCODE) { throw 'Helper publishing failed.' }

# Check all three public keys inside the actual self-contained executable.
$licenseSource = Get-Content "$PSScriptRoot\..\Praxiom.Services\Licensing\LocalLicenseService.cs" -Raw
$pin = [regex]::Matches($licenseSource, '(?s)-----BEGIN PUBLIC KEY-----(.*?)-----END PUBLIC KEY-----')
if ($pin.Count -ne 1) { throw 'Expected one licence issuer.' }
$issuer = $pin[0].Groups[1].Value -replace '\s',''
$expected = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData(
    [Text.Encoding]::ASCII.GetBytes("$issuer.$signer.$recipient")))
$actual = & $helper migration-trust
if ($LASTEXITCODE -or $actual -cne $expected) { throw 'Migration utility public trust mismatch.' }
[IO.File]::WriteAllText("$destination\migration-trust.sha256", $expected)
$simulation = (Get-Content "$PSScriptRoot\PraxiomInstaller.iss" -First 1) -eq '#define VendorSimulation'
if ($simulation -and ($official -or $QA)) { throw 'Unexpected simulation build.' }
$name = if ($QA) { 'PraxiomSetup-QA' } else { 'PraxiomSetup' }
& $Compiler "/DAppVersion=$Version" "/F$name" "$PSScriptRoot\PraxiomInstaller.iss"
if ($LASTEXITCODE) { throw 'Inno Setup failed.' }

# Retain the exact file packaged as _setup\setup-helper.exe before batch cleanup.
$mode = if ($simulation) { 'SIMULATION' } elseif ($QA) { 'QA' } else { 'PRODUCTION' }
$utility = "$PSScriptRoot\Output\PraxiomMigration-$mode.exe"
Copy-Item -LiteralPath $helper -Destination $utility -Force
if ((Get-FileHash $utility).Hash -cne (Get-FileHash $helper).Hash) { throw 'Utility copy mismatch.' }
$help = & $utility --help
if ($LASTEXITCODE -or !($help -match 'migrate-historical')) { throw 'Migration CLI unavailable.' }
Write-Host "Verified migration utility: $utility"
