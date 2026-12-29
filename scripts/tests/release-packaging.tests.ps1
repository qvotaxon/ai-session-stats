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
$knownActions = 'actions/checkout', 'actions/setup-node', 'pnpm/action-setup', 'actions/setup-dotnet', 'anchore/sbom-action', 'actions/upload-artifact', 'actions/download-artifact', 'actions/attest-build-provenance', 'actions/attest-sbom'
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
foreach ($lockFolder in 'apps/app/src', 'apps/desktop/src') {
    $lock = Get-Content -LiteralPath (Join-Path $root "$lockFolder/packages.lock.json") -Raw | ConvertFrom-Json
    foreach ($target in $lock.dependencies.PSObject.Properties) {
        $packages = @($target.Value.PSObject.Properties | Where-Object { $_.Value.type -ne 'Project' -and $_.Name -ne 'Microsoft.NET.ILLink.Tasks' })
        Assert-That ($packages.Count -eq 0) "$lockFolder lock file, target $($target.Name): holds package(s) the executable would embed: $(($packages | ForEach-Object { $_.Name }) -join ', ')."
    }
}

# The npm part of the bill of materials is what the production build bundles (apps/frontend/scripts/release-sbom.mjs),
# never the whole workspace lockfile, and the finished file is checked before it leaves the build job.
Assert-That ($workflow -notmatch '(?m)^[ \t]*cp (pnpm-lock\.yaml|apps/frontend/package\.json) sbom-source') 'The workspace lockfile or the frontend manifest is copied into the SBOM input as it is: every locked package would be listed.'
Assert-That ($workflow -match '(?m)^[ \t]*SI_BUNDLE_INVENTORY="\$RUNNER_TEMP/frontend-bundle\.json" pnpm build[ \t]*\r?$') 'The release build does not record what the frontend bundles.'
Assert-That ($workflow -match '(?m)^[ \t]*node apps/frontend/scripts/release-sbom\.mjs stage "\$RUNNER_TEMP/frontend-bundle\.json" pnpm-lock\.yaml sbom-source/frontend/pnpm-lock\.yaml "\$RUNNER_TEMP/bundled-packages\.json"[ \t]*\r?$') 'The SBOM input is not the lockfile filtered to the bundle.'
$sbomCheck = [regex]::Match($workflow, '(?m)^[ \t]*node apps/frontend/scripts/release-sbom\.mjs check SessionInsights-win-x64\.spdx\.json "\$RUNNER_TEMP/bundled-packages\.json" release/app/SessionInsights\.Web\.deps\.json scripts/tools/gh-pin\.json[ \t]*\r?$')
Assert-That ($sbomCheck.Success) 'The release workflow does not check the finished SBOM.'
Assert-That ($sbomCheck.Index -gt $workflow.IndexOf('anchore/sbom-action@') -and $sbomCheck.Index -lt $workflow.IndexOf('name: package-archive')) 'The SBOM check is not between SBOM generation and its upload.'

