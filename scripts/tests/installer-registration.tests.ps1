<#
.SYNOPSIS
  Tests what Setup (scripts/installer/SessionInsights.iss) registers for the toast channel and what the uninstaller removes.
.DESCRIPTION
  Plain script with a local Assert, like the other PowerShell tests here. It reads the Setup script as text (no Inno Setup is
  run, so this needs no installer tooling) and pins: the per-user session-insights: handler and its display name, the
  application id on the Start menu shortcut, the uninstall order (toasts cleared before anything is deleted), the one
  per-application notification settings key that is removed, and the read-only check for a handler another program owns.
  The one registry write is a throwaway key that the test removes: the handler command that Setup writes is read back
  through the tray's own registration check, so the two cannot drift apart.
#>
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'use-windows-powershell-modules.ps1')

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$issPath = Join-Path $root 'scripts/installer/SessionInsights.iss'
$trayPath = Join-Path $root 'scripts/tray.ps1'
$script:failures = New-Object System.Collections.Generic.List[string]

function Assert-That([bool] $Condition, [string] $Message) {
    if (-not $Condition) {
        $script:failures.Add($Message)
        Write-Host "FAIL: $Message"
    }
}

$iss = Get-Content -LiteralPath $issPath -Raw

# The lines of one section without blank lines and comments, or an empty list.
function Get-IssSectionLines([string] $Name, [string] $Comment = ';') {
    $match = [regex]::Match($iss, "(?ms)^\[$Name\][ \t]*\r?\n(.*?)(?=^\[\w+\][ \t]*\r?$|\z)")
    if (-not $match.Success) { return @() }
    return @($match.Groups[1].Value -split '\r?\n' | Where-Object { $_.Trim() -and -not $_.TrimStart().StartsWith($Comment) })
}

# One entry line as a table: Name: value pairs, quoted values unquoted ("" inside a value is one quote).
function ConvertFrom-IssEntry([string] $Line) {
    $entry = @{}
    foreach ($pair in [regex]::Matches($Line, '(?<k>[A-Za-z]+):\s*(?<v>"(?:[^"]|"")*"|[^;"]*)')) {
        $value = $pair.Groups['v'].Value.Trim()
        if ($value.StartsWith('"') -and $value.EndsWith('"') -and $value.Length -ge 2) {
            $value = $value.Substring(1, $value.Length - 2).Replace('""', '"')
        }
        $entry[$pair.Groups['k'].Value] = $value
    }
    return $entry
}

$setupLines = Get-IssSectionLines 'Setup'
$registryEntries = @(Get-IssSectionLines 'Registry' | ForEach-Object { ConvertFrom-IssEntry $_ })
$iconEntries = @(Get-IssSectionLines 'Icons' | ForEach-Object { ConvertFrom-IssEntry $_ })
$uninstallRunEntries = @(Get-IssSectionLines 'UninstallRun' | ForEach-Object { ConvertFrom-IssEntry $_ })
$runLines = @(Get-IssSectionLines 'Run')
$codeLines = Get-IssSectionLines 'Code' '//'
$code = $codeLines -join "`n"

# --- Per user, no administrator ---------------------------------------------------------------------------------------
Assert-That ($setupLines -contains 'PrivilegesRequired=lowest') 'Setup must stay per user (PrivilegesRequired=lowest).'
Assert-That (-not ($setupLines | Where-Object { $_ -match 'PrivilegesRequiredOverridesAllowed|PrivilegesRequired=admin|PrivilegesRequired=poweruser' })) 'Setup must not offer or require administrator rights: Root: HKA would then be HKLM.'

