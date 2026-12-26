<#
.SYNOPSIS
  Applies the latest stable GitHub release and restores the previous install if it fails.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $ExpectedTag,
    [string] $InstallPath = (Join-Path $env:LOCALAPPDATA 'SessionInsights\app'),
    [int] $Port = 5180,
    [ValidatePattern('^SessionInsightsUpdate-[a-f0-9]{32}$')]
    [string] $UpdateTaskName,
    # How long the verifier may run before the update is refused. Only the tests change it.
    [Parameter(DontShow)]
    [ValidateRange(1, 600)]
    [int] $VerifierTimeoutSeconds = 120
)

$ErrorActionPreference = 'Stop'
$repository = 'qvotaxon/ai-session-stats'
$apiRoot = "https://api.github.com/repos/$repository"
$releaseApi = "$apiRoot/releases/latest"
$dataRoot = Split-Path -Parent $InstallPath
$logPath = Join-Path $dataRoot 'update.log'
$packageRoot = Join-Path $dataRoot ('update-' + [guid]::NewGuid().ToString('N'))
$backupPath = Join-Path $dataRoot ('app-backup-' + (Get-Date -Format 'yyyyMMddHHmmss'))
$failedPath = Join-Path $dataRoot ('app-failed-' + [guid]::NewGuid().ToString('N'))
$oldTrayInstalled = $false
$oldTrayDefinition = $null
$trayStopped = $false
$serverStopped = $false
$appMoved = $false
$lockPath = Join-Path $dataRoot 'update.lock'
# The provenance verifier (a pinned gh and the Sigstore trusted root) is installed by Setup, outside the app
# folder this script swaps, so the archive being verified can never replace the verifier checking it.
$toolsRoot = Join-Path $dataRoot 'tools'
$lockStream = $null
$failureMessage = $null

function Write-UpdateLog([string] $message) {
    Add-Content -Path $logPath -Value "[$(Get-Date -Format o)] $message"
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

function Open-UpdateLock([string] $path) {
    try {
        return [System.IO.FileStream]::new($path, [System.IO.FileMode]::OpenOrCreate, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None, 4096, [System.IO.FileOptions]::DeleteOnClose)
    } catch {
        $exception = $_.Exception.GetBaseException()
        $errorCode = $exception.HResult -band 0xffff
        if ($exception -is [System.IO.IOException] -and $errorCode -in @(32, 33)) {
            throw 'Another update is already in progress. Close any previous update error dialog and try again.'
        }
        throw "Could not acquire the update lock '${path}': $($exception.Message)"
    }
}

function Merge-JsonConfiguration([object] $defaults, [object] $overrides) {
    foreach ($property in $overrides.PSObject.Properties) {
        $defaultProperty = $defaults.PSObject.Properties[$property.Name]
        if ($defaultProperty -and
            $defaultProperty.Value -is [System.Management.Automation.PSCustomObject] -and
            $property.Value -is [System.Management.Automation.PSCustomObject]) {
            Merge-JsonConfiguration $defaultProperty.Value $property.Value | Out-Null
        } else {
            $defaults | Add-Member -MemberType NoteProperty -Name $property.Name -Value $property.Value -Force
        }
    }
    return $defaults
}

function Merge-JsonConfigurationFile([string] $defaultPath, [string] $overridePath) {
    if (Test-Path -LiteralPath $defaultPath) {
        $defaults = Get-Content -LiteralPath $defaultPath -Raw | ConvertFrom-Json
        $overrides = Get-Content -LiteralPath $overridePath -Raw | ConvertFrom-Json
        $merged = Merge-JsonConfiguration $defaults $overrides
        $merged | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath $defaultPath -Encoding UTF8
    } else {
        Copy-Item -LiteralPath $overridePath -Destination $defaultPath
    }
}

function Stop-ProcessesAndWait([System.Diagnostics.Process[]] $processes) {
    foreach ($process in $processes) {
        try {
            if (-not $process.HasExited) {
                try {
                    $process.Kill()
                } catch {
                    if (-not $process.HasExited) { throw }
                }
            }
            if (-not $process.WaitForExit(15000)) {
                throw "Process $($process.Id) did not exit within 15 seconds."
            }
        } finally {
            $process.Dispose()
        }
    }
}

function Move-InstallDirectory([string] $source, [string] $destination) {
    $deadline = (Get-Date).AddSeconds(60)
    while ($true) {
        try {
            [System.IO.Directory]::Move($source, $destination)
            return
        } catch {
            $exception = $_.Exception.GetBaseException()
            $errorCode = $exception.HResult -band 0xffff
            # 5 (access denied) is what a directory move reports while a process, or Defender scanning a new executable, still holds a file in it.
            $isLock = ($exception -is [System.IO.IOException] -and $errorCode -in @(32, 33)) -or
                $exception -is [System.UnauthorizedAccessException]
            if (-not $isLock -or (Get-Date) -ge $deadline) {
                throw
            }
            Start-Sleep -Milliseconds 250
        }
    }
}

function Stop-TaskAndProcesses([string] $taskName, [string] $processName, [string] $path) {
    $processes = @(Get-Process -Name $processName -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -eq $path } |
        ForEach-Object { $null = $_.Handle; $_ })
    if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
        Stop-ScheduledTask -TaskName $taskName -ErrorAction Stop
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false
    }

    Stop-ProcessesAndWait $processes
}

