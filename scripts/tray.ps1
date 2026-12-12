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

# The dashboard route for a page name, or $null. The whole raw value must match the grammar: a closed list of names, or
# session/<id> with <id> a GUID in canonical D form (hex in either case, as the server's session id rule accepts it).
# Names are case-sensitive, nothing is decoded, and the route comes from fixed text, never from the value itself.
function ConvertTo-DashboardRoute([string] $Page) {
    if ($Page -cmatch '^(sessions|settings|changelog|session/[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\z') {
        if ($Page -ceq 'sessions') { return 'sessions' }
        if ($Page -ceq 'settings') { return 'settings' }
        if ($Page -ceq 'changelog') { return 'changelog' }
        return 'sessions/' + $Page.Substring(8)
    }
    return $null
}

# None when nothing listens on 127.0.0.1:<Port>, Installed when only the installed server does, Other otherwise.
# Every failed lookup is Other, never Installed.
function Get-ListenerState([int] $Port, [string] $ServerExe) {
    try {
        $listeners = @(Get-NetTCPConnection -LocalAddress 127.0.0.1 -LocalPort $Port -State Listen -ErrorAction Stop)
    } catch {
        if ($_.CategoryInfo.Category -eq [System.Management.Automation.ErrorCategory]::ObjectNotFound) { return 'None' }
        return 'Other'
    }
    if ($listeners.Count -eq 0) { return 'None' }
    if (Test-InstalledServerListening -Port $Port -ServerExe $ServerExe) { return 'Installed' }
    return 'Other'
}

