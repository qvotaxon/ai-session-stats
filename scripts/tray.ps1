<#
.SYNOPSIS
  Tray icon for Session Insights: click to open the dashboard, right-click for changelog / restart / quit (which also stops the server).
#>
[CmdletBinding()]
param(
    [int] $Port = 5180,
    [string] $TaskName = 'SessionInsights'
)

Add-Type -AssemblyName System.Windows.Forms, System.Drawing

$startingPageUri = ([System.Uri](Join-Path $PSScriptRoot 'wwwroot\starting.html')).AbsoluteUri
# The last probe result; the open actions use it to choose between the dashboard and the startup page.
$script:serverUp = $false

# Reads the token from the user's token file; $null when it is missing or not a token.
function Read-ApiToken {
    $root = $env:SessionInsights__DataRoot
    if (-not $root) { $root = Join-Path $env:LOCALAPPDATA 'SessionInsights' }
    try {
        $token = [System.IO.File]::ReadAllText((Join-Path $root 'token')).Trim()
    } catch {
        return $null
    }
    if ($token -cmatch '^[A-Za-z0-9_-]{43}$') { return $token }
    return $null
}

# True only when every process listening on 127.0.0.1:<Port> is the installed server executable.
# Anything else (no listener, another path, a path that cannot be read, a failed lookup) is false.
function Test-InstalledServerListening([int] $Port, [string] $ServerExe) {
    try {
        $listeners = @(Get-NetTCPConnection -LocalAddress 127.0.0.1 -LocalPort $Port -State Listen -ErrorAction Stop)
        if ($listeners.Count -eq 0) { return $false }
        foreach ($listener in $listeners) {
            $path = (Get-Process -Id $listener.OwningProcess -ErrorAction Stop).Path
            if (-not $path -or $path -ine $ServerExe) { return $false }
        }
        return $true
    } catch {
        return $false
    }
}

# The address to open. With the server down, or answered by a process that is not the installed server, it is the
# startup page, without a token.
function Get-LaunchUrl([int] $Port, [string] $Path, [bool] $ServerUp, [string] $StartingPageUri) {
    $suffix = if ($Path -eq 'changelog') { 'changelog' } else { '' }
    if (-not $ServerUp -or -not (Test-InstalledServerListening -Port $Port -ServerExe (Join-Path $PSScriptRoot 'SessionInsights.Web.exe'))) {
        $fallback = "$StartingPageUri#port=$Port"
        if ($suffix) { $fallback += '&path=changelog' }
        return $fallback
    }
    $url = "http://127.0.0.1:$Port/$suffix"
    $token = Read-ApiToken
    if ($token) { $url += "#token=$token" }
    return $url
}

# Opens the dashboard (or its changelog). The address goes from Get-LaunchUrl's return value straight into the process
# API, never through a command parameter.
function Open-Dashboard([string] $Path) {
    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = Get-LaunchUrl -Port $Port -Path $Path -ServerUp $script:serverUp -StartingPageUri $startingPageUri
    $psi.UseShellExecute = $true
    [void][System.Diagnostics.Process]::Start($psi)
}

# The last release tag the tray told the user about. A public release tag, kept per user in the registry so a restart does
# not tell again; $null when it is missing, invalid or unreadable.
function Get-StoredNoticeTag {
    try {
        $stored = Get-ItemPropertyValue -Path 'HKCU:\Software\SessionInsights\Tray' -Name 'LastNotifiedUpdateTag' -ErrorAction Stop
        if ($stored -is [string] -and $stored -cmatch '^v[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}\z') { return $stored }
    } catch { }
    return $null
}

function Set-StoredNoticeTag([string] $Tag) {
    try {
        New-Item -Path 'HKCU:\Software\SessionInsights\Tray' -Force -ErrorAction Stop | Out-Null
        Set-ItemProperty -Path 'HKCU:\Software\SessionInsights\Tray' -Name 'LastNotifiedUpdateTag' -Value $Tag -Type String -ErrorAction Stop
    } catch { }
}

# Remembers a tag, in memory (the fallback when the registry fails) and in the registry. Only a well-formed tag is kept.
$script:noticeTagInMemory = $null
function Save-NoticeTag([string] $Tag) {
    if ($Tag -cnotmatch '^v[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}\z') { return }
    $script:noticeTagInMemory = $Tag
    Set-StoredNoticeTag $Tag
}

# True when an automatic read found a tag the user has not been told about yet (once per tag, P2).
function Test-NoticeIsNew([string] $Tag) {
    if ($Tag -cnotmatch '^v[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}\z') { return $false }
    if ($script:noticeTagInMemory -ceq $Tag) { return $false }
    return -not ((Get-StoredNoticeTag) -ceq $Tag)
}

