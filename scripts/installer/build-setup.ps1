# Compiles Setup in the same way in every job (#822), so that two machines give equal bytes. Runs in Windows PowerShell 5.1.
#
# The folders are fixed under RUNNER_TEMP, so they are the same in every job. Before the call the caller puts the package
# tree (app, scripts, tools) in setup-source. The result and the tree manifest go to built. setup-uninstaller holds the
# uninstaller file for a signed uninstaller, in three modes:
#   Unsigned           Setup with an unsigned uninstaller.
#   WriteUninstaller   The first compile: it stops on purpose after writing uninst-*.e32, which is then signed.
#   SignedUninstaller  The second compile, which takes the signed file of the same name.
param(
  [Parameter(Mandatory = $true)][ValidateSet('Unsigned', 'WriteUninstaller', 'SignedUninstaller')][string] $Mode,
  # The time of every file and folder, with an offset (2026-01-02T03:04:05+00:00), so that it is the same on every machine.
  [Parameter(Mandatory = $true)][string] $Time,
  [Parameter(Mandatory = $true)][string] $AppVersion,
  # The manifest of another compile. When it differs from this tree, nothing is compiled.
  [string] $CompareManifestPath,
  # For the tests; without it the Inno Setup that install-inno-setup.ps1 installs.
  [string] $CompilerPath
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not $env:RUNNER_TEMP) { throw 'RUNNER_TEMP is not set.' }
if ($Time -notmatch '(Z|[+-]\d{2}:\d{2})\z') { throw 'The time needs an offset, such as 2026-01-02T03:04:05+00:00.' }
$utc = [DateTimeOffset]::Parse($Time, [Globalization.CultureInfo]::InvariantCulture).UtcDateTime
if (-not $CompilerPath) { $CompilerPath = Join-Path $env:RUNNER_TEMP 'InnoSetup\ISCC.exe' }

$source = Join-Path $env:RUNNER_TEMP 'setup-source'
$uninstallerFolder = Join-Path $env:RUNNER_TEMP 'setup-uninstaller'
$built = Join-Path $env:RUNNER_TEMP 'built'
$setup = Join-Path $built 'SessionInsights-Setup.exe'
$manifestPath = Join-Path $built 'tree-manifest.txt'

if (-not (Test-Path -LiteralPath $source -PathType Container)) { throw 'There is no package tree in RUNNER_TEMP\setup-source.' }
# An empty value, such as an unset variable of a workflow, must not switch the comparison off.
if ($PSBoundParameters.ContainsKey('CompareManifestPath') -and [string]::IsNullOrWhiteSpace($CompareManifestPath)) {
  throw '-CompareManifestPath is empty. Give the manifest of the other compile, or leave the parameter out.'
}
# Read before this run writes its own manifest, which may have the same path.
$compare = $null
if ($CompareManifestPath) {
  $compare = [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $CompareManifestPath).ProviderPath)
}
$null = New-Item -ItemType Directory -Force -Path $uninstallerFolder, $built

function Get-UninstallerFiles {
  return @([IO.Directory]::GetFiles($uninstallerFolder) | Where-Object { [IO.Path]::GetFileName($_) -like 'uninst-*.e32' })
}

# ---- times, attributes and the manifest ----

