# Build in a fresh tree so neither the production checkout nor its publish caches
# can acquire simulation anchors. Only public material crosses the build boundary.
param([switch]$VerifyOnly)
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or $env:CI -or $env:GITHUB_ACTIONS -or $env:GITHUB_REF -like 'refs/tags/*' -or
    $env:PRAXIOM_OFFICIAL_RELEASE -eq '1') { throw 'Simulation builds require a local Windows operator.' }

$stage = [IO.Directory]::CreateTempSubdirectory('Praxiom-Simulation-')
Push-Location "$PSScriptRoot\.."
try {
    if ($VerifyOnly) {
        # Build qualification only. Never retain this identity or distribute the output.
        $anchors = foreach ($role in 'licence','provisioning','recovery') {
            $key = [Security.Cryptography.RSA]::Create(3072)
            try { $key.ExportSubjectPublicKeyInfoPem() } finally { $key.Dispose() }
        }
    } else {
        dotnet build Praxiom.LicenseGenerator -c Release
        if ($LASTEXITCODE) { throw 'Generator build failed.' }
        $json = dotnet run --project Praxiom.LicenseGenerator -c Release --no-build -- vendor simulation-public
        if ($LASTEXITCODE) { throw 'Configure the QA vendor identity first.' }
        $anchors = $json | ConvertFrom-Json
    }
    if ($anchors.Count -ne 3 -or ($anchors | Sort-Object -Unique).Count -ne 3) { throw 'Missing distinct public keys.' }
    foreach ($pem in $anchors) {
        $rsa = [Security.Cryptography.RSA]::Create()
        try {
            $rsa.ImportFromPem($pem)
            if ($rsa.KeySize -lt 3072 -or $rsa.ExportSubjectPublicKeyInfoPem() -cne $pem) { throw 'Invalid QA public key.' }
        } finally { $rsa.Dispose() }
    }

    $files = git -c core.quotepath=false ls-files -- Directory.Build.props Praxiom.App Praxiom.Data Praxiom.Models Praxiom.Services Praxiom.Shared Praxiom.Repositories Praxiom.LicenseGenerator Setup
    if ($LASTEXITCODE) { throw 'Run inside the Praxiom checkout.' }
    foreach ($path in $files) {
        if ($path -match '(^Setup/Trust/|appsettings\.(Azure|Development)\.json$|\.(db|key|dat|pem|recovery|dpapi)$)') { continue }
        $target = Join-Path $stage.FullName $path
        [void][IO.Directory]::CreateDirectory((Split-Path $target))
        Copy-Item -LiteralPath $path -Destination $target
    }
    $root = $stage.FullName
    # Exclude the optional demo databases entirely from this synthetic build.
    '<Project><ItemGroup><Content Remove="../Demo/*.db" /></ItemGroup></Project>' |
        Set-Content "$root\Praxiom.App\Directory.Build.targets"
    $trust = $stage.CreateSubdirectory('Setup\Trust')
    $anchors[1] | Set-Content "$trust\provisioning.pub"
    $anchors[2] | Set-Content "$trust\recovery.pub"

    # Both the setup helper and app compile the same existing licence pin.
    $source = "$root\Praxiom.Services\Licensing\LocalLicenseService.cs"
    $text = [IO.File]::ReadAllText($source)
    $pin = [regex]'(?ms)^( +)-----BEGIN PUBLIC KEY-----.*?-----END PUBLIC KEY-----'
    if ($pin.Matches($text).Count -ne 1) { throw 'Expected exactly one licence trust anchor.' }
    $indent = $pin.Match($text).Groups[1].Value
    [IO.File]::WriteAllText($source, $pin.Replace($text, $indent + $anchors[0].Replace("`n","`n$indent")))
    $iss = "$root\Setup\PraxiomInstaller.iss"
    [IO.File]::WriteAllText($iss, "#define VendorSimulation`r`n" + [IO.File]::ReadAllText($iss))
    & "$root\Setup\build-installer.bat"
    if ($LASTEXITCODE) { throw 'Simulation installer failed.' }
    $exe = Get-Item "$root\Setup\Output\PraxiomSetup.exe"
    if ($exe.VersionInfo.FileDescription -notlike '*SIMULATION*') { throw 'Simulation marking missing.' }
    foreach ($project in 'Praxiom.App','Praxiom.LicenseGenerator') {
        $framework = if ($project -eq 'Praxiom.App') { 'net10.0' } else { 'net10.0-windows' }
        $dll = "$root\$project\bin\Release\$framework\win-x64\Praxiom.Services.dll"
        $bytes = [IO.File]::ReadAllBytes($dll)
        $marker = ($anchors[0] -split '\n')[1]
        if (![Text.Encoding]::Unicode.GetString($bytes).Contains($marker) -and
            ![Text.Encoding]::Unicode.GetString($bytes,1,$bytes.Length-1).Contains($marker)) {
            throw "QA licence anchor missing from $project"
        }
    }
    $tool = Get-Item "$root\Setup\Output\PraxiomMigration-SIMULATION.exe"
    if ($VerifyOnly) { Write-Host 'Disposable simulation build verified.'; return }
    $destination = [IO.Directory]::CreateDirectory("$env:LOCALAPPDATA\Praxiom\Vendor\QA\Installers")
    $output = Join-Path $destination.FullName 'PraxiomSetup-SIMULATION.exe'
    Copy-Item -LiteralPath $exe.FullName -Destination $output -Force
    Copy-Item -LiteralPath $tool.FullName -Destination $destination.FullName -Force
    Write-Host "Windows Sandbox only — $output and $($tool.Name)"
} finally {
    Pop-Location
    $stage.Delete($true)
}
