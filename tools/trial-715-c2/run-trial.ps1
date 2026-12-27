#Requires -Version 7.2
# Runner side of the #715 trial C2: one real login and the first real signatures from a GitHub-hosted runner.
# Every signed file is a test copy and dies with the runner: nothing signed is uploaded, released or cached.
# The log of this repository is public. This script prints only fixed words, yes/no, numbers, versions and hashes of
# unsigned files: never an exception message, a program's output, a program argument, a window text, a certificate
# field, the address or the code. The one thing taken from signtool's output is an error code of the form 0x8.......
# It never types into or clicks a window.
param(
    [Parameter(Mandatory)][ValidateSet('Install', 'Rehearse', 'Draft', 'Login', 'Check', 'Cleanup')][string]$Step
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# Kept in this process only, so that no program started here inherits it.
$token = $env:GH_TOKEN
Remove-Item -Path Env:GH_TOKEN -ErrorAction SilentlyContinue

$SimplySignVersion = '9.4.3.90'
$SimplySignUrl = "https://files.certum.eu/software/SimplySignDesktop/Windows/$SimplySignVersion/SimplySignDesktop-$SimplySignVersion-64-bit-en.msi"
$SimplySignSha256 = 'CE2B38EF0124A574BC08E5558726099CAAC79A7C58B8D3D712F629371FE1BCB7'
$SimplySignPublisher = 'Asseco Data Systems S.A.'
$SimplySignFolder = Join-Path "$env:ProgramFiles" 'Certum\SimplySign Desktop'
$SimplySignExe = Join-Path $SimplySignFolder 'SimplySignDesktop.exe'

$AppVersion = '1.12.2'
$ArchiveUrl = "https://github.com/qvotaxon/ai-session-stats/releases/download/v$AppVersion/SessionInsights-win-x64.zip"
$ArchiveSha256 = '22A04702733685FA7D95B66A59627BC17866298787D56E18AFCD92AFC2EACC2E'
# The committer time of the commit of tag v1.12.2.
$FixedUnixTime = 1798308179
# The same pin as package-release.yml on main.
$InnoUrl = 'https://github.com/jrsoftware/issrc/releases/download/is-6_6_1/innosetup-6.6.1.exe'
$InnoSha256 = 'D243CE440C02705530699554FB9612B9B2BD7A2A90629CDB7F41E66F5FAEB91F'
$TimestampUrl = 'http://time.certum.pl'
$ThrowawaySubject = 'CN=Throwaway trial 715 C2'

$AppFileCount = 24
$TotalSignatures = 26
$MaximumRetries = 5
$CallSeconds = 120
$SessionSeconds = 900
$CompileSeconds = 300

$Repository = $env:GITHUB_REPOSITORY
$Id = "$env:GITHUB_RUN_ID-$env:GITHUB_RUN_ATTEMPT"
$Tag = "trial-715-c2-$Id"
$KeyName = "trial-715-c2-$Id"
$Work = Join-Path $(if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [System.IO.Path]::GetTempPath() }) 'trial-715-c2'
$PublicFile = Join-Path $Work 'public\key.txt'
$StateFile = Join-Path $Work 'state.txt'
$PairsFile = Join-Path $Work 'pairs.txt'
$PlanFile = Join-Path $Work 'plan.json'
$Release = Join-Path $Work 'release'
$Fresh = Join-Path $Work 'fresh'
$Extra = Join-Path $Work 'extra'
$Unsigned = Join-Path $Work 'unsigned'
$UninstallerDir = Join-Path $Work 'uninstaller'
$SetupPlain = Join-Path $Work 'setup-plain'
$SetupDir = Join-Path $Work 'setup'
$SetupSecond = Join-Path $Work 'setup-second'
$Rehearsal = Join-Path $Work 'rehearsal'
$InnoDir = Join-Path $Work 'InnoSetup'
$AssetName = 'message.b64'
$RepositoryRoot = Join-Path $PSScriptRoot '..\..'
$ThumbprintFile = Join-Path $PSScriptRoot '..\signing\certificate-thumbprint.txt'
$CheckScript = Join-Path $PSScriptRoot '..\signing\check-signed-file.ps1'

function Stop-Trial([string]$Reason) {
    throw "trial:$Reason"
}

function Write-Result([string]$Line) {
    Write-Host $Line
    if ($env:GITHUB_STEP_SUMMARY) { Add-Content -Path $env:GITHUB_STEP_SUMMARY -Value $Line }
}

# Pure. Our own fixed word, or the line number of an unexpected error. Never the text of another error.
function Get-Reason($ErrorRecord) {
    if ("$($ErrorRecord.Exception.Message)" -cmatch '\Atrial:([a-z-]+[0-9]*)\z') { $Matches[1] }
    else { "unexpected-error-line-$($ErrorRecord.InvocationInfo.ScriptLineNumber)" }
}

# Pure. Attempt 1, 2 or 3 of a run may go on; anything else stops.
function Assert-Attempt([string]$Attempt) {
    if ($Attempt -cnotmatch '\A[1-3]\z') { Stop-Trial 'too-many-attempts' }
}

# Pure. Decrypts with the private key and returns the text, or stops with a fixed word.
function Unprotect-Message([System.Security.Cryptography.RSA]$Key, [string]$Base64) {
    try {
        $cipher = [Convert]::FromBase64String($Base64.Trim())
        if ($cipher.Length -ne $Key.KeySize / 8) { throw 'size' }
        $plain = $Key.Decrypt($cipher, [System.Security.Cryptography.RSAEncryptionPadding]::OaepSHA256)
        return [System.Text.Encoding]::UTF8.GetString($plain)
    } catch {
        throw 'trial:message-unreadable'
    }
}

# Pure. Returns address, code and valid-until, only when the message is exactly what the helper sends for this run.
# A value with a line break, a space or a quote is refused, so masking and the command line stay whole.
function Read-Message([string]$Text, [string]$ExpectedId, [string]$ExpectedNonce) {
    $parts = $Text.Split("`n")
    if ($parts.Count -ne 6 -or $parts[0] -cne 'trial715c2' -or $parts[1] -cne $ExpectedId -or $parts[2] -cne $ExpectedNonce) {
        throw 'trial:message-wrong'
    }
    if ($parts[3].Length -gt 150 -or $parts[3] -cnotmatch '\A[A-Za-z0-9._+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\z') { throw 'trial:message-wrong' }
    if ($parts[4] -cnotmatch '\A[0-9]{6}\z') { throw 'trial:message-wrong' }
    if ($parts[5] -cnotmatch '\A[0-9]{10}\z') { throw 'trial:message-wrong' }
    [pscustomobject]@{ Address = $parts[3]; Code = $parts[4]; ValidUntil = [long]$parts[5] }
}

# Pure. True for 40 hexadecimal characters that are not all zeros.
function Test-Thumbprint([string]$Text) {
    $Text -match '\A[0-9A-Fa-f]{40}\z' -and $Text -notmatch '\A0{40}\z'
}

