<#
.SYNOPSIS
  Checks, without changing anything, whether this machine has what is needed to work on this repository.
.DESCRIPTION
  Run it with Windows PowerShell 5.1:

      powershell -NoProfile -ExecutionPolicy Bypass -File scripts/check-prerequisites.ps1

  Bypass counts only for that one process and Group Policy still wins. The check reports the policy of a new terminal.

  Give it at least 3 minutes, never stop its process tree before that, and wait for the process to exit, not for the end
  of its output. A shell tool that stops commands sooner, often after 2 minutes, needs a higher limit first. Stopping gh
  while it renews a login can sign you out. A tool that does not answer in time is left running and is not stopped.

  The check makes one read-only request to GitHub with the gh sign-in. As with any gh command, gh itself may renew an
  expiring sign-in, or remove one that the server rejects. Nothing else is written, installed or built.

  Exit code 0: ready. 1: not ready. 2: the check could not complete. Exit code 1 counts only together with a summary that
  starts with 'not ready: ', and exit code 0 only together with the summary 'ready'; anything else counts as 2.
.PARAMETER Json
  Print one JSON object instead of text.
#>
param([switch] $Json)

$ErrorActionPreference = 'Stop'

$allIds = 'git', 'dotnet-sdk', 'node', 'node-version', 'pnpm', 'windows-powershell', 'execution-policy', 'gh', 'gh-auth',
    'gh-scope-repo', 'gh-scope-read-org', 'gh-scope-gist', 'gh-scope-workflow', 'gh-push-access', 'pwsh', 'install', 'build'
$requiredIds = 'git', 'dotnet-sdk', 'node', 'pnpm', 'windows-powershell', 'execution-policy', 'gh', 'gh-auth',
    'gh-scope-repo', 'gh-scope-read-org'
$versionPattern = '\d+\.\d+\.\d+(?:-[0-9A-Za-z.\-]+)?'

$hint = 'Run this with Windows PowerShell 5.1: powershell -NoProfile -ExecutionPolicy Bypass -File scripts/check-prerequisites.ps1'

# Constrained language mode, set by an application control policy, blocks the .NET calls below. It ends here with the
# fixed summary, before any of them could put an error with the path of this script on the screen.
if ($ExecutionContext.SessionState.LanguageMode -ne 'FullLanguage') {
    $summary = 'check could not complete'
    if ($Json) {
        $items = foreach ($id in $allIds) {
            $required = if ($requiredIds -ccontains $id) { 'true' } else { 'false' }
            '{{"id":"{0}","required":{1},"status":"unknown","found":null,"expected":null}}' -f $id, $required
        }
        '{{"summary":"{0}","checks":[{1}]}}' -f $summary, ($items -join ',')
    }
    else {
        if ($PSVersionTable.PSEdition -ne 'Desktop') { $hint }
        foreach ($id in $allIds) {
            $kind = if ($requiredIds -ccontains $id) { 'required' } else { 'optional' }
            '{0,-15}{1,-10}{2}' -f 'unknown', $kind, $id
        }
        "not checked: $($allIds -join ', ')"
        $summary
    }
    exit 2
}

$checks = [ordered] @{}
foreach ($id in $allIds) {
    $checks[$id] = [ordered] @{ id = $id; required = ($requiredIds -ccontains $id); status = 'unknown'; found = $null; expected = $null }
}

function Set-Check([string] $Id, [string] $Status, $Found = $null) {
    $checks[$Id].status = $Status
    $checks[$Id].found = $Found
}

# The first .exe, .cmd or .bat of that name on PATH. npm also installs a pnpm without an extension, which Windows cannot start.
function Find-Tool([string] $Name) {
    foreach ($command in @(Get-Command -Name $Name -CommandType Application -All -ErrorAction SilentlyContinue)) {
        $extension = [IO.Path]::GetExtension($command.Source).ToLowerInvariant()
        if ($extension -eq '.exe' -or $extension -eq '.cmd' -or $extension -eq '.bat') { return $command.Source }
    }
    return $null
}

