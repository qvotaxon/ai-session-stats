#Requires -Version 5.1
# #715 trial C1: does Inno Setup give byte-identical Setup.exe on two runners, with a signed uninstaller file in it?
# Runs on GitHub's runners only. The certificate is a throwaway, made in the job; its key cannot be exported and is
# deleted in the same step. No Setup.exe leaves a runner: only checksums, per 512 bytes. No timestamp server is used.
param(
    [Parameter(Mandatory)][ValidateSet('Prepare', 'FirstCompile', 'Sign', 'RemoveCertificate', 'TakeSigned', 'Compile', 'Compare')]
    [string]$Step,
    [ValidateSet('a', 'b')][string]$Role = 'a',
    [string]$Work
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$AppVersion = '1.12.2'
$ArchiveUrl = "https://github.com/qvotaxon/ai-session-stats/releases/download/v$AppVersion/SessionInsights-win-x64.zip"
$ArchiveSha256 = '22A04702733685FA7D95B66A59627BC17866298787D56E18AFCD92AFC2EACC2E'
# The committer time of 58a1d994c458f308a3dd6cf9801f68e8cd8f3797, the commit of tag v1.12.2.
$FixedUnixTime = 1798308179
# The same pin as package-release.yml on main.
$InnoUrl = 'https://github.com/jrsoftware/issrc/releases/download/is-6_6_1/innosetup-6.6.1.exe'
$InnoSha256 = 'D243CE440C02705530699554FB9612B9B2BD7A2A90629CDB7F41E66F5FAEB91F'
$CertificateSubject = 'CN=Throwaway trial 715 C1'
$BlockSize = 512

if (-not $Work) { $Work = Join-Path $env:RUNNER_TEMP 'c1' }
$Release = Join-Path $Work 'release'
$UninstallerDir = Join-Path $Work 'uninstaller'
$SetupDir = Join-Path $Work 'setup'
$Out = Join-Path $Work 'out'
$InnoDir = Join-Path $Work 'InnoSetup'
$ResultFile = Join-Path $Out 'result.json'
$SignedCopy = Join-Path $Out 'signed-uninstaller.e32'
$TheirFolder = Join-Path $Work 'a'

function Write-Result([string]$Line) {
    Write-Host $Line
    if ($env:GITHUB_STEP_SUMMARY) { Add-Content -Path $env:GITHUB_STEP_SUMMARY -Value $Line }
}

# Pure. The plan's conditional block, right after the one [Setup] line.
function Add-UninstallerSwitch([string]$Text) {
    $pattern = [regex]'(?m)^\[Setup\][ \t]*(?=\r?$)'
    $count = $pattern.Matches($Text).Count
    if ($count -ne 1) { throw "Expected one [Setup] line, found $count." }
    if ($Text -match '(?m)^\s*SignedUninstaller') { throw 'The script already sets SignedUninstaller.' }
    $block = "[Setup]`r`n#ifdef SignedUninstallerDir`r`nSignedUninstaller=yes`r`nSignedUninstallerDir={#SignedUninstallerDir}`r`n#endif"
    $pattern.Replace($Text, $block)
}

# Every file and folder gets one time; every file gets the attributes Normal.
function Set-FixedTime([string]$Root, [DateTime]$Utc) {
    $items = @(Get-ChildItem -LiteralPath $Root -Recurse -Force)
    foreach ($item in $items | Where-Object { -not $_.PSIsContainer }) {
        [IO.File]::SetAttributes($item.FullName, [IO.FileAttributes]::Normal)
        [IO.File]::SetCreationTimeUtc($item.FullName, $Utc)
        [IO.File]::SetLastAccessTimeUtc($item.FullName, $Utc)
        [IO.File]::SetLastWriteTimeUtc($item.FullName, $Utc)
    }
    # Folders last, deepest first, because a change inside a folder can move its time.
    $folders = @($items | Where-Object { $_.PSIsContainer } | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object FullName)
    foreach ($folder in $folders + @((Get-Item -LiteralPath $Root).FullName)) {
        [IO.Directory]::SetCreationTimeUtc($folder, $Utc)
        [IO.Directory]::SetLastAccessTimeUtc($folder, $Utc)
        [IO.Directory]::SetLastWriteTimeUtc($folder, $Utc)
    }
}

function Get-TextHash([string]$Text) {
    $sha = [Security.Cryptography.SHA256]::Create()
    [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Text))).Replace('-', '')
}

