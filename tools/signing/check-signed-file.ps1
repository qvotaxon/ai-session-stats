# Checks that a file signed outside the release workflow is the file the workflow built, plus one Authenticode signature
# of the expected certificate, and nothing next to it (#715). Throws on the first thing that is wrong.
#
# One pair per call. Workflow logs are public, so nothing here prints the certificate's subject.
#
# The checks run in the order of their numbers. Not covered: the CheckSum, the data inside the signature block that no
# signature protects (revocation lists, unsigned parts of the timestamp; it can be many kilobytes, bounded by the 32 KB
# limit on the block), and whether the certificate is revoked.
param(
  [Parameter(Mandatory = $true)][string] $BuiltPath,
  [Parameter(Mandatory = $true)][string] $SignedPath,
  # AllowEmptyString, so that an empty value is refused below with the message, not by parameter binding.
  [Parameter(Mandatory = $true)][AllowEmptyString()][string] $ExpectedThumbprint
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security

# 1. A thumbprint, and not the placeholder.
if ($ExpectedThumbprint -notmatch '\A[0-9A-Fa-f]{40}\z') { throw 'The expected thumbprint is not 40 hexadecimal characters.' }

# Where the fields are that signing changes. Throws when the bytes are not a portable executable.
function Read-PeLayout([byte[]] $Bytes, [string] $Which) {
  $refusal = "The $Which file is not a PE file."
  if ($Bytes.Length -lt 0x40 -or $Bytes[0] -ne 0x4D -or $Bytes[1] -ne 0x5A) { throw $refusal }
  $header = [long] [BitConverter]::ToUInt32($Bytes, 0x3C)
  $optional = $header + 24
  if ($optional + 2 -gt $Bytes.Length -or [BitConverter]::ToUInt32($Bytes, $header) -ne 0x4550) { throw $refusal }
  switch ([BitConverter]::ToUInt16($Bytes, $optional)) {
    0x10B { $directories = $optional + 96 }
    0x20B { $directories = $optional + 112 }
    default { throw $refusal }
  }
  # The Certificate Table is the fifth directory entry.
  $entry = $directories + 32
  if ($entry + 8 -gt $Bytes.Length -or [BitConverter]::ToUInt32($Bytes, $directories - 4) -lt 5) { throw $refusal }
  return @{
    CheckSum = $optional + 64
    Entry    = $entry
    Offset   = [long] [BitConverter]::ToUInt32($Bytes, $entry)
    Size     = [long] [BitConverter]::ToUInt32($Bytes, $entry + 4)
  }
}

$builtFile = (Resolve-Path -LiteralPath $BuiltPath).ProviderPath
$signedFile = (Resolve-Path -LiteralPath $SignedPath).ProviderPath
$built = [IO.File]::ReadAllBytes($builtFile)
$signed = [IO.File]::ReadAllBytes($signedFile)

# 2. The built file is not signed yet.
$layout = Read-PeLayout $built 'built'
if ($layout.Offset -ne 0 -or $layout.Size -ne 0) { throw 'The built file already has a certificate table.' }

# 3. The signed file starts with the built file, apart from CheckSum and the Certificate Table entry, whose places are
# taken from the built file only.
$signedLayout = Read-PeLayout $signed 'signed'
if ($signed.Length -lt $built.Length) { throw 'The signed file is shorter than the built file.' }
$sha256 = [System.Security.Cryptography.SHA256]::Create()
$hashes = foreach ($bytes in $built, $signed) {
  $copy = [byte[]] $bytes.Clone()
  [Array]::Clear($copy, $layout.CheckSum, 4)
  [Array]::Clear($copy, $layout.Entry, 8)
  [Convert]::ToBase64String($sha256.ComputeHash($copy, 0, $built.Length))
}
if ($hashes[0] -cne $hashes[1]) { throw "The signed file is not the built file with a signature: its first $($built.Length) bytes differ." }

# 4. Then zeros up to a multiple of 8, then the certificate table, up to the end of the file.
$offset = $signedLayout.Offset
$size = $signedLayout.Size
if ($offset -eq 0 -or $size -eq 0) { throw 'The signed file has no certificate table.' }
if ($offset -ne (($built.Length + 7) -band -8)) { throw 'The certificate table does not start right after the built file.' }
if ($offset + $size -ne $signed.Length) { throw 'The certificate table does not end at the end of the file.' }
for ($at = $built.Length; $at -lt $offset; $at++) {
  if ($signed[$at] -ne 0) { throw 'The padding before the certificate table is not zero.' }
}
# A timestamped signature takes about 10 KB. The limit bounds the bytes in it that no signature protects.
if ($size -gt 32KB) { throw 'The certificate table is larger than 32 KB.' }

# 5. One entry, revision 2.0, PKCS #7, and behind the PKCS #7 data only zero padding.
$notDer = 'The certificate table does not hold a DER-encoded PKCS #7 signature.'
if ($size -lt 16) { throw $notDer }
$length = [long] [BitConverter]::ToUInt32($signed, $offset)
if ((($length + 7) -band -8) -ne $size) { throw 'The certificate table does not hold exactly one entry.' }
if ([BitConverter]::ToUInt16($signed, $offset + 4) -ne 0x200 -or [BitConverter]::ToUInt16($signed, $offset + 6) -ne 2) {
  throw 'The certificate table entry is not a revision 2.0 PKCS #7 signature.'
}
# The length of the outer DER element. SignedCms accepts bytes behind it, so they are counted here.
$start = $offset + 8
$count = $signed[$start + 1] -band 0x7F
# A long form with one to four length bytes; 0x80, the indefinite length, is not DER.
if ($signed[$start] -ne 0x30 -or $signed[$start + 1] -lt 0x81 -or $count -gt 4) { throw $notDer }
$content = [long] 0
for ($i = 0; $i -lt $count; $i++) { $content = $content * 256 + $signed[$start + 2 + $i] }
$derLength = 2 + $count + $content
if (8 + $derLength -gt $length) { throw $notDer }
$follows = 'Data follows the PKCS #7 signature.'
if ($offset + $size - ($start + $derLength) -ge 8) { throw $follows }
for ($at = $start + $derLength; $at -lt $offset + $size; $at++) {
  if ($signed[$at] -ne 0) { throw $follows }
}

# 6. One signer, SHA-256. SignedCms gets exactly the bytes of the DER element, because it may ignore what follows.
$pkcs7 = New-Object byte[] $derLength
[Array]::Copy($signed, $start, $pkcs7, 0, $derLength)
$cms = New-Object System.Security.Cryptography.Pkcs.SignedCms
$cms.Decode($pkcs7)
if ($cms.SignerInfos.Count -ne 1) { throw 'The signature does not have exactly one signer.' }
$signer = $cms.SignerInfos[0]
if ($signer.DigestAlgorithm.Value -ne '2.16.840.1.101.3.4.2.1') { throw 'The signature does not use SHA-256.' }

# 7. No certificate besides the signer's chain: the signature does not cover the certificates, so an extra one could
# carry any data. Whether the chain is trusted is for check 9.
if (-not $signer.Certificate) { throw 'The signature does not hold the certificate of its signer.' }
$chain = New-Object System.Security.Cryptography.X509Certificates.X509Chain
$chain.ChainPolicy.RevocationMode = [System.Security.Cryptography.X509Certificates.X509RevocationMode]::NoCheck
$chain.ChainPolicy.ExtraStore.AddRange($cms.Certificates)
$null = $chain.Build($signer.Certificate)
$inChain = @($chain.ChainElements | ForEach-Object { $_.Certificate.Thumbprint })
foreach ($certificate in $cms.Certificates) {
  if ($inChain -notcontains $certificate.Thumbprint) { throw 'The signature holds a certificate that is not in the chain of the signer.' }
}

# 8. No unsigned attribute but the timestamp, so also no second, nested signature.
$attributes = @($signer.UnsignedAttributes | ForEach-Object { $_ })
if ($attributes.Count -eq 0) { throw 'The signature has no RFC 3161 timestamp.' }
if ($attributes.Count -ne 1 -or $attributes[0].Oid.Value -ne '1.3.6.1.4.1.311.3.3.1' -or $attributes[0].Values.Count -ne 1) {
  throw 'The signature has unsigned attributes other than one RFC 3161 timestamp.'
}

# 9. Windows accepts it, and it is the expected certificate.
# Windows PowerShell started from PowerShell 7 or Git Bash inherits their module folders first, and then the module with
# Get-AuthenticodeSignature does not load (#452). So its own module folder, for this one call.
$savedModulePath = $env:PSModulePath
try {
  if ($PSVersionTable.PSEdition -eq 'Desktop') { $env:PSModulePath = Join-Path $PSHOME 'Modules' }
  $signature = Get-AuthenticodeSignature -LiteralPath $signedFile
} finally {
  $env:PSModulePath = $savedModulePath
}
if ("$($signature.Status)" -ne 'Valid') { throw "Windows does not accept the signature: $($signature.Status)." }
# A catalog can make a file valid without regard to the signature inside it.
if ("$($signature.SignatureType)" -ne 'Authenticode') { throw "Windows does not accept the signature in the file, but one of type $($signature.SignatureType)." }
if (-not $signature.TimeStamperCertificate) { throw 'Windows finds no timestamp.' }
if ($signature.SignerCertificate.Thumbprint -ne $ExpectedThumbprint -or -not $signer.Certificate -or $signer.Certificate.Thumbprint -ne $ExpectedThumbprint) {
  throw 'The signature was not made with the expected certificate.'
}
Write-Host "The signed file is the built file with one timestamped signature of certificate $($ExpectedThumbprint.ToUpperInvariant())."
