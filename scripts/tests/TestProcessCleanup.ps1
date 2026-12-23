# Dot-source this in a script test that starts a `ping -n N 127.0.0.1` stand-in (#699).
# A stand-in .cmd file that sleeps with ping, abandoned or killed at a timeout, leaves its ping child running (a killed
# cmd.exe does not stop it). On a CI runner such an orphan, and its console host, make the job's post step fail. A test
# that starts one records the pings before, stops the new ones in a finally block, and asserts that none remain.
# On a system that is not Windows the stand-ins use sleep and these functions find nothing.

# The ping processes that sleep on the loopback address, as "id|start time" keys. The module-qualified name keeps a test
# that replaces Get-CimInstance with a stub from hiding the real processes.
function Get-MockPingKey {
    if ($env:OS -ne 'Windows_NT') { return @() }
    return @(
        CimCmdlets\Get-CimInstance -ClassName Win32_Process -Filter "Name = 'ping.exe'" -ErrorAction SilentlyContinue |
            Where-Object { $_.CommandLine -like '*127.0.0.1*' } |
            ForEach-Object { '{0}|{1:o}' -f $_.ProcessId, $_.CreationDate }
    )
}

# Run before the stand-in starts; pass the result to the two functions below.
function Get-MockPingBaseline {
    return , @(Get-MockPingKey)
}

# Stops every mock ping that started after the baseline.
function Stop-MockPing([object[]] $baseline) {
    foreach ($key in @(Get-MockPingKey)) {
        if ($baseline -contains $key) { continue }
        Stop-Process -Id ([int] ($key -split '\|')[0]) -Force -ErrorAction SilentlyContinue
    }
}

# Throws when a mock ping that started after the baseline is still running.
function Assert-NoMockPing([object[]] $baseline, [string] $context) {
    $left = @(Get-MockPingKey | Where-Object { $baseline -notcontains $_ })
    if ($left.Count -gt 0) { throw "$context left $($left.Count) mock ping process(es) running; the test must stop what it starts." }
}
