# Gathers what leaves the signing job (#824) in RUNNER_TEMP\signed-files: package (the listed files only), uninstaller,
# setup and the tree manifest. Nothing is copied unless all of it is there.
#
# Runs in Windows PowerShell 5.1 and 7. Workflow logs are public, so a message names a file of the package and never a
# folder of the runner.
param(
  # For the tests; without it the checked-in list next to this script.
  [string] $ListPath
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not $ListPath) { $ListPath = Join-Path $PSScriptRoot 'unsigned-files.json' }
if (-not $env:RUNNER_TEMP) { throw 'RUNNER_TEMP is not set.' }
$out = Join-Path $env:RUNNER_TEMP 'signed-files'
if (Test-Path -LiteralPath $out) { throw 'The folder signed-files is already there.' }

$json = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $ListPath).ProviderPath)
# Assigned before the loop: Windows PowerShell hands a JSON array on as one object.
$parsed = ConvertFrom-Json -InputObject $json
$listed = @($parsed | ForEach-Object { [string] $_.path })
if ($listed.Count -eq 0) { throw 'The list of files to sign is empty.' }

$uninstallerFolder = Join-Path $env:RUNNER_TEMP 'setup-uninstaller'
$uninstallers = @(if (Test-Path -LiteralPath $uninstallerFolder -PathType Container) {
    [IO.Directory]::GetFiles($uninstallerFolder) | Where-Object { [IO.Path]::GetFileName($_) -like 'uninst-*.e32' }
  })
if ($uninstallers.Count -ne 1) { throw "Expected exactly one uninstaller file (uninst-*.e32), found $($uninstallers.Count)." }

# Source and target of every file, checked before the first one is copied.
$copies = @(
  foreach ($path in $listed) {
    @{ Name = $path; From = (Join-Path $env:RUNNER_TEMP "setup-source\$path"); To = "package\$path" }
  }
  @{ Name = 'the uninstaller'; From = $uninstallers[0]; To = "uninstaller\$(Split-Path -Leaf $uninstallers[0])" }
  @{ Name = 'SessionInsights-Setup.exe'; From = (Join-Path $env:RUNNER_TEMP 'built\SessionInsights-Setup.exe'); To = 'setup\SessionInsights-Setup.exe' }
  @{ Name = 'tree-manifest.txt'; From = (Join-Path $env:RUNNER_TEMP 'built\tree-manifest.txt'); To = 'tree-manifest.txt' }
)
foreach ($copy in $copies) {
  if (-not (Test-Path -LiteralPath $copy.From -PathType Leaf)) { throw "$($copy.Name) is missing." }
}
foreach ($copy in $copies) {
  $target = Join-Path $out $copy.To
  $null = [IO.Directory]::CreateDirectory((Split-Path -Parent $target))
  Copy-Item -LiteralPath $copy.From -Destination $target
}
Write-Host "Collected: $($listed.Count) listed files, the uninstaller, Setup and the tree manifest."
