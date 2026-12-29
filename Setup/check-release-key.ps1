# Run under PowerShell 7. Only validated public SPKI bytes enter the published helper.
param([switch]$Publish)
$ErrorActionPreference = 'Stop'
$official = $env:GITHUB_REF -like 'refs/tags/*' -or $env:PRAXIOM_OFFICIAL_RELEASE -eq '1'
$qa = $env:PRAXIOM_QA_BUILD -eq '1'
if ($official -and $qa) { throw 'Disposable trust is forbidden in release installers.' }

function Get-Anchor([string]$Name) {
    $rsa = [Security.Cryptography.RSA]::Create(3072)
    try {
        if (!$qa) {
            $file = Join-Path $PSScriptRoot "Trust\$Name.pub"
            if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing reviewed public key $Name.pub" }
            $pem = [IO.File]::ReadAllText($file).Trim()
            if ($pem -cnotmatch '\A-----BEGIN PUBLIC KEY-----\s+[a-zA-Z0-9+/=\s]+-----END PUBLIC KEY-----\z') {
                throw "Invalid public key format for $Name"
            }
            try { $rsa.ImportFromPem($pem) } catch { throw "Invalid public key for $Name" }
            if ($rsa.KeySize -lt 3072) { throw "Insufficient RSA size for $Name" }
        }
        [Convert]::ToBase64String($rsa.ExportSubjectPublicKeyInfo())
    } finally { $rsa.Dispose() }
}

$signer = Get-Anchor provisioning
$recipient = Get-Anchor recovery
if ($signer -ceq $recipient) { throw 'Provisioning and recovery roles require distinct keys.' }
if ($Publish) {
    $env:PRAXIOM_PROVISIONING_PUBLIC_KEY = $signer
    $env:PRAXIOM_RECOVERY_PUBLIC_KEY = $recipient
    dotnet publish "$PSScriptRoot\..\Praxiom.LicenseGenerator\Praxiom.LicenseGenerator.csproj" -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true -o "$PSScriptRoot\tmp\LicenseValidator"
    if ($LASTEXITCODE) { throw 'Helper publishing failed.' }
}
