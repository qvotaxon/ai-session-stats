# Tests tools/signing/check-old-updater.ps1 (#822) with the published files of 1.12.2, which it downloads. No login is
# needed. The script's own download of the 1.12.2 archive is real in the first run; after that a function of this test
# hands out the copy already downloaded.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'use-windows-powershell-modules.ps1')
Add-Type -AssemblyName System.IO.Compression.FileSystem

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$check = Join-Path $root 'tools\signing\check-old-updater.ps1'
$work = Join-Path ([IO.Path]::GetTempPath()) ('ou-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$null = New-Item -ItemType Directory -Path $work

function Assert($condition, $message) { if (-not $condition) { throw $message } }

# The functions of the script, without its main body.
$tokens = $null
$errors = $null
$ast = [Management.Automation.Language.Parser]::ParseFile($check, [ref] $tokens, [ref] $errors)
foreach ($definition in $ast.EndBlock.Statements | Where-Object { $_ -is [Management.Automation.Language.FunctionDefinitionAst] }) {
  . ([scriptblock]::Create($definition.Extent.Text))
}

$tag = 'v1.12.2'
$commit = '58a1d994c458f308a3dd6cf9801f68e8cd8f3797'
$name = 'SessionInsights-win-x64.zip'
$release = "https://github.com/qvotaxon/ai-session-stats/releases/download/$tag"

# The refusal of one run of the script, or '' when it passes.
function Invoke-Check([hashtable] $Change = @{}) {
  $parameters = @{ ArchivePath = $archive; ChecksumPath = "$archive.sha256"; BundlePath = "$archive.sigstore.json"; Tag = $tag; Commit = $commit }
  foreach ($key in $Change.Keys) { $parameters[$key] = $Change[$key] }
  try {
    & $check @parameters 6>$null
    return ''
  } catch {
    return $_.Exception.Message
  }
}

function Test-Refusal([string] $What, [string] $Message, [string] $Expected) {
  Assert ($Message.Contains($Expected)) "$What was not refused with '$Expected': '$Message'"
  Write-Host "PASS: refused: $What"
}

try {
  $ProgressPreference = 'SilentlyContinue'
  [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
  $archive = Join-Path $work $name
  foreach ($suffix in '', '.sha256', '.sigstore.json') {
    Invoke-WebRequest -Uri "$release/$name$suffix" -OutFile "$archive$suffix" -UseBasicParsing
  }

  # ---- the published release ----
  $message = Invoke-Check
  Assert ($message -eq '') "The published files of 1.12.2 were refused: $message"
  Write-Host 'PASS: the published files of 1.12.2 are accepted with their own tag and commit.'

  # From here the script gets the archive of 1.12.2 from this copy. Everything the function reads is in $seen: the other
  # names it sees are those of the script that calls it.
  $seen = @{ Source = $archive; Url = "$release/$name" }
  function Invoke-WebRequest {
    param($Uri, $OutFile, [switch] $UseBasicParsing)
    if ($Uri -cne $seen.Url) { throw "The script downloaded another address: $Uri" }
    [IO.File]::Copy($seen.Source, $OutFile)
  }

  # ---- one change at a time ----
  $changed = Join-Path $work 'changed.zip'
  $bytes = [IO.File]::ReadAllBytes($archive)
  $bytes[1000000] = $bytes[1000000] -bxor 1
  [IO.File]::WriteAllBytes($changed, $bytes)
  Test-Refusal 'a changed byte, by the checksum' (Invoke-Check @{ ArchivePath = $changed }) 'failed its SHA-256 check'

  [IO.File]::WriteAllText("$changed.sha256", "$((Get-ArchiveSha256 $changed).ToLowerInvariant())  $name")
  Test-Refusal 'a changed byte with a matching checksum file, by the provenance' `
  (Invoke-Check @{ ArchivePath = $changed; ChecksumPath = "$changed.sha256" }) 'failed build provenance verification'

  $message = Invoke-Check @{ Commit = ('0' * 40) }
  Test-Refusal 'another commit' $message 'failed build provenance verification'
  Assert ($message.Contains('expected SourceRepositoryDigest')) "Another commit was not refused because of the commit: $message"

  $second = Join-Path $work 'second.sha256'
  [IO.File]::WriteAllText($second, [IO.File]::ReadAllText("$archive.sha256").TrimEnd() + "`n" + ('0' * 64) + "  other.zip`n")
  Test-Refusal 'a second line in the .sha256' (Invoke-Check @{ ChecksumPath = $second }) 'The release checksum file is invalid.'

  Test-Refusal 'another version' (Invoke-Check @{ Tag = 'v1.12.3' }) 'does not match the requested version (v1.12.3)'

  $seen.Source = $changed
  Test-Refusal 'another download than the published archive' (Invoke-Check) 'not the published archive of v1.12.2'
  $seen.Source = $archive

  Test-Refusal 'a malformed tag' (Invoke-Check @{ Tag = 'X1.12.2' }) 'The requested release tag is invalid.'

  # ---- the script uses its own checks ----
  # One run of a copy of the script with one piece of text changed. Invoke-Check runs the $check of the scope that
  # calls it.
  function Invoke-ChangedCheck([string] $Old, [string] $New) {
    $source = [IO.File]::ReadAllText($check)
    Assert ($source.Split([string[]] @($Old), [StringSplitOptions]::None).Count -eq 2) "The script does not hold '$Old' exactly once."
    $check = Join-Path $work 'changed-check.ps1'
    [IO.File]::WriteAllText($check, $source.Replace($Old, $New))
    return Invoke-Check
  }
  $unpack = '[IO.Compression.ZipFile]::ExtractToDirectory($archive, $new)'
  Test-Refusal 'a file gone after unpacking' `
  (Invoke-ChangedCheck $unpack "$unpack; Remove-Item -LiteralPath (Join-Path `$new 'app\wwwroot\index.html')") `
    'does not contain a complete application'
  Test-Refusal 'a copy without a changed byte' (Invoke-ChangedCheck '-bxor 1' '-bxor 0') 'accepted an archive with a changed byte'

  # ---- the parts of the updater of 1.12.2 ----
  $old = Join-Path $work 'old'
  $null = New-Item -ItemType Directory -Path $old
  $zip = [IO.Compression.ZipFile]::OpenRead($archive)
  try {
    foreach ($entry in 'tools/gh.exe', 'tools/trusted_root.jsonl', 'app/update-release.ps1') {
      [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($entry), (Join-Path $old (Split-Path -Leaf $entry)))
    }
  } finally {
    $zip.Dispose()
  }
  $updater = Join-Path $old 'update-release.ps1'
  Set-StrictMode -Off
  $parts = Get-UpdaterParts $updater

  # A missing file always fails the provenance first, so the nine files are tested on their own check.
  $nine = 'app\SessionInsights.Web.exe', 'app\SessionInsights.Web.dll', 'app\wwwroot\index.html', 'scripts\install-task.ps1',
  'scripts\install-tray.ps1', 'scripts\tray.ps1', 'app\update-release.ps1', 'app\SessionInsights.Open.exe', 'app\SessionInsights.exe'
  $package = Join-Path $work 'package'
  foreach ($file in $nine) {
    $null = [IO.Directory]::CreateDirectory((Split-Path -Parent (Join-Path $package $file)))
    [IO.File]::WriteAllText((Join-Path $package $file), 'made up')
  }
  Test-ApplicationFiles $parts $package
  foreach ($file in $nine) {
    $path = Join-Path $package $file
    Remove-Item -LiteralPath $path
    $message = ''
    try { Test-ApplicationFiles $parts $package } catch { $message = $_.Exception.Message }
    Test-Refusal "a missing $file" $message 'does not contain a complete application'
    [IO.File]::WriteAllText($path, 'made up')
  }

  # What does not count as a refusal of the changed copy.
  . $parts.Functions
  $repository = 'qvotaxon/ai-session-stats'
  $toolsRoot = $old
  $logPath = Join-Path $work 'update.log'
  function Get-SelfCheck([scriptblock] $Verify) {
    try { Assert-TamperedCopyRefused $Verify; return '' } catch { return $_.Exception.Message }
  }
  $bundle = "$archive.sigstore.json"
  Test-Refusal 'an accepted copy' (Get-SelfCheck { $null }) 'accepted an archive with a changed byte'
  Test-Refusal 'a timeout' (Get-SelfCheck { Test-ReleaseProvenance $changed $bundle $commit 1 }) 'was not refused by the provenance check: The provenance verifier (gh) did not respond'
  Test-Refusal 'a missing bundle' (Get-SelfCheck { Test-ReleaseProvenance $changed "$bundle.missing" $commit }) 'does not include its build provenance bundle'
  $toolsRoot = Join-Path $work 'junk'
  $null = New-Item -ItemType Directory -Path $toolsRoot
  [IO.File]::WriteAllText((Join-Path $toolsRoot 'gh.exe'), 'not a program')
  Test-Refusal 'a verifier that does not start' (Get-SelfCheck { Test-ReleaseProvenance $changed $bundle $commit }) 'could not be started'

  # ---- an updater of another shape ----
  $text = [IO.File]::ReadAllText($updater)
  $other = Join-Path $work 'other.ps1'
  function Test-Shape([string] $What, [string] $Old, [string] $New, [string] $Expected) {
    Assert ($text.Contains($Old)) "The updater of 1.12.2 does not hold '$Old'."
    [IO.File]::WriteAllText($other, $text.Replace($Old, $New))
    $message = ''
    try { $null = Get-UpdaterParts $other } catch { $message = $_.Exception.Message }
    Test-Refusal $What $message $Expected
  }
  Test-Shape 'a message in two places' "throw 'The release checksum file is invalid.'" `
    "throw 'The release checksum file is invalid.'; throw 'The release checksum file is invalid.'" "Not exactly one 'if'"
  Test-Shape 'a statement more in the checksum check' '$actualHash = Get-FileSha256 $archivePath' `
    '$actualHash = Get-FileSha256 $archivePath; $null = 1' 'does not start with $checksumText'
  Test-Shape 'a statement more in the files check' "`$newAppPath = Join-Path `$packageRoot 'app'" `
    "`$newAppPath = Join-Path `$packageRoot 'app'; `$null = 1" 'does not start with $newAppPath'
} finally {
  Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host 'All old updater check tests passed.'
