$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

function Get-ParsedScript([string] $path) {
    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($path, [ref]$tokens, [ref]$errors)
    if ($errors.Count) { throw ($errors | Out-String) }
    return $ast
}

$updaterAst = Get-ParsedScript (Join-Path $root 'scripts/update-release.ps1')
$functionAst = $updaterAst.Find({
    param($node)
    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Get-ReleaseAssets'
}, $true)
if (-not $functionAst) { throw 'Get-ReleaseAssets not found.' }
Invoke-Expression $functionAst.Extent.Text

$trayAst = Get-ParsedScript (Join-Path $root 'scripts/tray.ps1')
$assignment = $trayAst.Find({
    param($node)
    $node -is [System.Management.Automation.Language.AssignmentStatementAst] -and
        $node.Left.Extent.Text -eq '$script:updateCheckScript'
}, $true)
if (-not $assignment) { throw 'Tray update check not found.' }
$trayCheck = Invoke-Expression $assignment.Right.Extent.Text

$script:releases = @()
$script:calls = 0
$script:sleeps = 0
$script:apiError = $null
$script:localError = $null
$script:localVersion = '1.0.3'
$script:status = $null
$script:requested = [System.Collections.Generic.List[object]]::new()
$releaseApi = 'https://api.github.com/repos/qvotaxon/ai-session-stats/releases/latest'
$headers = @{ 'Cache-Control' = 'no-cache' }
$ExpectedTag = 'v1.0.4'

function Invoke-RestMethod {
    param($Uri, $Headers, $TimeoutSec, $Method)
    if ($Uri -like 'http://127.0.0.1:*') {
        if ($script:localError) { Write-Error $script:localError; return }
        $script:requested.Add([pscustomobject]@{ Uri = $Uri; Method = $Method; Headers = $Headers; TimeoutSec = $TimeoutSec })
        if ($Uri -like '*/version') { return [pscustomobject]@{ version = $script:localVersion } }
        return $script:status
    }
    if ($Headers['Cache-Control'] -ne 'no-cache') { throw 'Missing no-cache header.' }
    if ($script:apiError) {
        $record = [System.Management.Automation.ErrorRecord]::new(
            [System.Net.WebException]::new('The remote server returned an error: (403) Forbidden.'),
            'WebCmdletWebResponseException', [System.Management.Automation.ErrorCategory]::InvalidOperation, $Uri)
        $record.ErrorDetails = [System.Management.Automation.ErrorDetails]::new($script:apiError)
        Write-Error -ErrorRecord $record
        return
    }
    $index = [Math]::Min($script:calls, $script:releases.Count - 1)
    $script:calls++
    return $script:releases[$index]
}
function Start-Sleep { param($Seconds) $script:sleeps++ }
function Write-UpdateLog { param($message) }
function Assert([bool] $condition, [string] $message) {
    if (-not $condition) { throw $message }
}
function Assert-Throws([scriptblock] $action, [string] $expected) {
    try { & $action } catch {
        if ($_.Exception.Message -like "*$expected*") { return }
        throw
    }
    throw "Expected error containing '$expected'."
}
function New-Release([string] $tag, [object[]] $assets) {
    return [pscustomobject]@{ tag_name = $tag; prerelease = $false; draft = $false; assets = $assets }
}

$zip = [pscustomobject]@{ name = 'SessionInsights-win-x64.zip'; state = 'uploaded' }
$checksum = [pscustomobject]@{ name = 'SessionInsights-win-x64.zip.sha256'; state = 'uploaded' }
$bundle = [pscustomobject]@{ name = 'SessionInsights-win-x64.zip.sigstore.json'; state = 'uploaded' }
$incomplete = New-Release 'v1.0.4' @($zip)
$noBundle = New-Release 'v1.0.4' @($zip, $checksum)
$complete = New-Release 'v1.0.4' @($zip, $checksum, $bundle)

# The updater needs the archive, its checksum and the build provenance bundle, and waits for all three.
$script:releases = @($incomplete, $noBundle, $complete)
$assets = Get-ReleaseAssets
Assert ($assets[0] -eq $zip -and $assets[1] -eq $checksum -and $assets[2] -eq $bundle) 'Updater did not return the archive, checksum and provenance bundle.'
Assert ($script:calls -eq 3 -and $script:sleeps -eq 2) 'Updater did not keep waiting until the provenance bundle was published.'

$script:calls = 0
$script:sleeps = 0
$script:releases = @($noBundle)
Assert-Throws { Get-ReleaseAssets } 'build provenance bundle'
Assert ($script:calls -eq 5 -and $script:sleeps -eq 4) 'Updater accepted a release without its provenance bundle.'

$script:calls = 0
$script:sleeps = 0
$script:releases = @($incomplete)
Assert-Throws { Get-ReleaseAssets } 'missing its application archive, SHA-256 checksum or build provenance bundle'
Assert ($script:calls -eq 5 -and $script:sleeps -eq 4) 'Updater did not stop after the retry limit.'

$script:calls = 0
$script:releases = @($incomplete, (New-Release 'v1.0.5' @($zip, $checksum, $bundle)))
Assert-Throws { Get-ReleaseAssets } 'no longer the latest stable release'
Assert ($script:calls -eq 2) 'Updater did not revalidate the tag on retry.'

# The updater's rule for what it accepts: a prerelease, a draft or a preview tag is no longer "the latest stable release".
foreach ($kind in @('prerelease', 'draft', 'preview-tag', 'numbered-preview-tag')) {
    $unsupported = New-Release 'v1.0.4' @($zip, $checksum)
    if ($kind -eq 'preview-tag') {
        $unsupported.tag_name = 'v1.0.4-preview'
    } elseif ($kind -eq 'numbered-preview-tag') {
        $unsupported.tag_name = 'v1.0.4-preview.7'
    } else {
        $unsupported.$kind = $true
    }
    $script:releases = @($unsupported)
    $script:calls = 0
    Assert-Throws { Get-ReleaseAssets } 'no longer the latest stable release'
}

$zipPending = [pscustomobject]@{ name = $zip.name; state = 'new' }
$script:calls = 0
$script:releases = @((New-Release 'v1.0.4' @($zipPending, $checksum)))
Assert-Throws { Get-ReleaseAssets } 'missing its application archive, SHA-256 checksum or build provenance bundle'

$script:apiError = '{"message":"API rate limit exceeded for the network."}'
Assert-Throws { Get-ReleaseAssets } '403'
$script:apiError = $null

