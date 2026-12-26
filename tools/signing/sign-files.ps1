# Signs files with signtool while the private key stays somewhere else (#715). No phase sees a credential: whoever holds
# the key reads <file name>.dig from the digest folder and writes <file name>.dig.signed next to it.
#
#   Prepare    signtool sign /dg   writes <file name>.dig and <file name>.p7u; needs only the public certificate
#   Attach     signtool sign /di   puts <file name>.dig.signed into the file
#   Timestamp  signtool timestamp  RFC 3161; the only step that is tried again
#   Verify     signtool verify     the signature must be trusted and timestamped
#
# Every signtool exit code other than 0 is a failure, the warning code 2 included.
param(
  [Parameter(Mandatory = $true)][ValidateSet('Prepare', 'Attach', 'Timestamp', 'Verify')][string] $Phase,
  [Parameter(Mandatory = $true)][string[]] $Files,
  # Prepare and Attach. One folder for all files; signtool names its files after the file name only.
  [string] $DigestDirectory,
  # Prepare. The public certificate, PEM or DER.
  [string] $CertificatePath,
  [string] $SignToolPath,
  [string] $TimestampUrl = 'http://time.certum.pl',
  [int] $RetryDelaySeconds = 10
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Find-SignTool {
  $bin = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Windows Kits\10\bin'
  $found = @(Get-ChildItem -Path (Join-Path $bin '*\x64\signtool.exe') -ErrorAction SilentlyContinue |
    Sort-Object { [version] $_.Directory.Parent.Name } -Descending)
  if ($found.Count -eq 0) { throw 'signtool.exe was not found in the Windows SDK. Install the SDK or pass -SignToolPath.' }
  return $found[0].FullName
}

# Returns the exit code. The output of signtool goes to the host, so it is never part of a return value.
function Invoke-SignTool([string[]] $Arguments) {
  # Windows PowerShell turns redirected native error output into a terminating error before the exit code is read.
  $ErrorActionPreference = 'Continue'
  # A signtool that cannot start sets no exit code; without this the one of an earlier program would count.
  $global:LASTEXITCODE = -1
  & $tool @Arguments | Out-Host
  return $LASTEXITCODE
}

function Assert-SignTool([string[]] $Arguments, [string] $Step, [string] $File) {
  $code = Invoke-SignTool $Arguments
  if ($code -ne 0) { throw "$Step failed for $(Split-Path -Leaf $File): signtool exit code $code." }
}

$paths = @($Files | ForEach-Object {
    if (-not (Test-Path -LiteralPath $_ -PathType Leaf)) { throw "File to sign not found: $_" }
    (Resolve-Path -LiteralPath $_).ProviderPath
  })
$names = @($paths | ForEach-Object { (Split-Path -Leaf $_).ToLowerInvariant() })
if (@($names | Sort-Object -Unique).Count -ne $names.Count) { throw 'Two files to sign have the same file name; their digest files would overwrite each other.' }

if ($Phase -eq 'Prepare' -or $Phase -eq 'Attach') {
  if (-not $DigestDirectory) { throw "$Phase needs -DigestDirectory." }
  $null = New-Item -ItemType Directory -Force -Path $DigestDirectory
  $DigestDirectory = (Resolve-Path -LiteralPath $DigestDirectory).ProviderPath
}
$tool = if ($SignToolPath) { $SignToolPath } else { Find-SignTool }

switch ($Phase) {
  'Prepare' {
    if (-not $CertificatePath -or -not (Test-Path -LiteralPath $CertificatePath -PathType Leaf)) { throw 'Prepare needs -CertificatePath, the public certificate.' }
    foreach ($file in $paths) {
      $base = Join-Path $DigestDirectory (Split-Path -Leaf $file)
      # A signature left over from an earlier run must never be attached to this one.
      foreach ($old in "$base.dig", "$base.dig.signed", "$base.p7u") {
        if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Force }
      }
      Assert-SignTool @('sign', '/fd', 'SHA256', '/f', $CertificatePath, '/dg', $DigestDirectory, $file) 'Prepare' $file
      foreach ($made in "$base.dig", "$base.p7u") {
        if (-not (Test-Path -LiteralPath $made)) { throw "Prepare did not write $(Split-Path -Leaf $made)." }
      }
    }
  }
  'Attach' {
    # All of them first, so that a missing signature leaves every file as it was.
    foreach ($file in $paths) {
      $base = Join-Path $DigestDirectory (Split-Path -Leaf $file)
      foreach ($needed in "$base.dig.signed", "$base.p7u") {
        if (-not (Test-Path -LiteralPath $needed)) { throw "Attach needs $(Split-Path -Leaf $needed), which is missing." }
      }
    }
    foreach ($file in $paths) {
      # No /fd here: signtool refuses it next to /di. The digest algorithm was fixed by Prepare.
      Assert-SignTool @('sign', '/di', $DigestDirectory, $file) 'Attach' $file
    }
  }
  'Timestamp' {
    foreach ($file in $paths) {
      for ($attempt = 1; ; $attempt++) {
        $code = Invoke-SignTool @('timestamp', '/tr', $TimestampUrl, '/td', 'SHA256', $file)
        if ($code -eq 0) { break }
        if ($attempt -ge 3) { throw "Timestamp failed for $(Split-Path -Leaf $file) after $attempt attempts: signtool exit code $code." }
        Start-Sleep -Seconds $RetryDelaySeconds
      }
    }
  }
  'Verify' {
    foreach ($file in $paths) {
      # /tw makes a missing timestamp a warning, and a warning is a failure here.
      Assert-SignTool @('verify', '/pa', '/all', '/tw', $file) 'Verify' $file
    }
  }
}