# Draws a small bar-chart icon so the tray entry is recognisable without shipping an .ico file.
function New-TrayIcon([System.Drawing.Color] $accent) {
    $bmp = New-Object System.Drawing.Bitmap 32, 32
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 24, 24, 27))), 0, 0, 31, 31)
    $brush = New-Object System.Drawing.SolidBrush $accent
    $g.FillRectangle($brush, 7, 17, 4, 8)
    $g.FillRectangle($brush, 14, 10, 4, 15)
    $g.FillRectangle($brush, 21, 14, 4, 11)
    $g.Dispose()
    $icon = [System.Drawing.Icon]::FromHandle($bmp.GetHicon())
    return $icon
}

$upIcon = New-TrayIcon ([System.Drawing.Color]::FromArgb(255, 96, 165, 250))
$downIcon = New-TrayIcon ([System.Drawing.Color]::FromArgb(255, 239, 68, 68))

$notify = New-Object System.Windows.Forms.NotifyIcon
$notify.Icon = $downIcon
$notify.Text = 'Session Insights'
$notify.Visible = $true

$menu = New-Object System.Windows.Forms.ContextMenuStrip
$menu.ShowItemToolTips = $true
$open = $menu.Items.Add('Open dashboard')
$open.Font = New-Object System.Drawing.Font($open.Font, [System.Drawing.FontStyle]::Bold)
$changelog = $menu.Items.Add('Open changelog')
$restart = $menu.Items.Add('Restart server')
$versionItem = $menu.Items.Add('Installed version: checking...')
$versionItem.Enabled = $false
$checkForUpdates = $menu.Items.Add('Check for updates')
$updateAvailable = $menu.Items.Add('Update available')
$updateAvailable.Visible = $false
$menu.Items.Add('-') | Out-Null
$quit = $menu.Items.Add('Quit Session Insights')
$notify.ContextMenuStrip = $menu

$open.add_Click({ Open-Dashboard })
$changelog.add_Click({ Open-Dashboard -Path 'changelog' })
$notify.add_Click({ if ($_.Button -eq 'Left') { Open-Dashboard } })
$restart.add_Click({
    $script:serverUp = $false
    $notify.Icon = $downIcon
    $notify.Text = 'Session Insights: restarting'
    $script:graceUntil = (Get-Date).AddSeconds(4)
    Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
    Start-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
    # Probe quickly until the server answers again; the tick handler restores the normal interval.
    $timer.Interval = 2000
    & $startProbe
})
$quit.add_Click({
    $notify.Visible = $false
    $timer.Stop()
    Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
    # Stopping the task does not always end the server process, so end it by its path as well.
    $serverExe = Join-Path $PSScriptRoot 'SessionInsights.Web.exe'
    Get-Process -Name 'SessionInsights.Web' -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -eq $serverExe } |
        Stop-Process -Force -ErrorAction SilentlyContinue
    [System.Windows.Forms.Application]::Exit()
})

$timer = New-Object System.Windows.Forms.Timer
$timer.Interval = 15000

# The probe runs in a background runspace so a stalled server never blocks the tray's UI thread.
$probeScript = {
    param($port)
    try {
        (Invoke-WebRequest "http://127.0.0.1:$port/health" -UseBasicParsing -TimeoutSec 3).StatusCode -eq 200
    } catch { $false }
}
$script:probe = $null
$script:probeHandle = $null
$script:graceUntil = [DateTime]::MinValue
$script:latestTag = $null
$script:installedVersion = $null
$script:checkRequested = $false

