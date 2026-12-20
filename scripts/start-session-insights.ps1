<#
.SYNOPSIS
  Forwards to SessionInsights.exe in this folder: same arguments, waits for it, returns its exit code.
.DESCRIPTION
  Kept permanently (ADR-0028) for Start Menu entries and post-install runs that an earlier Setup registered: they still
  start this script, and the launcher itself is SessionInsights.exe. The script only forwards. The exe is a GUI-subsystem
  program, which PowerShell does not wait for unless its output goes through a pipe, so the call ends in Out-Null.
  The working directory moves out of the install folder first, because a process working inside it keeps the updater
  from moving it.
#>
$exe = Join-Path $PSScriptRoot 'SessionInsights.exe'
[System.IO.Directory]::SetCurrentDirectory([System.IO.Path]::GetTempPath())
& $exe @args | Out-Null
exit $LASTEXITCODE
