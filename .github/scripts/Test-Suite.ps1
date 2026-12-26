# Run from the repository root after the Release build. Keep raw logs out of artifacts.
param(
    [Parameter(Mandatory)]
    [ValidateSet('Unit', 'PortableIntegration', 'Windows')]
    [string]$Suite
)
$ErrorActionPreference = 'Stop'
$expected = @{ Unit = 181; PortableIntegration = 106; Windows = 326 }
$filters = @{ Unit = 'Category=Unit'; PortableIntegration = 'Category=Integration&OS!=Windows' }
$solution = @('test', 'DottoressaIorio.slnx', '-c', 'Release', '--no-build')
$work = [IO.Directory]::CreateTempSubdirectory('praxiom-results-')
$output = New-Item -ItemType Directory -Force -Path "artifacts/tests/$Suite"
$watch = [Diagnostics.Stopwatch]::StartNew()
$previousDiagnostics = $env:E2E_DIAGNOSTICS
try {
    $options = @('--logger', 'trx', '--results-directory', $work.FullName)
    if ($Suite -eq 'Windows') {
        if (-not $IsWindows) { throw 'The complete regression suite needs Windows.' }
        $env:E2E_DIAGNOSTICS = Join-Path $work.FullName 'browser'
    } else {
        $options += '--filter', $filters[$Suite]
    }
    dotnet @solution @options
    $exitCode = $LASTEXITCODE
    $elapsed = [math]::Round($watch.Elapsed.TotalSeconds, 2)
    $results = foreach ($file in Get-ChildItem -LiteralPath $work.FullName -Filter *.trx) {
        [xml]$trx = Get-Content -LiteralPath $file.FullName -Raw
        $cases = @($trx.TestRun.Results.UnitTestResult | Where-Object { $_ })
        if (!$cases.Count) { continue }
        $assembly = [IO.Path]::GetFileNameWithoutExtension($trx.TestRun.TestDefinitions.UnitTest[0].storage)
        # Retain names, outcomes and timings. Host output and arbitrary exception text
        # may contain credentials or file contents. Detailed failures stay in the job log.
        foreach ($node in $trx.SelectNodes("//*[local-name()='Output' or local-name()='ResultFiles' or local-name()='RunInfos']")) {
            $null = $node.ParentNode.RemoveChild($node)
        }
        $trx.Save((Join-Path $output.FullName "$assembly.trx"))
        $cases
    }
    $results = @($results)
    $failed = @($results | Where-Object outcome -ne 'Passed')
    $summary = "$Suite — $($results.Count) tests, $($failed.Count) failed or skipped, $elapsed seconds"
    Write-Host $summary
    $timings = $results | Sort-Object { [timespan]$_.duration } -Descending |
        Select-Object testName, duration, outcome
    $timings | Export-Csv -NoTypeInformation -LiteralPath (Join-Path $output.FullName 'timings.csv')
    if ($env:GITHUB_STEP_SUMMARY) {
        Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Value "### $summary"
    }
    if ($Suite -eq 'Windows' -and (Test-Path -LiteralPath $env:E2E_DIAGNOSTICS)) {
        foreach ($case in $failed) {
            if ($case.testName -match '^DottoressaIorio\.E2E\.\w+\.(\w+)') {
                $method = $Matches[1]
                Get-ChildItem -LiteralPath $env:E2E_DIAGNOSTICS -File |
                    Where-Object Name -Match "^$method-[0-9a-f]{32}\.(png|trace\.txt)$" |
                    Copy-Item -Destination $output.FullName
            }
        }
    }
    if ($exitCode -or $failed.Count -or $results.Count -ne $expected[$Suite]) {
        throw "$summary. Expected $($expected[$Suite]) passes. dotnet exit code $exitCode."
    }
} finally {
    $env:E2E_DIAGNOSTICS = $previousDiagnostics
    # Only this invocation's freshly allocated staging directory.
    $work.Delete($true)
}

if ($Suite -eq 'Windows') {
    # Check trait membership without starting any new application or browser.
    $checks = [ordered]@{
        'Category=Integration&OS=Windows' = 1
        'Category=E2E&OS=Windows' = 38
        'Category=E2ESmoke&Category=E2E' = 5
        '(Category!=Unit&Category!=Integration&Category!=E2E)|(Category=Unit&Category=Integration)|(Category=E2E&Category=Unit)|(Category=E2E&Category=Integration)|(Category=E2ESmoke&Category!=E2E)|(Category=Unit&OS=Windows)' = 0
    }
    foreach ($check in $checks.GetEnumerator()) {
        $listed = dotnet @solution --list-tests --filter $check.Key
        $count = @($listed -match '^\s+DottoressaIorio\.').Count
        Write-Host "$($check.Key) selected $count"
        if ($LASTEXITCODE -or $count -ne $check.Value) {
            throw "Test category mismatch. Expected $($check.Value), found $count."
        }
    }
}
