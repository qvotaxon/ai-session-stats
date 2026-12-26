<#
.SYNOPSIS
  Tray icon for Session Insights: click to open the dashboard, right-click for changelog / restart / quit (which also stops the server).
#>
[CmdletBinding()]
param(
    [int] $Port = 5180,
    [string] $TaskName = 'SessionInsights',
    [switch] $ClearNotifications
)

Add-Type -AssemblyName System.Windows.Forms, System.Drawing

$startingPageUri = ([System.Uri](Join-Path $PSScriptRoot 'wwwroot\starting.html')).AbsoluteUri
# The last probe result; the open actions use it to choose between the dashboard and the startup page.
$script:serverUp = $false
# A click that finds the server down arms one pending open: {Path, Deadline}. It ends after this many seconds, which is
# earlier than the startup page gives up.
$script:pendingOpen = $null
$script:pendingOpenSeconds = 180
# While another program listens on the port next to the installed server, notifications and update notices pause. The tray
# says so once per appearance, checking at most every 5 minutes after a probe that answered.
$script:foreignCheckDue = [DateTime]::MinValue
$script:foreignNoticeShown = $false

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

# True only when every listener on <Port>, on any address and in either address family, is the installed server
# executable on 127.0.0.1. Anything else (no listener, a listener on another address, another path, a path that cannot
# be read, a failed lookup) is false.
function Test-InstalledServerListening([int] $Port, [string] $ServerExe) {
    try {
        $listeners = @(Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction Stop)
        if ($listeners.Count -eq 0) { return $false }
        foreach ($listener in $listeners) {
            if ($listener.LocalAddress -cne '127.0.0.1') { return $false }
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

# None when nothing listens on <Port> at any address, Installed when only the installed server does (on 127.0.0.1), Other
# otherwise. Every failed lookup is Other, never Installed.
function Get-ListenerState([int] $Port, [string] $ServerExe) {
    try {
        $listeners = @(Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction Stop)
    } catch {
        if ($_.CategoryInfo.Category -eq [System.Management.Automation.ErrorCategory]::ObjectNotFound) { return 'None' }
        return 'Other'
    }
    if ($listeners.Count -eq 0) { return 'None' }
    if (Test-InstalledServerListening -Port $Port -ServerExe $ServerExe) { return 'Installed' }
    return 'Other'
}

# The address to open: the dashboard with the token when the installed server is up and listening; the token-free startup
# page when nothing listens or the server is not up. While another process listens on the port it opens nothing: it
# throws SessionInsights.AnotherListener. With -NoStartupPage it raises SessionInsights.NotReady (its error id
# starts with that name) where it would return the startup page, so a caller that is already waiting never opens a second one.
function Get-LaunchUrl([int] $Port, [string] $Path, [bool] $ServerUp, [string] $StartingPageUri, [string] $Page, [switch] $NoStartupPage) {
    $suffix = if ($Path -eq 'changelog') { 'changelog' } else { '' }
    # A -Page decides the route alone: a page outside the shared grammar gives the dashboard root.
    if ($Page) { $suffix = [string] (ConvertTo-DashboardRoute -Page $Page) }
    if (-not $ServerUp -or -not (Test-InstalledServerListening -Port $Port -ServerExe (Join-Path $PSScriptRoot 'SessionInsights.Web.exe'))) {
        if ((Get-ListenerState -Port $Port -ServerExe (Join-Path $PSScriptRoot 'SessionInsights.Web.exe')) -ceq 'Other') { throw 'SessionInsights.AnotherListener' }
        if ($NoStartupPage) { Write-Error -Message 'The server is not ready.' -ErrorId 'SessionInsights.NotReady' -ErrorAction Stop }
        $fallback = "$StartingPageUri#port=$Port"
        if ($suffix -ceq 'changelog') { $fallback += '&path=changelog' }
        return $fallback
    }
    $url = "http://127.0.0.1:$Port/$suffix"
    $token = Read-ApiToken
    if ($token) { $url += "#token=$token" }
    return $url
}

# What the tray does with the listener state after an answered probe: show (another program is listening and the notice is
# not shown yet), reset (the port is clean again, so the next appearance shows it again) or none.
function Get-ForeignListenerNotice([string] $State, [bool] $Shown) {
    if ($State -ceq 'Other' -and -not $Shown) { return 'show' }
    if ($State -ceq 'Installed' -or $State -ceq 'None') { return 'reset' }
    return 'none'
}

# What the tick does with a pending open: none (nothing pending), wait (the server has not answered), try (it answered:
# open now) or expire (the deadline passed, also when the server answers).
# Another program on the port pauses notifications and update notices: say so once per appearance, checked at most every 5 minutes.
function Update-ForeignListenerNotice([DateTime] $Now) {
    if ($Now -lt $script:foreignCheckDue) { return }
    $script:foreignCheckDue = $Now.AddMinutes(5)
    $foreignNotice = Get-ForeignListenerNotice -State (Get-ListenerState -Port $Port -ServerExe (Join-Path $PSScriptRoot 'SessionInsights.Web.exe')) -Shown $script:foreignNoticeShown
    if ($foreignNotice -ceq 'show') {
        $script:foreignNoticeShown = $true
        $notify.ShowBalloonTip(5000, 'Session Insights', "Notifications and update notices paused. Another program is using port $Port, or Session Insights cannot check which program it is. They resume when this clears.", [System.Windows.Forms.ToolTipIcon]::Warning)
    } elseif ($foreignNotice -ceq 'reset') {
        $script:foreignNoticeShown = $false
    }
}

function Get-PendingOpenStep([DateTime] $Now, [DateTime] $Deadline, [bool] $Up, [bool] $HasPending) {
    if (-not $HasPending) { return 'none' }
    if ($Now -ge $Deadline) { return 'expire' }
    if ($Up) { return 'try' }
    return 'wait'
}

# Opens the dashboard (or its changelog). The address goes from Get-LaunchUrl's return value straight into the process
# API, never through a command parameter. A click while the server is down opens the startup page and arms a pending
# open; the tick then calls this with -Pending once the server answers, and that call never opens a startup page.
function Open-Dashboard([string] $Path, [switch] $Pending) {
    $wasUp = $script:serverUp
    try {
        $psi = [System.Diagnostics.ProcessStartInfo]::new()
        $psi.FileName = Get-LaunchUrl -Port $Port -Path $Path -ServerUp $script:serverUp -StartingPageUri $startingPageUri -NoStartupPage:$Pending
        $psi.UseShellExecute = $true
        [void][System.Diagnostics.Process]::Start($psi)
        $script:pendingOpen = $null
        if (-not $Pending -and -not $wasUp) {
            $script:pendingOpen = @{ Path = $Path; Deadline = (Get-Date).AddSeconds($script:pendingOpenSeconds) }
            $timer.Interval = 2000
        }
    } catch {
        if ($_.FullyQualifiedErrorId -ceq 'SessionInsights.AnotherListener') {
            $script:pendingOpen = $null
            $notify.ShowBalloonTip(5000, 'Session Insights', "Dashboard not opened. Another program is using port $Port, or Session Insights cannot check which program it is. Close that program and try again.", [System.Windows.Forms.ToolTipIcon]::Warning)
        } elseif ($_.FullyQualifiedErrorId -clike 'SessionInsights.NotReady,*') {
            # The server answered but nothing listens yet: keep waiting.
            $script:pendingOpen = $script:pendingOpen
        } else {
            throw
        }
    }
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
        $handler.AllowAutoRedirect = $false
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

# --- Toast pieces (ADR-0022). The Windows Runtime calls that show, remove and clear a toast sit in small named functions
# below (Invoke-ToastShow, Invoke-ToastRemove, Invoke-ToastClear); the decisions around them are plain functions. Nothing
# below touches the token. ---

# The application id Windows knows this app's Start menu shortcut by; Setup gives the shortcut the same id.
$script:toastAumid = 'SessionInsights.Desktop'

# What the tick keeps of the toasts: the Tag and Group of every toast this tray run showed for an incident that is still
# listed, and the switch as the last successful poll reported it ($null until one did). Nothing is stored on disk: after a
# restart a still-open incident is shown again, and the new toast replaces the old one by its Tag.
$script:toastShown = @{}
$script:toastLastEnabled = $null

# What the tick keeps of the status file: the state last attempted and when. A state is written when it changes and again
# before the server stops trusting the file; a failed attempt waits for the same interval, so a locked file is not hit on
# every tick.
$script:statusLastState = $null
$script:statusLastAttempt = [DateTime]::MinValue

# The toast document for one validated incident of the poll, or $null when any field is outside what the poll accepts.
# It is built node by node through the XML DOM, so no field is ever spliced into markup. The visible text is the project
# label, the source's name and fixed text. The incident id, the kind and the page never appear in it: the page is only the
# click link, built from the value the shared grammar accepted (the same grammar the launcher executable applies), so it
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

# The Windows notification for a toast document, with the Tag and Group that make a repeat replace the earlier toast, and
# expiring on reboot. $null when Windows will not take the document or the values. It shows nothing.
function New-ToastNotification($Xml, [string] $Tag, [string] $Group) {
    try {
        $notification = [Windows.UI.Notifications.ToastNotification, Windows.UI.Notifications, ContentType = WindowsRuntime]::new($Xml)
        $notification.Tag = $Tag
        $notification.Group = $Group
        $notification.ExpiresOnReboot = $true
        return $notification
    } catch {
        return $null
    }
}

# Shows one toast. True when Windows took it, false on any failure; it never throws and never logs.
function Invoke-ToastShow($Xml, [string] $Tag, [string] $Group, [string] $Aumid) {
    try {
        $notification = New-ToastNotification -Xml $Xml -Tag $Tag -Group $Group
        if ($null -eq $notification) { return $false }
        [void][Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
        [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($Aumid).Show($notification)
        return $true
    } catch {
        return $false
    }
}

# Removes one toast of this application from the notification history by its Tag and Group. True when Windows accepted the
# call, false on any failure; it never throws.
function Invoke-ToastRemove([string] $Tag, [string] $Group, [string] $Aumid) {
    try {
        [void][Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
        [Windows.UI.Notifications.ToastNotificationManager]::History.Remove($Tag, $Group, $Aumid)
        return $true
    } catch {
        return $false
    }
}

# Clears every toast of this application from the notification history. True when Windows accepted the call, false on any
# failure; it never throws.
function Invoke-ToastClear([string] $Aumid) {
    try {
        [void][Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
        [Windows.UI.Notifications.ToastNotificationManager]::History.Clear($Aumid)
        return $true
    } catch {
        return $false
    }
}

# What to do with the toasts for one poll answer, from the answer, the toasts this run showed (Tag to Group) and the switch
# as the last successful poll reported it. Pure: it reads its arguments only. An unknown answer ($null or anything that is
# not a switch with a list) plans nothing, so nothing is removed or cleared on it. With the switch on, an incident not yet
# shown is shown, and a shown incident the answer no longer lists is removed. With the switch off nothing is shown, and the
# toasts are cleared once, when the switch was last reported on.
function Get-ToastPlan($Outcome, $Shown, $LastEnabled) {
    $plan = [pscustomobject]@{ Show = @(); Remove = @(); Clear = $false }
    if ($Outcome -isnot [pscustomobject] -or $Outcome.Enabled -isnot [bool] -or $Outcome.Incidents -isnot [array]) { return $plan }
    if (-not $Outcome.Enabled) {
        $plan.Clear = ($LastEnabled -is [bool] -and $LastEnabled)
        return $plan
    }
    $listed = @{}
    foreach ($entry in $Outcome.Incidents) {
        $identity = Get-ToastIdentity $entry
        if ($null -eq $identity -or $listed.ContainsKey($identity.Tag)) { continue }
        $listed[$identity.Tag] = $identity.Group
        if (-not $Shown.ContainsKey($identity.Tag)) {
            $plan.Show += [pscustomobject]@{ Entry = $entry; Tag = $identity.Tag; Group = $identity.Group }
        }
    }
    foreach ($shownTag in @($Shown.Keys)) {
        if (-not $listed.ContainsKey($shownTag)) {
            $plan.Remove += [pscustomobject]@{ Tag = $shownTag; Group = $Shown[$shownTag] }
        }
    }
    return $plan
}

# Applies one poll answer to the toasts. Unknown ($null) or no registration changes nothing. Each Windows call is guarded on
# its own, so a failure never reaches the tick and never stops the next call; a show or remove that failed is not counted as
# done and is tried again with the next answer, and a failed clear is tried again while the switch stays off.
function Update-Toasts($Outcome, [bool] $Registered) {
    try {
        if ($null -eq $Outcome -or -not $Registered) { return }
        $plan = Get-ToastPlan -Outcome $Outcome -Shown $script:toastShown -LastEnabled $script:toastLastEnabled
        $cleared = $true
        if ($plan.Clear) {
            $cleared = $false
            try {
                if ((Invoke-ToastClear -Aumid $script:toastAumid) -eq $true) {
                    $cleared = $true
                    $script:toastShown = @{}
                }
            } catch { }
        }
        foreach ($gone in @($plan.Remove)) {
            try {
                if ((Invoke-ToastRemove -Tag $gone.Tag -Group $gone.Group -Aumid $script:toastAumid) -eq $true) { $script:toastShown.Remove($gone.Tag) }
            } catch { }
        }
        foreach ($next in @($plan.Show)) {
            try {
                $xml = New-ToastXml $next.Entry
                if ($null -eq $xml) { continue }
                if ((Invoke-ToastShow -Xml $xml -Tag $next.Tag -Group $next.Group -Aumid $script:toastAumid) -eq $true) { $script:toastShown[$next.Tag] = $next.Group }
            } catch { }
        }
        if ($cleared -and $Outcome -is [pscustomobject] -and $Outcome.Enabled -is [bool]) { $script:toastLastEnabled = [bool]$Outcome.Enabled }
    } catch { }
}

# The document of the test toast: fixed text and the settings page link, nothing from the server or from any incident.
# Built node by node, like the incident document, so it has the same shape.
function New-TestToastXml {
    try {
        [void][Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime]
        $document = [Windows.Data.Xml.Dom.XmlDocument]::new()
        $toast = $document.CreateElement('toast')
        $toast.SetAttribute('launch', 'session-insights:open?page=settings')
        $toast.SetAttribute('activationType', 'protocol')
        [void] $document.AppendChild($toast)
        $visual = $document.CreateElement('visual')
        [void] $toast.AppendChild($visual)
        $binding = $document.CreateElement('binding')
        $binding.SetAttribute('template', 'ToastGeneric')
        [void] $visual.AppendChild($binding)
        foreach ($line in @('Test notification', 'Session Insights', 'Click to open the notification settings.')) {
            $textElement = $document.CreateElement('text')
            [void] $textElement.AppendChild($document.CreateTextNode($line))
            [void] $binding.AppendChild($textElement)
        }
    } catch {
        return $null
    }
    return $document
}

# Shows the test toast. It never looks at the poll result or the switch, so it works with the switch off. Shown when Windows
# took it, NotRegistered when the registration is absent (nothing is shown), Failed otherwise.
function Invoke-TestNotification([bool] $Registered) {
    try {
        if (-not $Registered) { return 'NotRegistered' }
        $xml = New-TestToastXml
        if ($null -eq $xml) { return 'Failed' }
        if ((Invoke-ToastShow -Xml $xml -Tag 'test-notification' -Group 'test' -Aumid $script:toastAumid) -eq $true) { return 'Shown' }
        return 'Failed'
    } catch {
        return 'Failed'
    }
}

# A source install is marked by a file that install-task.ps1 writes next to this script when it publishes from a checkout. A
# release install (Setup or the updater) never has it: both end in install-task.ps1 -PublishedApp, which removes it. The file
# holds no data; only its presence counts.
function Test-SourceInstallMarker([string] $AppFolder) {
    return Test-Path -LiteralPath (Join-Path $AppFolder 'source-install.marker') -PathType Leaf
}

# The test item is a testing aid for the notification feature. It is shown in preview builds and in source installs, never in
# a plain x.y.z release. $SourceInstall comes from Test-SourceInstallMarker; a missing answer counts as no.
function Get-TestItemVisibility([string] $Version, $SourceInstall) {
    return [bool] (($SourceInstall -eq $true) -or ($Version -cmatch '-preview\z'))
}

# For the uninstaller: clears this application's toasts and ends, with no tray icon, no timer and no poll. It exits with 0
# whatever Windows answered, so an uninstall never fails on it. The switch name is a permanent contract: an uninstaller of an
# earlier version runs this script from the installed folder.
if ($ClearNotifications) {
    [void] (Invoke-ToastClear -Aumid $script:toastAumid)
    exit 0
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

# Restarts the server behind the scheduled task. Stopping the task ends its conhost but not the server that conhost
# started, so the process is ended too: only the one whose image is <ServerExe>. The task ignores a start while it is
# still Running, so it is started only once the process has exited and the task has left that state. The waits share one
# limit of <TimeoutMs>. Restarted, NotStopped (the server or the task was still there at the limit; nothing is started)
# or NotStarted.
function Restart-ServerTask([string] $TaskName, [string] $ServerExe, [int] $TimeoutMs = 10000) {
    Stop-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue
    $deadline = (Get-Date).AddMilliseconds($TimeoutMs)
    $servers = @(Get-Process -Name 'SessionInsights.Web' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $ServerExe })
    foreach ($server in $servers) {
        try {
            # Kill fails on a process that has just exited by itself; the wait decides.
            try { $server.Kill() } catch { }
            if (-not $server.WaitForExit([int][Math]::Max(0, ($deadline - (Get-Date)).TotalMilliseconds))) { return 'NotStopped' }
        } catch {
            return 'NotStopped'
        }
    }
    while ((Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue).State -eq 'Running') {
        if ((Get-Date) -ge $deadline) { return 'NotStopped' }
        Start-Sleep -Milliseconds 200
    }
    try {
        Start-ScheduledTask -TaskName $TaskName -ErrorAction Stop
    } catch {
        return 'NotStarted'
    }
    return 'Restarted'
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
$testNotification = $menu.Items.Add('Show a test notification')
# Hidden until the version is read; the update check sets it once (see Get-TestItemVisibility).
$testNotification.Visible = $false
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
$testNotification.add_Click({
    $outcome = Invoke-TestNotification -Registered (Test-NotificationRegistration -AppFolder $PSScriptRoot)
    if ($outcome -ceq 'NotRegistered') {
        $notify.ShowBalloonTip(5000, 'Session Insights', 'Notifications are not set up for this installation. Run Setup again to turn them on.', [System.Windows.Forms.ToolTipIcon]::Warning)
    } elseif ($outcome -cne 'Shown') {
        $notify.ShowBalloonTip(5000, 'Session Insights', 'Windows could not show the test notification.', [System.Windows.Forms.ToolTipIcon]::Error)
    }
})
$restart.add_Click({
    $script:serverUp = $false
    $notify.Icon = $downIcon
    $notify.Text = 'Session Insights: restarting'
    $result = Restart-ServerTask -TaskName $TaskName -ServerExe (Join-Path $PSScriptRoot 'SessionInsights.Web.exe')
    $script:graceUntil = (Get-Date).AddSeconds(4)
    if ($result -ceq 'NotStopped') {
        $notify.ShowBalloonTip(5000, 'Session Insights', 'Server not restarted. The running server did not stop. Try Restart server again, or sign out of Windows and sign in again.', [System.Windows.Forms.ToolTipIcon]::Error)
    } elseif ($result -ceq 'NotStarted') {
        $notify.ShowBalloonTip(5000, 'Session Insights', 'Server not started. Windows could not start its scheduled task. Run Setup again.', [System.Windows.Forms.ToolTipIcon]::Error)
    }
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
# The tag of a clicked "Update to" that waits for the live check.
$script:pendingUpdateTag = $null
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
$script:startUpdate = {
    param($tag)
    $updater = Join-Path $PSScriptRoot 'update-release.ps1'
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
}
# The start waits for a live check by the server: the result handler starts the updater, or names the newer release.
$updateAvailable.add_Click({
    $tag = $script:latestTag
    if (-not $tag -or $tag -notmatch '^v[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}$') { return }
    if (-not (Test-Path (Join-Path $PSScriptRoot 'update-release.ps1'))) {
        $notify.ShowBalloonTip(5000, 'Session Insights', 'This installation cannot update itself. Install a release build first.', [System.Windows.Forms.ToolTipIcon]::Error)
        return
    }

    $script:pendingUpdateTag = $tag
    $script:updateAvailable.Enabled = $false
    & $script:beginUpdateCheck $true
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
        # A pending open: after $script:serverUp is set from this probe, so the open sees the answer that triggered it.
        $pendingDeadline = if ($script:pendingOpen) { $script:pendingOpen.Deadline } else { [DateTime]::MinValue }
        $pendingStep = Get-PendingOpenStep -Now (Get-Date) -Deadline $pendingDeadline -Up $up -HasPending ([bool] $script:pendingOpen)
        if ($pendingStep -ceq 'try') { Open-Dashboard -Path $script:pendingOpen.Path -Pending }
        elseif ($pendingStep -ceq 'expire') { $script:pendingOpen = $null }
        # A pending open polls fast; the 15 s interval comes back only after the Restart grace window.
        if ($script:pendingOpen) { $timer.Interval = 2000 } elseif ($up -and (Get-Date) -ge $script:graceUntil) { $timer.Interval = 15000 }
        if ($up) { Update-ForeignListenerNotice -Now (Get-Date) }
        # A healthy probe starts the notification poll (it skips itself while one is running).
        if ($up) { [void] (Start-NotificationPoll -Port $Port -ServerExe (Join-Path $PSScriptRoot 'SessionInsights.Web.exe')) }
        # The status file for the dashboard: written when the state changed and again before the server stops trusting it.
        Update-NotificationStatus -State (Get-WindowsNotificationState -AppFolder $PSScriptRoot -Aumid $script:toastAumid)
    }
    $pollWasRunning = [bool] $script:notificationPoll
    Complete-NotificationPoll
    # A poll that just finished: show, remove or clear toasts from its answer ($null, unknown, changes nothing).
    if ($pollWasRunning -and -not $script:notificationPoll) {
        Update-Toasts -Outcome $script:pollOutcome -Registered (Test-NotificationRegistration -AppFolder $PSScriptRoot)
    }

    if ($script:updateCheck -and $script:updateCheckHandle.IsCompleted) {
        $manual = $script:updateCheckManual
        # Only a live check answers a clicked "Update to"; after an automatic read the live check still follows.
        $pendingTag = if ($manual) { $script:pendingUpdateTag } else { $null }
        $startTag = $null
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
            $script:testNotification.Visible = Get-TestItemVisibility -Version $result.CurrentVersion -SourceInstall (Test-SourceInstallMarker -AppFolder $PSScriptRoot)
            $script:versionItem.Text = "Installed version: $($result.CurrentVersion)"
            $script:latestTag = $result.LatestTag
            $script:updateAvailable.Text = "Update to $($result.LatestTag)"
            $script:updateAvailable.Visible = [bool]$result.Available
            $script:checkForUpdates.ToolTipText = [string]$result.CheckError
            $cached = if ($manual -and -not $result.Fresh) { ' (checked less than 15 minutes ago)' } else { '' }
            if ($pendingTag) {
                if ($result.Available -and $result.LatestTag -cne $pendingTag) {
                    $notify.ShowBalloonTip(5000, 'Session Insights', "Update not started. $($result.LatestTag) is available now instead of $pendingTag. Choose Update to $($result.LatestTag) in the tray menu.", [System.Windows.Forms.ToolTipIcon]::Info)
                    Save-NoticeTag $result.LatestTag
                } elseif (-not $result.Available -and -not $result.CheckError) {
                    $notify.ShowBalloonTip(3000, 'Session Insights', 'You are up to date.', [System.Windows.Forms.ToolTipIcon]::Info)
                } else {
                    # The same release, or the check failed: the updater asks GitHub itself and decides.
                    $startTag = $pendingTag
                }
            } elseif ($result.CheckError) {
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
            if ($pendingTag) {
                $startTag = $pendingTag
            } elseif ($manual) {
                $notify.ShowBalloonTip(5000, 'Session Insights', "Could not check for updates: $($_.Exception.GetBaseException().Message)", [System.Windows.Forms.ToolTipIcon]::Error)
            }
        } finally {
            $script:updateCheck.Dispose()
            $script:updateCheck = $null
            $script:checkForUpdates.Enabled = $true
            if ($manual) {
                $script:checkRequested = $false
                if ($pendingTag) {
                    $script:pendingUpdateTag = $null
                    $script:updateAvailable.Enabled = $true
                }
                if ($startTag) { & $script:startUpdate $startTag }
            } elseif ($script:checkRequested -or $script:pendingUpdateTag) {
                # "Check for updates" or "Update to" was clicked while an automatic read ran: do the live check now.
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
if ($script:notificationPoll) { $script:notificationPoll.Dispose() }
if ($script:updateCheck) { $script:updateCheck.Dispose() }
$notify.Dispose()
