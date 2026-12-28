# What the signing scripts (#823) share: their own words for a reason to stop, the form of the message with a code and
# its key file, the one way to run a program without showing its output, and the logout.
#
# Workflow logs are public. A script prints only fixed words, yes or no, numbers and its own reasons. Never the address,
# the code, a name in a certificate, a window title, the output of a program or the text of an unexpected error.
# Plain ASCII, and readable by Windows PowerShell 5.1, because send-code.ps1 also runs there.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$MessageWord = 'signingcode'
$KeyFileName = 'signing-keys.json'

function Stop-Signing([string] $Reason) {
  throw "signing:$Reason"
}

# Our own word, or the line number of an unexpected error. Never the text of another error.
function Get-Reason($ErrorRecord) {
  if ("$($ErrorRecord.Exception.Message)" -cmatch '\Asigning:([a-z0-9-]+)\z') { return $Matches[1] }
  return "unexpected-error-line-$($ErrorRecord.InvocationInfo.ScriptLineNumber)"
}

# The token of the job, read once and taken out of the environment, so that no program started later inherits it.
function Get-JobToken {
  $token = $env:GH_TOKEN
  Remove-Item -Path Env:GH_TOKEN, Env:GITHUB_TOKEN -ErrorAction SilentlyContinue
  return $token
}

function Assert-Runner {
  if ($env:GITHUB_ACTIONS -cne 'true') { Stop-Signing 'not-on-a-runner' }
}

function Assert-NoDebug([string] $RunnerDebug, [string] $StepDebug) {
  if ($RunnerDebug -eq '1' -or $StepDebug -eq 'true') { Stop-Signing 'debug-logging-on' }
}

# 40 hexadecimal characters that are not all zeros.
function Test-Thumbprint([string] $Text) {
  return $Text -match '\A[0-9A-Fa-f]{40}\z' -and $Text -notmatch '\A0{40}\z'
}

function Get-KeyName([string] $RunId, [string] $Attempt, [int] $Number) {
  return "session-insights-signing-$RunId-$Attempt-$Number"
}

function Get-MessageRefName([string] $RunId, [string] $Attempt, [int] $Number) {
  return "refs/signing/$RunId-$Attempt-$Number"
}

# The lines of the message: first word, run id, attempt, number, random value, code, valid-until.
function New-CodeMessage([string] $RunId, [string] $Attempt, [int] $Number, [string] $Random, [string] $Code, [long] $ValidUntil) {
  return (@($MessageWord, $RunId, $Attempt, "$Number", $Random, $Code, "$ValidUntil") -join "`n")
}

# The code and its valid-until, only when the text is exactly the message for this run, attempt, number and random value.
function Read-CodeMessage([string] $Text, [string] $RunId, [string] $Attempt, [int] $Number, [string] $Random) {
  $parts = $Text.Split("`n")
  if ($parts.Count -ne 7 -or $parts[0] -cne $MessageWord -or $parts[1] -cne $RunId -or $parts[2] -cne $Attempt -or
    $parts[3] -cne "$Number" -or $parts[4] -cne $Random -or $parts[5] -cnotmatch '\A[0-9]{6}\z' -or
    $parts[6] -cnotmatch '\A[0-9]{10}\z') {
    Stop-Signing 'message-wrong'
  }
  return New-Object psobject -Property @{ Code = $parts[5]; ValidUntil = [long] $parts[6] }
}

# RSA-OAEP with SHA-256, with the public key only.
function Protect-Message([string] $Modulus, [string] $Exponent, [string] $Text) {
  $parameters = New-Object System.Security.Cryptography.RSAParameters
  $parameters.Modulus = [Convert]::FromBase64String($Modulus)
  $parameters.Exponent = [Convert]::FromBase64String($Exponent)
  $rsa = New-Object System.Security.Cryptography.RSACng
  try {
    $rsa.ImportParameters($parameters)
    return [Convert]::ToBase64String($rsa.Encrypt([Text.Encoding]::UTF8.GetBytes($Text), [Security.Cryptography.RSAEncryptionPadding]::OaepSHA256))
  } finally {
    $rsa.Dispose()
  }
}