# One line per file and folder: what Inno reads from the tree.
function Get-TreeManifest([string]$Root) {
    $base = (Get-Item -LiteralPath $Root).FullName
    $lines = foreach ($item in Get-ChildItem -LiteralPath $base -Recurse -Force) {
        $name = $item.FullName.Substring($base.Length + 1).Replace('\', '/')
        if ($item.PSIsContainer) {
            "$name/|$($item.LastWriteTimeUtc.Ticks)"
        } else {
            "$name|$($item.Length)|$((Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash)|$($item.LastWriteTimeUtc.Ticks)|$($item.CreationTimeUtc.Ticks)|$([int]$item.Attributes)"
        }
    }
    $sorted = [string[]]@($lines)
    [Array]::Sort($sorted, [StringComparer]::Ordinal)
    $sorted
}

# Size, SHA-256 and a short SHA-256 per block, so that two files can be compared without moving them.
function Get-FileFacts([string]$Path, [int]$Size) {
    $bytes = [IO.File]::ReadAllBytes($Path)
    $sha = [Security.Cryptography.SHA256]::Create()
    $blocks = [Text.StringBuilder]::new()
    for ($at = 0; $at -lt $bytes.Length; $at += $Size) {
        $hash = $sha.ComputeHash($bytes, $at, [Math]::Min($Size, $bytes.Length - $at))
        [void]$blocks.Append([BitConverter]::ToString($hash, 0, 8).Replace('-', ''))
    }
    [pscustomobject]@{
        size      = $bytes.Length
        sha256    = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '')
        blockSize = $Size
        blocks    = $blocks.ToString()
    }
}

# Pure. Start offsets of the first differing blocks, and how many blocks differ. A block that only one file has differs.
function Compare-FileFacts($First, $Second, [int]$Most = 10) {
    $a = [string]$First.blocks
    $b = [string]$Second.blocks
    $total = [int]([Math]::Max($a.Length, $b.Length) / 16)
    $differing = 0
    $offsets = [System.Collections.Generic.List[long]]::new()
    for ($i = 0; $i -lt $total; $i++) {
        $at = $i * 16
        $same = $at + 16 -le $a.Length -and $at + 16 -le $b.Length -and
        [string]::CompareOrdinal($a, $at, $b, $at, 16) -eq 0
        if (-not $same) {
            $differing++
            if ($offsets.Count -lt $Most) { $offsets.Add([long]$i * $First.blockSize) }
        }
    }
    [pscustomobject]@{ Total = $total; Differing = $differing; Offsets = @($offsets.ToArray()) }
}

# Pure. True when the bytes are a PE file with a certificate table, which is what signing adds.
function Test-HasCertificateTable([byte[]]$Bytes) {
    if ($Bytes.Length -lt 0x40 -or $Bytes[0] -ne 0x4D -or $Bytes[1] -ne 0x5A) { return $false }
    $optional = [long][BitConverter]::ToUInt32($Bytes, 0x3C) + 24
    if ($optional + 2 -gt $Bytes.Length) { return $false }
    switch ([BitConverter]::ToUInt16($Bytes, $optional)) {
        0x10B { $directories = $optional + 96 }
        0x20B { $directories = $optional + 112 }
        default { return $false }
    }
    $entry = $directories + 32
    if ($entry + 8 -gt $Bytes.Length) { return $false }
    [BitConverter]::ToUInt32($Bytes, $entry) -ne 0 -and [BitConverter]::ToUInt32($Bytes, $entry + 4) -ne 0
}

# Pure. The one failure of the first compile that is wanted.
function Test-ExpectedStop([int]$ExitCode, [string]$Output, [int]$UninstallerCount, [bool]$SetupExists) {
    $ExitCode -ne 0 -and $Output -match 'please attach your digital signature' -and $UninstallerCount -eq 1 -and -not $SetupExists
}

# Pure. A compile that asks for a signature while a second uninstaller file appeared: the same machine made other bytes.
function Test-UninstallerVaries([int]$ExitCode, [string]$Output, [int]$UninstallerCount) {
    $ExitCode -ne 0 -and $Output -match 'please attach your digital signature' -and $UninstallerCount -gt 1
}

function Get-Field($Object, [string]$Name) {
    if ($null -eq $Object) { return $null }
    $property = $Object.PSObject.Properties[$Name]
    if ($property) { $property.Value } else { $null }
}