# The tray no longer asks GitHub: it maps the installed server's answer (ADR-0024). The release rules it used to hold are
# tested against the server (AppUpdatesTests). Here: the mapping of the server's answer to the tray's result and texts.
function New-Status([hashtable] $overrides = @{}) {
    $status = [ordered]@{
        currentVersion = '1.0.3'; latestVersion = '1.0.4'; latestTag = 'v1.0.4'; available = $true; error = 'none'; fresh = $true
    }
    foreach ($key in $overrides.Keys) { $status[$key] = $overrides[$key] }
    return [pscustomobject]$status
}
function Invoke-TrayCheck([bool] $manual = $false) {
    $script:requested.Clear()
    return & $trayCheck 5180 $manual
}

$script:status = New-Status
$result = Invoke-TrayCheck
Assert ($result.Available -and $result.LatestTag -eq 'v1.0.4' -and $result.LatestVersion -eq '1.0.4' -and -not $result.CheckError) 'The tray did not map an available update.'
Assert ($result.CurrentVersion -eq '1.0.3') 'The tray lost the installed version.'
Assert ($script:requested.Count -eq 2 -and $script:requested[0].Uri -eq 'http://127.0.0.1:5180/version' -and $script:requested[1].Uri -eq 'http://127.0.0.1:5180/update-status' -and $script:requested[1].Method -ne 'Post') 'An automatic read must be the version plus one GET of /update-status.'
Assert (-not ($script:requested | Where-Object { $_.Uri -notlike 'http://127.0.0.1:5180/*' })) 'The tray asked a host other than the local server.'

$result = Invoke-TrayCheck $true
Assert ($script:requested[1].Uri -eq 'http://127.0.0.1:5180/update-status/check' -and $script:requested[1].Method -eq 'Post') 'A manual check must POST /update-status/check.'
Assert ($script:requested[1].Headers['X-Session-Insights-Client'] -eq 'tray') 'The live check lacks the client header.'
Assert ($script:requested[1].TimeoutSec -ge 20 -and $script:requested[1].TimeoutSec -le 30) 'The live check has no timeout of about 25 seconds.'
Assert ($result.Fresh) 'A fresh answer was not reported as fresh.'
$script:status = New-Status @{ fresh = $false }
Assert (-not (Invoke-TrayCheck $true).Fresh) 'A cached answer was not reported as not fresh.'

# Error codes map to the tray's texts. The last good result stays visible next to a code.
$texts = [ordered]@{
    'not-checked' = 'has not checked for updates yet'
    'rate-limited' = 'GitHub API rate limit reached'
    'not-ready' = 'not ready for update yet'
    'unreachable' = 'could not be reached'
    'invalid-release' = 'did not return a supported stable release'
    'source-install' = 'cannot check for updates'
}
foreach ($code in $texts.Keys) {
    $script:status = New-Status @{ error = $code; available = $false; latestTag = $null; latestVersion = $null }
    $result = Invoke-TrayCheck
    Assert ($result.CheckError -like "*$($texts[$code])*") "The code $code did not map to its text: $($result.CheckError)"
    Assert (-not $result.Available -and -not $result.LatestTag -and $result.CurrentVersion -eq '1.0.3') "The code $code left an update available or hid the installed version."
}
$script:status = New-Status @{ error = 'rate-limited' }
$result = Invoke-TrayCheck
Assert ($result.Available -and $result.CheckError -like '*rate limit reached*') 'A failed check hid the last good result instead of showing both.'

# The answer is checked strictly.
$invalid = [ordered]@{
    'an unknown error code' = @{ error = 'surprise' }
    'a non-string error code' = @{ error = 5 }
    'available given as text' = @{ available = 'true' }
    'available given as a number' = @{ available = 1 }
    'a tag without the v' = @{ latestTag = '1.0.4' }
    'a preview tag' = @{ latestTag = 'v1.0.4-preview'; latestVersion = '1.0.4' }
    'a tag with trailing text' = @{ latestTag = "v1.0.4`n" }
    'a version that is not X.Y.Z' = @{ latestVersion = '1.0' }
    'a tag and a version that differ' = @{ latestVersion = '1.0.5' }
    'a tag without a version' = @{ latestVersion = $null }
    'a version without a tag' = @{ latestTag = $null }
    'available without a tag' = @{ latestTag = $null; latestVersion = $null }
    'a different installed version' = @{ currentVersion = '9.9.9' }
    'a missing installed version' = @{ currentVersion = $null }
    'an installed version that is a number' = @{ currentVersion = 1.0 }
}
foreach ($case in $invalid.Keys) {
    $script:status = New-Status $invalid[$case]
    $result = Invoke-TrayCheck
    Assert (-not $result.Available -and -not $result.LatestTag -and $result.CheckError -like '*invalid update status*') "The tray accepted $case."
}
$script:status = New-Status @{ fresh = 'yes' }
$result = Invoke-TrayCheck $true
Assert (-not $result.Available -and $result.CheckError -like '*invalid update status*') 'The tray accepted a live answer whose fresh is not a boolean.'
$script:status = $null
$result = Invoke-TrayCheck
Assert (-not $result.Available -and $result.CheckError -like '*invalid update status*') 'The tray accepted an empty answer.'

$script:localVersion = '1.0.3-preview'
$script:status = New-Status @{ currentVersion = '1.0.3-preview' }
Assert ((Invoke-TrayCheck).Available) 'The tray refused a preview install whose answer names the same version.'
$script:localVersion = '1.0.3-invalid'
Assert-Throws { Invoke-TrayCheck } 'invalid version'
$script:localVersion = '1.0.3'
$script:status = $null
$script:requested = [System.Collections.Generic.List[object]]::new()
$script:status = New-Status

# A local error (the server is not answering) is an error, also in the background runspace where a failed request is
# not terminating by default.
$script:localError = 'The local server is unavailable.'
Assert-Throws { Invoke-TrayCheck } 'local server is unavailable'
$script:localError = $null
$runspace = [powershell]::Create()
try {
    $mock = 'function Invoke-RestMethod {' + (Get-Command Invoke-RestMethod).Definition + '}'
    $null = $runspace.AddScript($mock).AddScript('$script:requested = [System.Collections.Generic.List[object]]::new(); $script:localVersion = ''1.0.3''; $script:localError = ''The local server is unavailable.''; $ErrorActionPreference = ''Continue''')
    $null = $runspace.AddScript($trayCheck.ToString()).AddArgument(5180).AddArgument($false)
    $handle = $runspace.BeginInvoke()
    $threw = $false
    try { $null = $runspace.EndInvoke($handle) } catch { $threw = $_.Exception.GetBaseException().Message -like '*local server is unavailable*' }
    Assert ($threw) 'The background check did not report that the local server is unavailable.'
} finally {
    $runspace.Dispose()
}

