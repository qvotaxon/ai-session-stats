<#
.SYNOPSIS
  Publishes Session Insights and starts it at every logon through a Scheduled Task (no admin, no password).
.DESCRIPTION
  The task runs as the current user, so it reads %USERPROFILE%\.copilot and .claude and launches the CLIs with your login.
#>
[CmdletBinding()]
param(
    [string] $InstallPath = (Join-Path $env:LOCALAPPDATA 'SessionInsights\app'),
    [switch] $SkipFrontend,
    [switch] $PublishedApp,
    [switch] $SkipUpdaterCopy,
    # A source install only: an already published SessionInsights.StatusLine.exe (update.ps1 publishes it before it uninstalls).
    # Without it this script publishes the executable itself, before it touches the install folder.
    [string] $StatusLineExe
)

$ErrorActionPreference = 'Stop'

# An install that predates the provenance verifier receives it with its first update: that update runs the already
# installed (older) updater, which calls this script from the new release archive, so the tools are delivered here.
# Only when none are installed; replacing an installed verifier is the new updater's job, and only after it verified.
function Install-VerifierToolsIfMissing([string] $archiveRoot, [string] $toolsRoot) {
    $source = Join-Path $archiveRoot 'tools'
    if (-not (Test-Path -LiteralPath (Join-Path $source 'gh.exe') -PathType Leaf)) { return }
    if (Test-Path -LiteralPath (Join-Path $toolsRoot 'gh.exe') -PathType Leaf) { return }
    $staged = "$toolsRoot.new"
    Remove-Item -LiteralPath $staged, $toolsRoot -Recurse -Force -ErrorAction SilentlyContinue
    if ((Test-Path -LiteralPath $staged) -or (Test-Path -LiteralPath $toolsRoot)) { throw "Could not clear $toolsRoot." }
    Copy-Item -LiteralPath $source -Destination $staged -Recurse
    if (-not (Test-Path -LiteralPath (Join-Path $staged 'gh.exe') -PathType Leaf)) { throw 'The staged verifier tools are incomplete.' }
    Move-Item -LiteralPath $staged -Destination $toolsRoot
}

# Marks an install that was published from a source checkout, so the tray can offer its testing aids (#541). It lives in the
# app folder: the updater replaces that whole folder, and a published-app install (Setup, updater) removes it here. It holds
# no data.
function Set-SourceInstallMarker([string] $installPath) {
    Set-Content -LiteralPath (Join-Path $installPath 'source-install.marker') -Value 'Published from a source checkout by install-task.ps1.'
}
function Remove-SourceInstallMarker([string] $installPath) {
    Remove-Item -LiteralPath (Join-Path $installPath 'source-install.marker') -Force -ErrorAction SilentlyContinue
}

$taskName = 'SessionInsights'
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'apps\backend\src\Web\SessionInsights.Web.csproj'
$dist = Join-Path $repo 'apps\frontend\dist'

if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
    throw "Task '$taskName' already exists. Run scripts\uninstall-task.ps1 -KeepClaudeProtection first (without that switch it also removes the Claude Code deny rules that the dashboard added)."
}

# A leftover Windows service from an earlier install would keep the port and keep serving the old build.
$legacy = Get-Service -Name $taskName -ErrorAction SilentlyContinue
if ($legacy) {
    throw "A legacy Windows service named '$taskName' exists (status: $($legacy.Status)). From an elevated prompt run: sc.exe stop $taskName; sc.exe delete $taskName. Then run this script again."
}

if ($PublishedApp) {
    Remove-SourceInstallMarker $InstallPath
    if (-not (Test-Path (Join-Path $InstallPath 'SessionInsights.Web.exe'))) {
        throw "Published application not found at $InstallPath."
    }

    if (-not (Test-Path (Join-Path $InstallPath 'wwwroot\index.html'))) {
        throw "Published frontend not found in $InstallPath\wwwroot."
    }

}
else {
    # The hook executable comes first: its publish is the step most likely to fail on a machine without the packs or a lock
    # file match, and it changes nothing in $InstallPath. Its path is stamped into the server below (ADR-0028).
    $statusLineTemp = $null
    try {
        if (-not $StatusLineExe) {
            $statusLineTemp = Join-Path ([System.IO.Path]::GetTempPath()) ('si-statusline-' + [guid]::NewGuid().ToString('N'))
            Write-Host 'Publishing the status line executable ...'
            $StatusLineExe = & (Join-Path $PSScriptRoot 'publish-statusline-exe.ps1') -Output $statusLineTemp
        }
        if (-not (Test-Path -LiteralPath $StatusLineExe -PathType Leaf)) { throw "The status line executable was not found at $StatusLineExe." }

        Write-Host "Publishing to $InstallPath ..."
        dotnet publish $project --configuration Release --output $InstallPath --no-self-contained "-p:StatusLineExePath=$StatusLineExe"
        if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }
        Copy-Item -LiteralPath $StatusLineExe -Destination (Join-Path $InstallPath 'SessionInsights.StatusLine.exe') -Force
    }
    finally {
        if ($statusLineTemp) { Remove-Item -LiteralPath $statusLineTemp -Recurse -Force -ErrorAction SilentlyContinue }
    }
    Set-SourceInstallMarker $InstallPath

    if (-not $SkipFrontend) {
        if (-not (Test-Path (Join-Path $dist 'index.html'))) {
            throw "Frontend build not found at $dist. Run 'pnpm build' in apps\frontend, or pass -SkipFrontend."
        }
        $wwwroot = Join-Path $InstallPath 'wwwroot'
        New-Item -ItemType Directory -Force -Path $wwwroot | Out-Null
        Copy-Item -Path (Join-Path $dist '*') -Destination $wwwroot -Recurse -Force
    }
}

$updater = Join-Path $PSScriptRoot 'update-release.ps1'
if ((Test-Path $updater) -and -not $SkipUpdaterCopy) {
    Copy-Item $updater (Join-Path $InstallPath 'update-release.ps1') -Force
}
if ($PublishedApp -and -not $SkipUpdaterCopy) {
    try {
        Install-VerifierToolsIfMissing $repo (Join-Path (Split-Path -Parent $InstallPath) 'tools')
    } catch {
        Write-Warning "Could not install the provenance verifier tools: $($_.Exception.Message)"
    }
}

$exe = Join-Path $InstallPath 'SessionInsights.Web.exe'
$user = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name

# conhost --headless keeps the console app from showing a window.
$action = New-ScheduledTaskAction -Execute "$env:SystemRoot\System32\conhost.exe" -Argument "--headless `"$exe`"" -WorkingDirectory $InstallPath
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew `
    -RestartCount 5 -RestartInterval (New-TimeSpan -Minutes 1)

Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings `
    -Description 'Local dashboard for GitHub Copilot CLI and Claude Code sessions (127.0.0.1:5180).' | Out-Null
Start-ScheduledTask -TaskName $taskName
Write-Host 'Installed and started. Open Session Insights from the Start Menu or the tray icon (source installs: add the tray with scripts\install-tray.ps1).'
