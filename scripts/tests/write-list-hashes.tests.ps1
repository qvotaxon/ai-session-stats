# Tests tools/signing/write-list-hashes.ps1 (#824): the SHA-256 of the list of files to sign and of the thumbprint file
# go to the outputs of the step. All files are small and made up, except in the case that reads the checked-in ones.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$script = Join-Path $root 'tools\signing\write-list-hashes.ps1'
$work = Join-Path ([IO.Path]::GetTempPath()) ('write-list-hashes-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work
$savedOutput = $env:GITHUB_OUTPUT

function Assert($condition, $message) { if (-not $condition) { throw $message } }

# Computed here and not by the script under test.
function Get-Expected([string] $File) {
  $hasher = [Security.Cryptography.SHA256]::Create()
  try {
    return ([BitConverter]::ToString($hasher.ComputeHash([IO.File]::ReadAllBytes($File)))).Replace('-', '').ToLowerInvariant()
  } finally {
    $hasher.Dispose()
  }
}

# The message of the error the script stopped with, or nothing.
function Get-Failure([hashtable] $Parameters) {
  try {
    $null = & $script @Parameters
  } catch {
    return $_.Exception.Message
  }
  return $null
}

try {
  $list = Join-Path $work 'list.json'
  $thumbprint = Join-Path $work 'thumbprint.txt'
  [IO.File]::WriteAllText($list, "[`n  { ""path"": ""app/Example.dll"", ""maker"": ""ours"" }`n]`n")
  [IO.File]::WriteAllText($thumbprint, ('A' * 40) + "`n")

  # An earlier line of the same step must stay.
  $env:GITHUB_OUTPUT = Join-Path $work 'output.txt'
  [IO.File]::WriteAllText($env:GITHUB_OUTPUT, "earlier=1`n")
  $null = & $script -ListPath $list -ThumbprintPath $thumbprint
  $lines = @(Get-Content -LiteralPath $env:GITHUB_OUTPUT)
  Assert ($lines.Count -eq 3) "Expected three lines in the output file, got $($lines.Count)."
  Assert ($lines[0] -ceq 'earlier=1') 'An earlier line of the output file is gone.'
  Assert ($lines[1] -ceq "list-sha256=$(Get-Expected $list)") "Wrong line for the list: $($lines[1])"
  Assert ($lines[2] -ceq "signer-sha256=$(Get-Expected $thumbprint)") "Wrong line for the thumbprint file: $($lines[2])"
  Write-Host 'PASS: both hashes are added to the outputs'

  # Without parameters: the checked-in files next to the script, as the workflow calls it.
  $env:GITHUB_OUTPUT = Join-Path $work 'output-checked-in.txt'
  [IO.File]::WriteAllText($env:GITHUB_OUTPUT, '')
  $null = & $script
  $lines = @(Get-Content -LiteralPath $env:GITHUB_OUTPUT)
  $listHash = Get-Expected (Join-Path $root 'tools\signing\unsigned-files.json')
  $signerHash = Get-Expected (Join-Path $root 'tools\signing\certificate-thumbprint.txt')
  Assert ($lines.Count -eq 2) "Expected two lines in the output file, got $($lines.Count)."
  # The first line of a file may start with a byte order mark in Windows PowerShell; reading it takes it off.
  Assert ($lines[0] -ceq "list-sha256=$listHash") "Wrong line for the checked-in list: $($lines[0])"
  Assert ($lines[1] -ceq "signer-sha256=$signerHash") "Wrong line for the checked-in thumbprint file: $($lines[1])"
  Write-Host 'PASS: without parameters the checked-in files are read'

  $env:GITHUB_OUTPUT = Join-Path $work 'output-missing.txt'
  $missing = Join-Path $work 'absent.json'
  $failure = Get-Failure @{ ListPath = $missing; ThumbprintPath = $thumbprint }
  Assert ($failure -ceq 'The file absent.json does not exist.') "Missing list: got '$failure'."
  $failure = Get-Failure @{ ListPath = $list; ThumbprintPath = (Join-Path $work 'absent.txt') }
  Assert ($failure -ceq 'The file absent.txt does not exist.') "Missing thumbprint file: got '$failure'."
  Assert (-not (Test-Path -LiteralPath $env:GITHUB_OUTPUT)) 'Something was written although a file is missing.'
  Write-Host 'PASS: a missing file stops the step before anything is written'

  $env:GITHUB_OUTPUT = ''
  $failure = Get-Failure @{ ListPath = $list; ThumbprintPath = $thumbprint }
  Assert ($failure -ceq 'GITHUB_OUTPUT is not set.') "No output file: got '$failure'."
  Write-Host 'PASS: without an output file the step stops'
} finally {
  $env:GITHUB_OUTPUT = $savedOutput
  Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host 'All write-list-hashes tests passed.'
exit 0
