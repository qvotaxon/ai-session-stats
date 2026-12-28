# Tests tools/signing/check-package-signatures.ps1 (#811): the check that the programs and libraries in the release
# package that carry no signature are exactly the ones on tools/signing/unsigned-files.json, and the step that runs it.
#
# Nothing is signed here and no certificate is made or installed. The signed files are files that Microsoft signed, the
# unsigned one is a small library compiled here, and the changes are single bytes in copies of them. All of them are
# fixed, well-known paths. With CI=true a missing test file is a failure, except where a case says that it is skipped.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'use-windows-powershell-modules.ps1')

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$check = Join-Path $root 'tools\signing\check-package-signatures.ps1'
$list = Join-Path $root 'tools\signing\unsigned-files.json'
$work = Join-Path ([IO.Path]::GetTempPath()) ('check-package-signatures-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work

function Assert($condition, $message) { if (-not $condition) { throw $message } }

# ---- portable executables ----

function Get-PeLayout([byte[]] $Bytes) {
  $optional = [BitConverter]::ToInt32($Bytes, 0x3C) + 24
  $directories = $optional + $(if ([BitConverter]::ToUInt16($Bytes, $optional) -eq 0x20B) { 112 } else { 96 })
  return @{
    Count  = $directories - 4
    Offset = [BitConverter]::ToInt32($Bytes, $directories + 32)
    Size   = [BitConverter]::ToInt32($Bytes, $directories + 36)
  }
}

# A changed byte in the text of the DOS program, which a signature covers and nothing reads.
function Copy-Changed([string] $Path, [string] $Destination) {
  $bytes = [IO.File]::ReadAllBytes($Path)
  $bytes[0x50] = $bytes[0x50] -bxor 1
  [IO.File]::WriteAllBytes($Destination, $bytes)
}

function Find-File([string[]] $Candidates, [scriptblock] $Qualifies) {
  return $Candidates | Where-Object { (Test-Path -LiteralPath $_) -and (& $Qualifies $_) } | Select-Object -First 1
}

# ---- packages, lists and the run of the check ----

$script:number = 0
function New-Folder {
  $script:number++
  $folder = Join-Path $work "$($script:number)"
  $null = New-Item -ItemType Directory -Path $folder
  return $folder
}

# A package: the path in it of each file, and the file it is a copy of.
function New-Package([System.Collections.IDictionary] $Files) {
  $folder = New-Folder
  foreach ($path in $Files.Keys) {
    $target = Join-Path $folder $path
    $null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target)
    Copy-Item -LiteralPath $Files[$path] -Destination $target
  }
  return $folder
}

function New-Entry([string] $Path, [string] $Maker = 'other') { return [pscustomobject]@{ path = $Path; maker = $Maker } }

function New-TextFile([string] $Text) {
  $file = Join-Path (New-Folder) 'file.txt'
  [IO.File]::WriteAllText($file, $Text)
  return $file
}

function New-List([object[]] $Entries = @()) { return New-TextFile (ConvertTo-Json -InputObject $Entries) }

# Runs the check and returns what it printed, what it returned and the message of its refusal. Whatever happens, the
# name in a certificate is in none of them.
function Invoke-Check([hashtable] $Parameters, [string] $Script = $check) {
  $items = New-Object System.Collections.ArrayList
  $message = $null
  try { & $Script @Parameters *>&1 | ForEach-Object { $null = $items.Add($_) } }
  catch { $message = $_.Exception.Message }
  $returned = $null
  $printed = New-Object System.Collections.ArrayList
  foreach ($item in $items) {
    if ($item -is [System.Management.Automation.InformationRecord]) { $null = $printed.Add("$item") }
    else { $returned = $item }
  }
  $text = $printed -join "`n"
  foreach ($name in $subjects) {
    Assert ("$text`n$message" -notmatch [regex]::Escape($name)) 'The check printed the name in a certificate.'
  }
  return @{ Printed = $text; Returned = $returned; Message = $message }
}

function Assert-Accepted([hashtable] $Parameters, [string] $Script = $check) {
  $run = Invoke-Check $Parameters $Script
  Assert ($null -eq $run.Message) "refused with: $($run.Message)"
  return $run
}

