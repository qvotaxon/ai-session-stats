<#
.SYNOPSIS
  Starts the Session Insights server and tray icon if they are not running, then opens the dashboard.
.DESCRIPTION
  Target of the Start Menu shortcut and of the installer's post-install run. Both parts normally start at logon; this
  brings them back after Session Insights was quit. It waits for the server to answer, then opens the dashboard with the
  token from the user's own token file. If the server does not answer within -WaitSeconds it opens the startup page.
  Started without -Detached it hands the waiting to a hidden copy of itself and exits, so the console that started it
  does not stay inside the install folder while it waits.
#>
[CmdletBinding()]
param(
    [int] $Port = 5180,
    [int] $WaitSeconds = 180,
    [switch] $Detached
)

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

# True once the server answers its health check, false when the time runs out.
function Wait-ServerHealthy([int] $Port, [int] $TimeoutSeconds) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    do {
        try {
            $response = Invoke-WebRequest -Uri "http://127.0.0.1:$Port/health" -UseBasicParsing -TimeoutSec 2 -ErrorAction Stop
            if ($response.StatusCode -eq 200) { return $true }
        } catch {
            # Not up yet.
        }
        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $deadline)
    return $false
}

if (-not $Detached) {
    foreach ($taskName in 'SessionInsights', 'SessionInsightsTray') {
        $task = Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
        if ($task -and $task.State -ne 'Running') {
            Start-ScheduledTask -TaskName $taskName
        }
    }
    Start-Process powershell.exe -WindowStyle Hidden -WorkingDirectory ([System.IO.Path]::GetTempPath()) -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-Port', $Port, '-WaitSeconds', $WaitSeconds, '-Detached'
    return
}

$startingPageUri = ([System.Uri](Join-Path $PSScriptRoot 'wwwroot\starting.html')).AbsoluteUri
# Another program on the port: open nothing, and probe nothing.
if ((Get-ListenerState -Port $Port -ServerExe (Join-Path $PSScriptRoot 'SessionInsights.Web.exe')) -ceq 'Other') { return }
# Pass 1 tries the server once (a timeout of 0 is one try); pass 2 waits for it. Every open goes through Get-LaunchUrl,
# which checks the listener again right before it reads the token.
foreach ($waitFor in @(0, $WaitSeconds)) {
    $serverUp = Wait-ServerHealthy -Port $Port -TimeoutSeconds $waitFor
    # After the wait, a server that did not answer gets no second page: the startup page is already open.
    if ($waitFor -ne 0 -and -not $serverUp) { return }
    # The address goes from Get-LaunchUrl's return value straight into the process API, never through a command parameter.
    try {
        $psi = [System.Diagnostics.ProcessStartInfo]::new()
        $psi.FileName = Get-LaunchUrl -Port $Port -Path '' -ServerUp $serverUp -StartingPageUri $startingPageUri
        $psi.UseShellExecute = $true
        [void][System.Diagnostics.Process]::Start($psi)
    } catch {
        if ($_.FullyQualifiedErrorId -ceq 'SessionInsights.AnotherListener') {
            return
        } else {
            throw
        }
    }
    # The server answered and the open went through the re-check: done.
    if ($serverUp) { return }
}