# --- The registry: exactly the handler, its display name and nothing else ------------------------------------------------
$command = '"{app}\SessionInsights.Open.exe" "%1"'
$expected = @(
    @{ Subkey = 'Software\Classes\session-insights'; ValueName = ''; ValueData = 'URL:Session Insights' },
    @{ Subkey = 'Software\Classes\session-insights'; ValueName = 'URL Protocol'; ValueData = '' },
    @{ Subkey = 'Software\Classes\session-insights\shell\open\command'; ValueName = ''; ValueData = $command },
    @{ Subkey = 'Software\Classes\Applications\SessionInsights.Open.exe'; ValueName = 'FriendlyAppName'; ValueData = 'Session Insights' }
)
Assert-That ($registryEntries.Count -eq $expected.Count) "Setup must write exactly $($expected.Count) registry values (the handler, its URL Protocol marker, its command and the display name); found $($registryEntries.Count)."
foreach ($want in $expected) {
    $found = @($registryEntries | Where-Object { $_.Subkey -ceq $want.Subkey -and $_.ValueName -ceq $want.ValueName })
    Assert-That ($found.Count -eq 1) "Setup must write exactly one value '$($want.ValueName)' under $($want.Subkey)."
    if ($found.Count -eq 1) {
        Assert-That ($found[0].ValueType -ceq 'string') "The value '$($want.ValueName)' under $($want.Subkey) must be a string."
        Assert-That ($found[0].ValueData -ceq $want.ValueData) "The value '$($want.ValueName)' under $($want.Subkey) is not '$($want.ValueData)'."
    }
}
foreach ($entry in $registryEntries) {
    Assert-That ($entry.Root -ceq 'HKA') "Registry entry under $($entry.Subkey) must use Root: HKA (HKCU for a per-user Setup); it uses '$($entry.Root)'."
    Assert-That (@($entry.Flags -split '\s+') -contains 'uninsdeletekey') "Registry entry under $($entry.Subkey) must carry uninsdeletekey so uninstall removes the key."
    Assert-That ($entry.Subkey -cmatch '^Software\\Classes\\(session-insights(\\shell\\open\\command)?|Applications\\SessionInsights\.Open\.exe)$') "Registry entry under $($entry.Subkey) is outside the allowed set (the handler key, its command key and the display name key)."
}
# Only the display name is written under Applications\<exe>: S1 showed FriendlyAppName alone names the handler.
Assert-That (@($registryEntries | Where-Object { $_.Subkey -like 'Software\Classes\Applications\*' }).Count -eq 1) 'Only FriendlyAppName may be written under Applications\SessionInsights.Open.exe.'
Assert-That (-not ($runLines + (Get-IssSectionLines 'UninstallRun') | Where-Object { $_ -match '(?i)\breg(\.exe)?\s+(add|delete|import)|New-Item|Set-ItemProperty|Remove-Item\s+-?.*HK' })) 'No [Run] or [UninstallRun] line may write the registry on its own.'

