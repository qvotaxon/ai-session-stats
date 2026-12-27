# Answers before a release is published: will an installed 1.12.2 accept this update (#822)? It takes the verifier and the
# code of update-release.ps1 out of the published archive of 1.12.2 and applies them to a release: the form of the tag, the
# checksum file, the build provenance, the files the updater looks for and the version. Then it changes one byte in a
# copy, with a matching checksum file, and demands that the provenance check refuses that copy. Throws on the first
# thing that is wrong.
#
# update-release.ps1 is never run as a whole, which would start a real update: its functions and the statements of its
# inline checks are taken out with the PowerShell parser. Runs in Windows PowerShell 5.1 and needs no token or login.
param(
  [Parameter(Mandatory = $true)][string] $ArchivePath,
  [Parameter(Mandatory = $true)][string] $ChecksumPath,
  [Parameter(Mandatory = $true)][string] $BundlePath,
  # The release tag (v1.13.0) and the commit it points to.
  [Parameter(Mandatory = $true)][string] $Tag,
  [Parameter(Mandatory = $true)][string] $Commit
)

# The code of 1.12.2 was not written for strict mode, and the caller's mode is inherited.
Set-StrictMode -Off
$ErrorActionPreference = 'Stop'

function Get-ArchiveSha256([string] $Path) {
  $hasher = [Security.Cryptography.SHA256]::Create()
  $stream = [IO.File]::OpenRead($Path)
  try {
    return [BitConverter]::ToString($hasher.ComputeHash($stream)).Replace('-', '')
  } finally {
    $stream.Dispose()
    $hasher.Dispose()
  }
}

# The functions of the updater and the statements of its inline checks, as script blocks. Stops unless the script has
# exactly the shape that these rules were written for.
function Get-UpdaterParts([string] $Path) {
  $tokens = $null
  $errors = $null
  $ast = [Management.Automation.Language.Parser]::ParseFile($Path, [ref] $tokens, [ref] $errors)
  if ($errors.Count -gt 0) { throw 'update-release.ps1 of 1.12.2 does not parse.' }
  $top = @($ast.EndBlock.Statements)
  $functions = @($top | Where-Object { $_ -is [Management.Automation.Language.FunctionDefinitionAst] })
  $tries = @($top | Where-Object { $_ -is [Management.Automation.Language.TryStatementAst] })
  if ($tries.Count -ne 1) { throw 'update-release.ps1 of 1.12.2 does not have exactly one main try block.' }
  $statements = @($tries[0].Body.Statements)

  # The index of the one direct statement of the try block that is the 'if' throwing this message.
  function Find-Check([string] $Message) {
    $throws = @($tries[0].Body.FindAll({
          param($node)
          $node -is [Management.Automation.Language.ThrowStatementAst] -and $node.Pipeline -and
          $node.Pipeline.Extent.Text.Trim([char] "'") -ceq $Message
        }, $true))
    if ($throws.Count -eq 1) {
      $parent = $throws[0].Parent
      while ($parent -and $parent -isnot [Management.Automation.Language.IfStatementAst]) { $parent = $parent.Parent }
      for ($i = 0; $i -lt $statements.Count; $i++) {
        if ([object]::ReferenceEquals($statements[$i], $parent)) { return $i }
      }
    }
    throw "Not exactly one 'if' of the main try block throws '$Message'."
  }

  # The statements from the assignment of a variable up to the 'if' at an index.
  function Get-Block([int] $End, [string] $Variable, [int] $Count) {
    $start = $End - $Count + 1
    $first = if ($start -ge 0) { $statements[$start] }
    if ($first -isnot [Management.Automation.Language.AssignmentStatementAst] -or $first.Left.Extent.Text -cne $Variable) {
      throw "The check does not start with $Variable $Count statements before its end."
    }
    return @($statements[$start..$End])
  }

  $invalid = Find-Check 'The release checksum file is invalid.'
  $hash = Find-Check 'The downloaded release failed its SHA-256 check.'
  $complete = Find-Check 'The verified release archive does not contain a complete application.'
  # The test of the tag is one 'if' of its own.
  $tagTest = Find-Check 'The requested release tag is invalid.'
  $checksum = Get-Block $hash '$checksumText' 5
  if ($invalid -le ($hash - 5) -or $invalid -ge $hash) { throw 'The checksum check does not hold the test of the checksum file.' }
  $files = Get-Block $complete '$newAppPath' 2

  $join = { param($nodes) [scriptblock]::Create(($nodes | ForEach-Object { $_.Extent.Text }) -join "`n") }
  return @{
    Functions = & $join $functions
    Tag       = & $join $statements[$tagTest]
    Checksum  = & $join $checksum
    Files     = & $join $files
  }
}

# The tag, by the 'if' of the updater, which reads this variable.
function Test-RequestedTag($Parts, [string] $ExpectedTag) {
  . $Parts.Tag
}

# The checksum file, by the five statements of the updater, which read these two variables.
function Test-ChecksumFile($Parts, [string] $archivePath, [string] $checksumPath) {
  . $Parts.Checksum
}

# The nine files, by the two statements of the updater, which read this variable.
function Test-ApplicationFiles($Parts, [string] $packageRoot) {
  . $Parts.Files
}

