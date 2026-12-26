<#
.SYNOPSIS
  Tests scripts/check-prerequisites.ps1, the read-only check of what a machine needs to work on this repository.
.DESCRIPTION
  Plain script with a local Assert, like the other PowerShell tests here. Each case builds a temporary folder with a copy
  of the script, made-up pin files and a folder of .cmd stand-ins for the tools. The check starts with PATH set to that
  folder only, so no real tool, account or network is used.
#>
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'use-windows-powershell-modules.ps1')
. (Join-Path $PSScriptRoot 'TestProcessCleanup.ps1')

$scriptPath = Join-Path (Split-Path -Parent $PSScriptRoot) 'check-prerequisites.ps1'
$script:failures = New-Object System.Collections.Generic.List[string]
$script:caseNumber = 0

function Assert-That([bool] $Condition, [string] $Message) {
    if (-not $Condition) {
        $script:failures.Add($Message)
        Write-Host "FAIL: $Message"
    }
}

$windowsPowerShell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$ping = Join-Path $env:SystemRoot 'System32\ping.exe'
# Looked up before PATH changes. Without it the cases that need it do not run, which CI does not accept.
$pwsh = Get-Command pwsh -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if ($pwsh) { $pwsh = $pwsh.Source }
elseif ($env:CI -eq 'true') { Assert-That $false 'pwsh is not available, so the wrong-host cases cannot run in CI.' }
else { Write-Host 'NOT RUN: the cases that start the check from PowerShell 7; pwsh is not available.' }

$allIds = 'git', 'dotnet-sdk', 'node', 'node-version', 'pnpm', 'windows-powershell', 'execution-policy', 'gh', 'gh-auth',
    'gh-scope-repo', 'gh-scope-read-org', 'gh-scope-gist', 'gh-scope-workflow', 'gh-push-access', 'pwsh', 'install', 'build'
$ghDependents = 'gh-scope-repo', 'gh-scope-read-org', 'gh-scope-gist', 'gh-scope-workflow', 'gh-push-access'
$root = Join-Path ([IO.Path]::GetTempPath()) ('prerequisites tests ' + [guid]::NewGuid().ToString('N'))

function New-ApiResponse([string] $Scopes = 'gist, read:org, repo, workflow', [string] $Body = 'true',
    [string] $Status = '200 OK', [switch] $NoScopeHeader, [string] $ExtraHeader) {
    $lines = @("HTTP/2.0 $Status", 'Content-Type: application/json')
    if ($ExtraHeader) { $lines += $ExtraHeader }
    if (-not $NoScopeHeader) { $lines += "X-Oauth-Scopes: $Scopes" }
    return ($lines + '' + $Body) -join "`r`n"
}

# The stand-ins. Each entry: Out (text on stdout), Err, Exit, Before (batch lines run before the output).
function Get-DefaultTools {
    return @{
        git        = @{ Out = 'git version 2.51.0.windows.1' }
        dotnet     = @{ Out = '10.0.405 [C:\Program Files\dotnet\sdk]' }
        node       = @{ Out = 'v22.23.5' }
        pnpm       = @{ Out = '10.34.9' }
        powershell = @{ Out = "5.1.26100.1234`r`nRemoteSigned" }
        gh         = @{ Out = 'gh version 2.103.3 (2026-01-01)'; Api = @{ Out = (New-ApiResponse) } }
        pwsh       = @{ Out = 'PowerShell 7.5.4' }
    }
}

function Write-Response([string] $Stub, [string] $Name, [hashtable] $Response) {
    $lines = @()
    if ($Response.ContainsKey('Before')) { $lines += $Response.Before }
    if ($Response.ContainsKey('Out')) {
        [IO.File]::WriteAllText((Join-Path $Stub "$Name.out"), [string] $Response.Out)
        $lines += "type `"%~dp0$Name.out`""
    }
    if ($Response.ContainsKey('Err')) {
        [IO.File]::WriteAllText((Join-Path $Stub "$Name.err"), [string] $Response.Err)
        $lines += ">&2 type `"%~dp0$Name.err`""
    }
    $code = 0
    if ($Response.ContainsKey('Exit')) { $code = $Response.Exit }
    return $lines + "exit /b $code"
}

