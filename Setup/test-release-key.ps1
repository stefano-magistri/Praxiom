# Test the actual release trust guard with public synthetic fixtures only.
$ErrorActionPreference = 'Stop'
$dir = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid()))
$ref = $env:GITHUB_REF
$qa = $env:PRAXIOM_QA_BUILD
try {
    $env:GITHUB_REF = 'refs/tags/v1.2.3'
    $env:PRAXIOM_QA_BUILD = $null
    Copy-Item "$PSScriptRoot\check-release-key.ps1" $dir
    $trust = New-Item -ItemType Directory -Path "$dir\Trust"
    function Check([bool]$valid) {
        $ok = $true
        try { & "$dir\check-release-key.ps1" } catch { $ok = $false }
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
    $b.ExportSubjectPublicKeyInfoPem() | Set-Content "$trust\recovery.pub"
    Check $true
    $env:PRAXIOM_QA_BUILD = '1'
    Check $false
    Write-Host 'Release trust rejection and acceptance passed.'
} finally {
    if ($a) { $a.Dispose() }
    if ($b) { $b.Dispose() }
    $env:GITHUB_REF = $ref
    $env:PRAXIOM_QA_BUILD = $qa
    $dir.Delete($true)
}
