# Installs Inno Setup under RUNNER_TEMP\InnoSetup on a runner (#822). The one place that holds its version and SHA-256.
# Runs in Windows PowerShell 5.1.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$version = '6.6.1'
$sha256 = 'd243ce440c02705530699554fb9612b9b2bd7a2a90629cdb7f41e66f5faeb91f'

if (-not $env:RUNNER_TEMP) { throw 'RUNNER_TEMP is not set.' }

# Windows PowerShell 5.1 draws a progress bar that makes a download very slow, and may not offer TLS 1.2 by itself.
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

$setup = Join-Path $env:RUNNER_TEMP "innosetup-$version.exe"
Invoke-WebRequest -Uri "https://github.com/jrsoftware/issrc/releases/download/is-$($version.Replace('.', '_'))/innosetup-$version.exe" -OutFile $setup -UseBasicParsing

# .NET instead of Get-FileHash, which a Windows PowerShell started from PowerShell 7 does not have (#452).
$hasher = [Security.Cryptography.SHA256]::Create()
$stream = [IO.File]::OpenRead($setup)
try {
  $actual = [BitConverter]::ToString($hasher.ComputeHash($stream)).Replace('-', '')
} finally {
  $stream.Dispose()
  $hasher.Dispose()
}
if ($actual -ne $sha256) { throw 'Inno Setup checksum mismatch.' }

$directory = Join-Path $env:RUNNER_TEMP 'InnoSetup'
$process = Start-Process $setup -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /DIR=`"$directory`"" -Wait -PassThru
if ($process.ExitCode -ne 0) { throw "Inno Setup installation failed: $($process.ExitCode)." }