# Reads the update state from the installed server; the tray never asks GitHub itself (ADR-0024). An automatic run reads
# the side-effect-free GET. A manual run asks the server for a live check through the POST, which needs the client header.
# The answer is checked strictly: anything that is not exactly the documented shape is reported as invalid, and
# `available` is only believed when the answer names the same installed version as /version.
$script:updateCheckScript = {
    param($port, $manual)
    $ErrorActionPreference = 'Stop'
    $current = Invoke-RestMethod -Uri "http://127.0.0.1:$port/version" -TimeoutSec 5
    if ($current.version -notmatch '^[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}(-preview)?$') {
        throw 'The installed application returned an invalid version.'
    }

    $result = [pscustomobject]@{
        CurrentVersion = $current.version
        LatestVersion = $null
        LatestTag = $null
        Available = $false
        CheckError = $null
        Fresh = $true
    }
    if ($manual) {
        $status = Invoke-RestMethod -Method Post -Uri "http://127.0.0.1:$port/update-status/check" `
            -Headers @{ 'X-Session-Insights-Client' = 'tray' } -TimeoutSec 25
    } else {
        $status = Invoke-RestMethod -Uri "http://127.0.0.1:$port/update-status" -TimeoutSec 5
    }

    $errorTexts = @{
        'none' = $null
        'not-checked' = 'The server has not checked for updates yet. Try again in a moment.'
        'rate-limited' = 'GitHub API rate limit reached. Try again after the rate limit resets.'
        'not-ready' = 'The latest release is not ready for update yet. Try again later.'
        'unreachable' = 'GitHub could not be reached. Try again later.'
        'invalid-release' = 'GitHub did not return a supported stable release.'
        'source-install' = 'This installation cannot check for updates. Install a release build first.'
    }
    $tagText = if ($null -ne $status) { $status.latestTag } else { $null }
    $versionText = if ($null -ne $status) { $status.latestVersion } else { $null }
    $valid = $null -ne $status -and
        $status.currentVersion -is [string] -and $status.currentVersion -ceq $current.version -and
        $status.available -is [bool] -and
        $status.error -is [string] -and $errorTexts.ContainsKey($status.error) -and
        ($null -eq $tagText -or ($tagText -is [string] -and $tagText -cmatch '^v[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}\z')) -and
        ($null -eq $versionText -or ($versionText -is [string] -and $versionText -cmatch '^[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}\z')) -and
        (($null -eq $tagText) -eq ($null -eq $versionText)) -and
        ($null -eq $tagText -or $tagText -ceq ('v' + $versionText)) -and
        (-not $status.available -or $null -ne $tagText) -and
        (-not $manual -or $status.fresh -is [bool])
    if (-not $valid) {
        $result.CheckError = 'The installed application returned an invalid update status.'
        return $result
    }

    $result.LatestVersion = $versionText
    $result.LatestTag = $tagText
    $result.Available = $status.available
    $result.CheckError = $errorTexts[$status.error]
    if ($manual) { $result.Fresh = $status.fresh }
    return $result
}
$script:updateCheck = $null
$script:updateCheckHandle = $null
$script:updateCheckManual = $false
$script:beginUpdateCheck = {
    param($manual)
    if ($script:updateCheck) { return }
    if ($manual) {
        $script:checkForUpdates.Enabled = $false
        $script:versionItem.Text = 'Installed version: checking...'
    }
    $script:updateCheckManual = [bool]$manual
    $script:updateCheck = [powershell]::Create().AddScript($script:updateCheckScript).AddArgument($Port).AddArgument([bool]$manual)
    $script:updateCheckHandle = $script:updateCheck.BeginInvoke()
}
# The timer and the startup read are automatic: they leave the menu text and "Check for updates" alone.
$script:startUpdateCheck = { & $script:beginUpdateCheck $false }

$checkForUpdates.add_Click({
    # A click while an automatic read runs is remembered, and the live check starts when that read ends.
    $script:checkRequested = $true
    & $script:beginUpdateCheck $true
})
$updateAvailable.add_Click({
    $tag = $script:latestTag
    if (-not $tag -or $tag -notmatch '^v[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}$') { return }
    $updater = Join-Path $PSScriptRoot 'update-release.ps1'
    if (-not (Test-Path $updater)) {
        $notify.ShowBalloonTip(5000, 'Session Insights', 'This installation cannot update itself. Install a release build first.', [System.Windows.Forms.ToolTipIcon]::Error)
        return
    }

    $updateTaskName = 'SessionInsightsUpdate-' + [guid]::NewGuid().ToString('N')
    try {
        $tempUpdater = Join-Path ([System.IO.Path]::GetTempPath()) ('SessionInsightsUpdate-' + [guid]::NewGuid().ToString('N') + '.ps1')
        Copy-Item $updater $tempUpdater -ErrorAction Stop
        $appPath = $PSScriptRoot
        $arguments = "-NoProfile -STA -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$tempUpdater`" -ExpectedTag `"$tag`" -InstallPath `"$appPath`" -Port $Port -UpdateTaskName `"$updateTaskName`""
        $user = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
        $action = New-ScheduledTaskAction -Execute "$env:SystemRoot\System32\conhost.exe" -Argument "--headless powershell.exe $arguments" -WorkingDirectory ([System.IO.Path]::GetTempPath()) -ErrorAction Stop
        $principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited -ErrorAction Stop
        $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
            -ExecutionTimeLimit ([TimeSpan]::Zero) -ErrorAction Stop
        Register-ScheduledTask -TaskName $updateTaskName -Action $action -Principal $principal -Settings $settings -ErrorAction Stop | Out-Null
        $notify.Visible = $false
        Start-ScheduledTask -TaskName $updateTaskName -ErrorAction Stop
    } catch {
        $notify.Visible = $true
        $notify.ShowBalloonTip(5000, 'Session Insights', "Could not start the update: $($_.Exception.Message)", [System.Windows.Forms.ToolTipIcon]::Error)
    }
})

