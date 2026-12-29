param([Parameter(Mandatory)][version]$Version,
      [Parameter(Mandatory,ParameterSetName='Publish')][string]$Directory,
      [Parameter(Mandatory,ParameterSetName='Setup')][string]$Installer)

$ErrorActionPreference = 'Stop'
$expected = [version]::new($Version.Major,$Version.Minor,$Version.Build,[Math]::Max(0,$Version.Revision))
if ($Directory) {
    $files = "$Directory\Praxiom.App.exe","$Directory\Praxiom.App.dll"
    if ([Reflection.AssemblyName]::GetAssemblyName($files[1]).Version -ne $expected) {
        throw 'Unexpected application assembly version'
    }
} else { $files = @($Installer) }
foreach ($file in $files) {
    $info = (Get-Item -LiteralPath $file).VersionInfo
    if ([version]::new($info.FileMajorPart,$info.FileMinorPart,$info.FileBuildPart,$info.FilePrivatePart) -ne $expected) {
        throw "Unexpected file version for $file"
    }
}
