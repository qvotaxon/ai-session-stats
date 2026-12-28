# Stops unless a file that another job handed over has the SHA-256 that job gave as its output (#824). An empty value
# stops too, so a missing output can never let a file through.
#
# Runs in Windows PowerShell 5.1 and 7. Workflow logs are public, so a message names a file and never its folder.
param(
  # The file. A pattern with wildcards is allowed when it matches exactly one file.
  [Parameter(Mandatory = $true)][string] $Path,
  [Parameter(Mandatory = $true)][AllowEmptyString()][string] $Sha256
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$name = Split-Path -Leaf $Path
if ($Sha256 -notmatch '\A[0-9A-Fa-f]{64}\z') { throw "The expected SHA-256 of $name is empty or not 64 hexadecimal characters." }
$files = @(Resolve-Path -Path $Path -ErrorAction SilentlyContinue |
    ForEach-Object { $_.ProviderPath } |
    Where-Object { Test-Path -LiteralPath $_ -PathType Leaf })
if ($files.Count -eq 0) { throw "$name does not exist." }
if ($files.Count -gt 1) { throw "$name matches more than one file." }

# Not Get-FileHash: its module does not load in Windows PowerShell started from PowerShell 7 (#452).
$hasher = [Security.Cryptography.SHA256]::Create()
$stream = [IO.File]::OpenRead($files[0])
try {
  $actual = [BitConverter]::ToString($hasher.ComputeHash($stream)).Replace('-', '')
} finally {
  $stream.Dispose()
  $hasher.Dispose()
}
if ($actual -ne $Sha256) { throw "$name differs from the expected SHA-256." }
Write-Host "$name has the expected SHA-256."