function Stop-Tray {
    $trayPath = Join-Path $InstallPath 'tray.ps1'
    $processes = @(Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe'" |
        Where-Object { $_.CommandLine -like "*$trayPath*" } |
        ForEach-Object { Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue } |
        ForEach-Object { $null = $_.Handle; $_ })
    if (Get-ScheduledTask -TaskName 'SessionInsightsTray' -ErrorAction SilentlyContinue) {
        Stop-ScheduledTask -TaskName 'SessionInsightsTray' -ErrorAction Stop
        Unregister-ScheduledTask -TaskName 'SessionInsightsTray' -Confirm:$false
    }

    Stop-ProcessesAndWait $processes
}

# The Start Menu launcher, SessionInsights.exe, can wait for the server for minutes with its image inside the app folder
# that is about to be moved. The image path decides, never the process name alone.
function Get-StartMenuExeProcess([string] $Folder) {
    $exe = Join-Path $Folder 'SessionInsights.exe'
    return @(Get-Process -Name 'SessionInsights' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })
}

function Stop-StartMenuExe {
    Stop-ProcessesAndWait @(Get-StartMenuExeProcess $InstallPath | ForEach-Object { $null = $_.Handle; $_ })
}

function Write-ServerDiagnostics {
    try {
        $task = Get-ScheduledTask -TaskName 'SessionInsights' -ErrorAction Stop
        $info = Get-ScheduledTaskInfo -TaskName 'SessionInsights' -ErrorAction Stop
        $result = '0x{0:X8}' -f [uint32]$info.LastTaskResult
        Write-UpdateLog "Server task state: $($task.State); last result: $result; last run: $($info.LastRunTime.ToString('o'))."
        foreach ($action in $task.Actions) {
            Write-UpdateLog "Server task action: $($action.Execute) $($action.Arguments); working directory: $($action.WorkingDirectory)."
        }
    } catch {
        Write-UpdateLog "Could not read server task diagnostics: $($_.Exception.Message)"
    }

    try {
        $listeners = @(Get-NetTCPConnection -State Listen -ErrorAction Stop |
            Where-Object { $_.LocalPort -eq $Port })
        if (-not $listeners) {
            Write-UpdateLog "No TCP listener was found on port $Port."
        }
        foreach ($listener in $listeners) {
            $owner = Get-Process -Id $listener.OwningProcess -ErrorAction Stop
            Write-UpdateLog "Port $Port listener: $($listener.LocalAddress); process $($owner.Id); executable $($owner.Path)."
        }
    } catch {
        Write-UpdateLog "Could not read port diagnostics: $($_.Exception.Message)"
    }
}

