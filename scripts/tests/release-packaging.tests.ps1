<#
.SYNOPSIS
  Tests that the release archive carries the protocol entry point and that the updater refuses an archive without it.
.DESCRIPTION
  Plain script with a local Assert, like the other PowerShell tests here. It reads the release workflow as text
  (a regular expression, no YAML module) and parses the updater (AST). Nothing is run, downloaded or written.
  An installed copy whose app folder lacks the entry point is broken for every toast click, and the next self-update
  deletes any file the archive does not carry, so both the copy line and the completeness check are pinned.
#>
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$workflowPath = Join-Path $root '.github/workflows/package-release.yml'
$updaterPath = Join-Path $root 'scripts/update-release.ps1'

$script:failures = New-Object System.Collections.Generic.List[string]

function Assert-That([bool] $Condition, [string] $Message) {
    if (-not $Condition) {
        $script:failures.Add($Message)
        Write-Host "FAIL: $Message"
    }
}

# --- The workflow copies the entry point next to the other launcher scripts -----------------------------------------
$workflow = Get-Content -LiteralPath $workflowPath -Raw
$copyLine = { param([string] $name) "(?m)^[ \t]*cp scripts/$([regex]::Escape($name)) release/app/$([regex]::Escape($name))[ \t]*\r?$" }

foreach ($name in 'tray.ps1', 'update-release.ps1', 'uninstall-task.ps1', 'start-session-insights.ps1') {
    Assert-That ($workflow -match (& $copyLine $name)) "The release workflow no longer copies $name into the app folder (the pattern used here is out of date)."
}
Assert-That ($workflow -match (& $copyLine 'open-session-insights.ps1')) 'The release workflow does not copy scripts/open-session-insights.ps1 into release/app/.'

# --- The workflow publishes the launcher executable and copies it into the app folder -------------------------------
# One self-contained, single-file win-x64 publish of the launcher project into its own folder (so its .pdb stays out of
# the package), then only the exe is copied next to the Web server. The project itself sets PublishSingleFile and
# PublishTrimmed (a 70 MB exe untrimmed), so the test reads the project file for those.
$publish = [regex]::Match($workflow, 'dotnet publish apps/launcher/src/SessionInsights\.Open\.csproj(?:[^\r\n]*\\\r?\n)+[^\r\n]*').Value
Assert-That ($publish.Length -gt 0) 'The release workflow does not publish apps/launcher/src/SessionInsights.Open.csproj.'
Assert-That ($publish -match '--runtime win-x64') 'The launcher publish does not target win-x64.'
Assert-That ($publish -match '--self-contained true') 'The launcher publish is not self-contained.'
Assert-That ($publish -match '--output "\$RUNNER_TEMP/launcher"') 'The launcher publish must write to its own folder, not release/app (its .pdb would end up in the package).'
$launcherProject = Get-Content -LiteralPath (Join-Path $root 'apps/launcher/src/SessionInsights.Open.csproj') -Raw
Assert-That ($launcherProject -match '<OutputType>WinExe</OutputType>') 'The launcher is not a GUI-subsystem executable (a click would flash a console).'
Assert-That ($launcherProject -match '<PublishSingleFile>true</PublishSingleFile>') 'The launcher is not published as a single file.'
Assert-That ($launcherProject -match '<PublishTrimmed>true</PublishTrimmed>') 'The launcher is not trimmed (about 70 MB untrimmed).'
Assert-That ($workflow -match '(?m)^[ \t]*cp "\$RUNNER_TEMP/launcher/SessionInsights\.Open\.exe" release/app/SessionInsights\.Open\.exe[ \t]*\r?$') 'The release workflow does not copy SessionInsights.Open.exe into release/app/.'

# --- The updater's completeness check names the entry point ---------------------------------------------------------
$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($updaterPath, [ref]$tokens, [ref]$errors)
if ($errors.Count) { throw ($errors | Out-String) }
$guards = @($ast.FindAll({
            param($node)
            $node -is [System.Management.Automation.Language.IfStatementAst] -and
                $node.Clauses[0].Item2.Extent.Text -like '*does not contain a complete application*'
        }, $true))
Assert-That ($guards.Count -eq 1) 'The updater must have exactly one completeness check that throws "does not contain a complete application".'
if ($guards.Count -eq 1) {
    $condition = $guards[0].Clauses[0].Item1.Extent.Text
    Assert-That ($condition -match "-not \(Test-Path \(Join-Path \`$newAppPath 'open-session-insights\.ps1'\)\)") 'The updater completeness check does not require open-session-insights.ps1 in the new app folder.'
    Assert-That ($condition -match "-not \(Test-Path \(Join-Path \`$newAppPath 'SessionInsights\.Open\.exe'\)\)") 'The updater completeness check does not require SessionInsights.Open.exe in the new app folder.'
    Assert-That ($condition -match "-not \(Test-Path \(Join-Path \`$newAppPath 'update-release\.ps1'\)\)") 'The updater completeness check no longer lists update-release.ps1 (the pattern used here is out of date).'
}

if ($script:failures.Count -gt 0) {
    Write-Host "Release packaging tests failed: $($script:failures.Count) assertion(s)."
    exit 1
}

Write-Host 'Release packaging tests passed.'
