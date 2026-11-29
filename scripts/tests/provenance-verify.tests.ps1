$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

function Get-ParsedScript([string] $path) {
    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($path, [ref]$tokens, [ref]$errors)
    if ($errors.Count) { throw ($errors | Out-String) }
    return $ast
}

# Extract Test-ReleaseProvenance from the updater so the real policy is exercised without network.
$updaterAst = Get-ParsedScript (Join-Path $root 'scripts/update-release.ps1')
$functionTexts = @{}
foreach ($functionName in @('Invoke-GitHubCli', 'Test-ReleaseProvenance')) {
    $functionAst = $updaterAst.Find({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $functionName
    }, $true)
    if (-not $functionAst) { throw "$functionName not found." }
    $functionTexts[$functionName] = $functionAst.Extent.Text
    Invoke-Expression $functionAst.Extent.Text
}

$repository = 'qvotaxon/ai-session-stats'
$script:logged = @()
function Write-UpdateLog { param($message) $script:logged += $message }
function Assert([bool] $condition, [string] $message) {
    if (-not $condition) { throw $message }
}
function Assert-Throws([scriptblock] $action, [string] $expected) {
    try { & $action } catch {
        if ($_.Exception.Message -like "*$expected*") { return }
        throw
    }
    throw "Expected error containing '$expected'."
}

$testRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('SessionInsights-provenance-test-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testRoot -Force | Out-Null
$archivePath = Join-Path $testRoot 'SessionInsights-win-x64.zip'
$bundlePath = Join-Path $testRoot 'SessionInsights-win-x64.zip.sigstore.json'
Set-Content -LiteralPath $archivePath -Value 'archive' -NoNewline
Set-Content -LiteralPath $bundlePath -Value '{}' -NoNewline

# A stand-in for the gh executable, run as a child process so its exit code does not stop the test.
# It prints $env:GH_MOCK_OUTPUT to stdout and $env:GH_MOCK_STDERR to stderr, then exits with
# $env:GH_MOCK_EXIT. `gh attestation trusted-root` exits with $env:GH_MOCK_ROOT_EXIT (default 0), and `gh auth status` exits with $env:GH_MOCK_AUTH_EXIT instead, and $env:GH_MOCK_SLEEP
# makes any call stall for that many seconds. The stderr channel lets a case prove a native stderr line does not abort
# verification before the exit code is read.
if ($IsWindows -or $env:OS -eq 'Windows_NT') {
    $ghMock = Join-Path $testRoot 'gh-mock.cmd'
    Set-Content -LiteralPath $ghMock -Value @'
@echo off
if defined GH_MOCK_SLEEP ping -n %GH_MOCK_SLEEP% 127.0.0.1 >nul
if not defined GH_MOCK_ROOT_EXIT set GH_MOCK_ROOT_EXIT=0
if "%~1"=="auth" exit /b %GH_MOCK_AUTH_EXIT%
if "%~1"=="attestation" if "%~2"=="trusted-root" exit /b %GH_MOCK_ROOT_EXIT%
if defined GH_MOCK_OUTPUT echo %GH_MOCK_OUTPUT%
if defined GH_MOCK_STDERR echo %GH_MOCK_STDERR% 1>&2
exit /b %GH_MOCK_EXIT%
'@
} else {
    $ghMock = Join-Path $testRoot 'gh-mock.sh'
    Set-Content -LiteralPath $ghMock -Value @'
#!/bin/sh
[ -n "$GH_MOCK_SLEEP" ] && sleep "$GH_MOCK_SLEEP"
[ "$1" = "auth" ] && exit "${GH_MOCK_AUTH_EXIT:-0}"
[ "$1" = "attestation" ] && [ "$2" = "trusted-root" ] && exit "${GH_MOCK_ROOT_EXIT:-0}"
[ -n "$GH_MOCK_OUTPUT" ] && echo "$GH_MOCK_OUTPUT"
[ -n "$GH_MOCK_STDERR" ] && echo "$GH_MOCK_STDERR" 1>&2
exit "$GH_MOCK_EXIT"
'@
    & chmod +x $ghMock
}
$script:ghAvailable = $true
function Get-Command {
    param($Name, $CommandType, $ErrorAction)
    if ($Name -eq 'gh') {
        if (-not $script:ghAvailable) { return $null }
        return [pscustomobject]@{ Source = $ghMock }
    }
    throw "Unexpected Get-Command for $Name."
}

try {
    # 1. Success: gh verifies with the offline bundle; no warning, no throw.
    $env:GH_MOCK_EXIT = '0'
    $env:GH_MOCK_OUTPUT = 'Verification succeeded!'
    $script:ghAvailable = $true
    $script:logged = @()
    $warning = Test-ReleaseProvenance $archivePath $bundlePath
    Assert ($null -eq $warning) 'A successful verification should not return a warning.'
    Assert (($script:logged -join "`n") -like '*Build provenance verified*') 'A successful verification was not logged.'

    # 1b. The verification always pins the signer workflow and denies self-hosted runners, on both the
    #     offline (bundle) and the online path. Shadow the process runner to record its arguments.
    $realRunner = $functionTexts['Invoke-GitHubCli']
    $script:calls = @()
    function Invoke-GitHubCli($gh, [string[]] $arguments, [int] $timeoutMilliseconds) {
        $script:calls += , $arguments
        return [pscustomobject]@{ TimedOut = $false; ExitCode = 0; Output = '' }
    }
    foreach ($bundle in @($bundlePath, $null)) {
        $script:calls = @()
        $null = Test-ReleaseProvenance $archivePath $bundle
        $recorded = $script:calls[0] -join ' '
        Assert ($recorded -like '*--signer-workflow qvotaxon/ai-session-stats/.github/workflows/package-release.yml*') 'The verification does not pin the signer workflow.'
        Assert ($recorded -like '*--deny-self-hosted-runners*') 'The verification does not deny self-hosted runners.'
        Assert (($recorded -like '*--bundle*') -eq [bool]$bundle) 'The bundle argument does not match whether a bundle was given.'
    }
    Invoke-Expression $realRunner

    # 1c. A signer or identity mismatch (gh exits non-zero) is fatal on both paths, never the
    #     unavailable-verifier warning, even when gh itself is unauthenticated.
    $env:GH_MOCK_EXIT = '1'
    $env:GH_MOCK_AUTH_EXIT = '0'
    $env:GH_MOCK_OUTPUT = 'Error: verifying with issuer "sigstore.dev"; expected workflow release.yml, got package-release.yml'
    Assert-Throws { Test-ReleaseProvenance $archivePath $bundlePath } 'failed build provenance verification'
    Assert-Throws { Test-ReleaseProvenance $archivePath $null } 'failed build provenance verification'
    $env:GH_MOCK_AUTH_EXIT = '1'
    Assert-Throws { Test-ReleaseProvenance $archivePath $null } 'failed build provenance verification'

    # 2. Failure: gh returns non-zero and no auth hint; must throw (fatal), aborting the update.
    $env:GH_MOCK_EXIT = '1'
    $env:GH_MOCK_OUTPUT = 'verification failed: no matching attestation found'
    Assert-Throws { Test-ReleaseProvenance $archivePath $bundlePath } 'failed build provenance verification'

    # 3a. gh missing: fall back with a warning, never throw.
    $script:ghAvailable = $false
    $warning = Test-ReleaseProvenance $archivePath $bundlePath
    Assert ($warning -and $warning -like '*not installed*') 'A missing gh should fall back with a visible warning.'
    $script:ghAvailable = $true

    # 3b. gh present but unauthenticated, and no offline bundle: fall back with a warning.
    $env:GH_MOCK_EXIT = '1'
    $env:GH_MOCK_AUTH_EXIT = '1'
    $env:GH_MOCK_OUTPUT = 'error: gh auth login required; HTTP 401 Unauthorized'
    $warning = Test-ReleaseProvenance $archivePath $null
    Assert ($warning -and $warning -like '*not authenticated*') 'An unauthenticated gh without a bundle should fall back with a warning.'

    # 3c. An auth-looking failure is still fatal when an offline bundle was provided (no excuse to skip).
    $env:GH_MOCK_EXIT = '1'
    $env:GH_MOCK_AUTH_EXIT = '1'
    $env:GH_MOCK_OUTPUT = 'error: 401 Unauthorized'
    Assert-Throws { Test-ReleaseProvenance $archivePath $bundlePath } 'failed build provenance verification'

    # 3d. Regression: a real verification failure whose output happens to contain auth-looking words or
    #     digits (the archive path and digest are echoed) must stay fatal when gh is authenticated.
    $env:GH_MOCK_EXIT = '1'
    $env:GH_MOCK_AUTH_EXIT = '0'
    $env:GH_MOCK_OUTPUT = 'verification failed for C:\Users\author\token\a.zip sha256:9f401403aa token authority mismatch'
    Assert-Throws { Test-ReleaseProvenance $archivePath $null } 'failed build provenance verification'

    # 3f. gh auth status failing for an unrelated reason (a stale second account, a network error) must not
    #     excuse a failed verification: without gh's own login prompt in the output it stays fatal.
    $env:GH_MOCK_EXIT = '1'
    $env:GH_MOCK_AUTH_EXIT = '1'
    $env:GH_MOCK_OUTPUT = 'verification failed: no matching attestation found'
    Assert-Throws { Test-ReleaseProvenance $archivePath $null } 'failed build provenance verification'

    # 3g. gh cannot load the Sigstore trusted root (TUF hosts unreachable): no verification ran, so this is an
    #     unavailable verifier. It falls back with a warning on both the bundle and the online path, and is
    #     not reported as a failed verification.
    $env:GH_MOCK_EXIT = '1'
    $env:GH_MOCK_AUTH_EXIT = '0'
    $env:GH_MOCK_ROOT_EXIT = '1'
    $env:GH_MOCK_OUTPUT = 'error creating Sigstore verifier: no valid Sigstore verifiers could be initialized'
    foreach ($bundle in @($bundlePath, $null)) {
        $warning = Test-ReleaseProvenance $archivePath $bundle
        Assert ($warning -and $warning -like '*could not load the Sigstore trusted root*') 'An unreachable Sigstore trusted root should fall back with a warning.'
        Assert ($warning -like '*SHA-256 checksum only*') 'The trusted-root warning does not say the download was accepted on its checksum only.'
    }

    # 3h. The start-up message is not trusted by itself: with the root reachable, a verification that fails
    #     is fatal, never a warning.
    $env:GH_MOCK_ROOT_EXIT = '0'
    Assert-Throws { Test-ReleaseProvenance $archivePath $bundlePath } 'failed build provenance verification'
    Assert-Throws { Test-ReleaseProvenance $archivePath $null } 'failed build provenance verification'

    # 3i-a. Only gh's complete start-up message counts. Output that merely contains the same words, or
    #       differs in case or has extra text, stays fatal even when the root probe fails.
    $env:GH_MOCK_ROOT_EXIT = '1'
    foreach ($output in @(
            'Error: bundle could not be parsed: unknown field "no valid Sigstore verifiers could be initialized"',
            'error creating Sigstore verifier: no valid Sigstore verifiers could be initialized: extra text',
            'ERROR CREATING SIGSTORE VERIFIER: NO VALID SIGSTORE VERIFIERS COULD BE INITIALIZED')) {
        $env:GH_MOCK_OUTPUT = $output
        Assert-Throws { Test-ReleaseProvenance $archivePath $bundlePath } 'failed build provenance verification'
        Assert-Throws { Test-ReleaseProvenance $archivePath $null } 'failed build provenance verification'
    }

    # 3i. A genuine failed verification stays fatal even when the root probe also fails.
    $env:GH_MOCK_ROOT_EXIT = '1'
    $env:GH_MOCK_OUTPUT = 'Error: verifying with issuer "sigstore.dev"'
    Assert-Throws { Test-ReleaseProvenance $archivePath $bundlePath } 'failed build provenance verification'
    Assert-Throws { Test-ReleaseProvenance $archivePath $null } 'failed build provenance verification'
    Remove-Item Env:\GH_MOCK_ROOT_EXIT -ErrorAction SilentlyContinue

    # 3e. A gh that stalls is killed after the timeout and falls back with a warning; it never hangs.
    $env:GH_MOCK_EXIT = '0'
    $env:GH_MOCK_SLEEP = '4'
    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    $warning = Test-ReleaseProvenance $archivePath $bundlePath 500
    $stopwatch.Stop()
    Assert ($warning -and $warning -like '*did not respond*') 'A stalled gh should fall back with a visible warning.'
    Assert ($stopwatch.Elapsed.TotalSeconds -lt 3.5) 'A stalled gh was not stopped by the timeout.'
    Remove-Item Env:\GH_MOCK_SLEEP -ErrorAction SilentlyContinue

    # 4. Regression: gh writes diagnostics to stderr but still exits 0. The stderr line must not abort
    #    verification before the exit code is read, so this must succeed, not throw or warn.
    $env:GH_MOCK_EXIT = '0'
    $env:GH_MOCK_OUTPUT = 'Verification succeeded!'
    $env:GH_MOCK_STDERR = 'warning: using cached trust root'
    $script:logged = @()
    $warning = Test-ReleaseProvenance $archivePath $bundlePath
    Assert ($null -eq $warning) 'A stderr line on a successful verification must not produce a warning.'
    Assert (($script:logged -join "`n") -like '*Build provenance verified*') 'A stderr line aborted a successful verification.'
    Remove-Item Env:\GH_MOCK_STDERR -ErrorAction SilentlyContinue
} finally {
    Remove-Item -LiteralPath $testRoot -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_MOCK_EXIT -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_MOCK_OUTPUT -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_MOCK_STDERR -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_MOCK_AUTH_EXIT -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_MOCK_ROOT_EXIT -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_MOCK_SLEEP -ErrorAction SilentlyContinue
}

Write-Host 'Provenance verification tests passed.'

# The mocked gh child process leaves a non-zero $LASTEXITCODE; exit explicitly so a
# passing run reports success regardless of the last native command's exit code.
exit 0
