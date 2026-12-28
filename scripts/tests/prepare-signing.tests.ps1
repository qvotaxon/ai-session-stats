# Tests tools/signing/prepare-signing.ps1 (#823): the guard, and the keys. The keys are real temporary keys of the
# current user with a made-up run id, and every one is deleted again.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
# The script under test needs PowerShell 7.
if ($PSVersionTable.PSEdition -eq 'Desktop') { & pwsh -NoProfile -File $PSCommandPath; exit $LASTEXITCODE }

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
. (Join-Path $root 'tools\signing\prepare-signing.ps1')

function Assert($condition, $message) { if (-not $condition) { throw $message } }
$work = Join-Path ([IO.Path]::GetTempPath()) ('prepare-signing-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $work

$thumbprintFile = Join-Path $work 'certificate-thumbprint.txt'
$files = @{}
foreach ($name in 'build-setup.ps1', 'SessionInsights.iss', 'unsigned-files.json') {
  $files[$name] = Join-Path $work $name
  Set-Content -LiteralPath $files[$name] -Value "made-up $name"
}

# Runs the guard once; every value can be changed on its own.
function Invoke-Case([hashtable] $Change = @{}) {
  $case = @{ Actor = 'qvotaxon'; Starter = 'qvotaxon'; Debug = ''; StepDebug = ''; Thumbprint = 'AB' * 20; Hash = @{} }
  foreach ($key in $Change.Keys) { $case[$key] = $Change[$key] }
  Set-Content -LiteralPath $thumbprintFile -Value $case.Thumbprint
  $expected = @{}
  foreach ($path in @($files.Values) + $thumbprintFile) { $expected[$path] = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
  foreach ($name in $case.Hash.Keys) {
    $path = if ($name -eq 'certificate-thumbprint.txt') { $thumbprintFile } else { $files[$name] }
    $expected[$path] = $case.Hash[$name]
  }
  try {
    Invoke-Guard -Actor $case.Actor -Starter $case.Starter -RunnerDebug $case.Debug -StepDebug $case.StepDebug -ThumbprintPath $thumbprintFile -Expected $expected
    ''
  } catch { Get-Reason $_ }
}

$runId = "9$(Get-Random -Minimum 100000000 -Maximum 999999999)"
try {
  Assert ((Invoke-Case) -ceq '') 'A good run was stopped.'
  Assert ((Invoke-Case @{ Actor = 'somebody'; Starter = 'somebody' }) -ceq 'not-the-owner') 'Another person was let in.'
  Assert ((Invoke-Case @{ Starter = 'somebody' }) -ceq 'not-the-owner') 'A repeat by another person was let in.'
  Assert ((Invoke-Case @{ Actor = 'somebody' }) -ceq 'not-the-owner') 'A repeat of another person was let in.'
  Assert ((Invoke-Case @{ Debug = '1' }) -ceq 'debug-logging-on') 'Runner debug logging was let in.'
  Assert ((Invoke-Case @{ StepDebug = 'true' }) -ceq 'debug-logging-on') 'Step debug logging was let in.'
  foreach ($bad in ('0' * 40), '', 'PLACEHOLDER') {
    Assert ((Invoke-Case @{ Thumbprint = $bad }) -ceq 'thumbprint-missing') "The thumbprint '$bad' was let in."
  }
  foreach ($name in 'build-setup.ps1', 'SessionInsights.iss', 'unsigned-files.json', 'certificate-thumbprint.txt') {
    Assert ((Invoke-Case @{ Hash = @{ $name = '0' * 64 } }) -ceq 'file-differs') "Another $name was let in."
    Assert ((Invoke-Case @{ Hash = @{ $name = '' } }) -ceq 'file-differs') "An empty expected hash of $name was let in."
  }

  $guarded = Get-GuardFiles -Root 'C:\made-up' -BuildSetupSha256 'b' -InstallerScriptSha256 'i' -ListSha256 'l' -ThumbprintSha256 't'
  $listed = @($guarded.Keys | Sort-Object | ForEach-Object { "$_=$($guarded[$_])" })
  $wanted = @(
    'C:\made-up\scripts\installer\build-setup.ps1=b'
    'C:\made-up\scripts\installer\SessionInsights.iss=i'
    'C:\made-up\tools\signing\certificate-thumbprint.txt=t'
    'C:\made-up\tools\signing\unsigned-files.json=l') | Sort-Object
  Assert (($listed -join '|') -ceq ($wanted -join '|')) "The guard checks other files: $($listed -join ', ')"

  $env:GH_TOKEN = 'made-up-token'
  $env:GITHUB_TOKEN = 'made-up-token-2'
  Assert ((Get-JobToken) -ceq 'made-up-token') 'The token was not read.'
  Assert (-not (Test-Path Env:GH_TOKEN) -and -not (Test-Path Env:GITHUB_TOKEN)) 'A token stays in the environment.'

  $folder = Join-Path $work 'public'
  New-SigningKeys -RunId $runId -Attempt '2' -Commit ('c' * 40) -Folder $folder
  $file = Get-Content -LiteralPath (Join-Path $folder 'signing-keys.json') -Raw | ConvertFrom-Json
  Assert ($file.run -ceq $runId -and $file.attempt -ceq '2' -and $file.commit -ceq ('c' * 40)) 'The file names another run.'
  Assert ($file.random -cmatch '\A[0-9A-F]{32}\z') 'The random value is not 16 bytes.'
  Assert (@($file.keys).Count -eq 3) 'There are not three keys.'
  Assert (@($file.keys.modulus | Sort-Object -Unique).Count -eq 3) 'The keys are not three different keys.'
  foreach ($number in 1..3) {
    $name = Get-KeyName $runId '2' $number
    $key = [Security.Cryptography.CngKey]::Open($name)
    Assert ($key.KeySize -eq 3072) 'A key is not 3072 bits.'
    Assert ($key.ExportPolicy -eq [Security.Cryptography.CngExportPolicies]::None) 'A key can be exported.'
    $key.Dispose()
    # What one side encrypts with the public key from the file, the other side reads with the kept key.
    $public = $file.keys[$number - 1]
    $text = New-CodeMessage $runId '2' $number $file.random '123456' 2000000000
    $read = Unprotect-WithKey $name (Protect-Message $public.modulus $public.exponent $text)
    Assert ($read -ceq $text) 'The message did not survive the way there and back.'
    Assert (-not [Security.Cryptography.CngKey]::Exists($name)) 'A used key was not deleted.'
  }
  Write-Host 'prepare-signing tests passed.'
} finally {
  foreach ($number in 1..3) {
    $name = Get-KeyName $runId '2' $number
    if ([Security.Cryptography.CngKey]::Exists($name)) { [Security.Cryptography.CngKey]::Open($name).Delete() }
  }
  Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
