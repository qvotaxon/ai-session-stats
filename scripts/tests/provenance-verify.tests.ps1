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
foreach ($functionName in @('Invoke-GitHubCli', 'Find-GitHubCli', 'Update-VerifierTools', 'Test-ReleaseProvenance')) {
    $functionAst = $updaterAst.Find({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $functionName
    }, $true)
    if (-not $functionAst) { throw "$functionName not found." }
    $functionTexts[$functionName] = $functionAst.Extent.Text
    Invoke-Expression $functionAst.Extent.Text
}
$installTaskAst = Get-ParsedScript (Join-Path $root 'scripts/install-task.ps1')
$installFunction = $installTaskAst.Find({
    param($node)
    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Install-VerifierToolsIfMissing'
}, $true)
if (-not $installFunction) { throw 'Install-VerifierToolsIfMissing not found.' }
Invoke-Expression $installFunction.Extent.Text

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
$toolsRoot = Join-Path $testRoot 'tools'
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

    # 5. The bundled verifier. Shadow the process runner to record which gh runs and with which arguments.
    $realRunner = $functionTexts['Invoke-GitHubCli']
    $script:calls = @()
    $script:exitCodes = @()
    $script:outputs = @()
    $script:timeouts = @()
    function Invoke-GitHubCli($gh, [string[]] $arguments, [int] $timeoutMilliseconds) {
        $entry = @($gh.Source) + $arguments
        $script:calls += , $entry
        $code = if ($script:exitCodes.Count) { $script:exitCodes[0] } else { 0 }
        if ($script:exitCodes.Count) { $script:exitCodes = @($script:exitCodes | Select-Object -Skip 1) }
        $output = if ($script:outputs.Count) { $script:outputs[0] } else { 'Error: verifying with issuer "sigstore.dev"' }
        if ($script:outputs.Count) { $script:outputs = @($script:outputs | Select-Object -Skip 1) }
        $timedOut = $false
        if ($script:timeouts.Count) { $timedOut = $script:timeouts[0]; $script:timeouts = @($script:timeouts | Select-Object -Skip 1) }
        return [pscustomobject]@{ TimedOut = $timedOut; ExitCode = $code; Output = $output }
    }
    New-Item -ItemType Directory -Path $toolsRoot -Force | Out-Null
    $bundledGh = Join-Path $toolsRoot 'gh.exe'
    $pinnedRoot = Join-Path $toolsRoot 'trusted_root.jsonl'
    Set-Content -LiteralPath $bundledGh -Value 'gh' -NoNewline

    # 5a. The bundled gh is preferred over any gh on PATH, by absolute path.
    $script:ghAvailable = $true
    $found = Find-GitHubCli
    Assert ($found.Bundled -and $found.Source -eq $bundledGh) 'The bundled gh is not preferred over the gh on PATH.'
    Assert ($null -eq $found.TrustedRoot) 'A missing pinned trusted root should not be reported.'

    # 5b. Without a bundled gh the gh on PATH is used, with no pinned root.
    Remove-Item -LiteralPath $bundledGh
    $found = Find-GitHubCli
    Assert ((-not $found.Bundled) -and $found.Source -eq $ghMock) 'Without a bundled gh the gh on PATH should be used.'
    Set-Content -LiteralPath $bundledGh -Value 'gh' -NoNewline

    # 5c. With a pinned root the bundled gh is run with --custom-trusted-root, so no network is needed.
    Set-Content -LiteralPath $pinnedRoot -Value '{}' -NoNewline
    $script:calls = @()
    $script:exitCodes = @(0)
    $warning = Test-ReleaseProvenance $archivePath $bundlePath
    Assert ($null -eq $warning) 'A verification with the bundled gh and pinned root should succeed.'
    Assert ($script:calls.Count -eq 1) 'A successful pinned-root verification should run gh once.'
    Assert ($script:calls[0][0] -eq $bundledGh) 'The bundled gh was not run by its absolute path.'
    Assert (($script:calls[0] -join ' ') -like "*--custom-trusted-root $pinnedRoot*") 'The pinned trusted root was not passed to gh.'

    # 5d. A pinned root that rejects the bundle (it can go stale) is retried once with the live root; success there verifies.
    $script:calls = @()
    $script:exitCodes = @(1, 0)
    $warning = Test-ReleaseProvenance $archivePath $bundlePath
    Assert ($null -eq $warning) 'A stale pinned root should fall back to the live root and verify.'
    Assert ($script:calls.Count -eq 2) 'A rejected pinned root should be retried once.'
    Assert (($script:calls[0] -join ' ') -like '*--custom-trusted-root*') 'The first attempt should use the pinned root.'
    Assert (($script:calls[1] -join ' ') -notlike '*--custom-trusted-root*') 'The retry should use the live root.'

    # 5e. A verification that fails with both roots is fatal (a tampered download fails both).
    $script:calls = @()
    $script:exitCodes = @(1, 1)
    Assert-Throws { Test-ReleaseProvenance $archivePath $bundlePath } 'failed build provenance verification'
    Assert ($script:calls.Count -eq 2) 'A failure with both roots should not be retried again.'

    # 5e-2. The pinned verification ran and failed; if the live-root retry then cannot start (TUF unreachable), the
    #       genuine failure stands and is fatal. It must not become the unavailable-verifier warning.
    $script:calls = @()
    $script:exitCodes = @(1, 1, 1)   # pinned verify, live retry, then the trusted-root probe, which also fails
    $script:outputs = @('Error: verifying with issuer "sigstore.dev"', 'error creating Sigstore verifier: no valid Sigstore verifiers could be initialized')
    Assert-Throws { Test-ReleaseProvenance $archivePath $bundlePath } 'failed build provenance verification'
    $script:outputs = @()

    # 5e-4. The pinned verification failed and the live-root retry timed out: the pinned failure stands (fatal), it must
    #       not become the unavailable-verifier warning.
    $script:calls = @()
    $script:exitCodes = @(1, 1)
    $script:timeouts = @($false, $true)
    Assert-Throws { Test-ReleaseProvenance $archivePath $bundlePath } 'failed build provenance verification'
    $script:timeouts = @()

    # 5e-3. Without a bundle (online verification) the pinned root is not used.
    $script:calls = @()
    $script:exitCodes = @(0)
    $null = Test-ReleaseProvenance $archivePath $null
    Assert (($script:calls[0] -join ' ') -notlike '*--custom-trusted-root*') 'The pinned root must only be used with a published bundle.'

    # 5f. Without a pinned root file, only the live root is used and there is no retry.
    Remove-Item -LiteralPath $pinnedRoot
    $script:calls = @()
    $script:exitCodes = @(1)
    Assert-Throws { Test-ReleaseProvenance $archivePath $bundlePath } 'failed build provenance verification'
    Assert ($script:calls.Count -eq 1 -and ($script:calls[0] -join ' ') -notlike '*--custom-trusted-root*') 'Without a pinned root gh should run once against the live root.'
    Invoke-Expression $realRunner
    Remove-Item -LiteralPath $toolsRoot -Recurse -Force

    # 6. Update-VerifierTools replaces the installed tools from a verified archive, and leaves them alone when the
    #    archive has none or the copy fails.
    $archiveRoot = Join-Path $testRoot 'archive'
    New-Item -ItemType Directory -Path (Join-Path $archiveRoot 'tools') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $archiveRoot 'tools\gh.exe') -Value 'new-gh' -NoNewline
    Set-Content -LiteralPath (Join-Path $archiveRoot 'tools\trusted_root.jsonl') -Value 'new-root' -NoNewline
    New-Item -ItemType Directory -Path $toolsRoot -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Value 'old-gh' -NoNewline
    # 6a. An archive that was not verified never replaces an installed verifier.
    Update-VerifierTools $archiveRoot $false
    Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Raw) -eq 'old-gh') 'An unverified archive replaced the installed verifier tools.'
    Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Raw) -ne 'new-gh') 'An unverified archive planted its verifier.'
    # 6b. A verified archive does.
    Update-VerifierTools $archiveRoot $true
    Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Raw) -eq 'new-gh') 'The verifier tools were not replaced from the archive.'
    Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'trusted_root.jsonl') -Raw) -eq 'new-root') 'The trusted root was not replaced from the archive.'
    Assert (-not (Test-Path "$toolsRoot.new") -and -not (Test-Path "$toolsRoot.old")) 'Update-VerifierTools left staging folders behind.'
    # 6c. A leftover staging folder must not turn the copy into a nested folder that loses gh.exe.
    New-Item -ItemType Directory -Path "$toolsRoot.new\stale" -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $archiveRoot 'tools\gh.exe') -Value 'newer-gh' -NoNewline
    Update-VerifierTools $archiveRoot $true
    Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Raw) -eq 'newer-gh') 'A leftover staging folder broke the verifier tools refresh.'
    Remove-Item -LiteralPath (Join-Path $archiveRoot 'tools') -Recurse -Force
    Update-VerifierTools $archiveRoot $true
    Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Raw) -eq 'newer-gh') 'An archive without tools must leave the installed tools alone.'
    Remove-Item -LiteralPath $toolsRoot -Recurse -Force

    # 6c-2. A staging folder that cannot be cleared (a file held open) must not nest the copy and lose gh.exe: the
    #       refresh is abandoned and the installed tools stay as they were. File locks are a Windows behaviour.
    if ($env:OS -eq 'Windows_NT') {
        New-Item -ItemType Directory -Path (Join-Path $archiveRoot 'tools') -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $archiveRoot 'tools\gh.exe') -Value 'locked-gh' -NoNewline
        New-Item -ItemType Directory -Path $toolsRoot -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Value 'kept-gh' -NoNewline
        New-Item -ItemType Directory -Path "$toolsRoot.new" -Force | Out-Null
        $held = [System.IO.File]::Open((Join-Path "$toolsRoot.new" 'held.bin'), 'Create', 'ReadWrite', 'None')
        try {
            Update-VerifierTools $archiveRoot $true
        } finally {
            $held.Dispose()
        }
        Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Raw) -eq 'kept-gh') 'An uncleared staging folder broke the installed verifier tools.'
        Remove-Item -LiteralPath "$toolsRoot.new" -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath $toolsRoot -Recurse -Force
        Remove-Item -LiteralPath (Join-Path $archiveRoot 'tools') -Recurse -Force
    }

    # 6d. An install that predates the tools installs them from an archive that could not be verified.
    New-Item -ItemType Directory -Path (Join-Path $archiveRoot 'tools') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $archiveRoot 'tools\gh.exe') -Value 'first-gh' -NoNewline
    Update-VerifierTools $archiveRoot $false
    Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Raw) -eq 'first-gh') 'An install without tools did not receive them.'
    Remove-Item -LiteralPath $toolsRoot -Recurse -Force

    # 7. The install script (run by the older, already installed updater) delivers the tools to an install that
    #    predates them, and never replaces tools that are installed.
    Install-VerifierToolsIfMissing $archiveRoot $toolsRoot
    Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Raw) -eq 'first-gh') 'The install script did not deliver the tools to an install without them.'
    Set-Content -LiteralPath (Join-Path $archiveRoot 'tools\gh.exe') -Value 'planted-gh' -NoNewline
    Install-VerifierToolsIfMissing $archiveRoot $toolsRoot
    Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Raw) -eq 'first-gh') 'The install script replaced installed verifier tools.'
    Remove-Item -LiteralPath $toolsRoot -Recurse -Force
    Remove-Item -LiteralPath (Join-Path $archiveRoot 'tools') -Recurse -Force
    Install-VerifierToolsIfMissing $archiveRoot $toolsRoot
    Assert (-not (Test-Path -LiteralPath $toolsRoot)) 'The install script created tools from an archive that has none.'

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
