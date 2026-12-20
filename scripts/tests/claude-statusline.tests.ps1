param(
    # Where the hook script is. Only the proof that the vectors can fail points this at a mutated copy.
    [string] $StatuslinePath,
    # The shared vectors. Only the proof that the vectors can fail points this at a flipped copy.
    [string] $VectorsPath
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$statusline = if ($StatuslinePath) { $StatuslinePath } else { Join-Path $root 'apps/backend/src/Web/claude-statusline.ps1' }
$vectorsFile = if ($VectorsPath) { $VectorsPath } else { Join-Path $PSScriptRoot 'fixtures/statusline-vectors.json' }
$dataRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('SessionInsights-statusline-test-' + [guid]::NewGuid().ToString('N'))
$allowancePath = Join-Path $dataRoot 'claude-allowance.json'
$sample = '{"rate_limits":{"seven_day":{"used_percentage":10,"resets_at":1795000000}}}'

function Assert([bool] $condition, [string] $message) {
    if (-not $condition) { throw $message }
}

function Invoke-Statusline {
    $output = $sample | & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $statusline 2>&1
    return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Output = ($output | Out-String) }
}

$previousDataRoot = $env:SessionInsights__DataRoot
try {
    $env:SessionInsights__DataRoot = $dataRoot

    $first = Invoke-Statusline
    Assert ($first.ExitCode -eq 0) "The first statusline run failed with exit code $($first.ExitCode): $($first.Output)"
    Assert (Test-Path -LiteralPath $allowancePath) 'The first statusline run did not write claude-allowance.json.'
    $firstSnapshot = Get-Content -LiteralPath $allowancePath -Raw | ConvertFrom-Json

    Start-Sleep -Milliseconds 50

    $second = Invoke-Statusline
    Assert ($second.ExitCode -eq 0) "The second statusline run failed with exit code $($second.ExitCode): $($second.Output)"
    $secondSnapshot = Get-Content -LiteralPath $allowancePath -Raw | ConvertFrom-Json
    Assert ($secondSnapshot.updatedAt -ne $firstSnapshot.updatedAt) 'The second statusline run did not rewrite claude-allowance.json.'
    Assert ($secondSnapshot.sevenDay.usedPercentage -eq 10) 'The second statusline run did not store the supplied allowance.'
    Assert (-not (Get-ChildItem -LiteralPath $dataRoot -Filter '*.tmp')) 'The statusline run left a temporary file behind.'

    # The shared vectors (scripts/tests/fixtures/statusline-vectors.json) pin what this script does today, quirks
    # included. The exe of #537 reads the same file; where it differs on purpose the vector says so in `exe`.
    $vectorFile = Get-Content -LiteralPath $vectorsFile -Raw | ConvertFrom-Json
    $changeIds = @($vectorFile.changes | ForEach-Object { $_.id })
    $vectors = @($vectorFile.vectors)
    Assert ($vectors.Count -gt 0) 'The vectors file holds no vectors.'
    Assert (@($vectors | ForEach-Object { $_.name } | Sort-Object -Unique).Count -eq $vectors.Count) 'Two vectors share a name.'
    foreach ($v in $vectors) {
        Assert ($v.tag -eq 'parity' -or $v.tag -eq 'deliberate') "Vector '$($v.name)' has no parity or deliberate tag."
        if ($v.tag -eq 'deliberate') {
            Assert ($changeIds -contains $v.change) "Vector '$($v.name)' is a deliberate change without a known change id."
        }
        if ($v.PSObject.Properties.Name -contains 'exe') {
            Assert ($v.tag -eq 'deliberate') "Vector '$($v.name)' has exe overrides but is not tagged deliberate."
            foreach ($key in $v.exe.PSObject.Properties.Name) {
                Assert (@('expect', 'fiveHour', 'sevenDay', 'stderr') -contains $key) "Vector '$($v.name)' has an unknown exe override '$key'."
            }
        }
    }
    foreach ($change in $vectorFile.changes) {
        if ($change.vectors -ne 'none') {
            Assert (@($vectors | Where-Object { $_.change -eq $change.id }).Count -gt 0) "Change '$($change.id)' has no vector."
        }
    }

    $sentinel = '{"updatedAt":"2000-01-01T00:00:00.0000000+00:00","fiveHour":null,"sevenDay":null}'
    $limitPattern = '(null|\{"usedPercentage":[^,}]+,"resetsAt":(?:null|"[^"]*")\})'
    $filePattern = '^\{"updatedAt":"([^"]+)","fiveHour":' + $limitPattern + ',"sevenDay":' + $limitPattern + '\}$'
    $isoPattern = '^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{7}[+-]\d\d:\d\d$'

    function ConvertTo-LimitText($limit) {
        if ($null -eq $limit) { return 'null' }
        $resets = 'null'
        if ($limit.PSObject.Properties.Name -contains 'resetsAtLocal') {
            $local = [DateTime]::ParseExact($limit.resetsAtLocal, 'yyyy-MM-ddTHH:mm:ss', [Globalization.CultureInfo]::InvariantCulture)
            $resets = '"' + ([DateTimeOffset]$local).ToUniversalTime().ToString('O') + '"'
        } elseif ($limit.PSObject.Properties.Name -contains 'resetsAt' -and $null -ne $limit.resetsAt) {
            $resets = '"' + $limit.resetsAt + '"'
        }
        $percentage = ([double]$limit.usedPercentage).ToString('R', [Globalization.CultureInfo]::InvariantCulture)
        return '{"usedPercentage":' + $percentage + ',"resetsAt":' + $resets + '}'
    }

    function Invoke-Vector($vector) {
        $vectorRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('SessionInsights-statusline-vector-' + [guid]::NewGuid().ToString('N'))
        [System.IO.Directory]::CreateDirectory($vectorRoot) | Out-Null
        $file = Join-Path $vectorRoot 'claude-allowance.json'
        [System.IO.File]::WriteAllText($file, $sentinel, [System.Text.UTF8Encoding]::new($false))
        try {
            $text = [string]$vector.input
            if ($vector.PSObject.Properties.Name -contains 'padSpaces') {
                $text = $text.Substring(0, 1) + (' ' * [int]$vector.padSpaces) + $text.Substring(1)
            }
            $psi = [System.Diagnostics.ProcessStartInfo]::new('powershell.exe')
            $arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + $statusline + '"'
            if ($vector.PSObject.Properties.Name -contains 'args') {
                foreach ($argument in $vector.args) { $arguments += ' ' + $argument }
            }
            $psi.Arguments = $arguments
            $psi.UseShellExecute = $false
            $psi.RedirectStandardInput = $true
            $psi.RedirectStandardOutput = $true
            $psi.RedirectStandardError = $true
            $psi.EnvironmentVariables['SessionInsights__DataRoot'] = $vectorRoot
            $process = [System.Diagnostics.Process]::Start($psi)
            $bytes = [System.Text.UTF8Encoding]::new($false).GetBytes($text)
            $process.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
            $process.StandardInput.Close()
            $standardOutput = $process.StandardOutput.ReadToEnd()
            $standardError = $process.StandardError.ReadToEnd()
            $process.WaitForExit()
            return [pscustomobject]@{
                ExitCode = $process.ExitCode
                Stdout = $standardOutput
                Stderr = $standardError
                FileText = [System.IO.File]::ReadAllText($file)
                Temporary = @(Get-ChildItem -LiteralPath $vectorRoot -Filter '*.tmp')
            }
        } finally {
            Remove-Item -LiteralPath $vectorRoot -Recurse -Force
        }
    }

    foreach ($v in $vectors) {
        $run = Invoke-Vector $v
        $label = "Vector '$($v.name)'"
        Assert ($run.Stdout.Length -eq 0) "$label wrote to stdout."
        Assert ($run.Temporary.Count -eq 0) "$label left a temporary file behind."
        if ($v.expect -eq 'refuse') {
            Assert ($run.ExitCode -ne 0) "$label should be refused but exited with 0."
            Assert ($run.FileText -ceq $sentinel) "$label was refused but changed claude-allowance.json."
        } else {
            Assert ($run.ExitCode -eq 0) "$label should be written but exited with $($run.ExitCode): $($run.Stderr)"
            Assert ($run.Stderr.Length -eq 0) "$label wrote to stderr."
            $match = [regex]::Match($run.FileText, $filePattern)
            Assert $match.Success "$label wrote a file of the wrong shape: $($run.FileText)"
            Assert ($match.Groups[1].Value -match $isoPattern) "$label wrote updatedAt '$($match.Groups[1].Value)', which is not an ISO time."
            $updated = [DateTimeOffset]::Parse($match.Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture)
            Assert ([Math]::Abs(([DateTimeOffset]::UtcNow - $updated).TotalMinutes) -lt 5) "$label wrote a stale updatedAt."
            foreach ($pair in @(@('fiveHour', $match.Groups[2].Value), @('sevenDay', $match.Groups[3].Value))) {
                $expected = $v.($pair[0])
                $actual = $pair[1]
                if ($null -ne $expected -and $expected.PSObject.Properties.Name -contains 'resetsAt' -and $expected.resetsAt -eq 'culture') {
                    # The outcome depends on the current culture: null, or an ISO time.
                    Assert ($actual -match '^\{"usedPercentage":[^,}]+,"resetsAt":(null|"\d{4}-\d\d-\d\dT[^"]+")\}$') "$label wrote $($pair[0]) '$actual'."
                } else {
                    Assert ($actual -ceq (ConvertTo-LimitText $expected)) "$label wrote $($pair[0]) '$actual' but expected '$(ConvertTo-LimitText $expected)'."
                }
            }
            foreach ($forbidden in @($v.mustNotContain)) {
                if ($forbidden) { Assert (-not $run.FileText.Contains($forbidden)) "$label wrote '$forbidden' to the file." }
            }
        }
        if ($v.stderr -eq 'nonempty') {
            Assert ($run.Stderr.Length -gt 0) "$label should write an error record to stderr."
        }
    }
    Write-Host "Claude statusline vectors passed ($($vectors.Count) vectors, $(@($vectors | Where-Object { $_.tag -eq 'deliberate' }).Count) deliberate)."
} finally {
    $env:SessionInsights__DataRoot = $previousDataRoot
    if (Test-Path -LiteralPath $dataRoot) { Remove-Item -LiteralPath $dataRoot -Recurse -Force }
}

Write-Host 'Claude statusline tests passed.'