# Passes only when the provenance check itself refuses. A timeout, a missing bundle or a verifier that does not start
# says nothing about the changed byte.
function Assert-TamperedCopyRefused([scriptblock] $Verify) {
  $refusal = $null
  try { $null = & $Verify } catch { $refusal = $_.Exception.Message }
  if ($null -eq $refusal) { throw 'The provenance check of 1.12.2 accepted an archive with a changed byte.' }
  if (-not $refusal.StartsWith('The downloaded release failed build provenance verification', [StringComparison]::Ordinal)) {
    throw "The changed copy was not refused by the provenance check: $refusal"
  }
}

$publishedUrl = 'https://github.com/qvotaxon/ai-session-stats/releases/download/v1.12.2/SessionInsights-win-x64.zip'
$publishedSha256 = '22A04702733685FA7D95B66A59627BC17866298787D56E18AFCD92AFC2EACC2E'

$archive = (Resolve-Path -LiteralPath $ArchivePath).ProviderPath
$checksum = (Resolve-Path -LiteralPath $ChecksumPath).ProviderPath
# A full path that need not exist: the updater itself reports a missing bundle.
$bundle = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($BundlePath)

# A short name: the archive holds long paths.
$work = Join-Path ([IO.Path]::GetTempPath()) ('o-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$null = New-Item -ItemType Directory -Path $work
# No token and no login, as on a user's computer.
$loginNames = 'GH_TOKEN', 'GITHUB_TOKEN', 'GH_ENTERPRISE_TOKEN', 'GITHUB_ENTERPRISE_TOKEN', 'GH_CONFIG_DIR'
$saved = @{}
foreach ($name in $loginNames) { $saved[$name] = [Environment]::GetEnvironmentVariable($name) }
try {
  foreach ($name in $loginNames) { [Environment]::SetEnvironmentVariable($name, $null) }
  $env:GH_CONFIG_DIR = Join-Path $work 'gh'
  $null = New-Item -ItemType Directory -Path $env:GH_CONFIG_DIR

  # Windows PowerShell 5.1 draws a progress bar that makes a download very slow, and may not offer TLS 1.2 by itself.
  $ProgressPreference = 'SilentlyContinue'
  [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
  $published = Join-Path $work 'published.zip'
  Invoke-WebRequest -Uri $publishedUrl -OutFile $published -UseBasicParsing
  if ((Get-ArchiveSha256 $published) -ne $publishedSha256) { throw 'The download is not the published archive of v1.12.2.' }

  Add-Type -AssemblyName System.IO.Compression.FileSystem
  $old = Join-Path $work 'old'
  $null = New-Item -ItemType Directory -Path $old
  $zip = [IO.Compression.ZipFile]::OpenRead($published)
  try {
    foreach ($entry in 'tools/gh.exe', 'tools/trusted_root.jsonl', 'app/update-release.ps1') {
      [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($entry), (Join-Path $old (Split-Path -Leaf $entry)))
    }
  } finally {
    $zip.Dispose()
  }

  # What the code of the updater reads besides the variables of the two checks.
  $repository = 'qvotaxon/ai-session-stats'
  $toolsRoot = $old
  $logPath = Join-Path $work 'update.log'
  $parts = Get-UpdaterParts (Join-Path $old 'update-release.ps1')
  . $parts.Functions

  Test-RequestedTag $parts $Tag
  Write-Host 'PASS: the form of the tag.'
  Test-ChecksumFile $parts $archive $checksum
  Write-Host 'PASS: the checksum file.'
  $null = Test-ReleaseProvenance $archive $bundle $Commit
  Write-Host 'PASS: the build provenance.'
  $new = Join-Path $work 'new'
  [IO.Compression.ZipFile]::ExtractToDirectory($archive, $new)
  Test-ApplicationFiles $parts $new
  Write-Host 'PASS: the files of a complete application.'
  Assert-ArchiveVersion $Tag (Get-AppVersion (Join-Path $new 'app\SessionInsights.Web.dll'))
  Write-Host "PASS: the version is $Tag."

  # The verifier accepted the archive above, so a refusal of the copy is about the changed byte.
  $copy = Join-Path $work 'changed.zip'
  [IO.File]::Copy($archive, $copy)
  $stream = [IO.File]::Open($copy, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite)
  try {
    $stream.Position = [long] ($stream.Length / 2)
    $byte = $stream.ReadByte()
    $stream.Position -= 1
    $stream.WriteByte($byte -bxor 1)
  } finally {
    $stream.Dispose()
  }
  $copyChecksum = "$copy.sha256"
  [IO.File]::WriteAllText($copyChecksum, "$((Get-ArchiveSha256 $copy).ToLowerInvariant())  SessionInsights-win-x64.zip")
  Test-ChecksumFile $parts $copy $copyChecksum
  Assert-TamperedCopyRefused { Test-ReleaseProvenance $copy $bundle $Commit }
  Write-Host 'PASS: a copy with one changed byte is refused by the provenance check.'
} finally {
  foreach ($name in $loginNames) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
  Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host "The updater of 1.12.2 accepts this release archive as $Tag."
