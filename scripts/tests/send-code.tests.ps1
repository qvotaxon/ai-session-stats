# Tests tools/signing/send-code.ps1 (#823) with a fake of GitHub. Nothing is sent, and the codes are made up. The key
# pair is made in memory.

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'use-windows-powershell-modules.ps1')

$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$helper = Join-Path $root 'tools\signing\send-code.ps1'
. $helper

function Assert($condition, $message) { if (-not $condition) { throw $message } }

$pairs = @(1..3 | ForEach-Object { New-Object System.Security.Cryptography.RSACng -ArgumentList 2048 })
$keys = @(foreach ($pair in $pairs) {
    $public = $pair.ExportParameters($false)
    [pscustomobject]@{ modulus = [Convert]::ToBase64String($public.Modulus); exponent = [Convert]::ToBase64String($public.Exponent) }
  })
$head = 'd' * 40
$random = 'AB' * 16
$now = 1900000000 - (1900000000 % 30) + 5

# ---- the fake of GitHub ----

function New-World {
  $script:world = @{
    Run        = [pscustomobject]@{ path = '.github/workflows/release.yml'; head_branch = 'main'; head_sha = $head; run_attempt = 2; status = 'in_progress'
      head_repository = [pscustomobject]@{ full_name = 'qvotaxon/ai-session-stats' } }
    Jobs       = @(
      [pscustomobject]@{ name = 'release / signed'; status = 'queued'; started_at = $null }
      [pscustomobject]@{ name = 'release / sign'; status = 'in_progress'; started_at = '2026-01-02T03:00:00Z' })
    Artifacts  = @([pscustomobject]@{ name = 'signing-keys-2'; created_at = '2026-01-02T03:04:00Z' })
    File       = [pscustomobject]@{ run = '77'; attempt = '2'; commit = $head; random = $random; keys = $keys }
    JobPlan    = New-Object System.Collections.Queue
    Refs       = New-Object System.Collections.ArrayList
    Posts      = New-Object System.Collections.ArrayList
    Deleted    = New-Object System.Collections.ArrayList
    Output     = New-Object System.Collections.ArrayList
    Answers    = New-Object System.Collections.Queue
    Codes      = New-Object System.Collections.Queue
    Who        = $null
    Runs       = @{}
    Time       = $now
    Step       = 30
  }
}

function Invoke-GhApi([string] $Method, [string] $Path, $Body) {
  if ($Method -eq 'DELETE') {
    $name = 'refs/' + $Path.Substring('git/refs/'.Length)
    $null = $script:world.Deleted.Add($name)
    $script:world.Refs.Remove($name)
    return
  }
  if ($Method -eq 'POST') {
    $null = $script:world.Posts.Add([pscustomobject]@{ Path = $Path; Body = $Body })
    switch ($Path) {
      'git/trees' { return [pscustomobject]@{ sha = 'tree1' } }
      'git/commits' {
        $who = if ($script:world.Who) { $script:world.Who } else { $Body.author }
        return [pscustomobject]@{ sha = "commit$($script:world.Posts.Count)"; author = [pscustomobject] $who; committer = [pscustomobject] $who }
      }
      'git/refs' { $null = $script:world.Refs.Add($Body.ref); return [pscustomobject]@{ ref = $Body.ref } }
    }
  }
  switch -Regex ($Path) {
    '\Aactions/runs/77\z' { return $script:world.Run }
    '\Aactions/runs/(\d+)\z' { if ($script:world.Runs.ContainsKey($Matches[1])) { return $script:world.Runs[$Matches[1]] } else { throw 'HTTP 500' } }
    '\Aactions/runs/77/attempts/2/jobs' {
      # After a message is made, the plan says how each look at the job goes.
      if ($script:world.Refs.Count -and $script:world.JobPlan.Count -and $script:world.JobPlan.Dequeue() -eq 'fail') { throw 'HTTP 502' }
      return [pscustomobject]@{ jobs = $script:world.Jobs }
    }
    '\Aactions/runs/77/artifacts' { return [pscustomobject]@{ artifacts = $script:world.Artifacts } }
    '\Agit/matching-refs/(.+)\z' {
      $prefix = 'refs/' + $Matches[1]
      return @($script:world.Refs | Where-Object { $_.StartsWith($prefix) } | ForEach-Object { [pscustomobject]@{ ref = $_ } })
    }
  }
  throw "Unexpected call: $Path"
}