function Restore-PreviousInstall {
    Stop-TaskAndProcesses 'SessionInsights' 'SessionInsights.Web' (Join-Path $InstallPath 'SessionInsights.Web.exe')
    Stop-Tray
    Stop-StartMenuExe
    if ($appMoved -and (Test-Path $InstallPath)) {
        Move-InstallDirectory $InstallPath $failedPath
        Write-UpdateLog "Failed application retained at $failedPath."
    }
    if (Test-Path $backupPath) {
        Move-InstallDirectory $backupPath $InstallPath
    }

    $installTask = Join-Path $packageRoot 'scripts\install-task.ps1'
    & $installTask -InstallPath $InstallPath -PublishedApp -SkipUpdaterCopy
    if ($oldTrayInstalled) {
        & (Join-Path $packageRoot 'scripts\install-tray.ps1') -InstallPath $InstallPath -Port $Port -SkipTrayCopy
    }
}

function Get-ReleaseAssets {
    $zipName = 'SessionInsights-win-x64.zip'
    $checksumName = "$zipName.sha256"
    $bundleName = "$zipName.sigstore.json"
    for ($attempt = 1; $attempt -le 5; $attempt++) {
        $release = Invoke-RestMethod -Uri $releaseApi -Headers $headers -TimeoutSec 15
        if ($release.tag_name -ne $ExpectedTag -or $release.prerelease -or $release.draft) {
            throw 'The requested version is no longer the latest stable release. A newer version came out after the last check. Nothing was changed. Wait 15 minutes, choose Check for updates in the tray menu, then update again.'
        }

        $zipAsset = $release.assets | Where-Object { $_.name -eq $zipName -and $_.state -eq 'uploaded' } | Select-Object -First 1
        $checksumAsset = $release.assets | Where-Object { $_.name -eq $checksumName -and $_.state -eq 'uploaded' } | Select-Object -First 1
        $bundleAsset = $release.assets | Where-Object { $_.name -eq $bundleName -and $_.state -eq 'uploaded' } | Select-Object -First 1
        if ($zipAsset -and $checksumAsset -and $bundleAsset) {
            return @($zipAsset, $checksumAsset, $bundleAsset)
        }
        if ($attempt -lt 5) {
            Write-UpdateLog "Release assets are not ready; retrying (attempt $attempt of 5)."
            Start-Sleep -Seconds 5
        }
    }
    throw 'The release is missing its application archive, SHA-256 checksum or build provenance bundle. Try again later.'
}

