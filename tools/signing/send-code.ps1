#Requires -Version 5.1
# The maintainer's helper (#823): sends a one-time code, encrypted, to one run. Run it in your own window, with your own
# login of gh. The code is typed hidden. It is never a parameter, never printed and never written in readable form.
#
# The message reaches the job as the message of a commit that no branch holds, and a reference
# refs/signing/<run id>-<attempt>-<number> that points to it. The helper removes those references; GitHub can keep the
# commit, so the message holds nothing that has to disappear.
#
# Plain ASCII, so Windows PowerShell 5.1 reads it correctly.
param(
  [string] $RunId
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'signing-common.ps1')

$Repository = 'qvotaxon/ai-session-stats'
$Workflows = @{ '.github/workflows/release.yml' = 'release'; '.github/workflows/signed-preview.yml' = 'signed preview' }
$AuthorName = 'signing channel'
$AuthorEmail = 'channel@signing.invalid'
$TreeText = "signing channel message`n"
$MinimumSecondsLeft = 20
# Set by the agent tools in the shells they run.
$AgentVariables = @('CLAUDECODE', 'CLAUDE_CODE_ENTRYPOINT', 'COPILOT_CLI', 'COPILOT_AGENT_SESSION_ID', 'COPILOT_RUN_APP')

function Write-Line([string] $Line) { Write-Host $Line }

function Read-Answer([string] $Prompt) { return "$(Read-Host -Prompt $Prompt)".Trim() }

function Read-Code {
  $secure = Read-Host -Prompt 'Type a new code from the app (stays hidden)' -AsSecureString
  return (New-Object System.Net.NetworkCredential -ArgumentList '', $secure).Password.Trim()
}

# One call of the API with the maintainer's own login. A body goes in by file, so no shell has to quote it.
function Invoke-GhApi([string] $Method, [string] $Path, $Body) {
  $arguments = @('api', '-X', $Method, "repos/$Repository/$Path")
  $file = $null
  if ($null -ne $Body) {
    $file = Join-Path ([IO.Path]::GetTempPath()) ('send-code-' + [Guid]::NewGuid().ToString('N') + '.json')
    Set-Content -LiteralPath $file -Value (ConvertTo-Json -InputObject $Body -Depth 6) -Encoding Ascii
    $arguments += '--input', $file
  }
  try {
    $output = & gh @arguments
    if ($LASTEXITCODE -ne 0) { Stop-Signing 'github-call-failed' }
  } finally {
    if ($file) { Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue }
  }
  if ($output) {
    # Assigned first: Windows PowerShell 5.1 would otherwise hand on a list as one item.
    $result = ($output -join "`n") | ConvertFrom-Json
    $result
  }
}

function Get-KeyFile([string] $RunId, [string] $Name) {
  $folder = Join-Path ([IO.Path]::GetTempPath()) ('send-code-' + [Guid]::NewGuid().ToString('N'))
  try {
    $null = & gh run download $RunId --repo $Repository --name $Name --dir $folder
    if ($LASTEXITCODE -ne 0) { Stop-Signing 'github-call-failed' }
    return Get-Content -LiteralPath (Join-Path $folder $KeyFileName) -Raw | ConvertFrom-Json
  } finally {
    Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue
  }
}

