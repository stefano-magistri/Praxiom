param([Parameter(Mandatory)][string]$Compiler, [Parameter(Mandatory)][version]$Version)
$ErrorActionPreference = 'Stop'
& $Compiler "/DAppVersion=$Version" "$PSScriptRoot\PraxiomInstaller.iss"
exit $LASTEXITCODE
