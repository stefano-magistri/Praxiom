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
dotnet publish "$PSScriptRoot\..\Praxiom.LicenseGenerator\Praxiom.LicenseGenerator.csproj" -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true "/p:PRAXIOM_PROVISIONING_PUBLIC_KEY=$signer" "/p:PRAXIOM_RECOVERY_PUBLIC_KEY=$recipient" -o $destination
if ($LASTEXITCODE) { throw 'Helper publishing failed.' }

# Check the public assembly metadata in the uncompressed single-file bundle before ISCC runs.
$reader = [IO.StreamReader]::new($helper, [Text.Encoding]::Latin1, $false)
try {
    $buffer = [char[]]::new(1MB)
    $tail = ''
    $overlap = [Math]::Max($signer.Length, $recipient.Length)
    $foundSigner = $false
    $foundRecipient = $false
    while (($count = $reader.ReadBlock($buffer, 0, $buffer.Length)) -gt 0) {
        $chunk = $tail + [string]::new($buffer, 0, $count)
        $foundSigner = $foundSigner -or $chunk.Contains($signer)
        $foundRecipient = $foundRecipient -or $chunk.Contains($recipient)
        if ($foundSigner -and $foundRecipient) { break }
        $tail = $chunk.Substring([Math]::Max(0, $chunk.Length - $overlap))
    }
    if (!$foundSigner -or !$foundRecipient) { throw 'Published helper trust mismatch.' }
} finally { $reader.Dispose() }

$name = if ($QA) { 'PraxiomSetup-QA' } else { 'PraxiomSetup' }
& $Compiler "/DAppVersion=$Version" "/F$name" "$PSScriptRoot\PraxiomInstaller.iss"
if ($LASTEXITCODE) { throw 'Inno Setup failed.' }
