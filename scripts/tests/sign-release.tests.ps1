# Tests tools/signing/sign-release.ps1 (#823) with fakes of GitHub, the login program, signtool, the compiler, the
# checks and the certificate store. The codes, the address and the names are made up. The message keys are real
# temporary keys of the current user and are deleted again. SimplySign Desktop is never started.
# Only in CI, one case signs with a throwaway certificate and the real signtool, and removes the certificate and its key.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
# The script under test needs PowerShell 7.
if ($PSVersionTable.PSEdition -eq 'Desktop') { & pwsh -NoProfile -File $PSCommandPath; exit $LASTEXITCODE }

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
. (Join-Path $root 'tools\signing\prepare-signing.ps1')
. (Join-Path $root 'tools\signing\sign-release.ps1')

function Assert($condition, $message) { if (-not $condition) { throw $message } }

$work = Join-Path ([IO.Path]::GetTempPath()) ('sign-release-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work
$runId = "9$(Get-Random -Minimum 100000000 -Maximum 999999999)"
$madeUpName = 'Made Up Name 823'
$address = 'someone@example.invalid'
$thumbprint = 'AB' * 20
$pwshExe = Join-Path $PSHOME 'pwsh.exe'

# ---- the fake programs, which all print the made-up name ----

$fakeSignTool = Join-Path $work 'fake-signtool.ps1'
[IO.File]::WriteAllText($fakeSignTool, @'
$target = $args[-1]
$count = @(Get-Content -LiteralPath $env:FAKE_SIGNLOG -ErrorAction SilentlyContinue).Count + 1
Add-Content -LiteralPath $env:FAKE_SIGNLOG -Value "$([IO.Path]::GetFileName($target))|$([IO.File]::ReadAllText($target))"
Add-Content -LiteralPath $target -Value '+signed' -NoNewline
Write-Output 'Signing with Made Up Name 823'
[Console]::Error.WriteLine('Made Up Name 823')
if (@("$env:FAKE_ENDS_AT" -split ',') -contains "$count") { Set-Content -LiteralPath $env:FAKE_ENDED -Value 'x'; exit 1 }
if (@("$env:FAKE_FAILS_AT" -split ',') -contains "$count") { exit 2 }
exit 0
'@)

$fakeCompiler = Join-Path $work 'fake-iscc.ps1'
[IO.File]::WriteAllText($fakeCompiler, @'
$output = @($args | Where-Object { $_ -like '/O*' })[0].Substring(2)
Write-Output 'Made Up Name 823'
if ($env:FAKE_COMPILE_FAILS -eq '1') { exit 2 }
Copy-Item -LiteralPath $env:FAKE_SETUP_SOURCE -Destination (Join-Path $output 'SessionInsights-Setup.exe')
Add-Content -LiteralPath $env:FAKE_SIGNLOG -Value 'compile|'
exit 0
'@)

$checks = Join-Path $work 'checks'
$null = New-Item -ItemType Directory -Path $checks
[IO.File]::WriteAllText((Join-Path $checks 'check-package-signatures.ps1'), @'
param([string] $Path)
Write-Host 'Made Up Name 823'
return , @([pscustomobject]@{ path = 'app/one.dll'; maker = 'ours' }, [pscustomobject]@{ path = 'app/two.exe'; maker = 'other' })
'@)
[IO.File]::WriteAllText((Join-Path $checks 'check-signed-package.ps1'), @'
param([string] $BuiltPath, [string] $SignedPath, [string] $BuiltUninstallerPath, [string] $SignedUninstallerPath)
Write-Host 'Made Up Name 823'
if ($env:FAKE_CHECK_FAILS -eq '1') { throw 'Made Up Name 823' }
'@)
[IO.File]::WriteAllText((Join-Path $checks 'check-signed-file.ps1'), @'
param([string] $BuiltPath, [string] $SignedPath, [string] $ExpectedThumbprint)
Write-Host 'Made Up Name 823'
Add-Content -LiteralPath $env:FAKE_SIGNLOG -Value 'checked|'
'@)

# ---- the fake of GitHub, the login program and the store ----

$script:refs = @{}
$script:logins = [System.Collections.Generic.List[string]]::new()
$script:logouts = 0
$script:accepts = $true
$script:loggedIn = $false

function Invoke-Api([string] $Path) {
  $now = [DateTimeOffset]::UtcNow
  if ($Path -like 'git/matching-refs/*') {
    $prefix = 'refs/' + $Path.Substring('git/matching-refs/'.Length)
    $found = @($script:refs.Keys | Where-Object { $_.StartsWith($prefix) } | ForEach-Object { [pscustomobject]@{ ref = $_; object = [pscustomobject]@{ sha = $_ } } })
    return [pscustomobject]@{ Body = $found; Now = $now }
  }
  if ($Path -like 'git/commits/*') {
    return [pscustomobject]@{ Body = [pscustomobject]@{ message = $script:refs[$Path.Substring('git/commits/'.Length)] }; Now = $now }
  }
  throw "Unexpected call: $Path"
}

function Start-LoginProgram([string] $Address, [string] $Code) {
  $script:logins.Add("$Address $Code")
  Remove-Item -LiteralPath $env:FAKE_ENDED -ErrorAction SilentlyContinue
  $script:loggedIn = $script:accepts
}
function Test-CertificatePresent([string] $Thumbprint) { $script:loggedIn -and -not (Test-Path -LiteralPath $env:FAKE_ENDED) }
function Get-CertumThumbprint { if ($script:loggedIn -and -not (Test-Path -LiteralPath $env:FAKE_ENDED)) { $script:thumbprint } }
# The call before the first login is not a logout.
function Stop-SimplySign { if ($script:logins.Count) { $script:logouts++ }; $script:loggedIn = $false }

# ---- a case ----

function New-Case {
  $folder = Join-Path $work ([Guid]::NewGuid().ToString('N'))
  $package = Join-Path $folder 'package'
  $null = New-Item -ItemType Directory -Path (Join-Path $package 'app'), (Join-Path $folder 'runner')
  [IO.File]::WriteAllText((Join-Path $package 'app\one.dll'), 'one')
  [IO.File]::WriteAllText((Join-Path $package 'app\two.exe'), 'two')
  [IO.File]::WriteAllText((Join-Path $folder 'uninst-made-up.e32'), 'uninstaller')
  [IO.File]::WriteAllText((Join-Path $folder 'setup.bin'), 'setup')
  $env:RUNNER_TEMP = Join-Path $folder 'runner'
  $env:FAKE_SIGNLOG = Join-Path $folder 'sign.log'
  $env:FAKE_ENDED = Join-Path $folder 'ended'
  $env:FAKE_SETUP_SOURCE = Join-Path $folder 'setup.bin'
  $env:FAKE_ENDS_AT = ''
  $env:FAKE_FAILS_AT = ''
  $env:FAKE_CHECK_FAILS = ''
  $env:FAKE_COMPILE_FAILS = ''
  Remove-Keys
  New-SigningKeys -RunId $runId -Attempt '1' -Commit ('c' * 40) -Folder (Join-Path $env:RUNNER_TEMP 'signing-keys')
  $script:keyFile = Get-Content -LiteralPath (Join-Path $env:RUNNER_TEMP 'signing-keys\signing-keys.json') -Raw | ConvertFrom-Json
  $script:refs = @{}
  $script:logins.Clear()
  $script:logouts = 0
  $script:accepts = $true
  $script:loggedIn = $false
  $script:folder = $folder
}

function Remove-Keys {
  foreach ($number in 1..3) {
    $name = Get-KeyName $runId '1' $number
    if ([Security.Cryptography.CngKey]::Exists($name)) { [Security.Cryptography.CngKey]::Open($name).Delete() }
  }
}

# The message the helper would send, under the given reference.
function Add-Message([int] $Number, [string] $Code, [int] $ValidFor = 25, [string] $Text = '', [int] $Key = 0) {
  if (-not $Text) {
    $Text = New-CodeMessage $runId '1' $Number $script:keyFile.random $Code ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds() + $ValidFor)
  }
  if ($Key -eq 0) { $Key = $Number }
  $public = $script:keyFile.keys[$Key - 1]
  $script:refs["refs/signing/$runId-1-$Number"] = Protect-Message $public.modulus $public.exponent $Text
}

# Runs the whole signing and returns the reason; $script:output holds every line it printed.
function Invoke-Case([hashtable] $Change = @{}) {
  $case = @{
    PackagePath = (Join-Path $script:folder 'package'); UninstallerPath = (Join-Path $script:folder 'uninst-made-up.e32')
    AppVersion = '1.2.3'; Time = '2026-01-02T03:04:05+00:00'; Address = $address; RunId = $runId; Attempt = '1'
    Thumbprint = $thumbprint; SignToolFile = $pwshExe; SignToolPrefix = @('-NoProfile', '-File', $fakeSignTool)
    TimestampUrl = 'http://timestamp.invalid'; CompilerPath = $fakeCompiler; CheckFolder = $checks
    LoginSeconds = 1; CodeSeconds = 3
  }
  foreach ($key in $Change.Keys) { $case[$key] = $Change[$key] }
  $script:reason = ''
  $script:output = & {
    try { Invoke-Release @case } catch { $script:reason = Get-Reason $_ }
  } *>&1 | Out-String
  return $script:reason
}

function Get-Signed { @(Get-Content -LiteralPath $env:FAKE_SIGNLOG -ErrorAction SilentlyContinue) }

function Assert-Quiet([string] $What) {
  $shown = ($script:output -split "`r?`n" | Where-Object { $_ -notlike '::add-mask::*' }) -join "`n"
  foreach ($secret in $madeUpName, $address, '111111', '222222', '333333') {
    Assert (-not $shown.Contains($secret)) "${What}: the output shows '$secret'."
  }
}

try {
  # ---- a good run ----
  New-Case; Add-Message 1 '111111'
  $reason = Invoke-Case
  Assert ($reason -ceq '') "A good run stopped: $reason`n$($script:output)"
  $signed = @(Get-Signed)
  Assert (($signed -join ';') -ceq 'one.dll|one;two.exe|two;uninst-made-up.e32|uninstaller;compile|;SessionInsights-Setup.exe|setup;checked|') "Another order: $($signed -join ';')"
  Assert (($script:logins -join ';') -ceq "$address 111111") 'The code did not go to the login program once.'
  Assert ($script:logouts -eq 1) 'Not one logout.'
  Assert ([IO.File]::ReadAllText((Join-Path $script:folder 'package\app\one.dll')) -ceq 'one') 'The unsigned package was changed.'
  Assert ([IO.File]::ReadAllText((Join-Path $env:RUNNER_TEMP 'setup-source\app\one.dll')) -ceq 'one+signed') 'The signed file is not in the tree.'
  Assert (-not [Security.Cryptography.CngKey]::Exists((Get-KeyName $runId '1' 1))) 'The used key is still there.'
  Assert ([Security.Cryptography.CngKey]::Exists((Get-KeyName $runId '1' 2))) 'A key that was not used is gone.'
  Assert ($script:output -match 'waiting for code 1') 'The log does not say what it waits for.'
  Assert ($script:output -match '::add-mask::111111') 'The code was not masked.'
  Assert-Quiet 'A good run'

  # ---- what stops before a login ----
  # One that the logout does not remove.
  New-Case; function Get-CertumThumbprint { 'CD' * 20 }
  Assert ((Invoke-Case) -ceq 'certificate-already-present') 'A certificate at the start did not stop.'
  Assert ($script:logins.Count -eq 0) 'It logged in anyway.'
  function Get-CertumThumbprint { if ($script:loggedIn -and -not (Test-Path -LiteralPath $env:FAKE_ENDED)) { $script:thumbprint } }
  New-Case; Assert ((Invoke-Case @{ Address = '' }) -ceq 'address-empty') 'An empty address did not stop.'
  New-Case; Assert ((Invoke-Case @{ Address = 'a b@example.invalid' }) -ceq 'address-wrong') 'An address with a space did not stop.'
  $env:CERTUM_ACCOUNT_ADDRESS = $address
  Assert ((Get-AccountAddress) -ceq $address -and -not (Test-Path Env:CERTUM_ACCOUNT_ADDRESS)) 'The address stays in the environment.'

  # ---- messages that are refused ----
  $later = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() + 25
  New-Case
  $random = $script:keyFile.random
  $wrong = @{
    'another run'          = New-CodeMessage '1' '1' 1 $random '111111' $later
    'another attempt'      = New-CodeMessage $runId '2' 1 $random '111111' $later
    'another number'       = New-CodeMessage $runId '1' 2 $random '111111' $later
    'another random value' = New-CodeMessage $runId '1' 1 ('0' * 32) '111111' $later
    'other characters'     = New-CodeMessage $runId '1' 1 $random "11111`r" $later
    'a command'            = New-CodeMessage $runId '1' 1 $random '111111 /close' $later
    'a line more'          = (New-CodeMessage $runId '1' 1 $random '111111' $later) + "`nmore"
  }
  foreach ($what in $wrong.Keys) {
    New-Case
    $text = $wrong[$what].Replace($random, $script:keyFile.random)
    Add-Message 1 '' -Text $text
    Assert ((Invoke-Case) -ceq 'message-wrong') "A message with $what was not refused."
    Assert ($script:logins.Count -eq 0 -and @(Get-Signed).Count -eq 0) "A message with $what led to a login."
    Assert-Quiet "A message with $what"
  }
  New-Case; Add-Message 1 '111111' -Key 2
  Assert ((Invoke-Case) -ceq 'message-unreadable') 'A message for another key was not refused.'
  New-Case; Add-Message 1 '111111'; $script:refs["refs/signing/$runId-1-10"] = $script:refs["refs/signing/$runId-1-1"]; $script:refs.Remove("refs/signing/$runId-1-1")
  Assert ((Invoke-Case) -ceq 'no-message') 'A reference whose name only begins the same was taken.'

  # ---- late, refused, ended ----
  New-Case; Add-Message 1 '111111' -ValidFor 5; Add-Message 2 '222222'
  Assert ((Invoke-Case) -ceq '') "A late code did not ask for the next: $($script:reason)"
  Assert (($script:logins -join ';') -ceq "$address 222222") 'The late code was used.'
  Assert ($script:output -match 'code 1 came too late, waiting for code 2') 'The log does not say that code 1 was late.'
  Assert-Quiet 'A late code'

  New-Case; Add-Message 1 '111111'; Add-Message 2 '222222'; $script:accepts = $false
  Assert ((Invoke-Case) -ceq 'login-failed') 'A refused code did not stop.'
  Assert ($script:logins.Count -eq 1 -and @(Get-Signed).Count -eq 0) 'After a refused code it went on.'
  Assert ($script:logouts -eq 1) 'No logout after a failed login.'
  Assert-Quiet 'A refused code'

  New-Case; Add-Message 1 '111111'; Add-Message 2 '222222'; $env:FAKE_ENDS_AT = '2'
  Assert ((Invoke-Case) -ceq '') "An ended session did not resume: $($script:reason)"
  Assert ($script:output -match 'session ended, waiting for code 2') 'The log does not say that the session ended.'
  Assert ($script:logins.Count -eq 2 -and $script:logouts -eq 2) 'Not two logins and two logouts.'
  $names = @(Get-Signed | ForEach-Object { $_ })
  Assert (($names -join ';') -ceq 'one.dll|one;two.exe|two;two.exe|two;uninst-made-up.e32|uninstaller;compile|;SessionInsights-Setup.exe|setup;checked|') "Another order: $($names -join ';')"

  # ---- signtool, compiler, checks ----
  New-Case; Add-Message 1 '111111'; $env:FAKE_FAILS_AT = '1'
  Assert ((Invoke-Case) -ceq '') "One failure was not tried again: $($script:reason)"
  Assert ((@(Get-Signed)[0..1] -join ';') -ceq 'one.dll|one;one.dll|one') 'The next try did not start from a fresh copy.'
  New-Case; Add-Message 1 '111111'; $env:FAKE_FAILS_AT = '1,2,3'
  Assert ((Invoke-Case) -ceq 'sign-failed') 'Exit code 2 was not a failure.'
  Assert (@(Get-Signed).Count -eq 3) 'Not three tries.'
  Assert ($script:logouts -eq 1) 'No logout after a failed signature.'
  Assert-Quiet 'A failed signature'
  New-Case; Add-Message 1 '111111'; $env:FAKE_COMPILE_FAILS = '1'
  Assert ((Invoke-Case) -ceq 'compile-failed') 'A failed compile did not stop.'
  Assert ($script:logouts -eq 1) 'No logout after a failed compile.'
  Assert-Quiet 'A failed compile'
  New-Case; Add-Message 1 '111111'; $env:FAKE_CHECK_FAILS = '1'
  Assert ((Invoke-Case) -ceq 'check-failed') 'A failed check did not stop.'
  Assert-Quiet 'A failed check'

  # ---- a throwaway certificate, in CI only ----
  if ($env:CI -cne 'true') {
    Write-Host 'Skipped outside CI: signing with a throwaway certificate.'
  } else {
    $windowsPowerShell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $savedModules = $env:PSModulePath
    $env:PSModulePath = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\Modules'
    $throwaway = $null
    try {
      $throwaway = "$(& $windowsPowerShell -NoProfile -NonInteractive -Command "(New-SelfSignedCertificate -Type CodeSigningCert -Subject 'CN=$madeUpName' -CertStoreLocation Cert:\CurrentUser\My -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddDays(1)).Thumbprint")".Trim()
      $env:PSModulePath = $savedModules
      Assert (Test-Thumbprint $throwaway) 'No throwaway certificate was made.'
      New-Case; Add-Message 1 '111111'
      $program = Join-Path $script:folder 'program.dll'
      Add-Type -TypeDefinition 'public class MadeUp { }' -OutputAssembly $program -OutputType Library
      foreach ($target in 'package\app\one.dll', 'package\app\two.exe', 'uninst-made-up.e32', 'setup.bin') {
        Copy-Item -LiteralPath $program -Destination (Join-Path $script:folder $target) -Force
      }
      $real = Join-Path $script:folder 'checks'
      $null = New-Item -ItemType Directory -Path $real
      Copy-Item -LiteralPath (Join-Path $checks 'check-package-signatures.ps1') -Destination $real
      foreach ($name in 'check-signed-package.ps1', 'check-signed-file.ps1') { Copy-Item -LiteralPath (Join-Path $root "tools\signing\$name") -Destination $real }
      Set-Content -LiteralPath (Join-Path $real 'certificate-thumbprint.txt') -Value $throwaway
      Set-Content -LiteralPath (Join-Path $real 'unsigned-files.json') -Value '[{ "path": "app/one.dll", "maker": "ours" }, { "path": "app/two.exe", "maker": "other" }]'
      $reason = Invoke-Case @{ Thumbprint = $throwaway; SignToolFile = (Find-SignTool); SignToolPrefix = @(); TimestampUrl = ''; CheckFolder = $real }
      # The certificate is not trusted and there is no timestamp, so the real checks refuse the result.
      Assert ($reason -ceq 'check-failed') "With the throwaway certificate: $reason`n$($script:output)"
      $bytes = [IO.File]::ReadAllBytes((Join-Path $env:RUNNER_TEMP 'setup-source\app\one.dll'))
      Assert ($bytes.Length -gt (Get-Item -LiteralPath $program).Length) 'signtool did not sign.'
      Assert-Quiet 'The throwaway certificate'
    } finally {
      $env:PSModulePath = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\Modules'
      if ($throwaway) { & $windowsPowerShell -NoProfile -NonInteractive -Command "Remove-Item -LiteralPath 'Cert:\CurrentUser\My\$throwaway' -DeleteKey" }
      $env:PSModulePath = $savedModules
    }
  }
  Write-Host 'sign-release tests passed.'
} finally {
  Remove-Keys
  Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