# The address to open. With the server down, or answered by a process that is not the installed server, it is the
# startup page, without a token.
function Get-LaunchUrl([int] $Port, [string] $Path, [bool] $ServerUp, [string] $StartingPageUri, [string] $Page) {
    $suffix = if ($Path -eq 'changelog') { 'changelog' } else { '' }
    # A -Page decides the route alone: a page outside the shared grammar gives the dashboard root.
    if ($Page) { $suffix = [string] (ConvertTo-DashboardRoute -Page $Page) }
    if (-not $ServerUp -or -not (Test-InstalledServerListening -Port $Port -ServerExe (Join-Path $PSScriptRoot 'SessionInsights.Web.exe'))) {
        $fallback = "$StartingPageUri#port=$Port"
        if ($suffix -ceq 'changelog') { $fallback += '&path=changelog' }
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

# One poll of the server for pending notification incidents (ADR-0022). It asks only the installed server, and only then
# reads the token. The result is $null when it is unknown (another or no listener, no token, a status other than 200, a
# malformed answer, any failure): the caller then removes and clears nothing. Otherwise it is the switch and the validated
# incidents, and an incident with any invalid field is dropped. The token goes into the one request header and nowhere
# else; no request, response or parsed value is logged, passed to a command, or returned except the validated incidents.
function Invoke-NotificationPoll([int] $Port, [string] $ServerExe) {
    if ((Get-ListenerState -Port $Port -ServerExe $ServerExe) -cne 'Installed') { return $null }
    $token = Read-ApiToken
    if (-not $token) { return $null }
    $address = "http://127.0.0.1:$Port/api/v1/notifications/pending"
    try {
        Add-Type -AssemblyName System.Net.Http
        $handler = [System.Net.Http.HttpClientHandler]::new()
        $handler.UseProxy = $false
        $client = [System.Net.Http.HttpClient]::new($handler)
        $client.Timeout = [TimeSpan]::FromSeconds(3)
        $request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Get, $address)
        $response = $null
        try {
            $request.Headers.Add('X-Session-Insights-Token', $token)
            $response = $client.SendAsync($request).Result
            if ([int]$response.StatusCode -ne 200) { return $null }
            $body = $response.Content.ReadAsStringAsync().Result
        } finally {
            $request.Dispose()
            if ($null -ne $response) { $response.Dispose() }
            $client.Dispose()
        }
        $parsed = ConvertFrom-Json -InputObject $body -ErrorAction Stop
        if ($parsed -isnot [pscustomobject] -or $parsed.enabled -isnot [bool] -or $parsed.incidents -isnot [array]) { return $null }
        $incidents = @()
        foreach ($incident in $parsed.incidents) {
            if ($incident -isnot [pscustomobject]) { continue }
            if ($incident.id -isnot [string] -or $incident.id -cnotmatch '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\z') { continue }
            if ($incident.kind -isnot [string] -or @('disk-watcher', 'session-waiting') -cnotcontains $incident.kind) { continue }
            if ($incident.label -isnot [string] -or $incident.label.Length -gt 64 -or $incident.label -cmatch '\p{Cc}') { continue }
            if ($incident.source -isnot [string] -or @('copilot', 'claude') -cnotcontains $incident.source) { continue }
            $route = ConvertTo-DashboardRoute ([string]$incident.page)
            if ($null -eq $route) { continue }
            $incidents += [pscustomobject]@{ Id = $incident.id; Kind = $incident.kind; Label = $incident.label; Source = $incident.source; Page = [string]$incident.page }
        }
    } catch {
        return $null
    }
    return [pscustomobject]@{ Enabled = [bool]$parsed.enabled; Incidents = $incidents }
}

# What the tick keeps of the poll: the session state its runspaces start from (built once), the poll in flight, and the
# answer of the last poll that finished. The answer is $null when it is unknown; it is never an empty list.
$script:pollSessionState = $null
$script:notificationPoll = $null
$script:notificationPollHandle = $null
$script:pollOutcome = $null

# The one place the poll's background PowerShell is created. Its runspace starts from a session state that holds exactly
# the functions Invoke-NotificationPoll reaches, each copied from its single definition above, so no second copy of any of
# them exists and the poll reads the token itself: nothing about the request is passed in, only the port and the server
# path. The session state is built on the first call and reused for every later poll.
function New-PollPowerShell([int] $Port, [string] $ServerExe) {
    if ($null -eq $script:pollSessionState) {
        $state = [System.Management.Automation.Runspaces.InitialSessionState]::CreateDefault()
        $definitions = [ordered]@{
            'Invoke-NotificationPoll' = ${function:Invoke-NotificationPoll}
            'Get-ListenerState' = ${function:Get-ListenerState}
            'Test-InstalledServerListening' = ${function:Test-InstalledServerListening}
            'Read-ApiToken' = ${function:Read-ApiToken}
            'ConvertTo-DashboardRoute' = ${function:ConvertTo-DashboardRoute}
        }
        foreach ($definition in $definitions.GetEnumerator()) {
            $state.Commands.Add([System.Management.Automation.Runspaces.SessionStateFunctionEntry]::new($definition.Key, $definition.Value.ToString()))
        }
        # The runspace stops on an error, so a missing function ends the poll as unknown before anything is sent.
        $state.Variables.Add([System.Management.Automation.Runspaces.SessionStateVariableEntry]::new('ErrorActionPreference', 'Stop', $null))
        $script:pollSessionState = $state
    }
    return [powershell]::Create($script:pollSessionState).AddCommand('Invoke-NotificationPoll').AddParameter('Port', $Port).AddParameter('ServerExe', $ServerExe)
}

# Starts a poll in the background unless one is still running, so polls never overlap and the UI thread never waits.
# True when a poll was started.
function Start-NotificationPoll([int] $Port, [string] $ServerExe) {
    if ($script:notificationPoll) { return $false }
    try {
        $script:notificationPoll = New-PollPowerShell -Port $Port -ServerExe $ServerExe
        $script:notificationPollHandle = $script:notificationPoll.BeginInvoke()
    } catch {
        if ($script:notificationPoll) { $script:notificationPoll.Dispose() }
        $script:notificationPoll = $null
        $script:notificationPollHandle = $null
        return $false
    }
    return $true
}

# Takes the poll once it has finished: frees it and stores its answer. Anything but one well-formed result, from a runspace
# that reported no error, is unknown and stores $null, so nothing that follows may remove or clear a thing on it.
function Complete-NotificationPoll {
    if (-not $script:notificationPoll -or -not $script:notificationPollHandle.IsCompleted) { return }
    $pollOutput = $null
    $hadErrors = $true
    try {
        $pollOutput = $script:notificationPoll.EndInvoke($script:notificationPollHandle)
        $hadErrors = $script:notificationPoll.HadErrors
    } catch {
        $hadErrors = $true
    }
    $script:notificationPoll.Dispose()
    $script:notificationPoll = $null
    $script:notificationPollHandle = $null
    $script:pollOutcome = $null
    $items = @($pollOutput)
    if ($hadErrors -or $items.Count -ne 1) { return }
    $answer = $items[0]
    if ($answer -is [pscustomobject] -and $answer.Enabled -is [bool] -and $answer.Incidents -is [array]) { $script:pollOutcome = $answer }
}

# --- Toast pieces (ADR-0022). Nothing below shows, removes or clears a toast, and nothing below touches the token. ---

# What the tick keeps of the status file: the state last attempted and when. A state is written when it changes and again
# before the server stops trusting the file; a failed attempt waits for the same interval, so a locked file is not hit on
# every tick.
$script:statusLastState = $null
$script:statusLastAttempt = [DateTime]::MinValue

# The toast document for one validated incident of the poll, or $null when any field is outside what the poll accepts.
# It is built node by node through the XML DOM, so no field is ever spliced into markup. The visible text is the project
# label, the source's name and fixed text. The incident id, the kind and the page never appear in it: the page is only the
# click link, built from the value the shared grammar accepted (the same grammar the protocol entry point applies), so it
# has no percent sign, quote, backslash, whitespace or leading dash.
function New-ToastXml($Entry) {
    if ($Entry -isnot [pscustomobject]) { return $null }
    if ($Entry.Id -isnot [string] -or $Entry.Id -cnotmatch '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\z') { return $null }
    if ($Entry.Kind -isnot [string] -or @('disk-watcher', 'session-waiting') -cnotcontains $Entry.Kind) { return $null }
    if ($Entry.Label -isnot [string] -or $Entry.Label.Length -gt 64 -or $Entry.Label -cmatch '\p{Cc}') { return $null }
    if ($Entry.Source -isnot [string]) { return $null }
    $sourceName = $null
    if ($Entry.Source -ceq 'copilot') { $sourceName = 'Copilot' }
    if ($Entry.Source -ceq 'claude') { $sourceName = 'Claude' }
    if ($null -eq $sourceName) { return $null }
    if ($Entry.Page -isnot [string] -or $null -eq (ConvertTo-DashboardRoute -Page $Entry.Page)) { return $null }
    $launch = 'session-insights:open?page=' + $Entry.Page
    try {
        [void][Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime]
        $document = [Windows.Data.Xml.Dom.XmlDocument]::new()
        $toast = $document.CreateElement('toast')
        $toast.SetAttribute('launch', $launch)
        $toast.SetAttribute('activationType', 'protocol')
        [void] $document.AppendChild($toast)
        $visual = $document.CreateElement('visual')
        [void] $toast.AppendChild($visual)
        $binding = $document.CreateElement('binding')
        $binding.SetAttribute('template', 'ToastGeneric')
        [void] $visual.AppendChild($binding)
        foreach ($line in @($Entry.Label, $sourceName, 'Open Session Insights to see why.')) {
            $textElement = $document.CreateElement('text')
            [void] $textElement.AppendChild($document.CreateTextNode($line))
            [void] $binding.AppendChild($textElement)
        }
    } catch {
        return $null
    }
    return $document
}

# The Tag and Group of the toast for one validated incident, or $null. The Tag is the first 16 hex characters of the
# SHA-256 of the incident id, so a repeat replaces the earlier toast and the id itself is never shown; the Group is the
# incident kind, a closed-list value.
function Get-ToastIdentity($Entry) {
    if ($Entry -isnot [pscustomobject]) { return $null }
    if ($Entry.Id -isnot [string] -or $Entry.Id -cnotmatch '^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\z') { return $null }
    if ($Entry.Kind -isnot [string] -or @('disk-watcher', 'session-waiting') -cnotcontains $Entry.Kind) { return $null }
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $digest = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($Entry.Id))
    } finally {
        $sha.Dispose()
    }
    $hex = ($digest | ForEach-Object { $_.ToString('x2') }) -join ''
    return [pscustomobject]@{ Tag = $hex.Substring(0, 16); Group = $Entry.Kind }
}