# Runs one tool. State: 'done', 'failed' (did not start) or 'timeout'. One limit covers the exit and the end of the
# output. On a timeout nothing is stopped or closed: stopping gh can sign the user out, and closing its streams can block.
function Invoke-Tool([string] $Path, [string] $Arguments, [int] $Seconds, [switch] $WithoutInheritedPolicy) {
    $info = New-Object System.Diagnostics.ProcessStartInfo
    if ([IO.Path]::GetExtension($Path) -ne '.exe') {
        $info.FileName = Join-Path ([Environment]::SystemDirectory) 'cmd.exe'
        $info.Arguments = "/d /s /c `"`"$Path`" $Arguments`""
    }
    else {
        $info.FileName = $Path
        $info.Arguments = $Arguments
    }
    $info.WorkingDirectory = [Environment]::GetFolderPath('Windows')
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true

    $result = @{ State = 'failed'; Exit = $null; Output = '' }
    try {
        $policy = [Environment]::GetEnvironmentVariable('PSExecutionPolicyPreference')
        try {
            if ($WithoutInheritedPolicy) { [Environment]::SetEnvironmentVariable('PSExecutionPolicyPreference', $null) }
            $process = [Diagnostics.Process]::Start($info)
        }
        finally {
            if ($WithoutInheritedPolicy) { [Environment]::SetEnvironmentVariable('PSExecutionPolicyPreference', $policy) }
        }
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $process.StandardInput.Close()
        $output = $process.StandardOutput.ReadToEndAsync()
        $errors = $process.StandardError.ReadToEndAsync()
        $result.State = 'timeout'
        if (-not $process.WaitForExit($Seconds * 1000)) { return $result }
        $left = [int] [Math]::Max(0, $Seconds * 1000 - $watch.ElapsedMilliseconds)
        if (-not [Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]] @($output, $errors), $left)) { return $result }
        $result.State = 'done'
        $result.Exit = $process.ExitCode
        $result.Output = $output.Result
        $process.Dispose()
    }
    catch { $result.State = 'failed' }
    return $result
}

# Sets a tool's check to missing or unknown and returns the output only when the tool ran and ended with exit code 0.
function Get-ToolOutput([string] $Id, [string] $Name, [string] $Arguments) {
    $path = Find-Tool $Name
    if (-not $path) { Set-Check $Id 'missing'; return $null }
    $run = Invoke-Tool $path $Arguments 15
    if ($run.State -ne 'done' -or $run.Exit -ne 0) { return $null }
    return [string] $run.Output
}

# The version in a tool's output, matched by a strict pattern; nothing else of the output is ever kept.
function Get-Version([string] $Output, [string] $Pattern) {
    $match = [regex]::Match($Output, "(?m)^$Pattern")
    if ($match.Success) { return $match.Groups[1].Value }
    return $null
}

function Test-Git {
    $output = Get-ToolOutput 'git' 'git' '--version'
    if ($null -eq $output) { return }
    $version = Get-Version $output 'git version (\d+\.\d+\.\d+)'
    if ($version) { Set-Check 'git' 'ok' $version }
}

function Test-DotnetSdk([string] $RepositoryRoot) {
    $pin = $null
    $rollForward = $null
    try {
        $sdk = (Get-Content -LiteralPath (Join-Path $RepositoryRoot 'global.json') -Raw | ConvertFrom-Json).sdk
        if ([string] $sdk.version -cmatch "^$versionPattern\z") { $pin = [string] $sdk.version }
        $rollForward = [string] $sdk.rollForward
    }
    catch { $pin = $null }
    $checks['dotnet-sdk'].expected = $pin

    $output = Get-ToolOutput 'dotnet-sdk' 'dotnet' '--list-sdks'
    if ($null -eq $output) { return }
    # Exit code 0 without any output: only a runtime is installed.
    if ($output.Trim() -eq '') { Set-Check 'dotnet-sdk' 'missing'; return }
    $installed = @([regex]::Matches($output, "(?m)^($versionPattern) \[") | ForEach-Object { $_.Groups[1].Value })
    if (-not $pin -or $installed.Count -eq 0) { return }
    if ($installed -ccontains $pin) { Set-Check 'dotnet-sdk' 'ok' $pin; return }
    if ($rollForward -cne 'disable') { return }
    # Compared as numbers; a preview ranks below the release with the same number.
    $highest = $installed | Sort-Object -Property @{ Expression = { [version] ($_ -replace '-.*$') } }, @{ Expression = { $_ -notmatch '-' } } |
        Select-Object -Last 1
    Set-Check 'dotnet-sdk' 'wrong version' $highest
}