function Get-ExpectedThumbprint {
    $text = if (Test-Path -LiteralPath $ThumbprintFile) { "$(Get-Content -LiteralPath $ThumbprintFile -Raw)".Trim() } else { '' }
    if (-not (Test-Thumbprint $text)) { Stop-Trial 'thumbprint-missing' }
    $text
}

# Pure. 'not-pe', 'unsigned' or 'signed' (has a certificate table).
function Get-PeState([byte[]]$Bytes) {
    if ($Bytes.Length -lt 0x40 -or $Bytes[0] -ne 0x4D -or $Bytes[1] -ne 0x5A) { return 'not-pe' }
    $header = [long][BitConverter]::ToUInt32($Bytes, 0x3C)
    $optional = $header + 24
    if ($optional + 2 -gt $Bytes.Length -or [BitConverter]::ToUInt32($Bytes, $header) -ne 0x4550) { return 'not-pe' }
    switch ([BitConverter]::ToUInt16($Bytes, $optional)) {
        0x10B { $directories = $optional + 96 }
        0x20B { $directories = $optional + 112 }
        default { return 'not-pe' }
    }
    $entry = $directories + 32
    if ($entry + 8 -gt $Bytes.Length) { return 'not-pe' }
    if ([BitConverter]::ToUInt32($Bytes, $entry) -ne 0 -or [BitConverter]::ToUInt32($Bytes, $entry + 4) -ne 0) { return 'signed' }
    'unsigned'
}

# Pure. The installer script has its conditional uninstaller block once, and no switch outside it.
function Assert-UninstallerSwitch([string]$Text) {
    $block = [regex]'(?m)^#ifdef SignedUninstallerDir\r?\nSignedUninstaller=yes\r?\nSignedUninstallerDir=\{#SignedUninstallerDir\}\r?\n#endif\r?$'
    if ($block.Matches($Text).Count -ne 1 -or [regex]::Matches($Text, '(?m)^\s*SignedUninstaller').Count -ne 2) { Stop-Trial 'compile-failed' }
}

# Every file and folder gets one time; every file gets the attributes Normal. From trial C1.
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

# ---- Windows and guarded programs ----

function Initialize-Windows {
    if ('Trial715c2.Windows' -as [type]) { return }
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
namespace Trial715c2 {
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

function Get-VisibleWindow {
    Initialize-Windows
    [Trial715c2.Windows]::Visible()
}

# Whose new window it is: 'simplysign', 'signtool' (the program that was started), 'other', or $null without one.
function Get-NewWindowOwner([System.Collections.Generic.HashSet[long]]$Before, [int]$StartedId) {
    $owner = $null
    try {
        foreach ($window in @(Get-VisibleWindow)) {
            if ($Before.Contains([long]$window.Handle)) { continue }
            # A window can belong to a program that has just ended.
            $process = Get-Process -Id $window.ProcessId -ErrorAction SilentlyContinue
            $name = if ($process) { $process.ProcessName } else { '' }
            if ($name -eq 'SimplySignDesktop') { return 'simplysign' }
            if ($window.ProcessId -eq $StartedId) { $owner = 'signtool' }
            elseif (-not $owner) { $owner = 'other' }
        }
    } catch {
        # A failed window check never decides anything: the clock does.
    }
    $owner
}

# Pure. The owner to keep: 'simplysign' wins, and 'other' never replaces 'signtool' or 'simplysign'.
function Join-WindowOwner($Kept, $Seen) {
    if ($Seen -and ($Seen -eq 'simplysign' -or -not $Kept -or $Kept -eq 'other')) { return $Seen }
    $Kept
}

# Starts a program, catches its output without printing it, and stops it with its child programs after the limit.
# Returns TimedOut, ExitCode, Seconds, Window (owner of a new window, or $null) and Output (only after a normal end).
function Invoke-Guarded([string]$File, [string[]]$Arguments, [double]$LimitSeconds, [string]$Folder) {
    $start = [System.Diagnostics.ProcessStartInfo]::new($File)
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    if ($Folder) { $start.WorkingDirectory = $Folder }

    $before = [System.Collections.Generic.HashSet[long]]::new()
    try { foreach ($window in @(Get-VisibleWindow)) { [void]$before.Add([long]$window.Handle) } } catch { }

    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $process = [System.Diagnostics.Process]::Start($start)
    $process.StandardInput.Close()
    $output = $process.StandardOutput.ReadToEndAsync()
    $errors = $process.StandardError.ReadToEndAsync()
    $window = $null
    $timedOut = $false
    while (-not $process.WaitForExit(500)) {
        $window = Join-WindowOwner $window (Get-NewWindowOwner $before $process.Id)
        if ($clock.Elapsed.TotalSeconds -ge $LimitSeconds) {
            $timedOut = $true
            $process.Kill($true)
            [void]$process.WaitForExit(10000)
            break
        }
    }
    $seconds = $clock.Elapsed.TotalSeconds
    # Once more: a program that fails within half a second is never looked at in the loop.
    $window = Join-WindowOwner $window (Get-NewWindowOwner $before $process.Id)
    $text = ''
    # Both streams: Inno Setup writes its errors to the error stream.
    if (-not $timedOut -and $output.Wait(5000) -and $errors.Wait(5000)) { $text = $output.Result + $errors.Result }
    [pscustomobject]@{
        TimedOut = $timedOut
        ExitCode = if ($timedOut -or -not $process.HasExited) { $null } else { $process.ExitCode }
        Seconds  = $seconds
        Window   = $window
        Output   = $text
    }
}

# Runs a fixed command in Windows PowerShell 5.1, which answers through a file.
function Invoke-WindowsPowerShell([string]$Command, [double]$LimitSeconds) {
    $answer = Join-Path $Work "answer-$([Guid]::NewGuid().ToString('N')).txt"
    $wrapper = @"
`$ErrorActionPreference = 'Stop'
`$ProgressPreference = 'SilentlyContinue'
`$env:PSModulePath = Join-Path `$PSHOME 'Modules'
`$answer = '$($answer.Replace("'", "''"))'
try {
$Command
} catch {
    [IO.File]::WriteAllText(`$answer, "error`n`$(`$_.InvocationInfo.ScriptLineNumber)`n`$(`$_.Exception.Message)")
}
"@
    $encoded = [Convert]::ToBase64String([System.Text.Encoding]::Unicode.GetBytes($wrapper))
    $exe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    try {
        $null = Invoke-Guarded $exe @('-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', $encoded) $LimitSeconds
        if (Test-Path -LiteralPath $answer) { return [IO.File]::ReadAllText($answer) }
        return ''
    } finally {
        Remove-Item -LiteralPath $answer -Force -ErrorAction SilentlyContinue
    }
}

