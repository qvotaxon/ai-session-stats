<#
.SYNOPSIS
  Tests scripts/start-session-insights.ps1, the forwarder to SessionInsights.exe (issue 531, ADR-0028).
.DESCRIPTION
  Plain script with a local Assert, like the other PowerShell tests here. Two parts:
    - The structure. A forwarder is the one place where the structure of a script is the property: it must forward,
      wait and return the exit code, and do nothing else. So its parsed body (AST) is pinned.
    - The behaviour, under Windows PowerShell 5.1 (the host of every shortcut an earlier Setup registered). The test
      compiles a small GUI-subsystem executable with Add-Type (built into 5.1, so no package and no committed binary),
      puts it next to a copy of the script as SessionInsights.exe, and shows that the script waits for it, returns its
      exit code and passes the arguments verbatim. PowerShell's call operator does not wait for a GUI-subsystem
      executable by itself, so "waits" is runtime behaviour that the script text cannot prove.
#>
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$shimPath = Join-Path $root 'scripts/start-session-insights.ps1'

$script:failures = New-Object System.Collections.Generic.List[string]

function Assert-That([bool] $Condition, [string] $Message) {
    if (-not $Condition) {
        $script:failures.Add($Message)
        Write-Host "FAIL: $Message"
    }
}

# --- Structure: the forwarder forwards, waits, returns the exit code and does nothing else ----------------------------
$tokens = $null
$errors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($shimPath, [ref]$tokens, [ref]$errors)
if ($errors.Count) { throw ($errors | Out-String) }
$text = Get-Content -LiteralPath $shimPath -Raw

Assert-That ($null -eq $ast.ParamBlock) 'The forwarder declares no parameters: every argument is forwarded as it came.'
$statements = @($ast.EndBlock.Statements)
Assert-That ($statements.Count -eq 4) "The forwarder has exactly four statements (found $($statements.Count)): the exe path, the move out of the install folder, the call and the exit."
Assert-That ($null -eq $ast.BeginBlock -and $null -eq $ast.ProcessBlock -and $null -eq $ast.DynamicParamBlock) 'The forwarder has only an end block.'

$commands = @($ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.CommandAst] }, $true))
$commandNames = @($commands | ForEach-Object { $_.GetCommandName() })
Assert-That (($commandNames | Where-Object { $_ -eq 'Join-Path' }).Count -eq 1) 'The forwarder calls Join-Path once, for the exe next to it.'
Assert-That (($commandNames | Where-Object { $_ -eq 'Out-Null' }).Count -eq 1) 'The forwarder pipes the call to Out-Null once, which is what makes it wait for a GUI-subsystem exe.'
$invocations = @($commands | Where-Object { $null -eq $_.GetCommandName() })
Assert-That ($invocations.Count -eq 1) 'The forwarder has exactly one call by the call operator.'
if ($invocations.Count -eq 1) {
    $invocation = $invocations[0]
    Assert-That ($invocation.InvocationOperator -eq [System.Management.Automation.Language.TokenKind]::Ampersand) 'The call uses the call operator.'
    $elements = @($invocation.CommandElements)
    Assert-That ($elements.Count -eq 2) 'The call has the exe and one more element, the splatted arguments.'
    if ($elements.Count -eq 2) {
        Assert-That ($elements[0].Extent.Text -ceq '$exe') 'The call runs the exe path variable.'
        Assert-That ($elements[1].Extent.Text -ceq '@args') 'The call forwards every argument as it came (@args).'
    }
}
$allowed = @('Join-Path', 'Out-Null')
$others = @($commandNames | Where-Object { $_ -and ($_ -notin $allowed) })
Assert-That ($others.Count -eq 0) "The forwarder runs no other command (found: $($others -join ', '))."
Assert-That ($text -cmatch "Join-Path \`$PSScriptRoot 'SessionInsights\.exe'") 'The forwarder starts SessionInsights.exe in its own folder.'
Assert-That ($text -cmatch '(?m)^exit \$LASTEXITCODE\s*$') 'The forwarder ends by returning the exit code of the exe.'
Assert-That ($text -cmatch '\[System\.IO\.Directory\]::SetCurrentDirectory\(\[System\.IO\.Path\]::GetTempPath\(\)\)') 'The forwarder moves its working directory out of the install folder before it waits.'
foreach ($forbidden in 'ExecutionPolicy', 'Start-Process', 'Get-ScheduledTask', 'Start-ScheduledTask', 'Invoke-WebRequest', 'Get-NetTCPConnection', 'token', 'Process]::Start') {
    Assert-That ($text -notmatch [regex]::Escape($forbidden)) "The forwarder holds none of the old launcher logic: no '$forbidden'."
}

