# Tests tools/signing/install-simplysign.ps1 (#823) with fakes: nothing is downloaded, installed or started, and nothing
# is written to the registry.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
# The script under test needs PowerShell 7.
if ($PSVersionTable.PSEdition -eq 'Desktop') { & pwsh -NoProfile -File $PSCommandPath; exit $LASTEXITCODE }

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
. (Join-Path $root 'tools\signing\install-simplysign.ps1')

function Assert($condition, $message) { if (-not $condition) { throw $message } }
$work = Join-Path ([IO.Path]::GetTempPath()) ('install-simplysign-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work

$script:calls = [System.Collections.Generic.List[string]]::new()
$fakeBytes = [Text.Encoding]::ASCII.GetBytes('made-up installer')
$fakeHash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($fakeBytes))
$good = @{ Status = 'Valid'; Publisher = 'Asseco Data Systems S.A.' }

function Get-InstallerFile([string] $Url, [string] $File) { $script:calls.Add("download $Url"); [IO.File]::WriteAllBytes($File, $fakeBytes) }
function Get-InstallerSignature([string] $File) { [pscustomobject] $script:signature }
function Start-Installer([string] $File) { $script:calls.Add('msiexec'); $script:installed = $script:installs; $script:exitCode }
function Test-Installed { $script:installed }
function Set-Setting([string] $Path, [string] $Name, [int] $Value) { $script:calls.Add("set $Path $Name=$Value") }

function Invoke-Case([hashtable] $Signature = $good, [string] $Hash = $fakeHash, [int] $ExitCode = 0, [bool] $Before = $false, [bool] $Installs = $true) {
  $script:calls.Clear()
  $script:signature = $Signature
  $script:exitCode = $ExitCode
  $script:installed = $Before
  $script:installs = $Installs
  try { Install-SimplySign -Work $work -Sha256 $Hash -RegistryPath 'HKCU:\Software\Made\Up'; '' } catch { Get-Reason $_ }
}

try {
  Assert ($SimplySignSha256 -ceq 'CE2B38EF0124A574BC08E5558726099CAAC79A7C58B8D3D712F629371FE1BCB7') 'The pinned hash differs.'
  Assert ($SimplySignUrl -ceq 'https://files.certum.eu/software/SimplySignDesktop/Windows/9.4.3.90/SimplySignDesktop-9.4.3.90-64-bit-en.msi') 'The pinned address differs.'

  Assert ((Invoke-Case -Hash ('0' * 64)) -ceq 'wrong-hash') 'Another hash did not stop.'
  Assert ($script:calls -notcontains 'msiexec') 'Another hash reached the installation.'
  Assert ((Invoke-Case -Signature @{ Status = 'Valid'; Publisher = 'Someone Else' }) -ceq 'wrong-publisher') 'Another publisher did not stop.'
  Assert ($script:calls -notcontains 'msiexec') 'Another publisher reached the installation.'
  Assert ((Invoke-Case -Signature @{ Status = 'HashMismatch'; Publisher = 'Asseco Data Systems S.A.' }) -ceq 'wrong-publisher') 'A signature that is not valid did not stop.'

  Assert ((Invoke-Case -Before $true) -ceq 'already-installed') 'An installed program did not stop.'
  Assert ($script:calls.Count -eq 0) 'An installed program was downloaded again.'
  Assert ((Invoke-Case -ExitCode 1603) -ceq 'install-failed') 'A failed installation did not stop.'
  Assert ((Invoke-Case -Installs $false) -ceq 'install-failed') 'A missing program did not stop.'

  foreach ($code in 0, 3010) { Assert ((Invoke-Case -ExitCode $code) -ceq '') "Exit code $code stopped." }
  $set = @($script:calls | Where-Object { $_ -like 'set *' } | Sort-Object)
  $expected = @(
    'Autostart=0', 'ForgetPINinCSPonDisconnect=1', 'LangID=9', 'RememberLastUserName=0', 'ShowLoginDialogOnAppRequest=0',
    'ShowLoginDialogOnStart=0', 'UnregisterCertificatesOnDisconnect=1') | ForEach-Object { "set HKCU:\Software\Made\Up $_" }
  Assert (($set -join '|') -ceq (($expected | Sort-Object) -join '|')) "Other settings: $($set -join ', ')"
  Write-Host 'install-simplysign tests passed.'
} finally {
  Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
