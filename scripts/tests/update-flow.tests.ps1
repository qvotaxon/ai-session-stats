# Runs update-release.ps1 end to end with fakes and proves its main flow verifies build provenance before it extracts,
# swaps or installs anything. Nothing here contacts the network, touches a real scheduled task or %LOCALAPPDATA%:
# - the release API and every asset download are functions in this scope that shadow Invoke-RestMethod and
#   Invoke-WebRequest and serve files from a temporary folder; any other URI fails the test;
# - every scheduled-task and process-query cmdlet the updater calls is shadowed and only records the call;
# - the install folder, the tools folder with a fake gh.exe and the release archive all live in a temporary folder,
#   and -InstallPath always points there (LOCALAPPDATA is also pointed at a temporary folder that must stay absent).
# -UpdaterPath exists for the mutation check: run this file against a scratch copy of the updater.
param([string] $UpdaterPath = (Join-Path (Split-Path -Parent $PSScriptRoot) 'update-release.ps1'))

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'use-windows-powershell-modules.ps1')
$isWindowsHost = $env:OS -eq 'Windows_NT'
$testRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('SessionInsights-flow-test-' + [guid]::NewGuid().ToString('N'))
$installPath = Join-Path $testRoot 'app'
$toolsPath = Join-Path $testRoot 'tools'
$serverRoot = Join-Path $testRoot 'release-server'
$markerPath = Join-Path $testRoot 'install-task-ran.txt'
$fakeLocalAppData = Join-Path $testRoot 'localappdata-must-stay-absent'
$assetBase = 'https://github.com/qvotaxon/ai-session-stats/releases/download/v1.0.4/'
$zipName = 'SessionInsights-win-x64.zip'
$state = [pscustomobject]@{ TrayRegistered = 0; TrayStarted = 0; PackageSnapshots = @(); Downloads = 0 }

function Assert([bool] $condition, [string] $message) {
    if (-not $condition) { throw $message }
}

# Builds the fake gh.exe before Add-Type is shadowed. GH_FAKE_MODE selects pass, fail or hang; every run appends its
# arguments to GH_FAKE_LOG so a case can prove the verifier was (or was not) asked about the downloaded archive.
function New-FakeGh([string] $path) {
    if ($isWindowsHost) {
        $source = Join-Path $testRoot 'gh-fake.cs'
        Set-Content -LiteralPath $source -Value @'
using System;
using System.IO;
using System.Threading;
class FakeGh {
    static int Main(string[] args) {
        File.AppendAllText(Environment.GetEnvironmentVariable("GH_FAKE_LOG"), string.Join(" ", args) + Environment.NewLine);
        string mode = Environment.GetEnvironmentVariable("GH_FAKE_MODE");
        if (mode == "hang") { Thread.Sleep(30000); return 0; }
        if (mode == "pass") { Console.WriteLine("Verification succeeded!"); return 0; }
        Console.Error.WriteLine("verification failed: no matching attestation found");
        return 1;
    }
}
'@
        $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
        if (-not (Test-Path -LiteralPath $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
        $null = & $csc /nologo /target:exe "/out:$path" $source
        if ($LASTEXITCODE -ne 0) { throw 'Could not compile the fake gh.exe.' }
    } else {
        Set-Content -LiteralPath $path -Value @'
#!/bin/sh
echo "$*" >> "$GH_FAKE_LOG"
case "$GH_FAKE_MODE" in
  hang) sleep 30; exit 0 ;;
  pass) echo "Verification succeeded!"; exit 0 ;;
  *) echo "verification failed: no matching attestation found" 1>&2; exit 1 ;;
esac
'@
        & chmod +x $path
    }
}