# Pure. 'yes', 'no' or 'inconclusive', with the reason. A machine that varies on its own is a 'no'. Between the two
# machines, 'no' only when both jobs had the same input files and compiler.
function Get-Verdict($First, $Second) {
    $verdict = { param($Answer, $Reason) [pscustomobject]@{ Answer = $Answer; Reason = $Reason } }
    if ((Get-Field $First 'uninstallerVaries') -or (Get-Field $Second 'uninstallerVaries')) {
        return & $verdict 'no' 'one machine made two different unsigned uninstaller files'
    }
    $repeatable = Get-Field $First 'repeatable'
    if ($repeatable -is [bool] -and -not $repeatable) {
        return & $verdict 'no' 'two compiles on one machine gave other bytes'
    }
    $unsignedA = Get-Field $First 'unsigned'
    $unsignedB = Get-Field $Second 'unsigned'
    if (-not $unsignedA -or -not $unsignedB) { return & $verdict 'inconclusive' 'a compile job gave no uninstaller file' }
    # Inno accepts a signed uninstaller only when it equals the machine's own unsigned one, so other uninstaller bytes
    # already mean that a second machine cannot recompile Setup.
    $uninstallerDiffers = $unsignedA.sha256 -cne $unsignedB.sha256
    if (-not $uninstallerDiffers) {
        $setupA = Get-Field $First 'setup'
        $setupB = Get-Field $Second 'setup'
        if (-not $setupA -or -not $setupB) { return & $verdict 'inconclusive' 'a compile job gave no Setup' }
        $signedA = Get-Field $First 'signed'
        $signedB = Get-Field $Second 'signed'
        if (-not $signedA -or $signedA -cne $signedB) {
            return & $verdict 'inconclusive' 'the two jobs did not compile with the same signed uninstaller file'
        }
        if ($null -eq $repeatable) { return & $verdict 'inconclusive' 'the second compile on one machine gave no result' }
        if ($setupA.sha256 -ceq $setupB.sha256 -and $setupA.size -eq $setupB.size) { return & $verdict 'yes' 'same size and SHA-256' }
    }
    foreach ($name in 'inputs', 'compiler') {
        if ((Get-Field $First $name) -cne (Get-Field $Second $name)) {
            return & $verdict 'inconclusive' "the bytes differ, but the two jobs did not have the same $name"
        }
    }
    if ($uninstallerDiffers) {
        return & $verdict 'no' 'the unsigned uninstaller files differ, so a second machine cannot recompile Setup'
    }
    & $verdict 'no' 'same input files and compiler, other bytes'
}

function Read-Result {
    if (Test-Path -LiteralPath $ResultFile) { Get-Content -LiteralPath $ResultFile -Raw | ConvertFrom-Json } else { [pscustomobject]@{} }
}

function Set-Result([string]$Name, $Value) {
    $result = Read-Result
    $result | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force
    $result | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $ResultFile -Encoding ascii
}

function Get-Download([string]$Url, [string]$File, [string]$Sha256) {
    for ($try = 1; ; $try++) {
        try { Invoke-WebRequest -Uri $Url -OutFile $File -TimeoutSec 300 -UseBasicParsing; break }
        catch {
            if ($try -ge 3) { throw 'Download failed three times.' }
            Start-Sleep -Seconds (10 * $try)
        }
    }
    if ((Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash -ne $Sha256) { throw "Checksum mismatch: $(Split-Path $File -Leaf)." }
}

function Invoke-Iscc {
    # An exit code other than 0 is read by the caller, not turned into an error by PowerShell.
    $PSNativeCommandUseErrorActionPreference = $false
    $ErrorActionPreference = 'Continue'
    $arguments = @(
        "/DAppVersion=$AppVersion"
        "/DSourceDir=$Release"
        "/DSignedUninstallerDir=$UninstallerDir"
        "/O$SetupDir"
        'scripts\installer\trial-c1.iss')
    $output = & (Join-Path $InnoDir 'ISCC.exe') @arguments 2>&1 | ForEach-Object { "$_" }
    [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = @($output) }
}

function Get-Uninstaller {
    @(Get-ChildItem -LiteralPath $UninstallerDir -Filter 'uninst-*.e32' -File -ErrorAction SilentlyContinue)
}

function Invoke-Prepare {
    New-Item -ItemType Directory -Force -Path $Work, $Out, $UninstallerDir, $SetupDir | Out-Null

    $inno = Join-Path $Work 'innosetup-6.6.1.exe'
    Get-Download $InnoUrl $inno $InnoSha256
    $process = Start-Process $inno -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /DIR=`"$InnoDir`"" -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "Inno Setup installation failed: $($process.ExitCode)." }

    $archive = Join-Path $Work 'SessionInsights-win-x64.zip'
    Get-Download $ArchiveUrl $archive $ArchiveSha256
    & 7z x $archive "-o$Release" -y | Out-Null
    if ($LASTEXITCODE -ne 0) { throw '7z failed.' }
    Set-FixedTime $Release ([DateTimeOffset]::FromUnixTimeSeconds($FixedUnixTime).UtcDateTime)

    $source = [IO.File]::ReadAllText((Resolve-Path 'scripts\installer\SessionInsights.iss').Path)
    $patched = Add-UninstallerSwitch $source
    [IO.File]::WriteAllText((Join-Path (Get-Location).Path 'scripts\installer\trial-c1.iss'), $patched)

    $manifest = @(Get-TreeManifest $Release)
    $compiler = foreach ($name in 'ISCC.exe', 'ISCmplr.dll', 'Setup.e32', 'SetupLdr.e32') {
        $file = Join-Path $InnoDir $name
        if (Test-Path -LiteralPath $file) { "$name $((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash)" }
    }
    Set-Result 'inputs' (Get-TextHash (($manifest + (Get-TextHash $patched)) -join "`n"))
    Set-Result 'compiler' (Get-TextHash (@($compiler) -join "`n"))
    $facts = "image $env:ImageOS $env:ImageVersion, processors $env:NUMBER_OF_PROCESSORS, time zone $([TimeZoneInfo]::Local.Id)"
    Set-Result 'runner' $facts
    Write-Result "runner: $facts"
    Write-Result "files and folders in the tree: $($manifest.Count)"
}

