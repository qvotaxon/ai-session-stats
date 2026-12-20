<#
.SYNOPSIS
  Runs the tray's notification poll end to end: the real New-PollPowerShell, its background runspace and the real poll
  functions, against an in-process stand-in server on the loopback address.
.DESCRIPTION
  Windows PowerShell 5.1 only (the edition is asserted). The functions are taken from scripts/tray.ps1 by AST, so the
  tray itself (a WinForms script that cannot be dot-sourced) is not run. Everything stays on this machine: the stand-in
  server and the stand-in proxy are TcpListeners on 127.0.0.1, tokens are made up, and the data root is a temporary
  folder. Assertion messages never carry a token or an address.
  Cases that cannot be reached honestly end to end run with a stub in the runspace, and say so in their message:
  a refused connection after an Installed answer, counting token reads, and an error raised inside the runspace.
#>
$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSEdition -ne 'Desktop') {
    Write-Host 'Tray poll tests need Windows PowerShell 5.1 (Desktop edition).'
    exit 1
}

$scriptsRoot = Split-Path -Parent $PSScriptRoot
$trayPath = Join-Path $scriptsRoot 'tray.ps1'
$script:failures = New-Object System.Collections.Generic.List[string]
$script:assertionCount = 0

function Assert-That([bool] $Condition, [string] $Message) {
    $script:assertionCount++
    if (-not $Condition) {
        $script:failures.Add($Message)
        Write-Host "FAIL: $Message"
    }
}

function New-TestToken {
    $bytes = New-Object byte[] 32
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    return [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

# --- The real functions, from tray.ps1 ---
$tokens = $null
$parseErrors = $null
$trayAst = [System.Management.Automation.Language.Parser]::ParseFile($trayPath, [ref] $tokens, [ref] $parseErrors)
if ($parseErrors -and $parseErrors.Count -gt 0) { throw 'Could not parse tray.ps1.' }

$script:functionNames = @('Invoke-NotificationPoll', 'Get-ListenerState', 'Test-InstalledServerListening', 'Read-ApiToken', 'ConvertTo-DashboardRoute', 'New-PollPowerShell', 'Start-NotificationPoll', 'Complete-NotificationPoll')
$script:functionTexts = @{}
foreach ($functionName in $script:functionNames) {
    $found = @($trayAst.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq $functionName }, $true))
    Assert-That ($found.Count -eq 1) "tray.ps1 defines $functionName exactly once"
    if ($found.Count -ne 1) { continue }
    $script:functionTexts[$functionName] = $found[0].Extent.Text
}
if ($script:failures.Count -gt 0) {
    Write-Host "Tray poll tests failed: $($script:failures.Count) assertion(s)."
    exit 1
}

# Loads (or reloads) the real definitions into the scope that dot-sources this block (the script scope); a stub test
# replaces some and this puts them back.
$script:importRealFunctions = {
    foreach ($functionName in $script:functionNames) {
        . ([scriptblock]::Create($script:functionTexts[$functionName]))
    }
    $script:pollSessionState = $null
}

$script:pollSessionState = $null
$script:notificationPoll = $null
$script:notificationPollHandle = $null
$script:pollOutcome = $null
. $script:importRealFunctions

# --- Stand-in server ---
$script:ownExe = (Get-Process -Id $PID).Path
$script:validIdOne = '3f2b8f0e-1c2d-4e5f-8a9b-0c1d2e3f4a5b'
$script:validIdTwo = '7A1B2C3D-4E5F-4A6B-8C7D-9E0F1A2B3C4D'

function New-HttpReply([string] $Status, [string] $Body) {
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($Body)
    $head = "HTTP/1.1 $Status`r`nContent-Type: application/json`r`nContent-Length: $($bytes.Length)`r`nConnection: close`r`n`r`n"
    # The leading comma keeps the array whole; without it the pipeline unrolls the bytes.
    return , [byte[]] ([System.Text.Encoding]::ASCII.GetBytes($head) + $bytes)
}

# Reads one request (up to the blank line) from an accepted client; the raw text, or $null when none arrived in time.
function Read-RawRequest($Client) {
    $Client.ReceiveTimeout = 3000
    $stream = $Client.GetStream()
    $buffer = New-Object byte[] 8192
    $text = ''
    try {
        while (-not $text.Contains("`r`n`r`n")) {
            $read = $stream.Read($buffer, 0, $buffer.Length)
            if ($read -le 0) { break }
            $text += [System.Text.Encoding]::ASCII.GetString($buffer, 0, $read)
        }
    } catch { return $null }
    return $text
}

# Header names of a raw request, lower case, and the value of the first line.
function Get-RequestParts([string] $Raw) {
    $lines = @($Raw -split "`r`n")
    $names = @()
    foreach ($line in ($lines | Select-Object -Skip 1)) {
        if (-not $line) { break }
        $names += $line.Substring(0, $line.IndexOf(':')).ToLowerInvariant()
    }
    $tokenLines = @($lines | Select-Object -Skip 1 | Where-Object { $_ -cmatch '^X-Session-Insights-Token: ' })
    return [pscustomobject]@{ RequestLine = $lines[0]; HeaderNames = $names; TokenValues = @($tokenLines | ForEach-Object { $_.Substring('X-Session-Insights-Token: '.Length) }) }
}

