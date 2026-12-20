<#
.SYNOPSIS
  Tests that the release archive carries the launcher executable and that the updater refuses an archive without it.
.DESCRIPTION
  Plain script with a local Assert, like the other PowerShell tests here. It reads the release workflow as text
  (a regular expression, no YAML module) and parses the updater (AST). Nothing is run, downloaded or written.
  An installed copy whose app folder lacks the executable is broken for every toast click, and the next self-update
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

# --- The workflow copies the launcher scripts, and no protocol script -----------------------------------------
$workflow = Get-Content -LiteralPath $workflowPath -Raw
$copyLine = { param([string] $name) "(?m)^[ \t]*cp scripts/$([regex]::Escape($name)) release/app/$([regex]::Escape($name))[ \t]*\r?$" }

foreach ($name in 'tray.ps1', 'update-release.ps1', 'uninstall-task.ps1', 'start-session-insights.ps1') {
    Assert-That ($workflow -match (& $copyLine $name)) "The release workflow no longer copies $name into the app folder (the pattern used here is out of date)."
}
Assert-That ($workflow -notmatch 'open-session-insights') 'The release workflow still names open-session-insights.ps1: the launcher executable replaced it.'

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

# --- SessionInsights.exe is built on a Windows runner and reaches the archive that is attested ------------------------------
# A separate windows-2025 job publishes it and uploads it; the ubuntu build job needs that job, downloads the file into
# release/app, and zips, so the attestation (attest-archive, on the zip) covers the Windows-built file. No new Action.
$buildApp = [regex]::Match($workflow, '(?ms)^  build-app:\r?\n(.*?)(?=^  \w[\w-]*:\r?$)').Value
Assert-That ($buildApp.Length -gt 0) 'The release workflow has no build-app job.'
Assert-That ($buildApp -match '(?m)^    runs-on: windows-2025\s*$') 'The app executable is not built on windows-2025.'
Assert-That ($buildApp -match 'dotnet publish apps/app/src/SessionInsights\.App\.csproj' -and $buildApp -match '--runtime win-x64' -and $buildApp -match '--self-contained true') 'The app executable publish is not a self-contained win-x64 publish of apps/app/src/SessionInsights.App.csproj.'
Assert-That ($buildApp -match 'actions/upload-artifact@[0-9a-f]{40}' -and $buildApp -match '(?m)^\s+name: app-exe\s*$') 'build-app does not upload the app-exe artifact with the pinned upload-artifact.'
Assert-That ($buildApp -notmatch 'attest|sbom|zip ') 'build-app must not attest, scan or package: those stay in the archive jobs.'
Assert-That ($workflow -match '(?ms)^  build:\r?\n    needs: build-app\s*$') 'The build job does not need build-app.'
Assert-That ($workflow -match '(?m)^[ \t]*cp "\$RUNNER_TEMP/app-exe/SessionInsights\.exe" release/app/SessionInsights\.exe[ \t]*\r?$') 'The release workflow does not copy the Windows-built SessionInsights.exe into release/app/.'
Assert-That ($workflow.IndexOf('release/app/SessionInsights.exe') -lt $workflow.IndexOf('zip -qr ../SessionInsights-win-x64.zip') -and $workflow.IndexOf('release/app/SessionInsights.exe') -lt $workflow.IndexOf('cp -R release/app sbom-source/app')) 'The exe is copied into release/app after the zip and the SBOM staging: it would be missing from both.'
# --- SessionInsights.StatusLine.exe: published first, stamped into the server, copied into the archive, verified (#537, ADR-0028) ---
# One trimmed, self-contained win-x64 publish into its own folder (its .pdb stays out of the package). The server is published
# with that file's path, which stamps its SHA-256 (a Release publish without it fails), and the SAME file is copied into
# release/app before the zip and the SBOM staging. A step then compares the stamp in the shipped server with the hash of the
# shipped file. The attestation is on the zip (attest-archive), so it covers all of this. The literals that release-pin reads stay.
$statusLinePublish = [regex]::Match($workflow, 'dotnet publish apps/statusline/src/SessionInsights\.StatusLine\.csproj(?:[^\r\n]*\\\r?\n)+[^\r\n]*').Value
Assert-That ($statusLinePublish.Length -gt 0) 'The release workflow does not publish apps/statusline/src/SessionInsights.StatusLine.csproj.'
Assert-That ($statusLinePublish -match '--runtime win-x64' -and $statusLinePublish -match '--self-contained true') 'The status line executable publish is not a self-contained win-x64 publish.'
Assert-That ($statusLinePublish -match '--output "\$RUNNER_TEMP/statusline"') 'The status line executable publish must write to its own folder, not release/app (its .pdb would end up in the package).'
$webPublish = [regex]::Match($workflow, 'dotnet publish apps/backend/src/Web/SessionInsights\.Web\.csproj(?:[^\r\n]*\\\r?\n)+[^\r\n]*').Value
Assert-That ($webPublish -match '--output release/app') 'The server publish no longer writes to release/app (the release pin reads this).'
Assert-That ($webPublish -match '-p:StatusLineExePath="\$RUNNER_TEMP/statusline/SessionInsights\.StatusLine\.exe"') 'The server publish does not pass the published status line executable as -p:StatusLineExePath, so its hash would not be stamped.'
Assert-That ($workflow.IndexOf('dotnet publish apps/statusline/src') -lt $workflow.IndexOf('dotnet publish apps/backend/src/Web')) 'The status line executable must be published before the server, whose publish stamps its hash.'
Assert-That ($workflow -match '(?m)^[ \t]*cp "\$RUNNER_TEMP/statusline/SessionInsights\.StatusLine\.exe" release/app/SessionInsights\.StatusLine\.exe[ \t]*\r?$') 'The release workflow does not copy the stamped SessionInsights.StatusLine.exe into release/app/.'
$statusLineCopyAt = $workflow.IndexOf('release/app/SessionInsights.StatusLine.exe')
Assert-That ($statusLineCopyAt -gt 0 -and $statusLineCopyAt -lt $workflow.IndexOf('zip -qr ../SessionInsights-win-x64.zip') -and $statusLineCopyAt -lt $workflow.IndexOf('cp -R release/app sbom-source/app')) 'The status line executable is copied into release/app after the zip and the SBOM staging: it would be missing from both.'
$verify = [regex]::Match($workflow, '(?ms)^      - name: Verify the stamped status line hash.*?(?=^      - name: )').Value
Assert-That ($verify.Length -gt 0) 'The release workflow has no step that verifies the stamped status line hash.'
Assert-That ($verify -match 'sha256sum release/app/SessionInsights\.StatusLine\.exe' -and $verify -match 'grep -a -q -E "StatusLineExeSha256\.\?\$\{expected\}" release/app/SessionInsights\.Web\.dll') 'The verify step does not compare the hash of the shipped release/app executable with the stamp in the shipped server assembly.'
Assert-That ($workflow.IndexOf('Verify the stamped status line hash') -gt $statusLineCopyAt -and $workflow.IndexOf('Verify the stamped status line hash') -lt $workflow.IndexOf('zip -qr ../SessionInsights-win-x64.zip')) 'The verify step must run after the executable is in release/app and before the zip.'
$statusLineProject = Get-Content -LiteralPath (Join-Path $root 'apps/statusline/src/SessionInsights.StatusLine.csproj') -Raw
Assert-That ($statusLineProject -notmatch 'PackageReference') 'SessionInsights.StatusLine.csproj has a PackageReference: the bill of materials scan cannot see what a single-file executable embeds.'
$knownActions ='actions/checkout', 'actions/setup-node', 'pnpm/action-setup', 'actions/setup-dotnet', 'anchore/sbom-action', 'actions/upload-artifact', 'actions/download-artifact', 'actions/attest-build-provenance', 'actions/attest-sbom'
$newActions = @([regex]::Matches($workflow, 'uses: ([^@\s]+)@') | ForEach-Object { $_.Groups[1].Value } | Where-Object { $_ -notin $knownActions })
Assert-That ($newActions.Count -eq 0) "The release workflow uses an Action that was not there before: $($newActions -join ', ')."
$appProject = Get-Content -LiteralPath (Join-Path $root 'apps/app/src/SessionInsights.App.csproj') -Raw
Assert-That ($appProject -match '<OutputType>WinExe</OutputType>' -and $appProject -match '<PublishSingleFile>true</PublishSingleFile>' -and $appProject -match '<PublishTrimmed>true</PublishTrimmed>') 'SessionInsights.exe is not a GUI-subsystem, single-file, trimmed executable.'