# The per-user data folder, resolved the way the token file's folder is (the same variable, the same default).
function Get-NotificationDataRoot {
    $root = $env:SessionInsights__DataRoot
    if (-not $root) { $root = Join-Path $env:LOCALAPPDATA 'SessionInsights' }
    return $root
}

# The command of the per-user session-insights: scheme, or $null when the key or the value is missing. Read-only: the key
# is opened with one argument, so not for writing.
function Get-ProtocolCommandValue([string] $ClassesKey = 'Software\Classes') {
    try {
        $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($ClassesKey + '\session-insights\shell\open\command')
        if ($null -eq $key) { return $null }
        try { $commandValue = $key.GetValue('') } finally { $key.Close() }
        if ($commandValue -is [string]) { return $commandValue }
        return $null
    } catch {
        return $null
    }
}

# True only when the scheme's command is exactly the launcher of this folder and the link: "<folder>\SessionInsights.Open.exe" "%1".
# A missing key, another folder, another executable or any other shape is false. Read-only.
function Test-NotificationRegistration([string] $AppFolder, [string] $ClassesKey = 'Software\Classes') {
    if (-not $AppFolder) { return $false }
    $registered = Get-ProtocolCommandValue -ClassesKey $ClassesKey
    if ($registered -isnot [string]) { return $false }
    $expected = '"' + (Join-Path $AppFolder 'SessionInsights.Open.exe') + '" "%1"'
    return ($registered -ieq $expected)
}