# GitHub's clock, in seconds since 1970. The difference with this computer's clock is read once.
function Get-GitHubTime {
  if ($null -eq (Get-Variable -Name ClockSkew -Scope Script -ValueOnly -ErrorAction SilentlyContinue)) {
    $lines = & gh api -i rate_limit
    if ($LASTEXITCODE -ne 0) { Stop-Signing 'github-call-failed' }
    $date = "$($lines | Where-Object { $_ -match '^Date:' } | Select-Object -First 1)" -replace '^Date:\s*', ''
    $script:ClockSkew = [DateTimeOffset]::Parse($date, [Globalization.CultureInfo]::InvariantCulture).ToUnixTimeSeconds() -
    [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
  }
  return [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() + $script:ClockSkew
}

# PowerShell 7 reads a time in JSON as a date, Windows PowerShell 5.1 leaves it a text.
function Get-Time($Value) {
  if ($Value -is [datetime]) { return ([datetime] $Value).ToUniversalTime() }
  return [DateTimeOffset]::Parse("$Value", [Globalization.CultureInfo]::InvariantCulture).UtcDateTime
}

# The job 'sign' of one attempt; GitHub shows it with the name of the calling job in front.
function Get-SignJob([string] $RunId, [string] $Attempt) {
  $answer = Invoke-GhApi 'GET' "actions/runs/$RunId/attempts/$Attempt/jobs?per_page=100"
  $jobs = @($answer.jobs | Where-Object { $_.name -ceq 'sign' -or "$($_.name)".EndsWith(' / sign') })
  if ($jobs.Count -eq 1) { return $jobs[0] }
  return $null
}

# The run, when it is one that may get a code now; otherwise it stops.
function Get-CheckedRun([string] $RunId, [string] $Attempt) {
  $run = Invoke-GhApi 'GET' "actions/runs/$RunId"
  $path = "$($run.path)".Split('@')[0]
  if (-not $Workflows.ContainsKey($path)) { Stop-Signing 'wrong-workflow' }
  if ($run.head_branch -cne 'main' -or $run.head_repository.full_name -cne $Repository) { Stop-Signing 'wrong-branch' }
  if ($Attempt -and "$($run.run_attempt)" -cne $Attempt) { Stop-Signing 'old-attempt' }
  $job = Get-SignJob $RunId "$($run.run_attempt)"
  if (-not $job -or $job.status -cne 'in_progress') { Stop-Signing 'job-not-in-progress' }
  return New-Object psobject -Property @{ Attempt = "$($run.run_attempt)"; Commit = "$($run.head_sha)"; Kind = $Workflows[$path]; JobStarted = (Get-Time $job.started_at) }
}

# The public keys of the checked attempt: exactly one artifact, made after its job 'sign' started.
function Get-CheckedKeys([string] $RunId, $Run) {
  $name = "signing-keys-$($Run.Attempt)"
  $answer = Invoke-GhApi 'GET' "actions/runs/$RunId/artifacts?per_page=100"
  $found = @($answer.artifacts | Where-Object { $_.name -ceq $name })
  if ($found.Count -ne 1) { Stop-Signing 'keys-not-found' }
  if ((Get-Time $found[0].created_at) -lt $Run.JobStarted) { Stop-Signing 'keys-too-old' }
  $file = Get-KeyFile $RunId $name
  if ("$($file.run)" -cne $RunId -or "$($file.attempt)" -cne $Run.Attempt -or "$($file.commit)" -cne $Run.Commit -or
    "$($file.random)" -cnotmatch '\A[0-9A-F]{32}\z' -or @($file.keys).Count -ne 3) {
    Stop-Signing 'keys-of-another-run'
  }
  return $file
}

function Get-MessageRef([string] $Prefix) {
  $answer = Invoke-GhApi 'GET' "git/matching-refs/$Prefix"
  return @($answer | Where-Object { $null -ne $_ } | ForEach-Object { "$($_.ref)" })
}

# Deletes one reference of a message, and never anything else.
function Remove-MessageRef([string] $Name) {
  if ($Name -cnotmatch '\Arefs/signing/[0-9]+-[0-9]+-[1-3]\z') { Stop-Signing 'not-a-message' }
  try {
    $null = Invoke-GhApi 'DELETE' "git/$Name" $null
  } catch {
    Write-Line "Not removed: $Name"
  }
}

# At the start: only the references of runs or attempts that have ended. One that cannot be looked up is kept.
function Remove-EndedMessages {
  foreach ($name in @(Get-MessageRef 'signing/')) {
    if ($name -cnotmatch '\Arefs/signing/([0-9]+)-([0-9]+)-[1-3]\z') { continue }
    $id = $Matches[1]
    $attempt = [long] $Matches[2]
    try {
      $run = Invoke-GhApi 'GET' "actions/runs/$id"
    } catch {
      continue
    }
    if ($run.status -ceq 'completed' -or [long] $run.run_attempt -gt $attempt) { Remove-MessageRef $name }
  }
}

function New-CommitRequest([string] $Message, [string] $Tree) {
  $who = @{ name = $AuthorName; email = $AuthorEmail }
  return @{ message = $Message; tree = $Tree; parents = @(); author = $who; committer = $who }
}

# Makes the commit, checks who GitHub says made it, and only then makes the reference.
function Send-Message([string] $RefName, [string] $Cipher, [string] $Tree) {
  $commit = Invoke-GhApi 'POST' 'git/commits' (New-CommitRequest $Cipher $Tree)
  foreach ($person in $commit.author, $commit.committer) {
    if ($person.name -cne $AuthorName -or $person.email -cne $AuthorEmail) { Stop-Signing 'identity-differs' }
  }
  $null = Invoke-GhApi 'POST' 'git/refs' @{ ref = $RefName; sha = $commit.sha }
}

function Invoke-Helper([string] $RunId) {
  if ($RunId -cnotmatch '\A[0-9]+\z') { Stop-Signing 'run-id-missing' }
  Remove-EndedMessages
  $run = Get-CheckedRun $RunId ''
  $file = Get-CheckedKeys $RunId $run
  Write-Line "Run $RunId, attempt $($run.Attempt), kind: $($run.Kind)"
  Write-Line "Commit of the run: $($run.Commit)"
  if ((Read-Answer 'Send a code to this run? Type yes') -cne 'yes') { Stop-Signing 'not-confirmed' }
  # Made before a code is asked for, so that none of its seconds are lost.
  $tree = (Invoke-GhApi 'POST' 'git/trees' @{ tree = @(@{ path = 'message.txt'; mode = '100644'; type = 'blob'; content = $TreeText }) }).sha

  $sent = @()
  do {
    $answer = Read-Answer 'Which number does the log of the job wait for? (1, 2 or 3)'
    if ($answer -cnotmatch '\A[1-3]\z') { Stop-Signing 'number-wrong' }
    $number = [int] $answer
    $name = Get-MessageRefName $RunId $run.Attempt $number
    # A reference of this attempt stays until its job has ended, so it also shows what an earlier start has used.
    if ($sent -contains $name -or (Get-MessageRef "signing/$RunId-$($run.Attempt)-$number") -ccontains $name) { Stop-Signing 'number-used' }

    while ($true) {
      $code = Read-Code
      if ($code -cnotmatch '\A[0-9]{6}\z') { Write-Line 'Those are not six digits.'; continue }
      $now = Get-GitHubTime
      $left = 30 - ($now % 30)
      if ($left -ge $MinimumSecondsLeft) { break }
      Write-Line "Only $left seconds left: not sent. Wait for the next code."
    }
    $key = $file.keys[$number - 1]
    $cipher = Protect-Message $key.modulus $key.exponent (New-CodeMessage $RunId $run.Attempt $number $file.random $code ($now + $left))
    $code = $null
    # Once more, right before sending: still the newest attempt and its job still in progress.
    $null = Get-CheckedRun $RunId $run.Attempt
    Send-Message $name $cipher $tree
    $sent += $name
    Write-Line "Message $number sent."
  } while ((Read-Answer 'Does the log ask for another code? (yes or no)') -ceq 'yes')

  Write-Line 'Waiting for the job to end, then the messages are removed.'
  # On an early stop the references stay: a later start removes them when the run or attempt has ended.
  while ($true) {
    $job = Get-SignJob $RunId $run.Attempt
    if ($job -and $job.status -ceq 'completed') { break }
    Start-Sleep -Seconds 10
  }
  foreach ($name in $sent) { Remove-MessageRef $name }
  Write-Line 'Done.'
}

# The tests load the functions only.
if ($MyInvocation.InvocationName -eq '.') { return }

try {
  foreach ($name in $AgentVariables) {
    if ([Environment]::GetEnvironmentVariable($name)) { Stop-Signing 'agent-session' }
  }
  Invoke-Helper -RunId $RunId
} catch {
  Write-Host "reason: $(Get-Reason $_)"
  exit 1
}
exit 0