# Bill of materials. The scan of sbom-source sees files, not what a single-file executable embeds. What this executable embeds
# is the .NET runtime (the same win-x64 runtime pack version as the server's publish, whose deps.json the scan reads and
# whose notices ship in tools) and its own projects. It embeds no NuGet package: no PackageReference in it or in the shared
# library, and a lock file that holds only the project reference and the build-time trimming tool. A new package fails here,
# so the executable cannot start to embed something the scan misses without the owner's package approval and a scan check.
Assert-That ($appProject -notmatch 'PackageReference') 'SessionInsights.App.csproj has a PackageReference: the bill of materials scan cannot see what a single-file executable embeds. Add an SPDX check first.'
$desktopProject = Get-Content -LiteralPath (Join-Path $root 'apps/desktop/src/SessionInsights.Desktop.csproj') -Raw
Assert-That ($desktopProject -notmatch 'PackageReference') 'SessionInsights.Desktop.csproj has a PackageReference that SessionInsights.exe would embed.'
foreach ($lockFolder in 'apps/app/src', 'apps/desktop/src', 'apps/statusline/src') {
    $lock = Get-Content -LiteralPath (Join-Path $root "$lockFolder/packages.lock.json") -Raw | ConvertFrom-Json
    foreach ($target in $lock.dependencies.PSObject.Properties) {
        $packages = @($target.Value.PSObject.Properties | Where-Object { $_.Value.type -ne 'Project' -and $_.Name -ne 'Microsoft.NET.ILLink.Tasks' })
        Assert-That ($packages.Count -eq 0) "$lockFolder lock file, target $($target.Name): holds package(s) the executable would embed: $(($packages | ForEach-Object { $_.Name }) -join ', ')."
    }
}

