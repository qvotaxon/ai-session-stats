#Requires -Version 7.2
# The one script of the job that runs while the login is open (#823): waits for the code, logs in, signs the listed
# files and the uninstaller, has Setup compiled, signs Setup, logs out and checks everything. The login ends inside this
# script, also after a failure. It writes nothing to GitHub.
param(
  # The package as it was built. It is not changed: the files are signed in RUNNER_TEMP\setup-source.
  [string] $PackagePath,
  # The unsigned uninstaller file that the first compile wrote.
  [string] $UninstallerPath,
  [string] $AppVersion,
  # The time of every file in Setup, as build-setup.ps1 takes it.
  [string] $Time
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
. (Join-Path $PSScriptRoot 'signing-common.ps1')

$Token = $null
$PollSeconds = 2
$SignSeconds = 600
$CompileSeconds = 300
$CallSeconds = 120
$CheckSeconds = 300
$MinimumSecondsLeft = 8
$SettleSeconds = 3
$BuildScript = Join-Path $PSScriptRoot '..\..\scripts\installer\build-setup.ps1'

function Write-Line([string] $Line) { Write-Host $Line }

function Get-AccountAddress {
  $address = $env:CERTUM_ACCOUNT_ADDRESS
  Remove-Item -Path Env:CERTUM_ACCOUNT_ADDRESS -ErrorAction SilentlyContinue
  return $address
}

# One GET with the job's token. Now is GitHub's time of the answer.
function Invoke-Api([string] $Path) {
  $response = Invoke-WebRequest -Uri "https://api.github.com/repos/$($env:GITHUB_REPOSITORY)/$Path" -TimeoutSec 30 `
    -Headers @{ Authorization = "Bearer $Token"; Accept = 'application/vnd.github+json' }
  $now = [DateTimeOffset]::Parse(($response.Headers['Date'] | Select-Object -First 1), [Globalization.CultureInfo]::InvariantCulture)
  return [pscustomobject]@{ Body = ($response.Content | ConvertFrom-Json); Now = $now }
}

# Waits for the reference with exactly this name and returns the message of its commit and GitHub's time.
function Wait-Message([string] $RunId, [string] $Attempt, [int] $Number, [Diagnostics.Stopwatch] $Waited, [double] $LimitSeconds) {
  $name = Get-MessageRefName $RunId $Attempt $Number
  $Waited.Start()
  try {
    while ($true) {
      # One failed request must not end the run while the maintainer types.
      try {
        $answer = Invoke-Api "git/matching-refs/signing/$RunId-$Attempt-$Number"
        $found = @($answer.Body | Where-Object { $null -ne $_ -and $_.ref -ceq $name })
        if ($found.Count) {
          $commit = Invoke-Api "git/commits/$($found[0].object.sha)"
          return [pscustomobject]@{ Text = "$($commit.Body.message)".Trim(); Now = $commit.Now }
        }
      } catch {
        Write-Line 'A request to GitHub failed; looking again.'
      }
      if ($Waited.Elapsed.TotalSeconds -ge $LimitSeconds) { Stop-Signing 'no-message' }
      Start-Sleep -Seconds $PollSeconds
    }
  } finally {
    $Waited.Stop()
  }
}

# Without redirection, so that no output of this step is handed to the program.
function Start-LoginProgram([string] $Address, [string] $Code) {
  try {
    $null = Start-Process -FilePath (Get-SimplySignPath) -ArgumentList '/autologin', $Address, $Code
  } catch {
    Stop-Signing 'program-not-started'
  }
}

function Get-SimplySignProcessId {
  Get-Process -Name 'SimplySignDesktop' -ErrorAction SilentlyContinue | ForEach-Object Id
}

# The visible windows with their process and their texts, those of the controls in them included. A text is read to
# recognise a window and is never printed.
function Get-VisibleWindow {
  if (-not ('SessionInsightsSigning.Windows' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
namespace SessionInsightsSigning {
    public class Window { public IntPtr Handle; public int ProcessId; public string Text; }
    public static class Windows {
        delegate bool Callback(IntPtr window, IntPtr state);
        [DllImport("user32.dll")] static extern bool EnumWindows(Callback callback, IntPtr state);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, Callback callback, IntPtr state);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder text, int count);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
        static string TextOf(IntPtr window) {
            var text = new StringBuilder(1024);
            GetWindowText(window, text, text.Capacity);
            return text.ToString();
        }
        public static List<Window> Visible() {
            var found = new List<Window>();
            EnumWindows((window, state) => {
                uint owner;
                GetWindowThreadProcessId(window, out owner);
                if (IsWindowVisible(window)) {
                    var all = new StringBuilder(TextOf(window));
                    EnumChildWindows(window, (child, s) => { all.Append(' ').Append(TextOf(child)); return true; }, IntPtr.Zero);
                    found.Add(new Window { Handle = window, ProcessId = (int)owner, Text = all.ToString() });
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }
    }
}
'@
  }
  [SessionInsightsSigning.Windows]::Visible()
}

# WM_CLOSE only: no key or click is ever sent, so nothing can be accepted.
function Send-CloseWindow($Handle) {
  $null = [SessionInsightsSigning.Windows]::PostMessage($Handle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
}

# Closes a question of SimplySign about an update. Used while waiting for the login only.
function Close-UpdateQuestion {
  $ids = @(Get-SimplySignProcessId)
  foreach ($window in @(Get-VisibleWindow)) {
    if ($ids -contains $window.ProcessId -and $window.Text -match 'new version|update is available|do you want to update|aktualiz|nowa wersja') {
      Send-CloseWindow $window.Handle
      Write-Line 'a question about an update closed: yes'
    }
  }
}

# A login is one thing only: the expected certificate is in the store. The exit code of the program says nothing. A
# program that has ended can no longer make one.
function Connect-Session([string] $Address, [string] $Code, [string] $Thumbprint, [double] $LimitSeconds) {
  Start-LoginProgram $Address $Code
  $clock = [Diagnostics.Stopwatch]::StartNew()
  Start-Sleep -Seconds $SettleSeconds
  while ($true) {
    if (Test-CertificatePresent $Thumbprint) { return $true }
    if (@(Get-SimplySignProcessId).Count -eq 0) { Stop-Signing 'program-exited' }
    if ($clock.Elapsed.TotalSeconds -ge $LimitSeconds) { return $false }
    # A failed look at the windows must not end the login.
    try { Close-UpdateQuestion } catch { Write-Line 'A look at the windows failed.' }
    Start-Sleep -Seconds 1
  }
}

# The newest signtool of the Windows SDK, only when Microsoft signed it.
function Find-SignTool {
  $signtool = Get-ChildItem -Path "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\signtool.exe" -ErrorAction SilentlyContinue |
    Sort-Object { [version] $_.Directory.Parent.Name } | Select-Object -Last 1
  if (-not $signtool) { Stop-Signing 'signtool-not-found' }
  $signature = Get-AuthenticodeSignature -LiteralPath $signtool.FullName
  if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation,') {
    Stop-Signing 'signtool-wrong-publisher'
  }
  return $signtool.FullName
}

# Signs one file: 'signed', or 'session-ended'. Every try starts from a fresh unsigned copy, three tries at most. A call
# that hangs, or that fails with a new window of signtool or SimplySign, is never followed by another one: such a window
# can be a question for a PIN, and another call could count as a try of it.
function Invoke-SignFile($Context, [string] $Target, [string] $Fresh) {
  foreach ($try in 1..3) {
    $left = $SignSeconds - $Context.Signing.Elapsed.TotalSeconds
    if ($left -le 0) { Stop-Signing 'sign-time-over' }
    Copy-Item -LiteralPath $Fresh -Destination $Target -Force
    $arguments = @($Context.SignToolPrefix) + @('sign', '/sha1', $Context.Thumbprint, '/fd', 'sha256')
    if ($Context.TimestampUrl) { $arguments += @('/tr', $Context.TimestampUrl, '/td', 'sha256') }
    $before = @{}
    try { foreach ($window in @(Get-VisibleWindow)) { $before["$($window.Handle)"] = $true } } catch { Write-Line 'A look at the windows failed.' }
    $seen = @{ Window = $false }
    $watch = {
      param($Id)
      try {
        $owners = @($Id) + @(Get-SimplySignProcessId)
        foreach ($window in @(Get-VisibleWindow)) {
          if (-not $before.ContainsKey("$($window.Handle)") -and $owners -contains $window.ProcessId) { $seen.Window = $true }
        }
      } catch {
        # A failed look never decides anything: the clock does.
        $null = $_
      }
    }
    $limit = [Math]::Min([double] $CallSeconds, $left)
    $Context.Signing.Start()
    try {
      $call = Invoke-Guarded $Context.SignToolFile ($arguments + $Target) $limit $watch
    } finally {
      $Context.Signing.Stop()
    }
    if (-not $call.TimedOut -and $call.ExitCode -eq 0) { return 'signed' }
    if ($call.TimedOut -and $limit -lt $CallSeconds) { Stop-Signing 'sign-time-over' }
    if ($seen.Window) { Stop-Signing 'sign-window' }
    if ($call.TimedOut) { Stop-Signing 'sign-hang' }
    Write-Line "signtool failed, try $try"
    if (-not (Test-CertificatePresent $Context.Thumbprint)) { return 'session-ended' }
  }
  Stop-Signing 'sign-failed'
}

# Runs one of the checks or the build in Windows PowerShell 5.1. Its output is never shown; the answer comes back in a
# file. Returns what the script returned, or stops with the given word.
function Invoke-InWindowsPowerShell([string] $Script, [hashtable] $Parameters, [string] $Failure, [double] $LimitSeconds) {
  $quote = { param($Value) "'$("$Value".Replace("'", "''"))'" }
  $answer = Join-Path $env:RUNNER_TEMP "answer-$([Guid]::NewGuid().ToString('N')).txt"
  $given = ($Parameters.Keys | ForEach-Object { "-$_ $(& $quote $Parameters[$_])" }) -join ' '
  $command = @"
`$ErrorActionPreference = 'Stop'
`$ProgressPreference = 'SilentlyContinue'
`$env:PSModulePath = Join-Path `$PSHOME 'Modules'
`$result = & $(& $quote $Script) $given
[IO.File]::WriteAllText($(& $quote $answer), 'ok' + "``n" + (ConvertTo-Json -InputObject `$result -Depth 3))
"@
  $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
  $exe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
  try {
    $null = Invoke-Guarded $exe @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', $encoded) $LimitSeconds
    if (-not (Test-Path -LiteralPath $answer)) { Stop-Signing $Failure }
    $text = [IO.File]::ReadAllText($answer)
    $json = $text.Substring($text.IndexOf("`n") + 1).Trim()
    if ($json) { $json | ConvertFrom-Json }
  } finally {
    Remove-Item -LiteralPath $answer -Force -ErrorAction SilentlyContinue
  }
}

# Does what is left, in order. Returns 'done', or 'session-ended' with Next at the file that still has to be signed.
function Invoke-Remaining($Context) {
  while ($Context.Next -lt $Context.Steps.Count) {
    $step = $Context.Steps[$Context.Next]
    if ($step.Kind -eq 'compile') {
      $parameters = @{ Mode = 'SignedUninstaller'; Time = $Context.Time; AppVersion = $Context.AppVersion }
      if ($Context.CompilerPath) { $parameters.CompilerPath = $Context.CompilerPath }
      $null = Invoke-InWindowsPowerShell $BuildScript $parameters 'compile-failed' $CompileSeconds
      Copy-Item -LiteralPath $Context.Setup -Destination $Context.UnsignedSetup -Force
      Write-Line 'Setup compiled: yes'
    } else {
      if ((Invoke-SignFile $Context $step.Target $step.Fresh) -eq 'session-ended') { return 'session-ended' }
      $Context.Signed++
      Write-Line "signature $($Context.Signed) of $($Context.Total)"
    }
    $Context.Next++
  }
  return 'done'
}

function Invoke-Release {
  param(
    [string] $PackagePath, [string] $UninstallerPath, [string] $AppVersion, [string] $Time, [string] $Address,
    [string] $RunId, [string] $Attempt, [string] $Thumbprint, [string] $SignToolFile, [string[]] $SignToolPrefix = @(),
    [string] $TimestampUrl = 'http://time.certum.pl', [string] $CompilerPath, [string] $CheckFolder, [double] $LoginSeconds = 120, [double] $CodeSeconds = 600
  )
  if ([string]::IsNullOrEmpty($Address)) { Stop-Signing 'address-empty' }
  # The form is checked before the value goes into a line of the log or onto a command line.
  if ($Address -cnotmatch '\A[A-Za-z0-9._+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\z') { Stop-Signing 'address-wrong' }
  Write-Line "::add-mask::$Address"
  if (-not (Test-Thumbprint $Thumbprint)) { Stop-Signing 'thumbprint-missing' }
  $random = (Get-Content -LiteralPath (Join-Path $env:RUNNER_TEMP "signing-keys\$KeyFileName") -Raw | ConvertFrom-Json).random

  $package = (Resolve-Path -LiteralPath $PackagePath).ProviderPath
  $uninstaller = (Resolve-Path -LiteralPath $UninstallerPath).ProviderPath
  # Before any code is waited for: this list decides what is signed.
  $listed = @(Invoke-InWindowsPowerShell (Join-Path $CheckFolder 'check-package-signatures.ps1') @{ Path = $package } 'package-check-failed' $CheckSeconds |
      ForEach-Object { $_ })
  if ($listed.Count -eq 0) { Stop-Signing 'nothing-to-sign' }

  $tree = Join-Path $env:RUNNER_TEMP 'setup-source'
  $uninstallerFolder = Join-Path $env:RUNNER_TEMP 'setup-uninstaller'
  $unsigned = Join-Path $env:RUNNER_TEMP 'signing-unsigned'
  if (Test-Path -LiteralPath $tree) { Stop-Signing 'tree-already-there' }
  $null = New-Item -ItemType Directory -Force -Path $uninstallerFolder, $unsigned
  Copy-Item -LiteralPath $package -Destination $tree -Recurse
  $signedUninstaller = Join-Path $uninstallerFolder (Split-Path -Leaf $uninstaller)
  Copy-Item -LiteralPath $uninstaller -Destination $signedUninstaller -Force
  $setup = Join-Path $env:RUNNER_TEMP 'built\SessionInsights-Setup.exe'
  $unsignedSetup = Join-Path $unsigned 'setup.exe'

  $steps = @($listed | ForEach-Object { [pscustomobject]@{ Kind = 'sign'; Target = (Join-Path $tree $_.path); Fresh = (Join-Path $package $_.path) } })
  $steps += [pscustomobject]@{ Kind = 'sign'; Target = $signedUninstaller; Fresh = $uninstaller }
  $steps += [pscustomobject]@{ Kind = 'compile' }
  $steps += [pscustomobject]@{ Kind = 'sign'; Target = $setup; Fresh = $unsignedSetup }
  $context = [pscustomobject]@{
    Steps = $steps; Next = 0; Signed = 0; Total = $steps.Count - 1; Signing = [Diagnostics.Stopwatch]::new()
    SignToolFile = $SignToolFile; SignToolPrefix = $SignToolPrefix; Thumbprint = $Thumbprint; TimestampUrl = $TimestampUrl
    Time = $Time; AppVersion = $AppVersion; CompilerPath = $CompilerPath; Setup = $setup; UnsignedSetup = $unsignedSetup
  }

  Stop-SimplySign
  if (@(Get-CertumThumbprint).Count -ne 0 -or (Test-CertificatePresent $Thumbprint)) { Stop-Signing 'certificate-already-present' }

  $waited = [Diagnostics.Stopwatch]::new()
  $logins = 0
  $done = $false
  $why = ''
  foreach ($number in 1..3) {
    # Before a code is asked for, so that none is typed that cannot be used.
    if ($logins -ge 2) { Stop-Signing 'no-login-left' }
    Write-Line "${why}waiting for code $number"
    $message = Wait-Message $RunId $Attempt $number $waited $CodeSeconds
    $text = Unprotect-WithKey (Get-KeyName $RunId $Attempt $number) $message.Text
    $read = Read-CodeMessage $text $RunId $Attempt $number $random
    Write-Line "::add-mask::$($read.Code)"
    if ($read.ValidUntil - $message.Now.ToUnixTimeSeconds() -lt $MinimumSecondsLeft) {
      $why = "code $number came too late, "
      continue
    }
    $logins++
    $gone = $false
    try {
      # A code that is refused while it is still valid is not followed by another one.
      if (-not (Connect-Session $Address $read.Code $Thumbprint $LoginSeconds)) { Stop-Signing 'login-failed' }
      Write-Line 'logged in: yes'
      $result = Invoke-Remaining $context
    } finally {
      $gone = Test-GoneAfterLogout $Thumbprint
      Write-Line "certificate gone after logout: $(if ($gone) { 'yes' } else { 'no' })"
    }
    if (-not $gone) { Stop-Signing 'certificate-still-present' }
    if ($result -eq 'done') {
      $done = $true
      break
    }
    $why = 'session ended, '
  }
  if (-not $done) { Stop-Signing 'no-code-left' }

  $null = Invoke-InWindowsPowerShell (Join-Path $CheckFolder 'check-signed-package.ps1') @{
    BuiltPath = $package; SignedPath = $tree; BuiltUninstallerPath = $uninstaller; SignedUninstallerPath = $signedUninstaller
  } 'check-failed' $CheckSeconds
  $null = Invoke-InWindowsPowerShell (Join-Path $CheckFolder 'check-signed-file.ps1') @{
    BuiltPath = $unsignedSetup; SignedPath = $setup; ExpectedThumbprint = $Thumbprint
  } 'check-failed' $CheckSeconds
  Write-Line "signed and checked: $($context.Total) files"
}

# The tests load the functions only.
if ($MyInvocation.InvocationName -eq '.') { return }

try {
  $Token = Get-JobToken
  $address = Get-AccountAddress
  Assert-Runner
  Assert-NoDebug $env:RUNNER_DEBUG $env:ACTIONS_STEP_DEBUG
  $thumbprint = "$(Get-Content -LiteralPath (Join-Path $PSScriptRoot 'certificate-thumbprint.txt') -Raw)".Trim()
  Invoke-Release -PackagePath $PackagePath -UninstallerPath $UninstallerPath -AppVersion $AppVersion -Time $Time -Address $address `
    -RunId $env:GITHUB_RUN_ID -Attempt $env:GITHUB_RUN_ATTEMPT -Thumbprint $thumbprint -SignToolFile (Find-SignTool) `
    -CheckFolder $PSScriptRoot
} catch {
  Write-Line "reason: $(Get-Reason $_)"
  exit 1
}
exit 0