function Get-KeyFile([string] $RunId, [string] $Name) { return $script:world.File }
function Get-GitHubTime { $script:world.Time; $script:world.Time += $script:world.Step }
function Read-Answer([string] $Prompt) { if ($script:world.Answers.Count -eq 0) { throw 'No answer left.' }; return $script:world.Answers.Dequeue() }
function Read-Code { if ($script:world.Codes.Count -eq 0) { throw 'No code left.' }; return $script:world.Codes.Dequeue() }
function Write-Line([string] $Line) { $null = $script:world.Output.Add($Line) }
function Start-Sleep { param($Seconds) if ($script:world.JobPlan.Count) { return }; $script:world.Run.status = 'completed'; foreach ($job in $script:world.Jobs) { $job.status = 'completed' } }

# Runs the helper in this process and returns its reason, or nothing.
function Invoke-Case([string] $RunId = '77', [string[]] $Answers = @('yes', '1', 'no'), [string[]] $Codes = @('123456')) {
  foreach ($answer in $Answers) { $script:world.Answers.Enqueue($answer) }
  foreach ($code in $Codes) { $script:world.Codes.Enqueue($code) }
  try { Invoke-Helper -RunId $RunId; '' } catch { Get-Reason $_ }
}

function Get-Sent { return @($script:world.Posts | Where-Object { $_.Path -eq 'git/commits' }) }

function Open-Message($Post, [int] $Key = 1) {
  return [Text.Encoding]::UTF8.GetString($pairs[$Key - 1].Decrypt([Convert]::FromBase64String($Post.Body.message), [Security.Cryptography.RSAEncryptionPadding]::OaepSHA256))
}

function Assert-Nothing([string] $Reason, [string] $Expected, [string] $What) {
  Assert ($Reason -ceq $Expected) "${What}: reason '$Reason', expected '$Expected'."
  Assert (@(Get-Sent).Count -eq 0) "${What}: a message was sent."
}

# ---- a good run ----

New-World
$reason = Invoke-Case -Answers 'yes', '1', 'yes', '2', 'no' -Codes '123456', '654321'
Assert ($reason -ceq '') "A good run stopped: $reason"
$sent = @(Get-Sent)
Assert ($sent.Count -eq 2) 'Two codes did not give two messages.'
$parts = (Open-Message $sent[0]).Split("`n")
Assert (($parts[0..5] -join ' ') -ceq "signingcode 77 2 1 $random 123456" -and $parts.Count -eq 7) 'Message 1 is not as expected.'
Assert ([long] $parts[6] -eq ($now - ($now % 30) + 30)) 'Valid-until is not the end of the step of the code.'
$second = try { Open-Message $sent[1] 2 } catch { '' }
Assert ($second -and $second.Split("`n")[3] -ceq '2') 'The second code did not get the next number and the next key.'
$made = @($script:world.Posts | Where-Object { $_.Path -eq 'git/refs' } | ForEach-Object { $_.Body.ref })
Assert (($made -join ',') -ceq 'refs/signing/77-2-1,refs/signing/77-2-2') "Other references: $($made -join ',')"
foreach ($post in $sent) {
  Assert (@($post.Body.parents).Count -eq 0) 'The commit has a parent.'
  foreach ($person in $post.Body.author, $post.Body.committer) {
    Assert ($person.name -ceq 'signing channel' -and $person.email -ceq 'channel@signing.invalid') 'Another author or committer.'  }
}
$trees = @($script:world.Posts | Where-Object { $_.Path -eq 'git/trees' })
Assert (@($trees[0].Body.tree).Count -eq 1 -and $trees[0].Body.tree[0].path -ceq 'message.txt') 'The tree is not one small file.'
Assert ($trees[0].Body.tree[0].content -ceq "signing channel message`n") 'The file of the tree holds another text.'
Assert (($script:world.Deleted -join ',') -ceq 'refs/signing/77-2-1,refs/signing/77-2-2') 'The own references were not removed after the job.'
$output = $script:world.Output -join "`n"
Assert ($output -match $head) 'The commit of the run was not shown.'
Assert ($output -notmatch '123456|654321') 'A code was printed.'