# --- Behaviour under Windows PowerShell 5.1 ----------------------------------------------------------------------------
$ps51 = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
if ($env:OS -ne 'Windows_NT' -or -not (Test-Path -LiteralPath $ps51)) {
    Write-Host 'Skipped the behavioural part: Windows PowerShell 5.1 is not here.'
} else {
    $work = Join-Path ([System.IO.Path]::GetTempPath()) ('si-shim-' + [guid]::NewGuid().ToString('N'))
    $app = Join-Path $work 'app'
    New-Item -ItemType Directory -Path $app -Force | Out-Null
    $originalLocation = Get-Location
    try {
        # The stub: records its arguments, sleeps, marks that it finished, exits with a given code. Its settings come
        # from environment variables, so the arguments it records are exactly the ones the forwarder passed.
        $source = @'
using System;
using System.IO;
using System.Threading;

public static class Stub
{
    public static int Main(string[] args)
    {
        File.WriteAllLines(Environment.GetEnvironmentVariable("STUB_RECORD"), args);
        Thread.Sleep(int.Parse(Environment.GetEnvironmentVariable("STUB_SLEEP_MS")));
        File.WriteAllText(Environment.GetEnvironmentVariable("STUB_DONE"), "done");
        return int.Parse(Environment.GetEnvironmentVariable("STUB_EXIT"));
    }
}
'@
        $sourcePath = Join-Path $work 'stub.cs'
        $stubPath = Join-Path $app 'SessionInsights.exe'
        [System.IO.File]::WriteAllText($sourcePath, $source)
        # Compiled by Windows PowerShell 5.1 itself, whatever host runs this test.
        $compile = "Add-Type -TypeDefinition ([System.IO.File]::ReadAllText('$sourcePath')) -OutputType WindowsApplication -OutputAssembly '$stubPath'"
        & $ps51 -NoProfile -Command $compile
        Assert-That ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $stubPath)) 'Add-Type builds a stub executable under Windows PowerShell 5.1.'

        if (Test-Path -LiteralPath $stubPath) {
            # Subsystem 2 is Windows GUI: the case where the call operator does not wait.
            $bytes = [System.IO.File]::ReadAllBytes($stubPath)
            $peOffset = [System.BitConverter]::ToInt32($bytes, 0x3C)
            $subsystem = [System.BitConverter]::ToUInt16($bytes, $peOffset + 0x5C)
            Assert-That ($subsystem -eq 2) "The stub is a GUI-subsystem executable (subsystem $subsystem)."

            $shim = Join-Path $app 'start-session-insights.ps1'
            Copy-Item -LiteralPath $shimPath -Destination $shim
            $record = Join-Path $work 'record.txt'
            $done = Join-Path $work 'done.txt'
            $env:STUB_RECORD = $record
            $env:STUB_DONE = $done

            $cases = @(
                @{ Name = 'a stub that sleeps and exits 37'; Sleep = 1500; Exit = 37; Arguments = @('-Port', '5180', 'two words', '--verbs', 'x') },
                @{ Name = 'a stub that exits 0 with no arguments'; Sleep = 300; Exit = 0; Arguments = @() }
            )
            foreach ($case in $cases) {
                Remove-Item -LiteralPath $record, $done -ErrorAction SilentlyContinue
                $env:STUB_SLEEP_MS = [string] $case.Sleep
                $env:STUB_EXIT = [string] $case.Exit
                # The working directory is the install folder, as for a shortcut with a working folder.
                Set-Location -LiteralPath $app
                $watch = [System.Diagnostics.Stopwatch]::StartNew()
                & $ps51 -NoProfile -File $shim @($case.Arguments)
                $code = $LASTEXITCODE
                $watch.Stop()
                Assert-That (Test-Path -LiteralPath $done) "$($case.Name): the forwarder returned only after the stub finished."
                Assert-That ($watch.ElapsedMilliseconds -ge $case.Sleep) "$($case.Name): the forwarder took at least the stub's sleep ($($watch.ElapsedMilliseconds) ms)."
                Assert-That ($code -eq $case.Exit) "$($case.Name): the forwarder returned the stub's exit code (got $code)."
                $recorded = @()
                if (Test-Path -LiteralPath $record) { $recorded = @([System.IO.File]::ReadAllLines($record)) }
                Assert-That (($recorded -join '|') -ceq ($case.Arguments -join '|')) "$($case.Name): the arguments arrived verbatim (got '$($recorded -join '|')')."
            }

            # The host process leaves the install folder: the shell would otherwise keep the updater from moving it.
            Remove-Item -LiteralPath $record, $done -ErrorAction SilentlyContinue
            $env:STUB_SLEEP_MS = '100'
            $env:STUB_EXIT = '0'
            Set-Location -LiteralPath $app
            $directory = & $ps51 -NoProfile -Command "& '$shim'; [System.Environment]::CurrentDirectory"
            $directoryText = [string] ($directory | Select-Object -Last 1)
            Assert-That (-not $directoryText.StartsWith($app, [System.StringComparison]::OrdinalIgnoreCase) -and $directoryText.Length -gt 0) "The forwarder's host no longer works inside the install folder (now '$directoryText')."
        }
    } finally {
        Set-Location -LiteralPath $originalLocation
        foreach ($name in 'STUB_RECORD', 'STUB_DONE', 'STUB_SLEEP_MS', 'STUB_EXIT') { Remove-Item "Env:$name" -ErrorAction SilentlyContinue }
        Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
    }
}

if ($script:failures.Count -gt 0) {
    Write-Host "Start shim tests failed: $($script:failures.Count) assertion(s)."
    exit 1
}

Write-Host 'Start shim tests passed.'