$pollCall = $trayAst.Find({
    param($node)
    $node -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and
        $node.Expression.Extent.Text -eq '$pollTimer' -and $node.Member.Value -eq 'add_Tick'
}, $true)
if (-not $pollCall) { throw 'Tray result handler not found.' }
$poll = $pollCall.Arguments[0].ScriptBlock.GetScriptBlock()
# The handler also takes a finished notification poll. With none in flight the tray's own function does nothing, so this
# test, which is about the update check, runs it as it is.
$completeFunction = $trayAst.Find({
    param($node)
    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Complete-NotificationPoll'
}, $true)
if (-not $completeFunction) { throw 'Tray notification poll function not found.' }
. ([scriptblock]::Create($completeFunction.Extent.Text))
# The handler also sets the test item's visibility from the version, so its rule and the item it sets are the stubs here.
foreach ($visibilityName in 'Get-TestItemVisibility', 'Test-SourceInstallMarker') {
    $visibilityFunction = $trayAst.Find({
        param($node)
        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $visibilityName
    }, $true)
    if (-not $visibilityFunction) { throw "$visibilityName not found." }
    . ([scriptblock]::Create($visibilityFunction.Extent.Text))
}
$script:testNotification = [pscustomobject]@{ Visible = $false }
$script:notificationPoll = $null
$script:probe = $null
$script:versionItem = [pscustomobject]@{ Text = 'Installed version: checking...' }
$script:updateAvailable = [pscustomobject]@{ Text = 'Update to v1.0.4'; Visible = $true }
$script:checkForUpdates = [pscustomobject]@{ Enabled = $false; ToolTipText = '' }
$script:checkRequested = $false
$script:updateCheckHandle = [pscustomobject]@{ IsCompleted = $true }
$script:updateCheck = [pscustomobject]@{}
$script:updateCheck | Add-Member ScriptMethod EndInvoke {
    param($handle)
    [pscustomobject]@{
        CurrentVersion = '1.0.3'
        LatestTag = $null
        Available = $false
        CheckError = 'GitHub API rate limit reached.'
    }
}
$script:updateCheck | Add-Member ScriptMethod Dispose {}
& $poll
Assert ($script:versionItem.Text -eq 'Installed version: 1.0.3') 'The menu hid the local version after a failed GitHub check.'
Assert (-not $script:updateAvailable.Visible -and -not $script:latestTag) 'The menu retained a stale update after a failed check.'
Assert ($script:checkForUpdates.ToolTipText -like '*rate limit reached*') 'The menu did not expose the background check error.'
Assert ($script:checkForUpdates.Enabled -and -not $script:updateCheck) 'The menu did not finish its update check.'

# The packaging workflow must attest provenance and an SBOM with least-privilege permissions.
$workflow = Get-Content (Join-Path $root '.github/workflows/package-release.yml') -Raw
Assert ($workflow -match 'actions/attest-build-provenance@[0-9a-f]{40}') 'The workflow does not pin actions/attest-build-provenance by SHA.'
Assert ($workflow -match 'actions/attest-sbom@[0-9a-f]{40}') 'The workflow does not pin actions/attest-sbom by SHA.'
Assert ($workflow -match 'anchore/sbom-action@[0-9a-f]{40}') 'The workflow does not pin the SBOM generator by SHA.'
Assert (([regex]::Matches($workflow, 'id-token:\s*write')).Count -ge 2) 'The archive and installer attestation jobs do not both request id-token: write.'
Assert (([regex]::Matches($workflow, 'attestations:\s*write')).Count -ge 2) 'The archive and installer attestation jobs do not both request attestations: write.'
# Attestation must happen in jobs gated to the non-preview path, so the build and installer jobs
# (and the preview caller) never need id-token or attestations write.
Assert (([regex]::Matches($workflow, '(?m)^  attest-\w+:\r?\n    needs: \w+\r?\n    if: inputs\.preview == false')).Count -ge 2) 'The attestation work is not isolated into jobs gated to the non-preview release path.'
foreach ($job in @('build', 'installer')) {
    $jobBlock = [regex]::Match($workflow, "(?ms)^  $job`:\r?\n.*?(?=^  \w)")
    Assert ($jobBlock.Success) "The $job job was not found."
    Assert (-not ($jobBlock.Value -match 'id-token:\s*write') -and -not ($jobBlock.Value -match 'attestations:\s*write')) "The $job job requests attestation permissions it no longer needs."
}
Assert ($workflow -match 'SessionInsights-win-x64\.spdx\.json') 'The workflow does not produce an SBOM asset.'
Assert ($workflow -match 'SessionInsights-win-x64\.zip\.sigstore\.json') 'The workflow does not publish the provenance bundle for offline verification.'
Assert ($workflow -match 'pnpm-lock\.yaml') 'The SBOM does not cover the frontend pnpm dependency inventory.'

# The installer's provenance bundle is collected and published for stable releases, like the archive's, so the
# installer can be verified offline and without a login.
$attestInstaller = [regex]::Match($workflow, '(?ms)^  attest-installer:\r?\n.*?(?=^  \w)')
Assert ($attestInstaller.Success) 'The attest-installer job was not found.'
Assert ($attestInstaller.Value -match '(?m)^        id: attest-installer\r?$') 'The installer attestation step has no id, so its bundle cannot be collected.'
Assert ($attestInstaller.Value -match 'cp "\$\{\{ steps\.attest-installer\.outputs\.bundle-path \}\}" SessionInsights-Setup\.exe\.sigstore\.json') 'The installer provenance bundle is not collected as SessionInsights-Setup.exe.sigstore.json.'
Assert ($attestInstaller.Value -match '(?s)name: package-installer-provenance\s+if-no-files-found: error\s+path: SessionInsights-Setup\.exe\.sigstore\.json') 'The installer provenance bundle is not uploaded as a workflow artifact that fails when the file is missing.'
$publishJob = [regex]::Match($workflow, '(?ms)^  publish:\r?\n.*\z').Value
Assert ($publishJob.Length -gt 0) 'The publish job was not found.'
Assert ($publishJob -match "pattern: package-\*") 'The publish job does not download the package-* artifacts, so it would miss the installer bundle.'
$uploads = [regex]::Match($publishJob, '(?s)if \[\[ "\$PREVIEW" == true \]\]; then\s+gh release upload[^\n]*\n(.*?)\n\s+else\s+gh release upload[^\n]*\n(.*?)\n\s+fi')
Assert ($uploads.Success) 'The preview and stable release upload lists were not found.'
Assert ($uploads.Groups[1].Value -notmatch 'sigstore\.json') 'The preview release upload must not include provenance bundles (previews are not attested).'
Assert ($uploads.Groups[2].Value -match 'SessionInsights-Setup\.exe\.sigstore\.json') 'The stable release does not upload the installer provenance bundle.'
$stableCheck = [regex]::Match($publishJob, '(?s)if \[\[ "\$PREVIEW" != true \]\]; then\s+gh release view[^\n]*\n(.*?)\n\s+fi')
Assert ($stableCheck.Success) 'The stable-only asset presence check was not found in the publish job.'
Assert ($stableCheck.Groups[1].Value -match 'index\("SessionInsights-Setup\.exe\.sigstore\.json"\) != null') 'The stable-only presence check does not require the installer provenance bundle before publishing.'
Assert (-not ($publishJob -match 'id-token:\s*write') -and -not ($publishJob -match 'attestations:\s*write')) 'The publish job must not request id-token or attestations write permissions.'