# Pure. A fixed word for each refusal of check-signed-file.ps1.
function Get-CheckWord([string]$Message, [string]$Line) {
    if ($Message -cmatch '\AWindows does not accept the signature: (NotSigned|HashMismatch|NotTrusted|UnknownError|NotSupportedFileFormat|Incompatible)\.\z') {
        return "windows-$($Matches[1])"
    }
    $words = [ordered]@{
        'expected thumbprint is not'                  = 'thumbprint'
        'file is not a PE file'                       = 'not-pe'
        'built file already has a certificate table'  = 'built-signed'
        'signed file is shorter'                      = 'bytes-differ'
        'is not the built file with a signature'      = 'bytes-differ'
        'signed file has no certificate table'        = 'no-table'
        'does not start right after the built file'   = 'table-position'
        'does not end at the end of the file'         = 'table-position'
        'padding before the certificate table'        = 'table-padding'
        'certificate table is larger than'            = 'table-size'
        'does not hold a DER-encoded'                 = 'table-format'
        'does not hold exactly one entry'             = 'table-format'
        'is not a revision 2.0'                       = 'table-format'
        'Data follows the PKCS #7 signature'          = 'table-format'
        'does not have exactly one signer'            = 'signer-count'
        'does not use SHA-256'                        = 'digest'
        'does not hold the certificate of its signer' = 'signer-chain'
        'is not in the chain of the signer'           = 'signer-chain'
        'has no RFC 3161 timestamp'                   = 'timestamp-missing'
        'unsigned attributes other than'              = 'attributes'
        'but one of type'                             = 'windows-type'
        'Windows finds no timestamp'                  = 'windows-no-timestamp'
        'was not made with the expected certificate'  = 'certificate'
    }
    foreach ($part in $words.Keys) {
        if ($Message.Contains($part)) { return $words[$part] }
    }
    "unexpected-line-$([int]($Line -as [int]))"
}

# 'yes', or the fixed word of the refusal. The check's own output never reaches the log.
function Invoke-Check([string]$Built, [string]$Signed, [string]$Thumbprint) {
    $quote = { param($Value) "'$($Value.Replace("'", "''"))'" }
    $command = "    `$null = & $(& $quote $CheckScript) -BuiltPath $(& $quote $Built) -SignedPath $(& $quote $Signed) -ExpectedThumbprint $(& $quote $Thumbprint)`n" +
    "    [IO.File]::WriteAllText(`$answer, 'ok')"
    $answer = Invoke-WindowsPowerShell $command 120
    if ($answer -ceq 'ok') { return 'yes' }
    $parts = $answer.Split("`n", 3)
    if ($parts.Count -eq 3 -and $parts[0] -ceq 'error') { return Get-CheckWord $parts[2].Trim() $parts[1] }
    'no-answer'
}

# Thumbprints of code signing certificates from Certum with a private key. Never printed. The store is opened on each
# call, because the Cert: drive can show a cached view.
function Get-CertumThumbprint {
    $store = [System.Security.Cryptography.X509Certificates.X509Store]::new('My', 'CurrentUser')
    try {
        $store.Open('ReadOnly')
        foreach ($certificate in $store.Certificates) {
            $usages = @($certificate.Extensions |
                    Where-Object { $_ -is [System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension] } |
                    ForEach-Object { $_.EnhancedKeyUsages } | ForEach-Object { $_.Value })
            if ($usages -contains '1.3.6.1.5.5.7.3.3' -and $certificate.Issuer -match 'Certum' -and $certificate.HasPrivateKey) {
                $certificate.Thumbprint
            }
        }
    } finally {
        $store.Close()
    }
}

function Test-CertificatePresent([string]$Thumbprint) {
    $store = [System.Security.Cryptography.X509Certificates.X509Store]::new('My', 'CurrentUser')
    try {
        $store.Open('ReadOnly')
        @($store.Certificates | Where-Object { $_.Thumbprint -eq $Thumbprint }).Count -gt 0
    } finally {
        $store.Close()
    }
}

# ---- Signing ----

function New-SignContext([string]$ToolFile, [string[]]$ToolPrefix, [string]$Thumbprint, [int]$Total) {
    [pscustomobject]@{
        ToolFile       = $ToolFile
        ToolPrefix     = $ToolPrefix
        Thumbprint     = $Thumbprint
        Total          = $Total
        Signatures     = 0
        Attempts       = 0
        Retries        = 0
        CallSeconds    = $CallSeconds
        SessionSeconds = $SessionSeconds
        Clock          = [System.Diagnostics.Stopwatch]::StartNew()
        SinceLogin     = [System.Diagnostics.Stopwatch]::StartNew()
        LastSignature  = $null
        Slowest        = 0.0
        CompileTook    = $null
        Window         = $null
        ExitCode       = $null
        ErrorCodes     = $null
    }
}

function Get-SecondsOfSession($Context) {
    $Context.SessionSeconds - $Context.Clock.Elapsed.TotalSeconds
}

# One signature. Every try starts from a fresh unsigned copy: three tries a file, five retries in total.
function Invoke-SignFile($Context, [string]$Target, [string]$FreshCopy) {
    for ($try = 1; ; $try++) {
        $left = Get-SecondsOfSession $Context
        if ($left -le 0) { Stop-Trial 'session-deadline' }
        if ($Context.Attempts -ge $Context.Total + $MaximumRetries) { Stop-Trial 'sign-failed' }
        Copy-Item -LiteralPath $FreshCopy -Destination $Target -Force
        $Context.Attempts++
        $limit = [Math]::Min([double]$Context.CallSeconds, $left)
        $arguments = @($Context.ToolPrefix) + @('sign', '/sha1', $Context.Thumbprint, '/fd', 'sha256', '/tr', $TimestampUrl, '/td', 'sha256', $Target)
        $call = Invoke-Guarded $Context.ToolFile $arguments $limit
        $Context.Window = Join-WindowOwner $Context.Window $call.Window
        if ($call.TimedOut) {
            if ($limit -lt $Context.CallSeconds) { Stop-Trial 'session-deadline' }
            if ($call.Window) { Stop-Trial 'sign-window' }
            Stop-Trial 'sign-hang'
        }
        if ($call.ExitCode -eq 0) {
            $Context.Signatures++
            $Context.LastSignature = [int]$Context.SinceLogin.Elapsed.TotalSeconds
            $Context.Slowest = [Math]::Max($Context.Slowest, $call.Seconds)
            Write-Result "signature $($Context.Signatures) of $($Context.Total): $([int]$call.Seconds) seconds"
            return
        }
        $Context.ExitCode = $call.ExitCode
        # Only the codes: no other part of the output may reach the log.
        $codes = @([regex]::Matches("$($call.Output)", '0x8[0-9A-Fa-f]{7}(?![0-9A-Fa-f])') | ForEach-Object Value | Select-Object -Unique)
        $Context.ErrorCodes = if ($codes.Count -gt 0) { $codes -join ', ' } else { $null }
        # A failure with such a window can be an answered or closed PIN question: another call could count as a try.
        if ($call.Window -in 'signtool', 'simplysign') { Stop-Trial 'sign-window' }
        if (-not (Test-CertificatePresent $Context.Thumbprint)) { Stop-Trial 'session-ended' }
        if ($try -ge 3 -or $Context.Retries -ge $MaximumRetries) { Stop-Trial 'sign-failed' }
        $Context.Retries++
    }
}

function Add-Pair([string]$Kind, [string]$Built, [string]$Signed) {
    Add-Content -LiteralPath $PairsFile -Value "$Kind|$Built|$Signed"
}

# The compile from trial C1. Returns ExitCode, TimedOut and Output.
function Invoke-Iscc([string]$OutputDir, [bool]$WithUninstaller, [double]$LimitSeconds) {
    $arguments = @("/DAppVersion=$AppVersion", "/DSourceDir=$Release")
    if ($WithUninstaller) { $arguments += "/DSignedUninstallerDir=$UninstallerDir" }
    $arguments += "/O$OutputDir", 'scripts\installer\SessionInsights.iss'
    Invoke-Guarded (Join-Path $InnoDir 'ISCC.exe') $arguments $LimitSeconds $RepositoryRoot
}

# Fixed times, then Setup from the signed files. Stops unless Setup was made.
function Invoke-SetupCompile([string]$OutputDir, [double]$LimitSeconds) {
    Set-FixedTime $Release ([DateTimeOffset]::FromUnixTimeSeconds($FixedUnixTime).UtcDateTime)
    $compile = Invoke-Iscc $OutputDir $true $LimitSeconds
    if ($compile.TimedOut) { Stop-Trial 'compile-timeout' }
    $setup = Join-Path $OutputDir 'SessionInsights-Setup.exe'
    if ($compile.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $setup)) { Stop-Trial 'compile-failed' }
    $setup
}

