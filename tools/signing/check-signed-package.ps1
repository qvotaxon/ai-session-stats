# Checks that a signed package is the built package plus signatures (#822). Each file on unsigned-files.json equals the
# built file apart from one signature of the expected certificate (check-signed-file.ps1), every other file is byte for
# byte the built one, no file or folder is extra or missing, and the signed uninstaller equals the built one apart from
# its signature. Reports every problem at once and throws.
#
# Runs in Windows PowerShell 5.1. Workflow logs are public, so nothing here prints the name in a certificate.
param(
  # The folder with the package as it was built, and the folder with the signed one.
  [Parameter(Mandatory = $true)][string] $BuiltPath,
  [Parameter(Mandatory = $true)][string] $SignedPath,
  # The uninstaller file that the compiler wrote, and the same file signed.
  [Parameter(Mandatory = $true)][string] $BuiltUninstallerPath,
  [Parameter(Mandatory = $true)][string] $SignedUninstallerPath,
  # For the tests; without it the checked-in list next to this script.
  [string] $ListPath,
  # For the tests; without it the checked-in file next to this script.
  [string] $ThumbprintPath
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$checkFile = Join-Path $PSScriptRoot 'check-signed-file.ps1'
if (-not $ListPath) { $ListPath = Join-Path $PSScriptRoot 'unsigned-files.json' }
if (-not $ThumbprintPath) { $ThumbprintPath = Join-Path $PSScriptRoot 'certificate-thumbprint.txt' }
$thumbprint = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $ThumbprintPath).ProviderPath).Trim()
if ($thumbprint -notmatch '\A[0-9A-Fa-f]{40}\z') {
  throw "The thumbprint file $(Split-Path -Leaf $ThumbprintPath) does not hold 40 hexadecimal characters."
}

$json = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $ListPath).ProviderPath)
# Assigned before the loop: Windows PowerShell hands a JSON array on as one object.
$parsed = ConvertFrom-Json -InputObject $json
# Ordinal: paths that differ only in case are different paths here.
$listed = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
foreach ($entry in $parsed) { $null = $listed.Add([string] $entry.path) }
if ($listed.Count -eq 0) { throw 'The list of files to sign is empty.' }

# Relative path with forward slashes to full path, hidden files and folders included. A folder ends in '/'.
function Get-Tree([string] $Path) {
  $folder = (Resolve-Path -LiteralPath $Path).ProviderPath.TrimEnd('\')
  $tree = New-Object 'System.Collections.Generic.Dictionary[string,string]' ([StringComparer]::Ordinal)
  foreach ($directory in [IO.Directory]::GetDirectories($folder, '*', [IO.SearchOption]::AllDirectories)) {
    $tree.Add($directory.Substring($folder.Length + 1).Replace('\', '/') + '/', $directory)
  }
  foreach ($file in [IO.Directory]::GetFiles($folder, '*', [IO.SearchOption]::AllDirectories)) {
    $tree.Add($file.Substring($folder.Length + 1).Replace('\', '/'), $file)
  }
  return , $tree
}

function Get-Sha256([string] $File) {
  $hasher = [Security.Cryptography.SHA256]::Create()
  $stream = [IO.File]::OpenRead($File)
  try {
    return [BitConverter]::ToString($hasher.ComputeHash($stream))
  } finally {
    $stream.Dispose()
    $hasher.Dispose()
  }
}

$built = Get-Tree $BuiltPath
$signed = Get-Tree $SignedPath
$problems = New-Object System.Collections.ArrayList

$names = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
foreach ($name in $built.Keys) { $null = $names.Add($name) }
foreach ($name in $signed.Keys) { $null = $names.Add($name) }
foreach ($name in $listed) { $null = $names.Add($name) }
$sorted = [string[]] @($names)
[Array]::Sort($sorted, [StringComparer]::Ordinal)

$checked = 0
foreach ($name in $sorted) {
  $inBuilt = $built.ContainsKey($name)
  $inSigned = $signed.ContainsKey($name)
  if (-not $inBuilt -and -not $inSigned) {
    $null = $problems.Add("${name}: is on the list but in neither package.")
  } elseif (-not $inSigned) {
    $null = $problems.Add("${name}: is missing from the signed package.")
  } elseif (-not $inBuilt) {
    $null = $problems.Add("${name}: is extra in the signed package.")
  } elseif ($name.EndsWith('/')) {
    continue
  } elseif ($listed.Contains($name)) {
    try {
      & $checkFile -BuiltPath $built[$name] -SignedPath $signed[$name] -ExpectedThumbprint $thumbprint
      $checked++
    } catch {
      $null = $problems.Add("${name}: $($_.Exception.Message)")
    }
  } elseif ((Get-Sha256 $built[$name]) -cne (Get-Sha256 $signed[$name])) {
    $null = $problems.Add("${name}: differs from the built file, and it is not on the list of files to sign.")
  }
}

try {
  & $checkFile -BuiltPath $BuiltUninstallerPath -SignedPath $SignedUninstallerPath -ExpectedThumbprint $thumbprint
} catch {
  $null = $problems.Add("The uninstaller: $($_.Exception.Message)")
}

if ($problems.Count -gt 0) {
  throw "The signed package is not the built package with signatures ($($problems.Count) problem(s)):`n- $($problems -join "`n- ")"
}
Write-Host "The signed package is the built package: $checked signed files and the uninstaller, every other file byte for byte."