# ---- the request that goes to gh ----

Assert ((ConvertTo-Json -InputObject (New-CommitRequest 'x' 'tree1') -Depth 6) -match '"parents":\s*\[\s*\]') 'The parents are not an empty list.'

# ---- refusals ----

New-World; Assert-Nothing (Invoke-Case -RunId '') 'run-id-missing' 'No run id'
New-World; Assert-Nothing (Invoke-Case -RunId '7a') 'run-id-missing' 'A run id that is no number'
New-World; $script:world.Run.path = '.github/workflows/ci.yml'; Assert-Nothing (Invoke-Case) 'wrong-workflow' 'Another workflow'
New-World; $script:world.Run.path = '.github/workflows/release.yml.bak'; Assert-Nothing (Invoke-Case) 'wrong-workflow' 'A longer name'
New-World; $script:world.Run.path = '.github/workflows/signed-preview.yml@refs/heads/main'
Assert ((Invoke-Case) -ceq '') 'The signed preview was refused.'
New-World; $script:world.Run.head_branch = 'feature'; Assert-Nothing (Invoke-Case) 'wrong-branch' 'Another branch'
New-World; $script:world.Run.head_repository.full_name = 'someone/ai-session-stats'; Assert-Nothing (Invoke-Case) 'wrong-branch' 'A fork'
New-World; $script:world.Jobs[1].status = 'queued'; Assert-Nothing (Invoke-Case) 'job-not-in-progress' 'A queued job'
New-World; $script:world.Jobs = @($script:world.Jobs[0]); $script:world.Jobs[0].status = 'in_progress'
Assert-Nothing (Invoke-Case) 'job-not-in-progress' 'Only the job signed'
New-World; $script:world.Artifacts += $script:world.Artifacts[0]; Assert-Nothing (Invoke-Case) 'keys-not-found' 'Two artifacts'
New-World; $script:world.Artifacts = @(); Assert-Nothing (Invoke-Case) 'keys-not-found' 'No artifact'
New-World; $script:world.Artifacts[0].name = 'signing-keys-1'; Assert-Nothing (Invoke-Case) 'keys-not-found' 'The artifact of an old attempt'
New-World; $script:world.Artifacts[0].created_at = '2026-01-02T02:59:59Z'; Assert-Nothing (Invoke-Case) 'keys-too-old' 'An older artifact'
foreach ($field in 'run', 'attempt', 'commit') {
  New-World; $script:world.File.$field = '1'; Assert-Nothing (Invoke-Case) 'keys-of-another-run' "A key file with another $field"
}
New-World; Assert-Nothing (Invoke-Case -Answers 'no') 'not-confirmed' 'No confirmation'
New-World; Assert-Nothing (Invoke-Case -Answers 'yes', '4') 'number-wrong' 'A number above 3'

# A newer attempt appears while the code is typed: nothing is sent.
New-World
function Read-Code { $script:world.Run.run_attempt = 3; return '123456' }
Assert-Nothing (Invoke-Case) 'old-attempt' 'A newer attempt'
function Read-Code { if ($script:world.Codes.Count -eq 0) { throw 'No code left.' }; return $script:world.Codes.Dequeue() }

# A number is used once, also by a helper that was started before.
New-World; $null = $script:world.Refs.Add('refs/signing/77-2-1')
$script:world.Runs['77'] = $script:world.Run
Assert-Nothing (Invoke-Case) 'number-used' 'A used number'
Assert ($script:world.Deleted.Count -eq 0) 'A reference of this attempt was removed while the job runs.'