$startProbe = {
    if ($script:probe) { return }
    $script:probe = [powershell]::Create().AddScript($probeScript).AddArgument($Port)
    $script:probeHandle = $script:probe.BeginInvoke()
}

$pollTimer = New-Object System.Windows.Forms.Timer
$pollTimer.Interval = 250
$pollTimer.add_Tick({
    if ($script:probe -and $script:probeHandle.IsCompleted) {
        try { $up = [bool]($script:probe.EndInvoke($script:probeHandle) | Select-Object -First 1) } catch { $up = $false }
        $script:probe.Dispose()
        $script:probe = $null
        $script:serverUp = $up
        if ((Get-Date) -ge $script:graceUntil) {
            if ($up) { $timer.Interval = 15000 }
            $notify.Icon = if ($up) { $upIcon } else { $downIcon }
            $notify.Text = if ($up) { 'Session Insights: running' } else { 'Session Insights: not running' }
        }
    }

    if ($script:updateCheck -and $script:updateCheckHandle.IsCompleted) {
        $manual = $script:updateCheckManual
        try {
            $result = $script:updateCheck.EndInvoke($script:updateCheckHandle) | Select-Object -First 1
            # An update answer counts only when the process on the port is the installed server (criterion 25): a squatter
            # must not cause a notification or a stored tag.
            if ($result.Available -and -not (Test-InstalledServerListening -Port $Port -ServerExe (Join-Path $PSScriptRoot 'SessionInsights.Web.exe'))) {
                $result.Available = $false
                $result.LatestTag = $null
                $result.LatestVersion = $null
                $result.CheckError = 'The update status did not come from the installed server.'
            }
            $script:installedVersion = $result.CurrentVersion
            $script:versionItem.Text = "Installed version: $($result.CurrentVersion)"
            $script:latestTag = $result.LatestTag
            $script:updateAvailable.Text = "Update to $($result.LatestTag)"
            $script:updateAvailable.Visible = [bool]$result.Available
            $script:checkForUpdates.ToolTipText = [string]$result.CheckError
            $cached = if ($manual -and -not $result.Fresh) { ' (checked less than 15 minutes ago)' } else { '' }
            if ($result.CheckError) {
                if ($manual) {
                    $notify.ShowBalloonTip(5000, 'Session Insights', "Could not check for updates: $($result.CheckError)", [System.Windows.Forms.ToolTipIcon]::Error)
                }
            } elseif ($result.Available) {
                # A manual check always tells, and remembers the tag so no automatic notice for it follows. An automatic
                # read tells once per tag.
                if ($manual -or (Test-NoticeIsNew $result.LatestTag)) {
                    $notify.ShowBalloonTip(5000, 'Session Insights', "Update available: $($result.LatestTag)$cached", [System.Windows.Forms.ToolTipIcon]::Info)
                    Save-NoticeTag $result.LatestTag
                }
            } elseif ($manual) {
                $notify.ShowBalloonTip(3000, 'Session Insights', "You are up to date.$cached", [System.Windows.Forms.ToolTipIcon]::Info)
            }
        } catch {
            $script:versionItem.Text = if ($script:installedVersion) {
                "Installed version: $($script:installedVersion) (server unavailable)"
            } else {
                'Installed version: unavailable'
            }
            $script:updateAvailable.Visible = $false
            if ($manual) {
                $notify.ShowBalloonTip(5000, 'Session Insights', "Could not check for updates: $($_.Exception.GetBaseException().Message)", [System.Windows.Forms.ToolTipIcon]::Error)
            }
        } finally {
            $script:updateCheck.Dispose()
            $script:updateCheck = $null
            $script:checkForUpdates.Enabled = $true
            if ($manual) {
                $script:checkRequested = $false
            } elseif ($script:checkRequested) {
                # The user clicked "Check for updates" while an automatic read ran: do the live check now.
                & $script:beginUpdateCheck $true
            }
        }
    }
})

$timer.add_Tick($startProbe)
$updateCheckTimer = New-Object System.Windows.Forms.Timer
# Every 15 minutes the tray reads the server, which does the GitHub check itself; the read is local and has no side effects.
$updateCheckTimer.Interval = 900000
$updateCheckTimer.add_Tick($script:startUpdateCheck)
$updateCheckTimer.Start()
$timer.Start()
$pollTimer.Start()
& $startProbe
& $script:startUpdateCheck

[System.Windows.Forms.Application]::Run()
$timer.Dispose()
$pollTimer.Dispose()
$updateCheckTimer.Dispose()
if ($script:probe) { $script:probe.Dispose() }
if ($script:updateCheck) { $script:updateCheck.Dispose() }
$notify.Dispose()
