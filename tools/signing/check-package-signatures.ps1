# Checks that the programs and libraries of an extracted release package that carry no signature are exactly the ones on
# unsigned-files.json, and that Windows accepts the signature of every other one (#811). Reports every problem at once,
# prints the unsigned files and returns the list as objects with a path and a maker.
#
# With -AfterSigning every listed file, ours and those of other makers, must have a valid, timestamped signature of the
# certificate whose thumbprint certificate-thumbprint.txt holds. The job signed of package-release.yml passes it.
#
# Every file with a Windows program header counts, whatever its extension, and every .exe and .dll. PowerShell scripts do
# not count (ADR-0031). Whether a file is signed is read from its own certificate table, because Windows also accepts a
# file through a catalog. Not covered: what is packed inside a single-file program. Workflow logs are public, so nothing
# here prints the name in a certificate.
param(
  [Parameter(Mandatory = $true)][string] $Path,
  # For the tests; without it the checked-in list next to this script.
  [string] $ListPath,
  [switch] $AfterSigning,
  # For the tests; without it the checked-in file next to this script.
  [string] $ThumbprintPath
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# The given number of bytes at a position, or nothing when the file is too short for them.
function Read-At([IO.Stream] $Stream, [long] $At, [int] $Count) {
  if ($At + $Count -gt $Stream.Length) { return $null }
  $buffer = New-Object byte[] $Count
  $Stream.Position = $At
  $read = 0
  while ($read -lt $Count) {
    $got = $Stream.Read($buffer, $read, $Count - $read)
    if ($got -le 0) { return $null }
    $read += $got
  }
  return , $buffer
}

# Nothing for a file that is no program file; otherwise whether it has a certificate table.
function Test-CertificateTable([string] $File) {
  $stream = [IO.File]::OpenRead($File)
  try {
    $dos = Read-At $stream 0 64
    if ($null -eq $dos -or $dos[0] -ne 0x4D -or $dos[1] -ne 0x5A) { return $null }
    $header = [long] [BitConverter]::ToUInt32($dos, 0x3C)
    # The PE signature, the file header and the first field of the optional header.
    $start = Read-At $stream $header 26
    if ($null -eq $start -or [BitConverter]::ToUInt32($start, 0) -ne 0x4550) { return $null }
    switch ([BitConverter]::ToUInt16($start, 24)) {
      0x10B { $directories = $header + 24 + 96 }
      0x20B { $directories = $header + 24 + 112 }
      default { return $null }
    }
    $count = Read-At $stream ($directories - 4) 4
    if ($null -eq $count) { return $null }
    # The certificate table is the fifth directory entry. With fewer there is no place for one.
    if ([BitConverter]::ToUInt32($count, 0) -lt 5) { return $false }
    $entry = Read-At $stream ($directories + 32) 8
    if ($null -eq $entry) { return $null }
    return [BitConverter]::ToUInt32($entry, 0) -ne 0 -and [BitConverter]::ToUInt32($entry, 4) -ne 0
  } finally {
    $stream.Dispose()
  }
}

# Windows PowerShell started from PowerShell 7 or Git Bash inherits their module folders first, and then the module with
# Get-AuthenticodeSignature does not load (#452). So its own module folder, while this script runs.
$savedModulePath = $env:PSModulePath
try {
  if ($PSVersionTable.PSEdition -eq 'Desktop') { $env:PSModulePath = Join-Path $PSHOME 'Modules' }

  if (-not $ListPath) { $ListPath = Join-Path $PSScriptRoot 'unsigned-files.json' }
  if ($AfterSigning) {
    if (-not $ThumbprintPath) { $ThumbprintPath = Join-Path $PSScriptRoot 'certificate-thumbprint.txt' }
    $thumbprint = ''
    if (Test-Path -LiteralPath $ThumbprintPath -PathType Leaf) {
      $thumbprint = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $ThumbprintPath).ProviderPath).Trim()
    }
    if ($thumbprint -notmatch '\A[0-9A-Fa-f]{40}\z') {
      throw "The thumbprint file $(Split-Path -Leaf $ThumbprintPath) is missing or does not hold 40 hexadecimal characters."
    }
  }

  $problems = New-Object System.Collections.ArrayList

  # ---- the list ----

  $json = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $ListPath).ProviderPath)
  if (-not $json.TrimStart().StartsWith('[')) { throw 'The list is not a JSON array.' }
  # Assigned before the loop: Windows PowerShell hands a JSON array on as one object.
  $parsed = ConvertFrom-Json -InputObject $json
  # Ordinal: paths that differ only in case are different paths here.
  $expected = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::Ordinal)
  $listed = New-Object System.Collections.ArrayList
  $number = 0
  foreach ($entry in $parsed) {
    $number++
    $fields = @(if ($null -ne $entry) { $entry.PSObject.Properties | ForEach-Object { $_.Name } })
    if ($fields.Count -ne 2 -or $fields -cnotcontains 'path' -or $fields -cnotcontains 'maker' -or $entry.path -isnot [string] -or $entry.maker -isnot [string]) {
      $null = $problems.Add("Entry $number of the list must hold a path and a maker, and nothing else. Correct the entry.")
    } elseif ($entry.path.Contains('\')) {
      $null = $problems.Add("$($entry.path): write the path in the list with forward slashes.")
    } elseif ($expected.ContainsKey($entry.path)) {
      $null = $problems.Add("$($entry.path): is on the list twice. Remove one of the lines.")
    } else {
      if (@('ours', 'other') -cnotcontains $entry.maker) {
        $null = $problems.Add("$($entry.path): the maker in the list must be 'ours' or 'other'.")
      }
      $expected.Add($entry.path, $entry)
      $null = $listed.Add($entry)
    }
  }

  # ---- the package ----

  # One source for the root and the paths under it, so that a short (8.3) form of the folder does not matter.
  $package = (Resolve-Path -LiteralPath $Path).ProviderPath.TrimEnd('\')
  $files = [IO.Directory]::GetFiles($package, '*', [IO.SearchOption]::AllDirectories)
  [Array]::Sort($files, [StringComparer]::Ordinal)
  $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
  $printed = New-Object System.Collections.ArrayList
  $programs = 0
  $catalogAnswers = 0
  foreach ($file in $files) {
    $name = $file.Substring($package.Length + 1).Replace('\', '/')
    $table = Test-CertificateTable $file
    if ($null -eq $table) {
      if (@('.exe', '.dll') -contains [IO.Path]::GetExtension($file)) {
        $null = $seen.Add($name)
        $null = $problems.Add("${name}: is an .exe or .dll but not a program file. Rename it or keep it out of the package.")
      }
      continue
    }
    $programs++
    $null = $seen.Add($name)
    $entry = $null
    $onList = $expected.TryGetValue($name, [ref] $entry)
    $signature = $null
    if ($table) {
      $signature = Get-AuthenticodeSignature -LiteralPath $file
      if ("$($signature.SignatureType)" -eq 'Catalog') { $catalogAnswers++ }
    }

    if (-not $table) {
      if (-not $AfterSigning) { $null = $printed.Add("$name ($(if ($onList) { $entry.maker } else { 'not on the list' }))") }
      if (-not $onList) {
        $null = $problems.Add("${name}: has no signature and is not on the list. Add it to tools/signing/unsigned-files.json with maker 'ours' or 'other', or ship a signed file.")
      } elseif ($AfterSigning) {
        $null = $problems.Add("${name}: is on the list but has no signature. Sign it with the expected certificate.")
      }
    } elseif ($AfterSigning -and $onList) {
      $wrong = @(
        if ("$($signature.Status)" -ne 'Valid') { "status $($signature.Status)" }
        # A catalog can make a file valid without regard to the signature inside it.
        if ("$($signature.SignatureType)" -ne 'Authenticode') { "type $($signature.SignatureType)" }
        if (-not $signature.SignerCertificate -or $signature.SignerCertificate.Thumbprint -ne $thumbprint) { 'another certificate' }
        if (-not $signature.TimeStamperCertificate) { 'no timestamp' }
      )
      if ($wrong.Count -gt 0) {
        $null = $problems.Add("${name}: is not signed as expected: $($wrong -join ', '). Sign it again with the expected certificate and a timestamp.")
      } else {
        $null = $printed.Add("$name ($($entry.maker))")
      }
    } elseif ($onList) {
      $null = $problems.Add("${name}: is on the list but already has a signature. Remove its line from the list.")
    } elseif ("$($signature.Status)" -ne 'Valid') {
      $null = $problems.Add("${name}: Windows does not report its signature as valid ($($signature.Status)). Replace the file with one whose signature is valid.")
    }
  }
  foreach ($entry in $listed) {
    if (-not $seen.Contains($entry.path)) {
      $null = $problems.Add("$($entry.path): is on the list but not in the package. Remove its line from the list.")
    }
  }

  # ---- the result ----

  $what = if ($AfterSigning) { 'Listed files signed as expected' } else { 'Unsigned program files' }
  Write-Host "${what}: $($printed.Count) of $programs program files."
  foreach ($line in $printed) { Write-Host "  $line" }
  Write-Host "Signed files that Windows checked against a catalog: $catalogAnswers."
  if ($problems.Count -gt 0) {
    throw "The package does not match the list of unsigned files ($($problems.Count) problem(s)):`n- $($problems -join "`n- ")"
  }
  return , $listed.ToArray()
} finally {
  $env:PSModulePath = $savedModulePath
}