# --- A stable installer is released only after its signature is checked (#715, #824) -------------------------------------
# The job sign signs it. So the installer job of a signed run hands over only the unsigned uninstaller, under a name that
# publish does not download, and the job signed compiles Setup again and puts the checked, signed file under the name it
# does download.
$jobNames = @([regex]::Matches($workflow, '(?m)^  ([\w-]+):[ \t]*\r?$') | ForEach-Object { $_.Groups[1].Value })
$signedAt = [array]::IndexOf($jobNames, 'signed')
Assert-That ($signedAt -gt 0 -and $jobNames[$signedAt - 1] -eq 'installer' -and $jobNames[$signedAt + 1] -eq 'attest-installer') 'The release workflow has no job signed between installer and attest-installer.'
$jobBlock = { param([string] $name) [regex]::Match($workflow, "(?ms)^  $name`:\r?\n.*?(?=^  \w[\w-]*:\r?$)").Value }
$signedJob = & $jobBlock 'signed'
Assert-That ($signedJob -match '(?m)^    needs: \[build, installer, sign, package\][ \t]*\r?$') 'signed does not need build, installer, sign and package.'
Assert-That ($signedJob -match '(?m)^    if: inputs\.preview == false \|\| inputs\.sign_preview == true[ \t]*\r?$') 'signed does not run for stable releases and signed previews only.'
Assert-That ($signedJob -notmatch '(?m)^    environment:') 'signed names an environment.'
Assert-That ($signedJob -match '(?m)^    permissions:\r?\n      contents: read\r?\n    steps:') 'signed does not set its own permissions to contents: read and nothing else.'
# A step that runs after a failed check, or a failure that does not stop the job, would let an unchecked file through.
Assert-That ($signedJob -notmatch 'continue-on-error' -and $signedJob -notmatch '(?m)^(      - |        )if:') 'A step of signed runs on a condition of its own or may fail without stopping the job.'
Assert-That ($signedJob -match '(?m)^[ \t]*\.\\scripts\\installer\\build-setup\.ps1 -Mode SignedUninstaller ') 'signed does not compile the built installer itself.'
Assert-That ($signedJob -notmatch 'gh release download') 'signed downloads from a release.'
Assert-That ($signedJob -notmatch 'GH_TOKEN|github\.token') 'signed is given a token.'
Assert-That ($signedJob -match "\`$built = Join-Path \`$env:RUNNER_TEMP 'built\\SessionInsights-Setup\.exe'" -and $signedJob -match "\`$signed = Join-Path \`$env:RUNNER_TEMP 'signed\\SessionInsights-Setup\.exe'") 'The names of the built and the signed file are not the two downloads.'
Assert-That ($signedJob -match 'Get-Content -LiteralPath tools\\signing\\certificate-thumbprint\.txt') 'The expected thumbprint does not come from the repository.'
$check = [regex]::Match($signedJob, '(?m)^          \.\\tools\\signing\\check-signed-file\.ps1 -BuiltPath \$built -SignedPath \$signed -ExpectedThumbprint \$thumbprint[ \t]*\r?$')
$write = [regex]::Match($signedJob, 'Set-Content')
$upload = [regex]::Match($signedJob, 'actions/upload-artifact@[0-9a-f]{40}')
Assert-That ($check.Success -and $signedJob -match '(?m)^        shell: powershell[ \t]*\r?$' -and $signedJob -notmatch 'shell: (pwsh|bash)') 'signed does not check the signed installer with Windows PowerShell.'
Assert-That ($check.Success -and $write.Success -and $check.Index -lt $write.Index) 'The installer is hashed for release before its signature is checked.'
Assert-That ($check.Success -and $upload.Success -and $check.Index -lt $upload.Index -and ([regex]::Matches($signedJob, 'upload-artifact@')).Count -eq 1) 'The installer is uploaded before its signature is checked.'
Assert-That ($signedJob -match 'name: package-installer\r?\n\s+if-no-files-found: error\r?\n\s+path: \|\r?\n\s+\$\{\{ runner\.temp \}\}/signed/SessionInsights-Setup\.exe\r?\n\s+\$\{\{ runner\.temp \}\}/signed/SessionInsights-Setup\.exe\.sha256\r?\n') 'signed does not upload the checked installer and its checksum as package-installer.'
Assert-That ((& $jobBlock 'attest-installer') -match '(?m)^    needs: signed\r?\n    if: inputs\.preview == false') 'The installer can be attested before its signature is checked.'
$installerJob = & $jobBlock 'installer'
Assert-That (([regex]::Matches($installerJob, 'upload-artifact@')).Count -eq 1 -and $installerJob -match "(?m)^          name: \`$\{\{ \(inputs\.preview == true && inputs\.sign_preview != true\) && 'package-installer' \|\| format\('unsigned-uninstaller-\{0\}', github\.run_attempt\) \}\}[ \t]*\r?$") 'A stable installer job uploads its unsigned file under a name that publish downloads.'

# The patterns above find the check; they do not show that it still decides anything. So everything signed does from the
# check on is compared as a whole: a try or if around the check, an exit before it, another thumbprint, a file copied over
# the checked one or a step in between changes this text. A change to these steps changes this copy too.
$expectedTail = @'
      # Windows PowerShell, which the check is tested in. It throws on the first thing that is wrong.
      - name: Check the signed installer
        shell: powershell
        run: |
          $built = Join-Path $env:RUNNER_TEMP 'built\SessionInsights-Setup.exe'
          $signed = Join-Path $env:RUNNER_TEMP 'signed\SessionInsights-Setup.exe'
          $thumbprint = (Get-Content -LiteralPath tools\signing\certificate-thumbprint.txt -Raw).Trim()
          .\tools\signing\check-signed-file.ps1 -BuiltPath $built -SignedPath $signed -ExpectedThumbprint $thumbprint
      - name: Write the checksum of the signed installer
        shell: powershell
        run: |
          $setup = Join-Path $env:RUNNER_TEMP 'signed\SessionInsights-Setup.exe'
          $hash = [BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash([IO.File]::ReadAllBytes($setup))).Replace('-', '').ToLower()
          "$hash  SessionInsights-Setup.exe" | Set-Content -NoNewline -Path "$setup.sha256"
      - uses: actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9 # v7.0.2
        with:
          name: package-installer
          if-no-files-found: error
          path: |
            ${{ runner.temp }}/signed/SessionInsights-Setup.exe
            ${{ runner.temp }}/signed/SessionInsights-Setup.exe.sha256
          overwrite: true
          retention-days: ${{ inputs.preview == false && 7 || 1 }}