# Runs gh through System.Diagnostics.Process rather than the call operator so capturing stderr never
# depends on PowerShell's error handling. Under Windows PowerShell (the tray's 5.1 host), merging
# native stderr with 2>&1 while $ErrorActionPreference = 'Stop' turns a plain gh diagnostic line into
# a terminating NativeCommandError, even on a successful exit-0 run. The Process API reads both streams
# as data, reports a genuine launch failure through a Start() exception, and exposes the real exit
# code. The wait is bounded: a gh that stalls on the network is killed rather than left holding the
# update lock with the tray stopped.
#
# ArgumentList is a .NET Core API absent from the .NET Framework behind Windows PowerShell 5.1,
# so arguments go through the Arguments string, each quoted with the Windows C-runtime rules
# (double the backslashes before a closing quote, then escape embedded quotes).
function Invoke-GitHubCli($gh, [string[]] $arguments, [int] $timeoutMilliseconds) {
    $quote = {
        param($value)
        $escaped = ($value -replace '(\\*)"', '$1$1\"') -replace '(\\+)$', '$1$1'
        '"' + $escaped + '"'
    }
    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    # A .cmd/.bat stand-in (used by the tests) is not a runnable image, so route it through the
    # command interpreter; a real gh.exe is launched directly.
    if ($gh.Source -match '\.(cmd|bat)$') {
        $psi.FileName = $env:ComSpec
        $commandParts = @('/c', $gh.Source) + $arguments
    } else {
        $psi.FileName = $gh.Source
        $commandParts = $arguments
    }
    $psi.Arguments = (($commandParts | ForEach-Object { & $quote $_ }) -join ' ')
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true

    $process = [System.Diagnostics.Process]::new()
    $process.StartInfo = $psi
    try {
        [void]$process.Start()
    } catch {
        throw "The provenance verifier (gh) could not be started, so the update was not applied. Run the latest SessionInsights-Setup.exe from the GitHub release page once to reinstall it, then update again. $($_.Exception.Message)"
    }
    try {
        # Drain both redirected streams concurrently so neither pipe can block the child.
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($timeoutMilliseconds)) {
            try { $process.Kill() } catch { }
            # Kill() is asynchronous: wait, bounded, so the verifier no longer holds its files when the updater goes on (#773).
            $null = $process.WaitForExit(5000)
            return [pscustomobject]@{ TimedOut = $true; ExitCode = $null; Output = '' }
        }
        # WaitForExit(int) can return before the redirected streams reach end-of-file. Bound the final
        # reads too, in case a child of gh inherited the pipe handles and keeps them open.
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

# The verifier is the gh that Setup installs in the tools folder, run by absolute path. A gh on PATH is deliberately
# not used: it is unpinned, it is outside the pinned Sigstore trusted root, and an update must not depend on what else
# happens to be installed. An install without the tools has to run Setup again (see Assert-VerifierInstalled).
function Find-GitHubCli {
    $bundled = Join-Path $toolsRoot 'gh.exe'
    $gh = Get-Command $bundled -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $gh) { return $null }
    $root = Join-Path $toolsRoot 'trusted_root.jsonl'
    $pinnedRoot = $null
    if (Test-Path -LiteralPath $root -PathType Leaf) { $pinnedRoot = $root }
    return [pscustomobject]@{ Source = $gh.Source; TrustedRoot = $pinnedRoot }
}

# Provenance verification is mandatory: without the verifier the update is not applied.
function Assert-VerifierInstalled {
    if (-not (Find-GitHubCli)) {
        throw 'The provenance verifier is not installed with this copy of Session Insights, so the update was not applied. Run the latest SessionInsights-Setup.exe from the GitHub release page once to install it, then update again.'
    }
}

# Replaces the installed verifier tools with the ones in a release archive. Only called for an archive whose
# provenance has just been verified, and never used to verify that same archive.
function Update-VerifierTools([string] $archiveRoot) {
    $source = Join-Path $archiveRoot 'tools'
    if (-not (Test-Path -LiteralPath (Join-Path $source 'gh.exe') -PathType Leaf)) { return }
    $staged = "$toolsRoot.new"
    $previous = "$toolsRoot.old"
    try {
        Remove-Item -LiteralPath $staged, $previous -Recurse -Force -ErrorAction SilentlyContinue
        if (Test-Path -LiteralPath $staged) { throw "Could not clear $staged." }
        Copy-Item -LiteralPath $source -Destination $staged -Recurse
        if (-not (Test-Path -LiteralPath (Join-Path $staged 'gh.exe') -PathType Leaf)) { throw 'The staged verifier tools are incomplete.' }
        if (Test-Path -LiteralPath $toolsRoot) { Move-Item -LiteralPath $toolsRoot -Destination $previous }
        Move-Item -LiteralPath $staged -Destination $toolsRoot
        Remove-Item -LiteralPath $previous -Recurse -Force -ErrorAction SilentlyContinue
        Write-UpdateLog 'Updated the provenance verifier tools.'
    } catch {
        Write-UpdateLog "Could not update the provenance verifier tools: $($_.Exception.Message)"
        if ((Test-Path -LiteralPath $previous) -and -not (Test-Path -LiteralPath $toolsRoot)) {
            Move-Item -LiteralPath $previous -Destination $toolsRoot -ErrorAction SilentlyContinue
        }
    }
}

