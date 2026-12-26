<#
.SYNOPSIS
  Installs Session Insights after verifying the build provenance of the installer.
.DESCRIPTION
  Downloads a pinned GitHub CLI to a temporary folder, downloads SessionInsights-Setup.exe and its attestation
  bundle from a stable GitHub release, verifies the installer against the repository's packaging workflow and the
  commit of the release tag, and only then runs Setup. Any failure stops before Setup starts and removes the
  temporary files. Without -Version the latest stable release is used.
.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1
.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 -Version 1.6.0
#>
[CmdletBinding()]
param(
    [string] $Version
)

$repository = 'qvotaxon/ai-session-stats'
$signerWorkflow = "$repository/.github/workflows/package-release.yml"
$sourceRef = 'refs/heads/main'
$installerName = 'SessionInsights-Setup.exe'
$bundleName = 'SessionInsights-Setup.exe.sigstore.json'
$apiRoot = "https://api.github.com/repos/$repository"
$userAgent = 'SessionInsightsInstall'
$verifyTimeoutMilliseconds = 120000

# The pinned GitHub CLI: the same version and SHA-256 as scripts/tools/gh-pin.json, which a test keeps equal.
$ghVersion = '2.106.0'
$ghAsset = 'gh_2.106.0_windows_amd64.zip'
$ghSha256 = 'd406f442ca0baa3d3e9c695e9cded1aa48e67dad3294b8947e5ab84f980b4844'

function Write-Step([string] $message) {
    Write-Host $message
}

function Get-GitHubJson([string] $uri) {
    try {
        # Release and tag lookups are answered by api.github.com directly. A redirect (to another host, or from https to
        # http on Windows PowerShell 5.1, which follows it) is refused instead of followed.
        return Invoke-RestMethod -Uri $uri -Headers @{ 'User-Agent' = $userAgent; 'Accept' = 'application/vnd.github+json' } -TimeoutSec 30 -MaximumRedirection 0
    } catch {
        throw "Could not read $uri from GitHub. GitHub may be unreachable or its unauthenticated rate limit reached; try again later. $($_.Exception.Message)"
    }
}

function Save-Download([string] $uri, [string] $path) {
    Invoke-WebRequest -Uri $uri -OutFile $path -Headers @{ 'User-Agent' = $userAgent } -UseBasicParsing -TimeoutSec 300
}

# The stable release to install: the latest one, or the one named by -Version. Drafts and prereleases are refused.
function Get-StableRelease([string] $requestedVersion) {
    if ($requestedVersion) {
        if ($requestedVersion -notmatch '^v?(\d+\.\d+\.\d+)$') {
            throw "The version '$requestedVersion' is not a stable version such as 1.6.0."
        }
        $tag = 'v' + $Matches[1]
        $release = Get-GitHubJson "$apiRoot/releases/tags/$tag"
    } else {
        $release = Get-GitHubJson "$apiRoot/releases/latest"
        $tag = [string] $release.tag_name
        if ($tag -notmatch '^v\d+\.\d+\.\d+$') {
            throw "The latest release has an unexpected tag '$tag'."
        }
    }
    if ([string] $release.tag_name -ne $tag -or $release.draft -or $release.prerelease) {
        throw "Release $tag is not a published stable release."
    }
    return [pscustomobject]@{ Tag = $tag; Release = $release }
}

# An asset of the release, accepted only when it is uploaded and served from this repository's release downloads.
function Get-ReleaseAsset($release, [string] $tag, [string] $name) {
    $asset = @($release.assets | Where-Object { $_.name -eq $name -and $_.state -eq 'uploaded' }) | Select-Object -First 1
    if (-not $asset) { return $null }
    $expectedPrefix = "https://github.com/$repository/releases/download/$tag/"
    if (-not ([string] $asset.browser_download_url).StartsWith($expectedPrefix, [StringComparison]::Ordinal)) {
        throw "The release has an unexpected download address for $name."
    }
    return $asset
}

# The commit a release tag points to. A lightweight tag points at the commit; an annotated tag is followed to it.
function Resolve-TagCommit([string] $tag) {
    $reference = Get-GitHubJson "$apiRoot/git/ref/tags/$tag"
    $target = $reference.object
    for ($depth = 0; $target -and $target.type -eq 'tag' -and $depth -lt 5; $depth++) {
        if (-not ([string] $target.url).StartsWith("$apiRoot/git/tags/", [StringComparison]::Ordinal)) {
            throw "The tag $tag has an unexpected annotated tag address."
        }
        $target = (Get-GitHubJson $target.url).object
    }
    if (-not $target -or $target.type -ne 'commit' -or [string] $target.sha -notmatch '^[0-9a-f]{40}$') {
        throw "Could not resolve the commit of tag $tag."
    }
    return [string] $target.sha
}