# A release archive with the layout the updater expects. Its install-task.ps1 leaves a marker, so running it is visible.
# -Incomplete leaves out tray.ps1, so a verified archive stops at the completeness check right after extraction.
# -WithoutLauncher leaves out only app/SessionInsights.Open.exe, so the completeness check is the only thing that can stop it.
# -WithoutApp leaves out only app/SessionInsights.exe (the Start Menu launcher), for the same reason.
function New-ReleaseArchive([bool] $incomplete, [bool] $withoutLauncher = $false, [bool] $withoutApp = $false) {
    $layout = Join-Path $testRoot ('layout-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path (Join-Path $layout 'app/wwwroot'), (Join-Path $layout 'scripts') -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $layout 'app/SessionInsights.Web.exe') -Value 'new-server' -NoNewline
    Set-Content -LiteralPath (Join-Path $layout 'app/SessionInsights.Web.dll') -Value 'new-server' -NoNewline
    if (-not $withoutLauncher) { Set-Content -LiteralPath (Join-Path $layout 'app/SessionInsights.Open.exe') -Value 'launcher' -NoNewline }
    if (-not $withoutApp) { Set-Content -LiteralPath (Join-Path $layout 'app/SessionInsights.exe') -Value 'app' -NoNewline }
    Set-Content -LiteralPath (Join-Path $layout 'app/wwwroot/index.html') -Value '<html></html>' -NoNewline
    Set-Content -LiteralPath (Join-Path $layout 'app/update-release.ps1') -Value '# new updater' -NoNewline
    Set-Content -LiteralPath (Join-Path $layout 'scripts/install-task.ps1') -Value "Set-Content -LiteralPath '$markerPath' -Value 'ran'"
    Set-Content -LiteralPath (Join-Path $layout 'scripts/install-tray.ps1') -Value "Set-Content -LiteralPath '$markerPath' -Value 'ran'"
    if (-not $incomplete) { Set-Content -LiteralPath (Join-Path $layout 'scripts/tray.ps1') -Value '# tray' -NoNewline }
    $zipPath = Join-Path $serverRoot $zipName
    Remove-Item -LiteralPath $zipPath -ErrorAction SilentlyContinue
    [System.IO.Compression.ZipFile]::CreateFromDirectory($layout, $zipPath)
    Remove-Item -LiteralPath $layout -Recurse -Force
    $hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -LiteralPath (Join-Path $serverRoot "$zipName.sha256") -Value "$hash  $zipName" -NoNewline
    Set-Content -LiteralPath (Join-Path $serverRoot "$zipName.sigstore.json") -Value '{}' -NoNewline
}

# The installed application's version resource, which the updater reads before it downloads anything. It is built in a
# child process: this file shadows Add-Type, and a child keeps the test process from loading (and locking) the file.
function New-InstalledApplication([string] $version) {
    $dll = Join-Path $installPath 'SessionInsights.Web.dll'
    $env:FIXTURE_DLL = $dll
    $env:FIXTURE_SOURCE = "using System.Reflection; [assembly: AssemblyInformationalVersion(`"$version`")] [assembly: AssemblyFileVersion(`"$version.0`")] [assembly: AssemblyVersion(`"$version.0`")] public class InstalledVersionFixture { }"
    try {
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -Command 'Add-Type -TypeDefinition $env:FIXTURE_SOURCE -OutputAssembly $env:FIXTURE_DLL' | Out-Null
    } finally {
        Microsoft.PowerShell.Management\Remove-Item Env:\FIXTURE_DLL, Env:\FIXTURE_SOURCE -ErrorAction SilentlyContinue
    }
    $read = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($dll).ProductVersion
    if ($read -ne $version) { throw "The fixture assembly reads back as '$read', not '$version'." }
}

function Get-FolderState([string] $path) {
    return (Get-ChildItem -LiteralPath $path -Recurse -File | Sort-Object FullName | ForEach-Object {
            $_.FullName.Substring($path.Length) + '=' + (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
        }) -join "`n"
}

Add-Type -AssemblyName System.IO.Compression.FileSystem

# --- Fakes visible to the updater (it runs in a child scope of this script) -------------------------------------
function Get-ScheduledTask { param($TaskName, $ErrorAction) return [pscustomobject]@{ TaskName = $TaskName } }
function Export-ScheduledTask { param($TaskName, $ErrorAction) return '<Task />' }
function Stop-ScheduledTask { param($TaskName, $ErrorAction) }
function Unregister-ScheduledTask { param($TaskName, [switch]$Confirm, $ErrorAction) }
function Register-ScheduledTask {
    param($TaskName, $Xml, [switch]$Force, $ErrorAction)
    if ($TaskName -eq 'SessionInsightsTray') { $state.TrayRegistered++ }
}
function Start-ScheduledTask {
    param($TaskName, $ErrorAction)
    if ($TaskName -eq 'SessionInsightsTray') { $state.TrayStarted++ }
}
function Get-ScheduledTaskInfo { param($TaskName, $ErrorAction) throw 'Unexpected scheduled task query.' }
function Get-CimInstance { param($ClassName, $Filter) return @() }
function Get-Process { param($Name, $Id, $ErrorAction) return @() }
function Get-NetTCPConnection { param($State, $ErrorAction) return @() }
function Start-Sleep { param($Seconds, $Milliseconds) }
function Invoke-RestMethod {
    param($Uri, $Headers, $TimeoutSec, $MaximumRedirection)
    # The updater resolves the commit of the release tag before it verifies provenance.
    if ($Uri -eq 'https://api.github.com/repos/qvotaxon/ai-session-stats/git/ref/tags/v1.0.4') {
        return [pscustomobject]@{ object = [pscustomobject]@{ type = 'commit'; sha = '0123456789abcdef0123456789abcdef01234567' } }
    }
    if ($Uri -ne 'https://api.github.com/repos/qvotaxon/ai-session-stats/releases/latest') { throw "Unexpected API request: $Uri" }
    $assets = @($zipName, "$zipName.sha256", "$zipName.sigstore.json") | ForEach-Object {
        [pscustomobject]@{ name = $_; state = 'uploaded'; browser_download_url = $assetBase + $_ }
    }
    return [pscustomobject]@{ tag_name = 'v1.0.4'; prerelease = $false; draft = $false; assets = $assets }
}
function Invoke-WebRequest {
    param($Uri, $OutFile, $Headers, $TimeoutSec, [switch]$UseBasicParsing)
    $uriText = "$Uri"
    if (-not $uriText.StartsWith($assetBase, [StringComparison]::Ordinal) -or -not $OutFile) { throw "Unexpected web request: $uriText" }
    $state.Downloads++
    Copy-Item -LiteralPath (Join-Path $serverRoot $uriText.Substring($assetBase.Length)) -Destination $OutFile
}
# Records what the package folder held when the updater cleans it up, so a case can tell whether anything was extracted.
function Remove-Item {
    [CmdletBinding()]
    param([Parameter(Position = 0)] [string[]] $Path, [string[]] $LiteralPath, [switch] $Recurse, [switch] $Force)
    $target = @($Path) + @($LiteralPath) | Where-Object { $_ } | Select-Object -First 1
    if ($target -and (Split-Path -Leaf $target) -like 'update-*' -and (Split-Path -Parent $target) -eq $testRoot -and (Test-Path -LiteralPath $target)) {
        $state.PackageSnapshots += , @(Get-ChildItem -LiteralPath $target -Name | Sort-Object)
    }
    Microsoft.PowerShell.Management\Remove-Item @PSBoundParameters
}
# The final error dialog must never open: intercept it and let every other assembly load through.
function Add-Type {
    param($AssemblyName)
    if ($AssemblyName -eq 'System.Windows.Forms') { throw 'Error dialog intercepted.' }
    Microsoft.PowerShell.Utility\Add-Type -AssemblyName $AssemblyName
}

function Invoke-UpdateCase([string] $name, [string] $mode, [bool] $ghInstalled, [int] $timeoutSeconds = 30) {
    $state.TrayRegistered = 0
    $state.TrayStarted = 0
    $state.PackageSnapshots = @()
    $state.Downloads = 0
    $env:GH_FAKE_MODE = $mode
    Microsoft.PowerShell.Management\Remove-Item -LiteralPath $env:GH_FAKE_LOG, $markerPath, (Join-Path $testRoot 'update.log') -ErrorAction SilentlyContinue
    $ghPath = Join-Path $toolsPath 'gh.exe'
    if ($ghInstalled) {
        Copy-Item -LiteralPath $fakeGh -Destination $ghPath -Force
    } else {
        Microsoft.PowerShell.Management\Remove-Item -LiteralPath $ghPath -ErrorAction SilentlyContinue
    }
    $before = Get-FolderState $installPath
    $dialog = $false
    try {
        & $UpdaterPath -ExpectedTag 'v1.0.4' -InstallPath $installPath -VerifierTimeoutSeconds $timeoutSeconds
    } catch {
        if ($_.Exception.Message -ne 'Error dialog intercepted.') { throw }
        $dialog = $true
    }
    $log = Get-Content -LiteralPath (Join-Path $testRoot 'update.log') -Raw
    Assert $dialog "${name}: the updater did not fail. Log:`n$log"
    Assert ((Get-FolderState $installPath) -eq $before) "${name}: the install folder changed."
    Assert (-not (Test-Path -LiteralPath $markerPath)) "${name}: a script from the package was run."
    Assert ($log -notlike '*Stopping the server*' -and $log -notlike '*Moving *') "${name}: the installed application was replaced."
    Assert ($state.TrayRegistered -eq 1 -and $state.TrayStarted -eq 1) "${name}: the tray task was not restored."
    Assert ($state.PackageSnapshots.Count -eq 1) "${name}: the package folder was not cleaned up exactly once."
    Assert (-not @(Get-ChildItem -LiteralPath $testRoot -Directory -Filter 'update-*')) "${name}: a package folder was left behind."
    return [pscustomobject]@{ Log = $log; Package = $state.PackageSnapshots[0] }
}

$savedLocalAppData = $env:LOCALAPPDATA
try {
    New-Item -ItemType Directory -Path $installPath, $toolsPath, $serverRoot -Force | Out-Null
    $env:LOCALAPPDATA = $fakeLocalAppData
    $env:GH_FAKE_LOG = Join-Path $testRoot 'gh-calls.log'
    $fakeGh = Join-Path $testRoot 'gh-fake.exe'
    New-FakeGh $fakeGh
    Set-Content -LiteralPath (Join-Path $toolsPath 'trusted_root.jsonl') -Value '{}' -NoNewline
    Set-Content -LiteralPath (Join-Path $installPath 'SessionInsights.Web.exe') -Value 'old-server' -NoNewline
    Set-Content -LiteralPath (Join-Path $installPath 'appsettings.json') -Value '{"Port":5180}' -NoNewline
    if ($isWindowsHost) { New-InstalledApplication '1.0.3' }   # older than the v1.0.4 the cases update to
    New-ReleaseArchive $false
    $downloadedOnly = @($zipName, "$zipName.sha256", "$zipName.sigstore.json") | Sort-Object

    # A timed-out verifier has exited when Invoke-GitHubCli returns: its image can be deleted at once, which the missing
    # verifier case below does (#773). Process.Kill() is asynchronous, so one try could pass by luck.
    if ($isWindowsHost) {
        & {
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile((Convert-Path -LiteralPath $UpdaterPath), [ref]$tokens, [ref]$errors)
            $definition = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Invoke-GitHubCli' }, $true)
            . ([scriptblock]::Create($definition.Extent.Text))
            $env:GH_FAKE_MODE = 'hang'
            $copy = Join-Path $testRoot 'gh-timeout.exe'
            for ($attempt = 1; $attempt -le 10; $attempt++) {
                Copy-Item -LiteralPath $fakeGh -Destination $copy -Force
                $result = Invoke-GitHubCli ([pscustomobject]@{ Source = $copy }) @('attestation') 200
                try {
                    [System.IO.File]::Delete($copy)
                } catch {
                    throw "The timed-out verifier was still running when Invoke-GitHubCli returned (attempt $attempt): $($_.Exception.Message)"
                }
                Assert $result.TimedOut 'A hanging verifier was not reported as timed out.'
            }
        }
    }

    # A failed verification: nothing is extracted, swapped or installed, and the tray task comes back.
    $result = Invoke-UpdateCase 'A failed verification' 'fail' $true
    Assert ($result.Log -like '*failed build provenance verification*') "A failed verification was not the reason the update stopped:`n$($result.Log)"
    Assert ((Get-Content -LiteralPath $env:GH_FAKE_LOG -Raw) -like "*attestation verify*$zipName*") 'The verifier was not asked about the downloaded archive.'
    Assert (($result.Package -join ',') -eq ($downloadedOnly -join ',')) "A failed verification extracted the archive: $($result.Package -join ', ')"

    # A verifier that does not respond: the same outcome.
    $result = Invoke-UpdateCase 'A verifier that times out' 'hang' $true 1
    Assert ($result.Log -like '*did not respond within 1 seconds*') "A stalled verifier was not the reason the update stopped:`n$($result.Log)"
    Assert (($result.Package -join ',') -eq ($downloadedOnly -join ',')) "A stalled verifier let the archive be extracted: $($result.Package -join ', ')"

    # No tools\gh.exe: refused before anything is downloaded, so the package folder stays empty.
    $result = Invoke-UpdateCase 'A missing verifier' 'pass' $false
    Assert ($result.Log -like '*not installed with this copy of Session Insights*') "A missing verifier was not the reason the update stopped:`n$($result.Log)"
    Assert ($result.Package.Count -eq 0 -and $state.Downloads -eq 0) 'The updater downloaded or extracted a release without a verifier.'

    # An archive that does not match the release's SHA-256 file: refused before the verifier is asked and before
    # anything is extracted, even with a verifier that would pass (#452).
    Set-Content -LiteralPath (Join-Path $serverRoot "$zipName.sha256") -Value (('0' * 64) + "  $zipName") -NoNewline
    $result = Invoke-UpdateCase 'A checksum mismatch' 'pass' $true
    Assert ($result.Log -like '*failed its SHA-256 check*') "A checksum mismatch was not the reason the update stopped:`n$($result.Log)"
    Assert (-not (Test-Path -LiteralPath $env:GH_FAKE_LOG)) 'The verifier was asked about an archive that failed its checksum.'
    Assert (($result.Package -join ',') -eq ($downloadedOnly -join ',')) "A checksum mismatch let the archive be extracted: $($result.Package -join ', ')"

    # A verifier that succeeds reaches extraction: the package folder then holds the archive's app and scripts folders.
    # The archive lacks tray.ps1, so the update stops at the completeness check right after extraction, before any swap.
    New-ReleaseArchive $true
    $result = Invoke-UpdateCase 'A verified archive' 'pass' $true
    Assert ($result.Log -like '*Build provenance verified*') "A verified archive was not logged as verified:`n$($result.Log)"
    Assert ($result.Log -like '*does not contain a complete application*') "A verified archive did not reach the post-extraction check:`n$($result.Log)"
    Assert ($result.Package -contains 'app' -and $result.Package -contains 'scripts') "A verified archive was not extracted: $($result.Package -join ', ')"

    # An archive without the launcher executable is refused at the same check: every toast click would do nothing.
    New-ReleaseArchive $false -withoutLauncher $true
    $result = Invoke-UpdateCase 'An archive without the launcher executable' 'pass' $true
    Assert ($result.Log -like '*does not contain a complete application*') "An archive without SessionInsights.Open.exe was not refused as incomplete:`n$($result.Log)"

    # An archive without SessionInsights.exe is refused at the same check: the Start Menu entry of a new Setup would do nothing.
    New-ReleaseArchive $false -withoutLauncher $false -withoutApp $true
    $result = Invoke-UpdateCase 'An archive without the app executable' 'pass' $true
    Assert ($result.Log -like '*does not contain a complete application*') "An archive without SessionInsights.exe was not refused as incomplete:`n$($result.Log)"

    # The same archive with every required file passes the completeness check. The fixture's version resource is not the
    # requested one, so it stops at the version check, which this case does not look at (it ends in a plain error, not a dialog).
    New-ReleaseArchive $false
    $state.PackageSnapshots = @()
    Microsoft.PowerShell.Management\Remove-Item -LiteralPath (Join-Path $testRoot 'update.log') -ErrorAction SilentlyContinue
    try {
        & $UpdaterPath -ExpectedTag 'v1.0.4' -InstallPath $installPath -VerifierTimeoutSeconds 30
    } catch {
        Write-Host "(expected stop) $($_.Exception.Message)"
    }
    $log = Get-Content -LiteralPath (Join-Path $testRoot 'update.log') -Raw
    Assert ($log -like '*Build provenance verified*' -and $log -notlike '*does not contain a complete application*') "An archive with every required file was refused as incomplete:`n$log"
    Assert ($log -notlike '*Stopping the server*') 'The installed application was replaced by an archive that failed the version check.'

    Assert (-not (Test-Path -LiteralPath $fakeLocalAppData)) 'The test touched LOCALAPPDATA.'
} finally {
    $env:LOCALAPPDATA = $savedLocalAppData
    Microsoft.PowerShell.Management\Remove-Item Env:\GH_FAKE_MODE, Env:\GH_FAKE_LOG -ErrorAction SilentlyContinue
    Microsoft.PowerShell.Management\Remove-Item -LiteralPath $testRoot -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host 'Update flow tests passed.'
exit 0