# Runs one poll through New-PollPowerShell against a fresh stand-in server. $Reply is the byte array the server sends;
# 'hang' keeps the connection open without answering, 'close' closes it without a word, $null sends nothing.
# $Listen false leaves the port with no listener. Returns what the server saw and what the runspace returned.
function Invoke-PollCase($Reply, [string] $ServerExe = $script:ownExe, [bool] $Listen = $true, [int] $LimitSeconds = 20, $SecondListener = $null, [switch] $V6Decoy) {
    $server = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $server.Start()
    $port = $server.LocalEndpoint.Port
    $v6 = $null
    # $V6Decoy also binds the IPv6 loopback with the poll's port. The strict listener rule reads that as another listener.
    if ($Listen) {
        if ($V6Decoy) { try { $v6 = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::IPv6Loopback, $port); $v6.Start() } catch { $v6 = $null } }
    } else {
        $server.Stop()
    }
    $requests = New-Object System.Collections.Generic.List[string]
    $remotes = New-Object System.Collections.Generic.List[string]
    $held = New-Object System.Collections.Generic.List[object]
    $poll = $null
    $watchConnections = 0
    $watchRequests = New-Object System.Collections.Generic.List[string]
    try {
        $watch =[System.Diagnostics.Stopwatch]::StartNew()
        $poll = New-PollPowerShell -Port $port -ServerExe $ServerExe
        $handle = $poll.BeginInvoke()
        while (-not $handle.IsCompleted -and $watch.Elapsed.TotalSeconds -lt $LimitSeconds) {
            if ($Listen -and $server.Pending()) {
                $client = $server.AcceptTcpClient()
                $remotes.Add(([System.Net.IPEndPoint] $client.Client.RemoteEndPoint).Address.ToString() + '>' + ([System.Net.IPEndPoint] $client.Client.LocalEndPoint).Address.ToString())
                $raw = Read-RawRequest $client
                if ($null -ne $raw) { $requests.Add($raw) }
                if ($Reply -is [byte[]]) {
                    $stream = $client.GetStream()
                    $stream.Write($Reply, 0, $Reply.Length)
                    $stream.Flush()
                    $client.Close()
                } elseif ($Reply -ceq 'close') {
                    $client.Close()
                } else {
                    $held.Add($client)
                }
            } elseif ($null -ne $SecondListener -and $SecondListener.Pending()) {
                # A second listener (the target of a redirect): record what it receives, answer nothing.
                $watched = $SecondListener.AcceptTcpClient()
                $watchConnections++
                $watchRaw = Read-RawRequest $watched
                if ($null -ne $watchRaw) { $watchRequests.Add($watchRaw) }
                $held.Add($watched)
            } else {
                Start-Sleep -Milliseconds 10
            }
        }
        $finished = $handle.IsCompleted
        $output = @()
        if ($finished) {
            # A runspace that stops on an error makes EndInvoke throw; that poll gave no result, which is unknown.
            try { $output = @($poll.EndInvoke($handle)) } catch { $output = @() }
        } else { $poll.Stop() }
        $stray = if ($Listen) { $server.Pending() } else { $false }
        $v6Seen = if ($null -ne $v6) { $v6.Pending() } else { $false }
        return [pscustomobject]@{
            Finished = $finished; Output = $output; Errors = $poll.Streams.Error.Count; Elapsed = $watch.Elapsed.TotalSeconds
            Requests = @($requests); Remotes = @($remotes); Stray = $stray; V6Seen = $v6Seen; V6Listening = ($null -ne $v6)
            WatchConnections = $watchConnections; WatchRequests = @($watchRequests)
        }
    } finally {
        foreach ($client in $held) { $client.Close() }
        if ($null -ne $poll) { $poll.Dispose() }
        if ($null -ne $v6) { $v6.Stop() }
        $server.Stop()
    }
}

# True when the poll gave no result object: nothing, or one $null.
function Test-Unknown($Case) {
    return $Case.Finished -and ($Case.Output.Count -eq 0 -or ($Case.Output.Count -eq 1 -and $null -eq $Case.Output[0]))
}

$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("tray-poll-tests-" + [guid]::NewGuid().ToString('N'))
$dataRoot = Join-Path $tempRoot 'data'
$savedDataRoot = $env:SessionInsights__DataRoot
$savedProxyVariables = @{}
foreach ($proxyVariable in 'HTTP_PROXY', 'http_proxy', 'HTTPS_PROXY', 'https_proxy', 'ALL_PROXY', 'all_proxy') { $savedProxyVariables[$proxyVariable] = [Environment]::GetEnvironmentVariable($proxyVariable) }
$savedWebProxy = [System.Net.WebRequest]::DefaultWebProxy

