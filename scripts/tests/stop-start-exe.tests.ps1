<#
.SYNOPSIS
  Tests that the updater, the uninstall script and the tray install script stop a running SessionInsights.exe (the Start
  Menu launcher) that runs from the install folder, and nothing else with that name (issue 531, ADR-0028).
.DESCRIPTION
  Plain script with a local Assert, like the other PowerShell tests here. The three scripts are never run: they would
  unregister the real scheduled tasks. Instead the test lifts the step that does the stopping out of each script (AST)
  and runs it against real processes: two copies of a small stub executable, both named SessionInsights.exe, one in
  a stand-in install folder and one in another folder. The one in the install folder must end; the other must not.
  The stub is compiled by Windows PowerShell 5.1 (Add-Type), so no package and no committed binary are needed.
  Why this matters: the launcher waits for the server for up to three minutes, and a process whose image is in the app
  folder keeps the updater's move and Setup's file replacement from succeeding.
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

function Read-ScriptAst([string] $Name) {
    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $root "scripts/$Name"), [ref]$tokens, [ref]$errors)
    if ($errors.Count) { throw ($errors | Out-String) }
    return $ast
}

function Find-Function($Ast, [string] $Name) {
    return @($Ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $Name }, $true))
}

$updaterAst = Read-ScriptAst 'update-release.ps1'
$uninstallAst = Read-ScriptAst 'uninstall-task.ps1'
$trayAst = Read-ScriptAst 'install-tray.ps1'
$scripts = [ordered]@{ 'update-release.ps1' = $updaterAst; 'uninstall-task.ps1' = $uninstallAst; 'install-tray.ps1' = $trayAst }

# --- The lookup is one rule, written the same way in all three scripts ------------------------------------------------
$lookups = @{}
foreach ($name in $scripts.Keys) {
    $found = Find-Function $scripts[$name] 'Get-StartMenuExeProcess'
    Assert-That ($found.Count -eq 1) "$name defines Get-StartMenuExeProcess exactly once."
    if ($found.Count -eq 1) { $lookups[$name] = $found[0].Extent.Text }
}
if ($lookups.Count -eq 3) {
    Assert-That ($lookups['update-release.ps1'] -ceq $lookups['uninstall-task.ps1'] -and $lookups['update-release.ps1'] -ceq $lookups['install-tray.ps1']) 'Get-StartMenuExeProcess is identical in the three scripts.'
    Assert-That ($lookups['update-release.ps1'] -match "Join-Path \`$Folder 'SessionInsights\.exe'" -and $lookups['update-release.ps1'] -match "\`$_\.Path -eq \`$exe") 'The lookup matches the image path of <install folder>\SessionInsights.exe, not the name alone.'
}

# --- Each script calls the lookup where it stops the app, and stops what it finds ----------------------------------------
function Find-Calls($Ast, [string] $Name) {
    return @($Ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.CommandAst] -and $node.GetCommandName() -eq $Name }, $true))
}
Assert-That ((Find-Calls $updaterAst 'Get-StartMenuExeProcess').Count -eq 1) 'update-release.ps1 calls Get-StartMenuExeProcess once, inside Stop-StartMenuExe.'
Assert-That ((Find-Calls $updaterAst 'Stop-StartMenuExe').Count -eq 2) 'update-release.ps1 stops the launcher exe in the update (after the tray) and in the rollback (after the tray).'
Assert-That ((Find-Calls $uninstallAst 'Get-StartMenuExeProcess').Count -eq 1) 'uninstall-task.ps1 calls Get-StartMenuExeProcess once.'
Assert-That ((Find-Calls $trayAst 'Get-StartMenuExeProcess').Count -eq 1) 'install-tray.ps1 calls Get-StartMenuExeProcess once.'

$updaterText = $updaterAst.Extent.Text
$update = [regex]::Match($updaterText, '(?s)Write-UpdateLog "Starting update to.*?Move-InstallDirectory \$InstallPath \$backupPath')
Assert-That ($update.Success -and $update.Value -match '\bStop-StartMenuExe\b') 'The update stops the launcher exe before it moves the app folder.'
$rollback = Find-Function $updaterAst 'Restore-PreviousInstall'
Assert-That ($rollback.Count -eq 1 -and $rollback[0].Extent.Text.IndexOf('Stop-StartMenuExe') -ge 0 -and $rollback[0].Extent.Text.IndexOf('Stop-StartMenuExe') -lt $rollback[0].Extent.Text.IndexOf('Move-InstallDirectory')) 'The rollback stops the launcher exe before it moves the app folder.'

