<#
.SYNOPSIS
  Tests when the tray tells the user about an update, and when it must not (ADR-0024, #479).
.DESCRIPTION
  Plain script with a local Assert, like the other PowerShell tests here. The notice functions and the tray's result
  handler are extracted from tray.ps1 by AST and run against stubs: the registry, the server listener check and the
  notify icon. Nothing here touches the real registry, a real listener or a real notification. Windows PowerShell 5.1
  compatible.
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$trayPath = Join-Path $root 'scripts/tray.ps1'
$tokens = $null
$errors = $null
$trayAst = [System.Management.Automation.Language.Parser]::ParseFile($trayPath, [ref]$tokens, [ref]$errors)
if ($errors.Count) { throw ($errors | Out-String) }

function Assert([bool] $condition, [string] $message) {
    if (-not $condition) { throw $message }
}

foreach ($name in @('Get-StoredNoticeTag', 'Set-StoredNoticeTag', 'Save-NoticeTag', 'Test-NoticeIsNew', 'Get-TestItemVisibility', 'Test-SourceInstallMarker')) {
    $definition = $trayAst.Find({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name
    }, $true)
    if (-not $definition) { throw "$name not found in tray.ps1." }
    Invoke-Expression $definition.Extent.Text
}
$pollCall = $trayAst.Find({
    param($node)
    $node -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and
        $node.Expression.Extent.Text -eq '$pollTimer' -and $node.Member.Value -eq 'add_Tick'
}, $true)
if (-not $pollCall) { throw 'Tray result handler not found.' }
$poll = $pollCall.Arguments[0].ScriptBlock.GetScriptBlock()

# --- Stubs ---
$script:registry = @{}
$script:registryReadFails = $false
$script:registryWriteFails = $false
$script:registryWrites = 0
$script:listenerIsInstalledServer = $true
function Get-ItemPropertyValue {
    param($Path, $Name, $ErrorAction)
    if ($Path -ne 'HKCU:\Software\SessionInsights\Tray' -or $Name -ne 'LastNotifiedUpdateTag') { throw "Unexpected registry read: $Path $Name" }
    if ($script:registryReadFails -or -not $script:registry.ContainsKey($Name)) { throw 'Registry value not readable.' }
    return $script:registry[$Name]
}
function New-Item {
    param($Path, [switch] $Force, $ErrorAction)
    if ($Path -ne 'HKCU:\Software\SessionInsights\Tray') { throw "Unexpected registry key: $Path" }
    if ($script:registryWriteFails) { throw 'Registry key not writable.' }
}
function Set-ItemProperty {
    param($Path, $Name, $Value, $Type, $ErrorAction)
    if ($Path -ne 'HKCU:\Software\SessionInsights\Tray' -or $Name -ne 'LastNotifiedUpdateTag') { throw "Unexpected registry write: $Path $Name" }
    if ($script:registryWriteFails) { throw 'Registry value not writable.' }
    $script:registryWrites++
    $script:registry[$Name] = $Value
}
function Test-InstalledServerListening { param([int] $Port, [string] $ServerExe) return $script:listenerIsInstalledServer }
# The tick also takes a finished notification poll (ADR-0022); no poll runs here, so it has nothing to take.
function Complete-NotificationPoll { }

$Port = 5180
$script:balloons = [System.Collections.Generic.List[string]]::new()
$notify = [pscustomobject]@{}
$notify | Add-Member ScriptMethod ShowBalloonTip { param($timeout, $title, $text, $icon) $script:balloons.Add($text) }
$script:beginCalls = [System.Collections.Generic.List[object]]::new()
$script:beginUpdateCheck = { param($manual) $script:beginCalls.Add($manual) }
$script:probe = $null
$script:versionItem = [pscustomobject]@{ Text = 'Installed version: 1.0.3' }
$script:updateAvailable = [pscustomobject]@{ Text = ''; Visible = $false }
$script:checkForUpdates = [pscustomobject]@{ Enabled = $true; ToolTipText = '' }
$script:testNotification = [pscustomobject]@{ Visible = $false }

function New-Result([hashtable] $overrides = @{}) {
    $result = [ordered]@{ CurrentVersion = '1.0.3'; LatestVersion = '1.0.4'; LatestTag = 'v1.0.4'; Available = $true; CheckError = $null; Fresh = $true }
    foreach ($key in $overrides.Keys) { $result[$key] = $overrides[$key] }
    return [pscustomobject]$result
}

# Runs the tray's result handler once for a finished check with this result.
function Invoke-Handler($result, [bool] $manual) {
    $script:balloons.Clear()
    $script:beginCalls.Clear()
    $script:updateCheckManual = $manual
    $script:checkRequested = $manual
    $script:updateCheckHandle = [pscustomobject]@{ IsCompleted = $true }
    $script:updateCheck = [pscustomobject]@{ Result = $result }
    $script:updateCheck | Add-Member ScriptMethod EndInvoke {
        param($handle)
        if ($this.Result -is [System.Exception]) { throw $this.Result }
        $this.Result
    }
    $script:updateCheck | Add-Member ScriptMethod Dispose {}
    & $poll
}
function Reset-State([bool] $keepRegistry = $false) {
    $script:noticeTagInMemory = $null
    if (-not $keepRegistry) { $script:registry = @{} }
    $script:registryReadFails = $false
    $script:registryWriteFails = $false
    $script:registryWrites = 0
    $script:listenerIsInstalledServer = $true
}

# 1. An automatic read that finds a new tag tells once, and stores the tag.
Reset-State
Invoke-Handler (New-Result) $false
Assert ($script:balloons.Count -eq 1 -and $script:balloons[0] -eq 'Update available: v1.0.4') "An automatic read did not tell once: $($script:balloons -join '|')"
Assert ($script:registry['LastNotifiedUpdateTag'] -ceq 'v1.0.4') 'The told tag was not stored.'
Invoke-Handler (New-Result) $false
Assert ($script:balloons.Count -eq 0) 'The same tag was told twice.'
Assert ($script:updateAvailable.Visible -and $script:updateAvailable.Text -eq 'Update to v1.0.4') 'The menu did not show the update.'

# 2. A restart of the tray (memory gone, registry kept) does not tell again; a newer tag tells again.
Reset-State $true
Invoke-Handler (New-Result) $false
Assert ($script:balloons.Count -eq 0) 'A restart told the same tag again.'
Invoke-Handler (New-Result @{ LatestVersion = '1.0.5'; LatestTag = 'v1.0.5' }) $false
Assert ($script:balloons.Count -eq 1 -and $script:balloons[0] -eq 'Update available: v1.0.5') 'A newer tag did not tell again.'
Assert ($script:registry['LastNotifiedUpdateTag'] -ceq 'v1.0.5') 'The newer tag was not stored.'

# 3. A manual check tells as it does today, with the cached remark when the server did not ask GitHub, and stores the tag.
Reset-State
Invoke-Handler (New-Result) $true
Assert ($script:balloons.Count -eq 1 -and $script:balloons[0] -eq 'Update available: v1.0.4') 'A manual check did not tell.'
Assert ($script:registry['LastNotifiedUpdateTag'] -ceq 'v1.0.4') 'A manual check did not store the tag.'
Invoke-Handler (New-Result) $false
Assert ($script:balloons.Count -eq 0) 'An automatic notice followed a manual one for the same tag.'
Invoke-Handler (New-Result @{ Fresh = $false }) $true
Assert ($script:balloons.Count -eq 1 -and $script:balloons[0] -eq 'Update available: v1.0.4 (checked less than 15 minutes ago)') "A cached manual answer did not say so: $($script:balloons -join '|')"
Invoke-Handler (New-Result @{ Available = $false; LatestTag = $null; LatestVersion = $null }) $true
Assert ($script:balloons.Count -eq 1 -and $script:balloons[0] -eq 'You are up to date.') "A manual check with nothing new did not say so: $($script:balloons -join '|')"
Invoke-Handler (New-Result @{ Available = $false; LatestTag = $null; LatestVersion = $null }) $false
Assert ($script:balloons.Count -eq 0) 'An automatic read with nothing new told something.'

# 4. Errors: a manual check tells, an automatic read stays quiet; both show the text in the tooltip.
Reset-State
Invoke-Handler (New-Result @{ Available = $false; LatestTag = $null; LatestVersion = $null; CheckError = 'GitHub API rate limit reached.' }) $false
Assert ($script:balloons.Count -eq 0 -and $script:checkForUpdates.ToolTipText -like '*rate limit*') 'An automatic read told an error, or hid it from the tooltip.'
Invoke-Handler (New-Result @{ Available = $false; LatestTag = $null; LatestVersion = $null; CheckError = 'GitHub API rate limit reached.' }) $true
Assert ($script:balloons.Count -eq 1 -and $script:balloons[0] -like 'Could not check for updates: GitHub API rate limit reached.*') 'A manual check did not tell the error.'
Invoke-Handler (New-Result @{ CheckError = 'GitHub API rate limit reached.' }) $false
Assert ($script:balloons.Count -eq 0 -and $script:registryWrites -eq 0) 'An automatic read with an error told or stored a tag.'

# 5. The listener on the port is not the installed server: no notice, no stored tag, no menu item (criterion 25).
Reset-State
$script:listenerIsInstalledServer = $false
Invoke-Handler (New-Result) $false
Assert ($script:balloons.Count -eq 0) 'A notice was shown for an answer from a process that is not the installed server.'
Assert ($script:registryWrites -eq 0 -and $script:registry.Count -eq 0 -and -not $script:noticeTagInMemory) 'A tag was stored for an answer from a process that is not the installed server.'
Assert (-not $script:updateAvailable.Visible) 'The menu offered an update from a process that is not the installed server.'
Invoke-Handler (New-Result) $true
Assert ($script:balloons.Count -eq 1 -and $script:balloons[0] -like 'Could not check for updates:*' -and $script:registryWrites -eq 0) 'A manual check trusted a process that is not the installed server.'
$script:listenerIsInstalledServer = $true

# 6. Automatic reads leave "Check for updates" and the version text alone; a click during one starts the live check afterwards.
Reset-State
$script:checkForUpdates.Enabled = $true
$script:versionItem.Text = 'Installed version: 1.0.3'
Invoke-Handler (New-Result @{ Available = $false; LatestTag = $null; LatestVersion = $null }) $false
Assert ($script:checkForUpdates.Enabled) 'An automatic read left "Check for updates" disabled.'
Assert ($script:versionItem.Text -eq 'Installed version: 1.0.3') 'An automatic read changed the version text.'
Assert ($script:beginCalls.Count -eq 0) 'A live check started without a click.'
$script:balloons.Clear()
$script:updateCheckManual = $false
$script:checkRequested = $true
$script:updateCheckHandle = [pscustomobject]@{ IsCompleted = $true }
$script:updateCheck = [pscustomobject]@{}
$script:updateCheck | Add-Member ScriptMethod EndInvoke { param($handle) New-Result @{ Available = $false; LatestTag = $null; LatestVersion = $null } }
$script:updateCheck | Add-Member ScriptMethod Dispose {}
$script:beginCalls.Clear()
& $poll
Assert ($script:beginCalls.Count -eq 1 -and $script:beginCalls[0] -eq $true -and $script:balloons.Count -eq 0) 'A click during an automatic read did not start the live check afterwards, or the read told something.'

# 7. A server that does not answer: the installed version stays, nothing is told by an automatic read.
Reset-State
$script:versionItem.Text = 'x'
$script:installedVersion = '1.0.3'
Invoke-Handler ([System.InvalidOperationException]::new('The local server is unavailable.')) $false
Assert ($script:balloons.Count -eq 0 -and $script:versionItem.Text -like '*1.0.3*server unavailable*') 'An automatic read that failed told something or hid the version.'
Invoke-Handler ([System.InvalidOperationException]::new('The local server is unavailable.')) $true
Assert ($script:balloons.Count -eq 1 -and $script:balloons[0] -like '*local server is unavailable*') 'A manual check did not report the server being unavailable.'

# 8. The registry fails: the memory fallback tells once per tray process.
Reset-State
$script:registryReadFails = $true
$script:registryWriteFails = $true
Invoke-Handler (New-Result) $false
Assert ($script:balloons.Count -eq 1) 'With the registry failing, the first notice was not shown.'
Invoke-Handler (New-Result) $false
Assert ($script:balloons.Count -eq 0) 'With the registry failing, the same tag was told twice in one process.'
Invoke-Handler (New-Result @{ LatestVersion = '1.0.5'; LatestTag = 'v1.0.5' }) $false
Assert ($script:balloons.Count -eq 1) 'With the registry failing, a newer tag was not told.'

# 9. A stored value that is not a tag is ignored, and a tag that is not well-formed is never stored.
Reset-State
$script:registry['LastNotifiedUpdateTag'] = 'v1.0.4; calc'
Assert ($null -eq (Get-StoredNoticeTag)) 'A stored value that is not a tag was returned.'
$script:registry['LastNotifiedUpdateTag'] = 5
Assert ($null -eq (Get-StoredNoticeTag)) 'A stored number was returned as a tag.'
$script:registry = @{}
foreach ($bad in @('1.0.4', 'v1.0.4-preview', "v1.0.4`n", '', $null, "v$([char]0x0663).$([char]0x0663).$([char]0x0663)", 'v1.2.3000000000', 'v2147483648.0.0')) {
    Save-NoticeTag $bad
    Assert (-not $script:registry.ContainsKey('LastNotifiedUpdateTag') -and -not $script:noticeTagInMemory) "A tag that is not well-formed was stored: '$bad'."
    Assert (-not (Test-NoticeIsNew $bad)) "A tag that is not well-formed counted as new: '$bad'."
}

# 10. The only store is the per-user registry value: no file, no token, no network.
$functionText = ($trayAst.FindAll({
    param($node)
    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -in @('Get-StoredNoticeTag', 'Set-StoredNoticeTag', 'Save-NoticeTag', 'Test-NoticeIsNew')
}, $true) | ForEach-Object { $_.Extent.Text }) -join "`n"
Assert ($functionText -notmatch 'ReadAllText|Get-Content|Set-Content|Invoke-RestMethod|Invoke-WebRequest|HKLM') 'The notice store reaches beyond the per-user registry value.'

# 11. "Update to" asks the server for a live check first (#789). Every command the start itself uses is stubbed here, before
# the click handler runs: nothing is copied, registered or started.
$script:started = [System.Collections.Generic.List[string]]::new()
function Copy-Item { }
function New-ScheduledTaskAction { param($Execute, $Argument, $WorkingDirectory) return [pscustomobject]@{ Argument = $Argument } }
function New-ScheduledTaskPrincipal { return [pscustomobject]@{} }
function New-ScheduledTaskSettingsSet { return [pscustomobject]@{} }
function Register-ScheduledTask { param($TaskName, $Action) $script:registeredArgument = $Action.Argument }
function Start-ScheduledTask { $script:started.Add($script:registeredArgument) }

$startAssignment = $trayAst.Find({
    param($node)
    $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and $node.Left.Extent.Text -eq '$script:startUpdate'
}, $true)
if (-not $startAssignment) { throw 'Tray update start not found.' }
# Taken from the parsed file, not from its text, so $PSScriptRoot inside it resolves as it does in the tray.
$script:startUpdate = $startAssignment.Right.Find({
    param($node)
    $node -is [System.Management.Automation.Language.ScriptBlockExpressionAst]
}, $true).ScriptBlock.GetScriptBlock()
$clickCall = $trayAst.Find({
    param($node)
    $node -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and
        $node.Expression.Extent.Text -eq '$updateAvailable' -and $node.Member.Value -eq 'add_Click'
}, $true)
if (-not $clickCall) { throw 'Tray update click handler not found.' }
$click = $clickCall.Arguments[0].ScriptBlock.GetScriptBlock()

$notify | Add-Member NoteProperty Visible $true
$script:updateAvailable = [pscustomobject]@{ Text = 'Update to v1.2.4'; Visible = $true; Enabled = $true }

function New-Offer([string] $version, [hashtable] $overrides = @{}) {
    $values = @{ LatestVersion = $version; LatestTag = "v$version" }
    foreach ($key in $overrides.Keys) { $values[$key] = $overrides[$key] }
    return New-Result $values
}

function Invoke-UpdateClick {
    $script:started.Clear()
    $script:balloons.Clear()
    $script:beginCalls.Clear()
    $script:latestTag = 'v1.2.4'
    & $click
    Assert ($script:started.Count -eq 0) 'The update started before the live check.'
    Assert ($script:beginCalls.Count -eq 1 -and $script:beginCalls[0] -eq $true) 'The click did not ask for a live check.'
    Assert (-not $script:updateAvailable.Enabled) 'The update item could be clicked again during the check.'
}

# A newer release is found: no updater, the menu names it and the notification says what to do.
Reset-State
Invoke-UpdateClick
Invoke-Handler (New-Offer '1.2.5') $true
Assert ($script:started.Count -eq 0) 'The update of an outdated offer started.'
Assert ($script:balloons.Count -eq 1 -and $script:balloons[0] -ceq 'Update not started. v1.2.5 is available now instead of v1.2.4. Choose Update to v1.2.5 in the tray menu.') "The refusal did not say what to do: $($script:balloons -join '|')"
Assert ($script:updateAvailable.Text -eq 'Update to v1.2.5' -and $script:updateAvailable.Visible -and $script:updateAvailable.Enabled) 'The menu did not offer the newer release.'
Assert ($script:registry['LastNotifiedUpdateTag'] -ceq 'v1.2.5') 'The newer tag was not remembered.'

# The same release: the update starts, once, with the offered tag.
Reset-State
Invoke-UpdateClick
Invoke-Handler (New-Offer '1.2.4' @{ Fresh = $false }) $true
Assert ($script:started.Count -eq 1 -and $script:started[0] -like '*-ExpectedTag "v1.2.4"*') 'The update did not start after the check.'
Assert ($script:balloons.Count -eq 0) "A notice was shown for a start: $($script:balloons -join '|')"
Invoke-Handler (New-Offer '1.2.4') $true
Assert ($script:started.Count -eq 1) 'A later check started the update again.'

# A failed check, in each of its three shapes: the update starts and the updater decides.
Reset-State
Invoke-UpdateClick
Invoke-Handler (New-Offer '1.2.4' @{ CheckError = 'GitHub could not be reached. Try again later.' }) $true
Assert ($script:started.Count -eq 1 -and $script:balloons.Count -eq 0) 'An update did not start when GitHub could not be reached.'
Reset-State
Invoke-UpdateClick
Invoke-Handler (New-Result @{ Available = $false; LatestTag = $null; LatestVersion = $null; CheckError = 'The installed application returned an invalid update status.' }) $true
Assert ($script:started.Count -eq 1) 'An update did not start when the server answer was not usable.'
Reset-State
Invoke-UpdateClick
Invoke-Handler ([System.InvalidOperationException]::new('The local server is unavailable.')) $true
Assert ($script:started.Count -eq 1 -and $script:started[0] -like '*-ExpectedTag "v1.2.4"*' -and $script:balloons.Count -eq 0) 'An update did not start when the server did not answer.'

# Nothing is offered any more: no updater.
Reset-State
Invoke-UpdateClick
Invoke-Handler (New-Result @{ Available = $false; LatestTag = $null; LatestVersion = $null }) $true
Assert ($script:started.Count -eq 0 -and $script:balloons.Count -eq 1 -and $script:balloons[0] -ceq 'You are up to date.') 'An update started with nothing to update to.'

# A click while an automatic read runs: the live check follows that read, and only its answer starts the update.
Reset-State
Invoke-UpdateClick
$script:beginCalls.Clear()
Invoke-Handler (New-Offer '1.2.4') $false
Assert ($script:started.Count -eq 0) 'An automatic read started the update.'
Assert ($script:beginCalls.Count -eq 1 -and $script:beginCalls[0] -eq $true) 'No live check followed the automatic read.'
Invoke-Handler (New-Offer '1.2.4') $true
Assert ($script:started.Count -eq 1) 'The update did not start after the live check.'

'Tray update notice tests passed.'
