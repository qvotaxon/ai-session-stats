<#
.SYNOPSIS
  Tests that the current scripts and release archive still give every released updater, Setup and the source-checkout
  update script what it relies on (issue 530, ADR-0028).
.DESCRIPTION
  Plain script with a local Assert, like the other PowerShell tests here. Nothing is run, downloaded or written: it
  reads scripts/tests/fixtures/release-pin.json, the scripts (AST) and the release workflow (text).

  Why: an installed updater checks the new archive against its own list of files and then runs scripts from it with
  fixed parameters, and a Setup's Start Menu entry, post-install run and uninstall run name files in the app folder.
  Self-update never rewrites those, so a release that drops one breaks an install that only ever self-updates.

  What each entry pins, and how it is checked against the current tree:
    - the updater's completeness list: the release workflow still puts each path in the archive;
    - each call the updater makes into the archive's scripts: the script is in the archive, accepts every parameter
      the call passes, and still has every side effect the updater relies on (the marker for each is below);
    - the Setup's [Icons], [Run] and [UninstallRun] lines: every file in the app folder they name is still in the
      archive, and every parameter they pass to a script is still accepted by it;
    - the calls the source-checkout update script (scripts/update.ps1) makes into the repository scripts.
  A path or side effect kind this test has no check for fails the test, so adding to the data file forces a check.
#>
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$pinPath = Join-Path $root 'scripts/tests/fixtures/release-pin.json'
$workflow = Get-Content -LiteralPath (Join-Path $root '.github/workflows/package-release.yml') -Raw

$script:failures = New-Object System.Collections.Generic.List[string]

function Assert-That([bool] $Condition, [string] $Message) {
    if (-not $Condition) {
        $script:failures.Add($Message)
        Write-Host "FAIL: $Message"
    }
}

# --- What the current archive carries -------------------------------------------------------------------------------
# Read from the release workflow, like release-packaging.tests.ps1. $true when the archive carries the path.
function Test-ArchiveCarries([string] $Path) {
    if ($Path -eq 'app/SessionInsights.Web.exe' -or $Path -eq 'app/SessionInsights.Web.dll') {
        return ($workflow -match 'dotnet publish apps/backend/src/Web/SessionInsights\.Web\.csproj' -and $workflow -match '--output release/app')
    }
    if ($Path -eq 'app/wwwroot/index.html') {
        return ($workflow -match '(?m)^[ \t]*cp -R apps/frontend/dist/\. release/app/wwwroot/[ \t]*\r?$')
    }
    if ($Path -eq 'app/SessionInsights.Open.exe') {
        return ($workflow -match '(?m)^[ \t]*cp "\$RUNNER_TEMP/launcher/SessionInsights\.Open\.exe" release/app/SessionInsights\.Open\.exe[ \t]*\r?$')
    }
    if ($Path -match '^app/([A-Za-z0-9.-]+\.ps1)$') {
        $name = $Matches[1]
        return ((Test-Path -LiteralPath (Join-Path $root "scripts/$name") -PathType Leaf) -and
            $workflow -match "(?m)^[ \t]*cp scripts/$([regex]::Escape($name)) release/app/$([regex]::Escape($name))[ \t]*\r?$")
    }
    if ($Path -match '^scripts/([A-Za-z0-9.-]+\.ps1)$') {
        $name = $Matches[1]
        return ((Test-Path -LiteralPath (Join-Path $root $Path) -PathType Leaf) -and
            $workflow -match "(?m)^[ \t]*cp scripts/$([regex]::Escape($name)) release/scripts/$([regex]::Escape($name))[ \t]*\r?$")
    }
    throw "The pin names '$Path' and release-pin.tests.ps1 has no check for it. Add one."
}

# --- What a script accepts and does today ---------------------------------------------------------------------------
$script:parameterCache = @{}
function Get-ScriptParameter([string] $RepoPath) {
    if (-not $script:parameterCache.ContainsKey($RepoPath)) {
        $tokens = $null
        $errors = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $root $RepoPath), [ref]$tokens, [ref]$errors)
        if ($errors.Count) { throw ($errors | Out-String) }
        $names = @()
        if ($ast.ParamBlock) { $names = @($ast.ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath }) }
        $script:parameterCache[$RepoPath] = $names
    }
    return $script:parameterCache[$RepoPath]
}

# The parameters a script requires: [Parameter(Mandatory)] or [Parameter(Mandatory = $true)] (not Mandatory = $false).
function Get-MandatoryParameter([string] $RepoPath) {
    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $root $RepoPath), [ref]$tokens, [ref]$errors)
    if ($errors.Count) { throw ($errors | Out-String) }
    if (-not $ast.ParamBlock) { return @() }
    $required = foreach ($parameter in $ast.ParamBlock.Parameters) {
        foreach ($attribute in $parameter.Attributes) {
            if ($attribute.TypeName.Name -ne 'Parameter') { continue }
            foreach ($argument in $attribute.NamedArguments) {
                if ($argument.ArgumentName -ne 'Mandatory') { continue }
                if ($argument.ExpressionOmitted -or $argument.Argument.Extent.Text -eq '$true') { $parameter.Name.VariablePath.UserPath }
            }
        }
    }
    return @($required)
}

