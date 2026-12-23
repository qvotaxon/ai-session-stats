$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'use-windows-powershell-modules.ps1')
. (Join-Path $PSScriptRoot 'TestProcessCleanup.ps1')
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$installScript = Join-Path $root 'scripts/install.ps1'

# Dot-sourcing defines the functions and the constants without running the installation.
. $installScript

function Assert([bool] $condition, [string] $message) {
    if (-not $condition) { throw $message }
}
function Assert-Throws([scriptblock] $action, [string] $expected) {
    try { & $action } catch {
        if ($_.Exception.Message -like "*$expected*") { return }
        throw "Expected an error containing '$expected' but got: $($_.Exception.Message)"
    }
    throw "Expected an error containing '$expected'."
}

Add-Type -AssemblyName System.IO.Compression.FileSystem

$testRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('SessionInsights-install-test-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testRoot -Force | Out-Null

# The pinned values in the script, captured before the tests substitute a fake archive's hash.
$scriptGhSha256 = $ghSha256
$scriptGhVersion = $ghVersion
$scriptGhAsset = $ghAsset

function New-FakeGhZip([string] $path, [string] $entryName) {
    $archive = [System.IO.Compression.ZipFile]::Open($path, 'Create')
    try {
        $entry = $archive.CreateEntry($entryName)
        $stream = $entry.Open()
        try {
            $bytes = [System.Text.Encoding]::ASCII.GetBytes('fake gh')
            $stream.Write($bytes, 0, $bytes.Length)
        } finally { $stream.Dispose() }
    } finally { $archive.Dispose() }
}

$goodZip = Join-Path $testRoot 'gh-good.zip'
New-FakeGhZip $goodZip 'bin/gh.exe'
$goodZipHash = (Get-FileHash -LiteralPath $goodZip -Algorithm SHA256).Hash
$noGhZip = Join-Path $testRoot 'gh-nogh.zip'
New-FakeGhZip $noGhZip 'bin/other.exe'

$tag = 'v9.9.9'
$commitA = 'a' * 40
$commitB = 'b' * 40
$downloadBase = "https://github.com/$repository/releases/download/$tag/"

function New-Release([bool] $withBundle = $true, [bool] $draft = $false, [bool] $prerelease = $false, [string] $installerUrl = ($downloadBase + 'SessionInsights-Setup.exe')) {
    $assets = @([pscustomobject]@{ name = 'SessionInsights-Setup.exe'; state = 'uploaded'; browser_download_url = $installerUrl })
    if ($withBundle) {
        $assets += [pscustomobject]@{ name = 'SessionInsights-Setup.exe.sigstore.json'; state = 'uploaded'; browser_download_url = ($downloadBase + 'SessionInsights-Setup.exe.sigstore.json') }
    }
    return [pscustomobject]@{ tag_name = $tag; draft = $draft; prerelease = $prerelease; assets = $assets }
}

# --- Mocks: no network, no real gh, no real Setup ---
function Invoke-RestMethod {
    param($Uri, $Headers, $TimeoutSec, $MaximumRedirection)
    $script:restCalls += $Uri
    $script:restRedirects += , $MaximumRedirection
    if ($script:restFailure) { throw $script:restFailure }
    if ($Uri -like '*/releases/latest') { return $script:release }
    if ($Uri -like '*/releases/tags/*') { return $script:release }
    if ($Uri -like '*/git/ref/tags/*') { return [pscustomobject]@{ object = $script:tagObject } }
    if ($Uri -like '*/git/tags/*') { return [pscustomobject]@{ object = $script:annotatedTarget } }
    throw "Unexpected request $Uri"
}
function Invoke-WebRequest {
    param($Uri, $OutFile, $Headers, [switch] $UseBasicParsing, $TimeoutSec)
    $script:downloads += $Uri
    if ($Uri -like '*gh_*windows_amd64.zip') { Copy-Item -LiteralPath $script:ghZip -Destination $OutFile; return }
    if ($Uri -like '*.sigstore.json') { Set-Content -LiteralPath $OutFile -Value '{}' -NoNewline; return }
    Set-Content -LiteralPath $OutFile -Value 'installer' -NoNewline
}
function Invoke-Verifier([string] $ghPath, [string[]] $arguments, [int] $timeoutMilliseconds, [string] $configDirectory) {
    $script:events += 'verify'
    $script:verifierCalls += , $arguments
    $script:verifierGhPaths += $ghPath
    $script:ghExistedAtVerify += (Test-Path -LiteralPath $ghPath -PathType Leaf)
    $script:verifierConfigDirs += $configDirectory
    if ($script:verifierResult) { return $script:verifierResult }
    # A stand-in for the real check: it passes only when the commit given matches the one the certificate records.
    $digestIndex = [array]::IndexOf($arguments, '--source-digest')
    if ($digestIndex -lt 0 -or $arguments[$digestIndex + 1] -ne $script:certificateCommit) {
        return [pscustomobject]@{ TimedOut = $false; ExitCode = 1; Output = 'Error: expected SourceRepositoryDigest to match' }
    }
    return [pscustomobject]@{ TimedOut = $false; ExitCode = 0; Output = '' }
}
function Start-Setup([string] $installerPath) {
    $script:events += 'setup'
    $script:setupCalls += $installerPath
    $script:setupExisted = Test-Path -LiteralPath $installerPath
}
function Write-Step([string] $message) { $script:messages += $message }

function Reset-Scenario {
    $script:release = New-Release
    $script:tagObject = [pscustomobject]@{ type = 'commit'; sha = $commitA; url = "$apiRoot/git/commits/$commitA" }
    $script:annotatedTarget = $null
    $script:certificateCommit = $commitA
    $script:ghZip = $goodZip
    $script:restFailure = $null
    $script:verifierResult = $null
    $script:restCalls = @(); $script:restRedirects = @(); $script:downloads = @(); $script:events = @(); $script:messages = @()
    $script:verifierCalls = @(); $script:verifierConfigDirs = @(); $script:setupCalls = @(); $script:setupExisted = $false
    $script:verifierGhPaths = @(); $script:ghExistedAtVerify = @()
    Set-Variable -Name ghSha256 -Scope Script -Value $goodZipHash
}
function Get-TempWorkDirs { @(Get-ChildItem -LiteralPath ([System.IO.Path]::GetTempPath()) -Directory -Filter 'SessionInsights-install-*' -ErrorAction SilentlyContinue | Where-Object { $_.Name -notlike 'SessionInsights-install-test-*' }) }

try {
    $before = (Get-TempWorkDirs).Count

    # 1. The pinned values equal scripts/tools/gh-pin.json, so a bump cannot leave the script stale.
    $pin = Get-Content -LiteralPath (Join-Path $root 'scripts/tools/gh-pin.json') -Raw | ConvertFrom-Json
    Assert ($scriptGhVersion -eq $pin.version) 'The install script pins a different gh version than scripts/tools/gh-pin.json.'
    Assert ($scriptGhAsset -eq $pin.asset) 'The install script pins a different gh asset than scripts/tools/gh-pin.json.'
    Assert ($scriptGhSha256 -eq $pin.sha256) 'The install script pins a different gh SHA-256 than scripts/tools/gh-pin.json.'

    # 2. The verification passes the identity flags, the bundle and the requested release's commit.
    Reset-Scenario
    Test-InstallerProvenance 'gh.exe' 'Setup.exe' 'Setup.exe.sigstore.json' $commitA 'cfg'
    $joined = $script:verifierCalls[0] -join ' '
    Assert ($joined -like "*attestation verify Setup.exe*") 'The installer is not the verified subject.'
    Assert ($joined -like "*--repo $repository*") 'The verification does not pin the repository.'
    Assert ($joined -like "*--signer-workflow $signerWorkflow*") 'The verification does not pin the signer workflow.'
    Assert ($signerWorkflow -eq 'qvotaxon/ai-session-stats/.github/workflows/package-release.yml') 'The signer workflow is not the packaging workflow.'
    Assert ($joined -like '*--deny-self-hosted-runners*') 'The verification does not deny self-hosted runners.'
    Assert ($joined -like '*--bundle Setup.exe.sigstore.json*') 'The verification does not use the published bundle.'
    Assert ($joined -like "*--source-digest $commitA*") 'The verification does not tie the installer to the release commit.'
    Assert ($joined -like '*--source-ref refs/heads/main*') 'The verification does not pin the source ref.'

    # 3. A successful run downloads, verifies, says what it did, launches Setup once after the check and cleans up.
    Reset-Scenario
    Install-SessionInsights ''
    Assert ($script:events.Count -eq 2 -and $script:events[0] -eq 'verify' -and $script:events[1] -eq 'setup') 'Setup must start once, and only after the verification.'
    Assert ($script:setupExisted) 'Setup was started on a file that did not exist.'
    Assert ($script:verifierCalls[0] -contains $commitA) 'The release commit was not passed to the verification.'
    Assert ($script:restCalls[0] -like '*/releases/latest') 'Without -Version the latest stable release should be used.'
    Assert (@($script:downloads | Where-Object { $_ -like "*cli/cli/releases/download/v$scriptGhVersion/*" }).Count -eq 1) 'The pinned gh should be downloaded once.'
    Assert (@($script:downloads | Where-Object { $_ -like '*SessionInsights-Setup.exe' }).Count -eq 1) 'The installer should be downloaded once.'
    Assert (@($script:downloads | Where-Object { $_ -like '*SessionInsights-Setup.exe.sigstore.json' }).Count -eq 1) 'The bundle should be downloaded once.'
    $text = $script:messages -join "`n"
    Assert ($text -like '*Verified:*' -and $text -like '*Not verified:*') 'The script must say what it verified and what it did not.'
    Assert ($text -like '*does not mark the file as downloaded from the internet*') 'The script must say that it applies no Mark of the Web.'
    Assert ((Get-TempWorkDirs).Count -eq $before) 'The temporary folder was not removed.'
    # The gh that verifies is the pinned one, extracted into the work folder: not a gh found anywhere else.
    $verifiedInstaller = $script:verifierCalls[0][2]
    # Setup starts on exactly the file that was verified, once.
    Assert ($script:setupCalls.Count -eq 1 -and $script:setupCalls[0] -eq $verifiedInstaller) 'Setup must be started on exactly the file that was verified.'
    # The release and tag lookups refuse redirects, and the gh runner starts without a console window.
    Assert ($script:restRedirects.Count -eq $script:restCalls.Count -and @($script:restRedirects | Where-Object { $_ -ne 0 }).Count -eq 0) 'Every GitHub API lookup must refuse redirects (-MaximumRedirection 0).'
    Assert ((Get-Content -LiteralPath $installScript -Raw) -match '\$psi\.CreateNoWindow = \$true') 'The gh runner must start without a console window.'
    $expectedGh = Join-Path (Join-Path (Split-Path -Parent $verifiedInstaller) 'gh') 'gh.exe'
    Assert ($script:verifierGhPaths[0] -eq $expectedGh) 'The verification must run the extracted, pinned gh.exe from the work folder.'
    Assert ($script:ghExistedAtVerify[0]) 'The pinned gh.exe did not exist when the verification ran.'
    Assert ($script:verifierGhPaths[0] -ne 'gh' -and [System.IO.Path]::IsPathRooted($script:verifierGhPaths[0])) 'gh must be run by an absolute path, never looked up on PATH.'

    # 3b. The commit verified against is the one the requested tag resolves to, whatever it is.
    Reset-Scenario
    $script:tagObject = [pscustomobject]@{ type = 'commit'; sha = $commitB; url = "$apiRoot/git/commits/$commitB" }
    $script:certificateCommit = $commitB
    Install-SessionInsights '9.9.9'
    Assert ($script:verifierCalls[0] -contains $commitB -and $script:verifierCalls[0] -notcontains $commitA) 'The verification must use the commit the requested tag resolves to.'
    Assert (@($script:events | Where-Object { $_ -eq 'setup' }).Count -eq 1) 'Setup should start after a verification against the resolved commit.'

    # 4. A gh download that does not match the pinned hash aborts before anything else.
    Reset-Scenario
    Set-Variable -Name ghSha256 -Scope Script -Value ('0' * 64)
    Assert-Throws { Install-SessionInsights '' } 'pinned SHA-256'
    Assert ($script:events.Count -eq 0) 'Nothing may run after a hash mismatch.'
    Assert (@($script:downloads | Where-Object { $_ -like '*SessionInsights-Setup.exe*' }).Count -eq 0) 'The installer must not be downloaded after a hash mismatch.'
    Assert ((Get-TempWorkDirs).Count -eq $before) 'The temporary folder was not removed after a hash mismatch.'

    # 4a. The SHA-256 is checked before the archive is opened: a mismatching archive leaves no gh.exe behind.
    Reset-Scenario
    Set-Variable -Name ghSha256 -Scope Script -Value ('0' * 64)
    $hashDir = Join-Path $testRoot 'hash-check'
    New-Item -ItemType Directory -Path $hashDir -Force | Out-Null
    Assert-Throws { Get-VerifierGh $hashDir } 'pinned SHA-256'
    Assert (-not (Test-Path -LiteralPath (Join-Path $hashDir 'gh'))) 'A gh archive that fails its pinned SHA-256 must not be extracted.'

    # 4b. A gh archive without gh.exe aborts.
    Reset-Scenario
    $script:ghZip = $noGhZip
    Set-Variable -Name ghSha256 -Scope Script -Value ((Get-FileHash -LiteralPath $noGhZip -Algorithm SHA256).Hash)
    Assert-Throws { Install-SessionInsights '' } 'does not contain gh.exe'
    Assert ($script:events.Count -eq 0) 'Nothing may run when gh.exe is missing from its archive.'

    # 5. A failed verification aborts: Setup does not start and the temporary files are removed.
    Reset-Scenario
    $script:verifierResult = [pscustomobject]@{ TimedOut = $false; ExitCode = 1; Output = 'Error: verifying with issuer "sigstore.dev"' }
    Assert-Throws { Install-SessionInsights '' } 'failed build provenance verification'
    Assert (@($script:events | Where-Object { $_ -eq 'setup' }).Count -eq 0) 'Setup must not start after a failed verification.'
    Assert ((Get-TempWorkDirs).Count -eq $before) 'The temporary folder was not removed after a failed verification.'

    # 6. A verifier that does not respond aborts.
    Reset-Scenario
    $script:verifierResult = [pscustomobject]@{ TimedOut = $true; ExitCode = $null; Output = '' }
    Assert-Throws { Install-SessionInsights '' } 'did not respond'
    Assert (@($script:events | Where-Object { $_ -eq 'setup' }).Count -eq 0) 'Setup must not start after a verifier time-out.'

    # 7. Unreachable Sigstore trusted root: a clear message, and Setup does not start. Look-alike output is a plain failure.
    Reset-Scenario
    $script:verifierResult = [pscustomobject]@{ TimedOut = $false; ExitCode = 1; Output = 'error creating Sigstore verifier: no valid Sigstore verifiers could be initialized' }
    Assert-Throws { Install-SessionInsights '' } 'Sigstore trusted root could not be loaded'
    Assert (@($script:events | Where-Object { $_ -eq 'setup' }).Count -eq 0) 'Setup must not start when the trusted root cannot be loaded.'
    $script:verifierResult = [pscustomobject]@{ TimedOut = $false; ExitCode = 1; Output = 'Error: x no valid Sigstore verifiers could be initialized' }
    Assert-Throws { Install-SessionInsights '' } 'failed build provenance verification'

    # 8. A release without the attestation bundle aborts before downloading anything but metadata.
    Reset-Scenario
    $script:release = New-Release $false
    Assert-Throws { Install-SessionInsights '' } 'no attestation bundle'
    Assert ($script:downloads.Count -eq 0) 'Nothing may be downloaded for a release without a bundle.'
    Assert ($script:events.Count -eq 0) 'Nothing may run for a release without a bundle.'

    # 9. The installer must be tied to the REQUESTED release: a commit that differs from the one the certificate
    #    records aborts, and Setup does not start.
    Reset-Scenario
    $script:certificateCommit = $commitB
    Assert-Throws { Install-SessionInsights '' } 'failed build provenance verification'
    Assert ($script:verifierCalls[0] -contains $commitA) 'The commit of the requested release must be the one verified against.'
    Assert (@($script:events | Where-Object { $_ -eq 'setup' }).Count -eq 0) 'Setup must not start when the installer does not belong to the requested release.'

    # 10. Resolving the release tag's commit: lightweight, annotated, and refusals.
    Reset-Scenario
    Assert ((Resolve-TagCommit $tag) -eq $commitA) 'A lightweight tag should resolve to its commit.'
    $script:tagObject = [pscustomobject]@{ type = 'tag'; sha = ('c' * 40); url = "$apiRoot/git/tags/$('c' * 40)" }
    $script:annotatedTarget = [pscustomobject]@{ type = 'commit'; sha = $commitB; url = '' }
    Assert ((Resolve-TagCommit $tag) -eq $commitB) 'An annotated tag should be followed to its commit.'
    $script:tagObject = [pscustomobject]@{ type = 'tag'; sha = ('c' * 40); url = 'https://example.org/git/tags/x' }
    Assert-Throws { Resolve-TagCommit $tag } 'unexpected annotated tag address'
    $script:tagObject = [pscustomobject]@{ type = 'tree'; sha = $commitA; url = '' }
    Assert-Throws { Resolve-TagCommit $tag } 'Could not resolve the commit'
    $script:tagObject = [pscustomobject]@{ type = 'commit'; sha = 'not-a-sha'; url = '' }
    Assert-Throws { Resolve-TagCommit $tag } 'Could not resolve the commit'

    # 11. Release selection: -Version, drafts and prereleases, a tag that differs, assets from elsewhere.
    Reset-Scenario
    Install-SessionInsights '9.9.9'
    Assert ($script:restCalls[0] -like '*/releases/tags/v9.9.9') '-Version 9.9.9 should select tag v9.9.9.'
    Reset-Scenario
    Install-SessionInsights 'v9.9.9'
    Assert ($script:restCalls[0] -like '*/releases/tags/v9.9.9') '-Version v9.9.9 should select tag v9.9.9.'
    foreach ($bad in @('1.2', 'latest', '1.2.3-preview', '1.2.3-preview.4', '../x')) {
        Reset-Scenario
        Assert-Throws { Install-SessionInsights $bad } 'not a stable version'
        Assert ($script:downloads.Count -eq 0 -and $script:events.Count -eq 0) "Nothing may run for the version '$bad'."
    }
    Reset-Scenario; $script:release = New-Release $true $true $false
    Assert-Throws { Install-SessionInsights '' } 'not a published stable release'
    Reset-Scenario; $script:release = New-Release $true $false $true
    Assert-Throws { Install-SessionInsights '' } 'not a published stable release'
    Reset-Scenario; $script:release.tag_name = 'v1.0.0'
    Assert-Throws { Install-SessionInsights '9.9.9' } 'not a published stable release'
    Reset-Scenario; $script:release = New-Release $true $false $false 'https://example.org/SessionInsights-Setup.exe'
    Assert-Throws { Install-SessionInsights '' } 'unexpected download address'
    Assert ($script:downloads.Count -eq 0) 'Nothing may be downloaded from an unexpected address.'

    # 12. GitHub unreachable or rate-limited: a clear message, nothing runs.
    Reset-Scenario
    $script:restFailure = 'rate limit exceeded'
    Assert-Throws { Install-SessionInsights '' } 'rate limit'
    Assert ($script:events.Count -eq 0 -and $script:downloads.Count -eq 0) 'Nothing may run when GitHub cannot be read.'
    Assert ((Get-TempWorkDirs).Count -eq $before) 'The temporary folder was not removed after a GitHub error.'

    # 12b. Running the installation does not change the caller's preferences (it can be run through `irm | iex`).
    Reset-Scenario
    $ErrorActionPreference = 'Continue'; $ProgressPreference = 'Continue'
    Install-SessionInsights ''
    $keptPreferences = ($ErrorActionPreference -eq 'Continue' -and $ProgressPreference -eq 'Continue')
    $ErrorActionPreference = 'Stop'; $ProgressPreference = 'Continue'
    Assert ($keptPreferences) 'Running the installation changed the caller''s error or progress preference.'

    # 13. The script never writes a Mark of the Web, and does not read the machine's gh configuration or PATH.
    $scriptText = Get-Content -LiteralPath $installScript -Raw
    Assert ($scriptText -notmatch 'Zone\.Identifier') 'The script must not write a Mark of the Web.'
    Assert ($scriptText -notmatch 'Get-Command') 'The script must not look up a gh on PATH.'
    Reset-Scenario
    Install-SessionInsights ''
    Assert ($script:verifierConfigDirs[0] -like '*gh-config') 'gh must run with its own configuration folder.'
}
finally {
    Remove-Item -LiteralPath $testRoot -Recurse -Force -ErrorAction SilentlyContinue
}

# --- The real process runner, with the PowerShell host standing in for gh ---
Remove-Item Function:\Invoke-Verifier
$ErrorActionPreference = 'Continue'; $ProgressPreference = 'Continue'
. $installScript
$loadedKeepsPreferences = ($ErrorActionPreference -eq 'Continue' -and $ProgressPreference -eq 'Continue')
$ErrorActionPreference = 'Stop'
Assert ($loadedKeepsPreferences) 'Loading the script changed the caller''s error or progress preference.'
$hostPath = (Get-Process -Id $PID).Path
$envNames = @('GH_CONFIG_DIR', 'GH_HOST', 'GH_TOKEN', 'GITHUB_TOKEN', 'GH_ENTERPRISE_TOKEN', 'GITHUB_ENTERPRISE_TOKEN', 'GH_REPO', 'GH_DEBUG', 'XDG_CACHE_HOME', 'XDG_STATE_HOME', 'HTTPS_PROXY')
$originalEnv = @{}
foreach ($name in $envNames) { $originalEnv[$name] = [Environment]::GetEnvironmentVariable($name) }
$configDir = Join-Path ([System.IO.Path]::GetTempPath()) ('SessionInsights-install-cfg-' + [guid]::NewGuid().ToString('N'))
try {
    $ok = Invoke-Verifier $hostPath @('-NoProfile', '-Command', 'Write-Output out; [Console]::Error.WriteLine("err"); exit 3') 30000 $configDir
    Assert ((-not $ok.TimedOut) -and $ok.ExitCode -eq 3) 'The real runner must report the exit code.'
    Assert ($ok.Output -like '*out*' -and $ok.Output -like '*err*') 'The real runner must capture stdout and stderr.'

    $env:GH_CONFIG_DIR = 'not-the-config-dir'
    $cfg = Invoke-Verifier $hostPath @('-NoProfile', '-Command', 'Write-Output $env:GH_CONFIG_DIR') 30000 $configDir
    Remove-Item Env:\GH_CONFIG_DIR -ErrorAction SilentlyContinue
    Assert ($cfg.Output.Trim() -eq $configDir) 'The real runner must give gh its own configuration folder.'

    $echoScript = Join-Path $configDir 'echo.ps1'
    New-Item -ItemType Directory -Path $configDir -Force | Out-Null
    Set-Content -LiteralPath $echoScript -Value 'param($value) Write-Output ("[" + $value + "]")'
    $quoted = Invoke-Verifier $hostPath @('-NoProfile', '-File', $echoScript, 'a b\') 30000 $configDir
    Assert ($quoted.ExitCode -eq 0 -and $quoted.Output -like '*[a b\]*') 'The real runner must quote arguments with spaces and a trailing backslash.'

    $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
    $slow = Invoke-Verifier $hostPath @('-NoProfile', '-Command', 'Start-Sleep -Seconds 20') 800 $configDir
    $stopwatch.Stop()
    Assert ($slow.TimedOut -and $null -eq $slow.ExitCode) 'A verifier that does not finish must be reported as timed out.'
    Assert ($stopwatch.Elapsed.TotalSeconds -lt 15) 'A stalled verifier was not stopped by the time limit.'

    Assert-Throws { Invoke-Verifier (Join-Path $configDir 'missing-gh.exe') @('version') 30000 $configDir } 'could not be started'

    # A timed-out verifier is killed, not just abandoned.
    $pidFile = Join-Path $configDir 'child.pid'
    $slowCommand = "Set-Content -LiteralPath '$pidFile' -Value `$PID; Start-Sleep -Seconds 20"
    $killed = Invoke-Verifier $hostPath @('-NoProfile', '-Command', $slowCommand) 1500 $configDir
    Assert ($killed.TimedOut) 'The slow stand-in should have timed out.'
    $childPid = [int] (Get-Content -LiteralPath $pidFile -Raw).Trim()
    $waited = 0
    while ((Get-Process -Id $childPid -ErrorAction SilentlyContinue) -and $waited -lt 50) { Start-Sleep -Milliseconds 100; $waited++ }
    $stillRunning = [bool] (Get-Process -Id $childPid -ErrorAction SilentlyContinue)
    if ($stillRunning) { Stop-Process -Id $childPid -Force -ErrorAction SilentlyContinue }
    Assert (-not $stillRunning) 'A verifier that timed out must be killed.'

    # The child's environment: nothing that selects another host, repository or token, its own configuration, cache and
    # state folders, and the proxy settings kept.
    $poison = @{ GH_HOST = 'example.ghe.com'; GH_TOKEN = 'tok'; GITHUB_TOKEN = 'tok'; GH_ENTERPRISE_TOKEN = 'tok'; GITHUB_ENTERPRISE_TOKEN = 'tok'; GH_REPO = 'other/repo'; GH_DEBUG = 'api'; XDG_CACHE_HOME = 'elsewhere-cache'; XDG_STATE_HOME = 'elsewhere-state'; HTTPS_PROXY = 'http://proxy.example:3128' }
    foreach ($name in $poison.Keys) { Set-Item -Path "Env:\$name" -Value $poison[$name] }
    try {
        $envCommand = '$n = @(''GH_HOST'',''GH_TOKEN'',''GITHUB_TOKEN'',''GH_ENTERPRISE_TOKEN'',''GITHUB_ENTERPRISE_TOKEN'',''GH_REPO'',''GH_DEBUG'',''GH_CONFIG_DIR'',''XDG_CACHE_HOME'',''XDG_STATE_HOME'',''HTTPS_PROXY''); foreach ($x in $n) { Write-Output ($x + ''='' + [Environment]::GetEnvironmentVariable($x)) }'
        $envResult = Invoke-Verifier $hostPath @('-NoProfile', '-Command', $envCommand) 30000 $configDir
    } finally {
        foreach ($name in $poison.Keys) { Remove-Item -Path "Env:\$name" -ErrorAction SilentlyContinue }
    }
    $seen = @{}
    foreach ($line in ($envResult.Output -split "`n")) { $parts = $line.Trim() -split '=', 2; if ($parts.Count -eq 2) { $seen[$parts[0]] = $parts[1] } }
    foreach ($name in @('GH_HOST', 'GH_TOKEN', 'GITHUB_TOKEN', 'GH_ENTERPRISE_TOKEN', 'GITHUB_ENTERPRISE_TOKEN', 'GH_REPO', 'GH_DEBUG')) {
        Assert ([string]::IsNullOrEmpty($seen[$name])) "$name must not reach the verifier."
    }
    Assert ($seen['GH_CONFIG_DIR'] -eq $configDir) 'gh must get its own configuration folder.'
    Assert ($seen['XDG_CACHE_HOME'] -like "$configDir*" -and $seen['XDG_CACHE_HOME'] -ne $poison.XDG_CACHE_HOME) 'gh must cache inside the work folder.'
    Assert ($seen['XDG_STATE_HOME'] -like "$configDir*" -and $seen['XDG_STATE_HOME'] -ne $poison.XDG_STATE_HOME) 'gh must keep its state inside the work folder.'
    Assert ($seen['HTTPS_PROXY'] -eq $poison.HTTPS_PROXY) 'The proxy settings must be passed on to the verifier.'

    # Start-Setup waits for Setup itself, not for a process Setup started (Windows: a stand-in installer that starts a
    # longer-lived child and exits with code 3, which is reported as a warning).
    if ($env:OS -eq 'Windows_NT') {
        $fakeSetup = Join-Path $configDir 'fake-setup.cmd'
        Set-Content -LiteralPath $fakeSetup -Value "@echo off`r`nstart `"`" /b ping -n 16 $MockPingAddress > nul`r`nexit /b 3" -Encoding ASCII
        # Start-Process would open a visible console window for this .cmd stand-in on every run. Replace it, for this case
        # only, with a hidden launch that gives the same semantics: a process object that is waited for, with its exit code.
        function Start-Process {
            param($FilePath, [switch] $PassThru)
            $psi = [System.Diagnostics.ProcessStartInfo]::new($env:ComSpec)
            $psi.Arguments = '/c "' + $FilePath + '"'
            $psi.UseShellExecute = $false
            $psi.CreateNoWindow = $true
            return [System.Diagnostics.Process]::Start($psi)
        }
        $clock = [System.Diagnostics.Stopwatch]::StartNew()
        # The stand-in starts a longer-lived ping on purpose and exits: stop it, also when Start-Setup fails.
        try { $warnings = Start-Setup $fakeSetup 3>&1 }
        finally {
            Remove-Item -LiteralPath Function:\Start-Process
            $stoppedPings = Stop-MockPing
        }
        $clock.Stop()
        Assert ($stoppedPings -ge 1) 'The stand-in Setup started no ping, so the check proves nothing.'
        Assert-NoMockPing 'The stand-in Setup'
        Assert ($clock.Elapsed.TotalSeconds -lt 10) 'Start-Setup waited for a process that Setup started instead of Setup itself.'
        Assert (($warnings | Out-String) -like '*exited with code 3*') 'A non-zero Setup exit code should be reported.'
    }

    # Removing the work folder: a free folder is removed; a folder with a file held open stays, with a warning that names
    # it, and does not throw (file locks are a Windows behaviour).
    $freeDir = Join-Path $configDir 'free'
    New-Item -ItemType Directory -Path $freeDir -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $freeDir 'a.txt') -Value 'x'
    Remove-WorkDirectory $freeDir 2 50
    Assert (-not (Test-Path -LiteralPath $freeDir)) 'A free work folder was not removed.'
    if ($env:OS -eq 'Windows_NT') {
        $lockedDir = Join-Path $configDir 'locked'
        New-Item -ItemType Directory -Path $lockedDir -Force | Out-Null
        $held = [System.IO.File]::Open((Join-Path $lockedDir 'held.bin'), 'Create', 'ReadWrite', 'None')
        try {
            $lockWarnings = Remove-WorkDirectory $lockedDir 2 50 3>&1
        } finally {
            $held.Dispose()
        }
        Assert (Test-Path -LiteralPath $lockedDir) 'A folder with a file in use cannot have been removed.'
        Assert (($lockWarnings | Out-String) -like "*$lockedDir*") 'A work folder that could not be removed must be reported by name.'
        Remove-WorkDirectory $lockedDir 2 50
        Assert (-not (Test-Path -LiteralPath $lockedDir)) 'The work folder was not removed once it was free.'
    }
} finally {
    foreach ($name in $envNames) {
        [Environment]::SetEnvironmentVariable($name, $originalEnv[$name])
    }
    Remove-Item -LiteralPath $configDir -Recurse -Force -ErrorAction SilentlyContinue
}

# Get-FileSha256 gives the uppercase hex SHA-256, also in a Windows PowerShell whose PSModulePath lists PowerShell 7's
# module folders first, as it does when started from Git Bash or PowerShell 7 (#452). The child process gets such a
# path; the known digest of "hello" is the expected value.
$hashDir = Join-Path ([System.IO.Path]::GetTempPath()) ('SessionInsights-hash-test-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $hashDir | Out-Null
$savedModulePath = $env:PSModulePath
try {
    $hashFile = Join-Path $hashDir 'hello.txt'
    [System.IO.File]::WriteAllText($hashFile, 'hello')
    $expectedHello = '2CF24DBA5FB0A30E26E83B2AC5B9E29E1B161E5C1FA7425E73043362938B9824'
    Assert ((Get-FileSha256 $hashFile) -ceq $expectedHello) 'Get-FileSha256 did not return the uppercase SHA-256.'
    if ($env:OS -eq 'Windows_NT') {
        $env:PSModulePath = (@(
            (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'PowerShell\Modules'),
            (Join-Path $env:ProgramFiles 'PowerShell\Modules'),
            (Join-Path $env:ProgramFiles 'PowerShell\7\Modules')
        ) + ($savedModulePath -split ';')) -join ';'
        $env:HASH_TEST_SCRIPT = $installScript
        $env:HASH_TEST_FILE = $hashFile
        # The child prints whether it can find Get-FileHash, then the hash. With ErrorActionPreference Stop a failure
        # inside the function ends the child with a non-zero exit code.
        $childOutput = @(& powershell.exe -NoProfile -ExecutionPolicy Bypass -Command '$ErrorActionPreference = ''Stop''; [bool] (Get-Command Get-FileHash -ErrorAction SilentlyContinue); . $env:HASH_TEST_SCRIPT; Get-FileSha256 $env:HASH_TEST_FILE')
        Assert ($LASTEXITCODE -eq 0) 'Get-FileSha256 failed under an inherited PowerShell 7 module path.'
        Assert ($childOutput.Count -eq 2) 'The hash check under an inherited PowerShell 7 module path printed no hash.'
        if ([string] $childOutput[0] -eq 'True') {
            # Without PowerShell 7 installed, or when the parent is PowerShell 7 itself, the child still finds
            # Get-FileHash, so this run cannot show the case; CI runs this file under Windows PowerShell, where it can.
            Write-Host 'Note: Get-FileHash was still available in the child, so the inherited module path case was not reproduced here.'
        }
        Assert (([string] $childOutput[1]).Trim() -ceq $expectedHello) 'Get-FileSha256 under an inherited PowerShell 7 module path returned the wrong value.'
    }
} finally {
    $env:PSModulePath = $savedModulePath
    Remove-Item Env:\HASH_TEST_SCRIPT, Env:\HASH_TEST_FILE -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $hashDir -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host 'Install script tests passed.'
