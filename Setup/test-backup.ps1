$ErrorActionPreference = 'Stop'

# Load only the publishing function. Never run service control or OneDrive discovery.
$errors = $null
$script = [Management.Automation.Language.Parser]::ParseFile(
    (Join-Path $PSScriptRoot 'backup_script.ps1'), [ref]$null, [ref]$errors)
if ($errors) { throw $errors[0] }
$publish = $script.Find({
    param($node)
    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Publish-Backup'
}, $false).Body.GetScriptBlock()

$root = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString())))
try {
    $name = 'app_backup_20261230152222.db'
    $original = Join-Path $root.FullName $name
    [IO.File]::WriteAllText($original, 'online')
    $stage = Join-Path $root.FullName 'stage.db'
    foreach ($index in 1..2) {
        [IO.File]::WriteAllText($stage, "cold-$index")
        $path = & $publish $stage $root.FullName $name
        if ($path -ne (Join-Path $root.FullName "app_backup_20261230152222_$index.db")) {
            throw 'Unexpected cold backup path.'
        }
    }
    if ([IO.File]::ReadAllText($original) -ne 'online' -or
        [IO.File]::ReadAllText((Join-Path $root.FullName 'app_backup_20261230152222_1.db')) -ne 'cold-1' -or
        [IO.File]::ReadAllText($path) -ne 'cold-2' -or [IO.File]::Exists($stage)) {
        throw 'A same-second backup was lost or overwritten.'
    }
    Write-Host 'Cold backup collision checks passed.'
} finally {
    $root.Delete($true)
}
