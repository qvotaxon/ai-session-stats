$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'use-windows-powershell-modules.ps1')
. (Join-Path $PSScriptRoot 'TestProcessCleanup.ps1')
$updater = Join-Path (Split-Path -Parent $PSScriptRoot) 'update-release.ps1'
$testRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('SessionInsights-lock-test-' + [guid]::NewGuid().ToString('N'))
$installPath = Join-Path $testRoot 'app'
$lockPath = Join-Path $testRoot 'update.lock'
$state = [pscustomobject]@{ TaskChanges = 0; DialogReached = $false; Contended = $false; Owner = $null; Release = $null; VerifierInstalled = $false; PathGh = $false; GhSource = $null; VerifierTimeoutSeconds = 0; Downloads = 0; TagUnresolvable = $false }

function Assert([bool] $condition, [string] $message) {
    if (-not $condition) { throw $message }
}
function Get-ScheduledTask { param($TaskName, $ErrorAction) return [pscustomobject]@{ TaskName = $TaskName } }
function Get-CimInstance { param($ClassName, $Filter) return @() }
function Export-ScheduledTask { param($TaskName, $ErrorAction) return '<Task />' }
function Stop-ScheduledTask { param($TaskName, $ErrorAction) $state.TaskChanges++ }
function Unregister-ScheduledTask { param($TaskName, [switch]$Confirm, $ErrorAction) $state.TaskChanges++ }
function Register-ScheduledTask { param($TaskName, $Xml, [switch]$Force, $ErrorAction) $state.TaskChanges++ }
function Start-ScheduledTask { param($TaskName, $ErrorAction) $state.TaskChanges++ }
$ghMock = Join-Path ([System.IO.Path]::GetTempPath()) ('SessionInsights-lock-gh-' + [guid]::NewGuid().ToString('N') + $(if ($env:OS -eq 'Windows_NT') { '.cmd' } else { '.sh' }))
# The release lookup returns $state.Release; the tag lookup returns a lightweight tag on a fixed commit unless
# $state.TagUnresolvable says GitHub cannot resolve it.
function Invoke-RestMethod {
    param($Uri, $Headers, $TimeoutSec, $MaximumRedirection)
    if ($Uri -like '*/git/ref/tags/*') {
        if ($state.TagUnresolvable) { throw '404 Not Found' }
        return [pscustomobject]@{ object = [pscustomobject]@{ type = 'commit'; sha = '0123456789abcdef0123456789abcdef01234567' } }
    }
    if (-not $state.Release) { throw 'Simulated download failure.' }
    return $state.Release
}
function Start-Sleep { param($Seconds) }
function Invoke-WebRequest {
    param($Uri, $OutFile, $Headers, $TimeoutSec, [switch]$UseBasicParsing)
    $state.Downloads++
    if ($Uri -like '*.sha256') {
        $hash = [System.BitConverter]::ToString([System.Security.Cryptography.SHA256]::Create().ComputeHash([System.Text.Encoding]::ASCII.GetBytes('archive'))).Replace('-', '')
        Set-Content -LiteralPath $OutFile -Value "$hash  SessionInsights-win-x64.zip" -NoNewline
    } else {
        Set-Content -LiteralPath $OutFile -Value 'archive' -NoNewline
    }
}
# The updater finds its verifier by the absolute path in the tools folder; the stand-in answers for exactly that path,
# and only when the case says the verifier is installed. Any other lookup is a PATH lookup: it answers only when the
# case says a gh is on PATH, and the updater must still refuse to use it.
$expectedGhPath = Join-Path (Join-Path $testRoot 'tools') 'gh.exe'
function Get-Command {
    param($Name, $CommandType, $ErrorAction)
    if ($Name -eq $expectedGhPath) {
        if (-not $state.VerifierInstalled) { return $null }
        $source = $ghMock
        if ($state.GhSource) { $source = $state.GhSource }
        return [pscustomobject]@{ Source = $source }
    }
    if ($Name -in @('gh', 'gh.exe') -and $state.PathGh) { return [pscustomobject]@{ Source = $ghMock } }
    return $null
}
function Add-Type {
    param($AssemblyName)
    if ($AssemblyName -ne 'System.Windows.Forms') { throw 'Unexpected assembly load.' }
    $state.DialogReached = $true
    if ($state.Contended) {
        Assert ($state.TaskChanges -eq 0) 'A competing updater changed the active updater tasks.'
    } else {
        $probe = [System.IO.FileStream]::new($lockPath, [System.IO.FileMode]::OpenOrCreate, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
        $probe.Dispose()
    }
    throw 'Error dialog intercepted.'
}
function Invoke-FailingUpdate {
    $state.DialogReached = $false
    $extra = @{}
    if ($state.VerifierTimeoutSeconds) { $extra.VerifierTimeoutSeconds = $state.VerifierTimeoutSeconds }
    try {
        & $updater -ExpectedTag 'v1.0.4' -InstallPath $installPath @extra
    } catch {
        if ($_.Exception.Message -ne 'Error dialog intercepted.') { throw }
    }
    Assert $state.DialogReached 'The updater did not reach its error dialog.'
}

# The installed application carries a version resource, as a real install does. The assembly is compiled in a child
# process: this file shadows Add-Type, and a child keeps the test process from loading (and locking) the file.
$installedDll = Join-Path $installPath 'SessionInsights.Web.dll'
function Set-InstalledVersion([string] $version) {
    Remove-Item -LiteralPath $installedDll -Force -ErrorAction SilentlyContinue
    $env:FIXTURE_DLL = $installedDll
    $env:FIXTURE_SOURCE = "using System.Reflection; [assembly: AssemblyInformationalVersion(`"$version`")] [assembly: AssemblyFileVersion(`"$version.0`")] [assembly: AssemblyVersion(`"$version.0`")] public class InstalledVersionFixture { }"
    try {
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -Command 'Add-Type -TypeDefinition $env:FIXTURE_SOURCE -OutputAssembly $env:FIXTURE_DLL' | Out-Null
    } finally {
        Remove-Item Env:\FIXTURE_DLL -ErrorAction SilentlyContinue
        Remove-Item Env:\FIXTURE_SOURCE -ErrorAction SilentlyContinue
    }
    $read = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($installedDll).ProductVersion
    if ($read -ne $version) { throw "The fixture assembly reads back as '$read', not '$version'." }
}

try {
    New-Item -ItemType Directory -Path $installPath -Force | Out-Null
    New-Item -ItemType File -Path (Join-Path $installPath 'SessionInsights.Web.exe') | Out-Null
    if ($env:OS -eq 'Windows_NT') { Set-InstalledVersion '1.0.3' }   # older than the requested v1.0.4
    $state.VerifierInstalled = $true   # the lock and download-failure cases below are about something else
    Invoke-FailingUpdate
    Assert ($state.TaskChanges -eq 4) 'The failed updater did not stop and restore the tray.'
    Assert ((Get-Content (Join-Path $testRoot 'update.log') -Raw) -like '*Simulated download failure*') 'The original update failure was not logged.'

    $state.Contended = $true
    $state.TaskChanges = 0
    $state.Owner = [System.IO.FileStream]::new($lockPath, [System.IO.FileMode]::OpenOrCreate, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
    Invoke-FailingUpdate
    Assert ($state.Owner.CanRead) 'The competing updater closed the owner lock.'
    if ($env:OS -eq 'Windows_NT') {
        Assert ((Get-Content (Join-Path $testRoot 'update.log') -Raw) -like '*Another update is already in progress*') 'A Windows sharing violation was not identified.'
    }
    $state.Owner.Dispose()
    $state.Owner = $null

    $state.Contended = $false
    $state.TaskChanges = 0
    Invoke-FailingUpdate
    Assert ($state.TaskChanges -eq 4) 'An unlocked leftover lock file blocked a retry.'

    $state.Contended = $true
    $state.TaskChanges = 0
    Remove-Item -LiteralPath $lockPath -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Path $lockPath | Out-Null
    Invoke-FailingUpdate
    $log = Get-Content (Join-Path $testRoot 'update.log') -Raw
    Assert ($log -like '*Could not acquire the update lock*') 'An access failure was misreported as a competing update.'

    # Provenance verification is mandatory: every case where it does not succeed must stop the update before anything
    # is extracted or replaced, restore the tray task that was stopped for the update, and leave the install alone.
    $assetBase = 'https://github.com/qvotaxon/ai-session-stats/releases/download/v1.0.4/'
    function New-FlowRelease([bool] $withBundle) {
        $assets = @(
            [pscustomobject]@{ name = 'SessionInsights-win-x64.zip'; state = 'uploaded'; browser_download_url = $assetBase + 'SessionInsights-win-x64.zip' },
            [pscustomobject]@{ name = 'SessionInsights-win-x64.zip.sha256'; state = 'uploaded'; browser_download_url = $assetBase + 'SessionInsights-win-x64.zip.sha256' }
        )
        if ($withBundle) {
            $assets += [pscustomobject]@{ name = 'SessionInsights-win-x64.zip.sigstore.json'; state = 'uploaded'; browser_download_url = $assetBase + 'SessionInsights-win-x64.zip.sigstore.json' }
        }
        return [pscustomobject]@{ tag_name = 'v1.0.4'; prerelease = $false; draft = $false; assets = $assets }
    }
    function Set-FlowVerifier([int] $exitCode, [string] $output) {
        $env:GH_FLOW_EXIT = "$exitCode"
        $env:GH_FLOW_OUTPUT = $output
        if ($env:OS -eq 'Windows_NT') {
            Set-Content -LiteralPath $ghMock -Value "@echo off`r`nif defined GH_FLOW_START_DELAY waitfor /t %GH_FLOW_START_DELAY% %GH_FLOW_START_SIGNAL% >nul 2>&1`r`nif defined GH_FLOW_SLEEP ping -n %GH_FLOW_SLEEP% $MockPingAddress >nul`r`nif defined GH_FLOW_OUTPUT echo %GH_FLOW_OUTPUT% 1>&2`r`nexit /b %GH_FLOW_EXIT%"
        } else {
            Set-Content -LiteralPath $ghMock -Value "#!/bin/sh`n[ -n `"`$GH_FLOW_START_DELAY`" ] && sleep `"`$GH_FLOW_START_DELAY`"`n[ -n `"`$GH_FLOW_SLEEP`" ] && sleep `"`$GH_FLOW_SLEEP`"`n[ -n `"`$GH_FLOW_OUTPUT`" ] && echo `"`$GH_FLOW_OUTPUT`" 1>&2`nexit `"`$GH_FLOW_EXIT`""
            & chmod +x $ghMock
        }
    }
    function Invoke-FlowCase([string] $name, [bool] $verifierInstalled, [bool] $withBundle) {
        $state.VerifierInstalled = $verifierInstalled
        $state.Release = New-FlowRelease $withBundle
        $state.Contended = $false
        $state.TaskChanges = 0
        $state.Downloads = 0
        Remove-Item -LiteralPath $lockPath -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath (Join-Path $testRoot 'update.log') -ErrorAction SilentlyContinue
        $null = Invoke-FailingUpdate
        $log = Get-Content (Join-Path $testRoot 'update.log') -Raw
        Assert ($state.TaskChanges -eq 4) "$name did not restore the tray task."
        Assert (Test-Path (Join-Path $installPath 'SessionInsights.Web.exe')) "$name touched the installed application."
        Assert ($log -notlike '*Stopping the server*' -and $log -notlike '*Moving *') "$name replaced the installed application."
        return $log
    }

    # No verifier installed (an install that predates the tools, or whose tools could not be installed): refused before
    # anything is downloaded, with the message that tells the user to run Setup again.
    $log = Invoke-FlowCase 'A missing verifier' $false $true
    Assert ($log -like '*not installed with this copy of Session Insights*' -and $log -like '*SessionInsights-Setup.exe*') 'A missing verifier was not reported with the run-Setup message.'
    Assert ($state.Downloads -eq 0) 'The updater downloaded the release although no verifier is installed.'
    Assert ($log -notlike '*Unexpected assembly load*') 'The update continued without a verifier.'

    # A gh on PATH is not a verifier: with only a PATH gh the update is refused exactly like a missing verifier, before
    # anything is downloaded, even though that gh would report success.
    Set-FlowVerifier 0 'Verification succeeded!'
    $state.PathGh = $true
    $log = Invoke-FlowCase 'A gh on PATH only' $false $true
    $state.PathGh = $false
    Assert ($log -like '*not installed with this copy of Session Insights*' -and $log -like '*SessionInsights-Setup.exe*') 'A gh on PATH was accepted instead of the run-Setup message.'
    Assert ($state.Downloads -eq 0) 'The updater downloaded the release although only a gh on PATH exists.'
    Assert ($log -notlike '*Build provenance verified*' -and $log -notlike '*Unexpected assembly load*') 'A gh on PATH verified an update.'

    # A release that does not publish its provenance bundle is not applied.
    Set-FlowVerifier 0 'Verification succeeded!'
    $log = Invoke-FlowCase 'A release without its bundle' $true $false
    Assert ($log -like '*build provenance bundle*') 'A release without its bundle was not reported.'
    Assert ($state.Downloads -eq 0) 'The updater downloaded a release that has no provenance bundle.'
    Assert ($log -notlike '*Unexpected assembly load*') 'The update continued without the provenance bundle.'

    # A genuine failed verification is not applied.
    Set-FlowVerifier 1 'no matching attestation found'
    $log = Invoke-FlowCase 'A failed verification' $true $true
    Assert ($log -like '*failed build provenance verification*') 'A failed provenance verification did not stop the update.'
    Assert ($log -notlike '*Unexpected assembly load*') 'The update continued past a failed provenance verification.'

    # A release tag whose commit cannot be resolved is not applied, and the verifier never accepts it.
    Set-FlowVerifier 0 'Verification succeeded!'
    $state.TagUnresolvable = $true
    $log = Invoke-FlowCase 'An unresolvable release tag' $true $true
    $state.TagUnresolvable = $false
    Assert ($log -like '*the update was not applied*' -and $log -like '*git/ref/tags/v1.0.4*') 'An unresolvable release tag did not stop the update.'
    Assert ($log -notlike '*Build provenance verified*' -and $log -notlike '*Unexpected assembly load*') 'The update continued although the release tag could not be resolved.'

    # A verifier that cannot start (cannot load the Sigstore trusted root) is not applied either.
    Set-FlowVerifier 1 'error creating Sigstore verifier: no valid Sigstore verifiers could be initialized'
    $log = Invoke-FlowCase 'A verifier that cannot start' $true $true
    Assert ($log -like '*could not start because it could not load the Sigstore trusted root*') 'A verifier that cannot start did not stop the update.'
    Assert ($log -notlike '*Unexpected assembly load*') 'The update continued although the verifier could not start.'

    # A verifier that stalls is not applied, on the pinned-root path production uses and without a pinned root. The
    # stand-in sleeps longer than the shortened timeout, so the update must stop at the timeout, not wait for gh. A
    # stand-in that is slow to start can be killed before it starts ping; that run proves nothing about the stall, so it
    # is repeated with a longer timeout (#845, the same as #777 in provenance-verify.tests.ps1). Every run has to last its
    # whole timeout. In the last two cases the stand-in is always slow: the delay is longer than the first run may take,
    # so that run never starts ping. The delay uses waitfor, which the ping count does not see.
    $toolsDir = Join-Path $testRoot 'tools'
    New-Item -ItemType Directory -Path $toolsDir -Force | Out-Null
    $env:GH_FLOW_SLEEP = '120'
    foreach ($case in @(@{ Pinned = $true }, @{ Pinned = $false }, @{ Pinned = $true; Slow = $true }, @{ Pinned = $false; Slow = $true })) {
        $pinned = $case.Pinned
        $name = "A verifier that stalls (pinned root: $pinned, slow start: $([bool] $case.Slow))"
        if ($case.Slow) { $env:GH_FLOW_START_DELAY = '6' }
        if ($pinned) { Set-Content -LiteralPath (Join-Path $toolsDir 'trusted_root.jsonl') -Value '{}' -NoNewline }
        else { Remove-Item -LiteralPath (Join-Path $toolsDir 'trusted_root.jsonl') -ErrorAction SilentlyContinue }
        Set-FlowVerifier 0 'Verification succeeded!'
        $runs = 0
        foreach ($timeoutSeconds in 1, 8, 30) {
            $runs++
            $state.VerifierTimeoutSeconds = $timeoutSeconds
            # A new name for each run: waitfor ends at once when another one already waits for the same name.
            $env:GH_FLOW_START_SIGNAL = 'SessionInsightsFlow' + [guid]::NewGuid().ToString('N')
            $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
            # The verifier is abandoned at the timeout, its ping child is not: stop it, also when the case fails. The
            # stopwatch stops first, so it does not time this cleanup.
            try {
                $log = Invoke-FlowCase $name $true $true
                $stopwatch.Stop()
            } finally { $stoppedPings = Stop-MockPing }
            Assert ($log -like '*did not respond*the update was not applied*') 'A stalled verifier did not stop the update.'
            Assert ($log -notlike '*Build provenance verified*' -and $log -notlike '*Unexpected assembly load*') 'The update continued although the verifier stalled.'
            Assert ($stopwatch.Elapsed.TotalSeconds -lt ($timeoutSeconds + 4.5)) 'The updater waited for a stalled verifier instead of stopping at the timeout.'
            Assert ($stopwatch.Elapsed.TotalSeconds -ge ($timeoutSeconds - 0.05)) 'The updater gave up on the verifier before the timeout.'
            Assert-NoMockPing $name
            if ($stoppedPings -ge 1) { break }
        }
        Assert ($stoppedPings -ge 1) "The stand-in of '$name' started no ping, so the check proves nothing."
        Assert (-not $case.Slow -or $runs -gt 1) 'The slow start of the stand-in did not happen.'
    }
    Remove-Item Env:\GH_FLOW_START_DELAY, Env:\GH_FLOW_START_SIGNAL -ErrorAction SilentlyContinue
    $state.VerifierTimeoutSeconds = 0
    Remove-Item Env:\GH_FLOW_SLEEP -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $toolsDir -Recurse -Force -ErrorAction SilentlyContinue

    # An installed verifier that cannot be started (a corrupt file) is not applied, and the message says to run Setup again.
    $brokenGh = Join-Path $testRoot 'broken-gh.exe'
    Set-Content -LiteralPath $brokenGh -Value 'this is not an executable' -NoNewline
    $state.GhSource = $brokenGh
    $log = Invoke-FlowCase 'A verifier that cannot be launched' $true $true
    $state.GhSource = $null
    Assert ($log -like '*could not be started*the update was not applied*' -and $log -like '*SessionInsights-Setup.exe*') 'A verifier that cannot be launched did not stop the update with the run-Setup message.'
    Assert ($log -notlike '*Unexpected assembly load*') 'The update continued although the verifier could not be launched.'

    # A verified archive goes on to be extracted (the mocked assembly load that follows the verification is the first
    # thing the update does with the archive), so mandatory verification does not block a good update.
    Set-FlowVerifier 0 'Verification succeeded!'
    $log = Invoke-FlowCase 'A verified archive' $true $true
    Assert ($log -like '*Build provenance verified*') 'A verified archive was not logged as verified.'
    Assert ($log -like '*Tag v1.0.4 points to commit 0123456789abcdef0123456789abcdef01234567*') 'The commit of the release tag was not resolved before verification.'
    Assert ($log -like '*Unexpected assembly load*') 'A verified archive did not proceed to extraction.'

    # The installed version is read before anything is downloaded. An install whose version cannot be read, and a
    # requested release that is not newer than the installed one, are refused with nothing downloaded; the tray that was
    # stopped for the update is restored (two stops and starts in all), and the install is left alone.
    if ($env:OS -eq 'Windows_NT') {
        Set-FlowVerifier 0 'Verification succeeded!'
        Remove-Item -LiteralPath $installedDll -Force
        $log = Invoke-FlowCase 'An installed version that cannot be read' $true $true
        Assert ($log -like '*SessionInsights-Setup.exe*' -and $log -like '*the update was not applied*') 'An unreadable installed version was not reported with the run-Setup message.'
        Assert ($state.Downloads -eq 0) 'The updater downloaded the release although the installed version cannot be read.'
        Assert ($state.TaskChanges -eq 4) 'An unreadable installed version did not leave the tray restored.'
        Assert ($log -notlike '*Unexpected assembly load*') 'The update continued although the installed version cannot be read.'

        Set-InstalledVersion '1.0.4'
        $log = Invoke-FlowCase 'A requested release equal to the installed version' $true $true
        Assert ($log -like '*newer*' -and $log -like '*the update was not applied*') 'A release equal to the installed version was not refused as not newer.'
        Assert ($state.Downloads -eq 0) 'The updater downloaded a release that is not newer than the installed version.'
        Assert ($state.TaskChanges -eq 4) 'A release that is not newer did not leave the tray restored.'
        Assert ($log -notlike '*Unexpected assembly load*') 'The update continued although the release is not newer.'
        Set-InstalledVersion '1.0.3'
    }
} finally {
    Remove-Item Env:\GH_FLOW_EXIT -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_FLOW_OUTPUT -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_FLOW_START_DELAY, Env:\GH_FLOW_START_SIGNAL -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_FLOW_SLEEP -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $ghMock -ErrorAction SilentlyContinue
    if ($state.Owner) { $state.Owner.Dispose() }
    Remove-Item -LiteralPath $testRoot -Recurse -Force
}

Write-Host 'Update lock tests passed.'