# The SHA-256 of a file as uppercase hex. It uses .NET instead of Get-FileHash, because a Windows PowerShell started
# from Git Bash or PowerShell 7 inherits PowerShell 7's module folders and then has no Get-FileHash (#452).
function Get-FileSha256([string] $path) {
    $stream = [System.IO.File]::OpenRead($path)
    try {
        $sha256 = [System.Security.Cryptography.SHA256]::Create()
        try {
            return [System.BitConverter]::ToString($sha256.ComputeHash($stream)).Replace('-', '')
        } finally {
            $sha256.Dispose()
        }
    } finally {
        $stream.Dispose()
    }
}

# Downloads the pinned GitHub CLI, checks its SHA-256 and extracts gh.exe only. Returns the path of gh.exe.
function Get-VerifierGh([string] $workDir) {
    $zipPath = Join-Path $workDir $ghAsset
    Save-Download "https://github.com/cli/cli/releases/download/v$ghVersion/$ghAsset" $zipPath
    $actual = Get-FileSha256 $zipPath
    if (-not [string]::Equals($actual, $ghSha256, [StringComparison]::OrdinalIgnoreCase)) {
        throw "The downloaded GitHub CLI does not match its pinned SHA-256, so it was not used."
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $ghDirectory = Join-Path $workDir 'gh'
    New-Item -ItemType Directory -Path $ghDirectory -Force | Out-Null
    $ghPath = Join-Path $ghDirectory 'gh.exe'
    $archive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $entry = $archive.Entries | Where-Object { $_.FullName -eq 'bin/gh.exe' } | Select-Object -First 1
        if (-not $entry) { throw 'The downloaded GitHub CLI archive does not contain gh.exe.' }
        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $ghPath, $true)
    } finally {
        $archive.Dispose()
    }
    return $ghPath
}

# Runs gh through System.Diagnostics.Process so its output is read as data and the wait is bounded. The child gets its own
# configuration, cache and state folders inside the work folder, and the variables that select another GitHub host,
# repository or token are removed from its environment, so the gh configuration and cache of this machine are neither
# read nor written. Proxy settings and the other Windows environment are left alone on purpose (a corporate proxy
# must keep working); a gh on PATH is never used.
function Invoke-Verifier([string] $ghPath, [string[]] $arguments, [int] $timeoutMilliseconds, [string] $configDirectory) {
    $quote = {
        param($value)
        $escaped = ($value -replace '(\\*)"', '$1$1\"') -replace '(\\+)$', '$1$1'
        '"' + $escaped + '"'
    }
    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = $ghPath
    $psi.Arguments = (($arguments | ForEach-Object { & $quote $_ }) -join ' ')
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($name in @('GH_HOST', 'GH_TOKEN', 'GITHUB_TOKEN', 'GH_ENTERPRISE_TOKEN', 'GITHUB_ENTERPRISE_TOKEN', 'GH_REPO', 'GH_DEBUG')) {
        [void] $psi.EnvironmentVariables.Remove($name)
    }
    $psi.EnvironmentVariables['GH_CONFIG_DIR'] = $configDirectory
    $psi.EnvironmentVariables['XDG_CACHE_HOME'] = Join-Path $configDirectory 'cache'
    $psi.EnvironmentVariables['XDG_STATE_HOME'] = Join-Path $configDirectory 'state'
    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $psi
    try {
        [void] $process.Start()
    } catch {
        throw "The GitHub CLI could not be started, so the installer was not verified. $($_.Exception.Message)"
    }
    try {
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($timeoutMilliseconds)) {
            try { $process.Kill() } catch { }
            return [pscustomobject]@{ TimedOut = $true; ExitCode = $null; Output = '' }
        }
        $process.WaitForExit()
        if (-not [System.Threading.Tasks.Task]::WaitAll(@($stdoutTask, $stderrTask), 5000)) {
            return [pscustomobject]@{ TimedOut = $true; ExitCode = $null; Output = '' }
        }
        $output = (($stdoutTask.GetAwaiter().GetResult(), $stderrTask.GetAwaiter().GetResult()) -join "`n").Trim()
        return [pscustomobject]@{ TimedOut = $false; ExitCode = $process.ExitCode; Output = $output }
    } finally {
        $process.Dispose()
    }
}

