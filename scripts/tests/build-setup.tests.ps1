# Tests scripts/installer/build-setup.ps1 (#822) with a fake compiler and small made-up files under a folder of its own
# in RUNNER_TEMP's place. No Inno Setup is used.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'use-windows-powershell-modules.ps1')

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$build = Join-Path $root 'scripts\installer\build-setup.ps1'
$work = Join-Path ([IO.Path]::GetTempPath()) ('build-setup-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work

function Assert($condition, $message) { if (-not $condition) { throw $message } }

$time = '2026-01-02T03:04:05+00:00'
$ticks = [DateTimeOffset]::Parse($time, [Globalization.CultureInfo]::InvariantCulture).UtcDateTime.Ticks

# The fake records its arguments and what it finds in the source folder, then does what the FAKE_ variables say.
$fake = Join-Path $work 'fake-iscc.ps1'
[IO.File]::WriteAllText($fake, @'
$source = @($args | Where-Object { $_ -like '/DSourceDir=*' })[0].Substring(12)
$seen = @($args | ForEach-Object { "arg $_" })
# The root's times are read before it is listed, because listing a folder moves its last access time.
$rootFolder = Get-Item -LiteralPath $source -Force
$rootFolder.Refresh()
$null = $rootFolder.LastAccessTimeUtc
$items = @($rootFolder) + @(Get-ChildItem -LiteralPath $source -Recurse -Force)
foreach ($item in $items) {
  $attributes = if ($item.PSIsContainer) { 'folder' } else { "$($item.Attributes)" }
  $seen += "item $($item.CreationTimeUtc.Ticks) $($item.LastAccessTimeUtc.Ticks) $($item.LastWriteTimeUtc.Ticks) $attributes $($item.FullName)"
}
[IO.File]::WriteAllLines($env:FAKE_LOG, [string[]] $seen)
$uninstaller = @($args | Where-Object { $_ -like '/DSignedUninstallerDir=*' })
for ($i = 0; $i -lt [int] $env:FAKE_E32; $i++) {
  [IO.File]::WriteAllText((Join-Path $uninstaller[0].Substring(23) "uninst-fake-$i.e32"), 'uninstaller')
}
if ($env:FAKE_SETUP -eq '1') {
  $output = @($args | Where-Object { $_ -like '/O*' })[0].Substring(2)
  [IO.File]::WriteAllText((Join-Path $output 'SessionInsights-Setup.exe'), 'setup')
}
Write-Output $env:FAKE_TEXT
exit [int] $env:FAKE_EXIT
'@)

$attach = 'Error: Signed uninstaller mode. Please attach your digital signature to the file and compile again.'
$case = $null

# A fresh runner folder with a made-up package tree, one file read-only and one hidden.
function New-Runner([string] $Name) {
  $runner = Join-Path $work $Name
  $source = Join-Path $runner 'setup-source'
  $null = New-Item -ItemType Directory -Path (Join-Path $source 'app\deep'), (Join-Path $source 'scripts')
  [IO.File]::WriteAllText((Join-Path $source 'app\deep\b.txt'), 'bbb')
  [IO.File]::WriteAllText((Join-Path $source 'app\Z.txt'), 'z')
  [IO.File]::WriteAllText((Join-Path $source 'app\a.txt'), 'a')
  [IO.File]::WriteAllText((Join-Path $source 'scripts\hidden.ps1'), 'h')
  (Get-Item -LiteralPath (Join-Path $source 'app\Z.txt')).Attributes = 'ReadOnly'
  (Get-Item -LiteralPath (Join-Path $source 'scripts\hidden.ps1')).Attributes = 'Hidden'
  return $runner
}

# Runs the script once. The fake compiler behaves as the values say.
function Invoke-Build([string] $Runner, [string] $Mode = 'Unsigned', [hashtable] $More = @{},
  [int] $Exit = 0, [string] $Text = 'done', [int] $E32 = 0, [int] $Setup = 1, [string] $Compiler = $fake) {
  $env:RUNNER_TEMP = $Runner
  $env:FAKE_LOG = "$Runner.log"
  $env:FAKE_EXIT = "$Exit"
  $env:FAKE_TEXT = $Text
  $env:FAKE_E32 = "$E32"
  $env:FAKE_SETUP = "$Setup"
  Remove-Item -LiteralPath "$Runner.log" -ErrorAction SilentlyContinue
  $parameters = @{ Mode = $Mode; Time = $time; AppVersion = '1.2.3'; CompilerPath = $Compiler }
  foreach ($key in $More.Keys) { $parameters[$key] = $More[$key] }
  try {
    $null = & $build @parameters 6>&1
    return ''
  } catch {
    return $_.Exception.Message
  }
}

$saved = @{}
foreach ($name in 'RUNNER_TEMP', 'FAKE_LOG', 'FAKE_EXIT', 'FAKE_TEXT', 'FAKE_E32', 'FAKE_SETUP') {
  $saved[$name] = [Environment]::GetEnvironmentVariable($name)
}
try {
  # ---- preparation and arguments ----
  $runner = New-Runner 'plain'
  $message = Invoke-Build $runner
  Assert ($message -eq '') "A plain compile failed: $message"
  $log = @(Get-Content -LiteralPath "$runner.log")
  $expectedArguments = @(
    'arg /DAppVersion=1.2.3'
    "arg /DSourceDir=$runner\setup-source"
    "arg /O$runner\built"
    "arg $(Join-Path $root 'scripts\installer\SessionInsights.iss')"
  )
  Assert ((@($log | Where-Object { $_ -like 'arg *' }) -join "`n") -ceq ($expectedArguments -join "`n")) "The compiler got other arguments: $($log -join "`n")"
  $items = @($log | Where-Object { $_ -like 'item *' })
  Assert ($items.Count -eq 8) "Expected the root, 3 folders and 4 files, found $($items.Count)."
  foreach ($line in $items) {
    $fields = $line.Split(' ')
    Assert ($fields[1] -eq "$ticks" -and $fields[2] -eq "$ticks" -and $fields[3] -eq "$ticks") "Another time than the given one: $line"
    Assert ($fields[4] -eq 'folder' -or $fields[4] -eq 'Normal') "Another attribute than Normal: $line"
  }
  Write-Host 'PASS: before the compile every file is Normal and every file and folder has the given time.'

  $manifest = [IO.File]::ReadAllBytes("$runner\built\tree-manifest.txt")
  Assert ($manifest[0] -ne 0xEF) 'The manifest has a byte order mark.'
  $lines = @([Text.Encoding]::UTF8.GetString($manifest).TrimEnd("`n").Split("`n"))
  $paths = @($lines | ForEach-Object { $_.Split("`t")[0] })
  $expectedPaths = @('./', 'app/', 'app/Z.txt', 'app/a.txt', 'app/deep/', 'app/deep/b.txt', 'scripts/', 'scripts/hidden.ps1')
  Assert (($paths -join '|') -ceq ($expectedPaths -join '|')) "The manifest is not sorted by character code with all paths: $($paths -join '|')"
  $sha = '3E744B9DC39389BAF0C5A0660589B8402F3DBB49B89B3E75F2C9355852A3C677'
  Assert ($lines[5] -ceq "app/deep/b.txt`t3`t$sha`t$ticks`t$ticks`tNormal") "The line of a file is wrong: $($lines[5])"
  Assert ($lines[1] -ceq "app/`t$ticks") "The line of a folder is wrong: $($lines[1])"
  Write-Host 'PASS: the manifest names every file and folder.'

  # ---- the comparison ----
  $expected = Join-Path $work 'expected-manifest.txt'
  Copy-Item -LiteralPath "$runner\built\tree-manifest.txt" $expected
  $same = New-Runner 'same'
  $message = Invoke-Build $same -More @{ CompareManifestPath = $expected }
  Assert ($message -eq '') "An equal tree was refused: $message"
  Write-Host 'PASS: an equal tree passes the comparison.'

  $message = Invoke-Build (New-Runner 'empty-compare') -More @{ CompareManifestPath = '' }
  Assert ($message.Contains('-CompareManifestPath is empty')) "An empty manifest path was not refused: '$message'"
  Assert (-not (Test-Path -LiteralPath (Join-Path $work 'empty-compare.log'))) 'The compiler was called with an empty manifest path.'
  Write-Host 'PASS: refused: an empty manifest path.'

  function Test-Difference([string] $Name, [scriptblock] $Change, [string] $Named, [hashtable] $More = @{}) {
    $other = New-Runner $Name
    & $Change (Join-Path $other 'setup-source')
    $message = Invoke-Build $other -More (@{ CompareManifestPath = $expected } + $More)
    Assert ($message.Contains('differs from the given manifest') -and $message.Contains($Named)) "$Name was not named: $message"
    Assert (-not (Test-Path -LiteralPath "$other.log")) "$Name did not stop before the compile."
    Write-Host "PASS: named before the compile: $Name"
  }
  Test-Difference 'changed-file' { param($s) [IO.File]::WriteAllText("$s\app\a.txt", 'b') } 'app/a.txt'
  Test-Difference 'missing-file' { param($s) Remove-Item -LiteralPath "$s\app\a.txt" } 'app/a.txt'
  Test-Difference 'extra-file' { param($s) [IO.File]::WriteAllText("$s\app\c.txt", 'c') } 'app/c.txt'
  Test-Difference 'empty-folder' { param($s) $null = New-Item -ItemType Directory "$s\app\empty" } 'app/empty/'
  Test-Difference 'other-time' { param($s) } 'app/deep/' -More @{ Time = '2026-01-02T03:04:06+00:00' }

  $message = Invoke-Build (New-Runner 'no-offset') -More @{ Time = '2026-01-02T03:04:05' }
  Assert ($message.Contains('offset')) "A time without an offset was not refused: $message"
  Write-Host 'PASS: a time without an offset is refused.'

  # ---- the first compile for a signed uninstaller ----
  $runner = New-Runner 'first'
  $null = New-Item -ItemType Directory "$runner\setup-uninstaller", "$runner\built"
  [IO.File]::WriteAllText("$runner\setup-uninstaller\uninst-old.e32", 'old')
  [IO.File]::WriteAllText("$runner\built\SessionInsights-Setup.exe", 'old')
  $message = Invoke-Build $runner 'WriteUninstaller' -Exit 2 -Text $attach -E32 1 -Setup 0
  Assert ($message -eq '') "The expected stop of the first compile failed: $message"
  Assert (@(Get-ChildItem "$runner\setup-uninstaller").Count -eq 1) 'The old uninstaller file was not removed.'
  Assert (-not (Test-Path -LiteralPath "$runner\built\SessionInsights-Setup.exe")) 'The old Setup was not removed.'
  Assert ((Get-Content -LiteralPath "$runner.log") -ccontains "arg /DSignedUninstallerDir=$runner\setup-uninstaller") 'The switch for a signed uninstaller was not passed.'
  Write-Host 'PASS: the expected stop of the first compile is a success.'

  foreach ($wrong in @(
      @{ Name = 'exit code 0'; Exit = 0; Text = $attach; E32 = 1; Setup = 0 }
      @{ Name = 'another error'; Exit = 2; Text = 'Error: something else.'; E32 = 1; Setup = 0 }
      @{ Name = 'no uninstaller file'; Exit = 2; Text = $attach; E32 = 0; Setup = 0 }
      @{ Name = 'two uninstaller files'; Exit = 2; Text = $attach; E32 = 2; Setup = 0 }
      @{ Name = 'a Setup'; Exit = 2; Text = $attach; E32 = 1; Setup = 1 })) {
    $runner = New-Runner ($wrong.Name -replace ' ', '-')
    $message = Invoke-Build $runner 'WriteUninstaller' -Exit $wrong.Exit -Text $wrong.Text -E32 $wrong.E32 -Setup $wrong.Setup
    Assert ($message.Contains('did not stop as expected')) "First compile with $($wrong.Name) was not refused: '$message'"
    Write-Host "PASS: refused: first compile with $($wrong.Name)."
  }

  # The compiler writes its error to stderr; Windows PowerShell must not turn that into an error of its own.
  $cmd = Join-Path $work 'fake-iscc.cmd'
  [IO.File]::WriteAllText($cmd, "@echo off`r`necho uninstaller> `"%RUNNER_TEMP%\setup-uninstaller\uninst-cmd.e32`"`r`necho Please attach your digital signature. 1>&2`r`nexit /b 2`r`n")
  $message = Invoke-Build (New-Runner 'stderr') 'WriteUninstaller' -Compiler $cmd
  Assert ($message -eq '') "The message on stderr was not accepted: $message"
  Write-Host 'PASS: the message on stderr counts.'

  # ---- the second compile and a failing compile ----
  $runner = New-Runner 'second'
  $null = New-Item -ItemType Directory "$runner\setup-uninstaller"
  [IO.File]::WriteAllText("$runner\setup-uninstaller\uninst-signed.e32", 'signed')
  $message = Invoke-Build $runner 'SignedUninstaller'
  Assert ($message -eq '') "The second compile failed: $message"
  Assert ([IO.File]::ReadAllText("$runner\setup-uninstaller\uninst-signed.e32") -ceq 'signed') 'The signed uninstaller file was changed.'
  Assert ((Get-Content -LiteralPath "$runner.log") -ccontains "arg /DSignedUninstallerDir=$runner\setup-uninstaller") 'The second compile did not get the switch.'
  Write-Host 'PASS: the second compile takes the signed uninstaller file.'

  $message = Invoke-Build (New-Runner 'second-without') 'SignedUninstaller'
  Assert ($message.Contains('exactly one signed uninstaller file')) "The second compile ran without an uninstaller file: $message"
  Assert (-not (Test-Path -LiteralPath (Join-Path $work 'second-without.log'))) 'The compiler was called without an uninstaller file.'
  Write-Host 'PASS: refused: second compile without an uninstaller file.'

  $message = Invoke-Build (New-Runner 'failing') -Exit 1
  Assert ($message.Contains('exit code 1')) "A failing compile was not refused: $message"
  $message = Invoke-Build (New-Runner 'no-setup') -Setup 0
  Assert ($message.Contains('wrote no Setup')) "A compile without a Setup was not refused: $message"
  Write-Host 'PASS: refused: a failing compile, and a compile without a Setup.'
} finally {
  foreach ($name in $saved.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
  Get-ChildItem -LiteralPath $work -Recurse -Force -File | ForEach-Object { $_.Attributes = 'Normal' }
  Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host 'All Setup build tests passed.'