# The command Setup writes is the one the tray's registration check accepts, byte for byte in shape.
$tokens = $null
$errors = $null
$trayAst = [System.Management.Automation.Language.Parser]::ParseFile($trayPath, [ref] $tokens, [ref] $errors)
$checkFunctions = @($trayAst.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and @('Get-ProtocolCommandValue', 'Test-NotificationRegistration') -contains $n.Name }, $true))
Assert-That ($checkFunctions.Count -eq 2) 'The tray must define Get-ProtocolCommandValue and Test-NotificationRegistration.'
if ($checkFunctions.Count -eq 2) {
    . ([scriptblock]::Create(($checkFunctions | ForEach-Object { $_.Extent.Text }) -join "`n"))
    $registryRoot = 'Software\SessionInsightsSetupTest-' + [guid]::NewGuid().ToString('N')
    try {
        $appFolder = Join-Path ([System.IO.Path]::GetTempPath()) 'setup-registration-test-app'
        $commandKey = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey("$registryRoot\Classes\session-insights\shell\open\command")
        try { $commandKey.SetValue('', $command.Replace('{app}', $appFolder)) } finally { $commandKey.Close() }
        Assert-That (Test-NotificationRegistration -AppFolder $appFolder -ClassesKey "$registryRoot\Classes") 'The command Setup writes is not accepted by the tray''s Test-NotificationRegistration.'
    } finally {
        [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($registryRoot, $false)
    }
}

# --- The shortcut carries the application id the tray shows toasts for --------------------------------------------------
$aumid = [regex]::Match((Get-Content -LiteralPath $trayPath -Raw), '(?m)^\$script:toastAumid = ''([^'']+)''').Groups[1].Value
Assert-That ($aumid -ceq 'SessionInsights.Desktop') 'The tray''s toast application id must be SessionInsights.Desktop.'
Assert-That ($iconEntries.Count -eq 1) 'Setup must create exactly one shortcut.'
if ($iconEntries.Count -eq 1) {
    Assert-That ($iconEntries[0].AppUserModelID -ceq $aumid) "The Start menu shortcut must carry AppUserModelID: $aumid, the id the tray shows toasts for."
    # The new Setup registers the executable directly (ADR-0028): no PowerShell, no execution policy bypass, no working folder.
    Assert-That ($iconEntries[0].Filename -ceq '{app}\SessionInsights.exe') 'The Start menu shortcut must run {app}\SessionInsights.exe directly.'
    Assert-That (-not $iconEntries[0].ContainsKey('Parameters') -and -not $iconEntries[0].ContainsKey('WorkingDir')) 'The Start menu shortcut passes no parameters and sets no working folder (a working folder inside {app} blocks the updater).'
}
Assert-That ($runLines.Count -eq 1 -and $runLines[0] -match '^Filename: "\{app\}\\SessionInsights\.exe"; ' -and $runLines[0] -notmatch 'Parameters|powershell|ExecutionPolicy') 'The post-install run must start {app}\SessionInsights.exe directly, with no parameters and no PowerShell.'
Assert-That ($runLines.Count -eq 1 -and $runLines[0] -match 'Flags: postinstall skipifsilent nowait') 'The post-install run must keep its flags: postinstall skipifsilent nowait.'

# --- Uninstall: the toasts are cleared first, in the pinned form, and a failure never stops the uninstall -------------
$clear = @($uninstallRunEntries | Where-Object { $_.Parameters -match 'ClearNotifications' })
Assert-That ($clear.Count -eq 1) 'The uninstaller must clear the application''s toasts in exactly one [UninstallRun] entry.'
if ($clear.Count -eq 1) {
    Assert-That ($clear[0].Filename -ceq '{sys}\WindowsPowerShell\v1.0\powershell.exe') 'The toast clearing must run the system Windows PowerShell.'
    Assert-That ($clear[0].Parameters -ceq '-NoProfile -ExecutionPolicy Bypass -File "{app}\tray.ps1" -ClearNotifications') 'The toast clearing must be exactly: -NoProfile -ExecutionPolicy Bypass -File "{app}\tray.ps1" -ClearNotifications.'
    $clearFlags = @($clear[0].Flags -split '\s+')
    Assert-That ($clearFlags -contains 'runhidden' -and $clearFlags -contains 'waituntilterminated') 'The toast clearing must run hidden and be waited for, so it ends before files are deleted.'
    Assert-That ($clearFlags -notcontains 'shellexec') 'The toast clearing must not go through the shell.'
    Assert-That (-not [string]::IsNullOrEmpty($clear[0].RunOnceId)) 'The toast clearing needs a RunOnceId.'
}
Assert-That (@($uninstallRunEntries | Where-Object { $_.Parameters -match 'uninstall-task\.ps1' }).Count -eq 1) 'The uninstall-task.ps1 entry must stay (and must not get a clearing switch: the uninstaller calls tray.ps1 directly).'
Assert-That (@($uninstallRunEntries | Where-Object { $_.Parameters -match 'uninstall-task\.ps1' -and $_.Parameters -match 'ClearNotifications' }).Count -eq 0) 'uninstall-task.ps1 must not be given -ClearNotifications.'
# The data folder and the files go after [UninstallRun] (Setup runs those entries first), so the clearing is never after them.
Assert-That ($code -notmatch 'ClearNotifications') 'The toast clearing must not be in [Code]: no install step (an install over an existing one keeps its toasts) and no step beside the deletions may pass -ClearNotifications.'

# --- Uninstall removes the one per-application notification settings key Windows keeps, and only that -------------
$deleteCalls = @([regex]::Matches($code, 'RegDelete\w*\s*\(([^;]*)\)\s*;'))
Assert-That ($deleteCalls.Count -eq 1) "[Code] must delete exactly one registry key at uninstall; found $($deleteCalls.Count) registry delete calls."
if ($deleteCalls.Count -eq 1) {
    Assert-That ($deleteCalls[0].Value -ceq "RegDeleteKeyIncludingSubkeys(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\SessionInsights.Desktop');") 'The notification settings key delete must name exactly HKCU\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\SessionInsights.Desktop, with no parent and no variable.'
}
$step = [regex]::Match($code, '(?ms)^procedure CurUninstallStepChanged.*?^end;').Value
$deleteAt = $step.IndexOf('RegDeleteKeyIncludingSubkeys')
$dataFolderAt = $step.IndexOf('rd /s /q')
Assert-That ($step -match 'usPostUninstall') 'The uninstall clean-up must stay in the usPostUninstall step.'
Assert-That ($deleteAt -ge 0 -and $dataFolderAt -ge 0 -and $deleteAt -lt $dataFolderAt) 'The settings key must be deleted in the uninstall step before the data folder removal is started.'
Assert-That ($code -notmatch 'RegWrite|RegCreate') 'Setup code must not write the registry (the [Registry] section does).'

# --- A handler another program owns: reported, never changed here -------------------------------------------------------
$foreignCheck = [regex]::Match($code, '(?ms)^function IsForeignScheme\b.*?^end;').Value
$warning = [regex]::Match($code, '(?ms)^procedure WarnAboutForeignScheme\b.*?^end;').Value
Assert-That ($foreignCheck.Length -gt 0 -and $warning.Length -gt 0) 'Setup must have IsForeignScheme and WarnAboutForeignScheme.'
Assert-That ($foreignCheck -match 'RegKeyExists' -and $foreignCheck -match 'RegQueryStringValue') 'The foreign handler check must read the key and its command.'
Assert-That ($foreignCheck -notmatch 'Reg(Write|Delete|Create)|Exec\s*\(|SaveStringToFile|DeleteFile') 'The foreign handler check must be read only.'
Assert-That ($warning -notmatch 'Reg(Write|Delete|Create)|Exec\s*\(|SaveStringToFile|DeleteFile') 'The foreign handler warning must be read only.'
Assert-That ($warning -match 'IsForeignScheme\(HKEY_CURRENT_USER\)' -and $warning -match 'IsForeignScheme\(HKEY_LOCAL_MACHINE\)') 'The warning must look at both HKCU and HKLM.'
Assert-That ($warning -match 'SuppressibleMsgBox' -and $warning -match '\bLog\(') 'The warning must tell the user and also write the log (a silent install shows no box).'
$ownCommand = [regex]::Match($code, '(?ms)^function ExpectedSchemeCommand\b.*?^end;').Value
Assert-That ($ownCommand.Contains("Result := '""' + ExpandConstant('{app}') + '\SessionInsights.Open.exe"" ""%1""';")) 'Our own command (exactly "<app>\SessionInsights.Open.exe" "%1") must be what the foreign check compares with.'
Assert-That ($foreignCheck -match 'CompareText\(\w+, ExpectedSchemeCommand\)') 'The foreign handler check must treat our own command (compared without regard to case) as not foreign.'
$prepare = [regex]::Match($code, '(?ms)^function PrepareToInstall\b.*?^end;').Value
Assert-That ($prepare -match 'WarnAboutForeignScheme') 'PrepareToInstall must warn before the registry entries are written.'
Assert-That ($prepare.IndexOf('WarnAboutForeignScheme') -lt $prepare.IndexOf('RunScript')) 'The warning must come before Setup stops the running app.'
# HKLM and other roots are only ever read, only in the warning; HKCU is written by [Registry] and by the one delete above.
$outsideWarning = if ($warning.Length -gt 0) { $code.Replace($warning, '') } else { $code }
Assert-That ($outsideWarning -notmatch 'HKEY_LOCAL_MACHINE|HKLM|HKEY_CLASSES_ROOT|HKCR|HKEY_USERS|HKU\b') 'HKLM, HKCR and HKU may be named only inside the read-only warning.'

if ($script:failures.Count -gt 0) {
    Write-Host "Installer registration tests failed: $($script:failures.Count) assertion(s)."
    exit 1
}

Write-Host 'Installer registration tests passed.'