# Decrypts with the kept key and deletes it, also when that fails: a key is used once.
function Unprotect-WithKey([string] $KeyName, [string] $Base64) {
  $key = [Security.Cryptography.CngKey]::Open($KeyName)
  try {
    $rsa = New-Object System.Security.Cryptography.RSACng -ArgumentList $key
    $plain = $rsa.Decrypt([Convert]::FromBase64String($Base64.Trim()), [Security.Cryptography.RSAEncryptionPadding]::OaepSHA256)
    return [Text.Encoding]::UTF8.GetString($plain)
  } catch {
    Stop-Signing 'message-unreadable'
  } finally {
    $key.Delete()
  }
}

# Runs a program, takes its output without showing it, and stops it with its child programs after the limit.
# $Watch, when given, gets the process id twice a second while the program runs, and once after it.
# Needs PowerShell 7.
function Invoke-Guarded([string] $File, [string[]] $Arguments, [double] $LimitSeconds, [scriptblock] $Watch) {
  $start = New-Object System.Diagnostics.ProcessStartInfo -ArgumentList $File
  foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
  $start.UseShellExecute = $false
  $start.CreateNoWindow = $true
  $start.RedirectStandardInput = $true
  $start.RedirectStandardOutput = $true
  $start.RedirectStandardError = $true
  $process = [Diagnostics.Process]::Start($start)
  $process.StandardInput.Close()
  $output = $process.StandardOutput.ReadToEndAsync()
  $errors = $process.StandardError.ReadToEndAsync()
  $clock = [Diagnostics.Stopwatch]::StartNew()
  $timedOut = $false
  while (-not $process.WaitForExit(500)) {
    if ($Watch) { & $Watch $process.Id }
    if ($clock.Elapsed.TotalSeconds -ge $LimitSeconds) {
      $timedOut = $true
      break
    }
  }
  # A program that ends within half a second is never looked at in the loop.
  if ($Watch) { & $Watch $process.Id }
  if ($timedOut) {
    $process.Kill($true)
    $null = $process.WaitForExit(10000)
  } else {
    $null = $output.Wait(5000)
    $null = $errors.Wait(5000)
  }
  $code = if ($timedOut) { $null } else { $process.ExitCode }
  return New-Object psobject -Property @{ TimedOut = $timedOut; ExitCode = $code }
}

# The certificates of the user's store, which is opened on every call, because a drive view can be cached.
function Get-StoreCertificate {
  $store = New-Object System.Security.Cryptography.X509Certificates.X509Store -ArgumentList 'My', 'CurrentUser'
  try {
    $store.Open('ReadOnly')
    return @($store.Certificates)
  } finally {
    $store.Close()
  }
}

function Test-CertificatePresent([string] $Thumbprint) {
  return @(Get-StoreCertificate | Where-Object { $_.Thumbprint -eq $Thumbprint }).Count -gt 0
}

# Code signing certificates of Certum with a private key.
function Get-CertumThumbprint {
  foreach ($certificate in @(Get-StoreCertificate)) {
    $usages = @($certificate.Extensions |
        Where-Object { $_ -is [Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension] } |
        ForEach-Object { $_.EnhancedKeyUsages } | ForEach-Object { $_.Value })
    if ($usages -contains '1.3.6.1.5.5.7.3.3' -and $certificate.Issuer -match 'Certum' -and $certificate.HasPrivateKey) {
      $certificate.Thumbprint
    }
  }
}

function Get-SimplySignPath {
  return Join-Path "$env:ProgramFiles" 'Certum\SimplySign Desktop\SimplySignDesktop.exe'
}

# Asks the program to close, then stops it if it still runs.
function Stop-SimplySign {
  $exe = Get-SimplySignPath
  if (-not (Get-Process -Name 'SimplySignDesktop' -ErrorAction SilentlyContinue)) { return }
  try {
    $close = Start-Process -FilePath $exe -ArgumentList '/close' -PassThru
    $null = $close.WaitForExit(15000)
    Start-Sleep -Seconds 3
  } catch {
    # The forced stop follows.
    $null = $_
  }
  Get-Process -Name 'SimplySignDesktop' -ErrorAction SilentlyContinue | Stop-Process -Force
  Start-Sleep -Seconds 2
}

# Logs out and says whether the certificate has left the store. A failing logout never skips the look at the store.
function Test-GoneAfterLogout([string] $Thumbprint) {
  try { Stop-SimplySign } catch { $null = $_ }
  try {
    return @(Get-CertumThumbprint).Count -eq 0 -and -not (Test-CertificatePresent $Thumbprint)
  } catch {
    return $false
  }
}
