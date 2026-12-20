#requires -Version 5.1
<#
.SYNOPSIS
  Appends a Markdown test report, built from TRX files, to a GitHub job summary.
.PARAMETER ResultsDirectory
  Folder that holds the .trx files written by `dotnet test --report-xunit-trx`.
.PARAMETER SummaryPath
  File to append the report to (GITHUB_STEP_SUMMARY in CI).
.NOTES
  Failed, Error, Timeout and Aborted results all count as failed. A TRX file that cannot be read is named in the
  report and counts as a problem; its content is never printed.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ResultsDirectory,
    [Parameter(Mandatory)][string]$SummaryPath
)

$ErrorActionPreference = 'Stop'
$ns = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }
$failedOutcomes = @('Failed', 'Error', 'Timeout', 'Aborted')

$rows = New-Object System.Collections.Generic.List[object]
$unreadable = New-Object System.Collections.Generic.List[string]

foreach ($file in @(Get-ChildItem -LiteralPath $ResultsDirectory -Filter *.trx -ErrorAction SilentlyContinue)) {
    try {
        $xml = [xml](Get-Content -LiteralPath $file.FullName -Raw)
        $c = $xml.TestRun.ResultSummary.Counters
        if (-not $c) { throw 'No counters.' }
        $codeBase = (Select-Xml -Xml $xml -Namespace $ns -XPath '(//t:TestMethod)[1]/@codeBase').Node.Value
        $failures = @(Select-Xml -Xml $xml -Namespace $ns -XPath '//t:UnitTestResult' |
                Where-Object { $failedOutcomes -contains $_.Node.outcome } |
                ForEach-Object { $_.Node.testName })
        $rows.Add([pscustomobject]@{
                Project  = if ($codeBase) { [IO.Path]::GetFileNameWithoutExtension($codeBase) } else { $file.BaseName }
                Passed   = [int]$c.passed
                Failed   = [int]$c.failed + [int]$c.error + [int]$c.timeout + [int]$c.aborted
                Skipped  = [int]$c.notExecuted
                Total    = [int]$c.total
                Failures = $failures
            })
    }
    catch {
        $unreadable.Add($file.Name)
    }
}

$out = New-Object System.Collections.Generic.List[string]
$out.Add('## Backend test report')
$out.Add('')

if ($rows.Count -eq 0 -and $unreadable.Count -eq 0) {
    $out.Add(':warning: No test results were produced.')
}
else {
    if ($rows.Count -gt 0) {
        $total = ($rows | Measure-Object Total -Sum).Sum
        $passed = ($rows | Measure-Object Passed -Sum).Sum
        $failed = ($rows | Measure-Object Failed -Sum).Sum
        $icon = if ($failed -gt 0 -or $unreadable.Count -gt 0) { ':x:' } else { ':white_check_mark:' }
        $out.Add("- **Test projects:** $($rows.Count)")
        $out.Add("- **Test results:** $icon $passed passed, $failed failed, $total total")
        $out.Add('')
        $out.Add('| Project | Passed | Failed | Skipped | Total |')
        $out.Add('| --- | ---: | ---: | ---: | ---: |')
        foreach ($r in ($rows | Sort-Object Project)) {
            $out.Add("| $($r.Project) | $($r.Passed) | $($r.Failed) | $($r.Skipped) | $($r.Total) |")
        }
        $allFailures = @($rows | ForEach-Object { $_.Failures } | Where-Object { $_ })
        if ($allFailures.Count -gt 0) {
            $out.Add('')
            $out.Add('### Failed tests')
            $out.Add('')
            foreach ($name in $allFailures) { $out.Add('- `' + $name + '`') }
        }
    }
    if ($unreadable.Count -gt 0) {
        if ($rows.Count -gt 0) { $out.Add('') }
        $out.Add(':x: Could not read these result files:')
        $out.Add('')
        foreach ($name in $unreadable) { $out.Add('- `' + $name + '`') }
    }
}

Add-Content -LiteralPath $SummaryPath -Value ($out -join "`n") -Encoding utf8