# --- Behaviour, against real processes ----------------------------------------------------------------------------------
$ps51 = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
if ($env:OS -ne 'Windows_NT' -or -not (Test-Path -LiteralPath $ps51)) {
    Write-Host 'Skipped the behavioural part: Windows PowerShell 5.1 is not here.'
} else {
    $work = Join-Path ([System.IO.Path]::GetTempPath()) ('si-stop-' + [guid]::NewGuid().ToString('N'))
    $started = New-Object System.Collections.Generic.List[System.Diagnostics.Process]
    try {
        New-Item -ItemType Directory -Path (Join-Path $work 'app'), (Join-Path $work 'other') -Force | Out-Null
        $source = @'
public static class Stub
{
    public static void Main()
    {
        System.Threading.Thread.Sleep(120000);
    }
}
'@
        $sourcePath = Join-Path $work 'stub.cs'
        $built = Join-Path $work 'stub.exe'
        [System.IO.File]::WriteAllText($sourcePath, $source)
        & $ps51 -NoProfile -Command "Add-Type -TypeDefinition ([System.IO.File]::ReadAllText('$sourcePath')) -OutputType ConsoleApplication -OutputAssembly '$built'"
        Assert-That ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $built)) 'Add-Type builds the stub executable under Windows PowerShell 5.1.'

        if (Test-Path -LiteralPath $built) {
            $installPath = Join-Path $work 'app'
            $otherPath = Join-Path $work 'other'
            Copy-Item -LiteralPath $built -Destination (Join-Path $installPath 'SessionInsights.exe')
            Copy-Item -LiteralPath $built -Destination (Join-Path $otherPath 'SessionInsights.exe')

            # What the three scripts have in common, and Stop-ProcessesAndWait, which the updater already had.
            . ([scriptblock]::Create($lookups['update-release.ps1']))
            . ([scriptblock]::Create((Find-Function $updaterAst 'Stop-ProcessesAndWait')[0].Extent.Text))
            . ([scriptblock]::Create((Find-Function $updaterAst 'Stop-StartMenuExe')[0].Extent.Text))

            function Start-Stubs {
                foreach ($folder in $installPath, $otherPath) {
                    $process = Start-Process -FilePath (Join-Path $folder 'SessionInsights.exe') -PassThru -WindowStyle Hidden
                    $started.Add($process)
                }
                Start-Sleep -Milliseconds 500
                return @($started[$started.Count - 2], $started[$started.Count - 1])
            }

            # 1. The lookup finds the install folder's process and not the other folder's.
            $inside, $outside = Start-Stubs
            $found = @(Get-StartMenuExeProcess $installPath)
            Assert-That ($found.Count -eq 1 -and $found[0].Id -eq $inside.Id) 'The lookup finds the exe in the install folder and not the one named the same elsewhere.'
            Assert-That (@(Get-StartMenuExeProcess (Join-Path $work 'nowhere')).Count -eq 0) 'The lookup finds nothing when the folder holds no running exe.'

            # 2. The updater's step ends the one in the install folder and leaves the other.
            $InstallPath = $installPath
            Stop-StartMenuExe
            $inside.Refresh()
            $outside.Refresh()
            Assert-That ($inside.HasExited) 'update-release.ps1: the exe in the install folder was stopped.'
            Assert-That (-not $outside.HasExited) 'update-release.ps1: an exe with the same name in another folder was left alone.'
            $outside.Kill()

            # 3. The two scripts that stop the process inline: their own statement, lifted out and run.
            foreach ($name in 'uninstall-task.ps1', 'install-tray.ps1') {
                $statements = @($scripts[$name].FindAll({ param($node) $node -is [System.Management.Automation.Language.PipelineAst] -and $node.Extent.Text -like 'Get-StartMenuExeProcess $InstallPath*' }, $true))
                Assert-That ($statements.Count -eq 1) "$name has one statement that pipes the lookup into a stop."
                if ($statements.Count -eq 1) {
                    Assert-That ($statements[0].Extent.Text -match 'Stop-Process -Id \$_\.Id') "$name stops each process the lookup returns."
                    $inside, $outside = Start-Stubs
                    # uninstall-task.ps1 asks its own ShouldProcess, which only a running script has; here the answer is yes.
                    $statementText = [regex]::Replace($statements[0].Extent.Text, '\$PSCmdlet\.ShouldProcess\(.*?, ''[^'']*''\)', '$true')
                    Invoke-Expression $statementText
                    Start-Sleep -Milliseconds 500
                    $inside.Refresh()
                    $outside.Refresh()
                    Assert-That ($inside.HasExited) "${name}: the exe in the install folder was stopped."
                    Assert-That (-not $outside.HasExited) "${name}: an exe with the same name in another folder was left alone."
                    $outside.Kill()
                }
            }
        }
    } finally {
        foreach ($process in $started) {
            try { if (-not $process.HasExited) { $process.Kill() } } catch { }
            $process.Dispose()
        }
        Start-Sleep -Milliseconds 300
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
}

if ($script:failures.Count -gt 0) {
    Write-Host "Stop start exe tests failed: $($script:failures.Count) assertion(s)."
    exit 1
}

Write-Host 'Stop start exe tests passed.'
