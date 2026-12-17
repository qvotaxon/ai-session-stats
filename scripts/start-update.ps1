<#
.SYNOPSIS
  Starts the on-demand updater task for a release, the way the tray does, for the server's "Update to" action (ADR-0024).
.DESCRIPTION
  Validates the release tag, copies the installed updater to the temporary folder, registers the on-demand scheduled task
  SessionInsightsUpdate-<32 hex> as the current user (interactive, limited, never elevated) and starts it. The updater
  itself (update-release.ps1) then verifies provenance, version and archive (ADR-0015, ADR-0019) and replaces the app.
  The server runs this script with an argument list; the install path and the port always come from the server.
  Exit codes: 0 started; 2 refused, the tag or the install path is not acceptable; 3 refused, the installed updater is
  missing; 4 the task could not be created or started. On every non-zero exit nothing is left behind: no task, no copy.
  Messages never name a path.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $ExpectedTag,
    [Parameter(Mandatory)]
    [string] $InstallPath,
    [Parameter(Mandatory)]
    [ValidateRange(1, 65535)]
    [int] $Port,
    # The folder for the copy of the updater. Only the tests change it.
    [Parameter(DontShow)]
    [string] $TempPath = [System.IO.Path]::GetTempPath()
)

$ErrorActionPreference = 'Stop'

if ($ExpectedTag -cnotmatch '^v\d+\.\d+\.\d+\z') {
    Write-Output 'The release tag is not a stable version tag.'
    exit 2
}
# The path goes into a quoted argument of the task: a quote could end the quoting early.
if ($InstallPath.Contains('"')) {
    Write-Output 'The install path is not acceptable.'
    exit 2
}

$updater = Join-Path $InstallPath 'update-release.ps1'
if (-not (Test-Path -LiteralPath $updater -PathType Leaf)) {
    Write-Output 'This installation cannot update itself: the updater is missing.'
    exit 3
}

$updateTaskName = 'SessionInsightsUpdate-' + [guid]::NewGuid().ToString('N')
$tempUpdater = Join-Path $TempPath ('SessionInsightsUpdate-' + [guid]::NewGuid().ToString('N') + '.ps1')
$registered = $false
try {
    Copy-Item $updater $tempUpdater -ErrorAction Stop
    $arguments = "-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$tempUpdater`" -ExpectedTag `"$ExpectedTag`" -InstallPath `"$InstallPath`" -Port $Port -UpdateTaskName `"$updateTaskName`""
    $user = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
    $action = New-ScheduledTaskAction -Execute "$env:SystemRoot\System32\conhost.exe" -Argument "--headless powershell.exe $arguments" -WorkingDirectory $TempPath -ErrorAction Stop
    $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited -ErrorAction Stop
    $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
        -ExecutionTimeLimit ([TimeSpan]::Zero) -ErrorAction Stop
    $registered = $true
    Register-ScheduledTask -TaskName $updateTaskName -Action $action -Principal $principal -Settings $settings -ErrorAction Stop | Out-Null
    Start-ScheduledTask -TaskName $updateTaskName -ErrorAction Stop
} catch {
    # Leave nothing behind: the task (if it was registered) and the copy of the updater.
    if ($registered) { Unregister-ScheduledTask -TaskName $updateTaskName -Confirm:$false -ErrorAction SilentlyContinue }
    Remove-Item -LiteralPath $tempUpdater -Force -ErrorAction SilentlyContinue
    Write-Output 'Could not start the update (Task Scheduler refused it). Nothing was changed.'
    exit 4
}

exit 0
