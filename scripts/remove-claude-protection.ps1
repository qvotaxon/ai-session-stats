<#
.SYNOPSIS
  Removes the deny rules that the "Protect Claude Code settings" opt-in added, as part of an uninstall.
.DESCRIPTION
  Runs `SessionInsights.Web.exe --remove-claude-protection`, so the tested server code does the work: it removes exactly
  the rules the app adds from the user's own Claude Code settings file, keeps everything else, and writes nothing if the
  file cannot be read or is not valid JSON. This script must run while the exe still exists, and never stops the uninstall:
  it always exits 0, and logs the outcome (an exit code and a path-free message) to the uninstall log in the data folder.
  It also writes one line to the pipeline, ClaudeProtectionRemoval=ok or ClaudeProtectionRemoval=failed, from which
  uninstall-task.ps1 decides whether to tell the user (#453).
  uninstall-task.ps1 calls it unless it got -KeepClaudeProtection, which every caller that is not an uninstall passes.
#>
[CmdletBinding()]
param(
    [string] $InstallPath = (Join-Path $env:LOCALAPPDATA 'SessionInsights\app'),
    [string] $ExePath,
    [string] $LogPath
)

$ErrorActionPreference = 'Continue'
if (-not $ExePath) { $ExePath = Join-Path $InstallPath 'SessionInsights.Web.exe' }
if (-not $LogPath) { $LogPath = Join-Path (Split-Path -Parent $InstallPath) 'uninstall.log' }

function Write-RemovalLog([string] $Message) {
    try { Add-Content -LiteralPath $LogPath -Value ('{0:u} {1}' -f (Get-Date), $Message) -ErrorAction Stop } catch { }
}

if (-not (Test-Path -LiteralPath $ExePath -PathType Leaf)) {
    Write-RemovalLog 'Claude Code deny rules: skipped, the server executable is not there.'
    'ClaudeProtectionRemoval=failed'
    exit 0
}

try {
    $lines = @(& $ExePath '--remove-claude-protection' 2>&1 | ForEach-Object { "$_" })
    $code = $LASTEXITCODE
    # Only the known exit codes carry a message written by the app, which never names a path; anything else is logged as a code only.
    $detail = if ($code -ge 0 -and $code -le 3 -and $lines.Count -gt 0) { " $($lines[0])" } else { '' }
    Write-RemovalLog "Claude Code deny rules: exit code $code.$detail"
    if ($code -eq 0) { 'ClaudeProtectionRemoval=ok' } else { 'ClaudeProtectionRemoval=failed' }
}
catch {
    Write-RemovalLog "Claude Code deny rules: the removal could not be started ($($_.Exception.GetType().Name))."
    'ClaudeProtectionRemoval=failed'
}
exit 0
