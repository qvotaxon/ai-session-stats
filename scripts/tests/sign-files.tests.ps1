# Tests tools/signing/sign-files.ps1 (#715), first against a stand-in for signtool, then against the real one.
#
# The second part is the trial: can a signature made outside signtool be put into a file when signtool sees only the
# public certificate? The test makes a throwaway self-signed certificate whose private key exists only in memory, and
# signs the digest itself, the way a signing service receives only a hash. Nothing is added to a certificate store and
# nothing has to be trusted. It needs signtool (Windows SDK) and the .NET SDK. With CI=true a missing signtool is a
# failure; elsewhere the trial is skipped and says so.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'use-windows-powershell-modules.ps1')

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$signFiles = Join-Path $root 'tools\signing\sign-files.ps1'
$work = Join-Path ([IO.Path]::GetTempPath()) ('sign-files-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work

function Assert($condition, $message) { if (-not $condition) { throw $message } }

# The message of the error that sign-files.ps1 throws, or nothing when it succeeds.
function Get-SignError([hashtable] $Arguments) {
  try { & $signFiles @Arguments | Out-Null } catch { return $_.Exception.Message }
  return $null
}

function New-TestFile([string] $Path, [string] $Text = 'x') {
  $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Path)
  [IO.File]::WriteAllText($Path, $Text)
  return $Path
}

