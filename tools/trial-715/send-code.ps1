#Requires -Version 5.1
# Helper for the #715 login trial, run by the maintainer on their own computer. It signs nothing and installs nothing.
# It encrypts a message for one run and puts it in that run's draft release. Address and code are typed here only:
# they are never a parameter, never written to a file in readable form and never printed.
# Plain ASCII on purpose, so Windows PowerShell 5.1 reads it correctly.
param(
    [Parameter(Mandatory)][ValidateSet('A', 'B')][string]$Round,
    # The commit the agent reported after the push.
    [Parameter(Mandatory)][ValidatePattern('\A[0-9a-fA-F]{40}\z')][string]$ExpectedCommit
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

$Repository = 'qvotaxon/ai-session-stats'
$Branch = "trial/715-login-$($Round.ToLowerInvariant())"
$WorkflowPath = '.github/workflows/trial-715-login.yml'
$AssetName = 'message.b64'
$MinimumSecondsLeft = 20

# Pure. The message for one run.
function New-Message([string]$Id, [string]$Nonce, [string]$Address, [string]$Code, [long]$ValidUntil) {
    "trial715`n$Id`n$Nonce`n$Address`n$Code`n$ValidUntil"
}

# Pure. RSA-OAEP with SHA-256; the padding is random, so the same digits give a different result each time.
function Protect-Message([string]$Modulus, [string]$Exponent, [string]$Text) {
    $parameters = New-Object System.Security.Cryptography.RSAParameters
    $parameters.Modulus = [Convert]::FromBase64String($Modulus)
    $parameters.Exponent = [Convert]::FromBase64String($Exponent)
    $rsa = New-Object System.Security.Cryptography.RSACng
    try {
        $rsa.ImportParameters($parameters)
        [Convert]::ToBase64String($rsa.Encrypt(
                [System.Text.Encoding]::UTF8.GetBytes($Text),
                [System.Security.Cryptography.RSAEncryptionPadding]::OaepSHA256))
    } finally {
        $rsa.Dispose()
    }
}

# Pure. Seconds left in the 30-second step of a one-time code.
function Get-SecondsLeft([long]$UnixTime) {
    30 - ($UnixTime % 30)
}

function Invoke-Gh {
    $output = & gh @args
    if ($LASTEXITCODE -ne 0) { throw "gh $($args[0]) $($args[1]) is mislukt (code $LASTEXITCODE)." }
    $output
}

function Get-GitHubTime([long]$Skew) {
    [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() + $Skew
}

function Read-Hidden([string]$Prompt) {
    $secure = Read-Host -Prompt $Prompt -AsSecureString
    (New-Object System.Net.NetworkCredential('', $secure)).Password.Trim()
}

# State is 'er' (with Release), 'weg' (GitHub answered 404) or 'onbekend' (any other failure).
function Get-DraftState([string]$ReleaseId) {
    # Local: Windows PowerShell 5.1 would otherwise stop on the text gh writes to the error stream.
    $ErrorActionPreference = 'Continue'
    $output = & gh api "repos/$Repository/releases/$ReleaseId" 2>&1
    if ($LASTEXITCODE -eq 0) {
        $json = ($output | Where-Object { $_ -isnot [System.Management.Automation.ErrorRecord] }) -join "`n"
        return [pscustomobject]@{ State = 'er'; Release = ($json | ConvertFrom-Json) }
    }
    $state = if ("$output" -match 'HTTP 404') { 'weg' } else { 'onbekend' }
    [pscustomobject]@{ State = $state; Release = $null }
}

if ($Round -eq 'B' -and $env:CLAUDECODE) {
    throw 'Start dit niet vanuit een agentsessie. Open zelf een nieuw PowerShell-venster.'
}
foreach ($tool in 'gh', 'git') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool is niet gevonden op deze computer." }
}

$commit = (& git -C $PSScriptRoot rev-parse HEAD)
if ($LASTEXITCODE -ne 0) { throw 'Dit script staat niet in de kloon van de proefbranch.' }
if ($commit -ne $ExpectedCommit) { throw "Deze kloon staat op commit $commit en niet op de verwachte commit. Stop en meld dit." }
Write-Host "Ronde $Round. Commit van deze kloon: $commit"

# Difference between this computer's clock and GitHub's.
$dateLine = Invoke-Gh api -i rate_limit | Where-Object { $_ -match '^Date:' } | Select-Object -First 1
$gitHubNow = [DateTimeOffset]::Parse(($dateLine -replace '^Date:\s*', ''), [cultureinfo]::InvariantCulture).ToUnixTimeSeconds()
$skew = $gitHubNow - [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
if ([Math]::Abs($skew) -gt 5) { Write-Host "Let op: de klok van deze computer wijkt $skew seconden af van GitHub." }

$address = 'niemand@example.invalid'
if ($Round -eq 'B') {
    $address = Read-Hidden 'E-mailadres van je SimplySign-account (blijft verborgen)'
    if ($address -cnotmatch '\A[A-Za-z0-9._+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}\z' -or $address.Length -gt 150) {
        throw 'Dat adres kan dit proefscript niet aan. Niets verstuurd.'
    }
    if ((Read-Hidden 'Typ hetzelfde e-mailadres nog een keer') -cne $address) {
        throw 'De twee adressen zijn niet gelijk. Niets verstuurd.'
    }
}

$temp = Join-Path ([System.IO.Path]::GetTempPath()) ('trial-715-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
try {
    Write-Host 'Wachten op de run en zijn sleutel. Installeren duurt een paar minuten.'
    $deadline = [DateTime]::UtcNow.AddMinutes(30)
    $run = $null
    $keyName = $null
    while (-not $keyName) {
        if ([DateTime]::UtcNow -ge $deadline) { throw 'Geen run met een sleutel gevonden. Niets verstuurd.' }
        $runs = Invoke-Gh api "repos/$Repository/actions/runs?branch=$Branch&event=push&per_page=10" | ConvertFrom-Json
        $run = $runs.workflow_runs |
            Where-Object { $_.head_sha -eq $commit -and $_.head_branch -ceq $Branch -and $_.path -like "$WorkflowPath*" } |
            Sort-Object -Property id -Descending | Select-Object -First 1
        if ($run -and $run.status -eq 'completed') { throw "De run is al klaar ($($run.conclusion)). Niets verstuurd." }
        if ($run) {
            $name = "trial-715-key-$($run.id)-$($run.run_attempt)"
            $artifacts = Invoke-Gh api "repos/$Repository/actions/runs/$($run.id)/artifacts" | ConvertFrom-Json
            if ($artifacts.artifacts | Where-Object { $_.name -ceq $name }) { $keyName = $name }
        }
        if (-not $keyName) { Start-Sleep -Seconds 5 }
    }
    Invoke-Gh run download "$($run.id)" --repo $Repository --name $keyName --dir $temp | Out-Null

    $key = @{}
    foreach ($line in Get-Content -Path (Join-Path $temp 'key.txt')) {
        $pair = $line.Split('=', 2)
        if ($pair.Count -eq 2) { $key[$pair[0]] = $pair[1] }
    }
    $id = "$($run.id)-$($run.run_attempt)"
    if ($key['id'] -cne $id -or $key['round'] -cne $Round) { throw 'De sleutel hoort niet bij deze run of ronde. Niets verstuurd.' }
    $tag = "trial-715-$id"
    $releaseId = $key['release']
    if ($releaseId -cnotmatch '\A[0-9]+\z') { throw 'De sleutel noemt geen concept. Niets verstuurd.' }
    $draft = Get-DraftState $releaseId
    if ($draft.State -ne 'er' -or -not $draft.Release.draft -or $draft.Release.tag_name -cne $tag) {
        throw 'Het concept van deze run is niet te lezen. Niets verstuurd.'
    }
    Write-Host "Klaar om te versturen. Run: https://github.com/$Repository/actions/runs/$($run.id)"

    while ($true) {
        if ($Round -eq 'A') {
            while ((Get-SecondsLeft (Get-GitHubTime $skew)) -lt $MinimumSecondsLeft) { Start-Sleep -Seconds 1 }
            $code = -join (1..6 | ForEach-Object { Get-Random -Minimum 0 -Maximum 10 })
        } else {
            $code = Read-Hidden 'Wacht in de SimplySign-app op een NIEUWE code en typ die (blijft verborgen)'
            if ($code -cnotmatch '\A[0-9]{6}\z') { Write-Host 'Dat zijn geen zes cijfers.'; continue }
        }
        $now = Get-GitHubTime $skew
        $left = Get-SecondsLeft $now
        if ($left -ge $MinimumSecondsLeft) { break }
        Write-Host "Nog maar $left seconden: niet verstuurd. Wacht op de volgende code."
    }

    $file = Join-Path $temp $AssetName
    $message = New-Message $id $key['nonce'] $address $code ($now + $left)
    Set-Content -Path $file -Value (Protect-Message $key['modulus'] $key['exponent'] $message) -Encoding Ascii
    $message = $null
    $code = $null
    $address = $null

    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    Invoke-Gh release upload $tag $file --repo $Repository | Out-Null
    Write-Host 'Versleuteld bericht verstuurd. Wachten tot de job het ophaalt.'
    $taken = $false
    while ($clock.Elapsed.TotalSeconds -lt 60) {
        $draft = Get-DraftState $releaseId
        if ($draft.State -eq 'weg' -or ($draft.State -eq 'er' -and -not ($draft.Release.assets | Where-Object { $_.name -ceq $AssetName }))) {
            $taken = $true
            break
        }
        Start-Sleep -Seconds 1
    }
    if ($taken) {
        Write-Host "Opgehaald binnen $([int]$clock.Elapsed.TotalSeconds) seconden (gemeten op deze computer)."
    } else {
        Write-Host 'De job haalde het bericht niet op. Ik haal het weg.'
        Invoke-Gh release delete-asset $tag $AssetName --repo $Repository --yes | Out-Null
    }

    Write-Host 'Wachten op het einde van de run.'
    do {
        Start-Sleep -Seconds 10
        $state = Invoke-Gh api "repos/$Repository/actions/runs/$($run.id)" | ConvertFrom-Json
    } while ($state.status -ne 'completed')
    Write-Host "Run klaar: $($state.conclusion). De uitslag staat op $($state.html_url)"
    switch ((Get-DraftState $releaseId).State) {
        'weg' { Write-Host 'Het concept is weg.' }
        'er' { Write-Host "LET OP: het concept $tag bestaat nog. Zie de opruimstap." }
        default { Write-Host "Onbekend of het concept $tag weg is. Zie de opruimstap." }
    }
} finally {
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
