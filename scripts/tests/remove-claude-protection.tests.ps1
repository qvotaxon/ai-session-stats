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
    & $removeScript -InstallPath $app -ExePath $ok -LogPath $log
    Assert ($LASTEXITCODE -eq 0) 'The removal script did not exit 0 after a successful run.'
    Assert ((Get-Content -LiteralPath $argsFile -Raw).Trim() -eq '--remove-claude-protection') 'The removal script did not pass --remove-claude-protection to the exe.'
    $text = Get-Content -LiteralPath $log -Raw
    Assert ($text -match 'exit code 0') 'The log does not say the exit code.'
    Assert ($text -match 'are removed') 'The log does not carry the message of the exe.'

    # 2. A failing exe never stops the uninstall: exit 0, and the failure is logged without a path.
    Remove-Item -LiteralPath $log -Force
    $failing = New-Stub 'fail.cmd' 1 'Claude Code settings: not changed. The settings file is not valid JSON.'
    & $removeScript -InstallPath $app -ExePath $failing -LogPath $log
    Assert ($LASTEXITCODE -eq 0) 'A failing removal made the script fail, which would block the uninstall.'
    $text = Get-Content -LiteralPath $log -Raw
    Assert ($text -match 'exit code 1') 'The failure is not in the log.'
    Assert ($text -notmatch [regex]::Escape($scratch)) 'The log names a path.'

    # 3. An exit code the app does not define is logged as a code only, never its output (which could hold a path).
    Remove-Item -LiteralPath $log -Force
    $crash = New-Stub 'crash.cmd' 255 "Unhandled exception at $scratch"
    & $removeScript -InstallPath $app -ExePath $crash -LogPath $log
    $text = Get-Content -LiteralPath $log -Raw
    Assert ($text -match 'exit code 255') 'An unknown exit code is not logged.'
    Assert ($text -notmatch [regex]::Escape($scratch)) 'The output of a crashed exe reached the log.'

    # 4. A missing exe is skipped quietly and does not throw.
    Remove-Item -LiteralPath $log -Force
    & $removeScript -InstallPath $app -ExePath (Join-Path $app 'missing.exe') -LogPath $log
    Assert ($LASTEXITCODE -eq 0) 'A missing exe made the removal script fail.'
    Assert ((Get-Content -LiteralPath $log -Raw) -match 'skipped') 'A missing exe is not logged as skipped.'

    # 5. The default exe and log are the install folder's and the data folder's.
    $params = (Get-Command $removeScript).Parameters
    Assert ($params.ContainsKey('InstallPath') -and $params.ContainsKey('ExePath') -and $params.ContainsKey('LogPath')) 'The removal script lost a parameter.'
    $removeText = Get-Content -LiteralPath $removeScript -Raw
    Assert ($removeText -match "SessionInsights\.Web\.exe" -and $removeText -match "'--remove-claude-protection'") 'The removal script does not run the exe with the one-shot flag.'
    Assert ($removeText -match "uninstall\.log") 'The removal script does not log to the uninstall log.'

    # 6. The uninstall script removes the rules only when asked, and before it can fail on anything else.
    $uninstallText = Get-Content -LiteralPath (Join-Path $scriptsRoot 'uninstall-task.ps1') -Raw
    Assert ($uninstallText -match '\[switch\] \$RemoveClaudeProtection') 'uninstall-task.ps1 has no -RemoveClaudeProtection switch.'
    Assert ($uninstallText -match 'if \(\$RemoveClaudeProtection -and') 'uninstall-task.ps1 does not gate the removal on the switch.'
    Assert ($uninstallText.IndexOf('remove-claude-protection.ps1') -lt $uninstallText.IndexOf('Get-ScheduledTask')) 'The removal must come before the steps that can throw.'

    # 7. Only the uninstaller passes the switch, never an update or a reinstall.
    $installer = Get-Content -LiteralPath (Join-Path $scriptsRoot 'installer/SessionInsights.iss') -Raw
    Assert ($installer -match '(?m)^\[UninstallRun\][^\[]*uninstall-task\.ps1"" -InstallPath ""\{app\}"" -RemoveClaudeProtection"') 'The uninstaller does not pass -RemoveClaudeProtection.'
    Assert (([regex]::Matches($installer, 'RemoveClaudeProtection')).Count -eq 1) 'The installer passes -RemoveClaudeProtection somewhere other than the uninstall.'
    Assert ((Get-Content -LiteralPath (Join-Path $scriptsRoot 'update.ps1') -Raw) -notmatch 'RemoveClaudeProtection') 'The update script removes the rules.'
    Assert ((Get-Content -LiteralPath (Join-Path $scriptsRoot 'update-release.ps1') -Raw) -notmatch 'RemoveClaudeProtection') 'The release updater removes the rules.'

    # 8. The script ships next to uninstall-task.ps1, where the uninstaller runs it from.
    $workflow = Get-Content -LiteralPath (Join-Path $repoRoot '.github/workflows/package-release.yml') -Raw
    Assert ($workflow -match 'cp scripts/remove-claude-protection\.ps1 release/app/remove-claude-protection\.ps1') 'The packaging workflow does not ship remove-claude-protection.ps1 in the app folder.'

    Write-Host 'Claude protection removal tests passed.'
}
finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
}
