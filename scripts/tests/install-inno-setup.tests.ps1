# Tests scripts/installer/install-inno-setup.ps1 (#822). The download and the start of the installer are replaced by
# functions of this script, which hide the cmdlets for the script under test: nothing is downloaded or run.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'use-windows-powershell-modules.ps1')

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$install = Join-Path $root 'scripts\installer\install-inno-setup.ps1'
$work = Join-Path ([IO.Path]::GetTempPath()) ('install-inno-setup-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work

function Assert($condition, $message) { if (-not $condition) { throw $message } }

# A table, because "$script:" in a function means the scope of whichever script calls it.
$seen = @{ Requested = @(); Started = 0 }
function Invoke-WebRequest {
  param($Uri, $OutFile, [switch] $UseBasicParsing)
  $seen.Requested += "$Uri"
  [IO.File]::WriteAllText($OutFile, 'not Inno Setup')
}
function Start-Process {
  $seen.Started++
  throw 'The installer must not start.'
}

$savedTemp = $env:RUNNER_TEMP
try {
  $env:RUNNER_TEMP = $work
  $refusal = ''
  try { & $install } catch { $refusal = $_.Exception.Message }
  Assert ($refusal -eq 'Inno Setup checksum mismatch.') "A download with another SHA-256 was not refused for that: '$refusal'"
  Assert ($seen.Started -eq 0) 'The installer was started although its checksum does not match.'
  Assert ($seen.Requested.Count -eq 1 -and $seen.Requested[0] -ceq 'https://github.com/jrsoftware/issrc/releases/download/is-6_6_1/innosetup-6.6.1.exe') 'Another address was downloaded.'
  Write-Host 'PASS: a download with another SHA-256 is refused before anything starts.'

  # The pin is the one that package-release.yml has today.
  $text = [IO.File]::ReadAllText($install)
  Assert ($text.Contains('d243ce440c02705530699554fb9612b9b2bd7a2a90629cdb7f41e66f5faeb91f')) 'The pinned SHA-256 changed.'

  $env:RUNNER_TEMP = ''
  $refusal = ''
  try { & $install } catch { $refusal = $_.Exception.Message }
  Assert ($refusal -eq 'RUNNER_TEMP is not set.') "Without RUNNER_TEMP the script did not refuse: '$refusal'"
  Write-Host 'PASS: without RUNNER_TEMP nothing is done.'
} finally {
  $env:RUNNER_TEMP = $savedTemp
  Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host 'All Inno Setup installation tests passed.'
