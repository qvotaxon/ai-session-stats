# Adds the SHA-256 of the list of files to sign and of the thumbprint file to the outputs of the step (#824), so that a
# later job can see that it reads the same files.
#
# Runs in Windows PowerShell 5.1 and 7. Workflow logs are public, so a message names a file and never its folder.
param(
  # For the tests; without it the checked-in list next to this script.
  [string] $ListPath,
  # For the tests; without it the checked-in file next to this script.
  [string] $ThumbprintPath
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not $ListPath) { $ListPath = Join-Path $PSScriptRoot 'unsigned-files.json' }
if (-not $ThumbprintPath) { $ThumbprintPath = Join-Path $PSScriptRoot 'certificate-thumbprint.txt' }
if (-not $env:GITHUB_OUTPUT) { throw 'GITHUB_OUTPUT is not set.' }

# Not Get-FileHash: its module does not load in Windows PowerShell started from PowerShell 7 (#452).
function Get-Sha256([string] $File) {
  if (-not (Test-Path -LiteralPath $File -PathType Leaf)) { throw "The file $(Split-Path -Leaf $File) does not exist." }
  $hasher = [Security.Cryptography.SHA256]::Create()
  $stream = [IO.File]::OpenRead((Resolve-Path -LiteralPath $File).ProviderPath)
  try {
    return [BitConverter]::ToString($hasher.ComputeHash($stream)).Replace('-', '').ToLowerInvariant()
  } finally {
    $stream.Dispose()
    $hasher.Dispose()
  }
}

# Both are read before the first line is written.
$lines = @("list-sha256=$(Get-Sha256 $ListPath)", "signer-sha256=$(Get-Sha256 $ThumbprintPath)")
$lines | Out-File -FilePath $env:GITHUB_OUTPUT -Append -Encoding utf8
