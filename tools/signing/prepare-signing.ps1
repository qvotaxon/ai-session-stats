#Requires -Version 7.2
# The first of the signing scripts of the job (#823), called twice because an installation stands in between.
#   Guard  Stops unless the owner started the run, debug logging is off, the thumbprint is real and the files that
#          run or decide during the signing have the expected SHA-256.
#   Keys   Three keys, one for each possible code, and one file with their public halves for the artifact.
param(
  [string] $Step,
  [string] $BuildSetupSha256,
  [string] $InstallerScriptSha256,
  [string] $ListSha256,
  [string] $ThumbprintSha256
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'signing-common.ps1')

$Owner = 'qvotaxon'

# $Expected: full path of each file to its SHA-256.
function Invoke-Guard([string] $Actor, [string] $Starter, [string] $RunnerDebug, [string] $StepDebug, [string] $ThumbprintPath, [hashtable] $Expected) {
  # The first started the run, the second started this attempt of it.
  if ($Actor -cne $Owner -or $Starter -cne $Owner) { Stop-Signing 'not-the-owner' }
  Assert-NoDebug $RunnerDebug $StepDebug
  if (-not (Test-Path -LiteralPath $ThumbprintPath -PathType Leaf) -or -not (Test-Thumbprint "$(Get-Content -LiteralPath $ThumbprintPath -Raw)".Trim())) {
    Stop-Signing 'thumbprint-missing'
  }
  foreach ($path in $Expected.Keys) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $Expected[$path]) {
      Stop-Signing 'file-differs'
    }
  }
}

# The files that run or decide during the signing, each with its expected SHA-256.
function Get-GuardFiles([string] $Root, [string] $BuildSetupSha256, [string] $InstallerScriptSha256, [string] $ListSha256, [string] $ThumbprintSha256) {
  return @{
    (Join-Path $Root 'scripts\installer\build-setup.ps1')          = $BuildSetupSha256
    (Join-Path $Root 'scripts\installer\SessionInsights.iss')      = $InstallerScriptSha256
    (Join-Path $Root 'tools\signing\unsigned-files.json')          = $ListSha256
    (Join-Path $Root 'tools\signing\certificate-thumbprint.txt') = $ThumbprintSha256
  }
}

function New-SigningKeys([string] $RunId, [string] $Attempt, [string] $Commit, [string] $Folder) {
  if ($RunId -cnotmatch '\A[0-9]+\z' -or $Attempt -cnotmatch '\A[0-9]+\z' -or $Commit -cnotmatch '\A[0-9a-f]{40}\z') { Stop-Signing 'run-unknown' }
  $null = New-Item -ItemType Directory -Force -Path $Folder
  $keys = foreach ($number in 1..3) {
    # A named key, because it is read by a later step. It cannot be exported.
    $options = [Security.Cryptography.CngKeyCreationParameters]::new()
    $options.ExportPolicy = [Security.Cryptography.CngExportPolicies]::None
    $options.Parameters.Add([Security.Cryptography.CngProperty]::new(
        'Length', [BitConverter]::GetBytes(3072), [Security.Cryptography.CngPropertyOptions]::None))
    $key = [Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::Rsa, (Get-KeyName $RunId $Attempt $number), $options)
    try {
      $public = [Security.Cryptography.RSACng]::new($key).ExportParameters($false)
      [ordered]@{ modulus = [Convert]::ToBase64String($public.Modulus); exponent = [Convert]::ToBase64String($public.Exponent) }
    } finally {
      $key.Dispose()
    }
  }
  [ordered]@{
    run     = $RunId
    attempt = $Attempt
    commit  = $Commit
    random  = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(16))
    keys    = @($keys)
  } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $Folder $KeyFileName)
}

# The tests load the functions only.
if ($MyInvocation.InvocationName -eq '.') { return }

try {
  $null = Get-JobToken
  Assert-Runner
  $root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
  switch ($Step) {
    'Guard' {
      $thumbprintFile = Join-Path $PSScriptRoot 'certificate-thumbprint.txt'
      Invoke-Guard -Actor $env:GITHUB_ACTOR -Starter $env:GITHUB_TRIGGERING_ACTOR -RunnerDebug $env:RUNNER_DEBUG `
        -StepDebug $env:ACTIONS_STEP_DEBUG -ThumbprintPath $thumbprintFile `
        -Expected (Get-GuardFiles $root $BuildSetupSha256 $InstallerScriptSha256 $ListSha256 $ThumbprintSha256)
      Write-Host 'guard passed: yes'
    }
    'Keys' {
      Assert-NoDebug $env:RUNNER_DEBUG $env:ACTIONS_STEP_DEBUG
      New-SigningKeys -RunId $env:GITHUB_RUN_ID -Attempt $env:GITHUB_RUN_ATTEMPT -Commit $env:GITHUB_SHA -Folder (Join-Path $env:RUNNER_TEMP 'signing-keys')
      Write-Host 'keys made: 3'
    }
    default { Stop-Signing 'step-unknown' }
  }
} catch {
  Write-Host "reason: $(Get-Reason $_)"
  exit 1
}
exit 0