# The wire name of a Windows notification setting (ToastNotifier.Setting), or Unknown for anything else.
function ConvertTo-WindowsStateName($Setting) {
    $settingName = if ($null -ne $Setting) { [string] $Setting } else { '' }
    foreach ($known in 'Enabled', 'DisabledForApplication', 'DisabledForUser', 'DisabledByGroupPolicy', 'DisabledByManifest') {
        if ($settingName -ceq $known) { return $known }
    }
    return 'Unknown'
}

# What Windows lets this app do with toasts: NotRegistered when the scheme registration of this folder is absent, else the
# notifier's setting, else Unknown. The Windows Runtime types are the ones Windows PowerShell 5.1 loads by itself; any
# failure, such as an AUMID Windows does not know yet, is Unknown. Read-only.
function Get-WindowsNotificationState([string] $AppFolder, [string] $Aumid, [string] $ClassesKey = 'Software\Classes') {
    try {
        if (-not (Test-NotificationRegistration -AppFolder $AppFolder -ClassesKey $ClassesKey)) { return 'NotRegistered' }
        [void][Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
        $notifier = [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($Aumid)
        return (ConvertTo-WindowsStateName $notifier.get_Setting())
    } catch {
        return 'Unknown'
    }
}

# Writes notifications-state.json in the data folder: exactly {"windowsState":"<State>"} for a State from the closed list the
# server's reader maps, nothing else. The content goes to a temp file in the same folder, then replaces the target in one
# step, so a reader sees the old file or the new one, never a part. Replace is the call that works on Windows PowerShell 5.1
# (Move has no overwrite flag on .NET Framework, so it only creates). True when the file was written; every failure is
# false and silent: nothing is thrown, printed or logged, and the folder is never created.
function Write-NotificationStateFile([string] $State, [string] $DataRoot) {
    if (@('Unknown', 'Enabled', 'DisabledForApplication', 'DisabledForUser', 'DisabledByGroupPolicy', 'DisabledByManifest', 'NotRegistered') -cnotcontains $State) { return $false }
    if (-not $DataRoot -or -not [System.IO.Directory]::Exists($DataRoot)) { return $false }
    $target = Join-Path $DataRoot 'notifications-state.json'
    $temp = Join-Path $DataRoot ('notifications-state.' + [guid]::NewGuid().ToString('N') + '.tmp')
    try {
        [System.IO.File]::WriteAllText($temp, '{"windowsState":"' + $State + '"}', [System.Text.UTF8Encoding]::new($false))
        if ([System.IO.File]::Exists($target)) {
            [System.IO.File]::Replace($temp, $target, [NullString]::Value)
        } else {
            [System.IO.File]::Move($temp, $target)
        }
        return $true
    } catch {
        return $false
    } finally {
        try { if ([System.IO.File]::Exists($temp)) { [System.IO.File]::Delete($temp) } } catch { }
    }
}

# True when the status file should be written now: the state changed, or the last attempt is 30 s old (the server trusts the
# file for 60 s), or the clock went backwards.
function Test-StatusWriteDue([string] $State, $LastState, [DateTime] $LastAttempt, [DateTime] $Now) {
    if ($null -eq $LastState -or $State -cne $LastState) { return $true }
    $age = ($Now - $LastAttempt).TotalSeconds
    return ($age -ge 30 -or $age -lt 0)
}

# Writes the status file when it is due and remembers the attempt, so the tick can call it every time. Never throws.
function Update-NotificationStatus([string] $State, [DateTime] $Now = [DateTime]::UtcNow) {
    try {
        if (-not (Test-StatusWriteDue -State $State -LastState $script:statusLastState -LastAttempt $script:statusLastAttempt -Now $Now)) { return }
        $script:statusLastState = $State
        $script:statusLastAttempt = $Now
        [void] (Write-NotificationStateFile -State $State -DataRoot (Get-NotificationDataRoot))
    } catch { }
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

$script:updateCheckScript = {
    param($port)
    $ErrorActionPreference = 'Stop'
    $current = Invoke-RestMethod -Uri "http://127.0.0.1:$port/version" -TimeoutSec 5
    if ($current.version -notmatch '^\d+\.\d+\.\d+(-preview)?$') {
        throw 'The installed application returned an invalid version.'
    }

    $result = [pscustomobject]@{
        CurrentVersion = $current.version
        LatestVersion = $null
        LatestTag = $null
        Available = $false
        CheckError = $null
    }
    try {
        $release = Invoke-RestMethod -Uri 'https://api.github.com/repos/qvotaxon/ai-session-stats/releases/latest' `
            -Headers @{ 'User-Agent' = 'SessionInsightsTray'; 'Cache-Control' = 'no-cache' } -TimeoutSec 15
        $tag = [string]$release.tag_name
        if ($release.prerelease -or $release.draft -or $tag -notmatch '^v\d+\.\d+\.\d+$') {
            throw 'GitHub did not return a supported stable release.'
        }

        $isPreview = $current.version.EndsWith('-preview')
        $currentVersion = [version]($current.version -replace '-preview$', '')
        $latestVersion = [version]$tag.Substring(1)
        $available = $latestVersion -gt $currentVersion -or ($isPreview -and $latestVersion -eq $currentVersion)
        if ($available) {
            $assetNames = @($release.assets | Where-Object { $_.state -eq 'uploaded' } | ForEach-Object { $_.name })
            if ('SessionInsights-win-x64.zip' -notin $assetNames -or
                'SessionInsights-win-x64.zip.sha256' -notin $assetNames -or
                'SessionInsights-win-x64.zip.sigstore.json' -notin $assetNames) {
                throw 'The latest release is not ready for update yet. Try again later.'
            }
        }
        $result.LatestVersion = $latestVersion.ToString(3)
        $result.LatestTag = $tag
        $result.Available = $available
    } catch {
        $result.CheckError = $_.Exception.GetBaseException().Message
        if ($_.ErrorDetails.Message -match 'API rate limit exceeded') {
            $result.CheckError = 'GitHub API rate limit reached. Try again after the rate limit resets.'
        }
    }
    return $result
}
$script:updateCheck = $null
$script:updateCheckHandle = $null
$script:startUpdateCheck = {
    if ($script:updateCheck) { return }
    $script:checkForUpdates.Enabled = $false
    $script:versionItem.Text = 'Installed version: checking...'
    $script:updateCheck = [powershell]::Create().AddScript($script:updateCheckScript).AddArgument($Port)
    $script:updateCheckHandle = $script:updateCheck.BeginInvoke()
}

$checkForUpdates.add_Click({
    $script:checkRequested = $true
    & $script:startUpdateCheck
})
$updateAvailable.add_Click({
    $tag = $script:latestTag
    if (-not $tag -or $tag -notmatch '^v\d+\.\d+\.\d+$') { return }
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
        # A healthy probe starts the notification poll (it skips itself while one is running).
        if ($up) { [void] (Start-NotificationPoll -Port $Port -ServerExe (Join-Path $PSScriptRoot 'SessionInsights.Web.exe')) }
    }
    Complete-NotificationPoll

    if ($script:updateCheck -and $script:updateCheckHandle.IsCompleted) {
        try {
            $result = $script:updateCheck.EndInvoke($script:updateCheckHandle) | Select-Object -First 1
            $script:installedVersion = $result.CurrentVersion
            $script:versionItem.Text = "Installed version: $($result.CurrentVersion)"
            $script:latestTag = $result.LatestTag
            $script:updateAvailable.Text = "Update to $($result.LatestTag)"
            $script:updateAvailable.Visible = [bool]$result.Available
            $script:checkForUpdates.ToolTipText = [string]$result.CheckError
            if ($result.CheckError) {
                if ($script:checkRequested) {
                    $notify.ShowBalloonTip(5000, 'Session Insights', "Could not check for updates: $($result.CheckError)", [System.Windows.Forms.ToolTipIcon]::Error)
                }
            } elseif ($result.Available -and $script:checkRequested) {
                $notify.ShowBalloonTip(5000, 'Session Insights', "Update available: $($result.LatestTag)", [System.Windows.Forms.ToolTipIcon]::Info)
            } elseif (-not $result.Available -and $script:checkRequested) {
                $notify.ShowBalloonTip(3000, 'Session Insights', 'You are up to date.', [System.Windows.Forms.ToolTipIcon]::Info)
            }
        } catch {
            $script:versionItem.Text = if ($script:installedVersion) {
                "Installed version: $($script:installedVersion) (server unavailable)"
            } else {
                'Installed version: unavailable'
            }
            $script:updateAvailable.Visible = $false
            if ($script:checkRequested) {
                $notify.ShowBalloonTip(5000, 'Session Insights', "Could not check for updates: $($_.Exception.GetBaseException().Message)", [System.Windows.Forms.ToolTipIcon]::Error)
            }
        } finally {
            $script:updateCheck.Dispose()
            $script:updateCheck = $null
            $script:checkForUpdates.Enabled = $true
            $script:checkRequested = $false
        }
    }
})

$timer.add_Tick($startProbe)
$updateCheckTimer = New-Object System.Windows.Forms.Timer
$updateCheckTimer.Interval = 14400000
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
if ($script:notificationPoll) { $script:notificationPoll.Dispose() }
if ($script:updateCheck) { $script:updateCheck.Dispose() }
$notify.Dispose()
