<#
.SYNOPSIS
  Tests scripts/start-update.ps1, the script the server runs to start the on-demand updater task (ADR-0024).
.DESCRIPTION
  Plain script with a local Assert, like the other PowerShell tests here. The scheduled-task cmdlets, Copy-Item and
  Remove-Item are replaced by recording functions, so nothing is registered, copied or deleted for real. Windows
  PowerShell 5.1 compatible.
#>
$ErrorActionPreference = 'Stop'

$scriptsRoot = Split-Path -Parent $PSScriptRoot
$script = Join-Path $scriptsRoot 'start-update.ps1'

function Assert([bool] $condition, [string] $message) {
    if (-not $condition) { throw $message }
}

$scratch = Join-Path ([System.IO.Path]::GetTempPath()) ('SessionInsights-start-update-test-' + [guid]::NewGuid().ToString('N'))
try {
    # An install path with a space, to check the quoting.
    $app = Join-Path $scratch 'Program Files\Session Insights\app'
    $tempFolder = Join-Path $scratch 'temp'
    New-Item -ItemType Directory -Force -Path $app, $tempFolder | Out-Null
    Set-Content -LiteralPath (Join-Path $app 'update-release.ps1') -Value '# stand-in for the updater'

    $global:testCalls = [System.Collections.Generic.List[object]]::new()
    $global:testFailOn = $null
    function Add-Call([string] $name, $detail) { $global:testCalls.Add([pscustomobject]@{ Name = $name; Detail = $detail }) }
    function Get-Calls([string] $name) { , @($global:testCalls | Where-Object { $_.Name -eq $name }) }
    function Copy-Item { param($Path, $Destination, $ErrorAction)
        if ($global:testFailOn -eq 'copy') { throw 'copy refused' }
        Add-Call 'Copy-Item' @{ Path = $Path; Destination = $Destination } }
    function Remove-Item { param($LiteralPath, $Path, [switch] $Force, $ErrorAction) Add-Call 'Remove-Item' @{ Path = "$LiteralPath$Path" } }
    function New-ScheduledTaskAction { param($Execute, $Argument, $WorkingDirectory, $ErrorAction)
        Add-Call 'New-ScheduledTaskAction' @{ Execute = $Execute; Argument = $Argument; WorkingDirectory = $WorkingDirectory }
        return 'action' }
    function New-ScheduledTaskPrincipal { param($UserId, $LogonType, $RunLevel, $ErrorAction)
        Add-Call 'New-ScheduledTaskPrincipal' @{ UserId = $UserId; LogonType = $LogonType; RunLevel = $RunLevel }
        return 'principal' }
    function New-ScheduledTaskSettingsSet { param([switch] $AllowStartIfOnBatteries, [switch] $DontStopIfGoingOnBatteries, $ExecutionTimeLimit, $ErrorAction)
        Add-Call 'New-ScheduledTaskSettingsSet' @{ Limit = $ExecutionTimeLimit }
        return 'settings' }
    function Register-ScheduledTask { param($TaskName, $Action, $Principal, $Settings, $ErrorAction)
        if ($global:testFailOn -eq 'register') { throw 'register refused' }
        Add-Call 'Register-ScheduledTask' @{ TaskName = $TaskName; Action = $Action; Principal = $Principal; Settings = $Settings } }
    function Start-ScheduledTask { param($TaskName, $ErrorAction)
        if ($global:testFailOn -eq 'start') { throw 'start refused' }
        Add-Call 'Start-ScheduledTask' @{ TaskName = $TaskName } }
    function Unregister-ScheduledTask { param($TaskName, $Confirm, $ErrorAction) Add-Call 'Unregister-ScheduledTask' @{ TaskName = $TaskName } }

    $env:TEMP = $tempFolder
    $env:TMP = $tempFolder
    function Invoke-Script([string] $Tag, [string] $InstallPath = $app, [int] $Port = 5180) {
        $global:testCalls.Clear()
        $global:LASTEXITCODE = $null
        $global:testOutput = @(& $script -ExpectedTag $Tag -InstallPath $InstallPath -Port $Port)
        return $LASTEXITCODE
    }

    # 1. The task is registered as the current user, limited and interactive, and started, from the temp folder.
    $code = Invoke-Script 'v1.2.4'
    Assert ($code -eq 0) "A valid start did not exit 0 (got $code): $($global:testOutput -join ' ')"
    $register = Get-Calls 'Register-ScheduledTask'
    $start = Get-Calls 'Start-ScheduledTask'
    Assert ($register.Count -eq 1 -and $start.Count -eq 1) "A valid start must register and start exactly one task (calls: $(($global:testCalls | ForEach-Object { $_.Name }) -join ', '))."
    $taskName = $register[0].Detail.TaskName
    Assert ($taskName -match '^SessionInsightsUpdate-[a-f0-9]{32}$') "The task name does not match the updater's pattern: $taskName"
    Assert ($start[0].Detail.TaskName -eq $taskName) 'The task that was started is not the one that was registered.'
    Assert ((Get-Calls 'Unregister-ScheduledTask').Count -eq 0 -and (Get-Calls 'Remove-Item').Count -eq 0) 'A successful start must not clean anything up.'

    $principal = (Get-Calls 'New-ScheduledTaskPrincipal')[0].Detail
    Assert ($principal.UserId -eq [System.Security.Principal.WindowsIdentity]::GetCurrent().Name) 'The task does not run as the current user.'
    Assert ($principal.LogonType -eq 'Interactive' -and $principal.RunLevel -eq 'Limited') 'The task is not interactive and limited.'

    $copy = (Get-Calls 'Copy-Item')[0].Detail
    Assert ($copy.Path -eq (Join-Path $app 'update-release.ps1')) 'The installed updater was not the one copied.'
    Assert ((Split-Path -Parent $copy.Destination) -eq $tempFolder) 'The updater copy is not in the temp folder.'
    Assert ((Split-Path -Leaf $copy.Destination) -match '^SessionInsightsUpdate-[a-f0-9]{32}\.ps1$') 'The updater copy has an unexpected name.'

    $action = (Get-Calls 'New-ScheduledTaskAction')[0].Detail
    Assert ($action.Execute -eq "$env:SystemRoot\System32\conhost.exe") 'The task does not run through conhost.exe.'
    Assert ($action.WorkingDirectory.TrimEnd([char]92) -eq $tempFolder) 'The working directory of the task is not the temp folder.'
    $expectedArguments = "--headless powershell.exe -NoProfile -STA -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$($copy.Destination)`" " +
        "-ExpectedTag `"v1.2.4`" -InstallPath `"$app`" -Port 5180 -UpdateTaskName `"$taskName`""
    Assert ($action.Argument -ceq $expectedArguments) "The task action is not the tray's action. Got: $($action.Argument)"

    # 2. Only a stable tag is accepted, and nothing changes otherwise.
    foreach ($bad in @('1.2.4', 'v1.2', 'v1.2.4-preview', 'v1.2.4.5', 'vx.y.z', 'v1.2.4"; calc', 'v1.2.4 ')) {
        $code = Invoke-Script $bad
        Assert ($code -eq 2) "The tag '$bad' was not refused with exit 2 (got $code)."
        Assert ($global:testCalls.Count -eq 0) "The tag '$bad' changed something."
    }

    # 2b. Digits of other scripts and parts too large for an int are not a tag.
    foreach ($badTag in @("v$([char]0x0663).$([char]0x0663).$([char]0x0663)", 'v1.2.3000000000', 'v2147483648.0.0')) {
        $code = Invoke-Script $badTag
        Assert ($code -eq 2 -and $global:testCalls.Count -eq 0) "The tag '$badTag' was not refused without changes."
    }

    # 3. An install path that could break out of the quoted argument is refused.
    $code = Invoke-Script 'v1.2.4' ($app + '" -Foo "bar')
    Assert ($code -eq 2 -and $global:testCalls.Count -eq 0) 'An install path with a quote was not refused without changes.'

    # 4. A missing updater changes nothing.
    $code = Invoke-Script 'v1.2.4' (Join-Path $scratch 'nothing-here')
    Assert ($code -eq 3 -and $global:testCalls.Count -eq 0) 'A missing updater was not refused with exit 3 and no changes.'

    # 5. A port outside the range is refused by the parameter validation.
    foreach ($port in @(0, 70000)) {
        $refused = $false
        try { Invoke-Script 'v1.2.4' $app $port | Out-Null } catch { $refused = $true }
        Assert ($refused -and $global:testCalls.Count -eq 0) "Port $port was not refused without changes."
    }

    # 6. A failed start unregisters the task and deletes the temp copy.
    $global:testFailOn = 'start'
    $code = Invoke-Script 'v1.2.4'
    Assert ($code -eq 4) "A failed Start-ScheduledTask did not exit 4 (got $code)."
    $registered = (Get-Calls 'Register-ScheduledTask')[0].Detail.TaskName
    Assert ((Get-Calls 'Unregister-ScheduledTask')[0].Detail.TaskName -eq $registered) 'The registered task was not unregistered after a failed start.'
    $copyPath = (Get-Calls 'Copy-Item')[0].Detail.Destination
    Assert ((Get-Calls 'Remove-Item')[0].Detail.Path -eq $copyPath) 'The temp copy of the updater was not deleted after a failed start.'

    # 7. A failed registration deletes the temp copy and leaves no task.
    $global:testFailOn = 'register'
    $code = Invoke-Script 'v1.2.4'
    Assert ($code -eq 4) "A failed Register-ScheduledTask did not exit 4 (got $code)."
    Assert ((Get-Calls 'Start-ScheduledTask').Count -eq 0) 'A task was started after the registration failed.'
    Assert ((Get-Calls 'Remove-Item').Count -eq 1) 'The temp copy was not deleted after a failed registration.'

    # 8. A failed copy registers nothing.
    $global:testFailOn = 'copy'
    $code = Invoke-Script 'v1.2.4'
    Assert ($code -eq 4 -and (Get-Calls 'Register-ScheduledTask').Count -eq 0) 'A failed copy was not refused with exit 4 and no task.'
    $global:testFailOn = $null

    # 9. Structural: no elevation, no shell string, no dynamic code.
    $text = Get-Content -LiteralPath $script -Raw
    Assert ($text -notmatch 'RunLevel\s+Highest|-Verb\s+RunAs|Invoke-Expression|\biex\b|Start-Process') 'start-update.ps1 elevates, starts a process or runs dynamic code.'
    Assert ($text -notmatch '\[string\]\s+\$TempPath') 'start-update.ps1 takes the temp folder as a parameter.'
    Assert ($text -match 'RunLevel Limited') 'start-update.ps1 does not state the Limited run level.'
}
finally {
    # Remove-Item is a recording stub above, so delete the scratch folder directly.
    if (Test-Path -LiteralPath $scratch) { [System.IO.Directory]::Delete($scratch, $true) }
}

'Start update tests passed.'
# The last stubbed run of start-update.ps1 leaves a non-zero $LASTEXITCODE; exit explicitly so a passing run reports
# success whatever the last native command returned (the Actions PowerShell wrapper exits with it).
exit 0
