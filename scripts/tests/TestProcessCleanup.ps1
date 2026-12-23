# Dot-source this in a script test that starts a `ping -n N <address>` stand-in (#699).
# A stand-in .cmd file that sleeps with ping, abandoned or killed at a timeout, leaves its ping child running (a killed
# cmd.exe does not stop it). On a CI runner such an orphan, and its console host, make the job's post step fail. A test
# that starts one writes $MockPingAddress into the stand-in, stops the pings that use it in a finally block, and asserts
# that none remain.
# The address is a random loopback address of this run (127.a.b.c answers like 127.0.0.1), so the functions below match
# only the pings this run started: a ping of another process, of another test run at the same time, or of the product
# (which sleeps with `ping 127.0.0.1`) is never touched. On a system that is not Windows the stand-ins use sleep and
# these functions find nothing.
# From a GUID, not System.Random: scripts started in the same millisecond would get the same seed and the same address.
$mockPingBytes = [guid]::NewGuid().ToByteArray()
$global:MockPingAddress = '127.{0}.{1}.{2}' -f (2 + $mockPingBytes[0] % 252), (2 + $mockPingBytes[1] % 252), (2 + $mockPingBytes[2] % 252)

# The ping processes of this run. The module-qualified name keeps a test that replaces Get-CimInstance with a stub from
# hiding the real processes; a failing query throws, so a check never passes because it could not look.
function Get-MockPing {
    if ($env:OS -ne 'Windows_NT') { return @() }
    $needle = '* ' + $global:MockPingAddress + '*'
    return @(
        CimCmdlets\Get-CimInstance -ClassName Win32_Process -Filter "Name = 'ping.exe'" -ErrorAction Stop |
            Where-Object { $_.CommandLine -like $needle } |
            # A process that has ended can stay in the WMI list while another process still holds a handle to it.
            Where-Object { $live = Get-Process -Id $_.ProcessId -ErrorAction SilentlyContinue; $live -and -not $live.HasExited }
    )
}

# Stops every ping of this run and returns how many it stopped, so a test can assert that its stand-in really started one.
function Stop-MockPing {
    $found = @(Get-MockPing)
    foreach ($process in $found) {
        # Stop-Process returns before the process is gone; wait, or an assertion right after still sees it.
        $handle = Get-Process -Id $process.ProcessId -ErrorAction SilentlyContinue
        if ($handle) { Stop-Process -Id $process.ProcessId -Force -ErrorAction SilentlyContinue; $null = $handle.WaitForExit(5000) }
    }
    return $found.Count
}

# Throws when a ping of this run is still running.
function Assert-NoMockPing([string] $context) {
    $left = @(Get-MockPing)
    if ($left.Count -gt 0) { throw "$context left $($left.Count) mock ping process(es) running; the test must stop what it starts." }
}
