<#
.SYNOPSIS
  Publishes SessionInsights.StatusLine.exe for a source install and returns the path of the file.
.DESCRIPTION
  Framework-dependent, as the source install of the server is: it needs the .NET runtime that the SDK brings, and a trimmed
  self-contained publish would need runtime packs that a source install does not download. PublishTrimmed is switched off
  because trimming needs a self-contained publish. The path goes to the server's publish as -p:StatusLineExePath, which
  stamps the file's SHA-256 (ADR-0028). Throws when the publish fails or the file is missing, and changes nothing outside
  -Output.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Output
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'apps\statusline\src\SessionInsights.StatusLine.csproj'

dotnet publish $project --configuration Release --runtime win-x64 --self-contained false "-p:PublishTrimmed=false" --output $Output | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish of SessionInsights.StatusLine.exe failed.' }

$exe = Join-Path $Output 'SessionInsights.StatusLine.exe'
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw "The published status line executable was not found at $exe." }
$exe
