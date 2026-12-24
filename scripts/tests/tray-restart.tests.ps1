<#
.SYNOPSIS
  Tests the tray's "Restart server" (issue 713): it ends the installed server process, waits for it and for the task,
  and only then starts the task again.
.DESCRIPTION
  Plain script with a local Assert, like the other PowerShell tests here. The function and the click handler are lifted
  out of scripts/tray.ps1 (AST). The ScheduledTasks cmdlets are replaced by functions in this script, so no real task is
  read, stopped or started. The path case runs against real processes: two copies of PING.EXE named
  SessionInsights.Web.exe in two temporary folders. The lookup is by full path, so a server installed on this machine
  is never touched.
#>
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$script:failures = New-Object System.Collections.Generic.List[string]

function Assert-That([bool] $Condition, [string] $Message) {
    if (-not $Condition) {
        $script:failures.Add($Message)
        Write-Host "FAIL: $Message"
    }
}

$tokens = $null
$parseErrors = $null
$trayAst = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $root 'scripts/tray.ps1'), [ref] $tokens, [ref] $parseErrors)
if ($parseErrors.Count) { throw 'Could not parse tray.ps1.' }

$functions = @($trayAst.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq 'Restart-ServerTask' }, $true))
if ($functions.Count -ne 1) {
    Write-Host 'FAIL: tray.ps1 defines Restart-ServerTask exactly once.'
    exit 1
}
. ([scriptblock]::Create($functions[0].Extent.Text))

# --- Stand-ins for the ScheduledTasks cmdlets; a function wins over a cmdlet of the same name ---------------------------
$script:steps = New-Object System.Collections.Generic.List[string]
$script:runningReads = 0      # how many reads of the task still answer Running
$script:startFails = $false

function Stop-ScheduledTask([string] $TaskName) { $script:steps.Add("stop-task $TaskName") }
function Get-ScheduledTask([string] $TaskName) {
    $state = 'Ready'
    if ($script:runningReads -gt 0) { $script:runningReads--; $state = 'Running' }
    $script:steps.Add("task-$state")
    return [pscustomobject]@{ State = $state }
}
function Start-ScheduledTask([string] $TaskName) {
    $script:steps.Add("start-task $TaskName")
    if ($script:startFails) { Write-Error 'no such task' }
}

function New-FakeServer([string] $Path, [bool] $Exits) {
    $fake = [pscustomobject]@{ Path = $Path; Exits = $Exits }
    $fake | Add-Member -MemberType ScriptMethod -Name Kill -Value { $script:steps.Add("kill $($this.Path)") }
    $fake | Add-Member -MemberType ScriptMethod -Name WaitForExit -Value { param($ms) $script:steps.Add("wait $($this.Path)"); return $this.Exits }
    return $fake
}

function Reset-Case {
    $script:steps.Clear()
    $script:runningReads = 0
    $script:startFails = $false
}

$installed = 'C:\app\SessionInsights.Web.exe'
$elsewhere = 'C:\dev\SessionInsights.Web.exe'

# --- The order of the steps, with a fake process list -------------------------------------------------------------------
& {
    function Get-Process([string] $Name) { return @((New-FakeServer $installed $true), (New-FakeServer $elsewhere $true), (New-FakeServer $null $true)) }

    Reset-Case
    $script:runningReads = 2
    $result = Restart-ServerTask -TaskName 'test-task' -ServerExe $installed -TimeoutMs 5000
    Assert-That ($result -ceq 'Restarted') "a normal restart answers Restarted, not '$result'."
    $expected = "stop-task test-task|kill $installed|wait $installed|task-Running|task-Running|task-Ready|start-task test-task"
    Assert-That (($script:steps -join '|') -ceq $expected) "stop, end the process, wait for it, wait for the task, start; got $($script:steps -join '|')."

    Reset-Case
    $script:runningReads = [int]::MaxValue
    $result = Restart-ServerTask -TaskName 'test-task' -ServerExe $installed -TimeoutMs 500
    Assert-That ($result -ceq 'NotStopped') "a task that stays Running answers NotStopped, not '$result'."
    Assert-That (-not ($script:steps -match '^start-task')) 'the task is not started while it still reads Running.'

    Reset-Case
    $script:startFails = $true
    $result = Restart-ServerTask -TaskName 'test-task' -ServerExe $installed -TimeoutMs 500
    Assert-That ($result -ceq 'NotStarted') "a task that cannot be started answers NotStarted, not '$result'."
}

# --- A process that does not exit ----------------------------------------------------------------------------------------
& {
    function Get-Process([string] $Name) { return @(New-FakeServer $installed $false) }

    Reset-Case
    $result = Restart-ServerTask -TaskName 'test-task' -ServerExe $installed -TimeoutMs 500
    Assert-That ($result -ceq 'NotStopped') "a process that does not exit answers NotStopped, not '$result'."
    Assert-That (-not ($script:steps -match '^start-task')) 'the task is not started while the old server still runs.'
}