'@
# The checkout on a Windows runner may give either file CRLF line endings.
$signedText = ($signedJob -replace "`r`n", "`n").TrimEnd()
$expectedTail = ($expectedTail -replace "`r`n", "`n").TrimEnd()
Assert-That ($signedText.EndsWith("`n$expectedTail", [System.StringComparison]::Ordinal)) 'The check of the signed installer and the steps after it are not the expected text.'
Assert-That (([regex]::Matches($workflow, 'certificate-thumbprint')).Count -eq 1) 'The thumbprint file is named more than once: a step could overwrite it before the check.'
# Only the checked installer is attested and published.
$attestDownloads = [regex]::Matches((& $jobBlock 'attest-installer'), 'actions/download-artifact@[0-9a-f]{40}[^\r\n]*\r?\n        with:\r?\n          name: ([^\r\n]+)')
Assert-That (([regex]::Matches((& $jobBlock 'attest-installer'), 'download-artifact@')).Count -eq 1 -and $attestDownloads.Count -eq 1 -and $attestDownloads[0].Groups[1].Value -ceq 'package-installer') 'attest-installer does not download package-installer and nothing else.'
Assert-That (([regex]::Matches($workflow, '\bunsigned-installer\b')).Count -eq 0) 'The workflow still names unsigned-installer.'
Assert-That (([regex]::Matches($workflow, 'gh release download')).Count -eq 0) 'The workflow downloads from a release.'
$publishJob = [regex]::Match($workflow, '(?ms)^  publish:\r?\n.*\z').Value
Assert-That (([regex]::Matches($publishJob, 'download-artifact@')).Count -eq 1 -and $publishJob -match 'download-artifact@[0-9a-f]{40}[^\r\n]*\r?\n        with:\r?\n          pattern: package-\*\r?\n          merge-multiple: true\r?\n      - name: ') 'publish does not have exactly one download step, of the package-* artifacts.'

# --- The archive's scripts folder holds only the scripts that are used (#787) -----------------------------------------
# Setup, the released updaters and these scripts themselves need these files. Comparisons are case-sensitive: the build
# runs on Linux. Not seen here: a needed file that is not a .ps1, a path built in another way, and a step that changes
# the folder without naming it.
$archiveScripts = 'install-task.ps1', 'install-tray.ps1', 'tray.ps1', 'uninstall-task.ps1', 'update-release.ps1', 'remove-claude-protection.ps1'
$matchedNames = { param([string] $text, [string] $pattern) @([regex]::Matches($text, $pattern) | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique) }
$notShipped = { param($names) @($names | Where-Object { $archiveScripts -cnotcontains $_ }) }

$fillLines = @('mkdir -p release/scripts') + @($archiveScripts | ForEach-Object { "cp scripts/$_ release/scripts/$_" })
$namedLines = @($workflow -split '\r?\n' | Where-Object { $_.Contains('release/scripts') } | ForEach-Object { $_.Trim() })
Assert-That (($namedLines -join "`n") -ceq ($fillLines -join "`n")) "The workflow lines that name release/scripts must be exactly these, in this order: $($fillLines -join '; '). Found: $($namedLines -join '; ')."

# Every word but the last one of a copy command is a source.
$folderCopies = @($workflow -split '\r?\n' | Where-Object { $_ -cmatch '(^|[;&|]|run:)[ \t]*(cp|mv|rsync)[ \t]' } | Where-Object {
        $words = @($_.Trim() -split '[ \t]+')
        @($words | Select-Object -First ($words.Count - 1) | Where-Object { $_ -cmatch '^["'']?(\./)?scripts(/\.?|/\*)?["'']?$' }).Count -gt 0
    })
