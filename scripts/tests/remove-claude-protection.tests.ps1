<#
.SYNOPSIS
  Tests that the uninstall removes the "Protect Claude Code settings" deny rules, and only then.
.DESCRIPTION
  Plain script with a local Assert, like the other PowerShell tests here. remove-claude-protection.ps1 runs against a
  stub that stands in for SessionInsights.Web.exe (the real removal is tested in the xUnit suite), in a scratch folder.
  uninstall-task.ps1 is never run whole: it would unregister the real scheduled tasks. Cut-off copies and lifted
  functions of it run against stand-ins (cases 6 and 9), and the rest of its wiring and the installer's is checked
  structurally. Nothing here touches a real Claude Code settings file or the real registry.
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
    $trialLog = Join-Path $trial 'uninstall.log'
    $called = Join-Path $trial 'called.txt'
    $notice = Join-Path $trial 'notice.txt'
    $standIn = "Set-Content -LiteralPath '$called' -Value 'yes'; 'ClaudeProtectionRemoval=ok'"
    $failingStandIn = "Set-Content -LiteralPath '$called' -Value 'yes'; 'ClaudeProtectionRemoval=failed'"

    # Every head runs with stand-ins for Test-Path, Get-Item and Remove-Item that answer for HKCU: paths from files in the
    # scratch folder, because the head removes the tray's registry key (6e). The child process also drops its HKCU: and HKLM:
    # drives, so that a registry cmdlet without a stand-in finds no real hive.
    $keyFlag = Join-Path $trial 'key-exists.txt'
    $parentFlag = Join-Path $trial 'parent-exists.txt'
    $parentOther = Join-Path $trial 'parent-other.txt'
    $keyFails = Join-Path $trial 'key-fails.txt'
    $keyCalls = Join-Path $trial 'key-calls.txt'
    $stubs = @"