$sourceRoot = (Resolve-Path -LiteralPath $source).ProviderPath.TrimEnd('\')
$files = @([IO.Directory]::GetFiles($sourceRoot, '*', [IO.SearchOption]::AllDirectories))
$folders = @([IO.Directory]::GetDirectories($sourceRoot, '*', [IO.SearchOption]::AllDirectories))

# Hashed before the times are set: reading a file can move its last access time.
$hashes = @{}
$hasher = [Security.Cryptography.SHA256]::Create()
try {
  foreach ($file in $files) {
    $stream = [IO.File]::OpenRead($file)
    try {
      $hashes[$file] = [BitConverter]::ToString($hasher.ComputeHash($stream)).Replace('-', '')
    } finally {
      $stream.Dispose()
    }
  }
} finally {
  $hasher.Dispose()
}

foreach ($file in $files) {
  [IO.File]::SetAttributes($file, [IO.FileAttributes]::Normal)
  [IO.File]::SetCreationTimeUtc($file, $utc)
  [IO.File]::SetLastAccessTimeUtc($file, $utc)
  [IO.File]::SetLastWriteTimeUtc($file, $utc)
  # Once more: setting a time can add the Archive attribute again, and setting attributes moves no time.
  [IO.File]::SetAttributes($file, [IO.FileAttributes]::Normal)
}
# The deepest folder first and the root last, because a change inside a folder can move its time.
$deepestFirst = @($folders | Sort-Object { $_.Split('\').Count } -Descending) + $sourceRoot
foreach ($folder in $deepestFirst) {
  [IO.Directory]::SetCreationTimeUtc($folder, $utc)
  [IO.Directory]::SetLastAccessTimeUtc($folder, $utc)
  [IO.Directory]::SetLastWriteTimeUtc($folder, $utc)
}

function Get-RelativePath([string] $path) { return $path.Substring($sourceRoot.Length + 1).Replace('\', '/') }

$manifest = New-Object 'System.Collections.Generic.List[string]'
foreach ($file in $files) {
  $info = New-Object IO.FileInfo $file
  $manifest.Add((@((Get-RelativePath $file), $info.Length, $hashes[$file], $info.LastWriteTimeUtc.Ticks, $info.CreationTimeUtc.Ticks, $info.Attributes) -join "`t"))
}
foreach ($folder in $deepestFirst) {
  $name = if ($folder -ceq $sourceRoot) { './' } else { "$(Get-RelativePath $folder)/" }
  $manifest.Add("$name`t$([IO.Directory]::GetLastWriteTimeUtc($folder).Ticks)")
}
$lines = $manifest.ToArray()
# By character code, not by language.
[Array]::Sort($lines, [StringComparer]::Ordinal)
[IO.File]::WriteAllText($manifestPath, (($lines -join "`n") + "`n"), (New-Object Text.UTF8Encoding $false))

if ($null -ne $compare) {
  $given = [Collections.Generic.HashSet[string]]::new([string[]] $compare, [StringComparer]::Ordinal)
  $here = [Collections.Generic.HashSet[string]]::new([string[]] $lines, [StringComparer]::Ordinal)
  $differences = @(
    foreach ($line in $compare) { if (-not $here.Contains($line)) { "given:     $line" } }
    foreach ($line in $lines) { if (-not $given.Contains($line)) { "this tree: $line" } }
  )
  if ($differences.Count -gt 0) {
    $first = @($differences | Select-Object -First 10) -join "`n"
    throw "The package tree differs from the given manifest ($($differences.Count) line(s)), so nothing was compiled:`n$first"
  }
}

# ---- the compile ----

# Nothing from an earlier run may count as the result of this one.
if (Test-Path -LiteralPath $setup) { Remove-Item -LiteralPath $setup -Force }
if ($Mode -eq 'WriteUninstaller') {
  Get-UninstallerFiles | ForEach-Object { Remove-Item -LiteralPath $_ -Force }
} elseif ($Mode -eq 'SignedUninstaller' -and @(Get-UninstallerFiles).Count -ne 1) {
  throw 'RUNNER_TEMP\setup-uninstaller does not hold exactly one signed uninstaller file (uninst-*.e32).'
}

$arguments = @("/DAppVersion=$AppVersion", "/DSourceDir=$source")
if ($Mode -ne 'Unsigned') { $arguments += "/DSignedUninstallerDir=$uninstallerFolder" }
$arguments += "/O$built", (Join-Path $PSScriptRoot 'SessionInsights.iss')

# With 'Stop', Windows PowerShell turns the first line a program writes to stderr into an error.
$ErrorActionPreference = 'Continue'
$global:LASTEXITCODE = $null
$output = @(& $CompilerPath @arguments 2>&1 | ForEach-Object { "$_" })
$code = $global:LASTEXITCODE
$ErrorActionPreference = 'Stop'
$output | ForEach-Object { Write-Host $_ }

if ($Mode -eq 'WriteUninstaller') {
  # Only one result counts: the compiler stopped to have the uninstaller signed.
  $asked = ($output -join "`n").IndexOf('please attach your digital signature', [StringComparison]::OrdinalIgnoreCase) -ge 0
  $written = @(Get-UninstallerFiles).Count
  $hasSetup = Test-Path -LiteralPath $setup
  if ($code -isnot [int] -or $code -eq 0 -or -not $asked -or $written -ne 1 -or $hasSetup) {
    throw "The first compile did not stop as expected: exit code $code, asked for a signature: $asked, uninstaller files: $written, Setup: $hasSetup."
  }
  Write-Host 'The compiler stopped to have the uninstaller file signed, as expected.'
  return
}
if ($code -isnot [int] -or $code -ne 0) { throw "The compiler failed with exit code $code." }
if (-not (Test-Path -LiteralPath $setup -PathType Leaf)) { throw 'The compiler wrote no Setup.' }