# GitHub rejects a reusable workflow call when a callee job requests more than the caller grants, even
# for jobs skipped by `if`. Both callers must therefore grant the attestation scopes as a ceiling.
$release = Get-Content (Join-Path $root '.github/workflows/release.yml') -Raw
foreach ($callerName in @('release', 'preview')) {
    $caller = [regex]::Match($release, "(?ms)^  ${callerName}:\r?\n.*?(?=^  [\w-]+:\r?\n|\z)")
    Assert ($caller.Success) "The $callerName caller job was not found."
    Assert ($caller.Value -match 'id-token:\s*write' -and $caller.Value -match 'attestations:\s*write') "The $callerName caller does not grant id-token and attestations write, so GitHub would reject the reusable workflow call."
}
# The ceiling is only safe because every callee job narrows its own permissions: no job may inherit
# the ceiling, and only the attest-* jobs may request the attestation scopes.
$jobsSection = $workflow.Substring($workflow.IndexOf('jobs:'))
$jobBlocks = [regex]::Matches($jobsSection, '(?ms)^  ([\w-]+):\r?\n.*?(?=^  [\w-]+:\r?\n|\z)')
Assert ($jobBlocks.Count -ge 5) 'The packaging jobs were not found.'
foreach ($jobBlock in $jobBlocks) {
    $jobName = $jobBlock.Groups[1].Value
    Assert ($jobBlock.Value -match '(?m)^    permissions:') "The $jobName job does not set its own permissions and would inherit the caller ceiling."
    if ($jobName -notlike 'attest-*') {
        Assert (-not ($jobBlock.Value -match 'id-token:\s*write') -and -not ($jobBlock.Value -match 'attestations:\s*write')) "The $jobName job requests attestation permissions."
    }
}

