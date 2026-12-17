<#
.SYNOPSIS
  Tests that the uninstall removes the "Protect Claude Code settings" deny rules, and only then.
.DESCRIPTION
  Plain script with a local Assert, like the other PowerShell tests here. remove-claude-protection.ps1 runs against a
  stub that stands in for SessionInsights.Web.exe (the real removal is tested in the xUnit suite), in a scratch folder.
  uninstall-task.ps1 is never run: it would unregister the real scheduled tasks, so its wiring and the installer's
  are checked structurally. Nothing here touches a real Claude Code settings file.
#>
$ErrorActionPreference = 'Stop'

$scriptsRoot = Split-Path -Parent $PSScriptRoot
$repoRoot = Split-Path -Parent $scriptsRoot
$removeScript = Join-Path $scriptsRoot 'remove-claude-protection.ps1'

function Assert([bool] $condition, [string] $message) {
    if (-not $condition) { throw $message }
}

$scratch = Join-Path ([System.IO.Path]::GetTempPath()) ('SessionInsights-removal-test-' + [guid]::NewGuid().ToString('N'))
try {
    $app = Join-Path $scratch 'app'
    New-Item -ItemType Directory -Force -Path $app | Out-Null
    $log = Join-Path $scratch 'uninstall.log'
    $argsFile = Join-Path $scratch 'args.txt'

    function New-Stub([string] $name, [int] $exitCode, [string] $line) {
        $path = Join-Path $app $name
        $content = "@echo off`r`necho %* > `"$argsFile`"`r`necho $line`r`nexit /b $exitCode`r`n"
        [System.IO.File]::WriteAllText($path, $content, [System.Text.Encoding]::ASCII)
        return $path
    }

    # 1. It runs the exe with the one-shot flag and logs a path-free outcome.
    $ok = New-Stub 'ok.cmd' 0 'Claude Code settings: the deny rules of Session Insights are removed, if they were there.'
    $outcome = @(& $removeScript -InstallPath $app -ExePath $ok -LogPath $log)
    Assert ($LASTEXITCODE -eq 0) 'The removal script did not exit 0 after a successful run.'
    Assert (($outcome -join ',') -eq 'ClaudeProtectionRemoval=ok') "A successful removal did not report ok: $($outcome -join ',')"
    Assert ((Get-Content -LiteralPath $argsFile -Raw).Trim() -eq '--remove-claude-protection') 'The removal script did not pass --remove-claude-protection to the exe.'
    $text = Get-Content -LiteralPath $log -Raw
    Assert ($text -match 'exit code 0') 'The log does not say the exit code.'
    Assert ($text -match 'are removed') 'The log does not carry the message of the exe.'

    # 2. A failing exe never stops the uninstall: exit 0, and the failure is logged without a path.
    Remove-Item -LiteralPath $log -Force
    $failing = New-Stub 'fail.cmd' 1 'Claude Code settings: not changed. The settings file is not valid JSON.'
    $outcome = @(& $removeScript -InstallPath $app -ExePath $failing -LogPath $log)
    Assert ($LASTEXITCODE -eq 0) 'A failing removal made the script fail, which would block the uninstall.'
    Assert (($outcome -join ',') -eq 'ClaudeProtectionRemoval=failed') "A failed removal did not report failed: $($outcome -join ',')"
    $text = Get-Content -LiteralPath $log -Raw
    Assert ($text -match 'exit code 1') 'The failure is not in the log.'
    Assert ($text -notmatch [regex]::Escape($scratch)) 'The log names a path.'

    # 3. An exit code the app does not define is logged as a code only, never its output (which could hold a path).
    Remove-Item -LiteralPath $log -Force
    $crash = New-Stub 'crash.cmd' 255 "Unhandled exception at $scratch"
    $outcome = @(& $removeScript -InstallPath $app -ExePath $crash -LogPath $log)
    Assert (($outcome -join ',') -eq 'ClaudeProtectionRemoval=failed') "A crashed removal did not report failed: $($outcome -join ',')"
    $text = Get-Content -LiteralPath $log -Raw
    Assert ($text -match 'exit code 255') 'An unknown exit code is not logged.'
    Assert ($text -notmatch [regex]::Escape($scratch)) 'The output of a crashed exe reached the log.'

    # 4. A missing exe is skipped quietly and does not throw.
    Remove-Item -LiteralPath $log -Force
    $outcome = @(& $removeScript -InstallPath $app -ExePath (Join-Path $app 'missing.exe') -LogPath $log)
    Assert ($LASTEXITCODE -eq 0) 'A missing exe made the removal script fail.'
    Assert (($outcome -join ',') -eq 'ClaudeProtectionRemoval=failed') "A missing exe did not report failed: $($outcome -join ',')"
    Assert ((Get-Content -LiteralPath $log -Raw) -match 'skipped') 'A missing exe is not logged as skipped.'

    # 5. The default exe and log are the install folder's and the data folder's.
    $params = (Get-Command $removeScript).Parameters
    Assert ($params.ContainsKey('InstallPath') -and $params.ContainsKey('ExePath') -and $params.ContainsKey('LogPath')) 'The removal script lost a parameter.'
    $removeText = Get-Content -LiteralPath $removeScript -Raw
    Assert ($removeText -match "SessionInsights\.Web\.exe" -and $removeText -match "'--remove-claude-protection'") 'The removal script does not run the exe with the one-shot flag.'
    Assert ($removeText -match "uninstall\.log") 'The removal script does not log to the uninstall log.'

    # 6. The uninstall script removes the rules by default (an old installer's uninstall command has no switch), unless it is
    #    told to keep them, and does so before anything that can throw. It is never run whole here, because it would unregister
    #    the real scheduled tasks: a copy cut off before that part runs against stand-ins in the scratch folder.
    $uninstallText = Get-Content -LiteralPath (Join-Path $scriptsRoot 'uninstall-task.ps1') -Raw
    Assert ($uninstallText -match '\[switch\] \$KeepClaudeProtection') 'uninstall-task.ps1 has no -KeepClaudeProtection switch.'
    Assert ($uninstallText -notmatch 'RemoveClaudeProtection') 'uninstall-task.ps1 still has the old -RemoveClaudeProtection switch.'
    $cut = $uninstallText.IndexOf('if (Get-ScheduledTask')
    Assert ($cut -gt 0 -and $uninstallText.IndexOf('remove-claude-protection.ps1') -lt $cut) 'The removal must come before the steps that can throw.'
    $head = $uninstallText.Substring(0, $cut)

    $trial = Join-Path $scratch 'trial'
    New-Item -ItemType Directory -Force -Path (Join-Path $trial 'app') | Out-Null
    Set-Content -LiteralPath (Join-Path $trial 'uninstall-head.ps1') -Value ($head + "`r`nSet-Content -LiteralPath (Join-Path `$PSScriptRoot 'continued.txt') -Value 'yes'`r`n")
    $trialLog = Join-Path $trial 'uninstall.log'
    $called = Join-Path $trial 'called.txt'
    $notice = Join-Path $trial 'notice.txt'
    $standIn = "Set-Content -LiteralPath '$called' -Value 'yes'; 'ClaudeProtectionRemoval=ok'"
    $failingStandIn = "Set-Content -LiteralPath '$called' -Value 'yes'; 'ClaudeProtectionRemoval=failed'"
    # The head always gets -NoticeFile, so no test ever opens a dialog.
    function Invoke-Head([string[]] $extra = @()) {
        Remove-Item -LiteralPath $called, $trialLog, $notice, (Join-Path $trial 'continued.txt') -Force -ErrorAction SilentlyContinue
        & powershell.exe -NoProfile -File (Join-Path $trial 'uninstall-head.ps1') -InstallPath (Join-Path $trial 'app') -NoticeFile $notice @extra | Out-Null
        return $LASTEXITCODE
    }
    function Assert-Notice([string] $case) {
        Assert (Test-Path -LiteralPath $notice) "${case}: the user is not told that the rules may still be there."
        $text = Get-Content -LiteralPath $notice -Raw
        Assert ($text -match '/permissions' -and $text -match 'could not remove') "${case}: the notice does not say what happened and what to do."
        Assert ($text -match 'SessionInsights app and tools folders' -and $text -match 'settings\.json') "${case}: the notice does not say which three rules to remove."
        Assert ($text -notmatch [regex]::Escape($scratch) -and $text -notmatch 'Edit\(') "${case}: the notice names a path or a rule."
    }

    # 6a. An uninstall command with no switch, as an installer from before this change recorded it, removes the rules.
    Set-Content -LiteralPath (Join-Path $trial 'remove-claude-protection.ps1') -Value $standIn
    Assert ((Invoke-Head) -eq 0) 'The uninstall head failed with no switch.'
    Assert (Test-Path -LiteralPath $called) 'An uninstall with no switch did not remove the rules.'
    Assert (Test-Path -LiteralPath (Join-Path $trial 'continued.txt')) 'The uninstall did not go on after the removal.'
    Assert (-not (Test-Path -LiteralPath $notice)) 'A successful removal still showed a notice.'

    # 6a2. A removal that reports failed tells the user, after which the uninstall goes on (#453).
    Set-Content -LiteralPath (Join-Path $trial 'remove-claude-protection.ps1') -Value $failingStandIn
    Assert ((Invoke-Head) -eq 0) 'The uninstall head failed after a failed removal.'
    Assert (Test-Path -LiteralPath (Join-Path $trial 'continued.txt')) 'The uninstall did not go on after a failed removal.'
    Assert-Notice 'A failed removal'

    # 6a3. A removal that reports nothing counts as failed.
    Set-Content -LiteralPath (Join-Path $trial 'remove-claude-protection.ps1') -Value "Set-Content -LiteralPath '$called' -Value 'yes'"
    Assert ((Invoke-Head) -eq 0) 'The uninstall head failed after a silent removal.'
    Assert-Notice 'A removal that reports nothing'
    Set-Content -LiteralPath (Join-Path $trial 'remove-claude-protection.ps1') -Value $failingStandIn

    # 6b. An update or a reinstall passes -KeepClaudeProtection and leaves them.
    Assert ((Invoke-Head @('-KeepClaudeProtection')) -eq 0) 'The uninstall head failed with -KeepClaudeProtection.'
    Assert (-not (Test-Path -LiteralPath $called)) '-KeepClaudeProtection still removed the rules.'
    Assert (-not (Test-Path -LiteralPath $notice)) '-KeepClaudeProtection showed a notice.'
    Assert (Test-Path -LiteralPath (Join-Path $trial 'continued.txt')) 'The uninstall did not go on with -KeepClaudeProtection.'

    # 6c. A removal script that is missing never stops the uninstall; the skip is logged without a path.
    Remove-Item -LiteralPath (Join-Path $trial 'remove-claude-protection.ps1') -Force
    Assert ((Invoke-Head) -eq 0) 'A missing removal script stopped the uninstall.'
    Assert (Test-Path -LiteralPath (Join-Path $trial 'continued.txt')) 'The uninstall did not go on after a missing removal script.'
    $skipLog = Get-Content -LiteralPath $trialLog -Raw
    Assert ($skipLog -match 'skipped, the removal script is not there') 'A missing removal script is not logged.'
    Assert ($skipLog -notmatch [regex]::Escape($scratch)) 'The log names a path.'
    Assert-Notice 'A missing removal script'

    # 6d. A removal script that does not parse, or throws, never stops the uninstall either.
    foreach ($broken in @('if ( {{{ not powershell', 'throw "boom in $PSScriptRoot"')) {
        Set-Content -LiteralPath (Join-Path $trial 'remove-claude-protection.ps1') -Value $broken
        Assert ((Invoke-Head) -eq 0) 'A broken removal script stopped the uninstall.'
        Assert (Test-Path -LiteralPath (Join-Path $trial 'continued.txt')) 'The uninstall did not go on after a broken removal script.'
        $brokenLog = Get-Content -LiteralPath $trialLog -Raw
        Assert ($brokenLog -match 'skipped, the removal script failed') 'A broken removal script is not logged.'
        Assert ($brokenLog -notmatch [regex]::Escape($scratch) -and $brokenLog -notmatch 'boom') 'The log of a broken removal script names a path or the error text.'
        Assert-Notice 'A broken removal script'
    }

    # 6e. The uninstall also removes the tray's per-user registry key (the last notified update tag, ADR-0024). It is the
    #     uninstall branch only: an update passes -KeepClaudeProtection and leaves the key. The registry is never touched
    #     here: the head runs with stand-ins for Test-Path and Remove-Item that answer for HKCU: paths from files.
    $keyPath = 'HKCU:\Software\SessionInsights\Tray'
    $keyFlag = Join-Path $trial 'key-exists.txt'
    $keyFails = Join-Path $trial 'key-fails.txt'
    $keyCalls = Join-Path $trial 'key-calls.txt'
    $stubs = @"
function Test-Path { param(`$LiteralPath, `$Path, `$PathType)
    if ("`$LiteralPath`$Path" -like 'HKCU:*') { return (Microsoft.PowerShell.Management\Test-Path -LiteralPath '$keyFlag') }
    Microsoft.PowerShell.Management\Test-Path @PSBoundParameters }
function Remove-Item { param(`$LiteralPath, `$Path, [switch] `$Recurse, [switch] `$Force, `$ErrorAction)
    Add-Content -LiteralPath '$keyCalls' -Value ("`$LiteralPath`$Path recurse=`$(`$Recurse.IsPresent)")
    if (Microsoft.PowerShell.Management\Test-Path -LiteralPath '$keyFails') { throw "Requested registry access is not allowed: `$LiteralPath`$Path" }
    Microsoft.PowerShell.Management\Remove-Item -LiteralPath '$keyFlag' -Force }

"@
    Set-Content -LiteralPath (Join-Path $trial 'uninstall-head.ps1') -Value ($head.Replace("`$ErrorActionPreference = 'Stop'", "`$ErrorActionPreference = 'Stop'`r`n" + $stubs) + "`r`nSet-Content -LiteralPath (Join-Path `$PSScriptRoot 'continued.txt') -Value 'yes'`r`n")
    Set-Content -LiteralPath (Join-Path $trial 'remove-claude-protection.ps1') -Value $standIn
    function Reset-Key([bool] $exists, [bool] $fails = $false) {
        Remove-Item -LiteralPath $keyFlag, $keyFails, $keyCalls -Force -ErrorAction SilentlyContinue
        if ($exists) { Set-Content -LiteralPath $keyFlag -Value 'x' }
        if ($fails) { Set-Content -LiteralPath $keyFails -Value 'x' }
    }

    Reset-Key $true
    Assert ((Invoke-Head) -eq 0) 'The uninstall head failed with the tray key present.'
    Assert (-not (Test-Path -LiteralPath $keyFlag)) 'An uninstall did not remove the tray registry key.'
    Assert ((Get-Content -LiteralPath $keyCalls) -eq "$keyPath recurse=True") "The uninstall removed something other than the tray key: $(Get-Content -LiteralPath $keyCalls)"
    Assert (Test-Path -LiteralPath (Join-Path $trial 'continued.txt')) 'The uninstall did not go on after removing the tray key.'

    Reset-Key $true
    Assert ((Invoke-Head @('-KeepClaudeProtection')) -eq 0) 'The uninstall head failed with -KeepClaudeProtection and the tray key present.'
    Assert ((Test-Path -LiteralPath $keyFlag) -and -not (Test-Path -LiteralPath $keyCalls)) 'An update or reinstall removed the tray registry key.'

    Reset-Key $false
    Assert ((Invoke-Head) -eq 0) 'The uninstall head failed with no tray key.'
    Assert (-not (Test-Path -LiteralPath $keyCalls)) 'The uninstall tried to remove a tray key that is not there.'
    Assert (-not (Test-Path -LiteralPath $trialLog)) 'A missing tray key was logged as a problem.'

    Reset-Key $true $true
    Assert ((Invoke-Head) -eq 0) 'A failing registry removal made the uninstall fail.'
    Assert (Test-Path -LiteralPath (Join-Path $trial 'continued.txt')) 'The uninstall did not go on after a failing registry removal.'
    $keyLog = Get-Content -LiteralPath $trialLog -Raw
    Assert ($keyLog -match 'tray settings: skipped, the registry key could not be removed') 'A failing registry removal is not logged.'
    Assert ($keyLog -notmatch [regex]::Escape($scratch) -and $keyLog -notmatch 'HKCU' -and $keyLog -notmatch 'not allowed') 'The log of a failing registry removal names a path or the error text.'
    Assert (-not (Test-Path -LiteralPath $notice)) 'A failing registry removal showed the Claude Code notice.'

    # With -WhatIf nothing is removed.
    Reset-Key $true
    Assert ((Invoke-Head @('-WhatIf')) -eq 0) 'The uninstall head failed with -WhatIf.'
    Assert ((Test-Path -LiteralPath $keyFlag) -and -not (Test-Path -LiteralPath $keyCalls)) '-WhatIf removed the tray registry key.'
    Set-Content -LiteralPath (Join-Path $trial 'uninstall-head.ps1') -Value ($head + "`r`nSet-Content -LiteralPath (Join-Path `$PSScriptRoot 'continued.txt') -Value 'yes'`r`n")

    # 7. Every caller of uninstall-task.ps1 that is not the uninstall passes -KeepClaudeProtection, and the uninstall command has no switch.
    $installer = Get-Content -LiteralPath (Join-Path $scriptsRoot 'installer/SessionInsights.iss') -Raw
    Assert ($installer -match '(?m)^\[UninstallRun\][^\[]*uninstall-task\.ps1"" -InstallPath ""\{app\}"""; Flags') 'The [UninstallRun] command is not the plain uninstall-task.ps1 call.'
    Assert ($installer -notmatch 'RemoveClaudeProtection') 'The installer still mentions the old switch.'
    Assert ($installer -match "RunScript\('uninstall-task\.ps1', '[^\r\n]*-KeepClaudeProtection'\)") 'PrepareToInstall removes the rules when it stops an existing install.'
    $callers = Get-ChildItem -LiteralPath $scriptsRoot -Filter '*.ps1' -File | Where-Object { $_.Name -ne 'uninstall-task.ps1' }
    foreach ($file in $callers) {
        foreach ($line in (Get-Content -LiteralPath $file.FullName | Where-Object { $_ -match "uninstall-task\.ps1'?\)?\s+-" })) {
            Assert ($line -match '-KeepClaudeProtection') "$($file.Name) calls uninstall-task.ps1 without -KeepClaudeProtection."
        }
    }
    Assert ((Get-Content -LiteralPath (Join-Path $scriptsRoot 'update.ps1') -Raw) -match "uninstall-task\.ps1'\) -InstallPath \`$InstallPath -KeepClaudeProtection") 'update.ps1 does not keep the rules.'
    Assert ((Get-Content -LiteralPath (Join-Path $scriptsRoot 'update-release.ps1') -Raw) -notmatch 'uninstall-task') 'The release updater runs uninstall-task.ps1.'

    # 8. The script ships next to uninstall-task.ps1, where the uninstaller runs it from.
    $workflow = Get-Content -LiteralPath (Join-Path $repoRoot '.github/workflows/package-release.yml') -Raw
    Assert ($workflow -match 'cp scripts/remove-claude-protection\.ps1 release/app/remove-claude-protection\.ps1') 'The packaging workflow does not ship remove-claude-protection.ps1 in the app folder.'

    Write-Host 'Claude protection removal tests passed.'
}
finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
}