# The order of the plan: one app file and its check, the uninstaller, the other app files, Setup.
# $Plan has Apps (Target, Fresh) and Uninstaller (Target, Fresh).
function Invoke-SessionWork($Context, $Plan) {
    $apps = @($Plan.Apps)
    $first = $apps[0]
    # Only reported: it helps to read a hang on the first signature.
    Write-Result "simplysign window open before signing: $(Get-SimplySignWindowWord)"
    Invoke-SignFile $Context $first.Target $first.Fresh
    Add-Pair 'app' $first.Fresh $first.Target
    $word = Invoke-Check $first.Fresh $first.Target $Context.Thumbprint
    Write-Result "check of signature 1: $word"
    if ($word -cne 'yes') { Stop-Trial 'first-check-failed' }

    Invoke-SignFile $Context $Plan.Uninstaller.Target $Plan.Uninstaller.Fresh
    Add-Pair 'uninstaller' $Plan.Uninstaller.Fresh $Plan.Uninstaller.Target
    foreach ($app in $apps | Select-Object -Skip 1) {
        Invoke-SignFile $Context $app.Target $app.Fresh
        Add-Pair 'app' $app.Fresh $app.Target
    }

    $left = Get-SecondsOfSession $Context
    if ($left -le 0) { Stop-Trial 'session-deadline' }
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        $setup = Invoke-SetupCompile $SetupDir ([Math]::Min([double]$CompileSeconds, $left))
    } catch {
        if ((Get-Reason $_) -ceq 'compile-timeout' -and (Get-SecondsOfSession $Context) -le 0) { Stop-Trial 'session-deadline' }
        throw
    }
    $Context.CompileTook = [int]$clock.Elapsed.TotalSeconds

    New-Item -ItemType Directory -Force -Path $Unsigned | Out-Null
    $kept = Join-Path $Unsigned 'setup.exe'
    Copy-Item -LiteralPath $setup -Destination $kept -Force
    Invoke-SignFile $Context $setup $kept
    Add-Pair 'setup' $kept $setup
}

# Numbers only. Printed after every session, also a failed one, before the logout.
function Write-SessionReport($Context) {
    Write-Result "signatures made: $($Context.Signatures) of $($Context.Total) (attempts: $($Context.Attempts))"
    Write-Result "seconds from login to last signature: $(if ($null -ne $Context.LastSignature) { $Context.LastSignature } else { 'no signature' })"
    Write-Result "slowest signature: $([int]$Context.Slowest) seconds"
    Write-Result "seconds for the compile during the login: $(if ($null -ne $Context.CompileTook) { $Context.CompileTook } else { 'not reached' })"
    Write-Result "seconds since login: $([int]$Context.SinceLogin.Elapsed.TotalSeconds)"
    Write-Result "window during signing: $(if ($Context.Window) { 'yes' } else { 'no' })"
    if ($Context.Window) { Write-Result "window owner: $($Context.Window)" }
    if ($null -ne $Context.ExitCode) { Write-Result "last failed signtool exit code: $($Context.ExitCode)" }
    if ($Context.ErrorCodes) { Write-Result "last failed signtool error: $($Context.ErrorCodes)" }
}

# Logs out and says whether the certificate has left the store. A failing logout never skips the look at the store.
function Test-GoneAfterLogout([string]$Expected) {
    try { Stop-SimplySign | Out-Null } catch { }
    try {
        @(Get-CertumThumbprint).Count -eq 0 -and -not (Test-CertificatePresent $Expected)
    } catch {
        $false
    }
}

# Runs the session, then always reports and logs out. The reason of the session wins over a failing logout.
function Invoke-Session($Context, $Plan) {
    $reason = $null
    $gone = $false
    try {
        Invoke-SessionWork $Context $Plan
    } catch {
        $reason = Get-Reason $_
    } finally {
        try { Write-SessionReport $Context } catch { }
        $gone = Test-GoneAfterLogout $Context.Thumbprint
        Write-Result "certificate gone after logout: $(if ($gone) { 'yes' } else { 'no' })"
    }
    if ($reason) { Stop-Trial $reason }
    if (-not $gone) { Stop-Trial 'certificate-still-present' }
}

# ---- SimplySign ----

# True when SimplySign's program files hold the text "/autologin", as UTF-16 or as single bytes. Finding the text does
# not prove that the login works.
function Test-AutologinText {
    $latin1 = [System.Text.Encoding]::GetEncoding(28591)
    $needles = @($latin1.GetString([System.Text.Encoding]::Unicode.GetBytes('/autologin')), '/autologin')
    $programFiles = @(Get-ChildItem -LiteralPath $SimplySignFolder -Recurse -File | Where-Object { $_.Extension -in '.exe', '.dll' })
    foreach ($file in $programFiles) {
        $text = $latin1.GetString([System.IO.File]::ReadAllBytes($file.FullName))
        foreach ($needle in $needles) {
            if ($text.IndexOf($needle, [System.StringComparison]::Ordinal) -ge 0) { return $true }
        }
    }
    return $false
}

