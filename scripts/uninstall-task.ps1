<#
.SYNOPSIS
  Removes the Session Insights and tray Scheduled Tasks and stops the running processes.
.PARAMETER KeepClaudeProtection
  By default this script also removes the deny rules of the "Protect Claude Code settings" opt-in from the user's Claude
  Code settings, because the uninstaller of an installed copy runs it with no switch: Setup records that command at install
  time and the tray updater never refreshes it. Every caller that is not an uninstall (an update, a reinstall over an
  existing install) passes this switch, to leave the user's rules alone.
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string] $InstallPath = (Join-Path $env:LOCALAPPDATA 'SessionInsights\app'),
    [switch] $KeepClaudeProtection
)

$ErrorActionPreference = 'Stop'
$taskName = 'SessionInsights'

# First, while the exe is certain to exist, so that nothing later in this script can skip it. Whatever goes wrong here
# (the script is missing, does not parse or fails) is logged without a path and never stops the uninstall.
if (-not $KeepClaudeProtection -and $PSCmdlet.ShouldProcess('Claude Code settings', 'Remove the Session Insights deny rules')) {
    $removal = Join-Path $PSScriptRoot 'remove-claude-protection.ps1'
    try {
        if (Test-Path -LiteralPath $removal -PathType Leaf) {
            & $removal -InstallPath $InstallPath
        }
        else {
            throw 'missing'
        }
    }
    catch {
        $reason = if ($_.Exception.Message -eq 'missing') { 'the removal script is not there' } else { "the removal script failed ($($_.Exception.GetType().Name))" }
        try {
            Add-Content -LiteralPath (Join-Path (Split-Path -Parent $InstallPath) 'uninstall.log') -ErrorAction Stop `
                -Value ('{0:u} Claude Code deny rules: skipped, {1}.' -f (Get-Date), $reason)
        }
        catch { }
    }
}

if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
    if ($PSCmdlet.ShouldProcess($taskName, 'Unregister scheduled task')) {
        Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false
    }
}

$exe = Join-Path $InstallPath 'SessionInsights.Web.exe'
Get-Process -Name 'SessionInsights.Web' -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -eq $exe } |
    ForEach-Object { if ($PSCmdlet.ShouldProcess("PID $($_.Id)", 'Stop process')) { Stop-Process -Id $_.Id } }

$trayTask = 'SessionInsightsTray'
if (Get-ScheduledTask -TaskName $trayTask -ErrorAction SilentlyContinue) {
    if ($PSCmdlet.ShouldProcess($trayTask, 'Unregister scheduled task')) {
        Stop-ScheduledTask -TaskName $trayTask -ErrorAction SilentlyContinue
        Unregister-ScheduledTask -TaskName $trayTask -Confirm:$false
    }
}

# The tray registers a temporary task and a temp copy of the updater for each update it applies.
Get-ScheduledTask -TaskName 'SessionInsightsUpdate-*' -ErrorAction SilentlyContinue | ForEach-Object {
    if ($PSCmdlet.ShouldProcess($_.TaskName, 'Unregister scheduled task')) {
        Stop-ScheduledTask -TaskName $_.TaskName -ErrorAction SilentlyContinue
        Unregister-ScheduledTask -TaskName $_.TaskName -Confirm:$false -ErrorAction SilentlyContinue
    }
}
Get-ChildItem -Path ([System.IO.Path]::GetTempPath()) -Filter 'SessionInsightsUpdate-*.ps1' -File -ErrorAction SilentlyContinue |
    Remove-Item -Force -ErrorAction SilentlyContinue

# Stopping the task does not always end the powershell child that hosts the tray icon.
Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe'" |
    Where-Object { $_.CommandLine -like '*SessionInsights*tray.ps1*' } |
    ForEach-Object { if ($PSCmdlet.ShouldProcess("PID $($_.ProcessId)", 'Stop tray process')) { Stop-Process -Id $_.ProcessId -ErrorAction SilentlyContinue } }

Write-Host "Removed. Data under $env:LOCALAPPDATA\SessionInsights (token, reports) is kept unless you delete that folder."
