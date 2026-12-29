# Exercise the actual release guard and compiler boundary without running Inno Setup.
$ErrorActionPreference = 'Stop'
$wrong = [Guid]::NewGuid().ToString('N')
$encoded = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($wrong))
function Test-Rejection([string]$Case, $Value, [string]$Expected, [bool]$Compile) {
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = if ($Compile) { 'powershell.exe' } else { 'pwsh.exe' }
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.EnvironmentVariables.Remove('PRAXIOM_ENCRYPTION_KEY')
    $start.EnvironmentVariables.Remove('PRAXIOM_OFFICIAL_RELEASE')
    if ($null -ne $Value) { $start.EnvironmentVariables['PRAXIOM_ENCRYPTION_KEY'] = $Value }
    $start.EnvironmentVariables['GITHUB_REF'] = 'refs/tags/v1.2.3'
    $start.Arguments = '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File '
    if ($Compile) {
        $start.Arguments += '"' + "$PSScriptRoot\compile.ps1" + '" -Compiler MUST_NOT_RUN.exe -Version 1.2.3'
    } else {
        $start.Arguments += '"' + "$PSScriptRoot\check-release-key.ps1" + '"'
    }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $output = $process.StandardOutput.ReadToEnd() + $process.StandardError.ReadToEnd()
        $process.WaitForExit()
        if ($process.ExitCode -eq 0 -or $output -notmatch $Expected -or
            $output.Contains($wrong) -or $output.Contains($encoded)) {
            throw "Release gate failed for $Case (compiler boundary = $Compile)."
        }
    } finally { $process.Dispose() }
}

foreach ($compile in $false,$true) {
    Test-Rejection 'missing' $null 'missing or blank' $compile
    Test-Rejection 'empty' '' 'missing or blank' $compile
    Test-Rejection 'whitespace' '   ' 'missing or blank' $compile
    Test-Rejection 'incorrect' $wrong 'incompatible' $compile
}
Write-Host 'Release key rejection and diagnostic checks passed.'