function Get-Download([string]$Url, [string]$File, [string]$Sha256) {
    for ($try = 1; ; $try++) {
        try {
            Invoke-WebRequest -Uri $Url -OutFile $File -TimeoutSec 240
            break
        } catch {
            if ($try -ge 3) { Stop-Trial 'download-failed' }
            Start-Sleep -Seconds (10 * $try)
        }
    }
    if ((Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash -ne $Sha256) { Stop-Trial 'wrong-hash' }
}

function Install-SimplySign {
    if (Test-Path -LiteralPath $SimplySignExe) { Stop-Trial 'already-installed' }
    $msi = Join-Path $Work 'simplysign.msi'
    Get-Download $SimplySignUrl $msi $SimplySignSha256
    # NotAfter is deliberately not checked: the signature is timestamped and stays valid after the signer expires.
    $signature = Get-AuthenticodeSignature -LiteralPath $msi
    if ($signature.Status -ne 'Valid' -or
        $signature.SignerCertificate.GetNameInfo([System.Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false) -cne $SimplySignPublisher) {
        Stop-Trial 'wrong-publisher'
    }
    $process = Start-Process -FilePath 'msiexec.exe' -ArgumentList '/i', "`"$msi`"", '/quiet', '/norestart', 'ALLUSERS=1', 'REBOOT=ReallySuppress' -PassThru
    # Reading Handle keeps the exit code available after the process has ended.
    $null = $process.Handle
    if (-not $process.WaitForExit(600000)) {
        $process.Kill()
        Stop-Trial 'install-failed'
    }
    if ($process.ExitCode -notin 0, 3010) { Stop-Trial 'install-failed' }
    if (-not (Test-Path -LiteralPath $SimplySignExe)) { Stop-Trial 'install-failed' }

    # No login window on its own, nothing remembered, and the certificate leaves the store on disconnect.
    $settings = @{
        ShowLoginDialogOnStart             = 0
        ShowLoginDialogOnAppRequest        = 0
        RememberLastUserName               = 0
        Autostart                          = 0
        UnregisterCertificatesOnDisconnect = 1
        ForgetPINinCSPonDisconnect         = 1
        LangID                             = 9
    }
    $registry = 'HKCU:\Software\Certum\SimplySign'
    if (-not (Test-Path -Path $registry)) { New-Item -Path $registry -Force | Out-Null }
    foreach ($name in $settings.Keys) { Set-ItemProperty -Path $registry -Name $name -Value $settings[$name] -Type DWord }
}

# Closes a question about an update (WM_CLOSE only: no key or click is ever sent, so nothing can be accepted).
# Used while waiting for the login only, never during signing. Window texts are read and never printed.
function Close-UpdateQuestion {
    $ids = @(Get-Process -Name 'SimplySignDesktop' -ErrorAction SilentlyContinue | ForEach-Object Id)
    if ($ids.Count -eq 0) { return $false }
    $seen = $false
    foreach ($window in @(Get-VisibleWindow | Where-Object { $ids -contains $_.ProcessId })) {
        if ($window.Text -match 'new version|update is available|do you want to update|aktualiz|nowa wersja') {
            [void][Trial715c2.Windows]::PostMessage($window.Handle, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
            $seen = $true
        }
    }
    return $seen
}

# 'yes' or 'no' for a visible window of SimplySign, 'unknown' when the windows cannot be read.
function Get-SimplySignWindowWord {
    try {
        $ids = @(Get-Process -Name 'SimplySignDesktop' -ErrorAction SilentlyContinue | ForEach-Object Id)
        if (@(Get-VisibleWindow | Where-Object { $ids -contains $_.ProcessId }).Count -gt 0) { 'yes' } else { 'no' }
    } catch {
        'unknown'
    }
}

function Stop-SimplySign {
    if (-not (Test-Path -LiteralPath $SimplySignExe)) { return }
    if (Get-Process -Name 'SimplySignDesktop' -ErrorAction SilentlyContinue) {
        # The forced stop follows, also when /close fails.
        try {
            $close = Start-Process -FilePath $SimplySignExe -ArgumentList '/close' -PassThru
            [void]$close.WaitForExit(15000)
            Start-Sleep -Seconds 3
        } catch { }
        Get-Process -Name 'SimplySignDesktop' -ErrorAction SilentlyContinue | Stop-Process -Force
        Start-Sleep -Seconds 2
    }
}

# ---- Everything without a login ----

function Find-SignTool {
    $signtool = Get-ChildItem -Path "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\signtool.exe" |
        Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -Last 1
    if (-not $signtool) { Stop-Trial 'signtool-not-found' }
    $signature = Get-AuthenticodeSignature -LiteralPath $signtool.FullName
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation,') {
        Stop-Trial 'signtool-wrong-publisher'
    }
    $signtool.FullName
}

# Keeps a fresh copy of exactly 24 programs without a signature; fills up with more copies when there are fewer.
function Select-AppFile {
    New-Item -ItemType Directory -Force -Path $Fresh, $Extra | Out-Null
    $names = @(Get-ChildItem -LiteralPath $Release -Recurse -File -Force |
            Where-Object { (Get-PeState ([IO.File]::ReadAllBytes($_.FullName))) -eq 'unsigned' } | ForEach-Object FullName)
    Write-Result "programs without a signature in the archive: $($names.Count)"
    if ($names.Count -eq 0) { Stop-Trial 'no-unsigned-files' }
    $sorted = [string[]]$names
    [Array]::Sort($sorted, [StringComparer]::Ordinal)
    for ($i = 0; $i -lt $AppFileCount; $i++) {
        $source = $sorted[$i % $sorted.Count]
        $extension = [IO.Path]::GetExtension($source)
        $copy = Join-Path $Fresh ('app-{0:d2}{1}' -f ($i + 1), $extension)
        Copy-Item -LiteralPath $source -Destination $copy
        # Past the real files, the copy to sign is outside the folder that goes into Setup.
        $target = if ($i -lt $sorted.Count) { $source } else { Join-Path $Extra ('app-{0:d2}{1}' -f ($i + 1), $extension) }
        [pscustomobject]@{ Target = $target; Fresh = $copy }
    }
}

# A harmless program that never ends. With a window or without one.
function Invoke-StopRehearsal([bool]$WithWindow) {
    if ($WithWindow) {
        $exe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
        # Application.Run, because ShowDialog refuses to start outside an interactive session. The sleep keeps the program
        # running when no window can be made, so that only "test window seen" tells the difference.
        $command = "`$env:PSModulePath = Join-Path `$PSHOME 'Modules'; try { Add-Type -AssemblyName System.Windows.Forms; " +
        "`$form = New-Object System.Windows.Forms.Form; `$form.Text = 'trial 715 test window'; " +
        "[System.Windows.Forms.Application]::Run(`$form) } catch { }; Start-Sleep -Seconds 600"
        return Invoke-Guarded $exe @('-NoProfile', '-NonInteractive', '-STA', '-Command', $command) 45
    }
    Invoke-Guarded (Join-Path $PSHOME 'pwsh.exe') @('-NoProfile', '-NonInteractive', '-Command', 'Start-Sleep -Seconds 600') 15
}