function Write-Stub([string] $Stub, [string] $Name, [hashtable] $Tool) {
    $variables = 'GH_DEBUG', 'DEBUG', 'GH_REFRESH_LOG_PATH', 'GH_FORCE_TTY', 'CLICOLOR_FORCE', 'COREPACK_ENABLE_NETWORK',
        'GH_PROMPT_DISABLED', 'GH_NO_UPDATE_NOTIFIER', 'GH_TELEMETRY', 'POWERSHELL_TELEMETRY_OPTOUT', 'PSExecutionPolicyPreference'
    $environment = ($variables | ForEach-Object { "$_=%$_%" }) -join '^|'
    $lines = @('@echo off',
        ">>`"%~dp0..\log.txt`" echo CALL^|$Name^|%*",
        ">>`"%~dp0..\log.txt`" echo ENV^|$Name^|CWD=%CD%^|$environment")
    if ($Tool.ContainsKey('Api')) {
        $lines += 'if "%~1"=="api" goto api'
        $lines += Write-Response $Stub $Name $Tool
        $lines += ':api'
        $lines += Write-Response $Stub "$Name-api" $Tool.Api
    }
    else { $lines += Write-Response $Stub $Name $Tool }
    Set-Content -LiteralPath (Join-Path $Stub "$Name.cmd") -Value $lines -Encoding ascii
}

# Builds a case folder. $Tools overrides a default; $null removes the tool. $Pins overrides a pin file; $null removes it.
function New-Case([hashtable] $Tools = @{}, [hashtable] $Pins = @{}) {
    $script:caseNumber++
    $folder = Join-Path $root "case $($script:caseNumber)"
    $repo = Join-Path $folder 'made up repo'
    $stub = Join-Path $folder 'stub tools'
    New-Item -ItemType Directory -Path (Join-Path $repo 'scripts'), $stub -Force | Out-Null
    if (Test-Path -LiteralPath $scriptPath) { Copy-Item -LiteralPath $scriptPath -Destination (Join-Path $repo 'scripts') }

    $files = @{
        'global.json'   = '{ "sdk": { "version": "10.0.405", "rollForward": "disable" } }'
        'package.json'  = '{ "packageManager": "pnpm@10.34.9" }'
        '.node-version' = '22.23.5'
    }
    foreach ($key in $Pins.Keys) { $files[$key] = $Pins[$key] }
    foreach ($key in $files.Keys) {
        if ($null -ne $files[$key]) { Set-Content -LiteralPath (Join-Path $repo $key) -Value $files[$key] -Encoding ascii }
    }

    $all = Get-DefaultTools
    foreach ($key in $Tools.Keys) { $all[$key] = $Tools[$key] }
    foreach ($key in $all.Keys) {
        if ($null -ne $all[$key]) { Write-Stub $stub $key $all[$key] }
    }
    return [pscustomobject]@{ Folder = $folder; Repo = $repo; Stub = $stub }
}

# Starts the check and waits for the process only: -Wait, or a captured call, would also wait for a stand-in that hangs.
function Invoke-Check($Case, [switch] $Json, [string] $HostPath = $windowsPowerShell, [hashtable] $Environment = @{}, [switch] $Constrained) {
    $script = Join-Path $Case.Repo 'scripts\check-prerequisites.ps1'
    $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$script`"")
    if ($Json) { $arguments += '-Json' }
    if ($Constrained) {
        # As under an application control policy, set from inside the session; a real policy is not tested.
        $switches = if ($Json) { ' -Json' } else { '' }
        $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command',
            "`"`$ExecutionContext.SessionState.LanguageMode = 'ConstrainedLanguage'; & '$script'$switches; exit `$LASTEXITCODE`"")
    }
    $stdout = Join-Path $Case.Folder 'stdout.txt'
    $stderr = Join-Path $Case.Folder 'stderr.txt'
    $saved = @{ PATH = $env:PATH }
    foreach ($key in $Environment.Keys) { $saved[$key] = [Environment]::GetEnvironmentVariable($key) }
    $watch = [Diagnostics.Stopwatch]::StartNew()
    try {
        foreach ($key in $Environment.Keys) { [Environment]::SetEnvironmentVariable($key, $Environment[$key]) }
        $env:PATH = $Case.Stub
        $process = Start-Process -FilePath $HostPath -ArgumentList $arguments -PassThru -NoNewWindow `
            -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    }
    finally {
        foreach ($key in $saved.Keys) { [Environment]::SetEnvironmentVariable($key, $saved[$key]) }
    }
    $null = $process.Handle # without it, ExitCode stays empty
    $ended = $process.WaitForExit(150000)
    Assert-That $ended "case $($script:caseNumber): the check did not end."
    $text = "$(Get-Content -LiteralPath $stdout -Raw)"
    $lines = @($text -split "`r?`n" | Where-Object { $_ -ne '' })
    $log = Join-Path $Case.Folder 'log.txt'
    return [pscustomobject]@{
        Exit    = $(if ($ended) { $process.ExitCode } else { -1 })
        Text    = $text
        Error   = "$(Get-Content -LiteralPath $stderr -Raw)"
        Lines   = $lines
        Last    = $(if ($lines.Count) { $lines[-1] } else { '' })
        Log     = @(if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log })
        Seconds = $watch.Elapsed.TotalSeconds
    }
}

function Get-Status($Result, [string] $Id) {
    foreach ($line in $Result.Lines) {
        if ($line -match "^(ok|missing|wrong version|unknown)\s+(required|optional)\s+$([regex]::Escape($Id))(\s|$)") { return $Matches[1] }
    }
    return $null
}

function Get-Ids($Result, [string] $Prefix) {
    foreach ($line in $Result.Lines) {
        if ($line.StartsWith("${Prefix}: ")) { return @($line.Substring($Prefix.Length + 2) -split ', ') }
    }
    return @()
}

function Assert-Result($Result, [string] $Name, [int] $Exit, [string] $Last) {
    Assert-That ($Result.Exit -eq $Exit) "${Name}: exit code $($Result.Exit), expected $Exit."
    Assert-That ($Result.Last -ceq $Last) "${Name}: last line '$($Result.Last)', expected '$Last'."
}

function Assert-NotChecked($Result, [string] $Name, [string[]] $Ids) {
    $listed = Get-Ids $Result 'not checked'
    foreach ($id in $Ids) { Assert-That ($listed -ccontains $id) "${Name}: $id is not on the 'not checked:' line." }
}

try {
    # T1 and T16: everything present; only the fixed commands run, outside the repository, which stays unchanged.
    $case = New-Case
    $before = @(Get-ChildItem -LiteralPath $case.Repo -Recurse -Force -File | ForEach-Object { "$($_.FullName)|$((Get-FileHash -LiteralPath $_.FullName).Hash)" })
    $r = Invoke-Check $case
    Assert-Result $r 'T1' 0 'ready'
    Assert-That (@(Get-Ids $r 'optional missing').Count -eq 0) 'T1: an optional missing: line.'
    Assert-That (((Get-Ids $r 'not checked') -join ', ') -ceq 'install, build') 'T1: not checked: is not exactly install, build.'
    Assert-That ($r.Error -eq '') 'T1: something on stderr.'
    foreach ($id in $allIds) { Assert-That ($null -ne (Get-Status $r $id)) "T1: no line for $id." }
    $commands = @($r.Log | Where-Object { $_.StartsWith('CALL|') } | ForEach-Object { $_.Substring(5).TrimEnd() } | Sort-Object)
    $expected = @(
        'dotnet|--list-sdks'
        'gh|--version'
        'gh|api --hostname github.com --include repos/qvotaxon/ai-session-stats --jq .permissions.push'
        'git|--version'
        'node|--version'
        'pnpm|--version'
        'powershell|-NoProfile -NonInteractive -Command "$PSVersionTable.PSVersion.ToString(); Get-ExecutionPolicy"'
        'pwsh|--version'
    ) | Sort-Object
    Assert-That (($commands -join "`n") -ceq ($expected -join "`n")) "T16: the commands run were:`n$($commands -join "`n")"
    foreach ($line in @($r.Log | Where-Object { $_.StartsWith('ENV|') })) {
        Assert-That ($line.Split('|')[2] -eq "CWD=$env:SystemRoot") "T16: a tool did not run in the Windows folder: $($line.Split('|')[1])."
    }
    $after = @(Get-ChildItem -LiteralPath $case.Repo -Recurse -Force -File | ForEach-Object { "$($_.FullName)|$((Get-FileHash -LiteralPath $_.FullName).Hash)" })
    Assert-That (($before -join "`n") -ceq ($after -join "`n")) 'T16: the repository folder changed.'

    # T2: each required tool absent.
    foreach ($pair in @(@('git', 'git'), @('dotnet', 'dotnet-sdk'), @('node', 'node'), @('pnpm', 'pnpm'), @('powershell', 'windows-powershell'), @('gh', 'gh'))) {
        $tool, $id = $pair
        $r = Invoke-Check (New-Case -Tools @{ $tool = $null })
        Assert-Result $r "T2 $tool" 1 "not ready: $id"
        Assert-That ((Get-Status $r $id) -ceq 'missing') "T2 ${tool}: $id is not missing."
        if ($tool -eq 'node') { Assert-NotChecked $r 'T2 node' 'node-version' }
        if ($tool -eq 'powershell') { Assert-NotChecked $r 'T2 powershell' 'execution-policy' }
        if ($tool -eq 'gh') { Assert-NotChecked $r 'T2 gh' (@('gh-auth') + $ghDependents) }
    }

    # T3: the SDK is the exact version.
    foreach ($row in @(
            @('', 'missing', 1),
            @('10.0.406 [C:\sdk]', 'wrong version', 1),
            @('10.0.405-preview.1 [C:\sdk]', 'wrong version', 1),
            @("10.0.405 [C:\sdk]`r`n10.0.406 [C:\sdk]", 'ok', 0))) {
        $output, $status, $exit = $row
        $r = Invoke-Check (New-Case -Tools @{ dotnet = @{ Out = $output } })
        Assert-That ($r.Exit -eq $exit -and (Get-Status $r 'dotnet-sdk') -ceq $status) "T3 '$output': exit $($r.Exit), $(Get-Status $r 'dotnet-sdk')."
    }
    $r = Invoke-Check (New-Case -Tools @{ dotnet = @{ Out = "10.0.301 [C:\sdk]`r`n9.0.999 [C:\sdk]" } })
    Assert-That ($r.Text -match 'found 10\.0\.301, expected 10\.0\.405') 'T3: found is not the highest SDK, compared as numbers.'

    # T4: another Node.js version only warns.
    foreach ($version in 'v22.23.6', 'v24.0.0') {
        $r = Invoke-Check (New-Case -Tools @{ node = @{ Out = $version } })
        Assert-Result $r "T4 $version" 0 'ready'
        Assert-That (((Get-Ids $r 'optional missing') -join ', ') -ceq 'node-version') "T4 ${version}: node-version is not on optional missing:."
    }

    # T5: pnpm.
    foreach ($row in @(@('9.15.9', 'wrong version', 1), @('10.0.0', 'ok', 0), @('12.18.0', 'ok', 0))) {
        $version, $status, $exit = $row
        $r = Invoke-Check (New-Case -Tools @{ pnpm = @{ Out = $version } })
        Assert-That ($r.Exit -eq $exit -and (Get-Status $r 'pnpm') -ceq $status) "T5 ${version}: exit $($r.Exit), $(Get-Status $r 'pnpm')."
    }
    $shim = @{ Before = 'rem "%~dp0\node_modules\corepack\dist\pnpm.js"'; Out = '1.0.0' }
    $r = Invoke-Check (New-Case -Tools @{ pnpm = $shim })
    Assert-Result $r 'T5 Corepack shim' 0 'ready'
    Assert-That (@($r.Log | Where-Object { $_.StartsWith('CALL|pnpm|') }).Count -eq 0) 'T5: the Corepack shim was started.'
    $case = New-Case -Pins @{ 'package.json' = '{ "packageManager": "pnpm@10.34.9+sha512.abc123" }' }
    Set-Content -LiteralPath (Join-Path $case.Stub 'pnpm') -Value '#!/bin/sh' -Encoding ascii
    Assert-Result (Invoke-Check $case) 'T5 suffix and a pnpm file without extension' 0 'ready'

    foreach ($response in @{ Out = '10.34.9' }, $shim) {
        $case = New-Case -Tools @{ pnpm = $response }
        Rename-Item -LiteralPath (Join-Path $case.Stub 'pnpm.cmd') -NewName 'pnpm.bat'
        $r = Invoke-Check $case
        Assert-Result $r 'T5 pnpm.bat' 0 'ready'
        Assert-That ((Get-Status $r 'pnpm') -ceq 'ok') "T5 pnpm.bat: pnpm is $(Get-Status $r 'pnpm')."
    }

    # T6: the policy of a new terminal, whatever the shell that starts the check has.
    foreach ($row in @(@('Restricted', 'missing', 1), @('AllSigned', 'missing', 1), @('RemoteSigned', 'ok', 0))) {
        $policy, $status, $exit = $row
        $r = Invoke-Check (New-Case -Tools @{ powershell = @{ Out = "5.1.26100.1`r`n$policy" } }) -Environment @{ PSExecutionPolicyPreference = 'Bypass' }
        Assert-That ($r.Exit -eq $exit -and (Get-Status $r 'execution-policy') -ceq $status) "T6 ${policy}: exit $($r.Exit), $(Get-Status $r 'execution-policy')."
        $seen = @($r.Log | Where-Object { $_.StartsWith('ENV|powershell|') })
        Assert-That ($seen.Count -eq 1 -and $seen[0].EndsWith('PSExecutionPolicyPreference=')) "T6 ${policy}: the probe inherited PSExecutionPolicyPreference."
    }

    # T7 and T8: the sign-in, the scopes and push access.
    $notSignedIn = @{
        'exit 4'            = @{ Exit = 4; Err = 'To get started, run gh auth login' }
        'HTTP 401'          = @{ Exit = 1; Out = (New-ApiResponse -Status '401 Unauthorized' -NoScopeHeader -Body '{}') }
        'anonymous'         = @{ Out = (New-ApiResponse -NoScopeHeader -Body '') }
        'anonymous, null'   = @{ Out = (New-ApiResponse -NoScopeHeader -Body 'null') }
    }
    foreach ($name in $notSignedIn.Keys) {
        $r = Invoke-Check (New-Case -Tools @{ gh = @{ Out = 'gh version 2.103.3'; Api = $notSignedIn[$name] } })
        Assert-Result $r "T7 $name" 1 'not ready: gh-auth'
        Assert-NotChecked $r "T7 $name" $ghDependents
    }
    $rows = @(
        @('network failure', @{ Exit = 1; Err = 'error connecting' }, 2, 'check could not complete'),
        @('no scope header', @{ Out = (New-ApiResponse -NoScopeHeader) }, 2, 'check could not complete'),
        @('empty scope header', @{ Out = (New-ApiResponse -Scopes '') }, 2, 'check could not complete'),
        @('no repo scope', @{ Out = (New-ApiResponse -Scopes 'gist, read:org, repo:status, workflow') }, 1, 'not ready: gh-scope-repo'),
        @('public_repo only', @{ Out = (New-ApiResponse -Scopes 'public_repo, read:org') }, 0, 'ready'),
        @('no read:org', @{ Out = (New-ApiResponse -Scopes 'repo, gist') }, 1, 'not ready: gh-scope-read-org'),
        @('admin:org', @{ Out = (New-ApiResponse -Scopes 'repo, admin:org') }, 0, 'ready'),
        @('accepted scopes only', @{ Out = (New-ApiResponse -Scopes 'read:org, gist' -ExtraHeader 'X-Accepted-Oauth-Scopes: repo') }, 1, 'not ready: gh-scope-repo'))
    foreach ($row in $rows) {
        $name, $api, $exit, $last = $row
        $r = Invoke-Check (New-Case -Tools @{ gh = @{ Out = 'gh version 2.103.3'; Api = $api } })
        Assert-Result $r "T7 $name" $exit $last
        if ($name -eq 'network failure') { Assert-NotChecked $r "T7 $name" (@('gh-auth') + $ghDependents) }
    }

    # T9: failed optional checks do not change the exit code.
    $api = @{ Out = (New-ApiResponse -Scopes 'repo, read:org' -Body 'false') }
    $r = Invoke-Check (New-Case -Tools @{ node = @{ Out = 'v24.0.0' }; pwsh = $null; gh = @{ Out = 'gh version 2.103.3'; Api = $api } })
    Assert-Result $r 'T9' 0 'ready'
    Assert-That (((Get-Ids $r 'optional missing') -join ', ') -ceq 'node-version, gh-scope-gist, gh-scope-workflow, gh-push-access, pwsh') 'T9: optional missing: does not name all five.'

    # T10: how unknown and definite failures combine.
    $r = Invoke-Check (New-Case -Tools @{ git = @{ Exit = 1 } })
    Assert-Result $r 'T10 required unknown' 2 'check could not complete'
    Assert-NotChecked $r 'T10 required unknown' 'git'
    $r = Invoke-Check (New-Case -Tools @{ git = @{ Exit = 1 }; node = $null })
    Assert-Result $r 'T10 unknown and missing' 1 'not ready: node'
    Assert-NotChecked $r 'T10 unknown and missing' 'git'
    $r = Invoke-Check (New-Case -Tools @{ pwsh = @{ Out = 'nonsense' } })
    Assert-Result $r 'T10 optional unknown' 0 'ready'
    Assert-NotChecked $r 'T10 optional unknown' 'pwsh'

    # T11: a tool that fails or prints nonsense.
    foreach ($row in @(
            @('git', 'git', @{ Out = 'nonsense' }),
            @('dotnet', 'dotnet-sdk', @{ Exit = 1; Out = '10.0.405 [C:\sdk]' }),
            @('dotnet', 'dotnet-sdk', @{ Out = 'nonsense' }),
            @('pnpm', 'pnpm', @{ Exit = 1; Err = 'error: CommandNotFound' }),
            @('powershell', 'windows-powershell', @{ Out = 'nonsense' }))) {
        $tool, $id, $response = $row
        $r = Invoke-Check (New-Case -Tools @{ $tool = $response })
        Assert-That ($r.Exit -eq 2 -and (Get-Status $r $id) -ceq 'unknown') "T11 ${tool}: exit $($r.Exit), $(Get-Status $r $id)."
    }

    # T12: pin files.
    $pinRows = @(
        @('no global.json', @{ 'global.json' = $null }, @{}, 2, 'dotnet-sdk'),
        @('malformed global.json', @{ 'global.json' = '{ nope' }, @{}, 2, 'dotnet-sdk'),
        @('no package.json', @{ 'package.json' = $null }, @{}, 2, 'pnpm'),
        @('malformed package.json', @{ 'package.json' = '{ nope' }, @{}, 2, 'pnpm'),
        @('rollForward', @{ 'global.json' = '{ "sdk": { "version": "10.0.405", "rollForward": "latestPatch" } }' }, @{ dotnet = @{ Out = '10.0.406 [C:\sdk]' } }, 2, 'dotnet-sdk'),
        @('no .node-version', @{ '.node-version' = $null }, @{}, 0, 'node-version'),
        @('malformed .node-version', @{ '.node-version' = 'lts/*' }, @{}, 0, 'node-version'))
    foreach ($row in $pinRows) {
        $name, $pins, $tools, $exit, $id = $row
        $r = Invoke-Check (New-Case -Pins $pins -Tools $tools)
        Assert-That ($r.Exit -eq $exit -and (Get-Status $r $id) -ceq 'unknown') "T12 ${name}: exit $($r.Exit), $(Get-Status $r $id)."
        Assert-NotChecked $r "T12 $name" $id
        Assert-That ($r.Text -notmatch '[A-Za-z]:\\|Exception' -and $r.Error -eq '') "T12 ${name}: a path or exception text."
    }

    $r = Invoke-Check (New-Case -Pins @{ 'package.json' = '{ nope' } -Tools @{ pnpm = $shim })
    Assert-That ($r.Exit -eq 2 -and (Get-Status $r 'pnpm') -ceq 'unknown') "T12 Corepack shim with a malformed pin: exit $($r.Exit), $(Get-Status $r 'pnpm')."

    # T13: JSON output.
    function Assert-Json($Result, [string] $Name, [int] $Exit, [string] $Summary) {
        Assert-That ($Result.Exit -eq $Exit) "${Name}: exit code $($Result.Exit), expected $Exit."
        try { $json = $Result.Text | ConvertFrom-Json } catch { Assert-That $false "${Name}: stdout is not one JSON value."; return }
        Assert-That ($Result.Text.TrimStart().StartsWith('{') -and $Result.Text.TrimEnd().EndsWith('}')) "${Name}: more than the object on stdout."
        Assert-That ($json.summary -ceq $Summary) "${Name}: summary '$($json.summary)', expected '$Summary'."
        Assert-That ((@($json.checks | ForEach-Object { $_.id }) -join ',') -ceq ($allIds -join ',')) "${Name}: not every id once, in order."
        foreach ($check in @($json.checks)) {
            Assert-That ((@($check.PSObject.Properties.Name) -join ',') -ceq 'id,required,status,found,expected') "${Name}: fields of $($check.id)."
        }
        return $json
    }
    $null = Assert-Json (Invoke-Check (New-Case) -Json) 'T13 ready' 0 'ready'
    $json = Assert-Json (Invoke-Check (New-Case -Tools @{ dotnet = @{ Out = '10.0.301 [C:\sdk]' } }) -Json) 'T13 not ready' 1 'not ready: dotnet-sdk'
    $sdk = @($json.checks | Where-Object { $_.id -eq 'dotnet-sdk' })[0]
    Assert-That ($sdk.required -eq $true -and $sdk.found -ceq '10.0.301' -and $sdk.expected -ceq '10.0.405') 'T13: values of dotnet-sdk.'
    $null = Assert-Json (Invoke-Check (New-Case -Pins @{ 'global.json' = '{ nope' }) -Json) 'T13 malformed pin' 2 'check could not complete'

    # T17: an unusable module path, and the wrong PowerShell.
    Assert-Result (Invoke-Check (New-Case) -Environment @{ PSModulePath = 'Z:\nothing here' }) 'T17 module path' 0 'ready'
    if ($pwsh) {
        $r = Invoke-Check (New-Case) -HostPath $pwsh
        Assert-Result $r 'T17 pwsh' 2 'check could not complete'
        Assert-That ($r.Lines[0] -match 'powershell -NoProfile -ExecutionPolicy Bypass -File scripts/check-prerequisites\.ps1') 'T17: the right command is not the first line.'
        Assert-NotChecked $r 'T17 pwsh' $allIds
        Assert-That ($r.Log.Count -eq 0) 'T17: a tool ran under the wrong host.'
        $json = Assert-Json (Invoke-Check (New-Case) -Json -HostPath $pwsh) 'T13 wrong host' 2 'check could not complete'
        Assert-That (@($json.checks | Where-Object { $_.status -ne 'unknown' -or $null -ne $_.found }).Count -eq 0) 'T13: the wrong host must report every check as unknown.'
    }

    # T20: constrained language mode ends early, without a PowerShell error and without the path of the script.
    foreach ($asJson in $false, $true) {
        $r = Invoke-Check (New-Case) -Constrained -Json:$asJson
        if ($asJson) { $null = Assert-Json $r 'T20 json' 2 'check could not complete' }
        else {
            Assert-Result $r 'T20' 2 'check could not complete'
            Assert-NotChecked $r 'T20' $allIds
            foreach ($id in $allIds) { Assert-That ((Get-Status $r $id) -ceq 'unknown') "T20: $id is not unknown." }
        }
        Assert-That ($r.Error -eq '' -and ($r.Text + $r.Error) -notmatch '[A-Za-z]:\\') "T20 json=${asJson}: an error or a path."
        Assert-That ($r.Log.Count -eq 0) "T20 json=${asJson}: a tool ran."
    }

    if ($pwsh) {
        $r = Invoke-Check (New-Case) -Constrained -HostPath $pwsh
        Assert-Result $r 'T20 pwsh' 2 'check could not complete'
        Assert-That ($r.Lines[0] -match 'powershell -NoProfile -ExecutionPolicy Bypass -File scripts/check-prerequisites\.ps1') 'T20: constrained pwsh does not name the right command first.'
    }

    # T15: nothing a tool prints reaches the output, in either form.
    $token = 'ghp' + '_' + ('a1' * 18)
    $leak = "$token made-up-login C:\Users\made-up-login\secret"
    $noisy = @{}
    foreach ($name in 'git', 'dotnet', 'node', 'pnpm', 'powershell', 'pwsh') {
        $noisy[$name] = @{ Out = (Get-DefaultTools)[$name].Out + "`r`n$leak"; Err = $leak }
    }
    $noisy['gh'] = @{ Out = "gh version 2.103.3`r`n$leak"; Err = $leak; Api = @{
            Out = (New-ApiResponse -Scopes 'repo, read:org, delete_repo' -ExtraHeader "X-Made-Up: $leak"); Err = $leak } }
    foreach ($asJson in $false, $true) {
        $r = Invoke-Check (New-Case -Tools $noisy) -Json:$asJson
        Assert-That ($r.Exit -eq 0) "T15 json=${asJson}: exit code $($r.Exit), expected 0."
        if ($asJson) { Assert-That ($r.Text -match '"summary":\s+"ready"') 'T15: the noisy JSON run is not ready.' }
        else { Assert-That ($r.Last -ceq 'ready') "T15: the noisy run ends '$($r.Last)', not 'ready'." }
        Assert-That ($r.Text -ne '' -and ($r.Text + $r.Error) -notmatch 'ghp_|made-up|delete_repo|[A-Za-z]:\\') "T15 json=${asJson}: a tool's output leaked."
    }

    # T19: what the tools see, and gh first.
    $r = Invoke-Check (New-Case) -Environment @{ GH_DEBUG = 'api'; DEBUG = '1'; GH_REFRESH_LOG_PATH = 'refresh.log'
        GH_FORCE_TTY = '1'; CLICOLOR_FORCE = '1'; GH_TELEMETRY = 'log' }
    $values = 'GH_DEBUG=|DEBUG=|GH_REFRESH_LOG_PATH=|GH_FORCE_TTY=|CLICOLOR_FORCE=|COREPACK_ENABLE_NETWORK=0|GH_PROMPT_DISABLED=1|GH_NO_UPDATE_NOTIFIER=1|GH_TELEMETRY=false|POWERSHELL_TELEMETRY_OPTOUT=1|'
    $seen = @($r.Log | Where-Object { $_.StartsWith('ENV|') })
    Assert-That ($seen.Count -eq 8) "T19: $($seen.Count) tool runs logged."
    foreach ($line in $seen) { Assert-That ($line.Contains("|$values")) "T19: wrong environment for $($line.Split('|')[1])." }
    Assert-That ($seen.Count -ge 2 -and $seen[0].StartsWith('ENV|gh|') -and $seen[1].StartsWith('ENV|gh|')) 'T19: the gh commands did not run first.'

    # T18: tools that do not answer in time are reported and left running.
    $hang = { param($count) "`"$ping`" -n $count $global:MockPingAddress >nul" }
    $r = Invoke-Check (New-Case -Tools @{
            gh   = @{ Out = 'gh version 2.103.3'; Api = @{ Before = (& $hang 201) } }
            git  = @{ Before = (& $hang 202) }
            node = @{ Before = "start `"`" /b `"$ping`" -n 203 $global:MockPingAddress"; Out = 'v22.23.5' }
        })
    Assert-Result $r 'T18' 2 'check could not complete'
    foreach ($id in 'git', 'node', 'gh-auth') { Assert-That ((Get-Status $r $id) -ceq 'unknown') "T18: $id is not unknown." }
    Assert-That ($r.Seconds -lt 120) "T18: the check took $([int] $r.Seconds) seconds."
    # The parent of each ping is the stand-in's cmd.exe, the process the check started. A ping survives when only its
    # parent is killed, so both have to be alive.
    $running = @(Get-MockPing)
    foreach ($count in 201, 202) {
        $pings = @($running | Where-Object { $_.CommandLine -like "* -n $count *" })
        Assert-That ($pings.Count -eq 1) "T18: the ping -n $count of the stand-in does not run."
        $parent = if ($pings.Count -eq 1) { Get-Process -Id $pings[0].ParentProcessId -ErrorAction SilentlyContinue }
        Assert-That ($parent -and -not $parent.HasExited -and $parent.ProcessName -eq 'cmd') "T18: the stand-in with ping -n $count was stopped."
    }
}
finally {
    $null = Stop-MockPing
    # A stand-in's cmd.exe ends shortly after its ping; until then it can hold a file.
    foreach ($attempt in 1..20) {
        Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
        if (-not (Test-Path -LiteralPath $root)) { break }
        Start-Sleep -Milliseconds 500
    }
}
Assert-NoMockPing 'check-prerequisites tests'

if ($script:failures.Count -gt 0) {
    Write-Host "$($script:failures.Count) assertion(s) failed."
    exit 1
}
Write-Host 'All prerequisites check tests passed.'
exit 0
