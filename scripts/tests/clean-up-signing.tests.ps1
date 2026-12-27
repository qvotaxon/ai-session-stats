# Tests tools/signing/clean-up-signing.ps1 (#823) with a fake logout and fake keys: nothing is stopped or deleted.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
# The script under test needs PowerShell 7.
if ($PSVersionTable.PSEdition -eq 'Desktop') { & pwsh -NoProfile -File $PSCommandPath; exit $LASTEXITCODE }

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
. (Join-Path $root 'tools\signing\clean-up-signing.ps1')

function Assert($condition, $message) { if (-not $condition) { throw $message } }

function Stop-SimplySign { $script:calls.Add('logout'); if ($script:logoutFails) { throw 'Made Up Name 823' } }
function Get-CertumThumbprint { if ($script:present) { 'AB' * 20 } }
function Test-CertificatePresent([string] $Thumbprint) { $script:present }
function Test-SigningKey([string] $Name) { $script:keys -contains $Name }
function Remove-SigningKey([string] $Name) {
  if ($Name -eq $script:stuck) { throw 'Made Up Name 823' }
  $script:calls.Add("delete $Name")
  $null = $script:keys.Remove($Name)
}

$thumbprintFile = Join-Path ([IO.Path]::GetTempPath()) ('clean-up-signing-' + [Guid]::NewGuid().ToString('N') + '.txt')
Set-Content -LiteralPath $thumbprintFile -Value ('AB' * 20)

function Invoke-Case([bool] $LogoutFails = $false, [bool] $Present = $false, [string] $Stuck = '', [string] $ThumbprintPath = $thumbprintFile) {
  $script:calls = [System.Collections.Generic.List[string]]::new()
  $script:keys = [System.Collections.Generic.List[string]]::new()
  foreach ($name in '77-2-1', '77-2-3', '77-1-1', '78-2-1') { $script:keys.Add("session-insights-signing-$name") }
  $script:logoutFails = $LogoutFails
  $script:present = $Present
  $script:stuck = $Stuck
  $script:reason = ''
  $script:output = & {
    try { Invoke-CleanUp -RunId '77' -Attempt '2' -ThumbprintPath $ThumbprintPath } catch { $script:reason = Get-Reason $_ }
  } *>&1 | Out-String
  Assert (-not $script:output.Contains('Made Up Name')) 'The output shows the text of an error.'
  return $script:reason
}

$own = 'delete session-insights-signing-77-2-1', 'delete session-insights-signing-77-2-3'

Assert ((Invoke-Case) -ceq '') 'A good clean-up failed.'
Assert (($script:calls -join ';') -ceq (@('logout') + $own -join ';')) "Other calls: $($script:calls -join ';')"
Assert (($script:keys -join ';') -ceq 'session-insights-signing-77-1-1;session-insights-signing-78-2-1') 'A key of another run or attempt was deleted.'

Assert ((Invoke-Case -LogoutFails $true -Present $true) -ceq 'clean-up-failed') 'A certificate that stays did not fail.'
Assert ($script:calls.Count -eq 3) 'After a failed logout the keys were not deleted.'
Assert ($script:output -match 'clean-up failed for: certificate') 'The part that failed is not named.'

Assert ((Invoke-Case -Stuck 'session-insights-signing-77-2-1') -ceq 'clean-up-failed') 'A key that is left did not fail.'
Assert ($script:calls -contains 'delete session-insights-signing-77-2-3') 'It did not go on after a failed key.'
Assert ((Invoke-Case -ThumbprintPath "$thumbprintFile.missing") -ceq 'clean-up-failed') 'A thumbprint that cannot be read did not fail.'
Assert (($script:calls -join ';') -ceq (@('logout') + $own -join ';')) "Without a thumbprint: $($script:calls -join ';')"
Assert ($script:output -match 'clean-up failed for: thumbprint') 'The failed read is not named.'
Remove-Item -LiteralPath $thumbprintFile
Write-Host 'clean-up-signing tests passed.'
