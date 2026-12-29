# Test the actual release trust guard with public synthetic fixtures only.
$ErrorActionPreference = 'Stop'
$dir = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
$ref = $env:GITHUB_REF
$official = $env:PRAXIOM_OFFICIAL_RELEASE
$qa = $env:PRAXIOM_QA_BUILD
try {
    $env:GITHUB_REF = 'refs/tags/v1.2.3'
    $env:PRAXIOM_QA_BUILD = $null
    Copy-Item "$PSScriptRoot\installer-trust.ps1" $dir
    $trust = New-Item -ItemType Directory -Path "$dir\Trust"
    function Check([bool]$valid, [switch]$Disposable) {
        $ok = $true
        try { & "$dir\installer-trust.ps1" -QA:$Disposable } catch { $ok = $false }
        if ($valid -ne $ok) { throw 'Unexpected release trust decision' }
    }
    Check $false
    $a = [Security.Cryptography.RSA]::Create(3072)
    $b = [Security.Cryptography.RSA]::Create(3072)
    $a.ExportSubjectPublicKeyInfoPem() | Set-Content "$trust\provisioning.pub"
    foreach ($bad in '', '  ', 'invalid', $a.ExportSubjectPublicKeyInfoPem()) {
        $bad | Set-Content "$trust\recovery.pub"
        Check $false
    }
    $weak = [Security.Cryptography.RSA]::Create(2048)
    $weak.ExportSubjectPublicKeyInfoPem() | Set-Content "$trust\recovery.pub"
    Check $false
    $b.ExportSubjectPublicKeyInfoPem() | Set-Content "$trust\recovery.pub"
    Check $true
    Check $false -Disposable
    $env:GITHUB_REF = 'refs/heads/main'
    $env:PRAXIOM_OFFICIAL_RELEASE = '1'
    Check $false -Disposable
    $env:PRAXIOM_OFFICIAL_RELEASE = $null
    Check $true -Disposable
    $env:GITHUB_REF = 'refs/tags/v1.2.3'
    $env:PRAXIOM_QA_BUILD = '1'
    Check $false
    $publish = New-Item -ItemType Directory -Path "$dir\publish"
    New-Item -ItemType File -Path "$publish\Praxiom.App.exe" | Out-Null
    '{}' | Set-Content "$publish\appsettings.json"
    & "$PSScriptRoot\check-publish.ps1" -Directory $publish
    foreach ($name in 'appsettings.Development.json','license.dat','encryption-key.json','private.pem','customer.db','appsettings.Production.json') {
        $file = Join-Path $publish $name
        '{"EncryptionKey":"synthetic-canary"}' | Set-Content $file
        $rejected = $false
        try { & "$PSScriptRoot\check-publish.ps1" -Directory $publish }
        catch { $rejected = $true }
        if (!$rejected) { throw "Publish guard accepted $name" }
        [IO.File]::Delete($file)
    }
    Write-Host 'Release trust rejection and acceptance passed.'
} finally {
    if ($weak) { $weak.Dispose() }
    $env:PRAXIOM_OFFICIAL_RELEASE = $official
    if ($a) { $a.Dispose() }
    if ($b) { $b.Dispose() }
    $env:GITHUB_REF = $ref
    $env:PRAXIOM_QA_BUILD = $qa
    $dir.Delete($true)
}
