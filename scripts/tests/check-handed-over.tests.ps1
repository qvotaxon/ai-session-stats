# Tests tools/signing/check-handed-over.ps1 (#824): a file that one job hands to another is used only when its SHA-256
# is the one the first job gave as its output. All files are small and made up.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$script = Join-Path $root 'tools\signing\check-handed-over.ps1'
$work = Join-Path ([IO.Path]::GetTempPath()) ('check-handed-over-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work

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
function Get-Failure([string] $Path, [string] $Sha256) {
  try {
    $null = & $script -Path $Path -Sha256 $Sha256
  } catch {
    return $_.Exception.Message
  }
  return $null
}

try {
  $file = Join-Path $work 'handed.tar'
  [IO.File]::WriteAllText($file, 'made-up content')
  $hash = Get-Expected $file

  $failure = Get-Failure $file $hash
  Assert ($null -eq $failure) "The right hash: got '$failure'."
  $failure = Get-Failure $file $hash.ToUpperInvariant()
  Assert ($null -eq $failure) "The right hash in capitals: got '$failure'."
  Write-Host 'PASS: the expected file passes'

  $bad = 'The expected SHA-256 of handed.tar is empty or not 64 hexadecimal characters.'
  foreach ($value in @('', ' ', $hash.Substring(1), ($hash + '0'), ('g' * 64), "$hash`n")) {
    $failure = Get-Failure $file $value
    Assert ($failure -ceq $bad) "A malformed value of $($value.Length) characters: got '$failure'."
  }
  Write-Host 'PASS: an empty or malformed value stops'

  $failure = Get-Failure $file ('0' * 64)
  Assert ($failure -ceq 'handed.tar differs from the expected SHA-256.') "Another hash: got '$failure'."
  Write-Host 'PASS: another hash stops'

  $failure = Get-Failure (Join-Path $work 'absent.tar') $hash
  Assert ($failure -ceq 'absent.tar does not exist.') "A missing file: got '$failure'."
  # A folder is no file, also when it holds exactly one that would pass.
  $folder = Join-Path $work 'folder'
  $null = New-Item -ItemType Directory -Path $folder
  Copy-Item -LiteralPath $file -Destination $folder
  $failure = Get-Failure $folder $hash
  Assert ($failure -ceq 'folder does not exist.') "A folder: got '$failure'."
  Write-Host 'PASS: a missing file or a folder stops'

  # The name of the uninstaller file is not known in advance, so a pattern is allowed when it matches one file.
  $uninstallers = Join-Path $work 'uninstaller'
  $null = New-Item -ItemType Directory -Path $uninstallers
  Copy-Item -LiteralPath $file -Destination (Join-Path $uninstallers 'uninst-1.e32')
  $pattern = Join-Path $uninstallers 'uninst-*.e32'
  $failure = Get-Failure $pattern $hash
  Assert ($null -eq $failure) "A pattern with one file: got '$failure'."
  Copy-Item -LiteralPath $file -Destination (Join-Path $uninstallers 'uninst-2.e32')
  $failure = Get-Failure $pattern $hash
  Assert ($failure -ceq 'uninst-*.e32 matches more than one file.') "A pattern with two files: got '$failure'."
  Write-Host 'PASS: a pattern must match exactly one file'
} finally {
  Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host 'All check-handed-over tests passed.'
exit 0