# The updater's provenance verifier ships with the app (ADR-0014): a pinned gh and the Sigstore trusted root, in a
# tools folder that Setup installs outside the app folder the updater swaps.
$pin = Get-Content (Join-Path $root 'scripts/tools/gh-pin.json') -Raw | ConvertFrom-Json
Assert ($pin.repository -eq 'cli/cli' -and $pin.version -match '^\d+\.\d+\.\d+$') 'The gh pin does not name a cli/cli release version.'
Assert ($pin.asset -eq "gh_$($pin.version)_windows_amd64.zip") 'The gh pin asset does not match its version.'
Assert ($pin.sha256 -match '^[0-9a-f]{64}$') 'The gh pin does not carry a SHA-256.'
Assert ($workflow -match 'scripts/tools/gh-pin\.json') 'The packaging workflow does not read the gh pin.'
Assert ($workflow -match 'sha256sum --check') 'The packaging workflow does not check the pinned gh SHA-256.'
Assert ($workflow -match 'gh attestation trusted-root > release/tools/trusted_root\.jsonl') 'The packaging workflow does not ship the Sigstore trusted root.'
Assert ($workflow -match 'zip -qr \.\./SessionInsights-win-x64\.zip app scripts tools') 'The release archive does not carry the verifier tools.'
Assert ($workflow -match 'cp -R release/tools sbom-source/tools') 'The SBOM does not cover the bundled verifier.'
$installer = Get-Content (Join-Path $root 'scripts/installer/SessionInsights.iss') -Raw
Assert ($installer -match '(?m)^Source: "\{#SourceDir\}\\tools\\\*"; DestDir: "\{localappdata\}\\SessionInsights\\tools"') 'Setup does not install the verifier tools to the data folder, outside the app folder.'
Assert ($installer -notmatch 'tools[^"\r\n]*"; DestDir: "\{app\}') 'Setup installs the verifier tools inside the app folder the updater swaps.'
Assert ($installer -match 'Name: "\{localappdata\}\\SessionInsights\\tools"') 'Uninstall does not remove the verifier tools.'
$notices = Get-Content (Join-Path $root 'THIRD-PARTY-NOTICES.md') -Raw
Assert ($notices -match 'MIT License' -and $notices -match 'GitHub CLI') 'The third-party notice does not carry the gh licence.'
# The runtime and framework packs the publish restored carry notice files (#454). They go into the tools folder,
# which Setup installs and the updater replaces as a whole, next to the gh licence.
$packs = @{ 'Microsoft.NETCore.App.Runtime.win-x64' = 'dotnet-runtime'; 'Microsoft.AspNetCore.App.Runtime.win-x64' = 'aspnetcore' }
foreach ($pack in $packs.Keys) {
    Assert ($workflow -match "(?m)^\s+ship $([regex]::Escape($pack)) $([regex]::Escape($packs[$pack]))\s*$") "The packaging workflow does not ship the notice files of the $pack pack."
    foreach ($shipped in "LICENSE-$($packs[$pack]).txt", "THIRD-PARTY-NOTICES-$($packs[$pack]).txt") {
        Assert ($notices -match [regex]::Escape($shipped)) "The third-party notice does not say where $shipped is shipped."
    }
}
Assert ($workflow -match [regex]::Escape('runtimepack.$id/') -and $workflow -match 'release/app/SessionInsights\.Web\.deps\.json') 'The packaging workflow does not take the pack version from the publish output.'
Assert ($workflow -match [regex]::Escape('cp "$license" "release/tools/LICENSE-$short.txt"') -and $workflow -match [regex]::Escape('cp "$notices" "release/tools/THIRD-PARTY-NOTICES-$short.txt"')) 'The packaging workflow does not copy the pack notice files into the tools folder.'
# The runtime notice names the runtime packs it was checked against and the SDK that restores them. An SDK bump in
# global.json fails here until the SDK number in the notice is changed too (#455). This ties the SDK number and the
# consistency of the versions inside the notice (pack version, SDK major, notice links). It does not read the packs
# that the SDK restores: whoever changes the SDK number has to check the notice against the new packs.
$sdkVersion = (Get-Content (Join-Path $root 'global.json') -Raw | ConvertFrom-Json).sdk.version
$noticeSdk = [regex]::Match($notices, 'restored by SDK (\d+\.\d+\.\d+)')
$noticePacks = [regex]::Match($notices, 'Checked against the (\d+\.\d+\.\d+) packs')
Assert ($noticeSdk.Success -and $noticePacks.Success) 'The third-party notice does not name the runtime version and the SDK it was checked against.'
Assert ($noticeSdk.Groups[1].Value -eq $sdkVersion) "The third-party notice was checked against SDK $($noticeSdk.Groups[1].Value), but global.json pins $sdkVersion. Check THIRD-PARTY-NOTICES.md against the new runtime packs and update it."
Assert ($noticePacks.Groups[1].Value.Split('.')[0] -eq $sdkVersion.Split('.')[0]) 'The runtime version in the third-party notice does not have the major version of the SDK in global.json.'
foreach ($repository in 'runtime', 'aspnetcore') {
    $tags = [regex]::Matches($notices, "github\.com/dotnet/$repository/blob/v(\d+\.\d+\.\d+)/[^\s)]*")
    Assert ($tags.Count -gt 0) "The third-party notice has no link to the dotnet/$repository notice file at a release tag."
    foreach ($tag in $tags) {
        Assert ($tag.Groups[1].Value -eq $noticePacks.Groups[1].Value) "The dotnet/$repository link $($tag.Value) in the third-party notice names a different version than the one it was checked against."
    }
}
$packagingText = Get-Content (Join-Path $root '.github/workflows/package-release.yml') -Raw
Assert ($packagingText -match [regex]::Escape('cp scripts/start-update.ps1 release/app/start-update.ps1')) 'The packaging workflow does not ship start-update.ps1 next to the updater, so the dashboard could not start an update.'
$updaterText = Get-Content (Join-Path $root 'scripts/update-release.ps1') -Raw
Assert ($updaterText -match "\`$toolsRoot = Join-Path \`$dataRoot 'tools'") 'The updater does not look for the verifier outside the app folder.'
$healthIndex = $updaterText.IndexOf('did not become healthy')
$toolsIndex = $updaterText.IndexOf('Update-VerifierTools $packageRoot')
Assert ($healthIndex -gt 0 -and $toolsIndex -gt $healthIndex) 'The verifier tools must be replaced only after the update is verified and healthy.'
# Verification is mandatory (#147): the updater never accepts an archive on its checksum alone.
Assert ($updaterText -notmatch 'provenanceWarning') 'The updater still carries a provenance warning path.'
Assert ($updaterText -notmatch 'SHA-256 checksum only') 'The updater still accepts a download on its SHA-256 checksum alone.'
Assert ($updaterText -match "(?s)Stop-Tray\s+Assert-VerifierInstalled") 'The updater does not require the verifier before downloading.'
Assert ($updaterText -match '(?m)^\s*Test-ReleaseProvenance \$archivePath \$bundlePath \$releaseCommit( \(\$VerifierTimeoutSeconds \* 1000\))?\s*$') 'The updater must call Test-ReleaseProvenance and let it throw, not collect a warning.'
Assert ($updaterText -notmatch 'Get-Command gh') 'The updater uses a gh on PATH instead of the bundled verifier.'
# The verifier is looked up once, by its absolute path in the tools folder. Any other Get-Command (a fallback to a gh
# on PATH under any name) would make an update depend on what else is installed.
Assert (([regex]::Matches($updaterText, 'Get-Command')).Count -eq 1) 'The updater looks up commands other than the bundled verifier.'
$findAst = Get-ParsedScript (Join-Path $root 'scripts/update-release.ps1')
$findFunction = $findAst.Find({
    param($node)
    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Find-GitHubCli'
}, $true)
Assert ($findFunction -and $findFunction.Extent.Text -match 'Get-Command \$bundled ') 'Find-GitHubCli must look only for the bundled gh by its absolute path.'
$verifyIndex = $updaterText.IndexOf('Test-ReleaseProvenance $archivePath $bundlePath $releaseCommit')
$extractIndex = $updaterText.IndexOf('ExtractToDirectory')
Assert ($verifyIndex -gt 0 -and $extractIndex -gt $verifyIndex) 'The archive must be verified before it is extracted.'
$trayText = Get-Content (Join-Path $root 'scripts/tray.ps1') -Raw
Assert ($trayText -notmatch 'github.com|api.github') 'The tray names a GitHub host: the server is the only component that asks GitHub (ADR-0024).'
# A stable release is published only with its provenance bundle: the publish job requires the attestation jobs and
# checks that the bundle is among the uploaded assets before it publishes.
Assert ($workflow -match "needs\.attest-archive\.result == 'success' && needs\.attest-installer\.result == 'success'") 'The publish job does not require the attestation jobs for a stable release.'
Assert ($workflow -match '(?s)SessionInsights-win-x64\.zip\.sigstore\.json\s+\\\s+SessionInsights-win-x64\.spdx\.json') 'The stable publish step does not upload the provenance bundle.'
Assert ($stableCheck.Success -and $stableCheck.Groups[1].Value -match 'index\("SessionInsights-win-x64\.zip\.sigstore\.json"\) != null') 'The stable-only presence check does not require the provenance bundle before publishing.'
$installTaskText = Get-Content (Join-Path $root 'scripts/install-task.ps1') -Raw
Assert ($installTaskText -match 'if \(\$PublishedApp -and -not \$SkipUpdaterCopy\) \{\s*try \{\s*Install-VerifierToolsIfMissing \$repo') 'The install script does not deliver the verifier tools to an install that predates them, or does so outside the published-app, non-rollback path.'

# The source-install marker (#541): install-task.ps1 writes it only when it publishes from source, and a release install must
# never keep it. Setup and the updater both end in install-task.ps1 -PublishedApp, which removes it; the updater also replaces
# the whole app folder; uninstall removes it. The functions run for real in a throwaway folder.
$installTaskAst = Get-ParsedScript (Join-Path $root 'scripts/install-task.ps1')
foreach ($markerFunction in 'Set-SourceInstallMarker', 'Remove-SourceInstallMarker') {
    $found = $installTaskAst.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $markerFunction }, $true)
    Assert ($null -ne $found) "install-task.ps1 does not define $markerFunction."
    Invoke-Expression $found.Extent.Text
}
$markerFolder = Join-Path ([System.IO.Path]::GetTempPath()) ('si-marker-' + [guid]::NewGuid().ToString('N'))
try {
    Remove-SourceInstallMarker $markerFolder
    Assert (-not (Test-Path -LiteralPath $markerFolder)) 'Removing the marker from a missing folder created it or failed.'
    New-Item -ItemType Directory -Path $markerFolder | Out-Null
    Set-SourceInstallMarker $markerFolder
    $markerFile = Join-Path $markerFolder 'source-install.marker'
    Assert (Test-Path -LiteralPath $markerFile -PathType Leaf) 'A source install did not get the marker file.'
    Assert ((Get-Content -LiteralPath $markerFile -Raw) -notmatch '[A-Za-z]:[\\/]|Users') 'The marker holds a path or a user name.'
    Set-SourceInstallMarker $markerFolder
    Remove-SourceInstallMarker $markerFolder
    Assert (-not (Test-Path -LiteralPath $markerFile)) 'A release install over a source install kept the marker.'
    Remove-SourceInstallMarker $markerFolder
} finally {
    Remove-Item -LiteralPath $markerFolder -Recurse -Force -ErrorAction SilentlyContinue
}
Assert ($installTaskText -match '(?s)if \(\$PublishedApp\) \{\s*Remove-SourceInstallMarker \$InstallPath') 'The published-app path (Setup, updater) does not remove the source-install marker.'
Assert ($installTaskText -match '(?s)\}\s*else \{.*Write-Host "Publishing to.*dotnet publish.*Set-SourceInstallMarker \$InstallPath') 'The source publish does not write the marker after dotnet publish.'