try {
    New-Item -ItemType Directory -Path $dataRoot -Force | Out-Null
    $env:SessionInsights__DataRoot = $dataRoot
    $tokenPath = Join-Path $dataRoot 'token'
    $token = New-TestToken
    [System.IO.File]::WriteAllText($tokenPath, $token)

    # --- A mixed answer: only the valid incidents survive ---
    $tooLong = 'x' * 65
    $mixed = @"
{"enabled":true,"incidents":[
 {"id":"$($script:validIdOne)","kind":"disk-watcher","label":"project one","source":"claude","page":"sessions"},
 {"id":"not-a-guid","kind":"disk-watcher","label":"bad id","source":"claude","page":"sessions"},
 {"id":"$($script:validIdOne)","kind":"other-kind","label":"bad kind","source":"claude","page":"sessions"},
 {"id":"$($script:validIdOne)","kind":"disk-watcher","label":"$tooLong","source":"claude","page":"sessions"},
 {"id":"$($script:validIdOne)","kind":"disk-watcher","label":"bell\u0007","source":"claude","page":"sessions"},
 {"id":"$($script:validIdOne)","kind":"disk-watcher","label":"bad source","source":"gpt","page":"sessions"},
 {"id":"$($script:validIdOne)","kind":"disk-watcher","label":"bad page","source":"claude","page":"../x"},
 {"id":"$($script:validIdOne)","kind":"disk-watcher","label":"bad page two","source":"claude","page":"session/nothing"},
 {"id":"$($script:validIdOne)","kind":"disk-watcher","source":"claude","page":"sessions"},
 "a string","another",
 {"id":"$($script:validIdTwo)","kind":"session-waiting","label":"project two","source":"copilot","page":"session/$($script:validIdTwo)"}
]}
"@
    $case = Invoke-PollCase (New-HttpReply '200 OK' $mixed)
    Assert-That ($case.Finished -and $case.Errors -eq 0) 'the poll through New-PollPowerShell finishes without an error in the runspace'
    Assert-That ($case.Requests.Count -eq 1) 'the stand-in server receives exactly one request from the poll (a function missing from the runspace would show here)'
    $outcome = if ($case.Output.Count -eq 1) { $case.Output[0] } else { $null }
    Assert-That ($case.Output.Count -eq 1 -and $outcome -is [pscustomobject] -and $outcome.Enabled -eq $true) 'a 200 answer gives one result object with the switch on'
    $survivors = @($outcome.Incidents)
    Assert-That ($survivors.Count -eq 2) 'of the mixed incidents only the two valid ones survive'
    if ($survivors.Count -eq 2) {
        Assert-That ($survivors[0].Id -ceq $script:validIdOne -and $survivors[0].Kind -ceq 'disk-watcher' -and $survivors[0].Label -ceq 'project one' -and $survivors[0].Source -ceq 'claude' -and $survivors[0].Page -ceq 'sessions') 'the first survivor keeps its five validated fields'
        Assert-That ($survivors[1].Id -ceq $script:validIdTwo -and $survivors[1].Page -ceq "session/$($script:validIdTwo)" -and $survivors[1].Source -ceq 'copilot') 'the second survivor is the one with a session page and an upper-case id'
    }
    if ($case.Requests.Count -eq 1) {
        $parts = Get-RequestParts $case.Requests[0]
        Assert-That ($parts.RequestLine -ceq 'GET /api/v1/notifications/pending HTTP/1.1') 'the poll asks GET /api/v1/notifications/pending and nothing else'
        Assert-That ($parts.TokenValues.Count -eq 1 -and $parts.TokenValues[0] -ceq $token) 'the request carries the token in exactly one X-Session-Insights-Token header'
        $unexpectedHeaders = @($parts.HeaderNames | Where-Object { @('host', 'connection', 'x-session-insights-token') -notcontains $_ })
        Assert-That ($unexpectedHeaders.Count -eq 0) 'the request carries no header beyond Host, Connection and the token header (no cookie, authorization or proxy header)'
        Assert-That (-not $case.Requests[0].Contains($token) -or $case.Requests[0].IndexOf($token) -eq $case.Requests[0].LastIndexOf($token)) 'the token appears once in the request, not in the address or a second header'
        Assert-That (-not $parts.RequestLine.Contains($token)) 'the token is not in the request line'
    }

    # --- The poll never leaves the loopback address ---
    Assert-That ($case.Remotes.Count -eq 1 -and $case.Remotes[0] -ceq '127.0.0.1>127.0.0.1') 'the request came from 127.0.0.1 to 127.0.0.1'
    Assert-That (-not $case.Stray) 'no second connection reached the stand-in server'

    # --- The poll does not resolve a name (B1) ---
    # A stand-in on the IPv6 loopback with the same port. The real listener check reads that as another listener, so here
    # it is stubbed to Installed: the question is only where the request goes. The real rule is tested further down.
    function Get-ListenerState([int] $Port, [string] $ServerExe) { return 'Installed' }
    $script:pollSessionState = $null
    $case = Invoke-PollCase (New-HttpReply '200 OK' $mixed) -V6Decoy
    $outcome = if ($case.Output.Count -eq 1) { $case.Output[0] } else { $null }
    Assert-That ($case.Finished -and $case.Errors -eq 0 -and $case.Requests.Count -eq 1 -and $outcome -is [pscustomobject] -and $outcome.Enabled -eq $true -and @($outcome.Incidents).Count -eq 2) 'with a stand-in on the IPv6 loopback the poll still gets its answer, one request'
    if ($case.Requests.Count -eq 1) {
        Assert-That ((Get-RequestParts $case.Requests[0]).TokenValues.Count -eq 1 -and (Get-RequestParts $case.Requests[0]).TokenValues[0] -ceq $token) 'with a stand-in on the IPv6 loopback the request carries the token in one header'
    }
    Assert-That ($case.Remotes.Count -eq 1 -and $case.Remotes[0] -ceq '127.0.0.1>127.0.0.1') 'with a stand-in on the IPv6 loopback the request still came from 127.0.0.1 to 127.0.0.1'
    Assert-That ($case.V6Listening -and -not $case.V6Seen) 'a stand-in on the IPv6 loopback with the same port saw no connection, so the poll does not resolve a name'
    Assert-That (-not $case.Stray) 'with a stand-in on the IPv6 loopback no second connection reached the stand-in server'
    # Put the real listener check back, so no later case runs under the stub.
    . $script:importRealFunctions
    $script:pollSessionState = $null
    Assert-That ((Get-Command Get-ListenerState -CommandType Function).Definition.Contains('Get-NetTCPConnection')) 'test setup: the real Get-ListenerState is back after the IPv6 loopback case'

    # --- enabled false is a known answer, not an unknown one ---
    $case = Invoke-PollCase (New-HttpReply '200 OK' '{"enabled":false,"incidents":[]}')
    $outcome = if ($case.Output.Count -eq 1) { $case.Output[0] } else { $null }
    Assert-That ($case.Output.Count -eq 1 -and $outcome -is [pscustomobject] -and $outcome.Enabled -eq $false -and @($outcome.Incidents).Count -eq 0) 'enabled false with no incidents is a result (switch off, nothing pending), not unknown'

    # --- Anything that is not a well-formed 200 is unknown ---
    $unknownReplies = [ordered]@{
        '503 from the readiness gate' = (New-HttpReply '503 Service Unavailable' '{"enabled":true,"incidents":[]}')
        '401 without a valid token' = (New-HttpReply '401 Unauthorized' '{"enabled":true,"incidents":[]}')
        '404' = (New-HttpReply '404 Not Found' '{"enabled":true,"incidents":[]}')
        '500' = (New-HttpReply '500 Internal Server Error' '')
        'a body that is not JSON' = (New-HttpReply '200 OK' 'not json at all')
        'an empty body' = (New-HttpReply '200 OK' '')
        'JSON null' = (New-HttpReply '200 OK' 'null')
        'an object without enabled' = (New-HttpReply '200 OK' '{"incidents":[]}')
        'an object without incidents' = (New-HttpReply '200 OK' '{"enabled":true}')
        'an empty object' = (New-HttpReply '200 OK' '{}')
        'an array as the root' = (New-HttpReply '200 OK' '[{"enabled":true,"incidents":[]}]')
        'enabled as a string' = (New-HttpReply '200 OK' '{"enabled":"true","incidents":[]}')
        'enabled as a number' = (New-HttpReply '200 OK' '{"enabled":1,"incidents":[]}')
        'incidents as a string' = (New-HttpReply '200 OK' '{"enabled":true,"incidents":"none"}')
        'incidents as an object' = (New-HttpReply '200 OK' '{"enabled":true,"incidents":{}}')
        'incidents null' = (New-HttpReply '200 OK' '{"enabled":true,"incidents":null}')
    }
    foreach ($label in $unknownReplies.Keys) {
        $case = Invoke-PollCase $unknownReplies[$label]
        Assert-That ((Test-Unknown $case) -and $case.Requests.Count -eq 1) "$label gives unknown (no result object), not an empty list"
    }
    $case = Invoke-PollCase 'close'
    # The HTTP stack may retry a GET on a connection that closed without an answer, so one or more requests arrive here.
    Assert-That ((Test-Unknown $case) -and $case.Requests.Count -ge 1) 'a connection closed without an answer gives unknown'

    # --- A redirect is never followed; the token is only sent to the loopback address of the poll ---
    foreach ($status in '301 Moved Permanently', '302 Found', '307 Temporary Redirect', '308 Permanent Redirect') {
        $second = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
        $second.Start()
        try {
            $secondPort = $second.LocalEndpoint.Port
            $redirect = [System.Text.Encoding]::ASCII.GetBytes("HTTP/1.1 $status`r`nLocation: http://127.0.0.1:$secondPort/api/v1/notifications/pending`r`nContent-Length: 0`r`nConnection: close`r`n`r`n")
            $case = Invoke-PollCase $redirect -SecondListener $second
            Assert-That ((Test-Unknown $case) -and $case.Requests.Count -eq 1) "a $status answer with a Location gives unknown"
            $secondRaw = (@($case.WatchRequests) -join '')
            Assert-That ($case.WatchConnections -eq 0 -and [string]::IsNullOrEmpty($secondRaw)) "a $status answer is not followed: a second loopback listener receives no connection and no request"
            Assert-That (-not $secondRaw.Contains($token) -and -not $secondRaw.Contains('X-Session-Insights-Token')) "a $status answer is not followed: no token or token header reaches the second listener"
        } finally {
            $second.Stop()
        }
    }
    $noLocation = [System.Text.Encoding]::ASCII.GetBytes("HTTP/1.1 302 Found`r`nContent-Length: 0`r`nConnection: close`r`n`r`n")
    $case = Invoke-PollCase $noLocation
    Assert-That ((Test-Unknown $case) -and $case.Requests.Count -eq 1) 'a 3xx answer without a Location gives unknown'

    # --- Timeout ---
    $case = Invoke-PollCase 'hang'
    Assert-That ((Test-Unknown $case) -and $case.Requests.Count -eq 1) 'a server that never answers gives unknown'
    Assert-That ($case.Elapsed -ge 2.5 -and $case.Elapsed -lt 12) 'the poll gives up after about its three second timeout, not before and not much later'

    # --- No request unless the listener is the installed server and a token exists ---
    $case = Invoke-PollCase (New-HttpReply '200 OK' $mixed) 'C:\Not\The\Installed\SessionInsights.Web.exe'
    Assert-That ((Test-Unknown $case) -and $case.Requests.Count -eq 0 -and -not $case.Stray) 'a listener that is not the installed server (Other) gets no request'
    $case = Invoke-PollCase (New-HttpReply '200 OK' $mixed) $script:ownExe $false
    Assert-That ((Test-Unknown $case) -and $case.Requests.Count -eq 0) 'no listener on the port (None) gives unknown'
    Remove-Item -LiteralPath $tokenPath
    $case = Invoke-PollCase (New-HttpReply '200 OK' $mixed)
    Assert-That ((Test-Unknown $case) -and $case.Requests.Count -eq 0 -and -not $case.Stray) 'a missing token file gets no request'
    [System.IO.File]::WriteAllText($tokenPath, 'short')
    $case = Invoke-PollCase (New-HttpReply '200 OK' $mixed)
    Assert-That ((Test-Unknown $case) -and $case.Requests.Count -eq 0 -and -not $case.Stray) 'a token file that does not hold a token gets no request'
    [System.IO.File]::WriteAllText($tokenPath, $token)

    # --- The session state: five added functions, built once, reused ---
    $poll = New-PollPowerShell -Port 1 -ServerExe $script:ownExe
    try {
        $addedNames = @($poll.Runspace.InitialSessionState.Commands | Where-Object { $_ -is [System.Management.Automation.Runspaces.SessionStateFunctionEntry] } | ForEach-Object { $_.Name })
        $defaultNames = @([System.Management.Automation.Runspaces.InitialSessionState]::CreateDefault().Commands | Where-Object { $_ -is [System.Management.Automation.Runspaces.SessionStateFunctionEntry] } | ForEach-Object { $_.Name })
        $extra = @($addedNames | Where-Object { $defaultNames -cnotcontains $_ } | Sort-Object)
        Assert-That ((@($extra) -join ',') -ceq (@('ConvertTo-DashboardRoute', 'Get-ListenerState', 'Invoke-NotificationPoll', 'Read-ApiToken', 'Test-InstalledServerListening') -join ',')) 'the runspace holds exactly the five poll functions on top of the default session state'
        $second = New-PollPowerShell -Port 1 -ServerExe $script:ownExe
        try {
            Assert-That ([object]::ReferenceEquals($poll.Runspace, $second.Runspace) -eq $false) 'each poll gets a runspace of its own'
        } finally { $second.Dispose() }
        Assert-That ($null -ne $script:pollSessionState -and $addedNames.Count -ge 5) 'the session state is kept in the script variable after the first poll'
        $commands = @($poll.Commands.Commands)
        Assert-That ($commands.Count -eq 1 -and $commands[0].CommandText -ceq 'Invoke-NotificationPoll' -and $commands[0].Parameters.Count -eq 2 -and (@($commands[0].Parameters | ForEach-Object { $_.Name } | Sort-Object) -join ',') -ceq 'Port,ServerExe') 'the PowerShell holds one command, Invoke-NotificationPoll, with only Port and ServerExe'
        Assert-That (@($commands[0].Parameters | Where-Object { $_.Value -is [string] -and ($_.Value -ceq $token -or $_.Value -match '^https?:') }).Count -eq 0) 'no token or address is passed to the poll as a parameter'
    } finally { $poll.Dispose() }

    # --- Cost of the runspace per poll (informational; see the step report) ---
    $stateWatch = [System.Diagnostics.Stopwatch]::StartNew()
    $fresh = [System.Management.Automation.Runspaces.InitialSessionState]::CreateDefault()
    foreach ($functionName in $script:functionNames[0..4]) { $fresh.Commands.Add([System.Management.Automation.Runspaces.SessionStateFunctionEntry]::new($functionName, $script:functionTexts[$functionName])) }
    $stateMs = $stateWatch.Elapsed.TotalMilliseconds
    $timings = @()
    for ($i = 0; $i -lt 4; $i++) { $timings += (Invoke-PollCase (New-HttpReply '200 OK' '{"enabled":false,"incidents":[]}')).Elapsed }
    Write-Host ('poll cost: building the session state {0:N0} ms; polls (first, then steady) {1}' -f $stateMs, ((@($timings) | ForEach-Object { '{0:N2} s' -f $_ }) -join ', '))
    Assert-That (@($timings | Where-Object { $_ -ge 10 }).Count -eq 0) 'a poll that is answered at once finishes well inside ten seconds'

    # --- The tick functions: the answer is stored, an unknown answer is $null and never an empty list, and polls do not overlap ---
    function Wait-PollFinished([int] $LimitSeconds = 20) {
        $watch = [System.Diagnostics.Stopwatch]::StartNew()
        while ($script:notificationPoll -and -not $script:notificationPollHandle.IsCompleted -and $watch.Elapsed.TotalSeconds -lt $LimitSeconds) { Start-Sleep -Milliseconds 20 }
    }
    # Serves a fixed reply to however many connections arrive while the poll in flight runs.
    function Invoke-TickCase($Reply, [int] $Polls = 1) {
        $server = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
        $server.Start()
        $port = $server.LocalEndpoint.Port
        $held = New-Object System.Collections.Generic.List[object]
        try {
            $started = Start-NotificationPoll -Port $port -ServerExe $script:ownExe
            $second = $null
            $firstPoll = $script:notificationPoll
            if ($Polls -gt 1) { $second = Start-NotificationPoll -Port $port -ServerExe $script:ownExe }
            $sameInstance = [object]::ReferenceEquals($firstPoll, $script:notificationPoll)
            $watch = [System.Diagnostics.Stopwatch]::StartNew()
            while ($script:notificationPoll -and -not $script:notificationPollHandle.IsCompleted -and $watch.Elapsed.TotalSeconds -lt 20) {
                if ($server.Pending()) {
                    $client = $server.AcceptTcpClient()
                    [void] (Read-RawRequest $client)
                    if ($Reply -is [byte[]]) { $client.GetStream().Write($Reply, 0, $Reply.Length); $client.Close() } else { $held.Add($client) }
                } else { Start-Sleep -Milliseconds 10 }
            }
            Complete-NotificationPoll
            return [pscustomobject]@{ Started = $started; Second = $second; SameInstance = $sameInstance; Cleared = ($null -eq $script:notificationPoll) }
        } finally {
            foreach ($client in $held) { $client.Close() }
            $server.Stop()
        }
    }

    $script:pollOutcome = 'untouched'
    $tick = Invoke-TickCase (New-HttpReply '200 OK' '{"enabled":true,"incidents":[]}')
    Assert-That ($tick.Started -eq $true -and $tick.Cleared) 'Start-NotificationPoll starts a poll and Complete-NotificationPoll frees it once it finished'
    Assert-That ($script:pollOutcome -is [pscustomobject] -and $script:pollOutcome.Enabled -eq $true -and @($script:pollOutcome.Incidents).Count -eq 0) 'a finished poll stores its answer: switch on, no incidents'
    $tick = Invoke-TickCase (New-HttpReply '503 Service Unavailable' '{"enabled":true,"incidents":[]}')
    Assert-That ($null -eq $script:pollOutcome) 'an unknown answer (503) stores $null, not the earlier answer and not an empty list'
    $tick = Invoke-TickCase (New-HttpReply '200 OK' '{"enabled":false,"incidents":[]}')
    Assert-That ($script:pollOutcome -is [pscustomobject] -and $script:pollOutcome.Enabled -eq $false) 'switch off with nothing pending is stored as a known answer'
    $tick = Invoke-TickCase 'hang' 2
    Assert-That ($tick.Started -eq $true -and $tick.Second -eq $false -and $tick.SameInstance) 'a second Start-NotificationPoll while one runs starts nothing and keeps the running poll'
    Assert-That ($null -eq $script:pollOutcome -and $tick.Cleared) 'a poll that timed out ends as unknown and frees the slot'
    $script:notificationPoll = $null
    $script:pollOutcome = 'untouched'
    Complete-NotificationPoll
    Assert-That ($script:pollOutcome -ceq 'untouched') 'Complete-NotificationPoll with no poll in flight changes nothing'

    # --- Cases that need a stub in the runspace ---
    $env:PollTestTokenReads = '0'
    function Read-ApiToken {
        $env:PollTestTokenReads = [string]([int]$env:PollTestTokenReads + 1)
        return 'A' * 43
    }
    $script:pollSessionState = $null
    $case = Invoke-PollCase (New-HttpReply '200 OK' $mixed) 'C:\Not\The\Installed\SessionInsights.Web.exe'
    Assert-That ((Test-Unknown $case) -and $env:PollTestTokenReads -ceq '0') 'a listener that is not the installed server: zero token reads (stub Read-ApiToken in the runspace)'
    $case = Invoke-PollCase (New-HttpReply '200 OK' $mixed) $script:ownExe $false
    Assert-That ((Test-Unknown $case) -and $env:PollTestTokenReads -ceq '0') 'no listener: zero token reads (stub Read-ApiToken in the runspace)'
    $case = Invoke-PollCase (New-HttpReply '200 OK' $mixed)
    Assert-That ($env:PollTestTokenReads -ceq '1' -and $case.Requests.Count -eq 1) 'an installed listener: one token read and one request (stub Read-ApiToken in the runspace)'

    # The real rule: a listener on the IPv6 loopback next to the stand-in server is another listener, so the poll is unknown,
    # nothing reaches either stand-in and the token is not read.
    $env:PollTestTokenReads = '0'
    $case = Invoke-PollCase (New-HttpReply '200 OK' $mixed) -V6Decoy
    Assert-That ((Test-Unknown $case) -and $case.Requests.Count -eq 0 -and -not $case.Stray -and $case.V6Listening -and -not $case.V6Seen) 'a listener on the IPv6 loopback next to the server: the poll is unknown and nothing reaches either stand-in'
    Assert-That ($env:PollTestTokenReads -ceq '0') 'a listener on the IPv6 loopback next to the server: the token is not read'

    # The runspace stops on an error, so a missing function ends the poll as unknown before anything is sent. The session
    # state comes from the real New-PollPowerShell; the Get-ListenerState entry is then removed from that state object.
    $script:pollSessionState = $null
    $env:PollTestTokenReads = '0'
    $built = New-PollPowerShell -Port 1 -ServerExe $script:ownExe
    $built.Dispose()
    $entries = @($script:pollSessionState.Commands | Where-Object { $_ -is [System.Management.Automation.Runspaces.SessionStateFunctionEntry] -and $_.Name -ceq 'Get-ListenerState' })
    foreach ($entry in $entries) { $script:pollSessionState.Commands.Remove($entry.Name, $entry) }
    $remaining = @($script:pollSessionState.Commands | Where-Object { $_ -is [System.Management.Automation.Runspaces.SessionStateFunctionEntry] -and $_.Name -ceq 'Get-ListenerState' })
    Assert-That ($entries.Count -ge 1 -and $remaining.Count -eq 0) 'test setup: the session state built by New-PollPowerShell no longer holds Get-ListenerState'
    $case = Invoke-PollCase (New-HttpReply '200 OK' $mixed)
    Assert-That ((Test-Unknown $case) -and $case.Requests.Count -eq 0 -and -not $case.Stray) 'with a function missing from the runspace the poll ends as unknown and sends nothing (the runspace stops on an error)'
    Assert-That ($env:PollTestTokenReads -ceq '0') 'with a function missing from the runspace the poll reads no token'
    $script:pollSessionState = $null

    # A refused connection after an Installed answer: the listener check is stubbed, the port has no listener.
    function Get-ListenerState([int] $Port, [string] $ServerExe) { return 'Installed' }
    $script:pollSessionState = $null
    $case = Invoke-PollCase (New-HttpReply '200 OK' $mixed) $script:ownExe $false
    Assert-That ((Test-Unknown $case) -and $case.Elapsed -lt 10) 'a refused connection gives unknown, quickly (listener check stubbed to Installed in the runspace)'

    # An error raised inside the runspace makes the answer unknown, even when the rest looks fine.
    function Read-ApiToken {
        Write-Error 'stub failure'
        return 'A' * 43
    }
    $script:pollSessionState = $null
    $script:pollOutcome = 'untouched'
    $server = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $server.Start()
    try {
        [void] (Start-NotificationPoll -Port $server.LocalEndpoint.Port -ServerExe $script:ownExe)
        $watch = [System.Diagnostics.Stopwatch]::StartNew()
        while ($script:notificationPoll -and -not $script:notificationPollHandle.IsCompleted -and $watch.Elapsed.TotalSeconds -lt 20) {
            if ($server.Pending()) { $client = $server.AcceptTcpClient(); [void] (Read-RawRequest $client); $reply = New-HttpReply '200 OK' '{"enabled":true,"incidents":[]}'; $client.GetStream().Write($reply, 0, $reply.Length); $client.Close() } else { Start-Sleep -Milliseconds 10 }
        }
        Complete-NotificationPoll
    } finally { $server.Stop() }
    Assert-That ($null -eq $script:pollOutcome) 'a poll whose runspace reported an error is unknown, even with a well-formed answer'
    Remove-Item Env:\PollTestTokenReads
    . $script:importRealFunctions

    # --- No proxy: a recording proxy for the process, by environment and as the default web proxy ---
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Concurrent;
using System.Net;
public class PollTestRecordingProxy : IWebProxy
{
    public static ConcurrentQueue<string> Calls = new ConcurrentQueue<string>();
    public static string ProxyAddress = "http://127.0.0.1:1/";
    public ICredentials Credentials { get; set; }
    public Uri GetProxy(Uri destination) { Calls.Enqueue("GetProxy"); return new Uri(ProxyAddress); }
    public bool IsBypassed(Uri host) { Calls.Enqueue("IsBypassed"); return false; }
}
'@
    $proxyServer = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $proxyServer.Start()
    try {
        $proxyUrl = "http://127.0.0.1:$($proxyServer.LocalEndpoint.Port)"
        [PollTestRecordingProxy]::ProxyAddress = $proxyUrl
        foreach ($proxyVariable in $savedProxyVariables.Keys) { [Environment]::SetEnvironmentVariable($proxyVariable, $proxyUrl) }
        [System.Net.WebRequest]::DefaultWebProxy = [PollTestRecordingProxy]::new()
        $emptied = $null
        while ([PollTestRecordingProxy]::Calls.TryDequeue([ref] $emptied)) { }

        # The poll, as the tray runs it: it must reach the loopback stand-in and never touch the proxy.
        $case = Invoke-PollCase (New-HttpReply '200 OK' '{"enabled":true,"incidents":[]}')
        $outcome = if ($case.Output.Count -eq 1) { $case.Output[0] } else { $null }
        Assert-That ($case.Requests.Count -eq 1 -and $outcome -is [pscustomobject] -and $outcome.Enabled -eq $true) 'with a recording proxy configured, the poll still reaches the loopback stand-in'
        Assert-That ([PollTestRecordingProxy]::Calls.Count -eq 0) 'the poll never asks the default web proxy anything'
        Assert-That (-not $proxyServer.Pending()) 'the stand-in proxy received no connection from the poll'

        # Negative control: the same recording proxy, a handler that does use the proxy (the default), and an address that
        # is not the loopback. If the proxy is not asked here the control is inconclusive and the test fails. Hermetic: the
        # address is one of this machine's own (or a documentation address as a last resort), and the recording proxy
        # points back at the loopback stand-in, so the request is answered locally and nothing leaves the machine.
        $ownAddress = $null
        foreach ($adapter in [System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
            if ($adapter.OperationalStatus -ne [System.Net.NetworkInformation.OperationalStatus]::Up) { continue }
            foreach ($unicast in $adapter.GetIPProperties().UnicastAddresses) {
                $candidate = $unicast.Address
                if ($candidate.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork -and -not [System.Net.IPAddress]::IsLoopback($candidate) -and -not $ownAddress) { $ownAddress = $candidate.ToString() }
            }
        }
        if (-not $ownAddress) { $ownAddress = '192.0.2.1' }
        Add-Type -AssemblyName System.Net.Http
        $controlHandler = [System.Net.Http.HttpClientHandler]::new()
        $controlClient = [System.Net.Http.HttpClient]::new($controlHandler)
        $controlClient.Timeout = [TimeSpan]::FromSeconds(8)
        $controlLine = $null
        try {
            $task = $controlClient.GetAsync("http://${ownAddress}:5180/control")
            $watch = [System.Diagnostics.Stopwatch]::StartNew()
            while (-not $task.IsCompleted -and $watch.Elapsed.TotalSeconds -lt 10) {
                if ($proxyServer.Pending()) {
                    $client = $proxyServer.AcceptTcpClient()
                    $raw = Read-RawRequest $client
                    if ($null -ne $raw) { $controlLine = ($raw -split "`r`n")[0] }
                    $reply = New-HttpReply '502 Bad Gateway' ''
                    $client.GetStream().Write($reply, 0, $reply.Length)
                    $client.Close()
                } else { Start-Sleep -Milliseconds 10 }
            }
        } finally {
            $controlClient.Dispose()
        }
        Assert-That ([PollTestRecordingProxy]::Calls.Count -gt 0) 'negative control: a default handler asks the recording proxy about a non-loopback address, so the recorder can detect a proxied request'
        Assert-That ($null -ne $controlLine -and $controlLine.StartsWith("GET http://${ownAddress}:5180/control ")) 'negative control: that request reached the stand-in proxy, addressed to the non-loopback host'

        # Observation only (no assertion): whether the same default handler asks the proxy about the loopback address.
        $emptied = $null
        while ([PollTestRecordingProxy]::Calls.TryDequeue([ref] $emptied)) { }
        $observeHandler = [System.Net.Http.HttpClientHandler]::new()
        $observeClient = [System.Net.Http.HttpClient]::new($observeHandler)
        $observeClient.Timeout = [TimeSpan]::FromSeconds(2)
        try {
            $task = $observeClient.GetAsync("http://127.0.0.1:1/observe")
            $watch = [System.Diagnostics.Stopwatch]::StartNew()
            while (-not $task.IsCompleted -and $watch.Elapsed.TotalSeconds -lt 4) {
                if ($proxyServer.Pending()) { $client = $proxyServer.AcceptTcpClient(); [void] (Read-RawRequest $client); $client.Close() } else { Start-Sleep -Milliseconds 10 }
            }
        } finally { $observeClient.Dispose() }
        Write-Host ('observation: a default handler asked the recording proxy {0} time(s) about a loopback address' -f [PollTestRecordingProxy]::Calls.Count)
    } finally {
        $proxyServer.Stop()
    }
} finally {
    $env:SessionInsights__DataRoot = $savedDataRoot
    foreach ($proxyVariable in $savedProxyVariables.Keys) { [Environment]::SetEnvironmentVariable($proxyVariable, $savedProxyVariables[$proxyVariable]) }
    [System.Net.WebRequest]::DefaultWebProxy = $savedWebProxy
    if (Test-Path -LiteralPath $tempRoot) { Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue }
    if ($script:notificationPoll) { $script:notificationPoll.Dispose() }
}

Write-Host "Assertions run: $($script:assertionCount)"
if ($script:failures.Count -gt 0) {
    Write-Host "Tray poll tests failed: $($script:failures.Count) assertion(s)."
    exit 1
}
Write-Host 'Tray poll tests passed.'