Assert-That ($folderCopies.Count -eq 0) "The release workflow copies the whole scripts folder: $(($folderCopies | ForEach-Object { $_.Trim() }) -join '; ')."

$setupText = Get-Content -LiteralPath (Join-Path $root 'scripts/installer/SessionInsights.iss') -Raw
$setupSources = & $matchedNames $setupText '\{#SourceDir\}\\scripts\\([^"\r\n]+)'
Assert-That ($setupSources.Count -ge 4) "Found $($setupSources.Count) scripts that Setup takes from the archive, expected at least 4 (the pattern used here is out of date)."
Assert-That ((& $notShipped $setupSources).Count -eq 0) "Setup takes from the archive's scripts folder what the archive does not carry: $((& $notShipped $setupSources) -join ', ')."

$siblings = & $matchedNames (($archiveScripts | ForEach-Object { Get-Content -LiteralPath (Join-Path $root "scripts/$_") -Raw }) -join "`n") '(?i)\$PSScriptRoot(?:[ \t]+["'']|[\\/])([^"''\r\n]+?\.ps1)\b'
Assert-That ($siblings.Count -ge 3) "Found $($siblings.Count) scripts looked for in a script's own folder, expected at least 3 (the pattern used here is out of date)."
Assert-That ((& $notShipped $siblings).Count -eq 0) "A packaged script looks for a script next to it that the archive does not carry: $((& $notShipped $siblings) -join ', ')."

$build = & $jobBlock 'build'
$handOver = [regex]::Match($build, '(?m)^      - name: Hand over the package tree[ \t]*\r?$')
foreach ($line in $fillLines) {
    $found = [regex]::Match($build, "(?m)^[ \t]*$([regex]::Escape($line))[ \t]*\r?$")
    Assert-That ($found.Success -and $handOver.Success -and $found.Index -lt $handOver.Index) "The build job does not run '$line' before it hands over the package tree."
}
$package = & $jobBlock 'package'
Assert-That ($package -cmatch '(?m)^    needs: (build|\[([^\]]*,)?[ \t]*build[ \t]*(,[^\]]*)?\])[ \t]*\r?$') 'The job package does not need build.'
Assert-That (([regex]::Matches($workflow, '\bcd release\b')).Count -eq 1 -and $package -cmatch '(?m)^[ \t]*cd release[ \t]*\r?\n[ \t]*zip -qr \.\./SessionInsights-win-x64\.zip app scripts tools[ \t]*\r?\n[ \t]*cd \.\.[ \t]*\r?$') 'Only the zip line may stand between cd release and cd .., in the job package, and cd release may occur once.'

# The pin covers released updaters only; this covers the one that ships next.
$fromArchive = & $matchedNames (Get-Content -LiteralPath $updaterPath -Raw) '(?i)Join-Path[ \t]+\$packageRoot[ \t]+["'']scripts[\\/]([^"''\r\n]+)["'']'
Assert-That ($fromArchive.Count -ge 3) "Found $($fromArchive.Count) scripts that the updater takes from the archive, expected at least 3 (the pattern used here is out of date)."
Assert-That ((& $notShipped $fromArchive).Count -eq 0) "The updater takes from the archive's scripts folder what the archive does not carry: $((& $notShipped $fromArchive) -join ', ')."

# --- The release package carries the SQLite library (#628) -----------------------------------------------------------
# check-package-signatures.ps1 fails a release when a listed file is missing from the package, so this line on the list
# is what keeps every preview and release proving that e_sqlite3.dll is in it.
$unsigned = ConvertFrom-Json -InputObject (Get-Content -LiteralPath (Join-Path $root 'tools/signing/unsigned-files.json') -Raw)
Assert-That (@($unsigned | Where-Object { $_.path -ceq 'app/e_sqlite3.dll' }).Count -eq 1) 'tools/signing/unsigned-files.json no longer lists app/e_sqlite3.dll, so no release check proves that the package holds it.'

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
    Assert-That ($condition -match "-not \(Test-Path \(Join-Path \`$newAppPath 'update-release\.ps1'\)\)") 'The updater completeness check no longer lists update-release.ps1 (the pattern used here is out of date).'
}

if ($script:failures.Count -gt 0) {
    Write-Host "Release packaging tests failed: $($script:failures.Count) assertion(s)."
    exit 1
}

Write-Host 'Release packaging tests passed.'