Remove-PSDrive -Name HKCU, HKLM -Force -WhatIf:`$false -Confirm:`$false
function Test-Path { param(`$LiteralPath, `$Path, `$PathType)
    `$p = "`$LiteralPath`$Path"
    if (`$p -like 'HKCU:*\Tray') { return (Microsoft.PowerShell.Management\Test-Path -LiteralPath '$keyFlag') }
    if (`$p -like 'HKCU:*') { return (Microsoft.PowerShell.Management\Test-Path -LiteralPath '$parentFlag') }
    Microsoft.PowerShell.Management\Test-Path @PSBoundParameters }
function Get-Item { param(`$LiteralPath, `$Path, `$ErrorAction)
    if ("`$LiteralPath`$Path" -notlike 'HKCU:*') { return Microsoft.PowerShell.Management\Get-Item @PSBoundParameters }
    `$subKeys = 0; `$values = 0
    if (Microsoft.PowerShell.Management\Test-Path -LiteralPath '$keyFlag') { `$subKeys++ }
    if (Microsoft.PowerShell.Management\Test-Path -LiteralPath '$parentOther') {
        if ((Microsoft.PowerShell.Management\Get-Content -LiteralPath '$parentOther') -eq 'value') { `$values++ } else { `$subKeys++ } }
    [pscustomobject]@{ SubKeyCount = `$subKeys; ValueCount = `$values } }
function Remove-Item { param(`$LiteralPath, `$Path, [switch] `$Recurse, [switch] `$Force, `$ErrorAction)
    Add-Content -LiteralPath '$keyCalls' -Value ("`$LiteralPath`$Path recurse=`$(`$Recurse.IsPresent)")
    if (Microsoft.PowerShell.Management\Test-Path -LiteralPath '$keyFails') { throw "Requested registry access is not allowed: `$LiteralPath`$Path" }
    if ("`$LiteralPath`$Path" -like 'HKCU:*\Tray') { Microsoft.PowerShell.Management\Remove-Item -LiteralPath '$keyFlag' -Force }
    else { Microsoft.PowerShell.Management\Remove-Item -LiteralPath '$parentFlag' -Force } }

"@
    Set-Content -LiteralPath (Join-Path $trial 'uninstall-head.ps1') -Value ($head.Replace("`$ErrorActionPreference = 'Stop'", "`$ErrorActionPreference = 'Stop'`r`n" + $stubs) + "`r`nSet-Content -LiteralPath (Join-Path `$PSScriptRoot 'continued.txt') -Value 'yes'`r`n")

    # The head always gets -NoticeFile, so no test ever opens a dialog.
    function Invoke-Head([string[]] $extra = @()) {
        # A head without the stand-ins would remove the real tray key, so it is never started.
        $headText = Get-Content -LiteralPath (Join-Path $trial 'uninstall-head.ps1') -Raw
        Assert ($headText.Contains($stubs)) 'The uninstall head has no registry stand-ins, so it is not run: it would reach the real registry.'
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

    # 6e. The uninstall also removes the tray's per-user registry key (the last notified update tag, ADR-0024), and then its
    #     parent key HKCU:\Software\SessionInsights only when that is empty. It is the uninstall branch only: an update passes
    #     -KeepClaudeProtection and leaves both. The registry is never touched here: the stand-ins above answer for it.
    $keyPath = 'HKCU:\Software\SessionInsights\Tray'
    $parentPath = 'HKCU:\Software\SessionInsights'
    Set-Content -LiteralPath (Join-Path $trial 'remove-claude-protection.ps1') -Value $standIn
    # $other: '' for nothing else under the parent, 'subkey' or 'value' for other content that must keep it.
    function Reset-Key([bool] $exists, [bool] $fails = $false, [string] $other = '', [bool] $parentExists = $true) {
        Remove-Item -LiteralPath $keyFlag, $parentFlag, $parentOther, $keyFails, $keyCalls -Force -ErrorAction SilentlyContinue
        if ($exists) { Set-Content -LiteralPath $keyFlag -Value 'x' }
        if ($parentExists) { Set-Content -LiteralPath $parentFlag -Value 'x' }
        if ($other) { Set-Content -LiteralPath $parentOther -Value $other }
        if ($fails) { Set-Content -LiteralPath $keyFails -Value 'x' }
    }

    Reset-Key $true
    Assert ((Invoke-Head) -eq 0) 'The uninstall head failed with the tray key present.'
    Assert (-not (Test-Path -LiteralPath $keyFlag)) 'An uninstall did not remove the tray registry key.'
    Assert (-not (Test-Path -LiteralPath $parentFlag)) 'An uninstall did not remove the empty SessionInsights registry key.'
    Assert ((@(Get-Content -LiteralPath $keyCalls) -join '|') -eq "$keyPath recurse=True|$parentPath recurse=False") "The uninstall removed something other than the tray key and its empty parent: $(Get-Content -LiteralPath $keyCalls)"
    Assert (Test-Path -LiteralPath (Join-Path $trial 'continued.txt')) 'The uninstall did not go on after removing the tray key.'

    foreach ($other in @('subkey', 'value')) {
        Reset-Key $true $false $other
        Assert ((Invoke-Head) -eq 0) "The uninstall head failed with another $other under the SessionInsights key."
        Assert (-not (Test-Path -LiteralPath $keyFlag)) "With another $other under the parent, the tray key was not removed."
        Assert ((Test-Path -LiteralPath $parentFlag) -and (@(Get-Content -LiteralPath $keyCalls) -join '|') -eq "$keyPath recurse=True") "A SessionInsights key with another $other was removed."
    }

    Reset-Key $true
    Assert ((Invoke-Head @('-KeepClaudeProtection')) -eq 0) 'The uninstall head failed with -KeepClaudeProtection and the tray key present.'
    Assert ((Test-Path -LiteralPath $keyFlag) -and (Test-Path -LiteralPath $parentFlag) -and -not (Test-Path -LiteralPath $keyCalls)) 'An update or reinstall removed a registry key.'

    Reset-Key $false
    Assert ((Invoke-Head) -eq 0) 'The uninstall head failed with a leftover empty parent key.'
    Assert (-not (Test-Path -LiteralPath $parentFlag)) 'An empty parent key left by an earlier run was not removed.'
    Reset-Key $false $false '' $false
    Assert ((Invoke-Head) -eq 0) 'The uninstall head failed with no registry keys.'
    Assert (-not (Test-Path -LiteralPath $keyCalls)) 'The uninstall tried to remove registry keys that are not there.'
    Assert (-not (Test-Path -LiteralPath $trialLog)) 'Missing registry keys were logged as a problem.'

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
    Assert ((Test-Path -LiteralPath $keyFlag) -and (Test-Path -LiteralPath $parentFlag) -and -not (Test-Path -LiteralPath $keyCalls)) '-WhatIf removed a registry key.'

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

    # 9. The own files in a configured data folder (#597). uninstall-task.ps1 is still never run: its functions are lifted
    #    from it and run against stub executables in the scratch folder, and its trap against a cut-off copy.
    $ast = [System.Management.Automation.Language.Parser]::ParseInput($uninstallText, [ref] $null, [ref] $null)
    $functions = $ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $false)
    foreach ($name in @('Test-SameFolder', 'Limit-FolderText', 'New-OwnDataNotice', 'New-NoticeScript', 'Remove-OwnData', 'Invoke-OwnDataRemoval')) {
        $definition = $functions | Where-Object { $_.Name -eq $name }
        Assert ($null -ne $definition) "uninstall-task.ps1 has no function $name."
        Invoke-Expression $definition.Extent.Text
    }

    $own = Join-Path $scratch 'own'
    $ownApp = Join-Path $own 'app'
    New-Item -ItemType Directory -Force -Path $ownApp | Out-Null
    $ownApp = (Get-Item -LiteralPath $ownApp).FullName
    $ownLog = Join-Path $own 'uninstall.log'
    $ownNotice = Join-Path $own 'notice.txt'
    $variable = $env:SessionInsights__DataRoot

    # A stub that records its working folder and arguments, prints a prepared line, writes a path to stderr and exits.
    function New-OwnStub([string] $line, [int] $exitCode, [string] $folder = $ownApp, [string] $extra = '') {
        [System.IO.File]::WriteAllText((Join-Path $folder 'out.json'), $line, [System.Text.Encoding]::ASCII)
        $path = Join-Path $folder 'stub.cmd'
        $content = "@echo off`r`ncd > `"%~dp0cwd.txt`"`r`necho %* > `"%~dp0args.txt`"`r`n$extra`r`ntype `"%~dp0out.json`"`r`necho Unhandled exception in $scratch 1>&2`r`nexit /b $exitCode`r`n"
        [System.IO.File]::WriteAllText($path, $content, [System.Text.Encoding]::ASCII)
        return $path
    }
    function Invoke-Own([string] $exe) {
        Remove-Item -LiteralPath $ownLog, $ownNotice -Force -ErrorAction SilentlyContinue
        Remove-OwnData -ExePath $exe -NoticeFile $ownNotice
    }
    function Get-Notice { if (Test-Path -LiteralPath $ownNotice) { return (Get-Content -LiteralPath $ownNotice -Raw -Encoding UTF8) } return $null }
    function Assert-CleanLog([string] $case) {
        $text = Get-Content -LiteralPath $ownLog -Raw
        Assert ($text -match 'data folder') "${case}: the log does not say what happened."
        Assert ($text -notmatch [regex]::Escape($scratch) -and $text -notmatch 'D:\\' -and $text -notmatch 'jsonl' -and $text -notmatch 'Unhandled') "${case}: the log holds a path, a name or stderr: $text"
    }

    try {
        Remove-Item Env:\SessionInsights__DataRoot -ErrorAction SilentlyContinue

        # 9a. All removed, or nothing configured: no notice. The mode is called on its own, in the install folder.
        foreach ($line in @('{"result":"removed","folder":"D:\\data","left":[]}', '{"result":"notConfigured","folder":null,"left":[]}')) {
            Invoke-Own (New-OwnStub $line 0)
            Assert ($null -eq (Get-Notice)) "A notice was shown for: $line"
            Assert-CleanLog 'All removed'
        }
        Assert ((Get-Content -LiteralPath (Join-Path $ownApp 'args.txt') -Raw).Trim() -eq '--remove-own-data') 'The exe was not called with --remove-own-data alone.'
        Assert ((Get-Content -LiteralPath (Join-Path $ownApp 'cwd.txt') -Raw).Trim() -eq $ownApp) 'The exe was not started in the install folder.'

        # 9b. Something stayed: the notice names the folder and the file, the log neither.
        Invoke-Own (New-OwnStub '{"result":"incomplete","folder":"D:\\data","left":["snapshots\\2026-12.jsonl","token"]}' 1)
        $text = Get-Notice
        Assert ($text -match 'D:\\data' -and $text -match 'snapshots\\2026-12\.jsonl, token' -and $text -match 'stayed') "The notice does not name the folder and the files: $text"
        Assert ((Get-Content -LiteralPath $ownLog -Raw) -match 'incomplete, 2 left') 'The log does not say the result and the count.'
        Assert-CleanLog 'Something stayed'

        Invoke-Own (New-OwnStub '{"result":"unreachable","folder":"D:\\data","left":[]}' 1)
        $text = Get-Notice
        Assert ($text -match 'could not reach' -and $text -match 'D:\\data') "An unreachable folder is not named: $text"
        Assert-CleanLog 'Unreachable'

        # 9c. No usable answer: the general notice. A crash before the mode starts (a broken configuration) gives a large exit
        #     code, no stdout and a path on stderr. The folder is named only when the variable is set.
        $cases = @(
            @{ Name = 'A missing exe'; Exe = { Join-Path $ownApp 'missing.exe' } },
            @{ Name = 'Exit 3'; Exe = { New-OwnStub '{"result":"unexpected","error":"IOException"}' 3 } },
            @{ Name = 'A crash before the mode'; Exe = { New-OwnStub '' -532462766 } },
            @{ Name = 'Bad output'; Exe = { New-OwnStub 'Now listening on http://127.0.0.1' 0 } },
            @{ Name = 'An unknown result'; Exe = { New-OwnStub '{"result":"other","folder":null,"left":[]}' 0 } })
        foreach ($case in $cases) {
            Invoke-Own (& $case.Exe)
            $text = Get-Notice
            Assert ($text -match 'If you configured another data folder, files of Session Insights can still be there\.') "$($case.Name): no general notice: $text"
            Assert ($text -notmatch [regex]::Escape($scratch)) "$($case.Name): the general notice names a path without the variable."
            Assert-CleanLog $case.Name
        }
        $env:SessionInsights__DataRoot = 'D:\from-the-variable'
        Invoke-Own (New-OwnStub '' 3)
        Assert ((Get-Notice) -match 'D:\\from-the-variable') 'The general notice does not name the folder of the variable.'
        Assert-CleanLog 'The variable'
        Remove-Item Env:\SessionInsights__DataRoot

        # 9d. A stub that never ends: the script goes on within the limit, with the general notice.
        $hang = Join-Path $own 'hang'
        New-Item -ItemType Directory -Force -Path $hang | Out-Null
        $hanging = New-OwnStub '' 0 $hang 'ping -n 8 127.0.0.1 >nul'
        Remove-Item -LiteralPath $ownNotice -Force -ErrorAction SilentlyContinue
        $watch = [System.Diagnostics.Stopwatch]::StartNew()
        Remove-OwnData -ExePath $hanging -NoticeFile $ownNotice -TimeoutMilliseconds 1000
        Assert ($watch.Elapsed.TotalSeconds -lt 6) "A hanging exe held the script for $($watch.Elapsed.TotalSeconds) seconds."
        Assert ((Get-Notice) -match 'can still be there') 'A hanging exe gave no general notice.'
        Assert ($uninstallText -match '\[int\] \$TimeoutMilliseconds = 60000') 'The limit is not 60 seconds.'

        # 9e. The notice of the Claude Code rules in the file is kept.
        Set-Content -LiteralPath $ownNotice -Value 'the Claude Code rules notice'
        Remove-OwnData -ExePath (Join-Path $ownApp 'missing.exe') -NoticeFile $ownNotice
        $text = Get-Notice
        Assert ($text -match 'the Claude Code rules notice' -and $text -match 'can still be there') "One notice overwrote the other: $text"

        # 9f. 500 long names with non-ASCII characters: the command stays below what Windows allows.
        $letter = [string][char]0x00E4
        $names = 1..500 | ForEach-Object { 'snapshots\' + ($letter * 200) + $_ }
        $text = New-OwnDataNotice ('D:\' + ($letter * 2000)) $names
        Assert ($text.Length -le 3000) "The notice is $($text.Length) characters."
        Assert ($text -match 'and \d+ more') 'The notice does not say how many names it leaves out.'
        $command = [Convert]::ToBase64String([System.Text.Encoding]::Unicode.GetBytes((New-NoticeScript $text)))
        Assert ($command.Length + 300 -lt 32767) "The command line is $($command.Length) characters."
        $short = New-OwnDataNotice 'D:\data' (1..500 | ForEach-Object { "f$_" })
        Assert ($short -match 'f20 and 480 more' -and $short -notmatch 'f21') "More than 20 names are shown: $short"

        # 9g. A name with straight and typographic quotes appears literally and runs nothing. The box is replaced by a file.
        $quotes = "a'b" + [char]0x2019 + '; Set-Content ran.txt x; ' + [char]0x2018 + [char]0x201C + '$(Set-Content ran.txt x)"'
        $text = New-OwnDataNotice 'D:\data' @($quotes)
        $shown = Join-Path $own 'shown.txt'
        $show = New-NoticeScript $text
        $box = "[void] [System.Windows.Forms.MessageBox]::Show(`$owner, `$text, 'Session Insights', 'OK', 'Warning')"
        Assert ($show.Contains($box)) 'The notice script does not show the decoded text in a message box.'
        Assert (-not $show.Contains('Set-Content ran.txt')) 'The text is in the command itself.'
        $show = "`$ProgressPreference = 'SilentlyContinue'; " + $show.Replace($box, "[System.IO.File]::WriteAllText('$shown', `$text, [System.Text.Encoding]::UTF8)")
        Push-Location $own
        try { & powershell.exe -NoProfile -EncodedCommand ([Convert]::ToBase64String([System.Text.Encoding]::Unicode.GetBytes($show))) | Out-Null }
        finally { Pop-Location }
        Assert ([System.IO.File]::ReadAllText($shown, [System.Text.Encoding]::UTF8) -ceq $text) 'The text did not arrive literally.'
        Assert (-not (Test-Path -LiteralPath (Join-Path $own 'ran.txt'))) 'A file name ran as a command.'

        # 9j. The box itself: Start-Process is replaced by a function that records the call, so that a start with a wrong
        #     program, parameter or command line fails here. A very long value of the variable is cut, as the folder is in the
        #     other notice: an uncut one gives a command line that Windows refuses.
        $started = New-Object System.Collections.ArrayList
        function Start-Process {
            [CmdletBinding()]
            param([string] $FilePath, [string[]] $ArgumentList, [System.Diagnostics.ProcessWindowStyle] $WindowStyle)
            [void] $started.Add(@{ FilePath = $FilePath; Arguments = $ArgumentList; WindowStyle = "$WindowStyle" })
        }
        try {
            $long = 'D:\' + ($letter * 6000)
            $cut = $long.Substring(0, 1000) + '...'
            foreach ($case in @(
                    @{ Name = 'A named file'; Variable = $null; Exe = { New-OwnStub '{"result":"incomplete","folder":"D:\\data","left":["token"]}' 1 }; Expected = 'D:\data: token' },
                    @{ Name = 'The general notice'; Variable = $long; Exe = { Join-Path $ownApp 'missing.exe' }; Expected = "The folder is $cut." })) {
                $started.Clear()
                if ($case.Variable) { $env:SessionInsights__DataRoot = $case.Variable }
                Remove-OwnData -ExePath (& $case.Exe) -NoticeFile ''
                Remove-Item Env:\SessionInsights__DataRoot -ErrorAction SilentlyContinue
                Assert ($started.Count -eq 1) "$($case.Name): the box was not started once."
                $call = $started[0]
                Assert ((Split-Path -Leaf $call.FilePath) -eq 'powershell.exe' -and (Test-Path -LiteralPath $call.FilePath -PathType Leaf)) "$($case.Name): no such program: $($call.FilePath)"
                Assert ($call.WindowStyle -eq 'Hidden') "$($case.Name): the window is not hidden."
                Assert ($call.Arguments[-2] -eq '-EncodedCommand') "$($case.Name): no encoded command: $($call.Arguments)"
                $length = ($call.FilePath + ' ' + ($call.Arguments -join ' ')).Length
                Assert ($length -lt 32767) "$($case.Name): the command line is $length characters."
                $sent = [System.Text.Encoding]::Unicode.GetString([Convert]::FromBase64String($call.Arguments[-1]))
                Assert ($sent -match "FromBase64String\('([^']+)'\)") "$($case.Name): the command holds no text."
                $text = [System.Text.Encoding]::Unicode.GetString([Convert]::FromBase64String($Matches[1]))
                Assert ($sent -ceq (New-NoticeScript $text)) "$($case.Name): the command is not the notice script."
                Assert ($text.Contains($case.Expected) -and $text.Length -le 3000) "$($case.Name): wrong text of $($text.Length) characters."
            }
        }
        finally { Remove-Item Function:\Start-Process }

        # 9h. When it runs: only the installed script, not with -KeepClaudeProtection or -WhatIf, once, also after an earlier
        #     step threw, and the error still comes out. The copy is cut off before anything that removes something.
        $start = $uninstallText.IndexOf("if (-not `$KeepClaudeProtection -and `$PSCmdlet.ShouldProcess('Claude Code settings'")
        Assert ($start -gt 0 -and $uninstallText.IndexOf('function Invoke-OwnDataRemoval') -lt $start -and $uninstallText.IndexOf('trap {') -lt $start) 'The function and the trap must be above the first step that can throw.'
        $calls = Join-Path $own 'calls.txt'
        $record = "`r`nfunction Remove-OwnData([string] `$ExePath, [string] `$NoticeFile) { Add-Content -LiteralPath '$calls' -Value `$ExePath }`r`n"
        $installed = Join-Path $ownApp 'uninstall-head.ps1'
        $elsewhere = Join-Path $own 'uninstall-head.ps1'
        function Invoke-Cut([string] $script, [string] $body, [string[]] $extra = @(), [string] $install = $ownApp) {
            Remove-Item -LiteralPath $calls -Force -ErrorAction SilentlyContinue
            Set-Content -LiteralPath $script -Value ($uninstallText.Substring(0, $start) + $record + $body)
            $errors = Join-Path $own 'errors.txt'
            $arguments = @('-NoProfile', '-File', "`"$script`"", '-InstallPath', "`"$install`"") + $extra
            $process = Start-Process powershell.exe -ArgumentList $arguments -Wait -PassThru -NoNewWindow -RedirectStandardError $errors -RedirectStandardOutput (Join-Path $own 'out.txt')
            return @{ ExitCode = $process.ExitCode; Errors = [string] (Get-Content -LiteralPath $errors -Raw); Calls = @(Get-Content -LiteralPath $calls -ErrorAction SilentlyContinue) }
        }
        $run = Invoke-Cut $installed 'Invoke-OwnDataRemoval; Invoke-OwnDataRemoval'
        Assert ($run.ExitCode -eq 0 -and $run.Calls.Count -eq 1 -and $run.Calls[0] -eq (Join-Path $ownApp 'SessionInsights.Web.exe')) "The installed script did not remove once: $($run.Calls) $($run.Errors)"
        $run = Invoke-Cut $installed 'Invoke-OwnDataRemoval' @() ($ownApp.ToUpperInvariant() + '\.')
        Assert ($run.Calls.Count -eq 1) 'Another case and another spelling are not seen as the install folder.'
        foreach ($switch in @('-KeepClaudeProtection', '-WhatIf')) {
            $run = Invoke-Cut $installed 'Invoke-OwnDataRemoval' @($switch)
            Assert ($run.Calls.Count -eq 0) "$switch still removed."
            $run = Invoke-Cut $installed 'throw "boom"' @($switch)
            Assert ($run.Calls.Count -eq 0) "$switch still removed after a failed step."
        }
        $run = Invoke-Cut $elsewhere 'Invoke-OwnDataRemoval'
        Assert ($run.Calls.Count -eq 0) 'A script outside the install folder removed data.'
        $run = Invoke-Cut $installed 'throw "boom"'
        Assert ($run.Calls.Count -eq 1) 'A failed step lost the removal.'
        Assert ($run.ExitCode -ne 0 -and $run.Errors -match 'boom') "The error of a failed step did not come out: $($run.ExitCode) $($run.Errors)"
        $run = Invoke-Cut $installed 'Invoke-OwnDataRemoval; throw "boom"'
        Assert ($run.Calls.Count -eq 1) 'The removal ran twice.'

        # 9i. The removal is the last step, after the server and the tray are stopped.
        $call = $uninstallText.LastIndexOf('Invoke-OwnDataRemoval')
        Assert ($call -gt $uninstallText.IndexOf("'Stop tray process'") -and $call -gt $uninstallText.IndexOf("'Stop process'")) 'The removal comes before the server and the tray are stopped.'
    }
    finally {
        if ($variable) { $env:SessionInsights__DataRoot = $variable } else { Remove-Item Env:\SessionInsights__DataRoot -ErrorAction SilentlyContinue }
    }

    Write-Host 'Claude protection removal tests passed.'
}
finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
}