# The status line executable in a source install (#537, ADR-0028, owner decision Q7). install-task.ps1 runs for real here, with
# `dotnet`, the scheduled-task cmdlets and Get-Service shadowed by functions (a function wins over a cmdlet and an executable,
# and a script called with & sees the caller's functions), so nothing is published, registered or removed. update.ps1 is
# pinned by text only: a real run would call the real uninstall-task.ps1, which must never run from a test.
# The stubs run in the scope of whichever script calls them, so the state they share is global, not $script:.
$sourceTest = Join-Path ([System.IO.Path]::GetTempPath()) ('si-source-' + [guid]::NewGuid().ToString('N'))
$global:dotnetCalls = New-Object System.Collections.Generic.List[string]
$global:statusLineFails = $false
$global:webSawExe = $null
$global:registered = 0
function dotnet {
    $line = $args -join ' '
    $global:dotnetCalls.Add($line)
    $global:LASTEXITCODE = 0
    $out = $args[[Array]::IndexOf($args, '--output') + 1]
    if ($line -match 'SessionInsights\.StatusLine\.csproj') {
        if ($global:statusLineFails) { $global:LASTEXITCODE = 1; return }
        New-Item -ItemType Directory -Force -Path $out | Out-Null
        Set-Content -LiteralPath (Join-Path $out 'SessionInsights.StatusLine.exe') -Value 'statusline-bytes' -NoNewline
    }
    elseif ($line -match 'SessionInsights\.Web\.csproj') {
        $given = @($args | Where-Object { "$_" -like '-p:StatusLineExePath=*' })
        $global:webSawExe = $given.Count -eq 1 -and (Test-Path -LiteralPath ("$($given[0])" -replace '^-p:StatusLineExePath=', '') -PathType Leaf)
        New-Item -ItemType Directory -Force -Path $out | Out-Null
        Set-Content -LiteralPath (Join-Path $out 'SessionInsights.Web.exe') -Value 'server' -NoNewline
    }
}
function Get-ScheduledTask { $null }
function Get-Service { $null }
function New-ScheduledTaskAction { $null }
function New-ScheduledTaskTrigger { $null }
function New-ScheduledTaskPrincipal { $null }
function New-ScheduledTaskSettingsSet { $null }
function Register-ScheduledTask { $global:registered++ }
function Start-ScheduledTask { }
try {
    $installTask = Join-Path $root 'scripts/install-task.ps1'
    $before = @(Get-ChildItem -LiteralPath ([System.IO.Path]::GetTempPath()) -Directory -Filter 'si-statusline-*' -ErrorAction SilentlyContinue).Count

    # 1. A source install publishes the executable first, stamps that file into the server and puts the same bytes in the app folder.
    $app = Join-Path $sourceTest 'ok'
    & $installTask -InstallPath $app -SkipFrontend -SkipUpdaterCopy | Out-Null
    $order = @($global:dotnetCalls | ForEach-Object { if ($_ -match 'StatusLine\.csproj') { 'statusline' } elseif ($_ -match 'Web\.csproj') { 'web' } })
    Assert (($order -join ',') -eq 'statusline,web') "A source install did not publish the status line executable before the server: $($order -join ',')."
    Assert ($global:dotnetCalls[0] -match '--runtime win-x64' -and $global:dotnetCalls[0] -match '--self-contained false' -and $global:dotnetCalls[0] -match '-p:PublishTrimmed=false') 'The source install does not publish the executable framework-dependent and untrimmed (owner decision Q7).'
    Assert ($global:webSawExe -eq $true) 'The server was published without -p:StatusLineExePath naming an existing file.'
    Assert ((Get-Content -LiteralPath (Join-Path $app 'SessionInsights.StatusLine.exe') -Raw) -eq 'statusline-bytes') 'The status line executable was not copied into the app folder.'
    Assert ($global:registered -eq 1) 'A successful source install did not register the task.'
    Assert (@(Get-ChildItem -LiteralPath ([System.IO.Path]::GetTempPath()) -Directory -Filter 'si-statusline-*' -ErrorAction SilentlyContinue).Count -eq $before) 'The temporary status line publish folder was not removed.'

    # 2. A failed executable publish stops the install before the app folder is touched and before the task is registered.
    $global:dotnetCalls.Clear(); $global:statusLineFails = $true; $global:registered = 0
    $app = Join-Path $sourceTest 'failed'
    $threw = $false
    try { & $installTask -InstallPath $app -SkipFrontend -SkipUpdaterCopy | Out-Null } catch { $threw = $true }
    Assert $threw 'A failed status line executable publish did not stop the source install.'
    Assert (-not ($global:dotnetCalls | Where-Object { $_ -match 'Web\.csproj' })) 'The server was published after the status line executable failed to publish.'
    Assert ((-not (Test-Path -LiteralPath $app)) -and $global:registered -eq 0) 'A failed status line executable publish touched the app folder or registered the task.'
    $global:statusLineFails = $false

    # 3. update.ps1 hands install-task.ps1 a file it published, so nothing is published twice; a missing file stops the install.
    $global:dotnetCalls.Clear(); $global:registered = 0
    $given = Join-Path $sourceTest 'given.exe'
    New-Item -ItemType Directory -Force -Path $sourceTest | Out-Null
    Set-Content -LiteralPath $given -Value 'given-bytes' -NoNewline
    $app = Join-Path $sourceTest 'given'
    & $installTask -InstallPath $app -SkipFrontend -SkipUpdaterCopy -StatusLineExe $given | Out-Null
    Assert (-not ($global:dotnetCalls | Where-Object { $_ -match 'StatusLine\.csproj' })) 'install-task.ps1 published the executable again although it was given one.'
    Assert ((Get-Content -LiteralPath (Join-Path $app 'SessionInsights.StatusLine.exe') -Raw) -eq 'given-bytes') 'The given status line executable was not the file copied into the app folder.'
    $threw = $false
    try { & $installTask -InstallPath (Join-Path $sourceTest 'missing') -SkipFrontend -SkipUpdaterCopy -StatusLineExe (Join-Path $sourceTest 'nope.exe') | Out-Null } catch { $threw = $true }
    Assert $threw 'A given status line executable that does not exist did not stop the source install.'
}
finally {
    foreach ($stub in 'dotnet', 'Get-ScheduledTask', 'Get-Service', 'New-ScheduledTaskAction', 'New-ScheduledTaskTrigger', 'New-ScheduledTaskPrincipal', 'New-ScheduledTaskSettingsSet', 'Register-ScheduledTask', 'Start-ScheduledTask') {
        Remove-Item -LiteralPath "function:$stub" -ErrorAction SilentlyContinue
    }
    Remove-Variable -Name dotnetCalls, statusLineFails, webSawExe, registered -Scope Global -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $sourceTest -Recurse -Force -ErrorAction SilentlyContinue
}
$updateText = Get-Content (Join-Path $root 'scripts/update.ps1') -Raw
$publishAt = $updateText.IndexOf('publish-statusline-exe.ps1')
$uninstallAt = $updateText.IndexOf('uninstall-task.ps1')
Assert ($publishAt -gt 0 -and $uninstallAt -gt 0 -and $publishAt -lt $uninstallAt) 'update.ps1 does not publish the status line executable before it uninstalls the task: a failed publish would leave no installation.'
Assert ($updateText -match 'install-task\.ps1''\) -InstallPath \$InstallPath -StatusLineExe \$statusLineExe') 'update.ps1 does not hand the published executable to install-task.ps1.'
$publishScript = Get-Content (Join-Path $root 'scripts/publish-statusline-exe.ps1') -Raw
Assert ($publishScript -match '--self-contained false "-p:PublishTrimmed=false" --output') 'publish-statusline-exe.ps1 is not the framework-dependent, untrimmed command the owner approved (Q7).'
$uninstallText = Get-Content (Join-Path $root 'scripts/uninstall-task.ps1') -Raw
Assert ($uninstallText -match 'source-install\.marker') 'The uninstall script does not remove the source-install marker.'
$iss = Get-Content (Join-Path $root 'scripts/installer/SessionInsights.iss') -Raw
Assert ($iss -match '(?s)\[InstallDelete\][^\[]*Type: files; Name: "\{app\}\\source-install\.marker"') 'Setup does not delete a source-install marker left in the app folder.'
Assert ((Get-Content (Join-Path $root 'scripts/update-release.ps1') -Raw) -notmatch 'source-install') 'The updater must not depend on the marker: it replaces the whole app folder and install-task.ps1 -PublishedApp clears it.'