# Verifies the installer against its bundle: attested by this repository's packaging workflow on a GitHub-hosted runner,
# for the commit of the requested release. Throws on anything but a successful verification.
function Test-InstallerProvenance([string] $ghPath, [string] $installerPath, [string] $bundlePath, [string] $commit, [string] $configDirectory) {
    $arguments = @(
        'attestation', 'verify', $installerPath,
        '--repo', $repository,
        '--signer-workflow', $signerWorkflow,
        '--deny-self-hosted-runners',
        '--bundle', $bundlePath,
        '--source-digest', $commit,
        '--source-ref', $sourceRef
    )
    $result = Invoke-Verifier $ghPath $arguments $verifyTimeoutMilliseconds $configDirectory
    if ($result.TimedOut) {
        throw 'The GitHub CLI did not respond in time, so the installer was not verified and Setup was not started.'
    }
    if ($result.ExitCode -ne 0) {
        if ($result.Output -ceq 'error creating Sigstore verifier: no valid Sigstore verifiers could be initialized') {
            throw 'The installer could not be verified because the Sigstore trusted root could not be loaded (it needs tuf-repo-cdn.sigstore.dev and tuf-repo.github.com). Setup was not started. Check the network connection and try again.'
        }
        throw "The installer failed build provenance verification, so Setup was not started. $($result.Output)"
    }
}

# Waits for Setup itself. Start-Process -Wait would also wait for every process Setup starts (its optional final step
# opens the dashboard in a browser), which would keep the temporary folder until that browser is closed.
function Start-Setup([string] $installerPath) {
    $process = Start-Process -FilePath $installerPath -PassThru
    $process.WaitForExit()
    if ($process.ExitCode -ne 0) {
        Write-Warning "Setup exited with code $($process.ExitCode)."
    }
}

# Removes the work folder, retrying briefly (a scanner or a just-exited process can hold a file), and says so when it
# could not, instead of leaving the folder behind silently.
function Remove-WorkDirectory([string] $path, [int] $attempts = 5, [int] $delayMilliseconds = 300) {
    for ($attempt = 1; $attempt -le $attempts; $attempt++) {
        Remove-Item -LiteralPath $path -Recurse -Force -ErrorAction SilentlyContinue
        if (-not (Test-Path -LiteralPath $path)) { return }
        if ($attempt -lt $attempts) { Start-Sleep -Milliseconds $delayMilliseconds }
    }
    Write-Warning "The temporary folder $path could not be removed completely. It holds the downloaded installer and GitHub CLI; delete it when it is no longer in use."
}

function Install-SessionInsights([string] $requestedVersion) {
    # Set here, in the function's own scope, so running the script through `irm | iex` does not change the caller's session.
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue'

    # Older Windows PowerShell hosts do not negotiate TLS 1.2 by default.
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

    $workDir = Join-Path ([System.IO.Path]::GetTempPath()) ('SessionInsights-install-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $workDir -Force | Out-Null
    try {
        $selected = Get-StableRelease $requestedVersion
        $tag = $selected.Tag
        Write-Step "Release $tag selected."

        $installerAsset = Get-ReleaseAsset $selected.Release $tag $installerName
        $bundleAsset = Get-ReleaseAsset $selected.Release $tag $bundleName
        if (-not $installerAsset) { throw "Release $tag has no $installerName." }
        if (-not $bundleAsset) {
            throw "Release $tag has no attestation bundle ($bundleName), so the installer cannot be verified and Setup was not started. Install a release that publishes it, or follow the manual steps in the README."
        }

        $commit = Resolve-TagCommit $tag
        Write-Step "Tag $tag points to commit $commit."

        Write-Step "Downloading the pinned GitHub CLI $ghVersion to a temporary folder."
        $ghPath = Get-VerifierGh $workDir

        $installerPath = Join-Path $workDir $installerName
        $bundlePath = Join-Path $workDir $bundleName
        Write-Step "Downloading $installerName and its attestation bundle."
        Save-Download $installerAsset.browser_download_url $installerPath
        Save-Download $bundleAsset.browser_download_url $bundlePath

        Write-Step 'Verifying the installer.'
        Test-InstallerProvenance $ghPath $installerPath $bundlePath $commit (Join-Path $workDir 'gh-config')

        Write-Step "Verified: $installerName matches the attestation made by the packaging workflow of $repository on a GitHub-hosted runner for commit $commit, the commit of release $tag."
        Write-Step 'Not verified: that the code is harmless, or that the repository, its workflows or its maintainers'' accounts are uncompromised. This script does not check a code signature; installers before version 1.13.0 have none, and later ones are signed outside GitHub. This script does not mark the file as downloaded from the internet, as a browser download would.'
        Write-Step 'Starting Setup.'
        Start-Setup $installerPath
    } finally {
        Remove-WorkDirectory $workDir
    }
}

# Dot-sourcing (the tests) defines the functions without running the installation.
if ($MyInvocation.InvocationName -ne '.') {
    Install-SessionInsights $Version
}
