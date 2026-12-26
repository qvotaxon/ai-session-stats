$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
. (Join-Path $PSScriptRoot 'TestProcessCleanup.ps1')

function Get-ParsedScript([string] $path) {
    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($path, [ref]$tokens, [ref]$errors)
    if ($errors.Count) { throw ($errors | Out-String) }
    return $ast
}

# Extract the verification functions from the updater so the real policy is exercised without network.
$updaterAst = Get-ParsedScript (Join-Path $root 'scripts/update-release.ps1')
$functionTexts = @{}
foreach ($functionName in @('Invoke-GitHubCli', 'Find-GitHubCli', 'Assert-VerifierInstalled', 'Update-VerifierTools', 'Get-GitHubJson', 'Resolve-TagCommit', 'Test-ReleaseProvenance', 'Get-AppVersion', 'Assert-NewerThanInstalled', 'Assert-ArchiveVersion')) {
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
$apiRoot = "https://api.github.com/repos/$repository"
$commit = '0123456789abcdef0123456789abcdef01234567'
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
# It prints $env:GH_MOCK_OUTPUT to stdout and $env:GH_MOCK_STDERR to stderr, then exits with $env:GH_MOCK_EXIT;
# $env:GH_MOCK_SLEEP makes it stall for that many seconds, and $env:GH_MOCK_START_DELAY makes it that many seconds slow
# to start that stall. The stderr channel lets a case prove a native stderr
# line does not abort verification before the exit code is read.
if ($IsWindows -or $env:OS -eq 'Windows_NT') {
    $ghMock = Join-Path $testRoot 'gh-mock.cmd'
    # The ping uses this run's own loopback address, so the cleanup finds only the pings this run started.
    Set-Content -LiteralPath $ghMock -Value (@'
@echo off
if defined GH_MOCK_START_DELAY waitfor /t %GH_MOCK_START_DELAY% %GH_MOCK_START_SIGNAL% >nul 2>&1
if defined GH_MOCK_SLEEP ping -n %GH_MOCK_SLEEP% 127.0.0.1 >nul
if defined GH_MOCK_OUTPUT echo %GH_MOCK_OUTPUT%
if defined GH_MOCK_STDERR echo %GH_MOCK_STDERR% 1>&2
exit /b %GH_MOCK_EXIT%
'@).Replace('127.0.0.1', $MockPingAddress)
} else {
    $ghMock = Join-Path $testRoot 'gh-mock.sh'
    Set-Content -LiteralPath $ghMock -Value @'
#!/bin/sh
[ -n "$GH_MOCK_START_DELAY" ] && sleep "$GH_MOCK_START_DELAY"
[ -n "$GH_MOCK_SLEEP" ] && sleep "$GH_MOCK_SLEEP"
[ -n "$GH_MOCK_OUTPUT" ] && echo "$GH_MOCK_OUTPUT"
[ -n "$GH_MOCK_STDERR" ] && echo "$GH_MOCK_STDERR" 1>&2
exit "$GH_MOCK_EXIT"
'@
    & chmod +x $ghMock
}
# The updater looks the verifier up by its absolute path in the tools folder; the stand-in answers for exactly that
# path. A lookup of any other name is a PATH lookup: it answers only when a case says a gh is on PATH, and then the
# updater must still refuse to use it. $script:ghSource lets a case point the verifier at a file that cannot run.
$script:ghAvailable = $true
$script:pathGhAvailable = $false
$script:ghSource = $null
$expectedGhPath = Join-Path $toolsRoot 'gh.exe'
function Get-Command {
    param($Name, $CommandType, $ErrorAction)
    if ($Name -eq $expectedGhPath) {
        if (-not $script:ghAvailable) { return $null }
        $source = $ghMock
        if ($script:ghSource) { $source = $script:ghSource }
        return [pscustomobject]@{ Source = $source }
    }
    if ($Name -in @('gh', 'gh.exe') -and $script:pathGhAvailable) { return [pscustomobject]@{ Source = $ghMock } }
    if ($Name -in @('gh', 'gh.exe')) { return $null }
    throw "Unexpected Get-Command for $Name."
}

# Every outcome other than a verified archive must throw: there is no warning return and no checksum-only fallback.
function Assert-NotApplied([scriptblock] $action, [string] $expected) {
    $outcome = 'returned'
    try { $null = & $action } catch {
        $outcome = $_.Exception.Message
    }
    Assert ($outcome -ne 'returned') 'The update was accepted (returned) although verification did not succeed.'
    Assert ($outcome -like "*$expected*") "Expected '$expected' but got: $outcome"
    Assert ($outcome -like '*the update was not applied*') "The message does not say the update was not applied: $outcome"
}

try {
    New-Item -ItemType Directory -Path $toolsRoot -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Value 'gh' -NoNewline

    # 1. Success: the bundled gh verifies; no warning, no throw, and the result is logged.
    $env:GH_MOCK_EXIT = '0'
    $env:GH_MOCK_OUTPUT = 'Verification succeeded!'
    $script:logged = @()
    $result = Test-ReleaseProvenance $archivePath $bundlePath $commit
    Assert ($null -eq $result) 'A successful verification should return nothing.'
    Assert (($script:logged -join "`n") -like '*Build provenance verified*') 'A successful verification was not logged.'

    # 2. The verification always pins the signer workflow, denies self-hosted runners and uses the published bundle.
    #    Shadow the process runner to record its arguments.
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
    $script:calls = @()
    $null = Test-ReleaseProvenance $archivePath $bundlePath $commit
    $recorded = $script:calls[0] -join ' '
    Assert ($recorded -like '*--signer-workflow qvotaxon/ai-session-stats/.github/workflows/package-release.yml*') 'The verification does not pin the signer workflow.'
    Assert ($recorded -like '*--deny-self-hosted-runners*') 'The verification does not deny self-hosted runners.'
    Assert ($recorded -like "*--bundle $bundlePath*") 'The verification does not use the published bundle.'
    Assert ($recorded -notlike '*--custom-trusted-root*') 'Without a pinned root file the live root should be used.'
    Assert ($recorded -like "*--source-digest $commit*") 'The verification does not pin the commit of the release tag.'
    Assert ($recorded -like '*--source-ref refs/heads/main*') 'The verification does not pin refs/heads/main.'

    # 2a. Without the tag's commit the update is refused and the verifier never runs.
    foreach ($badCommit in @($null, '', 'main', '0123456')) {
        $script:calls = @()
        Assert-NotApplied { Test-ReleaseProvenance $archivePath $bundlePath $badCommit } 'commit of the release tag is unknown'
        Assert ($script:calls.Count -eq 0) 'The verifier ran without the commit of the release tag.'
    }

    # 2b. A verifier failure on a digest mismatch (the archive was built from another commit) refuses the update.
    $script:calls = @()
    $script:exitCodes = @(1)
    $script:outputs = @('Error: verifying with issuer "sigstore.dev": expected SourceRepositoryDigest to be 0123456789abcdef0123456789abcdef01234567, got fedcba9876543210fedcba9876543210fedcba98')
    Assert-NotApplied { Test-ReleaseProvenance $archivePath $bundlePath $commit } 'failed build provenance verification'

    # 3. A release without its bundle is not applied, and the verifier is never run for it.
    foreach ($missing in @($null, '', (Join-Path $testRoot 'no-such-bundle.json'))) {
        $script:calls = @()
        Assert-NotApplied { Test-ReleaseProvenance $archivePath $missing $commit } 'does not include its build provenance bundle'
        Assert ($script:calls.Count -eq 0) 'The verifier ran although the release has no bundle.'
    }

    # 4. Without the installed verifier the update is not applied and the message tells the user to run Setup again.
    $script:ghAvailable = $false
    $script:calls = @()
    Assert-NotApplied { Test-ReleaseProvenance $archivePath $bundlePath $commit } 'not installed with this copy of Session Insights'
    Assert-Throws { Test-ReleaseProvenance $archivePath $bundlePath $commit } 'SessionInsights-Setup.exe'
    Assert-Throws { Assert-VerifierInstalled } 'not installed with this copy of Session Insights'
    Assert ($script:calls.Count -eq 0) 'No verifier was available, yet one ran.'
    # 4b. A gh on PATH is never used: with only a PATH gh the update is still refused and nothing runs.
    $script:pathGhAvailable = $true
    $script:calls = @()
    Assert-NotApplied { Test-ReleaseProvenance $archivePath $bundlePath $commit } 'not installed with this copy of Session Insights'
    Assert-Throws { Assert-VerifierInstalled } 'SessionInsights-Setup.exe'
    Assert ($script:calls.Count -eq 0) 'A gh on PATH was used as the verifier.'
    $script:pathGhAvailable = $false
    $script:ghAvailable = $true
    Assert-VerifierInstalled   # present: no throw

    # 5. A genuine failed verification (signer mismatch, tampered archive, wrong repository) is fatal.
    $script:calls = @()
    $script:exitCodes = @(1)
    $script:outputs = @('Error: verifying with issuer "sigstore.dev"; expected workflow release.yml, got package-release.yml')
    Assert-NotApplied { Test-ReleaseProvenance $archivePath $bundlePath $commit } 'failed build provenance verification'

    # 6. gh cannot load the Sigstore trusted root (no pinned root, TUF unreachable): no verification ran, and the
    #    update is not applied either, with a message that says the verifier could not start.
    $script:exitCodes = @(1)
    $script:outputs = @('error creating Sigstore verifier: no valid Sigstore verifiers could be initialized')
    Assert-NotApplied { Test-ReleaseProvenance $archivePath $bundlePath $commit } 'could not start because it could not load the Sigstore trusted root'

    # 6b. Output that only resembles the start-up message gets the generic failed-verification message.
    foreach ($output in @(
            'Error: bundle could not be parsed: unknown field "no valid Sigstore verifiers could be initialized"',
            'error creating Sigstore verifier: no valid Sigstore verifiers could be initialized: extra text',
            'ERROR CREATING SIGSTORE VERIFIER: NO VALID SIGSTORE VERIFIERS COULD BE INITIALIZED')) {
        $script:exitCodes = @(1)
        $script:outputs = @($output)
        Assert-NotApplied { Test-ReleaseProvenance $archivePath $bundlePath $commit } 'failed build provenance verification'
    }

    # 7. A verifier that does not respond: the update is not applied (the shadow reports a timed-out run).
    $script:exitCodes = @()
    $script:outputs = @()
    $script:timeouts = @($true)
    Assert-NotApplied { Test-ReleaseProvenance $archivePath $bundlePath $commit 30000 } 'did not respond within 30 seconds'
    $script:timeouts = @()

    # 8. The pinned Sigstore trusted root: used with --custom-trusted-root so no network is needed; a stale root is
    #    retried once with the live root and only a success there verifies; any other outcome is not applied.
    $pinnedRoot = Join-Path $toolsRoot 'trusted_root.jsonl'
    Set-Content -LiteralPath $pinnedRoot -Value '{}' -NoNewline
    $script:calls = @()
    $script:exitCodes = @(0)
    $null = Test-ReleaseProvenance $archivePath $bundlePath $commit
    Assert ($script:calls.Count -eq 1) 'A successful pinned-root verification should run gh once.'
    Assert (($script:calls[0] -join ' ') -like "*--custom-trusted-root $pinnedRoot*") 'The pinned trusted root was not passed to gh.'

    $script:calls = @()
    $script:exitCodes = @(1, 0)
    $null = Test-ReleaseProvenance $archivePath $bundlePath $commit
    Assert ($script:calls.Count -eq 2) 'A rejected pinned root should be retried once.'
    Assert (($script:calls[0] -join ' ') -like '*--custom-trusted-root*') 'The first attempt should use the pinned root.'
    Assert (($script:calls[1] -join ' ') -notlike '*--custom-trusted-root*') 'The retry should use the live root.'
    foreach ($call in $script:calls) {
        Assert ((($call -join ' ') -like "*--source-digest $commit*") -and (($call -join ' ') -like '*--source-ref refs/heads/main*')) 'Both the pinned-root run and the live-root retry must pin the commit and ref.'
    }

    $script:calls = @()
    $script:exitCodes = @(1, 1)
    Assert-NotApplied { Test-ReleaseProvenance $archivePath $bundlePath $commit } 'failed build provenance verification'
    Assert ($script:calls.Count -eq 2) 'A failure with both roots should not be retried again.'

    # 8a. A pinned-root verification that stalls (the path production uses) is not applied, and is not retried or
    #     read as a success.
    $script:calls = @()
    $script:exitCodes = @()
    $script:outputs = @()
    $script:timeouts = @($true)
    Assert-NotApplied { Test-ReleaseProvenance $archivePath $bundlePath $commit 45000 } 'did not respond within 45 seconds'
    Assert ($script:calls.Count -eq 1) 'A stalled pinned-root verification should not be retried.'
    Assert (($script:calls[0] -join ' ') -like '*--custom-trusted-root*') 'The stalled run should have been the pinned-root run.'
    $script:timeouts = @()

    # 8b. The pinned verification ran and failed; a live-root retry that cannot start or times out leaves the genuine
    #     failure in place (not applied), and never a success.
    $script:exitCodes = @(1, 1)
    $script:outputs = @('Error: verifying with issuer "sigstore.dev"', 'error creating Sigstore verifier: no valid Sigstore verifiers could be initialized')
    Assert-NotApplied { Test-ReleaseProvenance $archivePath $bundlePath $commit } 'failed build provenance verification'
    $script:outputs = @()
    $script:exitCodes = @(1, 1)
    $script:timeouts = @($false, $true)
    Assert-NotApplied { Test-ReleaseProvenance $archivePath $bundlePath $commit } 'failed build provenance verification'
    $script:timeouts = @()
    Remove-Item -LiteralPath $pinnedRoot
    Invoke-Expression $realRunner

    # 9. Regression: gh writes diagnostics to stderr but still exits 0. The stderr line must not abort verification.
    $env:GH_MOCK_EXIT = '0'
    $env:GH_MOCK_OUTPUT = 'Verification succeeded!'
    $env:GH_MOCK_STDERR = 'warning: using cached trust root'
    $script:logged = @()
    $result = Test-ReleaseProvenance $archivePath $bundlePath $commit
    Assert ($null -eq $result) 'A stderr line on a successful verification must not fail it.'
    Assert (($script:logged -join "`n") -like '*Build provenance verified*') 'A stderr line aborted a successful verification.'
    Remove-Item Env:\GH_MOCK_STDERR -ErrorAction SilentlyContinue

    # 10. A gh that stalls is killed after the timeout and the update is not applied; it never hangs. Neither outcome may
    #     depend on how fast the runner is (#777). The stand-in stalls for two minutes, so its ping cannot end on its own
    #     before it is counted. A stand-in that is slow to start can be killed before it starts ping; that run proves
    #     nothing about the stall, so it is repeated with a longer timeout. Every run, also a repeated one, has to last its
    #     whole timeout, or a verifier that gives up too early would be hidden by the repeat. Returns the number of runs.
    function Assert-StalledGhNotApplied([string] $case) {
        $env:GH_MOCK_EXIT = '0'
        $env:GH_MOCK_SLEEP = '120'
        $runs = 0
        foreach ($timeoutMilliseconds in 500, 5000, 30000) {
            $runs++
            # A new signal name for each run: waitfor ends at once when another one already waits for the same name, and
            # cmd's %RANDOM% repeats within a second.
            $env:GH_MOCK_START_SIGNAL = 'SessionInsightsMock' + [guid]::NewGuid().ToString('N')
            $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
            # The timeout kills the stand-in's cmd.exe, not its ping child: stop it, also when the case fails. The
            # stopwatch stops first, so it times the verification and not this cleanup.
            try {
                Assert-NotApplied { Test-ReleaseProvenance $archivePath $bundlePath $commit $timeoutMilliseconds } 'did not respond'
                $stopwatch.Stop()
            } finally { $stoppedPings = Stop-MockPing }
            Assert ($stopwatch.Elapsed.TotalMilliseconds -lt ($timeoutMilliseconds + 3000)) "$case was not stopped by the timeout."
            Assert ($stopwatch.Elapsed.TotalMilliseconds -ge ($timeoutMilliseconds - 50)) "$case was given up before the timeout."
            Assert-NoMockPing $case
            if ($stoppedPings -ge 1) { break }
        }
        Assert ($stoppedPings -ge 1) "The stand-in of $case started no ping, so the check proves nothing."
        Remove-Item Env:\GH_MOCK_SLEEP -ErrorAction SilentlyContinue
        return $runs
    }

    # 10a. Without a pinned root, with the real process runner.
    $null = Assert-StalledGhNotApplied 'a stalled gh'

    # 10b. The same stall on the pinned-root path with the real process runner.
    Set-Content -LiteralPath $pinnedRoot -Value '{}' -NoNewline
    $null = Assert-StalledGhNotApplied 'a stalled gh with a pinned root'
    Remove-Item -LiteralPath $pinnedRoot

    # 10b-slow. Both again with a stand-in that is slow to start: the first run is killed before it starts ping, so it
    #     takes more than one run. The delay is longer than the first run may take (3.5 s), so a pause on the runner that
    #     would let ping start in that run already fails the time limit. The delay uses waitfor, which the ping count does
    #     not see.
    $env:GH_MOCK_START_DELAY = '4'
    Assert ((Assert-StalledGhNotApplied 'a slow-starting stalled gh') -gt 1) 'The slow start of the stand-in did not happen.'
    Set-Content -LiteralPath $pinnedRoot -Value '{}' -NoNewline
    Assert ((Assert-StalledGhNotApplied 'a slow-starting stalled gh with a pinned root') -gt 1) 'The slow start of the stand-in did not happen with a pinned root.'
    Remove-Item -LiteralPath $pinnedRoot
    Remove-Item Env:\GH_MOCK_START_DELAY

    # 10c. An installed gh.exe that cannot be started (a corrupt file) is not applied, and the message tells the user how
    #      to fix it: run Setup again.
    $brokenGh = Join-Path $testRoot 'broken-gh.exe'
    Set-Content -LiteralPath $brokenGh -Value 'this is not an executable' -NoNewline
    $script:ghSource = $brokenGh
    Assert-NotApplied { Test-ReleaseProvenance $archivePath $bundlePath $commit } 'could not be started'
    Assert-Throws { Test-ReleaseProvenance $archivePath $bundlePath $commit } 'SessionInsights-Setup.exe'
    $script:ghSource = $null

    # 11. A real failing run (not the shadow): the stand-in exits 1.
    $env:GH_MOCK_EXIT = '1'
    $env:GH_MOCK_OUTPUT = 'verification failed: no matching attestation found'
    Assert-NotApplied { Test-ReleaseProvenance $archivePath $bundlePath $commit } 'failed build provenance verification'

    # 11b. Resolve-TagCommit: lightweight and annotated tags resolve to their commit; anything else refuses the update.
    $tagSha = 'abcdefabcdefabcdefabcdefabcdefabcdefabcd'
    $script:responses = @{}
    function Invoke-RestMethod {
        param($Uri, $Headers, $TimeoutSec, $MaximumRedirection)
        if (-not $script:responses.ContainsKey($Uri)) { throw '404 Not Found' }
        return $script:responses[$Uri]
    }
    $script:responses["$apiRoot/git/ref/tags/v1.2.3"] = [pscustomobject]@{ object = [pscustomobject]@{ type = 'commit'; sha = $commit } }
    Assert ((Resolve-TagCommit 'v1.2.3') -eq $commit) 'A lightweight tag did not resolve to its commit.'
    $script:responses["$apiRoot/git/ref/tags/v1.2.4"] = [pscustomobject]@{ object = [pscustomobject]@{ type = 'tag'; sha = $tagSha; url = "$apiRoot/git/tags/$tagSha" } }
    $script:responses["$apiRoot/git/tags/$tagSha"] = [pscustomobject]@{ object = [pscustomobject]@{ type = 'commit'; sha = $commit } }
    Assert ((Resolve-TagCommit 'v1.2.4') -eq $commit) 'An annotated tag did not resolve to its commit.'
    Assert-NotApplied { Resolve-TagCommit 'v9.9.9' } 'Could not read'
    $script:responses["$apiRoot/git/ref/tags/v1.2.5"] = [pscustomobject]@{ object = [pscustomobject]@{ type = 'tag'; sha = $tagSha; url = "https://example.invalid/git/tags/$tagSha" } }
    Assert-NotApplied { Resolve-TagCommit 'v1.2.5' } 'unexpected annotated tag address'
    $script:responses["$apiRoot/git/ref/tags/v1.2.6"] = [pscustomobject]@{ object = [pscustomobject]@{ type = 'tree'; sha = $commit } }
    Assert-NotApplied { Resolve-TagCommit 'v1.2.6' } 'Could not resolve the commit of tag v1.2.6'
    Remove-Item Function:\Invoke-RestMethod

    # 12. Update-VerifierTools replaces the installed tools from a verified archive, and leaves them alone when the
    #     archive has none or the copy fails.
    $archiveRoot = Join-Path $testRoot 'archive'
    New-Item -ItemType Directory -Path (Join-Path $archiveRoot 'tools') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $archiveRoot 'tools\gh.exe') -Value 'new-gh' -NoNewline
    Set-Content -LiteralPath (Join-Path $archiveRoot 'tools\trusted_root.jsonl') -Value 'new-root' -NoNewline
    Set-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Value 'old-gh' -NoNewline
    Update-VerifierTools $archiveRoot
    Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Raw) -eq 'new-gh') 'The verifier tools were not replaced from the archive.'
    Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'trusted_root.jsonl') -Raw) -eq 'new-root') 'The trusted root was not replaced from the archive.'
    Assert (-not (Test-Path "$toolsRoot.new") -and -not (Test-Path "$toolsRoot.old")) 'Update-VerifierTools left staging folders behind.'

    # 12a. A leftover staging folder must not turn the copy into a nested folder that loses gh.exe.
    New-Item -ItemType Directory -Path "$toolsRoot.new\stale" -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $archiveRoot 'tools\gh.exe') -Value 'newer-gh' -NoNewline
    Update-VerifierTools $archiveRoot
    Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Raw) -eq 'newer-gh') 'A leftover staging folder broke the verifier tools refresh.'

    # 12b. An archive without tools leaves the installed tools alone.
    Remove-Item -LiteralPath (Join-Path $archiveRoot 'tools') -Recurse -Force
    Update-VerifierTools $archiveRoot
    Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Raw) -eq 'newer-gh') 'An archive without tools must leave the installed tools alone.'

    # 12c. A staging folder that cannot be cleared (a file held open) must not nest the copy and lose gh.exe: the
    #      refresh is abandoned and the installed tools stay as they were. File locks are a Windows behaviour.
    if ($env:OS -eq 'Windows_NT') {
        New-Item -ItemType Directory -Path (Join-Path $archiveRoot 'tools') -Force | Out-Null
        Set-Content -LiteralPath (Join-Path $archiveRoot 'tools\gh.exe') -Value 'locked-gh' -NoNewline
        Set-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Value 'kept-gh' -NoNewline
        New-Item -ItemType Directory -Path "$toolsRoot.new" -Force | Out-Null
        $held = [System.IO.File]::Open((Join-Path "$toolsRoot.new" 'held.bin'), 'Create', 'ReadWrite', 'None')
        try {
            Update-VerifierTools $archiveRoot
        } finally {
            $held.Dispose()
        }
        Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Raw) -eq 'kept-gh') 'An uncleared staging folder broke the installed verifier tools.'
        Remove-Item -LiteralPath "$toolsRoot.new" -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath (Join-Path $archiveRoot 'tools') -Recurse -Force
    }
    Remove-Item -LiteralPath $toolsRoot -Recurse -Force

    # 13. The install script (run by the older, already installed updater) delivers the tools to an install that
    #     predates them, and never replaces tools that are installed.
    New-Item -ItemType Directory -Path (Join-Path $archiveRoot 'tools') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $archiveRoot 'tools\gh.exe') -Value 'first-gh' -NoNewline
    Install-VerifierToolsIfMissing $archiveRoot $toolsRoot
    Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Raw) -eq 'first-gh') 'The install script did not deliver the tools to an install without them.'
    Set-Content -LiteralPath (Join-Path $archiveRoot 'tools\gh.exe') -Value 'planted-gh' -NoNewline
    Install-VerifierToolsIfMissing $archiveRoot $toolsRoot
    Assert ((Get-Content -LiteralPath (Join-Path $toolsRoot 'gh.exe') -Raw) -eq 'first-gh') 'The install script replaced installed verifier tools.'
    Remove-Item -LiteralPath $toolsRoot -Recurse -Force
    Remove-Item -LiteralPath (Join-Path $archiveRoot 'tools') -Recurse -Force
    Install-VerifierToolsIfMissing $archiveRoot $toolsRoot
    Assert (-not (Test-Path -LiteralPath $toolsRoot)) 'The install script created tools from an archive that has none.'

    # 14. The application version in a verified archive is the requested release: ordinal equality, after the build
    #     metadata suffix is cut (as /version does). Anything unreadable or in another format is not applied.
    $archiveCases = @(
        @{ Version = '1.9.0'; Tag = 'v1.9.0'; Refused = $false },
        @{ Version = '1.10.0'; Tag = 'v1.10.0'; Refused = $false },
        @{ Version = '1.9.0+abc'; Tag = 'v1.9.0'; Refused = $false },
        @{ Version = '1.7.0'; Tag = 'v1.9.0'; Refused = $true; Message = 'does not match the requested version' },
        @{ Version = '1.9.0-preview'; Tag = 'v1.9.0'; Refused = $true; Message = 'version' },
        @{ Version = '1.9.0.0'; Tag = 'v1.9.0'; Refused = $true; Message = 'version' },
        @{ Version = '1.9'; Tag = 'v1.9.0'; Refused = $true; Message = 'version' },
        @{ Version = 'garbage'; Tag = 'v1.9.0'; Refused = $true; Message = 'version' },
        @{ Version = ''; Tag = 'v1.9.0'; Refused = $true; Message = 'version' },
        @{ Version = $null; Tag = 'v1.9.0'; Refused = $true; Message = 'version' }
    )
    foreach ($case in $archiveCases) {
        $version = $case.Version
        $tag = $case.Tag
        if ($case.Refused) {
            Assert-NotApplied { Assert-ArchiveVersion $tag $version } $case.Message
        } else {
            Assert-ArchiveVersion $tag $version   # accepted: no throw
        }
    }

    # 14b. The installed version must be readable, in the release format, and older than the requested release. The
    #      comparison is numeric, not textual (1.9.0 is older than 1.10.0), and a preview of X may move to stable X.
    $installedCases = @(
        @{ Version = '1.8.1'; Tag = 'v1.9.0'; Refused = $false },
        @{ Version = '1.9.0'; Tag = 'v1.10.0'; Refused = $false },
        @{ Version = '1.9.0-preview'; Tag = 'v1.9.0'; Refused = $false },
        @{ Version = '1.8.1+abc'; Tag = 'v1.9.0'; Refused = $false },
        @{ Version = '1.9.0'; Tag = 'v1.9.0'; Refused = $true; Message = 'newer' },
        @{ Version = '2.0.0'; Tag = 'v1.9.0'; Refused = $true; Message = 'newer' },
        @{ Version = '1.10.0'; Tag = 'v1.9.0'; Refused = $true; Message = 'newer' },
        @{ Version = ''; Tag = 'v1.9.0'; Refused = $true; Message = 'SessionInsights-Setup.exe' },
        @{ Version = $null; Tag = 'v1.9.0'; Refused = $true; Message = 'SessionInsights-Setup.exe' },
        @{ Version = '1.8.1.0'; Tag = 'v1.9.0'; Refused = $true; Message = 'SessionInsights-Setup.exe' },
        @{ Version = '1.8.1-beta'; Tag = 'v1.9.0'; Refused = $true; Message = 'SessionInsights-Setup.exe' },
        @{ Version = 'garbage'; Tag = 'v1.9.0'; Refused = $true; Message = 'SessionInsights-Setup.exe' }
    )
    foreach ($case in $installedCases) {
        $version = $case.Version
        $tag = $case.Tag
        if ($case.Refused) {
            Assert-NotApplied { Assert-NewerThanInstalled $tag $version } $case.Message
        } else {
            Assert-NewerThanInstalled $tag $version   # accepted: no throw
        }
    }

    # 14c. The reader returns the version resource of a file, and an empty value (never a throw) for a file without
    #      one and for a file that is not there. A refusal then follows from the checks above.
    $noResource = Join-Path $testRoot 'no-version-resource.dll'
    Set-Content -LiteralPath $noResource -Value 'not a binary' -NoNewline
    Assert ([string]::IsNullOrEmpty((Get-AppVersion $noResource))) 'A file without a version resource did not read as empty.'
    Assert ([string]::IsNullOrEmpty((Get-AppVersion (Join-Path $testRoot 'no-such-file.dll')))) 'A missing file did not read as empty.'
    if ($env:OS -eq 'Windows_NT') {
        $testHostPath = [System.Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
        $expectedVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($testHostPath).ProductVersion
        Assert (-not [string]::IsNullOrEmpty($expectedVersion)) 'The test host has no version resource to read.'
        Assert ((Get-AppVersion $testHostPath) -eq $expectedVersion) 'The reader did not return the ProductVersion of a file with a version resource.'
    }
} finally {
    Remove-Item -LiteralPath $testRoot -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_MOCK_EXIT -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_MOCK_OUTPUT -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_MOCK_STDERR -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_MOCK_SLEEP -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_MOCK_START_DELAY -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_MOCK_START_SIGNAL -ErrorAction SilentlyContinue
}

# The updater and the server (AppUpdatesTests) keep the "newer than installed" rule in two copies. The shared vectors file
# keeps them in step: whatever the server offers, the updater accepts, and what it does not offer, the updater refuses.
$vectors = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'update-version-vectors.json') -Raw | ConvertFrom-Json
foreach ($vector in $vectors.availability) {
    $accepted = $true
    try { Assert-NewerThanInstalled $vector.tag $vector.installed } catch { $accepted = $false }
    Assert ($accepted -eq [bool]$vector.available) "The updater and the shared vectors disagree for installed $($vector.installed) and $($vector.tag): the vectors say available is $($vector.available)."
}

Write-Host 'Provenance verification tests passed.'

# The mocked gh child process leaves a non-zero $LASTEXITCODE; exit explicitly so a
# passing run reports success regardless of the last native command's exit code.
exit 0
