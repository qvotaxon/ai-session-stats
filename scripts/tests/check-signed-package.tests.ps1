# Tests tools/signing/check-signed-package.ps1 (#822). The signed file of every case is a file that Microsoft signed and
# timestamped (dotnet.exe), and the built file is that file with the signature taken out, so nothing is signed here and no
# certificate is made. All other files are small and made up. With CI=true a missing signed file is a failure.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'use-windows-powershell-modules.ps1')

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$check = Join-Path $root 'tools\signing\check-signed-package.ps1'
$work = Join-Path ([IO.Path]::GetTempPath()) ('check-signed-package-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work

function Assert($condition, $message) { if (-not $condition) { throw $message } }

# The file up to the certificate table, with the directory entry cleared: what it was before it was signed.
function Remove-Signature([byte[]] $Signed) {
  $optional = [BitConverter]::ToInt32($Signed, 0x3C) + 24
  $entry = $optional + $(if ([BitConverter]::ToUInt16($Signed, $optional) -eq 0x20B) { 112 } else { 96 }) + 32
  $built = New-Object byte[] ([BitConverter]::ToInt32($Signed, $entry))
  [Array]::Copy($Signed, 0, $built, 0, $built.Length)
  [Array]::Clear($built, $entry, 8)
  return , $built
}

function Write-File([string] $Path, [byte[]] $Bytes) {
  $null = [IO.Directory]::CreateDirectory((Split-Path -Parent $Path))
  [IO.File]::WriteAllBytes($Path, $Bytes)
}

function Write-Text([string] $Path, [string] $Text) { Write-File $Path ([Text.Encoding]::ASCII.GetBytes($Text)) }

try {
  $fixture = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'dotnet\dotnet.exe'
  $signature = $null
  if (Test-Path -LiteralPath $fixture) { $signature = Get-AuthenticodeSignature -LiteralPath $fixture }
  if (-not $signature -or "$($signature.Status)" -ne 'Valid' -or "$($signature.SignatureType)" -ne 'Authenticode' -or -not $signature.TimeStamperCertificate) {
    Assert ($env:CI -ne 'true') 'No signed and timestamped dotnet.exe to test with. In CI that is a failure.'
    Write-Host 'SKIPPED: no signed and timestamped Microsoft file to test with here. CI runs these tests.'
    return
  }
  $signed = [IO.File]::ReadAllBytes($fixture)
  $built = Remove-Signature $signed

  $thumbprintPath = Join-Path $work 'thumbprint.txt'
  [IO.File]::WriteAllText($thumbprintPath, "$($signature.SignerCertificate.Thumbprint)`n")
  $listPath = Join-Path $work 'list.json'
  [IO.File]::WriteAllText($listPath, '[ { "path": "app/Ours.exe", "maker": "ours" }, { "path": "app/sub/Other.dll", "maker": "other" } ]')

  # A fresh pair of packages and uninstallers for one case.
  function New-Case([string] $Name) {
    $case = Join-Path $work $Name
    foreach ($kind in 'built', 'signed') {
      $bytes = if ($kind -eq 'built') { $built } else { $signed }
      Write-File (Join-Path $case "$kind\app\Ours.exe") $bytes
      Write-File (Join-Path $case "$kind\app\sub\Other.dll") $bytes
      Write-Text (Join-Path $case "$kind\app\readme.txt") 'made up'
      Write-Text (Join-Path $case "$kind\tools\hidden.txt") 'hidden'
      (Get-Item -LiteralPath (Join-Path $case "$kind\tools\hidden.txt")).Attributes = 'Hidden'
      Write-File (Join-Path $case "$kind-uninstaller\uninst-6.6.1-made.e32") $bytes
    }
    return $case
  }

  function Invoke-Check([string] $Case) {
    try {
      & $check -BuiltPath (Join-Path $Case 'built') -SignedPath (Join-Path $Case 'signed') `
        -BuiltUninstallerPath (Join-Path $Case 'built-uninstaller\uninst-6.6.1-made.e32') `
        -SignedUninstallerPath (Join-Path $Case 'signed-uninstaller\uninst-6.6.1-made.e32') `
        -ListPath $listPath -ThumbprintPath $thumbprintPath
      return ''
    } catch {
      return $_.Exception.Message
    }
  }

  # One change to a passing case, and the one problem it must give.
  function Test-Refusal([string] $Name, [scriptblock] $Change, [string] $Expected) {
    $case = New-Case $Name
    & $Change $case
    $message = Invoke-Check $case
    Assert ($message.Contains('(1 problem(s))') -and $message.Contains($Expected)) "$Name was not refused with exactly '$Expected': '$message'"
    Write-Host "PASS: refused: $Name"
  }

  $message = Invoke-Check (New-Case 'passing')
  Assert ($message -eq '') "A signed package was refused: $message"
  Write-Host 'PASS: a package with signatures and nothing else changed is accepted.'

  Test-Refusal 'changed-file' { param($c) Write-Text "$c\signed\app\readme.txt" 'made uP' } 'app/readme.txt: differs from the built file'
  Test-Refusal 'changed-hidden-file' {
    param($c)
    (Get-Item -LiteralPath "$c\signed\tools\hidden.txt" -Force).Attributes = 'Normal'
    Write-Text "$c\signed\tools\hidden.txt" 'other'
  } 'tools/hidden.txt: differs from the built file'
  Test-Refusal 'missing-file' { param($c) Remove-Item -LiteralPath "$c\signed\app\readme.txt" } 'app/readme.txt: is missing from the signed package.'
  Test-Refusal 'extra-file' { param($c) Write-Text "$c\signed\app\more.txt" 'x' } 'app/more.txt: is extra in the signed package.'
  Test-Refusal 'extra-folder' { param($c) $null = New-Item -ItemType Directory "$c\signed\app\empty" } 'app/empty/: is extra in the signed package.'
  # A name in another case is another name: the old one is missing and the new one is extra.
  $case = New-Case 'other-case-of-a-name'
  Move-Item -LiteralPath "$case\signed\app\readme.txt" "$case\signed\app\moved"
  Move-Item -LiteralPath "$case\signed\app\moved" "$case\signed\app\Readme.txt"
  $message = Invoke-Check $case
  Assert ($message.Contains('(2 problem(s))') -and $message.Contains('app/readme.txt: is missing from the signed package.') -and
    $message.Contains('app/Readme.txt: is extra in the signed package.')) "A name in another case was not refused: $message"
  Write-Host 'PASS: refused: another case of a name.'
  Test-Refusal 'listed-file-not-signed' { param($c) Write-File "$c\signed\app\Ours.exe" $built } 'app/Ours.exe: The signed file has no certificate table.'
  Test-Refusal 'listed-file-changed' {
    param($c)
    $bytes = [byte[]] $signed.Clone()
    $bytes[0x1000] = $bytes[0x1000] -bxor 1
    Write-File "$c\signed\app\sub\Other.dll" $bytes
  } 'app/sub/Other.dll: The signed file is not the built file with a signature'
  Test-Refusal 'listed-file-in-neither' {
    param($c)
    Remove-Item -LiteralPath "$c\built\app\Ours.exe", "$c\signed\app\Ours.exe"
  } 'app/Ours.exe: is on the list but in neither package.'
  Test-Refusal 'uninstaller-not-signed' { param($c) Write-File "$c\signed-uninstaller\uninst-6.6.1-made.e32" $built } 'The uninstaller: The signed file has no certificate table.'
  Test-Refusal 'uninstaller-of-another-build' {
    param($c)
    $bytes = [byte[]] $built.Clone()
    $bytes[0x1000] = $bytes[0x1000] -bxor 1
    Write-File "$c\built-uninstaller\uninst-6.6.1-made.e32" $bytes
  } 'The uninstaller: The signed file is not the built file with a signature'

  [IO.File]::WriteAllText($thumbprintPath, ('0' * 40))
  $message = Invoke-Check (New-Case 'other-certificate')
  Assert ($message.Contains('(3 problem(s))') -and $message.Contains('not made with the expected certificate')) "Another certificate was not refused for every signed file: $message"
  Write-Host 'PASS: refused: another certificate.'
} finally {
  Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host 'All signed package check tests passed.'