# --- The updater's completeness check names the launcher executable -------------------------------------------------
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
    Assert-That ($condition -notmatch 'open-session-insights') 'The updater completeness check still requires open-session-insights.ps1: the launcher executable replaced it.'
    Assert-That ($condition -match "-not \(Test-Path \(Join-Path \`$newAppPath 'SessionInsights\.Open\.exe'\)\)") 'The updater completeness check does not require SessionInsights.Open.exe in the new app folder.'
    Assert-That ($condition -match "-not \(Test-Path \(Join-Path \`$newAppPath 'SessionInsights\.exe'\)\)") 'The updater completeness check does not require SessionInsights.exe in the new app folder.'
    Assert-That ($condition -match "-not \(Test-Path \(Join-Path \`$newAppPath 'SessionInsights\.StatusLine\.exe'\)\)") 'The updater completeness check does not require SessionInsights.StatusLine.exe in the new app folder.'
    Assert-That ($condition -match "-not \(Test-Path \(Join-Path \`$newAppPath 'update-release\.ps1'\)\)") 'The updater completeness check no longer lists update-release.ps1 (the pattern used here is out of date).'
}

if ($script:failures.Count -gt 0) {
    Write-Host "Release packaging tests failed: $($script:failures.Count) assertion(s)."
    exit 1
}

Write-Host 'Release packaging tests passed.'