# Immutable releases (#155, #158): a published release's tag and assets cannot change, so every preview gets its own
# tag and is created fresh, nothing moves a tag or re-drafts a release, and a stable release is verified after it
# is published. The application still reports X.Y.Z-preview.
Assert ($release -match 'tag=v\$version-preview\.\$GITHUB_RUN_NUMBER') 'Preview tags are not unique per run.'
Assert ($release -notmatch 'tag=v\$version-preview"') 'A preview tag without a unique number is still produced.'
$uniquePreviewPattern = [regex]::Escape('-preview\.[0-9]+$ ]]')
Assert (([regex]::Matches($workflow, $uniquePreviewPattern)).Count -ge 2) 'The build and publish steps do not both validate the unique preview tag.'
Assert (-not $workflow.Contains('+-preview$ ]]')) 'A preview tag without a unique number is still accepted.'
Assert ($workflow.Contains('version="${version%.*}"')) 'The application version for a preview does not drop the unique tag number.'
Assert ($workflow.Contains("-replace '\.\d+$', ''")) 'The installer version for a preview does not drop the unique tag number.'
# Nothing may move, delete or force-update a tag in the spellings checked here (-X PATCH, -XPATCH, --method PATCH,
# --method=PATCH, the same for DELETE, force=, --force), and nothing may turn a
# release back into a draft: the only `--draft` allowed is the one that creates a fresh preview.
Assert ($workflow -notmatch '(?i)(-X\s*|--method[\s=]+)["'']?(PATCH|DELETE)\b') 'A tag or release is still changed or deleted through a PATCH or DELETE API call.'
Assert ($workflow -notmatch '(?i)\bdraft\s*=\s*true') 'A release can still be turned back into a draft through the API.'
Assert ($workflow -notmatch '(?i)force\s*=|--force') 'A tag is still force-updated.'
$draftFlags = $workflow.Replace('--draft=false', '').Replace('gh release create "$RELEASE_TAG" --target "$RELEASE_REF" --draft --prerelease', '')
Assert ($draftFlags -notmatch '--draft') 'A published release can still be turned back into a draft (only creating a fresh preview as a draft is allowed).'
Assert ($workflow -match 'gh release create "\$RELEASE_TAG" --target "\$RELEASE_REF" --draft --prerelease') 'Previews are not created as fresh draft pre-releases.'
$draftCheck = $workflow.IndexOf('--json isDraft --jq .isDraft | grep -qx true')
$firstUpload = $workflow.IndexOf('gh release upload "$RELEASE_TAG"')
Assert ($draftCheck -gt 0 -and $firstUpload -gt $draftCheck) 'Assets must only be uploaded after checking that the release is still a draft.'
$finalBranches = [regex]::Match($publishJob, '(?s)(?<preview>if \[\[ "\$PREVIEW" == true \]\]; then\s+pr="\$\(gh pr view.*?)\r?\n\s+else\r?\n(?<stable>\s+gh release edit "\$RELEASE_TAG" --draft=false\r?\n.*?)\r?\n {10}fi\b')
Assert ($finalBranches.Success) 'The final preview and stable publishing branches were not found in the publish job.'
$stableBranch = $finalBranches.Groups['stable'].Value
$previewBranch = $finalBranches.Groups['preview'].Value
Assert ($stableBranch.Contains('gh release verify "$RELEASE_TAG"')) 'A stable release is not verified as immutable after it is published.'
Assert ($stableBranch.Contains('for attempt in 1 2 3 4 5 6') -and $stableBranch.Contains('sleep 10')) 'The release verification is not retried while the release attestation appears.'
Assert ($stableBranch.Contains('exit 1')) 'A stable release that cannot be verified as immutable does not fail loudly.'
Assert (-not $previewBranch.Contains('gh release verify')) 'A preview must not be verified as immutable (previews are not part of that check).'
Assert (([regex]::Matches($workflow, 'gh release verify "\$RELEASE_TAG"')).Count -eq 1) 'Only the stable release should be verified as immutable (previews are not).'
Assert ($publishJob -match '(?m)^      attestations: read\s*$') 'The publish job cannot read the release attestation that gh release verify needs.'
Assert (-not ($publishJob -match 'attestations:\s*write') -and -not ($publishJob -match 'id-token:\s*write')) 'The publish job must have read access to attestations only.'
Assert ($publishJob.Contains('is not a draft (it is already published')) 'A rerun after a successful publish fails without an explanation.'
Assert (-not $workflow.Contains('assets are replaced when the release PR changes')) 'The preview release notes still say a published preview is replaced.'
Assert (([regex]::Matches($workflow, 'this one is not changed')).Count -ge 2) 'The preview release notes do not say that a published preview is not changed.'