function Test-Node([string] $RepositoryRoot) {
    $pin = $null
    try {
        $text = [IO.File]::ReadAllText((Join-Path $RepositoryRoot '.node-version')).Trim()
        if ($text -cmatch "^v?($versionPattern)\z") { $pin = $Matches[1] }
    }
    catch { $pin = $null }
    $checks['node-version'].expected = $pin

    $output = Get-ToolOutput 'node' 'node' '--version'
    if ($null -eq $output) { return }
    $version = Get-Version $output "v($versionPattern)\r?$"
    if (-not $version) { return }
    Set-Check 'node' 'ok' $version
    if (-not $pin) { return }
    if ($version -ceq $pin) { Set-Check 'node-version' 'ok' $version }
    else { Set-Check 'node-version' 'wrong version' $version }
}

function Test-Pnpm([string] $RepositoryRoot) {
    $pin = $null
    try {
        $manager = [string] (Get-Content -LiteralPath (Join-Path $RepositoryRoot 'package.json') -Raw | ConvertFrom-Json).packageManager
        if ($manager -cmatch "^pnpm@($versionPattern)(\+.*)?\z") { $pin = $Matches[1] }
    }
    catch { $pin = $null }
    $checks['pnpm'].expected = $pin

    $path = Find-Tool 'pnpm'
    if (-not $path) { Set-Check 'pnpm' 'missing'; return }
    # A Corepack shim is not started: outside the repository it gives its own default version and may download it.
    # Inside the repository it runs the pinned version.
    if ([IO.Path]::GetExtension($path) -ne '.exe' -and [IO.File]::ReadAllText($path) -match 'corepack[\\/]dist[\\/]pnpm\.js') {
        if ($pin) { Set-Check 'pnpm' 'ok' }
        return
    }
    $output = Get-ToolOutput 'pnpm' 'pnpm' '--version'
    if ($null -eq $output) { return }
    $version = Get-Version $output "($versionPattern)\r?$"
    if (-not $version -or -not $pin) { return }
    # A pnpm of the same or a higher major runs the pinned version itself.
    if ([int] $version.Split('.')[0] -ge [int] $pin.Split('.')[0]) { Set-Check 'pnpm' 'ok' $version }
    else { Set-Check 'pnpm' 'wrong version' $version }
}

