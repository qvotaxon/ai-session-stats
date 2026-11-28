$ErrorActionPreference = 'Stop'
$updater = Join-Path (Split-Path -Parent $PSScriptRoot) 'update-release.ps1'
$testRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('SessionInsights-lock-test-' + [guid]::NewGuid().ToString('N'))
$installPath = Join-Path $testRoot 'app'
$lockPath = Join-Path $testRoot 'update.lock'
$state = [pscustomobject]@{ TaskChanges = 0; DialogReached = $false; Contended = $false; Owner = $null; Release = $null }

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
function Invoke-WebRequest {
    param($Uri, $OutFile, $Headers, $TimeoutSec, [switch]$UseBasicParsing)
    if ($Uri -like '*.sha256') {
        $hash = [System.BitConverter]::ToString([System.Security.Cryptography.SHA256]::Create().ComputeHash([System.Text.Encoding]::ASCII.GetBytes('archive'))).Replace('-', '')
        Set-Content -LiteralPath $OutFile -Value "$hash  SessionInsights-win-x64.zip" -NoNewline
    } else {
        Set-Content -LiteralPath $OutFile -Value 'archive' -NoNewline
    }
}
function Get-Command { param($Name, $CommandType, $ErrorAction) return [pscustomobject]@{ Source = $ghMock } }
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

    # A failed build provenance verification must stop the update before anything is extracted or
    # replaced, and must restore the tray task that was stopped for the update.
    if ($env:OS -eq 'Windows_NT') {
        # `gh auth status` succeeds (authenticated) while `gh attestation verify` fails.
        Set-Content -LiteralPath $ghMock -Value "@echo off`r`nif `"%~1`"==`"auth`" exit /b 0`r`necho no matching attestation found 1>&2`r`nexit /b 1"
    } else {
        Set-Content -LiteralPath $ghMock -Value "#!/bin/sh`n[ `"`$1`" = auth ] && exit 0`necho no matching attestation found 1>&2`nexit 1"
        & chmod +x $ghMock
    }
    $assetBase = 'https://github.com/qvotaxon/ai-session-stats/releases/download/v1.0.4/'
    $state.Release = [pscustomobject]@{
        tag_name = 'v1.0.4'; prerelease = $false; draft = $false
        assets = @(
            [pscustomobject]@{ name = 'SessionInsights-win-x64.zip'; state = 'uploaded'; browser_download_url = $assetBase + 'SessionInsights-win-x64.zip' },
            [pscustomobject]@{ name = 'SessionInsights-win-x64.zip.sha256'; state = 'uploaded'; browser_download_url = $assetBase + 'SessionInsights-win-x64.zip.sha256' }
        )
    }
    $state.Contended = $false
    $state.TaskChanges = 0
    Remove-Item -LiteralPath $lockPath -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath (Join-Path $testRoot 'update.log') -ErrorAction SilentlyContinue
    Invoke-FailingUpdate
    $log = Get-Content (Join-Path $testRoot 'update.log') -Raw
    Assert ($log -like '*failed build provenance verification*') 'A failed provenance verification did not stop the update.'
    Assert ($log -notlike '*Unexpected assembly load*' -and $log -notlike '*Stopping the server*' -and $log -notlike '*Moving *') 'The update continued past a failed provenance verification.'
    Assert ($state.TaskChanges -eq 4) 'A failed provenance verification did not restore the tray task.'
    Assert (Test-Path (Join-Path $installPath 'SessionInsights.Web.exe')) 'A failed provenance verification touched the installed application.'
} finally {
    Remove-Item -LiteralPath $ghMock -ErrorAction SilentlyContinue
    if ($state.Owner) { $state.Owner.Dispose() }
    Remove-Item -LiteralPath $testRoot -Recurse -Force
}

Write-Host 'Update lock tests passed.'