# The first-install script (#154) verifies the installer before Setup runs, with the identity flags and the
# requested release's commit, and the tests that guard it run in CI and in the release validation.
$installScriptText = Get-Content (Join-Path $root 'scripts/install.ps1') -Raw
foreach ($flag in @('--repo', '--signer-workflow', '--deny-self-hosted-runners', '--bundle', '--source-digest', '--source-ref')) {
    Assert ($installScriptText.Contains("'$flag'")) "The install script does not pass $flag to gh attestation verify."
}
Assert ($installScriptText -match "package-release\.yml") 'The install script does not pin the packaging workflow.'
Assert ($installScriptText -match 'SessionInsights-Setup\.exe\.sigstore\.json') 'The install script does not use the published installer bundle.'
Assert ($installScriptText -notmatch 'Zone\.Identifier') 'The install script must not write a Mark of the Web (owner decision on #154).'
foreach ($workflowFile in @('.github/workflows/ci.yml', '.github/workflows/release.yml')) {
    $workflowText = Get-Content (Join-Path $root $workflowFile) -Raw
    Assert ($workflowText -match 'scripts/tests/install-script\.tests\.ps1') "$workflowFile does not run the install script tests."
}

# The updater binds a verified update to the requested release, and pins the source ref to main as the install script
# does. Both rest on how releases are built, so a workflow change that breaks either premise fails here.
# Stable releases come only from a push to main.
Assert ($release -match '(?ms)^on:\r?\n  push:\r?\n    branches: \[main\]') 'Releases are no longer built on a push to main, so the updater source ref pin would refuse every update.'
$releasePleaseJob = [regex]::Match($release, '(?ms)^  release-please:\r?\n.*?(?=^  [\w-]+:\r?\n|\z)')
Assert ($releasePleaseJob.Success -and $releasePleaseJob.Value -match "(?m)^    if: github\.event_name == 'push'\s*$") 'The release-please job does not run only for a push.'
# Previews are built from the push path only (#165): a pull_request run never produced a preview, it only repeated the
# release tests on every pull request.
$releaseOn = [regex]::Match($release, '(?ms)^on:\r?\n.*?(?=^\S|\z)').Value
Assert (-not ($releaseOn -match 'pull_request')) 'release.yml has a pull_request trigger; previews are built from the push path only.'
$previewMetadataJob = [regex]::Match($release, '(?ms)^  preview-metadata:\r?\n.*?(?=^  [\w-]+:\r?\n|\z)')
Assert ($previewMetadataJob.Success) 'The preview-metadata job was not found.'
Assert (-not ($previewMetadataJob.Value -match 'pull_request')) 'preview-metadata still has a pull_request branch or reads the pull_request event.'
Assert ($previewMetadataJob.Value -match "github\.event_name == 'push'") 'preview-metadata does not run for a push.'
$stableReleaseJob = [regex]::Match($release, '(?ms)^  release:\r?\n.*?(?=^  [\w-]+:\r?\n|\z)')
Assert ($stableReleaseJob.Success -and $stableReleaseJob.Value -match '(?m)^    needs: \[[^\]]*\brelease-please\b[^\]]*\]') 'A stable release does not need the release-please job, so it could be built outside a push to main.'
# The application version the updater compares with the requested release is stamped from the release tag.
Assert ($workflow.Contains('-p:Version="$version"')) 'The packaging workflow does not stamp the application version from the release tag.'

# The updater's version and order checks sit directly in the main try block, in this order: the installed version is
# read right after the verifier check and before the release is looked up, and the archive version is read after the
# provenance and completeness checks and before the server is stopped. Restore-PreviousInstall holds its own stop and
# move calls ahead of the main body, so only the statements of that block are searched.
function Get-StatementText($statement) { return ($statement.Extent.Text -replace '\s+', ' ').Trim() }
$mainTries = @($updaterAst.EndBlock.Statements | Where-Object { $_ -is [System.Management.Automation.Language.TryStatementAst] })
Assert ($mainTries.Count -eq 1) 'The updater does not have exactly one top-level try block.'
$mainStatements = @($mainTries[0].Body.Statements)
function Find-MainStatement([string] $text) {
    $found = @($mainStatements | Where-Object { (Get-StatementText $_) -eq $text })
    Assert ($found.Count -eq 1) "The statement '$text' is not a single direct statement of the main try block."
    return $found[0].Extent.StartOffset
}
function Find-MainStatementLike([string] $pattern) {
    $found = @($mainStatements | Where-Object { (Get-StatementText $_) -like $pattern })
    Assert ($found.Count -eq 1) "No single direct statement of the main try block matches '$pattern'."
    return $found[0].Extent.StartOffset
}
$verifierAt = Find-MainStatement 'Assert-VerifierInstalled'
$assetsAt = Find-MainStatementLike '$zipAsset, $checksumAsset, $bundleAsset = Get-ReleaseAssets*'
$provenanceAt = Find-MainStatementLike 'Test-ReleaseProvenance $archivePath $bundlePath*'
$completeAt = Find-MainStatementLike '*does not contain a complete application*'
$serverStoppedAt = Find-MainStatement '$serverStopped = $true'
$installedReadAt = Find-MainStatement '$installedVersion = Get-AppVersion (Join-Path $InstallPath ''SessionInsights.Web.dll'')'
$installedCheckAt = Find-MainStatement 'Assert-NewerThanInstalled $ExpectedTag $installedVersion'
$archiveReadAt = Find-MainStatement '$archiveVersion = Get-AppVersion (Join-Path $newAppPath ''SessionInsights.Web.dll'')'
$archiveCheckAt = Find-MainStatement 'Assert-ArchiveVersion $ExpectedTag $archiveVersion'
Assert ($verifierAt -lt $installedReadAt -and $installedReadAt -lt $installedCheckAt -and $installedCheckAt -lt $assetsAt) 'The installed version check must come after the verifier check and before the release is looked up.'
Assert ($provenanceAt -lt $completeAt -and $completeAt -lt $archiveReadAt -and $archiveReadAt -lt $archiveCheckAt -and $archiveCheckAt -lt $serverStoppedAt) 'The archive version check must come after the provenance and completeness checks and before the server is stopped.'

Write-Host 'Release readiness tests passed.'