# Reads a GitHub REST resource. A redirect (to another host, or from https to http on Windows PowerShell 5.1, which
# follows it) is refused instead of followed.
function Get-GitHubJson([string] $uri) {
    try {
        return Invoke-RestMethod -Uri $uri -Headers @{ 'User-Agent' = 'SessionInsightsTray'; 'Accept' = 'application/vnd.github+json'; 'Cache-Control' = 'no-cache' } -TimeoutSec 30 -MaximumRedirection 0
    } catch {
        throw "Could not read $uri from GitHub, so the update was not applied. $($_.Exception.Message)"
    }
}

# Resolves the commit a release tag points to, through lightweight and annotated tags, with the same rules as
# Resolve-TagCommit in scripts/install.ps1 (the two scripts run standalone, so each carries its own copy). The update is
# refused when the commit cannot be resolved, because provenance is pinned to it.
function Resolve-TagCommit([string] $tag) {
    $reference = Get-GitHubJson "$apiRoot/git/ref/tags/$tag"
    $target = $reference.object
    for ($depth = 0; $target -and $target.type -eq 'tag' -and $depth -lt 5; $depth++) {
        if (-not ([string] $target.url).StartsWith("$apiRoot/git/tags/", [StringComparison]::Ordinal)) {
            throw "The tag $tag has an unexpected annotated tag address, so the update was not applied."
        }
        $target = (Get-GitHubJson $target.url).object
    }
    if (-not $target -or $target.type -ne 'commit' -or [string] $target.sha -notmatch '^[0-9a-f]{40}$') {
        throw "Could not resolve the commit of tag $tag, so the update was not applied."
    }
    return [string] $target.sha
}

# Verification policy: provenance verification is mandatory and there is no fallback to the SHA-256 check alone.
# This returns $null when the archive's build provenance was verified and throws otherwise: a missing verifier, a
# missing bundle, a verifier that does not respond or cannot start, and a verification that fails all abort the update
# before anything is extracted or installed, with a message the tray shows to the user.
function Test-ReleaseProvenance([string] $archivePath, [string] $bundlePath, [string] $sourceCommit, [int] $timeoutMilliseconds = 120000) {
    Assert-VerifierInstalled
    if ([string] $sourceCommit -notmatch '^[0-9a-f]{40}$') {
        throw 'The commit of the release tag is unknown, so the update was not applied.'
    }
    $gh = Find-GitHubCli
    if (-not $bundlePath -or -not (Test-Path -LiteralPath $bundlePath -PathType Leaf)) {
        throw 'The release does not include its build provenance bundle, so the update was not applied.'
    }

    # Pin the signer to the packaging workflow that attests releases and refuse self-hosted runners, so
    # only a build from that one workflow on a GitHub-hosted runner counts, not any workflow in the repo.
    # Pin the build to the commit of the release tag and to refs/heads/main, so another validly attested build of this
    # repository (an older release, or a build of another branch) is refused. Stable releases are built by the push to
    # main that release-please tags, so the certificate records refs/heads/main; a refs/tags/<tag> pin would reject them.
    $arguments = @('attestation', 'verify', $archivePath, '--repo', $repository,
        '--signer-workflow', "$repository/.github/workflows/package-release.yml", '--deny-self-hosted-runners',
        '--source-digest', $sourceCommit, '--source-ref', 'refs/heads/main',
        '--bundle', $bundlePath)

    # The bundled gh verifies against the Sigstore trusted root shipped with it, so no network is needed. That
    # verification ran, so a failure is a genuine one. The pinned root can go stale when Sigstore rotates, so a
    # failure is retried once with the live root, and only a success there is accepted: if the retry cannot run or also
    # fails, the pinned result stands and the update is not applied.
    if ($gh.TrustedRoot) {
        $pinned = Invoke-GitHubCli $gh ($arguments + @('--custom-trusted-root', $gh.TrustedRoot)) $timeoutMilliseconds
        if ($pinned.TimedOut -or $pinned.ExitCode -eq 0) {
            $result = $pinned
        } else {
            Write-UpdateLog 'Verification with the pinned Sigstore trusted root failed; retrying with the live trusted root.'
            $live = Invoke-GitHubCli $gh $arguments $timeoutMilliseconds
            if ($live.TimedOut -or $live.ExitCode -ne 0) {
                throw "The downloaded release failed build provenance verification, so the update was not applied. $($pinned.Output)"
            }
            $result = $live
        }
    } else {
        $result = Invoke-GitHubCli $gh $arguments $timeoutMilliseconds
    }
    if ($result.TimedOut) {
        throw "The provenance verifier (gh) did not respond within $([int]($timeoutMilliseconds / 1000)) seconds, so the update was not applied."
    }
    if ($result.ExitCode -eq 0) {
        Write-UpdateLog "Build provenance verified for $archivePath."
        return $null
    }

    # gh fetches the Sigstore trusted root over TUF before it looks at the archive or the bundle when it has no
    # pinned root. Only gh's complete start-up message selects the clearer wording; either way the update is not applied.
    if ($result.Output -ceq 'error creating Sigstore verifier: no valid Sigstore verifiers could be initialized') {
        throw "The provenance verifier (gh) could not start because it could not load the Sigstore trusted root, so the update was not applied. $($result.Output)"
    }
    throw "The downloaded release failed build provenance verification, so the update was not applied. $($result.Output)"
}

