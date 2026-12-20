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
    [switch] $KeepClaudeProtection,
    # For tests only: write the notice of a failed removal to this file instead of showing it.
    [string] $NoticeFile
)

$ErrorActionPreference = 'Stop'
$taskName = 'SessionInsights'

# First, while the exe is certain to exist, so that nothing later in this script can skip it. Whatever goes wrong here
# (the script is missing, does not parse or fails) is logged without a path and never stops the uninstall.
if (-not $KeepClaudeProtection -and $PSCmdlet.ShouldProcess('Claude Code settings', 'Remove the Session Insights deny rules')) {
    $removal = Join-Path $PSScriptRoot 'remove-claude-protection.ps1'
    $removed = $false
    try {
        if (Test-Path -LiteralPath $removal -PathType Leaf) {
            # The removal script always exits 0 and reports its outcome as one line on the pipeline.
            $outcome = @(& $removal -InstallPath $InstallPath) |
                Where-Object { $_ -is [string] -and $_ -like 'ClaudeProtectionRemoval=*' } | Select-Object -Last 1
            $removed = $outcome -eq 'ClaudeProtectionRemoval=ok'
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

    # The uninstall log goes with the data folder moments later (ADR-0004), so a failed removal also gets a notice that the
    # user sees after the uninstall (#453). It is shown by its own process that nobody waits for: this script runs inside
    # the uninstaller, which waits for it and may be silent, so a dialog here must never block it. The notice names no
    # path and no rule text, and leaves no file behind.
    if (-not $removed) {
        $notice = 'While uninstalling, Session Insights could not remove the deny rules it adds to your Claude Code settings ' +
            '(the "Protect Claude Code settings" option on its Settings page). If you turned that option on, remove the three ' +
            'Edit rules yourself: two for the SessionInsights app and tools folders, and one for your Claude Code settings.json. ' +
            'In Claude Code, run /permissions and delete them under Deny, or edit settings.json by hand if Claude Code cannot read it.'
        try {
            if ($NoticeFile) {
                Set-Content -LiteralPath $NoticeFile -Value $notice -ErrorAction Stop
            }
            else {
                # A hidden topmost form owns the box, so it is not left behind other windows. (DefaultDesktopOnly is not used:
                # it gave a box that Windows did not report as a visible window of the process.)
                $show = "Add-Type -AssemblyName System.Windows.Forms; `$owner = New-Object System.Windows.Forms.Form -Property @{ TopMost = `$true }; " +
                    "[void] [System.Windows.Forms.MessageBox]::Show(`$owner, '" + $notice.Replace("'", "''") + "', 'Session Insights', 'OK', 'Warning')"
                $encoded = [Convert]::ToBase64String([System.Text.Encoding]::Unicode.GetBytes($show))
                Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe') -WindowStyle Hidden `
                    -ArgumentList '-NoProfile', '-NonInteractive', '-WindowStyle', 'Hidden', '-EncodedCommand', $encoded -ErrorAction Stop
            }
        }
        catch { }
    }
}

# The tray remembers the last release it told the user about in a per-user registry key (ADR-0024). An uninstall removes it,
# an update or a reinstall (-KeepClaudeProtection) leaves it. Like the removal above it never stops the uninstall: a failure is
# logged without a path or error text. This script, not Setup, does it, so installs that were updated also get it.
if (-not $KeepClaudeProtection -and $PSCmdlet.ShouldProcess('Tray settings', 'Remove the registry key')) {
    $trayKey = 'HKCU:\Software\SessionInsights\Tray'
    try {
        if (Test-Path -LiteralPath $trayKey) {
            Remove-Item -LiteralPath $trayKey -Recurse -Force -ErrorAction Stop
        }
        # The parent key goes only when nothing else is left in it (another feature may keep its own subkeys or values there).
        $parentKey = 'HKCU:\Software\SessionInsights'
        if (Test-Path -LiteralPath $parentKey) {
            $parent = Get-Item -LiteralPath $parentKey -ErrorAction Stop
            if ($parent.SubKeyCount -eq 0 -and $parent.ValueCount -eq 0) {
                Remove-Item -LiteralPath $parentKey -Force -ErrorAction Stop
            }
        }
    }
    catch {
        try {
            Add-Content -LiteralPath (Join-Path (Split-Path -Parent $InstallPath) 'uninstall.log') -ErrorAction Stop `
                -Value ('{0:u} Tray settings: skipped, the registry key could not be removed.' -f (Get-Date))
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

# A source install's marker goes with the install (update.ps1 reinstalls and writes it again).
Remove-Item -LiteralPath (Join-Path $InstallPath 'source-install.marker') -Force -ErrorAction SilentlyContinue

# The Start Menu launcher, SessionInsights.exe, can wait for the server for minutes with its image inside the app folder
# that is about to be removed. The image path decides, never the process name alone.
function Get-StartMenuExeProcess([string] $Folder) {
    $exe = Join-Path $Folder 'SessionInsights.exe'
    return @(Get-Process -Name 'SessionInsights' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })
}

Get-StartMenuExeProcess $InstallPath |
    ForEach-Object { if ($PSCmdlet.ShouldProcess("PID $($_.Id)", 'Stop launcher process')) { Stop-Process -Id $_.Id -ErrorAction SilentlyContinue } }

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
