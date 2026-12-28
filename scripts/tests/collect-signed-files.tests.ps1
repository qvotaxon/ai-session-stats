# Tests tools/signing/collect-signed-files.ps1 (#824): only the listed files, the signed uninstaller, the signed Setup
# and the tree manifest are gathered for the upload. All files are small and made up.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$script = Join-Path $root 'tools\signing\collect-signed-files.ps1'
$work = Join-Path ([IO.Path]::GetTempPath()) ('collect-signed-files-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work
$savedTemp = $env:RUNNER_TEMP

function Assert($condition, $message) { if (-not $condition) { throw $message } }

function Write-Text([string] $Path, [string] $Text) {
  $null = [IO.Directory]::CreateDirectory((Split-Path -Parent $Path))
  [IO.File]::WriteAllText($Path, $Text)
}

# The folders as they are after the signing, in a fresh runner temp folder.
function New-Run([string] $Name) {
  $run = Join-Path $work $Name
  Write-Text (Join-Path $run 'setup-source\app\Example.exe') 'signed example'
  Write-Text (Join-Path $run 'setup-source\app\sub\Example.Library.dll') 'signed library'
  Write-Text (Join-Path $run 'setup-source\app\Untouched.dll') 'not listed'
  Write-Text (Join-Path $run 'setup-source\scripts\example.ps1') 'not listed'
  Write-Text (Join-Path $run 'setup-uninstaller\uninst-1.e32') 'signed uninstaller'
  Write-Text (Join-Path $run 'built\SessionInsights-Setup.exe') 'signed setup'
  Write-Text (Join-Path $run 'built\tree-manifest.txt') 'manifest'
  Write-Text (Join-Path $run 'signing-unsigned\setup.exe') 'unsigned setup'
  $env:RUNNER_TEMP = $run
  return $run
}

# The message of the error the script stopped with, or nothing.
function Get-Failure([string] $ListPath) {
  try {
    $null = & $script -ListPath $ListPath
  } catch {
    return $_.Exception.Message
  }
  return $null
}

try {
  $list = Join-Path $work 'list.json'
  Write-Text $list '[ { "path": "app/Example.exe", "maker": "ours" }, { "path": "app/sub/Example.Library.dll", "maker": "other" } ]'

  $run = New-Run 'good'
  $failure = Get-Failure $list
  Assert ($null -eq $failure) "A complete run: got '$failure'."
  $out = (Resolve-Path -LiteralPath (Join-Path $run 'signed-files')).ProviderPath
  $files = @([IO.Directory]::GetFiles($out, '*', [IO.SearchOption]::AllDirectories) |
      ForEach-Object { $_.Substring($out.Length + 1).Replace('\', '/') } | Sort-Object)
  $expected = @('package/app/Example.exe', 'package/app/sub/Example.Library.dll', 'setup/SessionInsights-Setup.exe',
    'tree-manifest.txt', 'uninstaller/uninst-1.e32') | Sort-Object
  Assert (($files -join '|') -ceq ($expected -join '|')) "Collected: $($files -join ', ')"
  $contents = @{
    'package\app\Example.exe'             = 'signed example'
    'package\app\sub\Example.Library.dll' = 'signed library'
    'uninstaller\uninst-1.e32'            = 'signed uninstaller'
    'setup\SessionInsights-Setup.exe'     = 'signed setup'
    'tree-manifest.txt'                   = 'manifest'
  }
  foreach ($name in $contents.Keys) {
    Assert ([IO.File]::ReadAllText((Join-Path $out $name)) -ceq $contents[$name]) "Wrong content of $name."
  }
  Write-Host 'PASS: only the listed files, the uninstaller, Setup and the manifest are collected'
  Assert (-not ($files | Where-Object { [IO.File]::ReadAllText((Join-Path $out $_)) -ceq 'unsigned setup' })) 'The unsigned Setup was collected.'
  Write-Host 'PASS: the unsigned Setup is not in it'

  $failure = Get-Failure $list
  Assert ($failure -ceq 'The folder signed-files is already there.') "A second run: got '$failure'."
  Write-Host 'PASS: an existing folder stops'

  $cases = @(
    @{ Name = 'no-listed'; Remove = 'setup-source\app\sub\Example.Library.dll'; Message = 'app/sub/Example.Library.dll is missing.' },
    @{ Name = 'no-uninstaller'; Remove = 'setup-uninstaller\uninst-1.e32'; Message = 'Expected exactly one uninstaller file (uninst-*.e32), found 0.' },
    @{ Name = 'no-setup'; Remove = 'built\SessionInsights-Setup.exe'; Message = 'SessionInsights-Setup.exe is missing.' },
    @{ Name = 'no-manifest'; Remove = 'built\tree-manifest.txt'; Message = 'tree-manifest.txt is missing.' }
  )
  foreach ($case in $cases) {
    $run = New-Run $case.Name
    Remove-Item -LiteralPath (Join-Path $run $case.Remove) -Force
    $failure = Get-Failure $list
    Assert ($failure -ceq $case.Message) "$($case.Name): got '$failure'."
    Assert (-not (Test-Path -LiteralPath (Join-Path $run 'signed-files'))) "$($case.Name): a folder to upload was made."
  }
  Write-Host 'PASS: a missing file stops and nothing is collected'

  $run = New-Run 'two-uninstallers'
  Write-Text (Join-Path $run 'setup-uninstaller\uninst-2.e32') 'another'
  $failure = Get-Failure $list
  Assert ($failure -ceq 'Expected exactly one uninstaller file (uninst-*.e32), found 2.') "Two uninstallers: got '$failure'."
  Assert (-not (Test-Path -LiteralPath (Join-Path $run 'signed-files'))) 'A folder to upload was made with two uninstallers.'
  Write-Host 'PASS: two uninstallers stop'

  $null = New-Run 'empty-list'
  $empty = Join-Path $work 'empty.json'
  Write-Text $empty '[]'
  $failure = Get-Failure $empty
  Assert ($failure -ceq 'The list of files to sign is empty.') "An empty list: got '$failure'."
  Write-Host 'PASS: an empty list stops'
} finally {
  $env:RUNNER_TEMP = $savedTemp
  Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
Write-Host 'All collect-signed-files tests passed.'
exit 0