function Test-SideEffect([string] $RepoPath, $Effect) {
    $text = Get-Content -LiteralPath (Join-Path $root $RepoPath) -Raw
    $name = [regex]::Escape($Effect.name)
    switch ($Effect.kind) {
        'registers-task' { return ($text -match 'Register-ScheduledTask' -and $text -match "\`$taskName\s*=\s*'$name'") }
        'starts-task' { return ($text -match 'Start-ScheduledTask' -and $text -match "\`$taskName\s*=\s*'$name'") }
        'unregisters-task' { return ($text -match 'Unregister-ScheduledTask' -and $text -match "\`$taskName\s*=\s*'$name'") }
        'copies-file-into-install-path' {
            if ($Effect.name -eq 'update-release.ps1') { return ($text -match "\`$updater\s*=\s*Join-Path \`$PSScriptRoot 'update-release\.ps1'" -and $text -match 'Copy-Item[^\r\n]*\$updater') }
            if ($Effect.name -eq 'tray.ps1') { return ($text -match "\`$source\s*=\s*Join-Path \`$PSScriptRoot 'tray\.ps1'" -and $text -match 'Copy-Item \$source \$target') }
            throw "The pin names a copy of '$($Effect.name)' and release-pin.tests.ps1 has no check for it. Add one."
        }
        'installs-verifier-tools' { return ($text -match 'function Install-VerifierToolsIfMissing' -and $text -match "Install-VerifierToolsIfMissing \`$repo") }
        default { throw "The pin names the side effect kind '$($Effect.kind)' and release-pin.tests.ps1 has no check for it. Add one." }
    }
}

function Assert-ScriptAccepts([string] $Context, [string] $RepoPath, $Parameters) {
    if (-not (Test-Path -LiteralPath (Join-Path $root $RepoPath) -PathType Leaf)) {
        Assert-That $false "$Context needs $RepoPath, which no longer exists."
        return
    }
    $accepted = @(Get-ScriptParameter $RepoPath)
    foreach ($parameter in @($Parameters)) {
        Assert-That ($accepted -contains $parameter) "$Context passes -$parameter to $RepoPath, which no longer has that parameter."
    }
    foreach ($required in @(Get-MandatoryParameter $RepoPath)) {
        Assert-That (@($Parameters) -contains $required) "$Context does not pass -$required to $RepoPath, which now requires it."
    }
}

$pin = Get-Content -LiteralPath $pinPath -Raw | ConvertFrom-Json

# --- The data file itself: every release is listed, none is skipped silently ------------------------------------------
$tags = @($pin.tags)
Assert-That ($tags.Count -gt 0) 'The pin lists no release.'
Assert-That ($pin.releases.count -eq $tags.Count) "The pin says $($pin.releases.count) releases and lists $($tags.Count)."
Assert-That (@($tags | Where-Object { $_.readable }).Count -eq $pin.releases.readable) 'The pin''s readable count does not match its entries.'
Assert-That (@($tags | Where-Object { -not $_.readable }).Count -eq $pin.releases.unreadable) 'The pin''s unreadable count does not match its entries.'
Assert-That (@($tags | Select-Object -ExpandProperty tag -Unique).Count -eq $tags.Count) 'A tag is listed twice in the pin.'
Assert-That (@($tags | Where-Object { $_.prerelease }).Count -gt 0 -and @($tags | Where-Object { -not $_.prerelease }).Count -gt 0) 'The pin must hold both stable and preview releases.'

$updaterProfiles = $pin.profiles.updater
$setupProfiles = $pin.profiles.setup
$sourceProfiles = $pin.profiles.sourceUpdate
$usedUpdater = @{}
$usedSetup = @{}
$usedSource = @{}

foreach ($entry in $tags) {
    $tag = $entry.tag
    if (-not $entry.readable) {
        Assert-That (-not [string]::IsNullOrWhiteSpace($entry.unreadableReason)) "$tag is unreadable and gives no reason."
        continue
    }
    foreach ($pair in @(@('updater', $updaterProfiles), @('setup', $setupProfiles), @('sourceUpdate', $sourceProfiles))) {
        $id = $entry.($pair[0])
        Assert-That ($null -ne $id -and $null -ne $pair[1].PSObject.Properties[$id]) "$tag names the $($pair[0]) profile '$id', which the pin does not hold."
    }
    if ($entry.updater) { $usedUpdater[$entry.updater] = $true }
    if ($entry.setup) { $usedSetup[$entry.setup] = $true }
    if ($entry.sourceUpdate) { $usedSource[$entry.sourceUpdate] = $true }
}
foreach ($id in @($updaterProfiles.PSObject.Properties.Name)) { Assert-That $usedUpdater.ContainsKey($id) "The updater profile $id is used by no tag." }
foreach ($id in @($setupProfiles.PSObject.Properties.Name)) { Assert-That $usedSetup.ContainsKey($id) "The setup profile $id is used by no tag." }
foreach ($id in @($sourceProfiles.PSObject.Properties.Name)) { Assert-That $usedSource.ContainsKey($id) "The source update profile $id is used by no tag." }

