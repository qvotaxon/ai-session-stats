<#
.SYNOPSIS
  Protocol entry point: opens one dashboard page for a session-insights:open?page=<page> link.
.DESCRIPTION
  Started by the launcher executable with exactly one raw argument. It declares no parameters and no cmdlet binding,
  so nothing the argument says can bind to a parameter. The argument is matched as a raw string, never decoded: it
  must start with the exact prefix, carry no percent sign, quote, backslash or whitespace, stay short, and its page
  must match the shared page grammar. The port is a constant equal to the Start Menu launcher's default.
  Another process listening on the port: nothing is opened. Nothing listening, or a server that does not answer its
  health check: only the token-free startup page opens. The installed server: the page opens with the token fragment
  built by Get-LaunchUrl. It never starts tasks and never waits for the server.
#>

$Port = 5180
$MutexHoldSeconds = 3
$ArgumentPrefix = 'session-insights:open?page='
$ArgumentMaxLength = 100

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

# True when the server answers its health check once with status 200. No proxy is used; any failure is false.
function Test-ServerHealthy([int] $Port) {
    try {
        $request = [System.Net.WebRequest]::Create("http://127.0.0.1:$Port/health")
        $request.Proxy = $null
        $request.Timeout = 2000
        $response = $request.GetResponse()
        try { return ([int] $response.StatusCode -eq 200) } finally { $response.Dispose() }
    } catch {
        return $false
    }
}

# One link at a time for this user: the mutex object when this process got it, $null when another process holds it.
function Get-OpenLock {
    $lock = [System.Threading.Mutex]::new($false, 'Local\SessionInsights.ProtocolOpen')
    if ($lock.WaitOne(0)) { return $lock }
    $lock.Dispose()
    return $null
}

# Exactly one argument, checked as a raw string before anything else looks at it.
if ($args.Count -ne 1) { return }
$argument = [string] $args[0]
if ($argument.Length -gt $ArgumentMaxLength) { return }
if ($argument -cmatch '[%"\\\s]') { return }
if (-not $argument.StartsWith($ArgumentPrefix, [System.StringComparison]::Ordinal)) { return }
$page = $argument.Substring($ArgumentPrefix.Length)
if (-not (ConvertTo-DashboardRoute -Page $page)) { return }

$lock = Get-OpenLock
if (-not $lock) { return }
try {
    $serverExe = Join-Path $PSScriptRoot 'SessionInsights.Web.exe'
    $listenerState = Get-ListenerState -Port $Port -ServerExe $serverExe
    # Another process on the port: nothing is opened.
    if ($listenerState -ceq 'Other') { return }
    $serverUp = ($listenerState -ceq 'Installed') -and (Test-ServerHealthy -Port $Port)
    $startingPageUri = ([System.Uri](Join-Path $PSScriptRoot 'wwwroot\starting.html')).AbsoluteUri
    # The address goes from Get-LaunchUrl's return value straight into the process API, never through a command parameter.
    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = Get-LaunchUrl -Port $Port -Path '' -Page $page -ServerUp $serverUp -StartingPageUri $startingPageUri
    $psi.UseShellExecute = $true
    [void][System.Diagnostics.Process]::Start($psi)
    # Holding the lock briefly makes a burst of identical links open one tab.
    Start-Sleep -Seconds $MutexHoldSeconds
} finally {
    $lock.ReleaseMutex()
    $lock.Dispose()
}