# Returns the ProductVersion of a file, or an empty string for a missing file or one without a version resource.
# It never throws, so the checks below refuse with their own message.
function Get-AppVersion([string] $path) {
    try {
        $version = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($path).ProductVersion
        if ($version) { return [string]$version }
    } catch {
        Write-UpdateLog "Could not read the version of ${path}: $($_.Exception.Message)"
    }
    return ''
}

# The requested release has to be newer than the installed one, by the tray's rule: a preview of X may move to
# stable X. The installed version is cut at '+' like /version does. Called before anything is downloaded.
function Assert-NewerThanInstalled([string] $ExpectedTag, [string] $installedVersion) {
    $installed = ([string]$installedVersion -split '\+')[0]
    if ($installed -notmatch '^[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}(-preview)?$') {
        throw 'The installed application version could not be read, so the update was not applied. Run the latest SessionInsights-Setup.exe from the GitHub release page once, then update again.'
    }
    $isPreview = $installed.EndsWith('-preview')
    $current = [version]($installed -replace '-preview$', '')
    $requested = [version]$ExpectedTag.Substring(1)
    if (-not ($requested -gt $current -or ($isPreview -and $requested -eq $current))) {
        throw "The requested release $ExpectedTag is not newer than the installed version $installed, so the update was not applied."
    }
}

# The application in a verified archive has to be the requested release. The version resource is part of the attested
# archive. The version is cut at '+' like /version does and compared by ordinal equality.
function Assert-ArchiveVersion([string] $ExpectedTag, [string] $archiveVersion) {
    $archive = ([string]$archiveVersion -split '\+')[0]
    if (-not [string]::Equals($archive, $ExpectedTag.Substring(1), [StringComparison]::Ordinal)) {
        throw "The application version in the release archive ('$archive') does not match the requested version ($ExpectedTag), so the update was not applied."
    }
}