# A release without Setup says so and why; the v1.0.x releases are the ones with only a zip.
foreach ($entry in @($tags | Where-Object { $_.readable })) {
    $setup = $setupProfiles.($entry.setup)
    $hasSetupAsset = @($entry.assets) -contains 'SessionInsights-Setup.exe'
    Assert-That ($setup.present -eq $hasSetupAsset) "$($entry.tag): the pin says Setup present = $($setup.present), the release assets say $hasSetupAsset."
    if (-not $setup.present) { Assert-That (-not [string]::IsNullOrWhiteSpace($setup.reason)) "$($entry.tag) has no Setup and gives no reason." }
}

# --- Updater profiles: the files the updater requires, and the calls it makes ---------------------------------------
foreach ($id in @($updaterProfiles.PSObject.Properties.Name)) {
    $profile = $updaterProfiles.$id
    Assert-That (@($profile.completeness).Count -gt 0) "Updater profile $id lists no completeness file."
    foreach ($path in @($profile.completeness)) {
        Assert-That (Test-ArchiveCarries $path) "Updater profile $id requires $path in the archive, and the release no longer carries it."
    }
    Assert-That (@($profile.calls).Count -gt 0) "Updater profile $id lists no call into the archive's scripts."
    foreach ($call in @($profile.calls)) {
        Assert-That (Test-ArchiveCarries $call.script) "Updater profile $id calls $($call.script) from the archive, and the release no longer carries it."
        Assert-ScriptAccepts "Updater profile $id (in $($call.context))" $call.script $call.parameters
        foreach ($effect in @($call.sideEffects)) {
            if (Test-Path -LiteralPath (Join-Path $root $call.script) -PathType Leaf) {
                Assert-That (Test-SideEffect $call.script $effect) "Updater profile $id relies on $($call.script) to do '$($effect.kind)' for '$($effect.name)', and it no longer does."
            }
        }
    }
}

# --- Setup profiles: what the Start Menu entry, the post-install run and the uninstaller run -------------------------
foreach ($id in @($setupProfiles.PSObject.Properties.Name)) {
    $setup = $setupProfiles.$id
    if (-not $setup.present) { continue }
    foreach ($section in 'Icons', 'Run', 'UninstallRun') {
        foreach ($line in @($setup.$section)) {
            $context = "Setup profile $id [$section]"
            foreach ($m in [regex]::Matches($line, '\{app\}\\([A-Za-z0-9.-]+)')) {
                $name = $m.Groups[1].Value
                Assert-That (Test-ArchiveCarries "app/$name") "$context names {app}\$name, and the archive no longer carries it. Line: $line"
            }
            $file = [regex]::Match($line, '-File ""\{app\}\\([A-Za-z0-9.-]+\.ps1)""(.*?)(?:";|"$)')
            if ($file.Success) {
                Assert-ScriptAccepts $context "scripts/$($file.Groups[1].Value)" @([regex]::Matches($file.Groups[2].Value, '(?:^|\s)-([A-Za-z]\w*)') | ForEach-Object { $_.Groups[1].Value })
            }
        }
    }
}
Assert-That (@($setupProfiles.PSObject.Properties | Where-Object { @($_.Value.UninstallRun) -match 'tray\.ps1"" -ClearNotifications' }).Count -ge 1) 'The pin holds no Setup whose uninstaller runs tray.ps1 -ClearNotifications (the v1.11 releases do).'

# --- Source-checkout update script profiles --------------------------------------------------------------------------
foreach ($id in @($sourceProfiles.PSObject.Properties.Name)) {
    $profile = $sourceProfiles.$id
    Assert-That (@($profile.calls).Count -gt 0) "Source update profile $id lists no call."
    foreach ($call in @($profile.calls)) {
        Assert-ScriptAccepts "Source update profile $id" $call.script $call.parameters
    }
}

if ($script:failures.Count -gt 0) {
    Write-Host "Release pin tests failed: $($script:failures.Count) assertion(s)."
    exit 1
}

Write-Host "Release pin tests passed ($($tags.Count) releases, $(@($tags | Where-Object { -not $_.readable }).Count) unreadable)."
