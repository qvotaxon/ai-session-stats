#Requires -Version 7.2
# Downloads, checks and installs SimplySign Desktop on a GitHub runner (#823). Anything other than the pinned file of
# the pinned publisher stops before the installation.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot 'signing-common.ps1')

$SimplySignVersion = '9.4.3.90'
$SimplySignUrl = "https://files.certum.eu/software/SimplySignDesktop/Windows/$SimplySignVersion/SimplySignDesktop-$SimplySignVersion-64-bit-en.msi"
$SimplySignSha256 = 'CE2B38EF0124A574BC08E5558726099CAAC79A7C58B8D3D712F629371FE1BCB7'
$SimplySignPublisher = 'Asseco Data Systems S.A.'

# No login window of its own, nothing remembered, and the certificate leaves the store on disconnect.
$SimplySignSettings = [ordered]@{
  UnregisterCertificatesOnDisconnect = 1
  ForgetPINinCSPonDisconnect         = 1
  ShowLoginDialogOnStart             = 0
  ShowLoginDialogOnAppRequest        = 0
  RememberLastUserName               = 0
  Autostart                          = 0
  LangID                             = 9
}

function Get-InstallerFile([string] $Url, [string] $File) {
  for ($try = 1; ; $try++) {
    try {
      Invoke-WebRequest -Uri $Url -OutFile $File -TimeoutSec 240
      return
    } catch {
      if ($try -ge 3) { Stop-Signing 'download-failed' }
      Start-Sleep -Seconds (10 * $try)
    }
  }
}

function Get-InstallerSignature([string] $File) {
  $signature = Get-AuthenticodeSignature -LiteralPath $File
  $publisher = ''
  if ($signature.SignerCertificate) {
    $publisher = $signature.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false)
  }
  return [pscustomobject]@{ Status = "$($signature.Status)"; Publisher = $publisher }
}

# Installs silently without a restart and returns the exit code.
function Start-Installer([string] $File) {
  $process = Start-Process -FilePath 'msiexec.exe' -ArgumentList '/i', "`"$File`"", '/quiet', '/norestart', 'ALLUSERS=1', 'REBOOT=ReallySuppress' -PassThru
  # Reading Handle keeps the exit code available after the process has ended.
  $null = $process.Handle
  if (-not $process.WaitForExit(600000)) {
    $process.Kill()
    Stop-Signing 'install-failed'
  }
  return $process.ExitCode
}

function Test-Installed {
  return Test-Path -LiteralPath (Get-SimplySignPath)
}

function Set-Setting([string] $Path, [string] $Name, [int] $Value) {
  if (-not (Test-Path -Path $Path)) { $null = New-Item -Path $Path -Force }
  Set-ItemProperty -Path $Path -Name $Name -Value $Value -Type DWord
}

function Install-SimplySign([string] $Work, [string] $Sha256, [string] $RegistryPath) {
  if (Test-Installed) { Stop-Signing 'already-installed' }
  $msi = Join-Path $Work 'simplysign.msi'
  Get-InstallerFile $SimplySignUrl $msi
  if ((Get-FileHash -LiteralPath $msi -Algorithm SHA256).Hash -ne $Sha256) { Stop-Signing 'wrong-hash' }
  # The end date of the certificate is not checked: the signature is timestamped and stays valid after it.
  $signature = Get-InstallerSignature $msi
  if ($signature.Status -ne 'Valid' -or $signature.Publisher -cne $SimplySignPublisher) { Stop-Signing 'wrong-publisher' }
  if ((Start-Installer $msi) -notin 0, 3010) { Stop-Signing 'install-failed' }
  if (-not (Test-Installed)) { Stop-Signing 'install-failed' }
  # Before the first start of the program.
  foreach ($name in $SimplySignSettings.Keys) { Set-Setting $RegistryPath $name $SimplySignSettings[$name] }
}

# The tests load the functions only.
if ($MyInvocation.InvocationName -eq '.') { return }

try {
  $null = Get-JobToken
  Assert-Runner
  Install-SimplySign -Work $env:RUNNER_TEMP -Sha256 $SimplySignSha256 -RegistryPath 'HKCU:\Software\Certum\SimplySign'
  Write-Host 'SimplySign Desktop installed, hash and publisher checked: yes'
} catch {
  Write-Host "reason: $(Get-Reason $_)"
  exit 1
}
exit 0