function Test-WindowsPowerShell {
    $checks['windows-powershell'].expected = '5.1'
    $checks['execution-policy'].expected = 'RemoteSigned, Unrestricted or Bypass'
    $path = Find-Tool 'powershell'
    if (-not $path) { Set-Check 'windows-powershell' 'missing'; return }
    $run = Invoke-Tool $path '-NoProfile -NonInteractive -Command "$PSVersionTable.PSVersion.ToString(); Get-ExecutionPolicy"' 15 -WithoutInheritedPolicy
    if ($run.State -ne 'done' -or $run.Exit -ne 0) { return }
    $lines = @($run.Output -split "`r?`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    if ($lines.Count -lt 1 -or $lines[0] -notmatch '^(\d+\.\d+(\.\d+){0,2})$') { return }
    $version = $Matches[1]
    if ($version -notmatch '^5\.1(\.|$)') { Set-Check 'windows-powershell' 'wrong version' $version; return }
    Set-Check 'windows-powershell' 'ok' $version

    if ($lines.Count -lt 2) { return }
    foreach ($policy in 'RemoteSigned', 'Unrestricted', 'Bypass') {
        if ($lines[1] -eq $policy) { Set-Check 'execution-policy' 'ok' $policy }
    }
    foreach ($policy in 'Restricted', 'AllSigned') {
        if ($lines[1] -eq $policy) { Set-Check 'execution-policy' 'missing' $policy }
    }
}

function Test-Pwsh {
    $checks['pwsh'].expected = '7 or later'
    $output = Get-ToolOutput 'pwsh' 'pwsh' '--version'
    if ($null -eq $output) { return }
    $version = Get-Version $output "PowerShell ($versionPattern)"
    if (-not $version) { return }
    if ([int] $version.Split('.')[0] -ge 7) { Set-Check 'pwsh' 'ok' $version }
    else { Set-Check 'pwsh' 'wrong version' $version }
}

# One request answers the sign-in, the scopes and push access, and never fetches the login.
function Test-GitHubCli {
    $checks['gh-auth'].expected = 'signed in to github.com'
    $checks['gh-scope-repo'].expected = 'repo or public_repo'
    $checks['gh-scope-read-org'].expected = 'read:org, write:org or admin:org'
    $checks['gh-scope-gist'].expected = 'gist'
    $checks['gh-scope-workflow'].expected = 'workflow'
    $checks['gh-push-access'].expected = 'push access'

    $path = Find-Tool 'gh'
    if (-not $path) { Set-Check 'gh' 'missing'; return }
    $run = Invoke-Tool $path '--version' 15
    # After a gh command that did not end, no further gh command is started.
    if ($run.State -ne 'done' -or $run.Exit -ne 0) { return }
    $version = Get-Version $run.Output 'gh version (\d+\.\d+\.\d+)'
    if (-not $version) { return }
    Set-Check 'gh' 'ok' $version

    $run = Invoke-Tool $path 'api --hostname github.com --include repos/qvotaxon/ai-session-stats --jq .permissions.push' 30
    if ($run.State -ne 'done') { return }
    if ($run.Exit -eq 4) { Set-Check 'gh-auth' 'missing'; return }
    $lines = @($run.Output -split "`r?`n")
    if ($lines[0] -notmatch '^HTTP/\S+\s+(\d{3})') { return }
    $status = $Matches[1]
    if ($status -eq '401') { Set-Check 'gh-auth' 'missing'; return }
    if ($run.Exit -ne 0 -or $status -ne '200') { return }

    $end = [Array]::IndexOf($lines, '')
    if ($end -lt 0) { return }
    $body = (@($lines | Select-Object -Skip ($end + 1)) -join "`n").Trim()
    # This repository is public, so an anonymous request also gets HTTP 200, without a permission value.
    if ($body -ceq '' -or $body -ceq 'null') { Set-Check 'gh-auth' 'missing'; return }
    if ($body -cne 'true' -and $body -cne 'false') { return }
    Set-Check 'gh-auth' 'ok'

    if ($body -ceq 'true') { Set-Check 'gh-push-access' 'ok' }
    else { Set-Check 'gh-push-access' 'missing' }

    $header = @($lines | Select-Object -First $end | Where-Object { $_ -match '^x-oauth-scopes:' })
    if ($header.Count -eq 0) { return }
    $scopes = @($header[0].Substring($header[0].IndexOf(':') + 1) -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    # A fine-grained token has no scope list, and gh reads an empty one as 'not known'.
    if ($scopes.Count -eq 0) { return }
    $accepted = @{
        'gh-scope-repo'     = 'repo', 'public_repo'
        'gh-scope-read-org' = 'read:org', 'write:org', 'admin:org'
        'gh-scope-gist'     = @('gist')
        'gh-scope-workflow' = @('workflow')
    }
    foreach ($id in $accepted.Keys) {
        if (@($accepted[$id] | Where-Object { $scopes -ccontains $_ }).Count) { Set-Check $id 'ok' }
        else { Set-Check $id 'missing' }
    }
}

# The finished output as one string. It uses no cmdlet except for JSON, so it also works after an early stop.
function Format-Result([string] $Summary, [string] $Hint) {
    if ($Json) {
        $result = [ordered] @{ summary = $Summary; checks = @(foreach ($id in $allIds) { $checks[$id] }) }
        return (ConvertTo-Json -InputObject $result -Depth 3)
    }
    $lines = New-Object System.Collections.Generic.List[string]
    if ($Hint) { $lines.Add($Hint) }
    foreach ($id in $allIds) {
        $check = $checks[$id]
        $detail = ''
        if ($id -eq 'install' -or $id -eq 'build') { $detail = 'not run by this check' }
        elseif ($check.status -eq 'ok') { $detail = [string] $check.found }
        elseif ($check.status -ne 'unknown') {
            $parts = @()
            if ($check.found) { $parts += "found $($check.found)" }
            if ($check.expected) { $parts += "expected $($check.expected)" }
            $detail = $parts -join ', '
        }
        $kind = if ($check.required) { 'required' } else { 'optional' }
        $lines.Add(('{0,-15}{1,-10}{2,-20}{3}' -f $check.status, $kind, $id, $detail).TrimEnd())
    }
    $optional = @(foreach ($id in $allIds) {
            if (-not $checks[$id].required -and ($checks[$id].status -eq 'missing' -or $checks[$id].status -eq 'wrong version')) { $id }
        })
    $unknown = @(foreach ($id in $allIds) { if ($checks[$id].status -eq 'unknown') { $id } })
    if ($optional.Count) { $lines.Add("optional missing: $($optional -join ', ')") }
    if ($unknown.Count) { $lines.Add("not checked: $($unknown -join ', ')") }
    $lines.Add($Summary)
    return ($lines -join [Environment]::NewLine)
}

# Every check unknown, also one that already had a result: a known 'missing' next to exit code 2 would contradict it.
function Format-EarlyStop([string] $Hint) {
    foreach ($id in $allIds) { $checks[$id].status = 'unknown'; $checks[$id].found = $null }
    return (Format-Result 'check could not complete' $Hint)
}

$output = $null
$code = 2
# Variables that change what the tools print or do, for this run only.
$environment = @{
    GH_DEBUG = $null; DEBUG = $null; GH_REFRESH_LOG_PATH = $null; GH_FORCE_TTY = $null; CLICOLOR_FORCE = $null
    COREPACK_ENABLE_NETWORK = '0'; GH_PROMPT_DISABLED = '1'; GH_NO_UPDATE_NOTIFIER = '1'; GH_TELEMETRY = 'false'
    POWERSHELL_TELEMETRY_OPTOUT = '1'
}
$saved = @{}
$savedModulePath = [Environment]::GetEnvironmentVariable('PSModulePath')
try {
    try {
        if ($PSVersionTable.PSEdition -ne 'Desktop') {
            $output = Format-EarlyStop $hint
        }
        else {
            # Started from Git Bash or PowerShell 7, the inherited module path breaks built-in cmdlets (#447).
            $env:PSModulePath = Join-Path $PSHOME 'Modules'
            foreach ($name in @($environment.Keys)) {
                $saved[$name] = [Environment]::GetEnvironmentVariable($name)
                [Environment]::SetEnvironmentVariable($name, $environment[$name])
            }
            $repositoryRoot = Split-Path -Parent $PSScriptRoot

            # The gh commands run first: a caller that wrongly stops the check later then rarely hits gh.
            # A probe that throws leaves its checks unknown.
            foreach ($probe in @(
                    { Test-GitHubCli },
                    { Test-Git },
                    { Test-DotnetSdk $repositoryRoot },
                    { Test-Node $repositoryRoot },
                    { Test-Pnpm $repositoryRoot },
                    { Test-WindowsPowerShell },
                    { Test-Pwsh })) {
                try { & $probe } catch { Write-Verbose 'A probe failed; its checks stay unknown.' }
            }

            $failed = @(foreach ($id in $requiredIds) { if ($checks[$id].status -eq 'missing' -or $checks[$id].status -eq 'wrong version') { $id } })
            # 'ready' needs a positive proof for every required check.
            $proven = @(foreach ($id in $requiredIds) { if ($checks[$id].status -ceq 'ok') { $id } })
            if ($failed.Count) {
                $code = 1
                $output = Format-Result "not ready: $($failed -join ', ')"
            }
            elseif ($proven.Count -eq $requiredIds.Count) {
                $output = Format-Result 'ready'
                $code = 0
            }
            else { $output = Format-Result 'check could not complete' }
        }
    }
    catch {
        # The message of an exception can hold a path, so it is never printed.
        $code = 2
        $output = Format-EarlyStop
    }
}
finally {
    foreach ($name in @($saved.Keys)) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
    [Environment]::SetEnvironmentVariable('PSModulePath', $savedModulePath)
}

$output
if ($code -eq 0) { exit 0 }
if ($code -eq 1) { exit 1 }
exit 2
