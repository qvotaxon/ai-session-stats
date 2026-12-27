#Requires -Version 7.2
# Runs after the signing, also after a failure (#823): logs out again and deletes the keys of this run and attempt that
# are left. It goes on after a part that fails, and fails at the end if anything is left.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'signing-common.ps1')

function Test-SigningKey([string] $Name) {
  return [Security.Cryptography.CngKey]::Exists($Name)
}

function Remove-SigningKey([string] $Name) {
  [Security.Cryptography.CngKey]::Open($Name).Delete()
}

function Invoke-CleanUp([string] $RunId, [string] $Attempt, [string] $ThumbprintPath) {
  $failed = New-Object System.Collections.Generic.List[string]
  $Thumbprint = ''
  try {
    $Thumbprint = "$(Get-Content -LiteralPath $ThumbprintPath -Raw)".Trim()
  } catch {
    $failed.Add('thumbprint')
  }
  if (-not (Test-GoneAfterLogout $Thumbprint)) { $failed.Add('certificate') }
  foreach ($number in 1..3) {
    $name = Get-KeyName $RunId $Attempt $number
    try {
      if (Test-SigningKey $name) { Remove-SigningKey $name }
      if (Test-SigningKey $name) { $failed.Add("key $number") }
    } catch {
      $failed.Add("key $number")
    }
  }
  foreach ($part in $failed) { Write-Host "clean-up failed for: $part" }
  if ($failed.Count) { Stop-Signing 'clean-up-failed' }
  Write-Host 'logged out and keys deleted: yes'
}

# The tests load the functions only.
if ($MyInvocation.InvocationName -eq '.') { return }

try {
  $null = Get-JobToken
  Assert-Runner
  Invoke-CleanUp -RunId $env:GITHUB_RUN_ID -Attempt $env:GITHUB_RUN_ATTEMPT -ThumbprintPath (Join-Path $PSScriptRoot 'certificate-thumbprint.txt')
} catch {
  Write-Host "reason: $(Get-Reason $_)"
  exit 1
}
exit 0
