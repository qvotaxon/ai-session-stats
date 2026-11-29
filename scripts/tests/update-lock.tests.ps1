$ErrorActionPreference = 'Stop'
$updater = Join-Path (Split-Path -Parent $PSScriptRoot) 'update-release.ps1'
$testRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('SessionInsights-lock-test-' + [guid]::NewGuid().ToString('N'))
$installPath = Join-Path $testRoot 'app'
$lockPath = Join-Path $testRoot 'update.lock'
$state = [pscustomobject]@{ TaskChanges = 0; DialogReached = $false; Contended = $false; Owner = $null; Release = $null; VerifierInstalled = $false; Downloads = 0 }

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
function Invoke-RestMethod {
    param($Uri, $Headers, $TimeoutSec)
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
# The updater finds its verifier by the absolute path in the tools folder; the stand-in answers for it only when the
# case says the verifier is installed.
function Get-Command {
    param($Name, $CommandType, $ErrorAction)
    if ($Name -like '*gh.exe' -and $state.VerifierInstalled) { return [pscustomobject]@{ Source = $ghMock } }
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
    try {
        & $updater -ExpectedTag 'v1.0.4' -InstallPath $installPath
    } catch {
        if ($_.Exception.Message -ne 'Error dialog intercepted.') { throw }
    }
    Assert $state.DialogReached 'The updater did not reach its error dialog.'
}

try {
    New-Item -ItemType Directory -Path $installPath -Force | Out-Null
    New-Item -ItemType File -Path (Join-Path $installPath 'SessionInsights.Web.exe') | Out-Null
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
            Set-Content -LiteralPath $ghMock -Value "@echo off`r`nif defined GH_FLOW_OUTPUT echo %GH_FLOW_OUTPUT% 1>&2`r`nexit /b %GH_FLOW_EXIT%"
        } else {
            Set-Content -LiteralPath $ghMock -Value "#!/bin/sh`n[ -n `"`$GH_FLOW_OUTPUT`" ] && echo `"`$GH_FLOW_OUTPUT`" 1>&2`nexit `"`$GH_FLOW_EXIT`""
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

    # A verifier that cannot start (cannot load the Sigstore trusted root) is not applied either.
    Set-FlowVerifier 1 'error creating Sigstore verifier: no valid Sigstore verifiers could be initialized'
    $log = Invoke-FlowCase 'A verifier that cannot start' $true $true
    Assert ($log -like '*could not start because it could not load the Sigstore trusted root*') 'A verifier that cannot start did not stop the update.'
    Assert ($log -notlike '*Unexpected assembly load*') 'The update continued although the verifier could not start.'

    # A verified archive goes on to be extracted (the mocked assembly load that follows the verification is the first
    # thing the update does with the archive), so mandatory verification does not block a good update.
    Set-FlowVerifier 0 'Verification succeeded!'
    $log = Invoke-FlowCase 'A verified archive' $true $true
    Assert ($log -like '*Build provenance verified*') 'A verified archive was not logged as verified.'
    Assert ($log -like '*Unexpected assembly load*') 'A verified archive did not proceed to extraction.'
} finally {
    Remove-Item Env:\GH_FLOW_EXIT -ErrorAction SilentlyContinue
    Remove-Item Env:\GH_FLOW_OUTPUT -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $ghMock -ErrorAction SilentlyContinue
    if ($state.Owner) { $state.Owner.Dispose() }
    Remove-Item -LiteralPath $testRoot -Recurse -Force
}

Write-Host 'Update lock tests passed.'