# --- Real processes: the one at another path is left alone --------------------------------------------------------------
if ($env:OS -ne 'Windows_NT') {
    Write-Host 'Skipped the real process part: not Windows.'
} else {
    $work = Join-Path ([System.IO.Path]::GetTempPath()) ('si-restart-' + [guid]::NewGuid().ToString('N'))
    $started = New-Object System.Collections.Generic.List[System.Diagnostics.Process]
    try {
        foreach ($folder in 'app', 'other') {
            New-Item -ItemType Directory -Path (Join-Path $work $folder) -Force | Out-Null
            $exe = Join-Path (Join-Path $work $folder) 'SessionInsights.Web.exe'
            Copy-Item -LiteralPath (Join-Path $env:SystemRoot 'System32\PING.EXE') -Destination $exe
            $started.Add((Start-Process -FilePath $exe -ArgumentList '-n 120 127.0.0.1' -PassThru -WindowStyle Hidden))
        }
        Start-Sleep -Milliseconds 500
        $inside, $outside = $started[0], $started[1]
        # The path as Windows reports it, which is what the tray's folder looks like; the temp folder can be a short name.
        $insidePath = (Microsoft.PowerShell.Management\Get-Process -Id $inside.Id).Path

        Reset-Case
        $result = Restart-ServerTask -TaskName 'test-task' -ServerExe $insidePath -TimeoutMs 10000
        $inside.Refresh()
        $outside.Refresh()
        Assert-That ($result -ceq 'Restarted') "the real restart answers Restarted, not '$result'."
        Assert-That ($inside.HasExited) 'the server in the install folder was ended.'
        Assert-That (-not $outside.HasExited) 'a process with the same name at another path was left alone.'
    } finally {
        foreach ($process in $started) {
            try { if (-not $process.HasExited) { $process.Kill(); [void] $process.WaitForExit(5000) } } catch { }
            $process.Dispose()
        }
        Start-Sleep -Milliseconds 300
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
}

# --- The click handler ---------------------------------------------------------------------------------------------------
$handlers = @($trayAst.FindAll({ param($n)
    $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and
    $n.Expression.Extent.Text -ceq '$restart' -and $n.Member.Value -ceq 'add_Click' }, $true))
Assert-That ($handlers.Count -eq 1) 'tray.ps1 has one Restart server click handler.'
if ($handlers.Count -eq 1) {
    # A script block made from text has no $PSScriptRoot; a stand-in install folder takes its place.
    $handler = [scriptblock]::Create($handlers[0].Arguments[0].ScriptBlock.EndBlock.Extent.Text.Replace('$PSScriptRoot', "'C:\app'"))

    function Invoke-Handler([string] $Result) {
        $script:balloons = New-Object System.Collections.Generic.List[string]
        $script:handlerResult = $Result
        $script:serverUp = $true
        $script:graceUntil = [DateTime]::MinValue
        $TaskName = 'test-task'
        $downIcon = 'down'
        $notify = [pscustomobject]@{ Icon = 'up'; Text = '' }
        $notify | Add-Member -MemberType ScriptMethod -Name ShowBalloonTip -Value { param($ms, $title, $text, $icon) $script:balloons.Add($text) }
        $timer = [pscustomobject]@{ Interval = 15000 }
        $startProbe = { $script:probed = $true }
        function Restart-ServerTask([string] $TaskName, [string] $ServerExe) {
            $script:restartArguments = "$TaskName|$(Split-Path -Leaf $ServerExe)"
            Start-Sleep -Milliseconds 300
            $script:returnedAt = Get-Date
            return $script:handlerResult
        }
        Add-Type -AssemblyName System.Windows.Forms
        $script:probed = $false
        . $handler
        Assert-That ($script:restartArguments -ceq 'test-task|SessionInsights.Web.exe') "${Result}: the handler restarts the task and names the server executable."
        Assert-That ($script:graceUntil -ge $script:returnedAt.AddSeconds(4)) "${Result}: the grace period starts after the restart, not before it."
        Assert-That ($timer.Interval -eq 2000 -and $script:probed) "${Result}: the handler probes again quickly."
    }

    Invoke-Handler 'Restarted'
    Assert-That ($script:balloons.Count -eq 0) 'a restart that worked says nothing.'
    Invoke-Handler 'NotStopped'
    Assert-That ($script:balloons.Count -eq 1 -and $script:balloons[0] -cmatch '^Server not restarted\.') 'a server that did not stop is reported.'
    Invoke-Handler 'NotStarted'
    Assert-That ($script:balloons.Count -eq 1 -and $script:balloons[0] -ceq 'Server not started. Windows could not start its scheduled task. Run Setup again.') 'a task that did not start is reported, with advice that registers the task again.'
}

if ($script:failures.Count -gt 0) {
    Write-Host "Tray restart tests failed: $($script:failures.Count) assertion(s)."
    exit 1
}

Write-Host 'Tray restart tests passed.'
