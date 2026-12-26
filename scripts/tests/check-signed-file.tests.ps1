# Tests tools/signing/check-signed-file.ps1 (#715): the check that a file signed outside the release workflow is the file
# the workflow built, plus one signature of the expected certificate, and nothing else.
#
# The passing pairs are files that Microsoft signed and timestamped (one 64-bit, one 32-bit), and the same files with the
# signature taken out, so no switch that turns a check off is needed. Every refusal starts from such a pair and changes
# one thing. Changes inside the signature edit the PKCS #7 data, which needs no key and nothing is signed here; the one
# throwaway certificate, made in memory, only serves as an extra certificate. Nothing is added to a certificate store and
# no network is used. signtool.exe (Windows SDK) is the first test file; with CI=true a missing signtool or a missing
# test file is a failure.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'use-windows-powershell-modules.ps1')
Add-Type -AssemblyName System.Security

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$check = Join-Path $root 'tools\signing\check-signed-file.ps1'
$work = Join-Path ([IO.Path]::GetTempPath()) ('check-signed-file-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work

function Assert($condition, $message) { if (-not $condition) { throw $message } }

# ---- portable executables ----

function Get-PeLayout([byte[]] $Bytes) {
  $optional = [BitConverter]::ToInt32($Bytes, 0x3C) + 24
  $entry = $optional + $(if ([BitConverter]::ToUInt16($Bytes, $optional) -eq 0x20B) { 112 } else { 96 }) + 32
  return @{
    CheckSum = $optional + 64
    Entry    = $entry
    Offset   = [BitConverter]::ToInt32($Bytes, $entry)
    Size     = [BitConverter]::ToInt32($Bytes, $entry + 4)
  }
}

function Set-Int([byte[]] $Bytes, [int] $At, [int] $Value) {
  [Array]::Copy([BitConverter]::GetBytes($Value), 0, $Bytes, $At, 4)
}

function Join-Bytes([byte[][]] $Parts) {
  $stream = New-Object IO.MemoryStream
  foreach ($part in $Parts) { $stream.Write($part, 0, $part.Length) }
  return , $stream.ToArray()
}

function Get-Slice([byte[]] $Bytes, [int] $At, [int] $Length) {
  $slice = New-Object byte[] $Length
  [Array]::Copy($Bytes, $At, $slice, 0, $Length)
  return , $slice
}

function Copy-Changed([byte[]] $Bytes, [int] $At, [int] $Value) {
  $copy = [byte[]] $Bytes.Clone()
  $copy[$At] = $Value
  return , $copy
}

# The file up to the certificate table, with the directory entry cleared: what it was before it was signed.
function Remove-Signature([byte[]] $Signed) {
  $layout = Get-PeLayout $Signed
  $built = Get-Slice $Signed 0 $layout.Offset
  Set-Int $built $layout.Entry 0
  Set-Int $built ($layout.Entry + 4) 0
  return , $built
}

# A certificate table (and, when given, the file in front of it) put behind a built file.
function Add-Table([byte[]] $Built, [byte[]] $Table, [byte[]] $Between = @()) {
  $file = Join-Bytes @($Built, $Between, $Table)
  $layout = Get-PeLayout $file
  Set-Int $file $layout.Entry ($Built.Length + $Between.Length)
  Set-Int $file ($layout.Entry + 4) $Table.Length
  return , $file
}

# ---- DER, only as much as is needed to edit the last signer of a PKCS #7 signature ----

function Get-DerHeader([byte[]] $Bytes, [int] $At) {
  $length = [int] $Bytes[$At + 1]
  $header = 2
  if ($length -gt 0x7F) {
    $count = $length -band 0x7F
    $length = 0
    for ($i = 0; $i -lt $count; $i++) { $length = $length * 256 + $Bytes[$At + 2 + $i] }
    $header = 2 + $count
  }
  return @{ Header = $header; Length = $length }
}

function Get-DerChildren([byte[]] $Node) {
  $outer = Get-DerHeader $Node 0
  $children = New-Object System.Collections.ArrayList
  $at = $outer.Header
  while ($at -lt $outer.Header + $outer.Length) {
    $header = Get-DerHeader $Node $at
    $null = $children.Add((Get-Slice $Node $at ($header.Header + $header.Length)))
    $at += $header.Header + $header.Length
  }
  return , $children
}

function New-Der([int] $Tag, $Children) {
  $content = Join-Bytes ([byte[][]] @($Children))
  $length = $content.Length
  $head = New-Object System.Collections.ArrayList
  $null = $head.Add([byte] $Tag)
  if ($length -le 0x7F) { $null = $head.Add([byte] $length) }
  else {
    $digits = New-Object System.Collections.ArrayList
    for ($rest = $length; $rest -gt 0; $rest = $rest -shr 8) { $digits.Insert(0, [byte] ($rest -band 0xFF)) }
    $null = $head.Add([byte] (0x80 -bor $digits.Count))
    $head.AddRange($digits)
  }
  return , (Join-Bytes @(([byte[]] $head.ToArray()), $content))
}

# ContentInfo, [0], SignedData, signerInfos: each the last element of the one before. $Edit changes the list of signers.
function Edit-Signers([byte[]] $Node, [scriptblock] $Edit, [int] $Level = 0, [int] $Depth = 3) {
  $children = Get-DerChildren $Node
  if ($Level -lt $Depth) { $children[$children.Count - 1] = Edit-Signers $children[$children.Count - 1] $Edit ($Level + 1) $Depth }
  else { & $Edit $children }
  return , (New-Der $Node[0] $children)
}

# $Edit changes the list of fields of the first signer; its unsignedAttrs, tag 0xA1, are the last field.
function Edit-Signer([byte[]] $Pkcs7, [scriptblock] $FieldEdit) {
  return , (Edit-Signers $Pkcs7 {
      param($signers)
      $fields = Get-DerChildren $signers[0]
      & $FieldEdit $fields
      $signers[0] = New-Der 0x30 $fields
    })
}

function Get-Pkcs7([byte[]] $Signed) {
  $at = (Get-PeLayout $Signed).Offset + 8
  $header = Get-DerHeader $Signed $at
  return , (Get-Slice $Signed $at ($header.Header + $header.Length))
}

# A revision 2.0 certificate table that holds these PKCS #7 bytes, padded to a multiple of 8.
function New-Table([byte[]] $Pkcs7) {
  $table = New-Object byte[] (8 + (($Pkcs7.Length + 7) -band -8))
  Set-Int $table 0 $table.Length
  $table[5] = 2
  $table[6] = 2
  [Array]::Copy($Pkcs7, 0, $table, 8, $Pkcs7.Length)
  return , $table
}

function Get-SignedCms([byte[]] $Signed) {
  $cms = New-Object System.Security.Cryptography.Pkcs.SignedCms
  $cms.Decode((Get-Pkcs7 $Signed))
  return $cms
}

# ---- the fixture and the assertions ----

$timestampOid = '1.3.6.1.4.1.311.3.3.1'
$signtools = @(Get-ChildItem -Path (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Windows Kits\10\bin\*\x64\signtool.exe') -ErrorAction SilentlyContinue |
  Sort-Object { [version] $_.Directory.Parent.Name } -Descending)
Assert ($signtools.Count -gt 0 -or $env:CI -ne 'true') 'signtool.exe is missing. In CI that is a failure.'

# A file qualifies by its own properties: trusted, timestamped, one SHA-256 signer whose only unsigned attribute is an
# RFC 3161 timestamp.
function Test-Fixture([string] $Path) {
  if (-not (Test-Path -LiteralPath $Path)) { return $false }
  $signature = Get-AuthenticodeSignature -LiteralPath $Path
  if ("$($signature.Status)" -ne 'Valid' -or "$($signature.SignatureType)" -ne 'Authenticode' -or -not $signature.TimeStamperCertificate) { return $false }
  $cms = Get-SignedCms ([IO.File]::ReadAllBytes($Path))
  if ($cms.SignerInfos.Count -ne 1) { return $false }
  $signer = $cms.SignerInfos[0]
  return $signer.DigestAlgorithm.Value -eq '2.16.840.1.101.3.4.2.1' -and $signer.UnsignedAttributes.Count -eq 1 -and
    $signer.UnsignedAttributes[0].Oid.Value -eq $timestampOid
}

try {
  # One 64-bit (PE32+, 0x20B) and one 32-bit (PE32, 0x10B) file.
  function Find-Fixture([int] $Magic, [string[]] $Candidates) {
    $found = $Candidates | Where-Object {
      if (-not (Test-Fixture $_)) { return $false }
      $bytes = [IO.File]::ReadAllBytes($_)
      [BitConverter]::ToUInt16($bytes, [BitConverter]::ToInt32($bytes, 0x3C) + 24) -eq $Magic
    } | Select-Object -First 1
    Assert ($found -or $env:CI -ne 'true') "No signed and timestamped Microsoft file to test with among: $($Candidates -join ', ')"
    return $found
  }
  $fixture = Find-Fixture 0x20B (@($signtools | ForEach-Object { $_.FullName }) + (Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'dotnet\dotnet.exe'))
  $fixture32 = Find-Fixture 0x10B (@($signtools | ForEach-Object { $_.FullName -replace '\\x64\\signtool\.exe$', '\x86\signtool.exe' }) + (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'dotnet\dotnet.exe'))
  if (-not $fixture) {
    Write-Host 'SKIPPED: no signed and timestamped Microsoft file to test with here. CI runs these tests.'
    return
  }
  $signature = Get-AuthenticodeSignature -LiteralPath $fixture
  $thumbprint = $signature.SignerCertificate.Thumbprint
  $subjects = New-Object System.Collections.ArrayList
  $null = $subjects.Add($signature.SignerCertificate.GetNameInfo('SimpleName', $false))

  $signed = [IO.File]::ReadAllBytes($fixture)
  $built = Remove-Signature $signed
  $layout = Get-PeLayout $signed
  Assert ($layout.Offset % 8 -eq 0 -and $layout.Offset + $layout.Size -eq $signed.Length) 'The fixture does not end in its certificate table.'
  $table = Get-Slice $signed $layout.Offset $layout.Size
  $pkcs7 = Get-Pkcs7 $signed

  # The DER helpers must give back what they were given, or the edited cases below would prove nothing.
  $rebuilt = Edit-Signer $pkcs7 { param($fields) }
  Assert ([Convert]::ToBase64String($rebuilt) -eq [Convert]::ToBase64String($pkcs7)) 'The DER helpers do not rebuild the signature unchanged.'

  $script:case = 0
  # Runs the check on two files. Returns the message of its refusal, or nothing when it accepts.
  function Invoke-Check([byte[]] $Built, [byte[]] $Signed, [string] $Expected) {
    $script:case++
    $builtPath = Join-Path $work "$($script:case)-built.exe"
    $signedPath = Join-Path $work "$($script:case)-signed.exe"
    [IO.File]::WriteAllBytes($builtPath, $Built)
    [IO.File]::WriteAllBytes($signedPath, $Signed)
    $message = $null
    $output = $null
    try { $output = (& $check -BuiltPath $builtPath -SignedPath $signedPath -ExpectedThumbprint $Expected *>&1 | Out-String) }
    catch { $message = $_.Exception.Message }
    foreach ($subject in $subjects) {
      Assert ("$output$message" -notmatch [regex]::Escape($subject)) 'The check printed the subject of the certificate.'
    }
    return $message
  }
  function Assert-Accepted([string] $Name, [byte[]] $Built, [byte[]] $Signed, [string] $Expected = $thumbprint) {
    $message = Invoke-Check $Built $Signed $Expected
    Assert ($null -eq $message) "${Name}: refused with: $message"
  }
  function Assert-Refused([string] $Name, [string] $Refusal, [byte[]] $Built, [byte[]] $Signed, [string] $Expected = $thumbprint) {
    $message = Invoke-Check $Built $Signed $Expected
    Assert ($message -ceq $Refusal) "${Name}: expected '$Refusal', got '$message'"
  }

  # ---- accepted, in a 64-bit and in a 32-bit file: the Certificate Table entry sits elsewhere in each ----

  # A built file that lost its last four bytes is padded again by the signer. They are zeros in the fixture, so the
  # signed file is then right; with another byte there, the padding is not zero.
  function Test-Accepted([string] $Path) {
    $signed = [IO.File]::ReadAllBytes($Path)
    $built = Remove-Signature $signed
    $own = (Get-AuthenticodeSignature -LiteralPath $Path).SignerCertificate
    $null = $subjects.Add($own.GetNameInfo('SimpleName', $false))
    Write-Host "Fixture: $Path, certificate table of $((Get-PeLayout $signed).Size) bytes"
    Assert-Accepted 'the signed file' $built $signed $own.Thumbprint
    $otherSum = [byte[]] $built.Clone()
    Set-Int $otherSum (Get-PeLayout $otherSum).CheckSum 0x11223344
    Assert-Accepted 'another CheckSum' $otherSum $signed $own.Thumbprint
    Assert (@($built[($built.Length - 4)..($built.Length - 1)] | Where-Object { $_ -ne 0 }).Count -eq 0) 'The fixture does not end in zeros, so there is no padding case.'
    $short = Get-Slice $built 0 ($built.Length - 4)
    Assert-Accepted 'zero padding up to a multiple of 8' $short $signed $own.Thumbprint
    Assert-Refused 'padding that is not zero' 'The padding before the certificate table is not zero.' $short (Copy-Changed $signed ($short.Length) 1) $own.Thumbprint
  }
  Test-Accepted $fixture
  if ($fixture32) { Test-Accepted $fixture32 }
  else { Write-Host 'SKIPPED: the 32-bit cases (no signed and timestamped 32-bit Microsoft file here). CI runs them.' }
  Assert-Accepted 'a lower-case thumbprint' $built $signed $thumbprint.ToLowerInvariant()

  # ---- refused: the thumbprint ----

  $notThumbprint = 'The expected thumbprint is not 40 hexadecimal characters.'
  foreach ($bad in '', 'REPLACE-WITH-THE-CERTIFICATE-THUMBPRINT', $thumbprint.Substring(1), ('Z' * 40), "$thumbprint`n") {
    Assert-Refused "the thumbprint '$($bad.Trim())'" $notThumbprint $built $signed $bad
  }
  Assert-Refused 'another certificate' 'The signature was not made with the expected certificate.' $built $signed ('A' * 40)

  # ---- refused: not the built file ----

  $text = [Text.Encoding]::ASCII.GetBytes('not a program ' * 40)
  Assert-Refused 'a built file that is no PE file' 'The built file is not a PE file.' $text $signed
  Assert-Refused 'a signed file that is no PE file' 'The signed file is not a PE file.' $built $text
  Assert-Refused 'a built file with a signature' 'The built file already has a certificate table.' $signed $signed
  $differs = "The signed file is not the built file with a signature: its first $($built.Length) bytes differ."
  Assert-Refused 'a changed byte in the signed file' $differs $built (Copy-Changed $signed 0x50 ($signed[0x50] -bxor 1))
  Assert-Refused 'a changed byte at the end of the content' $differs $built (Copy-Changed $signed ($built.Length - 1) 1)
  Assert-Refused 'a file from another build' $differs (Copy-Changed $built 0x50 ($built[0x50] -bxor 1)) $signed
  Assert-Refused 'a signed file shorter than the built file' 'The signed file is shorter than the built file.' $built (Get-Slice $built 0 ($built.Length - 512))

  # ---- refused: something next to the signature ----

  Assert-Refused 'an unsigned file' 'The signed file has no certificate table.' $built $built
  $atEnd = 'The certificate table does not end at the end of the file.'
  Assert-Refused 'one byte added at the end' $atEnd $built (Join-Bytes @($signed, [byte[]] @(1)))
  Assert-Refused 'zeros added at the end' $atEnd $built (Join-Bytes @($signed, (New-Object byte[] 8)))
  $notAfter = 'The certificate table does not start right after the built file.'
  Assert-Refused 'data before the table' $notAfter $built (Add-Table $built $table ([byte[]] (1..8)))
  Assert-Refused 'zeros before the table' $notAfter $built (Add-Table $built $table (New-Object byte[] 8))
  # Data after the last section, where Inno Setup keeps its payload, is part of the built file like any other byte.
  $withData = Join-Bytes @($built, [byte[]] (1..16))
  $signedWithData = Add-Table $withData $table
  Assert-Refused 'data after the last section, unchanged' 'Windows does not accept the signature: HashMismatch.' $withData $signedWithData
  Assert-Refused 'a changed byte in data after the last section' "The signed file is not the built file with a signature: its first $($withData.Length) bytes differ." `
    $withData (Copy-Changed $signedWithData ($built.Length + 3) 99)
  $large = Join-Bytes @($table, (New-Object byte[] (32776 - $table.Length)))
  Set-Int $large 0 $large.Length
  Assert-Refused 'a table that is too large' 'The certificate table is larger than 32 KB.' $built (Add-Table $built $large)
  Assert-Refused 'two entries in the table' 'The certificate table does not hold exactly one entry.' $built (Add-Table $built (Join-Bytes @($table, $table)))
  Assert-Refused 'another revision' 'The certificate table entry is not a revision 2.0 PKCS #7 signature.' $built (Add-Table $built (Copy-Changed $table 5 1))
  $follows = 'Data follows the PKCS #7 signature.'
  foreach ($extra in ([byte[]] (1..8)), (New-Object byte[] 8)) {
    $longer = Join-Bytes @($table, $extra)
    Set-Int $longer 0 $longer.Length
    Assert-Refused 'data inside the table' $follows $built (Add-Table $built $longer)
  }
  # ---- refused: the signature itself ----

  # The signature with one thing changed, in a table of its own behind the built file.
  function New-Edited([byte[]] $Changed) { return , (Add-Table $built (New-Table $Changed)) }

  # A digest algorithm other than SHA-256: the last byte of its identifier turns SHA-256 into SHA-384.
  $edited = New-Edited (Edit-Signer $pkcs7 { param($fields) $fields[2] = Copy-Changed $fields[2] 12 2 })
  Assert ((Get-SignedCms $edited).SignerInfos[0].DigestAlgorithm.Value -eq '2.16.840.1.101.3.4.2.2') 'The fixture does not name SHA-384.'
  Assert-Refused 'another digest algorithm' 'The signature does not use SHA-256.' $built $edited

  # A certificate that has nothing to do with the signer. Its key exists only in memory; no store is touched.
  $key = New-Object System.Security.Cryptography.RSACng 2048
  $request = New-Object System.Security.Cryptography.X509Certificates.CertificateRequest(
    'CN=check-signed-file test (throwaway)', $key, [System.Security.Cryptography.HashAlgorithmName]::SHA256,
    [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
  $now = [DateTimeOffset]::UtcNow
  $unrelated = $request.CreateSelfSigned($now.AddMinutes(-5), $now.AddDays(1))
  $null = $subjects.Add('check-signed-file test (throwaway)')
  # Level 2 is SignedData; its element with tag 0xA0 holds the certificates.
  $extra = Edit-Signers $pkcs7 {
    param($signedData)
    for ($i = 0; $i -lt $signedData.Count; $i++) {
      if ($signedData[$i][0] -ne 0xA0) { continue }
      $certificates = Get-DerChildren $signedData[$i]
      $null = $certificates.Add($unrelated.RawData)
      $signedData[$i] = New-Der 0xA0 $certificates
    }
  } -Depth 2
  $edited = New-Edited $extra
  Assert ((Get-SignedCms $edited).Certificates.Count -eq (Get-SignedCms $signed).Certificates.Count + 1) 'The fixture does not hold one certificate more.'
  Assert-Refused 'an extra certificate' 'The signature holds a certificate that is not in the chain of the signer.' $built $edited

  $edited = New-Edited (Edit-Signer $pkcs7 { param($fields) $fields.RemoveAt($fields.Count - 1) })
  Assert ((Get-SignedCms $edited).SignerInfos[0].UnsignedAttributes.Count -eq 0) 'The fixture without timestamp still has an attribute.'
  Assert-Refused 'no timestamp' 'The signature has no RFC 3161 timestamp.' $built $edited
  $otherAttribute = 'The signature has unsigned attributes other than one RFC 3161 timestamp.'

  # 1.3.6.1.4.1.311.2.4.1 is a nested signature; an empty value is enough, the check must not allow the attribute at all.
  $nested = [byte[]] @(0x30, 0x10, 0x06, 0x0A, 0x2B, 0x06, 0x01, 0x04, 0x01, 0x82, 0x37, 0x02, 0x04, 0x01, 0x31, 0x02, 0x30, 0x00)
  $second = Edit-Signer $pkcs7 {
    param($fields)
    $attributes = Get-DerChildren $fields[$fields.Count - 1]
    $null = $attributes.Add($nested)
    $fields[$fields.Count - 1] = New-Der 0xA1 $attributes
  }
  $edited = New-Edited $second
  Assert ((Get-SignedCms $edited).SignerInfos[0].UnsignedAttributes.Count -eq 2) 'The fixture with a second signature does not have two attributes.'
  Assert-Refused 'a second signature next to the timestamp' $otherAttribute $built $edited

  # The table pads a signature whose length is no multiple of 8. The fixture's own length may be one, so an edited
  # signature serves: the added attribute takes 18 bytes, so one of the two is not.
  $unpadded = [byte[]] $(if ($pkcs7.Length % 8 -ne 0) { $pkcs7 } else { $second })
  Assert ($unpadded.Length % 8 -ne 0) 'There is no signature with padding behind it, so there is no padding case.'
  $padded = New-Table $unpadded
  Assert-Refused 'padding behind the signature that is not zero' $follows $built (Add-Table $built (Copy-Changed $padded ($padded.Length - 1) 1))

  # The timestamp attribute under the identifier of a nested signature (1.3.6.1.4.1.311.2.4.1, same length).
  $renamed = Edit-Signer $pkcs7 {
    param($fields)
    $attributes = Get-DerChildren $fields[$fields.Count - 1]
    $at = (Get-DerHeader $attributes[0] 0).Header + 2
    $attributes[0] = Copy-Changed (Copy-Changed $attributes[0] ($at + 7) 2) ($at + 8) 4
    $fields[$fields.Count - 1] = New-Der 0xA1 $attributes
  }
  $edited = New-Edited $renamed
  Assert ((Get-SignedCms $edited).SignerInfos[0].UnsignedAttributes[0].Oid.Value -eq '1.3.6.1.4.1.311.2.4.1') 'The fixture does not name a nested signature.'
  Assert-Refused 'a second signature instead of the timestamp' $otherAttribute $built $edited

  # One byte of the signature value, the OCTET STRING of the signer: everything the earlier checks read stays the same.
  $forged = Edit-Signer $pkcs7 {
    param($fields)
    for ($i = 0; $i -lt $fields.Count; $i++) {
      if ($fields[$i][0] -eq 4) { $fields[$i] = Copy-Changed $fields[$i] ($fields[$i].Length - 1) ($fields[$i][-1] -bxor 1) }
    }
  }
  $message = Invoke-Check $built (New-Edited $forged) $thumbprint
  Write-Host "A changed signature value: $message"
  Assert ($message -like 'Windows does not accept the signature: *') "A changed signature value: got '$message'"

  $twoSigners = Edit-Signers $pkcs7 { param($signers) $null = $signers.Add($signers[0]) }
  $edited = Add-Table $built (New-Table $twoSigners)
  Assert ((Get-SignedCms $edited).SignerInfos.Count -eq 2) 'The fixture with two signers does not have two.'
  Assert-Refused 'two signers' 'The signature does not have exactly one signer.' $built $edited

  # The same change in both files: only the signature can notice it.
  Assert-Refused 'a signature of other content' 'Windows does not accept the signature: HashMismatch.' `
    (Copy-Changed $built 0x50 ($built[0x50] -bxor 1)) (Copy-Changed $signed 0x50 ($signed[0x50] -bxor 1))

  # ---- accepted: under a module path inherited from PowerShell 7 or Git Bash (#452) ----

  # There the module with Get-AuthenticodeSignature does not load. A stand-in module in front of the path fails in the
  # same place on every machine. A child process, because this one has the real module loaded already.
  $foreign = Join-Path $work 'foreign-modules'
  $null = New-Item -ItemType Directory -Path (Join-Path $foreign 'Microsoft.PowerShell.Security')
  [IO.File]::WriteAllText((Join-Path $foreign 'Microsoft.PowerShell.Security\Microsoft.PowerShell.Security.psm1'),
    "function Get-AuthenticodeSignature { throw 'stand-in module' }")
  $builtPath = Join-Path $work 'inherited-built.exe'
  $signedPath = Join-Path $work 'inherited-signed.exe'
  [IO.File]::WriteAllBytes($builtPath, $built)
  [IO.File]::WriteAllBytes($signedPath, $signed)
  $savedModulePath = $env:PSModulePath
  try {
    $env:PSModulePath = "$foreign;$savedModulePath"
    $env:CHECK_SIGNED_FILE_TEST = $signedPath
    $control = & powershell.exe -NoProfile -ExecutionPolicy Bypass -Command 'try { $null = Get-AuthenticodeSignature -LiteralPath $env:CHECK_SIGNED_FILE_TEST; ''loaded'' } catch { $_.Exception.Message }'
    Assert ("$control" -eq 'stand-in module') "The stand-in module is not the one that loads: $control"
    $output = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $check -BuiltPath $builtPath -SignedPath $signedPath -ExpectedThumbprint $thumbprint
    Assert ($LASTEXITCODE -eq 0) "A good file is refused under an inherited module path: $output"
    $script:case++
  } finally {
    $env:PSModulePath = $savedModulePath
    Remove-Item Env:\CHECK_SIGNED_FILE_TEST -ErrorAction SilentlyContinue
  }

  Write-Host "check-signed-file.ps1 passed $($script:case) checks."
} finally {
  Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