function Invoke-FirstCompile {
    $compile = Invoke-Iscc
    $files = @(Get-Uninstaller)
    $setup = Test-Path -LiteralPath (Join-Path $SetupDir 'SessionInsights-Setup.exe')
    if (-not (Test-ExpectedStop $compile.ExitCode ($compile.Output -join ' ') $files.Count $setup)) {
        $compile.Output | ForEach-Object { Write-Host $_ }
        throw "The first compile did not stop as expected (exit code $($compile.ExitCode), uninstaller files $($files.Count))."
    }
    $facts = Get-FileFacts $files[0].FullName $BlockSize
    Set-Result 'unsigned' $facts
    Write-Result "first compile stopped for the signature: yes (exit code $($compile.ExitCode))"
    Write-Result "unsigned uninstaller: $($files[0].Name), $($facts.size) bytes, SHA-256 $($facts.sha256)"
}

function Remove-Throwaway {
    $mine = @(Get-ChildItem -Path Cert:\CurrentUser\My | Where-Object { $_.Subject -ceq $CertificateSubject })
    foreach ($certificate in $mine) { Remove-Item -LiteralPath "Cert:\CurrentUser\My\$($certificate.Thumbprint)" -DeleteKey }
}

function Invoke-Sign {
    if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This step makes a certificate. It runs on a GitHub runner only.' }
    $signtool = Get-ChildItem -Path "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\signtool.exe" |
        Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
    if (-not $signtool) { throw 'signtool not found.' }
    $signature = Get-AuthenticodeSignature -LiteralPath $signtool.FullName
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation,') {
        throw 'signtool is not signed by Microsoft.'
    }
    $file = (Get-Uninstaller)[0].FullName
    try {
        $certificate = New-SelfSignedCertificate -Type CodeSigningCert -Subject $CertificateSubject `
            -CertStoreLocation Cert:\CurrentUser\My -KeyExportPolicy NonExportable -NotAfter (Get-Date).AddDays(1)
        $options = 'sign', '/s', 'My', '/sha1', $certificate.Thumbprint, '/fd', 'SHA256'
        $ErrorActionPreference = 'Continue'
        & $signtool.FullName @options $file 2>&1 | Out-Null
        $code = $LASTEXITCODE
        $ErrorActionPreference = 'Stop'
        $direct = $code -eq 0 -and (Test-HasCertificateTable ([IO.File]::ReadAllBytes($file)))
        Write-Result "signtool signs a file named .e32: $(if ($direct) { 'yes' } else { "no (exit code $code)" })"
        if (-not $direct) {
            # So that the main question is still answered.
            $copy = Join-Path $Work 'uninstaller-copy.exe'
            Copy-Item -LiteralPath $file -Destination $copy -Force
            $ErrorActionPreference = 'Continue'
            & $signtool.FullName @options $copy 2>&1 | Out-Null
            $code = $LASTEXITCODE
            $ErrorActionPreference = 'Stop'
            if ($code -ne 0) { throw "signtool failed (exit code $code)." }
            Copy-Item -LiteralPath $copy -Destination $file -Force
        }
    } finally {
        Remove-Throwaway
    }
    if (-not (Test-HasCertificateTable ([IO.File]::ReadAllBytes($file)))) { throw 'The signed file has no certificate table.' }
    Copy-Item -LiteralPath $file -Destination $SignedCopy
    Write-Result 'uninstaller signed with a throwaway certificate, certificate and key removed: yes'
}

function Invoke-TakeSigned {
    $theirs = Get-Content -LiteralPath (Join-Path $TheirFolder 'result.json') -Raw | ConvertFrom-Json
    $mine = Read-Result
    $same = $theirs.unsigned.sha256 -ceq $mine.unsigned.sha256
    Write-Result "same unsigned uninstaller file on both runners: $(if ($same) { 'yes' } else { 'no' })"
    if ($same) {
        Copy-Item -LiteralPath (Join-Path $TheirFolder 'signed-uninstaller.e32') -Destination (Get-Uninstaller)[0].FullName -Force
    }
    if ($env:GITHUB_OUTPUT) { Add-Content -Path $env:GITHUB_OUTPUT -Value "same=$($same.ToString().ToLower())" }
}

function Invoke-Compile {
    $setup = Join-Path $SetupDir 'SessionInsights-Setup.exe'
    # Job a compiles twice, to see whether one machine already gives other bytes each time.
    $times = if ($Role -eq 'a') { 2 } else { 1 }
    Set-Result 'signed' (Get-FileHash -LiteralPath (Get-Uninstaller)[0].FullName -Algorithm SHA256).Hash
    $facts = @()
    for ($i = 1; $i -le $times; $i++) {
        if (Test-Path -LiteralPath $setup) { Remove-Item -LiteralPath $setup -Force }
        $compile = Invoke-Iscc
        if ($compile.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $setup)) {
            $compile.Output | ForEach-Object { Write-Host $_ }
            if (Test-UninstallerVaries $compile.ExitCode ($compile.Output -join ' ') @(Get-Uninstaller).Count) {
                Set-Result 'uninstallerVaries' $true
            }
            throw "The compile with the signed uninstaller failed (exit code $($compile.ExitCode))."
        }
        $facts += Get-FileFacts $setup $BlockSize
        Write-Result "Setup, compile ${i}: $($facts[-1].size) bytes, SHA-256 $($facts[-1].sha256)"
    }
    Set-Result 'setup' $facts[0]
    if ($times -eq 2) {
        $repeatable = $facts[0].sha256 -ceq $facts[1].sha256
        Set-Result 'repeatable' $repeatable
        Write-Result "two compiles on one machine give the same bytes: $(if ($repeatable) { 'yes' } else { 'no' })"
    }
}

function Invoke-Compare {
    $results = foreach ($name in 'a', 'b') {
        $file = Join-Path (Join-Path $Work $name) 'result.json'
        if (Test-Path -LiteralPath $file) { Get-Content -LiteralPath $file -Raw | ConvertFrom-Json } else { $null }
    }
    $first, $second = $results
    foreach ($what in 'unsigned', 'setup') {
        $a = Get-Field $first $what
        $b = Get-Field $second $what
        if (-not $a -or -not $b) { Write-Result "${what}: not there in both jobs"; continue }
        Write-Result "${what} on runner a: $($a.size) bytes, $($a.sha256)"
        Write-Result "${what} on runner b: $($b.size) bytes, $($b.sha256)"
        if ($a.sha256 -cne $b.sha256) {
            $difference = Compare-FileFacts $a $b
            Write-Result "${what}: $($difference.Differing) of $($difference.Total) blocks of $($a.blockSize) bytes differ"
            Write-Result "${what}: first differing blocks start at offset $($difference.Offsets -join ', ')"
        }
    }
    Write-Result "runner a: $(Get-Field $first 'runner')"
    Write-Result "runner b: $(Get-Field $second 'runner')"
    $verdict = Get-Verdict $first $second
    Write-Result "equal bytes on two runners: $($verdict.Answer) ($($verdict.Reason))"
    if ($verdict.Answer -ne 'yes') { exit 1 }
}

switch ($Step) {
    'Prepare' { Invoke-Prepare }
    'FirstCompile' { Invoke-FirstCompile }
    'Sign' { Invoke-Sign }
    'RemoveCertificate' { Remove-Throwaway }
    'TakeSigned' { Invoke-TakeSigned }
    'Compile' { Invoke-Compile }
    'Compare' { Invoke-Compare }
}
exit 0