function Remove-Throwaway {
    $subject = $ThrowawaySubject
    $command = "    foreach (`$c in @(Get-ChildItem Cert:\CurrentUser\My | Where-Object { `$_.Subject -ceq '$subject' })) { " +
    "Remove-Item -LiteralPath (`"Cert:\CurrentUser\My\`" + `$c.Thumbprint) -DeleteKey }`n" +
    "    `$left = @(Get-ChildItem Cert:\CurrentUser\My | Where-Object { `$_.Subject -ceq '$subject' }).Count`n" +
    "    [IO.File]::WriteAllText(`$answer, `"left `$left`")"
    if ((Invoke-WindowsPowerShell $command 120) -cne 'left 0') { Stop-Trial 'rehearsal-certificate-not-removed' }
}

function Invoke-Rehearse {
    if ($env:RUNNER_DEBUG -eq '1') { Stop-Trial 'debug-logging-on' }
    $thumbprint = Get-ExpectedThumbprint
    $signtool = Find-SignTool
    Write-Result 'signtool found, signed by Microsoft: yes'
    Write-Result 'thumbprint file holds a thumbprint: yes'
    New-Item -ItemType Directory -Force -Path $Work, $UninstallerDir, $SetupPlain, $SetupDir, $SetupSecond, $Rehearsal, $Unsigned | Out-Null

    $inno = Join-Path $Work 'innosetup-6.6.1.exe'
    Get-Download $InnoUrl $inno $InnoSha256
    $process = Start-Process $inno -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /DIR=`"$InnoDir`"" -PassThru
    $null = $process.Handle
    if (-not $process.WaitForExit(300000)) { $process.Kill(); Stop-Trial 'install-failed' }
    if ($process.ExitCode -ne 0) { Stop-Trial 'install-failed' }
    $archive = Join-Path $Work 'SessionInsights-win-x64.zip'
    Get-Download $ArchiveUrl $archive $ArchiveSha256
    & 7z x $archive "-o$Release" -y | Out-Null
    if ($LASTEXITCODE -ne 0) { Stop-Trial 'download-failed' }
    Write-Result 'Inno Setup 6.6.1 and the 1.12.2 archive, hashes checked: yes'

    $apps = @(Select-AppFile)
    Set-FixedTime $Release ([DateTimeOffset]::FromUnixTimeSeconds($FixedUnixTime).UtcDateTime)
    Assert-UninstallerSwitch ([IO.File]::ReadAllText((Join-Path $RepositoryRoot 'scripts\installer\SessionInsights.iss')))

    $plain = Invoke-Iscc $SetupPlain $false $CompileSeconds
    if ($plain.TimedOut) { Stop-Trial 'compile-timeout' }
    if ($plain.ExitCode -ne 0 -or -not (Test-Path -LiteralPath (Join-Path $SetupPlain 'SessionInsights-Setup.exe'))) { Stop-Trial 'compile-failed' }
    Write-Result "full compile without a login: yes ($([int]$plain.Seconds) seconds)"

    $first = Invoke-Iscc $SetupDir $true $CompileSeconds
    $uninstallers = @(Get-ChildItem -LiteralPath $UninstallerDir -Filter 'uninst-*.e32' -File)
    if ($first.TimedOut -or $first.ExitCode -eq 0 -or $first.Output -notmatch 'please attach your digital signature' -or
        $uninstallers.Count -ne 1 -or (Test-Path -LiteralPath (Join-Path $SetupDir 'SessionInsights-Setup.exe'))) {
        Stop-Trial 'first-compile-wrong'
    }
    $uninstaller = [pscustomobject]@{ Target = $uninstallers[0].FullName; Fresh = (Join-Path $Fresh 'uninstaller.e32') }
    Copy-Item -LiteralPath $uninstaller.Target -Destination $uninstaller.Fresh
    Write-Result "first compile stopped for the signature: yes"
    Write-Result "unsigned uninstaller SHA-256: $((Get-FileHash -LiteralPath $uninstaller.Fresh -Algorithm SHA256).Hash)"
    [pscustomobject]@{ SignTool = $signtool; Apps = $apps; Uninstaller = $uninstaller } |
        ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $PlanFile

    # Rehearsal of the signing with a throwaway certificate, on copies, with the real function and timestamp server.
    $library = @($apps | Where-Object { $_.Fresh -like '*.dll' })
    $sample = if ($library.Count -gt 0) { $library[0].Fresh } else { $apps[0].Fresh }
    try {
        $command = "    `$c = New-SelfSignedCertificate -Type CodeSigningCert -Subject '$ThrowawaySubject' -CertStoreLocation Cert:\CurrentUser\My " +
        "-KeyExportPolicy NonExportable -NotAfter (Get-Date).AddDays(1)`n    [IO.File]::WriteAllText(`$answer, `$c.Thumbprint)"
        $throwaway = Invoke-WindowsPowerShell $command 120
        if (-not (Test-Thumbprint $throwaway)) { Stop-Trial 'rehearsal-failed' }
        $context = New-SignContext $signtool @() $throwaway 2
        $copies = @(
            @{ Target = (Join-Path $Rehearsal ('library' + [IO.Path]::GetExtension($sample))); Fresh = $sample }
            @{ Target = (Join-Path $Rehearsal 'uninstaller.e32'); Fresh = $uninstaller.Fresh })
        # A failure here has its own lines: the words of the real signing speak of a PIN and of Certum.
        try {
            foreach ($copy in $copies) {
                Invoke-SignFile $context $copy.Target $copy.Fresh
                if ((Get-PeState ([IO.File]::ReadAllBytes($copy.Target))) -ne 'signed') { Stop-Trial 'rehearsal-failed' }
            }
        } catch {
            Write-Result "rehearsal signing stopped: $(Get-Reason $_)"
            if ($null -ne $context.ExitCode) { Write-Result "rehearsal signtool exit code: $($context.ExitCode)" }
            Stop-Trial 'rehearsal-failed'
        }
        # The real check must run here and refuse this untrusted certificate, so a broken check costs no code.
        $word = Invoke-Check $copies[0].Fresh $copies[0].Target $throwaway
        Write-Result "rehearsal, answer of the check: $word"
        if ($word -notlike 'windows-*') { Stop-Trial 'rehearsal-failed' }
    } finally {
        Remove-Throwaway
    }
    Write-Result 'rehearsal signatures with a throwaway certificate and a timestamp: yes'
    Write-Result 'throwaway certificate and key removed: yes'

    foreach ($withWindow in $true, $false) {
        $call = Invoke-StopRehearsal $withWindow
        if (-not $call.TimedOut) { Stop-Trial 'rehearsal-failed' }
        if ($withWindow) { Write-Result "test window seen: $(if ($call.Window -eq 'signtool') { 'yes' } else { 'no' })" }
    }
    Write-Result 'a program that never ends was stopped, with and without a window: yes'
}

# ---- Key, draft, login ----

function Invoke-Api([string]$Method, [string]$Path, $Body) {
    $call = @{
        Method     = $Method
        Uri        = "https://api.github.com/repos/$Repository/$Path"
        Headers    = @{ Authorization = "Bearer $token"; Accept = 'application/vnd.github+json' }
        TimeoutSec = 30
    }
    if ($null -ne $Body) { $call.Body = ($Body | ConvertTo-Json); $call.ContentType = 'application/json' }
    Invoke-RestMethod @call
}

function Invoke-Draft {
    if ($env:RUNNER_DEBUG -eq '1') { Stop-Trial 'debug-logging-on' }
    if (-not (Test-Path -LiteralPath $PlanFile)) { Stop-Trial 'rehearsal-failed' }
    New-Item -ItemType Directory -Force -Path (Split-Path $PublicFile) | Out-Null

    # A named key, because the login is a later step. It cannot be exported and is deleted after one use.
    $options = [System.Security.Cryptography.CngKeyCreationParameters]::new()
    $options.ExportPolicy = [System.Security.Cryptography.CngExportPolicies]::None
    $options.Parameters.Add([System.Security.Cryptography.CngProperty]::new(
            'Length', [BitConverter]::GetBytes(3072), [System.Security.Cryptography.CngPropertyOptions]::None))
    $key = [System.Security.Cryptography.CngKey]::Create([System.Security.Cryptography.CngAlgorithm]::Rsa, $KeyName, $options)
    $public = [System.Security.Cryptography.RSACng]::new($key).ExportParameters($false)
    $nonce = [Convert]::ToHexString([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(16))

    # No target_commitish: the trial commit adds a workflow file, and a draft is never published.
    $draft = Invoke-Api 'Post' 'releases' @{
        tag_name    = $Tag
        name        = "$Tag (throwaway trial)"
        body        = 'Throwaway trial for #715. Never published. Delete it if it is still here after the run.'
        draft       = $true
        prerelease  = $true
        make_latest = 'false'
    }
    Set-Content -Path $StateFile -Value @("$($draft.id)", $nonce)
    Set-Content -Path $PublicFile -Value @(
        "release=$($draft.id)"
        "id=$Id"
        "nonce=$nonce"
        "modulus=$([Convert]::ToBase64String($public.Modulus))"
        "exponent=$([Convert]::ToBase64String($public.Exponent))")
    Write-Result 'ready: yes'
}

function Invoke-Login {
    if ($env:RUNNER_DEBUG -eq '1') { Stop-Trial 'debug-logging-on' }
    $releaseId, $nonce = Get-Content -Path $StateFile
    $plan = Get-Content -LiteralPath $PlanFile -Raw | ConvertFrom-Json
    $expected = Get-ExpectedThumbprint
    # The installer may have started the program.
    Stop-SimplySign
    if (@(Get-CertumThumbprint).Count -ne 0 -or (Test-CertificatePresent $expected)) { Stop-Trial 'certificate-already-present' }

    $deadline = [DateTime]::UtcNow.AddMinutes(10)
    $asset = $null
    $serverTime = $null
    # Restarted at each answer from GitHub: GitHub's time of that answer plus this gives the time now.
    $sinceAnswer = [System.Diagnostics.Stopwatch]::new()
    while (-not $asset) {
        if ([DateTime]::UtcNow -ge $deadline) { Stop-Trial 'no-message-received' }
        try {
            $response = Invoke-WebRequest -Uri "https://api.github.com/repos/$Repository/releases/$releaseId/assets" -TimeoutSec 30 `
                -Headers @{ Authorization = "Bearer $token"; Accept = 'application/vnd.github+json' }
        } catch {
            # One failed request must not end a run while the maintainer is typing. Nothing from it is printed.
            Start-Sleep -Seconds 2
            continue
        }
        $sinceAnswer.Restart()
        $serverTime = [DateTimeOffset]::Parse(($response.Headers['Date'] | Select-Object -First 1), [cultureinfo]::InvariantCulture)
        $asset = @($response.Content | ConvertFrom-Json) |
            Where-Object { $_.name -ceq $AssetName -and $_.state -eq 'uploaded' } | Select-Object -First 1
        if (-not $asset) { Start-Sleep -Seconds 2 }
    }

    $content = $null
    for ($try = 1; ; $try++) {
        try {
            $content = (Invoke-WebRequest -Uri $asset.url -TimeoutSec 15 -Headers @{ Authorization = "Bearer $token"; Accept = 'application/octet-stream' }).Content
            break
        } catch {
            if ($try -ge 3) { Stop-Trial 'download-failed' }
            Start-Sleep -Seconds 1
        }
    }
    if ($content -is [byte[]]) { $content = [System.Text.Encoding]::ASCII.GetString($content) }

    # The whole draft goes at once. The clean-up tries again when this fails.
    $deleted = $true
    try { Invoke-Api 'Delete' "releases/$releaseId" $null | Out-Null } catch { $deleted = $false }
    $script:token = $null

    $key = [System.Security.Cryptography.CngKey]::Open($KeyName)
    try {
        $message = Read-Message (Unprotect-Message ([System.Security.Cryptography.RSACng]::new($key)) $content) $Id $nonce
    } finally {
        $key.Delete()
    }
    Write-Host "::add-mask::$($message.Code)"
    Write-Host "::add-mask::$($message.Address)"
    Write-Result "draft deleted: $(if ($deleted) { 'yes' } else { 'no' })"

    # Both times come from GitHub's clock.
    Write-Result "seconds from upload to read: $([int]($serverTime - [DateTimeOffset]$asset.created_at).TotalSeconds)"
    $left = [long][Math]::Floor($message.ValidUntil - $serverTime.ToUnixTimeSeconds() - $sinceAnswer.Elapsed.TotalSeconds)
    Write-Result "seconds left before login: $left"
    if ($left -lt 8) {
        Write-Result 'login attempted: no'
        Stop-Trial 'code-too-late'
    }

    Write-Result 'login attempted: yes'
    $context = New-SignContext $plan.SignTool @() $expected $TotalSignatures
    $reason = 'running-no-certificate'
    $loggedIn = $false
    $updateSeen = $false
    $inSession = $false
    try {
        try {
            # Start-Process without redirection does not hand this step's output to the program.
            Start-Process -FilePath $SimplySignExe -ArgumentList '/autologin', $message.Address, $message.Code | Out-Null
        } catch {
            Stop-Trial 'program-not-started'
        } finally {
            $message = $null
        }
        Start-Sleep -Seconds 3
        while ($context.SinceLogin.Elapsed.TotalSeconds -lt 120) {
            if (@(Get-CertumThumbprint).Count -gt 0) { $loggedIn = $true; break }
            if (-not (Get-Process -Name 'SimplySignDesktop' -ErrorAction SilentlyContinue)) { $reason = 'program-exited'; break }
            # A failed window check must not end the login.
            try { if (Close-UpdateQuestion) { $updateSeen = $true } } catch { }
            Start-Sleep -Seconds 2
        }
        $expectedSeen = $loggedIn -and (@(Get-CertumThumbprint) -contains $expected)
        Write-Result "login: $(if ($loggedIn) { 'yes' } else { 'no' })"
        Write-Result "expected certificate: $(if ($expectedSeen) { 'yes' } else { 'no' })"
        Write-Result "seconds until the result: $([int]$context.SinceLogin.Elapsed.TotalSeconds)"
        Write-Result "update question recognised: $(if ($updateSeen) { 'yes' } else { 'no' })"
        if (-not $loggedIn) { Stop-Trial $(if ($updateSeen) { 'other-window-open' } else { $reason }) }
        if (-not $expectedSeen) { Stop-Trial 'wrong-certificate' }
        $inSession = $true
        # The clock of the signing starts now. The times in the report count from here, so that the wait for the login
        # does not make the session look longer than it was.
        $context.Clock.Restart()
        $context.SinceLogin.Restart()
        Invoke-Session $context $plan
    } finally {
        if (-not $inSession) {
            $gone = Test-GoneAfterLogout $expected
            Write-Result "certificate gone after logout: $(if ($gone) { 'yes' } else { 'no' })"
        }
    }
}

# ---- After the logout ----

function Invoke-CheckStep {
    # A login step that was cut off may not have logged out.
    Stop-SimplySign
    $thumbprint = Get-ExpectedThumbprint
    $pairs = @(if (Test-Path -LiteralPath $PairsFile) { Get-Content -LiteralPath $PairsFile })
    Write-Result "signed files to check: $($pairs.Count)"
    if ($pairs.Count -eq 0) { return }
    $passed = 0
    $number = 0
    $uninstallerPair = $null
    foreach ($line in $pairs) {
        $kind, $built, $signed = $line.Split('|')
        $number++
        $word = Invoke-Check $built $signed $thumbprint
        if ($word -ceq 'yes') { $passed++ } else { Write-Result "check of signature $number ($kind): $word" }
        if ($kind -ceq 'uninstaller') {
            $uninstallerPair = $built, $signed
            Write-Result "check of the uninstaller as .e32: $word"
            $builtCopy = Join-Path $Unsigned 'uninstaller-unsigned.exe'
            $signedCopy = Join-Path $Unsigned 'uninstaller-signed.exe'
            Copy-Item -LiteralPath $built -Destination $builtCopy -Force
            Copy-Item -LiteralPath $signed -Destination $signedCopy -Force
            Write-Result "check of the uninstaller as .exe: $(Invoke-Check $builtCopy $signedCopy $thumbprint)"
        }
    }
    Write-Result "checks passed: $passed of $($pairs.Count)"

    $kept = Join-Path $Unsigned 'setup.exe'
    $same = $null
    if ($uninstallerPair -and (Test-Path -LiteralPath $kept)) {
        $again = Invoke-SetupCompile $SetupSecond $CompileSeconds
        $same = (Get-FileHash -LiteralPath $again -Algorithm SHA256).Hash -eq (Get-FileHash -LiteralPath $kept -Algorithm SHA256).Hash
        Write-Result "second compile gives the same Setup: $(if ($same) { 'yes' } else { 'no' })"
    }
    if ($passed -ne $pairs.Count) { Stop-Trial 'check-failed' }
    if ($same -eq $false) { Stop-Trial 'second-compile-differs' }
}

function Invoke-Cleanup {
    $failed = [System.Collections.Generic.List[string]]::new()
    $try = {
        param([string]$Part, [scriptblock]$Action)
        try { & $Action } catch { $failed.Add($Part) }
    }
    & $try 'programs' {
        Get-Process -Name 'signtool', 'ISCC' -ErrorAction SilentlyContinue | Stop-Process -Force
    }
    & $try 'simplysign' { Stop-SimplySign }
    & $try 'certificate' {
        if (@(Get-CertumThumbprint).Count -ne 0 -or (Test-CertificatePresent (Get-ExpectedThumbprint))) { throw 'present' }
    }
    & $try 'throwaway' { if (Test-Path -LiteralPath $Work) { Remove-Throwaway } }
    & $try 'key' {
        if ([System.Security.Cryptography.CngKey]::Exists($KeyName)) {
            [System.Security.Cryptography.CngKey]::Open($KeyName).Delete()
        }
    }
    & $try 'draft' {
        # This run's own draft: by the id the Draft step saved; without it, by its tag over all pages.
        if (Test-Path -LiteralPath $StateFile) {
            $releaseId = Get-Content -LiteralPath $StateFile -TotalCount 1
            try {
                Invoke-Api 'Delete' "releases/$releaseId" $null | Out-Null
            } catch {
                # 404: already gone.
                if ([int]$_.Exception.Response.StatusCode -ne 404) { throw }
            }
        } else {
            $found = @()
            $page = 1
            do {
                $releases = @(Invoke-Api 'Get' "releases?per_page=100&page=$page" $null | ForEach-Object { $_ })
                $found += @($releases | Where-Object { $_.draft -and $_.tag_name -ceq $Tag })
                $page++
            } while ($releases.Count -eq 100)
            foreach ($draft in $found) { Invoke-Api 'Delete' "releases/$($draft.id)" $null | Out-Null }
        }
    }
    foreach ($folder in $Release, $Extra, $UninstallerDir, $SetupDir, $SetupSecond, $Rehearsal, $Unsigned, $Fresh) {
        & $try 'files' { if (Test-Path -LiteralPath $folder) { Remove-Item -LiteralPath $folder -Recurse -Force } }
    }
    foreach ($part in $failed | Select-Object -Unique) { Write-Result "clean-up failed for: $part" }
    Write-Result "clean-up done: $(if ($failed.Count -eq 0) { 'yes' } else { 'no' })"
    if ($failed.Count -ne 0) { Stop-Trial 'clean-up-failed' }
}

# The tests load the functions only.
if ($MyInvocation.InvocationName -eq '.') { return }

try {
    # This script stops programs by name and removes folders, so it runs on a GitHub runner only.
    if ($env:GITHUB_ACTIONS -ne 'true') { Stop-Trial 'not-on-a-runner' }
    New-Item -ItemType Directory -Force -Path $Work | Out-Null
    if ($Step -ne 'Cleanup') { Assert-Attempt $env:GITHUB_RUN_ATTEMPT }
    switch ($Step) {
        'Install' {
            if ($env:RUNNER_DEBUG -eq '1') { Stop-Trial 'debug-logging-on' }
            Install-SimplySign
            Write-Result 'SimplySign Desktop installed, hash and publisher checked: yes'
            if (-not (Test-AutologinText)) { Stop-Trial 'autologin-missing' }
            Write-Result 'the program holds the text /autologin: yes'
        }
        'Rehearse' { Invoke-Rehearse }
        'Draft' { Invoke-Draft }
        'Login' { Invoke-Login }
        'Check' { Invoke-CheckStep }
        'Cleanup' { Invoke-Cleanup }
    }
} catch {
    Write-Result "reason: $(Get-Reason $_)"
    exit 1
}
exit 0