# Refused with this many problems, each of the given texts among them.
function Assert-Refused([hashtable] $Parameters, [int] $Problems, [string[]] $Expected) {
  $run = Invoke-Check $Parameters
  Assert ($null -ne $run.Message) 'accepted.'
  foreach ($text in $Expected) { Assert ($run.Message.Contains($text)) "no '$text' in: $($run.Message)" }
  Assert ($run.Message.Contains("($Problems problem(s))")) "not $Problems problem(s): $($run.Message)"
}

# Every case runs, so that one run names every rule that is broken.
$failures = New-Object System.Collections.ArrayList
$script:passed = 0
function Test-Case([string] $Name, [scriptblock] $Case) {
  try {
    & $Case
    $script:passed++
  } catch {
    $null = $failures.Add("${Name}: $($_.Exception.Message)")
  }
}

try {
  # ---- the test files ----

  $signedFile = {
    param($path)
    $signature = Get-AuthenticodeSignature -LiteralPath $path
    "$($signature.Status)" -eq 'Valid' -and "$($signature.SignatureType)" -eq 'Authenticode' -and
    $signature.TimeStamperCertificate -and (Get-PeLayout ([IO.File]::ReadAllBytes($path))).Size -gt 0
  }
  $signed = Find-File (@(Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'dotnet\dotnet.exe') +
    @(Get-ChildItem -Path (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Windows Kits\10\bin\*\x64\signtool.exe') -ErrorAction SilentlyContinue |
      ForEach-Object { $_.FullName })) $signedFile

  $system = Join-Path $env:SystemRoot 'System32'
  # Signed by a catalog of Windows only: Windows accepts it and the file itself carries nothing.
  $catalog = Find-File @('notepad.exe', 'cmd.exe', 'where.exe', 'find.exe', 'sort.exe', 'attrib.exe', 'whoami.exe' | ForEach-Object { Join-Path $system $_ }) {
    param($path)
    "$((Get-AuthenticodeSignature -LiteralPath $path).Status)" -eq 'Valid' -and (Get-PeLayout ([IO.File]::ReadAllBytes($path))).Size -eq 0
  }
  # Signed both ways: a signature in the file, and Windows answers from a catalog.
  $both = Find-File @('kernel32.dll', 'ntdll.dll', 'KernelBase.dll', 'advapi32.dll', 'user32.dll', 'msvcrt.dll', 'bcrypt.dll', 'ntoskrnl.exe' | ForEach-Object { Join-Path $system $_ }) {
    param($path)
    $signature = Get-AuthenticodeSignature -LiteralPath $path
    "$($signature.Status)" -eq 'Valid' -and "$($signature.SignatureType)" -eq 'Catalog' -and
    (Get-PeLayout ([IO.File]::ReadAllBytes($path))).Size -gt 0
  }
  Write-Host "Signed file: $signed"
  Write-Host "File signed by catalog only: $catalog"
  Write-Host "File signed in the file and by catalog: $both"
  Assert (($signed -and $catalog) -or $env:CI -ne 'true') 'A test file is missing. In CI that is a failure.'
  if (-not ($signed -and $catalog)) {
    Write-Host 'SKIPPED: not every test file is here. CI runs these tests.'
    return
  }

  $library = Join-Path $work 'library.dll'
  Add-Type -TypeDefinition 'public class CheckPackageSignaturesFixture { }' -OutputAssembly $library -OutputType Library

  Assert (Test-Path -LiteralPath $check) 'tools/signing/check-package-signatures.ps1 is missing.'

  $certificate = (Get-AuthenticodeSignature -LiteralPath $signed).SignerCertificate
  $thumbprint = $certificate.Thumbprint
  $subjects = @($certificate.Subject, $certificate.GetNameInfo('SimpleName', $false), 'CN=') | Where-Object { $_ }
  $thumbprintFile = New-TextFile "$thumbprint`r`n"

  $changed = Join-Path $work 'changed.exe'
  Copy-Changed $signed $changed
  $text = New-TextFile 'not a program'

  # ---- the plain check ----

  Test-Case 'a correct package' {
    $package = New-Package ([ordered]@{
        'app/Library.dll' = $library; 'app/tool.exe' = $library; 'app/signed.exe' = $signed
        'app/script.ps1' = $text; 'app/readme.txt' = $text })
    $run = Assert-Accepted @{ Path = $package; ListPath = (New-List @((New-Entry 'app/Library.dll' 'ours'), (New-Entry 'app/tool.exe'))) }
    $returned = @($run.Returned | ForEach-Object { "$($_.path)=$($_.maker)" }) -join ';'
    Assert ($returned -ceq 'app/Library.dll=ours;app/tool.exe=other') "returned '$returned'."
    foreach ($line in 'app/Library.dll (ours)', 'app/tool.exe (other)') { Assert ($run.Printed.Contains($line)) "did not print '$line'." }
    Assert (-not $run.Printed.Contains('app/signed.exe') -and -not $run.Printed.Contains('app/script.ps1')) 'printed a signed file or a script as unsigned.'
  }

  Test-Case 'a list with one entry' {
    $run = Assert-Accepted @{ Path = (New-Package @{ 'app/Library.dll' = $library }); ListPath = (New-List @(New-Entry 'app/Library.dll')) }
    Assert ($run.Returned -is [array] -and $run.Returned.Count -eq 1) 'one entry did not come back as an array.'
  }

  Test-Case 'an unsigned library that is not listed' {
    Assert-Refused @{ Path = (New-Package @{ 'app/Extra.dll' = $library }); ListPath = (New-List) } 1 'app/Extra.dll: has no signature and is not on the list'
  }

  Test-Case 'a program file with another extension' {
    Assert-Refused @{ Path = (New-Package @{ 'app/Extra.bin' = $library }); ListPath = (New-List) } 1 'app/Extra.bin: has no signature and is not on the list'
  }

  Test-Case 'a hidden file' {
    $package = New-Package @{ 'app/Hidden.dll' = $library }
    (Get-Item -LiteralPath (Join-Path $package 'app\Hidden.dll')).Attributes = 'Hidden'
    Assert-Refused @{ Path = $package; ListPath = (New-List) } 1 'app/Hidden.dll: has no signature'
  }

  Test-Case 'a listed file that is missing' {
    Assert-Refused @{ Path = (New-Package @{ 'app/readme.txt' = $text }); ListPath = (New-List @(New-Entry 'app/Gone.dll')) } 1 'app/Gone.dll: is on the list but not in the package'
  }

  Test-Case 'a listed file that has a signature' {
    Assert-Refused @{ Path = (New-Package @{ 'app/signed.exe' = $signed }); ListPath = (New-List @(New-Entry 'app/signed.exe')) } 1 'app/signed.exe: is on the list but already has a signature'
  }

  Test-Case 'a signature that is not valid' {
    Assert-Refused @{ Path = (New-Package @{ 'app/changed.exe' = $changed }); ListPath = (New-List) } 1 'app/changed.exe: Windows does not report its signature as valid (HashMismatch)'
  }

  Test-Case 'a file that only a catalog signs' {
    $package = New-Package @{ 'app/system.exe' = $catalog }
    Assert ("$((Get-AuthenticodeSignature -LiteralPath (Join-Path $package 'app\system.exe')).Status)" -eq 'Valid') 'Windows does not accept the copy, so the case proves nothing.'
    Assert-Refused @{ Path = $package; ListPath = (New-List) } 1 'app/system.exe: has no signature and is not on the list'
    $null = Assert-Accepted @{ Path = $package; ListPath = (New-List @(New-Entry 'app/system.exe')) }
  }

  if ($both) {
    Test-Case 'a signature in the file, answered from a catalog' {
      $run = Assert-Accepted @{ Path = (New-Package @{ 'app/both.dll' = $both }); ListPath = (New-List) }
      Assert ($run.Printed.Contains('checked against a catalog: 1.')) "did not count the catalog answer: $($run.Printed)"
      $copy = Join-Path $work 'both-changed.dll'
      Copy-Changed $both $copy
      Assert-Refused @{ Path = (New-Package @{ 'app/both.dll' = $copy }); ListPath = (New-List) } 1 'app/both.dll: Windows does not report its signature as valid'
    }
  } else { Write-Host 'SKIPPED: no file signed in the file and by catalog here.' }

  Test-Case 'fewer than five directory entries' {
    $bytes = [IO.File]::ReadAllBytes($signed)
    [Array]::Copy([BitConverter]::GetBytes([int] 4), 0, $bytes, (Get-PeLayout $bytes).Count, 4)
    $few = Join-Path $work 'few.exe'
    [IO.File]::WriteAllBytes($few, $bytes)
    $null = Assert-Accepted @{ Path = (New-Package @{ 'app/few.exe' = $few }); ListPath = (New-List @(New-Entry 'app/few.exe')) }
  }

  Test-Case 'a path that differs only in case' {
    Assert-Refused @{ Path = (New-Package @{ 'app/Library.dll' = $library }); ListPath = (New-List @(New-Entry 'app/library.dll')) } 2 @(
      'app/Library.dll: has no signature and is not on the list', 'app/library.dll: is on the list but not in the package')
  }

  Test-Case 'a text file named as a program or library' {
    Assert-Refused @{ Path = (New-Package ([ordered]@{ 'app/text.dll' = $text; 'app/text.EXE' = $text })); ListPath = (New-List) } 2 @(
      'app/text.dll: is an .exe or .dll but not a program file', 'app/text.EXE: is an .exe or .dll but not a program file')
  }

  Test-Case 'several problems at once' {
    Assert-Refused @{ Path = (New-Package @{ 'app/Extra.dll' = $library }); ListPath = (New-List @(New-Entry 'app/Gone.dll')) } 2 @(
      'app/Extra.dll: has no signature', 'app/Gone.dll: is on the list but not in the package')
  }

  # ---- the list ----

  Test-Case 'an unknown maker' {
    foreach ($maker in 'theirs', 'Ours') {
      Assert-Refused @{ Path = (New-Package @{ 'app/Library.dll' = $library }); ListPath = (New-List @(New-Entry 'app/Library.dll' $maker)) } 1 "app/Library.dll: the maker in the list must be 'ours' or 'other'"
    }
  }

  Test-Case 'a path twice' {
    Assert-Refused @{ Path = (New-Package @{ 'app/Library.dll' = $library }); ListPath = (New-List @((New-Entry 'app/Library.dll'), (New-Entry 'app/Library.dll'))) } 1 'app/Library.dll: is on the list twice'
  }

  Test-Case 'a backslash' {
    Assert-Refused @{ Path = (New-Package @{ 'app/Library.dll' = $library }); ListPath = (New-List @(New-Entry 'app\Library.dll')) } 2 'app\Library.dll: write the path in the list with forward slashes'
  }

  Test-Case 'an entry with another field' {
    $entry = [pscustomobject]@{ path = 'app/Library.dll'; maker = 'other'; reason = 'x' }
    Assert-Refused @{ Path = (New-Package @{ 'app/Library.dll' = $library }); ListPath = (New-List @($entry)) } 2 'Entry 1 of the list must hold a path and a maker, and nothing else'
  }

  Test-Case 'a list that is no array' {
    $run = Invoke-Check @{ Path = (New-Package @{ 'app/Library.dll' = $library }); ListPath = (New-TextFile '{ "path": "app/Library.dll", "maker": "other" }') }
    Assert ("$($run.Message)".Contains('The list is not a JSON array')) "got: $($run.Message)"
  }

  Test-Case 'the list in the repository' {
    $entries = Get-Content -LiteralPath $list -Raw | ConvertFrom-Json
    $files = [ordered]@{}
    foreach ($entry in $entries) {
      Assert ($entry.path.StartsWith('app/', [StringComparison]::Ordinal)) "$($entry.path) is not under app/."
      $files[$entry.path] = $library
    }
    $run = Assert-Accepted @{ Path = (New-Package $files) }
    Assert ($run.Returned.Count -eq $files.Count -and $files.Count -gt 0) "returned $($run.Returned.Count) of $($files.Count)."
  }

  # ---- after signing ----

  $signedEntries = @((New-Entry 'app/ours.exe' 'ours'), (New-Entry 'app/other.dll'))
  $signedPackage = New-Package ([ordered]@{ 'app/ours.exe' = $signed; 'app/other.dll' = $signed })
  function New-After([string] $Package, [object[]] $Entries, [string] $Thumbprints = $thumbprintFile) {
    return @{ Path = $Package; ListPath = (New-List $Entries); AfterSigning = $true; ThumbprintPath = $Thumbprints }
  }

  Test-Case 'after signing, the expected certificate' {
    $run = Assert-Accepted (New-After $signedPackage $signedEntries)
    Assert ($run.Returned.Count -eq 2) "returned $($run.Returned.Count) of 2."
    foreach ($line in 'app/ours.exe (ours)', 'app/other.dll (other)') { Assert ($run.Printed.Contains($line)) "did not print '$line'." }
    $null = Assert-Accepted (New-After $signedPackage $signedEntries (New-TextFile $thumbprint.ToLowerInvariant()))
  }

  Test-Case 'after signing, unsigned listed files' {
    Assert-Refused (New-After (New-Package ([ordered]@{ 'app/ours.exe' = $library; 'app/other.dll' = $catalog })) $signedEntries) 2 @(
      'app/ours.exe: is on the list but has no signature', 'app/other.dll: is on the list but has no signature')
  }

  Test-Case 'after signing, another certificate' {
    Assert-Refused (New-After $signedPackage $signedEntries (New-TextFile ('A' * 40))) 2 @(
      'app/ours.exe: is not signed as expected: another certificate', 'app/other.dll: is not signed as expected: another certificate')
  }

  Test-Case 'after signing, a signature that is not valid' {
    Assert-Refused (New-After (New-Package @{ 'app/ours.exe' = $changed }) @(New-Entry 'app/ours.exe' 'ours')) 1 'app/ours.exe: is not signed as expected: status HashMismatch'
  }

  Test-Case 'after signing, the other rules still hold' {
    Assert-Refused (New-After (New-Package @{ 'app/Extra.dll' = $library; 'app/changed.exe' = $changed }) @(New-Entry 'app/Gone.dll')) 3 @(
      'app/Extra.dll: has no signature and is not on the list', 'app/changed.exe: Windows does not report its signature as valid',
      'app/Gone.dll: is on the list but not in the package')
  }

  if ($both) {
    Test-Case 'after signing, an answer from a catalog' {
      $own = (Get-AuthenticodeSignature -LiteralPath $both).SignerCertificate.Thumbprint
      Assert-Refused (New-After (New-Package @{ 'app/both.dll' = $both }) @(New-Entry 'app/both.dll') (New-TextFile $own)) 1 'type Catalog'
    }
  }

  # The timestamp is an attribute that no signature covers. Under another identifier Windows no longer sees it, and the
  # signature itself stays what it was.
  $bytes = [IO.File]::ReadAllBytes($signed)
  $layout = Get-PeLayout $bytes
  $table = [BitConverter]::ToString($bytes, $layout.Offset, $layout.Size)
  $found = [regex]::Matches($table, '06-0A-2B-06-01-04-01-82-37-03-03-01')
  if ($found.Count -eq 1) {
    Test-Case 'after signing, no timestamp' {
      $bytes[$layout.Offset + $found[0].Index / 3 + 11] = 2
      $untimed = Join-Path $work 'untimed.exe'
      [IO.File]::WriteAllBytes($untimed, $bytes)
      $signature = Get-AuthenticodeSignature -LiteralPath $untimed
      Write-Host "Without its timestamp Windows reports: $($signature.Status)"
      Assert (-not $signature.TimeStamperCertificate) 'Windows still finds a timestamp.'
      $run = Invoke-Check (New-After (New-Package @{ 'app/ours.exe' = $untimed }) @(New-Entry 'app/ours.exe' 'ours'))
      Assert ("$($run.Message)".Contains('no timestamp')) "got: $($run.Message)"
    }
  } else { Write-Host "SKIPPED: the signed file holds $($found.Count) RFC 3161 timestamps, so there is no case without one." }

  Test-Case 'after signing, no usable thumbprint' {
    $missing = Join-Path $work 'no-thumbprint.txt'
    foreach ($file in (New-TextFile 'REPLACE-WITH-THE-CERTIFICATE-THUMBPRINT'), (New-TextFile ('Z' * 40)), $missing) {
      $run = Invoke-Check (New-After $signedPackage $signedEntries $file)
      Assert ("$($run.Message)".Contains('40 hexadecimal characters')) "got: $($run.Message)"
    }
  }

  Test-Case 'after signing, the thumbprint file of the repository' {
    # A file that Microsoft signed does not pass for one of the maintainer, with the placeholder or a real thumbprint.
    $parameters = New-After $signedPackage $signedEntries
    $parameters.Remove('ThumbprintPath')
    $run = Invoke-Check $parameters
    Assert ($run.Message -match 'another certificate|40 hexadecimal characters') "got: $($run.Message)"
    # And it is the file next to the script that is read.
    $folder = New-Folder
    Copy-Item -LiteralPath $check -Destination $folder
    [IO.File]::WriteAllText((Join-Path $folder 'certificate-thumbprint.txt'), $thumbprint)
    $null = Assert-Accepted $parameters (Join-Path $folder 'check-package-signatures.ps1')
  }

  # ---- under a module path inherited from PowerShell 7 or Git Bash (#452) ----

  Test-Case 'an inherited module path' {
    $foreign = New-Folder
    $null = New-Item -ItemType Directory -Path (Join-Path $foreign 'Microsoft.PowerShell.Security')
    [IO.File]::WriteAllText((Join-Path $foreign 'Microsoft.PowerShell.Security\Microsoft.PowerShell.Security.psm1'),
      "function Get-AuthenticodeSignature { throw 'stand-in module' }")
    $package = New-Package @{ 'app/signed.exe' = $signed }
    $savedModulePath = $env:PSModulePath
    try {
      $env:PSModulePath = "$foreign;$savedModulePath"
      $output = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $check -Path $package -ListPath (New-List)
      Assert ($LASTEXITCODE -eq 0) "a good package is refused: $output"
    } finally { $env:PSModulePath = $savedModulePath }
  }

  # ---- the step in the release workflow ----

  Test-Case 'the step in the job installer' {
    $workflow = (Get-Content -LiteralPath (Join-Path $root '.github\workflows\package-release.yml') -Raw) -replace '\r\n', "`n"
    $code = $workflow -replace '(?m)^[ \t]*#.*\n', ''
    $job = [regex]::Match($code, '(?ms)^  installer:\n.*?(?=^  \w[\w-]*:$)').Value
    $parts = $job -split '(?m)^    steps:$'
    Assert ($parts.Count -eq 2) 'there is no job installer with steps.'
    Assert ($parts[0] -notmatch '(?m)^    (if|continue-on-error):') 'the job installer can be skipped or can fail unnoticed.'
    $steps = @($parts[1] -split '(?m)^(?=      - )' | Where-Object { $_.Trim() } | ForEach-Object { $_.TrimEnd() })
    $names = @($steps | ForEach-Object { [regex]::Match($_, '\A      - (name: )?([^\n]*)').Groups[2].Value })
    $at = [array]::IndexOf($names, 'Check the signatures in the package')
    Assert ($at -gt 0) 'the job installer has no step that checks the signatures in the package.'
    Assert ($names[$at - 1] -ceq 'Extract the release archive' -and $names[$at + 1] -ceq 'Install Inno Setup') "the step is not between the extraction and Inno Setup: $($names -join ', ')."
    # The whole step, so that it has no condition and passes no parameter that turns the check into another one.
    $expected = @'
      - name: Check the signatures in the package
        shell: powershell
        run: $null = .\tools\signing\check-package-signatures.ps1 -Path release
'@ -replace '\r\n', "`n"
    Assert ($steps[$at] -ceq $expected) "the step is not the expected text: $($steps[$at])"
    foreach ($parameter in '-ListPath', '-ThumbprintPath') {
      Assert (-not $code.Contains($parameter)) "the workflow passes $parameter."
    }
    # After signing: once, in the job signed, which needs the job that signs.
    Assert (([regex]::Matches($code, '-AfterSigning')).Count -eq 1) 'the workflow does not run the check with -AfterSigning exactly once.'
    $signed = [regex]::Match($code, '(?ms)^  signed:\n.*?(?=^  \w[\w-]*:$)').Value
    Assert ($signed -match '(?m)^    needs: \[[^\]\n]*\bsign\b[^\]\n]*\]$') 'the job signed does not come after the job sign.'
    Assert ($signed -match '(?m)^[ \t]*(\$null = )?\.\\tools\\signing\\check-package-signatures\.ps1 -Path \S.* -AfterSigning$') 'the job signed does not run the check with -AfterSigning.'
    $build = [regex]::Match($code, '(?ms)^  build:\n.*?(?=^  \w[\w-]*:$)').Value
    Assert ($build -and -not ($build -match 'tools[/\\]signing')) 'the build job takes a file of tools/signing into the package.'
  }

  Assert ($failures.Count -eq 0) "$($failures.Count) case(s) failed, $($script:passed) passed:`n$($failures -join "`n")"
  Write-Host "check-package-signatures.ps1 passed $($script:passed) cases."
} finally {
  Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