try {
    $oldTrayInstalled = [bool](Get-ScheduledTask -TaskName 'SessionInsightsTray' -ErrorAction SilentlyContinue)
    if ($ExpectedTag -notmatch '^v[0-9]{1,9}\.[0-9]{1,9}\.[0-9]{1,9}$') {
        throw 'The requested release tag is invalid.'
    }
    if (-not (Test-Path (Join-Path $InstallPath 'SessionInsights.Web.exe'))) {
        throw "The installed application was not found at $InstallPath."
    }
    New-Item -ItemType Directory -Force -Path $dataRoot | Out-Null
    $lockStream = Open-UpdateLock $lockPath
    New-Item -ItemType Directory -Force -Path $packageRoot | Out-Null
    Write-UpdateLog "Starting update to $ExpectedTag."

    if ($oldTrayInstalled) {
        $oldTrayDefinition = Export-ScheduledTask -TaskName 'SessionInsightsTray' -ErrorAction Stop
    }
    $trayStopped = $true
    Stop-StartMenuExe
    Stop-Tray
    Assert-VerifierInstalled
    $installedVersion = Get-AppVersion (Join-Path $InstallPath 'SessionInsights.Web.dll')
    Assert-NewerThanInstalled $ExpectedTag $installedVersion

    $headers = @{ 'User-Agent' = 'SessionInsightsTray'; 'Cache-Control' = 'no-cache' }
    $zipName = 'SessionInsights-win-x64.zip'
    $checksumName = "$zipName.sha256"
    $bundleName = "$zipName.sigstore.json"
    $zipAsset, $checksumAsset, $bundleAsset = Get-ReleaseAssets

    foreach ($asset in @($zipAsset, $checksumAsset, $bundleAsset)) {
        if (-not $asset) { continue }
        $uri = [Uri]$asset.browser_download_url
        $expectedPrefix = "/$repository/releases/download/$ExpectedTag/"
        if ($uri.Scheme -ne 'https' -or $uri.Host -ne 'github.com' -or -not $uri.AbsolutePath.StartsWith($expectedPrefix, [StringComparison]::Ordinal)) {
            throw 'The release contains an unexpected download URL.'
        }
    }

    $archivePath = Join-Path $packageRoot $zipName
    $checksumPath = Join-Path $packageRoot $checksumName
    Invoke-WebRequest -Uri $zipAsset.browser_download_url -OutFile $archivePath -Headers $headers -TimeoutSec 120 -UseBasicParsing
    Invoke-WebRequest -Uri $checksumAsset.browser_download_url -OutFile $checksumPath -Headers $headers -TimeoutSec 30 -UseBasicParsing
    $bundlePath = Join-Path $packageRoot $bundleName
    Invoke-WebRequest -Uri $bundleAsset.browser_download_url -OutFile $bundlePath -Headers $headers -TimeoutSec 30 -UseBasicParsing

    $checksumText = Get-Content -LiteralPath $checksumPath -Raw
    $checksumMatch = [regex]::Match($checksumText, '^\s*([a-fA-F0-9]{64})(?:\s+\*?SessionInsights-win-x64\.zip)?\s*$')
    if (-not $checksumMatch.Success) {
        throw 'The release checksum file is invalid.'
    }
    $actualHash = Get-FileSha256 $archivePath
    if (-not [string]::Equals($actualHash, $checksumMatch.Groups[1].Value, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The downloaded release failed its SHA-256 check.'
    }

    $releaseCommit = Resolve-TagCommit $ExpectedTag
    Write-UpdateLog "Tag $ExpectedTag points to commit $releaseCommit."
    Test-ReleaseProvenance $archivePath $bundlePath $releaseCommit ($VerifierTimeoutSeconds * 1000)

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::ExtractToDirectory($archivePath, $packageRoot)
    $newAppPath = Join-Path $packageRoot 'app'
    if (-not (Test-Path (Join-Path $newAppPath 'SessionInsights.Web.exe')) -or
        -not (Test-Path (Join-Path $newAppPath 'SessionInsights.Web.dll')) -or
        -not (Test-Path (Join-Path $newAppPath 'wwwroot\index.html')) -or
        -not (Test-Path (Join-Path $packageRoot 'scripts\install-task.ps1')) -or
        -not (Test-Path (Join-Path $packageRoot 'scripts\install-tray.ps1')) -or
        -not (Test-Path (Join-Path $packageRoot 'scripts\tray.ps1')) -or
        -not (Test-Path (Join-Path $newAppPath 'update-release.ps1')) -or
        -not (Test-Path (Join-Path $newAppPath 'SessionInsights.Open.exe')) -or
        -not (Test-Path (Join-Path $newAppPath 'SessionInsights.exe'))) {
        throw 'The verified release archive does not contain a complete application.'
    }
    $archiveVersion = Get-AppVersion (Join-Path $newAppPath 'SessionInsights.Web.dll')
    Assert-ArchiveVersion $ExpectedTag $archiveVersion

    Get-ChildItem -LiteralPath $InstallPath -Filter 'appsettings*.json' -File |
        ForEach-Object {
            Merge-JsonConfigurationFile -defaultPath (Join-Path $newAppPath $_.Name) -overridePath $_.FullName
        }

    $serverStopped = $true
    Write-UpdateLog 'Stopping the server before replacing the application.'
    Stop-TaskAndProcesses 'SessionInsights' 'SessionInsights.Web' (Join-Path $InstallPath 'SessionInsights.Web.exe')
    Write-UpdateLog "Moving installed application from $InstallPath to $backupPath."
    Move-InstallDirectory $InstallPath $backupPath
    $appMoved = $true
    Write-UpdateLog "Moving verified application from $newAppPath to $InstallPath."
    Move-InstallDirectory $newAppPath $InstallPath

    & (Join-Path $packageRoot 'scripts\install-task.ps1') -InstallPath $InstallPath -PublishedApp
    $healthUri = "http://127.0.0.1:$Port/health"
    # Defender's cloud check can hold a never-seen executable (every release has a new hash) for a minute or more on first run.
    $deadline = (Get-Date).AddSeconds(180)
    $healthy = $false
    $healthError = 'No health response received.'
    while ((Get-Date) -lt $deadline) {
        try {
            $healthy = (Invoke-WebRequest -Uri $healthUri -TimeoutSec 2 -UseBasicParsing).StatusCode -eq 200
        } catch {
            $healthError = $_.Exception.Message
            Start-Sleep -Seconds 1
        }
        if ($healthy) { break }
    }
    if (-not $healthy) {
        Write-UpdateLog "Last request to ${healthUri} failed: $healthError"
        Write-ServerDiagnostics
        throw 'The updated server did not become healthy within 180 seconds. See update.log for task and port diagnostics.'
    }

    if ($oldTrayInstalled) {
        & (Join-Path $packageRoot 'scripts\install-tray.ps1') -InstallPath $InstallPath -Port $Port
    }
    Update-VerifierTools $packageRoot
    Write-UpdateLog "Updated successfully to $ExpectedTag. Previous app retained at $backupPath."
}
catch {
    $message = $_.Exception.Message
    Write-UpdateLog "Update failed: $message"
    Write-UpdateLog "$($_.InvocationInfo.PositionMessage)`n$($_.ScriptStackTrace)"
    if ($serverStopped) {
        try {
            Write-UpdateLog 'Restoring the previous application.'
            Restore-PreviousInstall
            Write-UpdateLog 'The previous application was restored.'
        } catch {
            $message = "$message`nRollback failed: $($_.Exception.Message)"
            Write-UpdateLog "Rollback failed: $($_.Exception.Message)"
        }
    } elseif ($oldTrayInstalled -and $lockStream) {
        try {
            if ($trayStopped -and $oldTrayDefinition) {
                Register-ScheduledTask -TaskName 'SessionInsightsTray' -Xml $oldTrayDefinition -Force -ErrorAction Stop | Out-Null
            } else {
                Stop-ScheduledTask -TaskName 'SessionInsightsTray' -ErrorAction Stop
            }
            Start-ScheduledTask -TaskName 'SessionInsightsTray' -ErrorAction Stop
            Write-UpdateLog 'The previous tray task was restored.'
        } catch {
            $message = "$message`nCould not restore the tray: $($_.Exception.Message)"
            Write-UpdateLog "Could not restore the tray: $($_.Exception.Message)"
        }
    }
    $failureMessage = $message
}
finally {
    if (Test-Path $packageRoot) {
        Remove-Item $packageRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
    if ($lockStream) {
        $lockStream.Dispose()
    }
    if ($UpdateTaskName) {
        try {
            Unregister-ScheduledTask -TaskName $UpdateTaskName -Confirm:$false -ErrorAction Stop
        } catch {
            Write-UpdateLog "Could not remove updater task ${UpdateTaskName}: $($_.Exception.Message)"
        }
    }
}

if ($failureMessage) {
    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show("Session Insights could not be updated.`n$failureMessage", 'Session Insights update failed', 'OK', 'Error') | Out-Null
}
