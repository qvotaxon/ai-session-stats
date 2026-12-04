<#
.SYNOPSIS
  Tests scripts/write-test-summary.ps1, which renders TRX results as a Markdown job summary.
.DESCRIPTION
  Plain script with a local Assert, like the other PowerShell tests here. It writes small made-up TRX files to a
  temporary folder, runs the script against them and checks the Markdown it appends.
#>
$ErrorActionPreference = 'Stop'

$scriptPath = Join-Path (Split-Path -Parent $PSScriptRoot) 'write-test-summary.ps1'
$script:failures = New-Object System.Collections.Generic.List[string]

function Assert-That([bool] $Condition, [string] $Message) {
    if (-not $Condition) {
        $script:failures.Add($Message)
        Write-Host "FAIL: $Message"
    }
}

function New-Trx([string] $Directory, [string] $Name, [string] $Assembly, [object[]] $Results) {
    $passed = @($Results | Where-Object { $_.Outcome -eq 'Passed' }).Count
    $failed = @($Results | Where-Object { $_.Outcome -eq 'Failed' }).Count
    $error_ = @($Results | Where-Object { $_.Outcome -eq 'Error' }).Count
    $lines = foreach ($r in $Results) {
        "    <UnitTestResult testName=""$($r.Name)"" outcome=""$($r.Outcome)"" />"
    }
    $xml = @"
<?xml version="1.0" encoding="utf-8"?>
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <Results>
$($lines -join "`n")
  </Results>
  <TestDefinitions>
    <UnitTest name="x"><TestMethod codeBase="C:\build\$Assembly.dll" /></UnitTest>
  </TestDefinitions>
  <ResultSummary outcome="Completed">
    <Counters total="$($Results.Count)" executed="$($Results.Count)" passed="$passed" failed="$failed" error="$error_" timeout="0" aborted="0" notExecuted="0" />
  </ResultSummary>
</TestRun>
"@
    Set-Content -LiteralPath (Join-Path $Directory $Name) -Value $xml -Encoding utf8
}

function Invoke-Summary([string] $ResultsDirectory) {
    $summary = Join-Path ([IO.Path]::GetTempPath()) ("summary-" + [guid]::NewGuid().ToString('N') + '.md')
    try {
        & powershell -NoProfile -File $scriptPath -ResultsDirectory $ResultsDirectory -SummaryPath $summary | Out-Null
        $exit = $LASTEXITCODE
        $text = if (Test-Path -LiteralPath $summary) { Get-Content -LiteralPath $summary -Raw } else { '' }
        return [pscustomobject]@{ Exit = $exit; Text = $text }
    }
    finally {
        Remove-Item -LiteralPath $summary -Force -ErrorAction SilentlyContinue
    }
}

$root = Join-Path ([IO.Path]::GetTempPath()) ("write-test-summary-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $root | Out-Null

try {
    # All passed
    $dir = Join-Path $root 'passed'
    New-Item -ItemType Directory -Path $dir | Out-Null
    New-Trx $dir 'a.trx' 'Sample.Application.Tests' @(
        @{ Name = 'A.One'; Outcome = 'Passed' }, @{ Name = 'A.Two'; Outcome = 'Passed' })
    New-Trx $dir 'b.trx' 'Sample.Web.Tests' @(@{ Name = 'B.One'; Outcome = 'Passed' })
    $r = Invoke-Summary $dir
    Assert-That ($r.Exit -eq 0) 'All passed: the script exits 0.'
    Assert-That ($r.Text -match '## Backend test report') 'All passed: has the heading.'
    Assert-That ($r.Text -match '3 passed, 0 failed, 3 total') 'All passed: totals are summed over projects.'
    Assert-That ($r.Text -match ':white_check_mark:') 'All passed: shows the green check.'
    Assert-That ($r.Text -match '\| Sample\.Application\.Tests \| 2 \| 0 \| 0 \| 2 \|') 'All passed: has a row per project.'
    Assert-That ($r.Text -notmatch 'Failed tests') 'All passed: has no failed tests section.'

    # One failed and one errored
    $dir = Join-Path $root 'failed'
    New-Item -ItemType Directory -Path $dir | Out-Null
    New-Trx $dir 'a.trx' 'Sample.Application.Tests' @(
        @{ Name = 'A.Good'; Outcome = 'Passed' },
        @{ Name = 'A.Broken'; Outcome = 'Failed' },
        @{ Name = 'A.Crashed'; Outcome = 'Error' })
    $r = Invoke-Summary $dir
    Assert-That ($r.Exit -eq 0) 'Failed: the script still exits 0, the test step owns the verdict.'
    Assert-That ($r.Text -match '1 passed, 2 failed, 3 total') 'Failed: Failed and Error both count as failed.'
    Assert-That ($r.Text -match ':x:') 'Failed: shows the red cross.'
    Assert-That ($r.Text -match '### Failed tests') 'Failed: has the failed tests section.'
    Assert-That ($r.Text -match '`A\.Broken`') 'Failed: lists the Failed test.'
    Assert-That ($r.Text -match '`A\.Crashed`') 'Failed: lists the Error test.'
    Assert-That ($r.Text -notmatch '`A\.Good`') 'Failed: does not list a passed test.'

    # Empty folder
    $dir = Join-Path $root 'empty'
    New-Item -ItemType Directory -Path $dir | Out-Null
    $r = Invoke-Summary $dir
    Assert-That ($r.Exit -eq 0) 'Empty folder: the script exits 0.'
    Assert-That ($r.Text -match 'No test results were produced') 'Empty folder: says no results were produced.'

    # Missing folder
    $r = Invoke-Summary (Join-Path $root 'does-not-exist')
    Assert-That ($r.Exit -eq 0) 'Missing folder: the script exits 0.'
    Assert-That ($r.Text -match 'No test results were produced') 'Missing folder: says no results were produced.'

    # Unreadable file next to a good one
    $dir = Join-Path $root 'unreadable'
    New-Item -ItemType Directory -Path $dir | Out-Null
    New-Trx $dir 'good.trx' 'Sample.Web.Tests' @(@{ Name = 'B.One'; Outcome = 'Passed' })
    Set-Content -LiteralPath (Join-Path $dir 'bad.trx') -Value 'this is not xml' -Encoding utf8
    $r = Invoke-Summary $dir
    Assert-That ($r.Exit -eq 0) 'Unreadable file: the script exits 0.'
    Assert-That ($r.Text -match 'Could not read these result files') 'Unreadable file: names the problem.'
    Assert-That ($r.Text -match '`bad\.trx`') 'Unreadable file: names the file.'
    Assert-That ($r.Text -notmatch ':white_check_mark:') 'Unreadable file: does not show the green check.'
    Assert-That ($r.Text -match '1 passed, 0 failed, 1 total') 'Unreadable file: still reports the readable file.'
    Assert-That ($r.Text -notmatch 'this is not xml') 'Unreadable file: never prints the file content.'
}
finally {
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}

if ($script:failures.Count -gt 0) {
    Write-Host "Test summary tests failed: $($script:failures.Count) assertion(s)."
    exit 1
}

Write-Host 'Test summary tests passed.'
