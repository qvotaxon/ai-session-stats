#requires -Version 5.1
<#
.SYNOPSIS
  Appends a Markdown test report, built from TRX files, to a GitHub job summary.
.PARAMETER ResultsDirectory
  Folder that holds the .trx files written by `dotnet test --logger trx`.
.PARAMETER SummaryPath
  File to append the report to (GITHUB_STEP_SUMMARY in CI).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ResultsDirectory,
    [Parameter(Mandatory)][string]$SummaryPath
)

$ErrorActionPreference = 'Stop'
$ns = @{ t = 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010' }

$rows = @(foreach ($file in Get-ChildItem -LiteralPath $ResultsDirectory -Filter *.trx -ErrorAction SilentlyContinue) {
        $xml = [xml](Get-Content -LiteralPath $file.FullName -Raw)
        $c = $xml.TestRun.ResultSummary.Counters
        $codeBase = (Select-Xml -Xml $xml -Namespace $ns -XPath '(//t:TestMethod)[1]/@codeBase').Node.Value
        [pscustomobject]@{
            Project  = if ($codeBase) { [IO.Path]::GetFileNameWithoutExtension($codeBase) } else { $file.BaseName }
            Passed   = [int]$c.passed
            Failed   = [int]$c.failed
            Skipped  = [int]$c.notExecuted
            Total    = [int]$c.total
            Failures = @(Select-Xml -Xml $xml -Namespace $ns -XPath "//t:UnitTestResult[@outcome='Failed']" |
                    ForEach-Object { $_.Node.testName })
        }
    })

$out = [System.Collections.Generic.List[string]]::new()
$out.Add('## Backend test report')
$out.Add('')

if ($rows.Count -eq 0) {
    $out.Add(':warning: No test results were produced.')
}
else {
    $total = ($rows | Measure-Object Total -Sum).Sum
    $passed = ($rows | Measure-Object Passed -Sum).Sum
    $failed = ($rows | Measure-Object Failed -Sum).Sum
    $icon = if ($failed -gt 0) { ':x:' } else { ':white_check_mark:' }
    $out.Add("- **Test projects:** $($rows.Count)")
    $out.Add("- **Test results:** $icon $passed passed, $failed failed, $total total")
    $out.Add('')
    $out.Add('| Project | Passed | Failed | Skipped | Total |')
    $out.Add('| --- | ---: | ---: | ---: | ---: |')
    foreach ($r in ($rows | Sort-Object Project)) {
        $out.Add("| $($r.Project) | $($r.Passed) | $($r.Failed) | $($r.Skipped) | $($r.Total) |")
    }
    $failures = @($rows | ForEach-Object { $_.Failures } | Where-Object { $_ })
    if ($failures.Count -gt 0) {
        $out.Add('')
        $out.Add('### Failed tests')
        $out.Add('')
        foreach ($name in $failures) { $out.Add('- `' + $name + '`') }
    }
}

Add-Content -LiteralPath $SummaryPath -Value ($out -join "`n") -Encoding utf8
