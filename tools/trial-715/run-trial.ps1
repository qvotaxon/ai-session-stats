#Requires -Version 7.2
# Runner side of the #715 login trial. It signs nothing.
# The log of this repository is public. This script prints only fixed words, yes/no and numbers of seconds: never an
# exception message, a program argument, a window title, a certificate field, the address or the code.
param(
    [Parameter(Mandatory)][ValidateSet('Prepare', 'Login', 'Cleanup')][string]$Step
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# Kept in this process only, so that msiexec and SimplySign do not inherit it.
$token = $env:GH_TOKEN
Remove-Item -Path Env:GH_TOKEN -ErrorAction SilentlyContinue

$SimplySignVersion = '9.4.3.90'
$SimplySignUrl = "https://files.certum.eu/software/SimplySignDesktop/Windows/$SimplySignVersion/SimplySignDesktop-$SimplySignVersion-64-bit-en.msi"
$SimplySignSha256 = 'CE2B38EF0124A574BC08E5558726099CAAC79A7C58B8D3D712F629371FE1BCB7'
$SimplySignPublisher = 'Asseco Data Systems S.A.'
$SimplySignFolder = Join-Path $env:ProgramFiles 'Certum\SimplySign Desktop'
$SimplySignExe = Join-Path $SimplySignFolder 'SimplySignDesktop.exe'

$Repository = $env:GITHUB_REPOSITORY
$Round = if ("$env:GITHUB_REF_NAME".EndsWith('-b')) { 'B' } else { 'A' }
$Id = "$env:GITHUB_RUN_ID-$env:GITHUB_RUN_ATTEMPT"
$Tag = "trial-715-$Id"
$KeyName = "trial-715-$Id"
$Work = Join-Path $env:RUNNER_TEMP 'trial-715'
$PublicFile = Join-Path $Work 'public\key.txt'
$StateFile = Join-Path $Work 'state.txt'
$AssetName = 'message.b64'

function Stop-Trial([string]$Reason) {
    throw "trial:$Reason"
}

function Write-Result([string]$Line) {
    Write-Host $Line
    if ($env:GITHUB_STEP_SUMMARY) { Add-Content -Path $env:GITHUB_STEP_SUMMARY -Value $Line }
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
    if ($parts.Count -ne 6 -or $parts[0] -cne 'trial715' -or $parts[1] -cne $ExpectedId -or $parts[2] -cne $ExpectedNonce) {
        throw 'trial:message-wrong'
    }
    if ($parts[3].Length -gt 150 -or $parts[3] -cnotmatch '\A[A-Za-z0-9._+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\z') { throw 'trial:message-wrong' }
    if ($parts[4] -cnotmatch '\A[0-9]{6}\z') { throw 'trial:message-wrong' }
    if ($parts[5] -cnotmatch '\A[0-9]{10}\z') { throw 'trial:message-wrong' }
    [pscustomobject]@{ Address = $parts[3]; Code = $parts[4]; ValidUntil = [long]$parts[5] }
}

function Invoke-Api([string]$Method, [string]$Path, $Body) {
    $call = @{
        Method  = $Method
        Uri     = "https://api.github.com/repos/$Repository/$Path"
        Headers = @{ Authorization = "Bearer $token"; Accept = 'application/vnd.github+json' }
    }
    if ($null -ne $Body) { $call.Body = ($Body | ConvertTo-Json); $call.ContentType = 'application/json' }
    Invoke-RestMethod @call
}

# True when SimplySign's program files hold the text "/autologin". Bytes are searched at any offset, as UTF-16 and as
# single bytes. Finding the text does not prove that the login works.
function Test-AutologinText {
    $latin1 = [System.Text.Encoding]::GetEncoding(28591)
    $needles = @(
        $latin1.GetString([System.Text.Encoding]::Unicode.GetBytes('/autologin')),
        '/autologin')
    $programFiles = @(Get-ChildItem -LiteralPath $SimplySignFolder -Recurse -File | Where-Object { $_.Extension -in '.exe', '.dll' })
    foreach ($file in $programFiles) {
        $text = $latin1.GetString([System.IO.File]::ReadAllBytes($file.FullName))
        foreach ($needle in $needles) {
            if ($text.IndexOf($needle, [System.StringComparison]::Ordinal) -ge 0) { return $true }
        }
    }
    return $false
}

function Install-SimplySign {
    if (Test-Path -LiteralPath $SimplySignExe) { Stop-Trial 'already-installed' }
    $msi = Join-Path $Work 'simplysign.msi'
    for ($try = 1; ; $try++) {
        try {
            Invoke-WebRequest -Uri $SimplySignUrl -OutFile $msi -TimeoutSec 240
            break
        } catch {
            if ($try -ge 3) { Stop-Trial 'download-failed' }
            Start-Sleep -Seconds (10 * $try)
        }
    }
    if ((Get-FileHash -LiteralPath $msi -Algorithm SHA256).Hash -ne $SimplySignSha256) { Stop-Trial 'wrong-hash' }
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

# Closes a question about an update (WM_CLOSE only: no key or click is ever sent, so nothing can be accepted).
# Returns $true when such a window was seen. Window texts are read and never printed.
function Close-UpdateQuestion {
    if (-not ('Trial715.Windows' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
namespace Trial715 {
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
        public static List<KeyValuePair<IntPtr, string>> Visible(int[] processIds) {
            var found = new List<KeyValuePair<IntPtr, string>>();
            EnumWindows((window, state) => {
                uint owner;
                GetWindowThreadProcessId(window, out owner);
                if (IsWindowVisible(window) && Array.IndexOf(processIds, (int)owner) >= 0) {
                    var all = new StringBuilder(TextOf(window));
                    EnumChildWindows(window, (child, s) => { all.Append(' ').Append(TextOf(child)); return true; }, IntPtr.Zero);
                    found.Add(new KeyValuePair<IntPtr, string>(window, all.ToString()));
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }
    }
}
'@
    }
    $ids = [int[]]@(Get-Process -Name 'SimplySignDesktop' -ErrorAction SilentlyContinue | ForEach-Object Id)
    if ($ids.Count -eq 0) { return $false }
    $seen = $false
    foreach ($window in [Trial715.Windows]::Visible($ids)) {
        if ($window.Value -match 'new version|update is available|do you want to update|aktualiz|nowa wersja') {
            [void][Trial715.Windows]::PostMessage($window.Key, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
            $seen = $true
        }
    }
    return $seen
}

function Stop-SimplySign {
    if (-not (Test-Path -LiteralPath $SimplySignExe)) { return }
    if (Get-Process -Name 'SimplySignDesktop' -ErrorAction SilentlyContinue) {
        $close = Start-Process -FilePath $SimplySignExe -ArgumentList '/close' -PassThru
        [void]$close.WaitForExit(15000)
        Start-Sleep -Seconds 3
        Get-Process -Name 'SimplySignDesktop' -ErrorAction SilentlyContinue | Stop-Process -Force
        Start-Sleep -Seconds 2
    }
}

function Invoke-Prepare {
    if ($Round -eq 'B' -and $env:RUNNER_DEBUG -eq '1') { Stop-Trial 'debug-logging-on' }
    New-Item -ItemType Directory -Force -Path (Split-Path $PublicFile) | Out-Null

    Install-SimplySign
    Write-Result 'SimplySign Desktop installed, hash and publisher checked: yes'
    if (-not (Test-AutologinText)) {
        Write-Result 'the program holds the text /autologin: no'
        Stop-Trial 'autologin-missing'
    }
    Write-Result 'the program holds the text /autologin: yes'

    # A named key, because the login is a later step. It cannot be exported and is deleted after one use.
    $options = [System.Security.Cryptography.CngKeyCreationParameters]::new()
    $options.ExportPolicy = [System.Security.Cryptography.CngExportPolicies]::None
    $options.Parameters.Add([System.Security.Cryptography.CngProperty]::new(
            'Length', [BitConverter]::GetBytes(3072), [System.Security.Cryptography.CngPropertyOptions]::None))
    $key = [System.Security.Cryptography.CngKey]::Create([System.Security.Cryptography.CngAlgorithm]::Rsa, $KeyName, $options)
    $public = [System.Security.Cryptography.RSACng]::new($key).ExportParameters($false)
    $nonce = [Convert]::ToHexString([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(16))

    # No target_commitish: the trial commit adds a workflow file, and a draft is never published.
    $release = Invoke-Api 'Post' 'releases' @{
        tag_name    = $Tag
        name        = "$Tag (throwaway trial)"
        body        = 'Throwaway trial for #715. Never published. Delete it if it is still here after the run.'
        draft       = $true
        prerelease  = $true
        make_latest = 'false'
    }
    Set-Content -Path $StateFile -Value @("$($release.id)", $nonce)
    Set-Content -Path $PublicFile -Value @(
        "release=$($release.id)"
        "round=$Round"
        "id=$Id"
        "nonce=$nonce"
        "modulus=$([Convert]::ToBase64String($public.Modulus))"
        "exponent=$([Convert]::ToBase64String($public.Exponent))")
    Write-Result "round: $Round"
    Write-Result 'ready: yes'
}

function Invoke-Login {
    $releaseId, $nonce = Get-Content -Path $StateFile
    # The installer may have started the program.
    Stop-SimplySign
    $baseline = @(Get-CertumThumbprint)
    if ($baseline.Count -ne 0) { Stop-Trial 'certificate-already-present' }

    # Hashed before the wait, so that nothing slow stands between reading the code and using it.
    $hashBefore = (Get-FileHash -LiteralPath $SimplySignExe -Algorithm SHA256).Hash
    $deadline = [DateTime]::UtcNow.AddMinutes(10)
    $asset = $null
    $serverTime = $null
    # Restarted at each answer from GitHub: GitHub's time of that answer plus this gives the time now.
    $sinceAnswer = [System.Diagnostics.Stopwatch]::new()
    while (-not $asset) {
        if ([DateTime]::UtcNow -ge $deadline) { Stop-Trial 'no-message-received' }
        try {
            $response = Invoke-WebRequest -Uri "https://api.github.com/repos/$Repository/releases/$releaseId/assets" `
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
            $content = (Invoke-WebRequest -Uri $asset.url -Headers @{ Authorization = "Bearer $token"; Accept = 'application/octet-stream' }).Content
            break
        } catch {
            if ($try -ge 3) { Stop-Trial 'download-failed' }
            Start-Sleep -Seconds 1
        }
    }
    if ($content -is [byte[]]) { $content = [System.Text.Encoding]::ASCII.GetString($content) }
    Invoke-Api 'Delete' "releases/assets/$($asset.id)" $null | Out-Null

    $key = [System.Security.Cryptography.CngKey]::Open($KeyName)
    try {
        $message = Read-Message (Unprotect-Message ([System.Security.Cryptography.RSACng]::new($key)) $content) $Id $nonce
    } finally {
        $key.Delete()
    }
    Write-Host "::add-mask::$($message.Code)"
    Write-Host "::add-mask::$($message.Address)"

    # Both times come from GitHub's clock.
    $handover = [int]($serverTime - [DateTimeOffset]$asset.created_at).TotalSeconds
    Write-Result "seconds from upload to read: $handover"
    # The lifetime left now, just before the program would be started.
    $left = [long][Math]::Floor($message.ValidUntil - $serverTime.ToUnixTimeSeconds() - $sinceAnswer.Elapsed.TotalSeconds)
    Write-Result "seconds left before login: $left"
    if ($left -lt 8) {
        if ($Round -eq 'B') { Write-Result 'login: no' }
        Stop-Trial 'code-too-late'
    }
    if ($Round -eq 'A') {
        Write-Result 'round A: no login attempted'
        return
    }

    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    $reason = 'running-no-certificate'
    $loggedIn = $false
    $updateSeen = $false
    $windowCheckFailed = $false
    try {
        # Start-Process without redirection does not hand this step's output to the program.
        Start-Process -FilePath $SimplySignExe -ArgumentList '/autologin', $message.Address, $message.Code | Out-Null
    } catch {
        Stop-Trial 'program-not-started'
    } finally {
        $message = $null
    }
    Start-Sleep -Seconds 3
    while ($clock.Elapsed.TotalSeconds -lt 120) {
        if (@(Get-CertumThumbprint).Count -gt 0) { $loggedIn = $true; break }
        if (-not (Get-Process -Name 'SimplySignDesktop' -ErrorAction SilentlyContinue)) { $reason = 'program-exited'; break }
        # A failed window check must not end the login; it is reported below.
        try { if (Close-UpdateQuestion) { $updateSeen = $true } } catch { $windowCheckFailed = $true }
        Start-Sleep -Seconds 2
    }
    $seconds = [int]$clock.Elapsed.TotalSeconds
    # Compared with the thumbprint the release check uses; neither value is printed.
    $thumbprintFile = Join-Path $PSScriptRoot '..\signing\certificate-thumbprint.txt'
    $expected = if (Test-Path -LiteralPath $thumbprintFile) { (Get-Content -LiteralPath $thumbprintFile -Raw).Trim() } else { '' }
    $expectedSeen = $loggedIn -and (@(Get-CertumThumbprint) -contains $expected)

    # The result is printed before the logout, so that a failing logout cannot lose it.
    Write-Result "login: $(if ($loggedIn) { 'yes' } else { 'no' })"
    Write-Result "expected certificate: $(if ($expectedSeen) { 'yes' } else { 'no' })"
    Write-Result "seconds until the result: $seconds"

    Stop-SimplySign
    $changed = -not (Test-Path -LiteralPath $SimplySignExe) -or (Get-FileHash -LiteralPath $SimplySignExe -Algorithm SHA256).Hash -ne $hashBefore
    Write-Result "certificate gone after logout: $(if (@(Get-CertumThumbprint).Count -eq 0) { 'yes' } else { 'no' })"
    Write-Result "program unchanged: $(if ($changed) { 'no' } else { 'yes' })"
    Write-Result "update question recognised: $(if ($updateSeen) { 'yes' } elseif ($windowCheckFailed) { 'unknown' } else { 'no' })"
    if (-not $loggedIn) {
        if ($updateSeen) { $reason = 'other-window-open' }
        Stop-Trial $reason
    }
}

function Invoke-Cleanup {
    $clean = $true
    try { Stop-SimplySign } catch { $clean = $false }
    try {
        if ([System.Security.Cryptography.CngKey]::Exists($KeyName)) {
            [System.Security.Cryptography.CngKey]::Open($KeyName).Delete()
        }
    } catch { $clean = $false }
    try {
        # This run's own draft: by the id Prepare saved; without it, by its tag over all pages.
        if (Test-Path -LiteralPath $StateFile) {
            $releaseId = Get-Content -LiteralPath $StateFile -TotalCount 1
            try {
                Invoke-Api 'Delete' "releases/$releaseId" $null | Out-Null
            } catch {
                # 404: already gone.
                if ([int]$_.Exception.Response.StatusCode -ne 404) { $clean = $false }
            }
        } else {
            $found = @()
            $page = 1
            do {
                $releases = @(Invoke-Api 'Get' "releases?per_page=100&page=$page" $null | ForEach-Object { $_ })
                $found += @($releases | Where-Object { $_.draft -and $_.tag_name -ceq $Tag })
                $page++
            } while ($releases.Count -eq 100)
            foreach ($release in $found) { Invoke-Api 'Delete' "releases/$($release.id)" $null | Out-Null }
        }
    } catch { $clean = $false }
    Write-Result "clean-up done: $(if ($clean) { 'yes' } else { 'no' })"
    if (-not $clean) { Stop-Trial 'clean-up-failed' }
}

try {
    switch ($Step) {
        'Prepare' { Invoke-Prepare }
        'Login' { Invoke-Login }
        'Cleanup' { Invoke-Cleanup }
    }
} catch {
    # Only our own fixed words are printed. Any other error shows its line number in this file and nothing else.
    $word = if ("$($_.Exception.Message)" -cmatch '\Atrial:([a-z-]+)\z') { $Matches[1] } else { "unexpected-error-line-$($_.InvocationInfo.ScriptLineNumber)" }
    Write-Result "reason: $word"
    exit 1
}
exit 0