try {
  # ---- the script itself, against a stand-in that logs its arguments and returns the exit codes it is told to ----

  $stub = Join-Path $work 'stub\signtool.cmd'
  $log = Join-Path $work 'stub\calls.log'
  $null = New-TestFile $stub (@(
      '@echo off'
      'echo %*>>"%STUB_LOG%"'
      'if "%1"=="timestamp" exit /b %STUB_TIMESTAMP%'
      'if "%1"=="verify" exit /b %STUB_VERIFY%'
      'exit /b %STUB_SIGN%') -join "`r`n")
  $env:STUB_LOG = $log
  function Reset-Stub([int] $Sign = 0, [int] $Timestamp = 0, [int] $Verify = 0) {
    $env:STUB_SIGN = $Sign; $env:STUB_TIMESTAMP = $Timestamp; $env:STUB_VERIFY = $Verify
    if (Test-Path $log) { Remove-Item $log }
  }
  function Get-StubCalls { if (Test-Path $log) { return @(Get-Content $log) } return @() }

  $one = New-TestFile (Join-Path $work 'in\one.exe')
  $two = New-TestFile (Join-Path $work 'in\two.dll')
  $certificate = New-TestFile (Join-Path $work 'in\public.cer')
  $digests = Join-Path $work 'digests'
  $base = @{ SignToolPath = $stub; DigestDirectory = $digests; CertificatePath = $certificate; RetryDelaySeconds = 0 }

  Reset-Stub -Sign 2
  $message = Get-SignError ($base + @{ Phase = 'Prepare'; Files = $one })
  Assert ($message -match 'exit code 2') "A signtool warning (exit code 2) was accepted: $message"

  Reset-Stub
  $message = Get-SignError ($base + @{ Phase = 'Prepare'; Files = $one })
  Assert ($message -match 'did not write one\.exe\.dig') "Prepare accepted a signtool that wrote no digest: $message"

  Reset-Stub
  $sameName = New-TestFile (Join-Path $work 'other\ONE.exe')
  $message = Get-SignError ($base + @{ Phase = 'Prepare'; Files = @($one, $sameName) })
  Assert ($message -match 'same file name') "Two files with one name were accepted: $message"
  Assert (@(Get-StubCalls).Count -eq 0) 'signtool ran although two files have the same name.'

  Reset-Stub
  $message = Get-SignError ($base + @{ Phase = 'Attach'; Files = @($one, $two) })
  Assert ($message -match 'one\.exe\.dig\.signed, which is missing') "Attach accepted a missing signature: $message"
  foreach ($name in 'one.exe.dig.signed', 'one.exe.p7u') { $null = New-TestFile (Join-Path $digests $name) }
  $message = Get-SignError ($base + @{ Phase = 'Attach'; Files = @($one, $two) })
  Assert ($message -match 'two\.dll\.dig\.signed, which is missing') "Attach accepted a missing second signature: $message"
  Assert (@(Get-StubCalls).Count -eq 0) 'Attach changed a file before it knew that every signature is there.'

  Reset-Stub -Timestamp 1
  $message = Get-SignError ($base + @{ Phase = 'Timestamp'; Files = $one })
  Assert ($message -match 'after 3 attempts') "A failing timestamp did not fail: $message"
  Assert (@(Get-StubCalls).Count -eq 3) "The timestamp was tried $(@(Get-StubCalls).Count) times, not 3."

  Reset-Stub -Timestamp 2
  Assert ((Get-SignError ($base + @{ Phase = 'Timestamp'; Files = $one })) -match 'exit code 2') 'A timestamp warning was accepted.'

  Reset-Stub -Verify 2
  Assert ((Get-SignError ($base + @{ Phase = 'Verify'; Files = $one })) -match 'exit code 2') 'A verify warning was accepted.'
  Assert (@(Get-StubCalls).Count -eq 1) 'Verify was tried again; only the timestamp may be.'

  Reset-Stub
  Assert ($null -eq (Get-SignError ($base + @{ Phase = 'Verify'; Files = @($one, $two) }))) 'Verify failed although signtool succeeded.'

  # A signtool that cannot start must not take over the exit code of an earlier program. In a process of its own and
  # outside try, because inside try PowerShell does stop on the start error and the fault stays hidden.
  $driver = New-TestFile (Join-Path $work 'stub\after-success.ps1') (@(
      'param($Script, $Phase, $File, $Tool, $Digests)'
      'cmd.exe /c exit 0'
      '& $Script -Phase $Phase -Files $File -SignToolPath $Tool -DigestDirectory $Digests -RetryDelaySeconds 0'
      '"the phase passed"') -join "`r`n")
  $powershell = (Get-Process -Id $PID).Path
  $missing = Join-Path $work 'stub\missing-signtool.exe'
  foreach ($phase in 'Verify', 'Timestamp', 'Attach') {
    $ErrorActionPreference = 'Continue'
    $output = (& $powershell -NoProfile -ExecutionPolicy Bypass -File $driver $signFiles $phase $one $missing $digests 2>&1 | Out-String)
    $code = $LASTEXITCODE
    $ErrorActionPreference = 'Stop'
    Assert ($code -ne 0 -and $output -notmatch 'the phase passed') "$phase succeeded although signtool could not start (exit code $code): $output"
  }
  Write-Host 'sign-files.ps1 behaves against the stand-in.'

  # ---- the trial with the real signtool ----

  $kits = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Windows Kits\10\bin\*\x64\signtool.exe'
  $signtools = @(Get-ChildItem -Path $kits -ErrorAction SilentlyContinue | Sort-Object { [version] $_.Directory.Parent.Name } -Descending)
  if ($signtools.Count -eq 0) {
    Assert ($env:CI -ne 'true') 'signtool.exe is missing, so the signing trial did not run. In CI that is a failure.'
    Write-Host 'SKIPPED: the trial with the real signtool (signtool.exe is not installed here). CI runs it.'
    return
  }
  $signtool = $signtools[0].FullName
  Write-Host "Trial with $signtool"

  # A throwaway app, published the way the release files come: an apphost, a library and one self-contained file.
  $app = Join-Path $work 'app'
  $null = New-TestFile (Join-Path $app 'app.csproj') '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>'
  $null = New-TestFile (Join-Path $app 'Program.cs') 'System.Console.WriteLine("signed-and-running");'
  Copy-Item (Join-Path $root 'global.json') $app
  Push-Location $app
  try {
    dotnet publish app.csproj -c Release -r win-x64 --self-contained false -o plain | Out-Host
    Assert ($LASTEXITCODE -eq 0) 'The throwaway app could not be published.'
    dotnet publish app.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:AssemblyName=single -o single | Out-Host
    Assert ($LASTEXITCODE -eq 0) 'The throwaway single-file app could not be published.'
  } finally { Pop-Location }
  $files = @((Join-Path $app 'plain\app.exe'), (Join-Path $app 'plain\app.dll'), (Join-Path $app 'single\single.exe'))

  # RSA-4096 like the real certificate. An unnamed CNG key is never written to disk, and no store is touched.
  function New-CodeSigningCertificate {
    $key = New-Object System.Security.Cryptography.RSACng 4096
    $request = New-Object System.Security.Cryptography.X509Certificates.CertificateRequest(
      'CN=sign-files test (throwaway)', $key, [System.Security.Cryptography.HashAlgorithmName]::SHA256,
      [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
    $usages = New-Object System.Security.Cryptography.OidCollection
    $null = $usages.Add((New-Object System.Security.Cryptography.Oid '1.3.6.1.5.5.7.3.3'))
    $request.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension($usages, $false)))
    $request.CertificateExtensions.Add((New-Object System.Security.Cryptography.X509Certificates.X509KeyUsageExtension(
          [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature, $true)))
    $now = [DateTimeOffset]::UtcNow
    return @{ Key = $key; Certificate = $request.CreateSelfSigned($now.AddMinutes(-5), $now.AddDays(1)) }
  }
  $signer = New-CodeSigningCertificate
  $stranger = New-CodeSigningCertificate

  # What a signing service gives: the public certificate as PEM.
  $pem = "-----BEGIN CERTIFICATE-----`n" + [Convert]::ToBase64String($signer.Certificate.RawData, 'InsertLineBreaks') + "`n-----END CERTIFICATE-----`n"
  $publicCertificate = New-TestFile (Join-Path $work 'public.pem') $pem

  # What the holder of the key does: sign the digest that is there, without hashing it again.
  function Write-Signature([string] $File, [string] $DigestFolder, $Key) {
    $name = Split-Path -Leaf $File
    $text = [IO.File]::ReadAllText((Join-Path $DigestFolder "$name.dig")).Trim()
    Write-Host "$name.dig holds $($text.Length) characters"
    $hash = [Convert]::FromBase64String($text)
    Assert ($hash.Length -eq 32) "$name.dig is not a base64 SHA-256 digest ($($hash.Length) bytes)."
    $signature = $Key.SignHash($hash, [System.Security.Cryptography.HashAlgorithmName]::SHA256, [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
    [IO.File]::WriteAllText((Join-Path $DigestFolder "$name.dig.signed"), [Convert]::ToBase64String($signature))
  }

  # Checks the signature in the file against the certificate inside it, without asking whether that certificate is
  # trusted. Returns the message of the failure, or nothing when the signature is good.
  Add-Type -AssemblyName System.Security
  function Get-SignatureError([string] $File) {
    $bytes = [IO.File]::ReadAllBytes($File)
    $header = [BitConverter]::ToInt32($bytes, 0x3C) + 24
    $directories = $header + $(if ([BitConverter]::ToUInt16($bytes, $header) -eq 0x20B) { 112 } else { 96 })
    $offset = [BitConverter]::ToInt32($bytes, $directories + 32)
    if ($offset -le 0) { return 'the file holds no signature' }
    $length = [BitConverter]::ToInt32($bytes, $offset) - 8
    $pkcs7 = New-Object byte[] $length
    [Array]::Copy($bytes, $offset + 8, $pkcs7, 0, $length)
    try {
      $cms = New-Object System.Security.Cryptography.Pkcs.SignedCms
      $cms.Decode($pkcs7)
      $cms.CheckSignature($true)
    } catch { return $_.Exception.Message }
    return $null
  }

  $real = @{ SignToolPath = $signtool; RetryDelaySeconds = 0 }
  $trial = Join-Path $work 'trial'
  $strangerFolder = Join-Path $work 'stranger'
  $wrongKey = Join-Path $work 'wrong-key\app.exe'
  $null = New-Item -ItemType Directory -Path (Split-Path -Parent $wrongKey)
  Copy-Item $files[0] $wrongKey

  # Without /f signtool looks in the certificate store, which holds nothing of this test: it needs the certificate.
  $probe = Join-Path $work 'probe'
  $null = New-Item -ItemType Directory -Path $probe
  $ErrorActionPreference = 'Continue'
  & $signtool sign /fd SHA256 /sha1 $signer.Certificate.Thumbprint /dg $probe $files[0] | Out-Host
  $withoutCertificate = $LASTEXITCODE
  $ErrorActionPreference = 'Stop'
  Assert ($withoutCertificate -ne 0) 'signtool /dg worked without the certificate file.'

  $message = Get-SignError ($real + @{ Phase = 'Prepare'; Files = $files; DigestDirectory = $trial; CertificatePath = $publicCertificate })
  Assert ($null -eq $message) "Prepare failed with the public certificate as PEM: $message"
  foreach ($file in $files) { Write-Signature $file $trial $signer.Key }
  $message = Get-SignError ($real + @{ Phase = 'Attach'; Files = $files; DigestDirectory = $trial })
  Assert ($null -eq $message) "Attach failed: $message"

  foreach ($file in $files) {
    $name = Split-Path -Leaf $file
    $signature = Get-AuthenticodeSignature -LiteralPath $file
    Write-Host "${name}: $($signature.Status)"
    Assert ($signature.SignerCertificate -and $signature.SignerCertificate.Thumbprint -eq $signer.Certificate.Thumbprint) "$name is not signed by the test certificate."
    Assert ("$($signature.Status)" -notin 'NotSigned', 'HashMismatch') "$name has a broken signature: $($signature.Status)."
    $broken = Get-SignatureError $file
    Assert ($null -eq $broken) "The signature in $name does not verify: $broken"
  }

  # The checks above must be able to fail. First: a signature made with another key than the certificate's.
  $message = Get-SignError ($real + @{ Phase = 'Prepare'; Files = $wrongKey; DigestDirectory = $strangerFolder; CertificatePath = $publicCertificate })
  Assert ($null -eq $message) "Prepare failed for the wrong-key copy: $message"
  Write-Signature $wrongKey $strangerFolder $stranger.Key
  $message = Get-SignError ($real + @{ Phase = 'Attach'; Files = $wrongKey; DigestDirectory = $strangerFolder })
  if ($null -eq $message) {
    Write-Host "Signature of another key: signtool attached it, Windows says $((Get-AuthenticodeSignature -LiteralPath $wrongKey).Status)"
    Assert ($null -ne (Get-SignatureError $wrongKey)) 'A signature made with another key passes the check.'
  } else {
    Write-Host "Signature of another key: signtool refused it ($message)"
  }

  # Second: one changed byte in a signed file. The byte is in the DOS stub, which the signature covers.
  $changed = Join-Path $work 'changed.exe'
  $bytes = [IO.File]::ReadAllBytes($files[0])
  $bytes[0x50] = $bytes[0x50] -bxor 1
  [IO.File]::WriteAllBytes($changed, $bytes)
  $status = "$((Get-AuthenticodeSignature -LiteralPath $changed).Status)"
  Assert ($status -eq 'HashMismatch') "A changed signed file reads $status, not HashMismatch."

  # Verify has to be able to pass too: signtool.exe itself is signed and timestamped by Microsoft. Without
  # -SignToolPath, so that the script's own search for signtool runs as well.
  $message = Get-SignError @{ Phase = 'Verify'; Files = $signtool }
  Assert ($null -eq $message) "Verify rejected a trusted, timestamped file: $message"

  # Trust and timestamp are not there, so these two real steps have to fail.
  $message = Get-SignError ($real + @{ Phase = 'Verify'; Files = $files[0] })
  Assert ($message -match 'Verify failed') "An untrusted, untimestamped file passed Verify: $message"
  $message = Get-SignError ($real + @{ Phase = 'Timestamp'; Files = $files[0]; TimestampUrl = 'http://127.0.0.1:9/' })
  Assert ($message -match 'after 3 attempts') "An unreachable timestamp server did not fail: $message"

  # Signed programs still start; the single file reads its own contents from the signed executable.
  foreach ($program in $files[0], $files[2]) {
    $output = & $program
    Assert ($LASTEXITCODE -eq 0 -and "$output" -eq 'signed-and-running') "$(Split-Path -Leaf $program) does not run after signing: $output"
  }
  Write-Host 'Trial passed: signtool puts an outside signature into an executable, a library and a single-file executable.'
} finally {
  Remove-Item env:STUB_LOG, env:STUB_SIGN, env:STUB_TIMESTAMP, env:STUB_VERIFY -ErrorAction SilentlyContinue
  Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