# Too little time left: not sent, the next code is asked. Not six digits: asked again.
New-World; $script:world.Time = $now + 8; $script:world.Step = 7
$reason = Invoke-Case -Codes '111111', '12345', '222222', '333333', '444444'
Assert ($reason -ceq '') "Late codes stopped the helper: $reason"
foreach ($post in @(Get-Sent)) {
  $parts = (Open-Message $post).Split("`n")
  Assert ([long] $parts[6] % 30 -eq 0) 'Valid-until is not a step.'
}
Assert (@(Get-Sent).Count -eq 1) 'Not exactly one message was sent.'
Assert (($script:world.Output -join "`n") -match 'not sent') 'A late code was not reported.'

# Another identity is refused.
New-World; $script:world.Who = @{ name = 'Somebody'; email = 'somebody@example.com' }
Assert ((Invoke-Case) -ceq 'identity-differs') 'Another identity was accepted.'
Assert (@($script:world.Posts | Where-Object { $_.Path -eq 'git/refs' }).Count -eq 0) 'A reference was made anyway.'

# ---- looks that fail while the helper waits for the job to end ----

New-World
foreach ($look in @('fail') * 5 + 'ok' + @('fail') * 5) { $script:world.JobPlan.Enqueue($look) }
$reason = Invoke-Case
Assert ($reason -ceq '') "A few failed looks stopped the helper: $reason"
Assert (($script:world.Deleted -join ',') -ceq 'refs/signing/77-2-1') 'The reference was not removed after failed looks.'
New-World
foreach ($look in @('fail') * 20) { $script:world.JobPlan.Enqueue($look) }
Assert ((Invoke-Case) -ceq 'github-call-failed') 'Endless failed looks did not stop.'
Assert ($script:world.JobPlan.Count -eq 14) "Not six looks in a row: $($script:world.JobPlan.Count) left."
Assert ($script:world.Deleted.Count -eq 0) 'A reference was removed without knowing that the job ended.'

# ---- removal at the start ----

New-World
foreach ($name in '11-1-1', '12-1-1', '12-2-1', '13-1-1', '14-1-3') { $null = $script:world.Refs.Add("refs/signing/$name") }
$null = $script:world.Refs.Add('refs/signing/11-1-1-keep')
$null = $script:world.Refs.Add('refs/signing/other')
$script:world.Runs['11'] = [pscustomobject]@{ status = 'completed'; run_attempt = 1 }
$script:world.Runs['12'] = [pscustomobject]@{ status = 'in_progress'; run_attempt = 2 }
$script:world.Runs['13'] = [pscustomobject]@{ status = 'in_progress'; run_attempt = 1 }
$null = Remove-EndedMessages
Assert ((($script:world.Deleted | Sort-Object) -join ',') -ceq 'refs/signing/11-1-1,refs/signing/12-1-1') "Removed: $($script:world.Deleted -join ',')"

# ---- an agent session ----

# A child process with an environment of its own, because the tests themselves can run inside such a session.
function Invoke-Child([hashtable] $Set) {
  $start = New-Object System.Diagnostics.ProcessStartInfo
  $start.FileName = Join-Path $PSHOME 'powershell.exe'
  if (-not (Test-Path -LiteralPath $start.FileName)) { $start.FileName = Join-Path $PSHOME 'pwsh.exe' }
  $start.Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$helper`""
  $start.UseShellExecute = $false
  $start.RedirectStandardOutput = $true
  foreach ($name in $AgentVariables) { $start.EnvironmentVariables.Remove($name) }
  foreach ($name in $Set.Keys) { $start.EnvironmentVariables[$name] = $Set[$name] }
  $process = [Diagnostics.Process]::Start($start)
  $text = $process.StandardOutput.ReadToEnd()
  $process.WaitForExit()
  return "$($process.ExitCode) $($text.Trim())"
}

foreach ($name in $AgentVariables) {
  $answer = Invoke-Child @{ $name = '1' }
  Assert ($answer -ceq '1 reason: agent-session') "With ${name}: $answer"
}
# Without any, the first thing it misses is the run id.
$answer = Invoke-Child @{}
Assert ($answer -ceq '1 reason: run-id-missing') "Without an agent variable: $answer"
foreach ($pair in $pairs) { $pair.Dispose() }
Write-Host 'send-code tests passed.'
