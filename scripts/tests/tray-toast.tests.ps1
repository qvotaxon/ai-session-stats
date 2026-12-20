<#
.SYNOPSIS
  Tests the tray's toast pieces that show nothing: the toast XML built through the DOM, the Tag and Group, the registration
  check, the Windows state and the status file the tray writes for the dashboard.
.DESCRIPTION
  Windows PowerShell 5.1 only (the edition is asserted). The functions are taken from scripts/tray.ps1 by AST, so the tray
  itself (a WinForms script that cannot be dot-sourced) is not run. Nothing real is shown, removed or cleared: the three
  Windows calls (show, remove, clear) are replaced by recording stubs, and the decisions around them are tested for real.
  The one real run of tray.ps1 is a copy with a throwaway application id, started with -ClearNotifications. Everything
  stays on this machine: the data folder and the registry key are throwaway ones that the test removes, and the launch links
  are compared with the shared vectors file of the launcher executable. Assertion messages never carry a token or an address.
#>
$ErrorActionPreference = 'Stop'

if ($PSVersionTable.PSEdition -ne 'Desktop') {
    Write-Host 'Tray toast tests need Windows PowerShell 5.1 (Desktop edition).'
    exit 1
}

$scriptsRoot = Split-Path -Parent $PSScriptRoot
$repoRoot = Split-Path -Parent $scriptsRoot
$trayPath = Join-Path $scriptsRoot 'tray.ps1'
$vectorsPath = Join-Path $PSScriptRoot 'fixtures\launcher-vectors.json'
$readerPath = Join-Path $repoRoot 'apps\backend\src\Infrastructure\Notifications\WindowsNotificationStateFileReader.cs'
$script:failures = New-Object System.Collections.Generic.List[string]
$script:assertionCount = 0

function Assert-That([bool] $Condition, [string] $Message) {
    $script:assertionCount++
    if (-not $Condition) {
        $script:failures.Add($Message)
        Write-Host "FAIL: $Message"
    }
}

function Read-ScriptAst([string] $Path) {
    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($Path, [ref] $tokens, [ref] $errors)
    if ($errors -and $errors.Count -gt 0) { throw "Could not parse $(Split-Path -Leaf $Path)." }
    return $ast
}

function Find-Nodes($Ast, [scriptblock] $Predicate) {
    $filter = [Func[System.Management.Automation.Language.Ast, bool]] { param($node) & $Predicate $node }
    return @($Ast.FindAll($filter, $true))
}

# --- The real functions, from tray.ps1 ---
$trayAst = Read-ScriptAst $trayPath
$script:functionNames = @(
    'ConvertTo-DashboardRoute', 'New-ToastXml', 'Get-ToastIdentity', 'Get-NotificationDataRoot', 'Get-ProtocolCommandValue',
    'Test-NotificationRegistration', 'ConvertTo-WindowsStateName', 'Get-WindowsNotificationState', 'Write-NotificationStateFile',
    'Test-StatusWriteDue', 'Update-NotificationStatus', 'New-ToastNotification', 'Invoke-ToastShow', 'Invoke-ToastRemove',
    'Invoke-ToastClear', 'Get-ToastPlan', 'Update-Toasts', 'New-TestToastXml', 'Invoke-TestNotification', 'Get-TestItemVisibility',
    'Test-SourceInstallMarker')
$script:functionAsts = @{}
foreach ($functionName in $script:functionNames) {
    $found = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq $functionName })
    Assert-That ($found.Count -eq 1) "tray.ps1 defines $functionName exactly once"
    if ($found.Count -eq 1) { $script:functionAsts[$functionName] = $found[0] }
}
if ($script:failures.Count -gt 0) {
    Write-Host "Tray toast tests failed: $($script:failures.Count) assertion(s)."
    exit 1
}
foreach ($functionName in $script:functionNames) {
    . ([scriptblock]::Create($script:functionAsts[$functionName].Extent.Text))
}
$script:statusLastState = $null
$script:statusLastAttempt = [DateTime]::MinValue
$script:toastAumid = 'SessionInsights.Desktop'
$script:toastShown = @{}
$script:toastLastEnabled = $null

# --- Made-up inputs ---
$script:idOne = '3f2b8f0e-1c2d-4e5f-8a9b-0c1d2e3f4a5b'
$script:idTwo = '7A1B2C3D-4E5F-4A6B-8C7D-9E0F1A2B3C4D'
$script:fixedText = 'Open Session Insights to see why.'

function New-TestEntry([string] $Label = 'my-project', [string] $Page = 'sessions', [string] $Source = 'claude', [string] $Kind = 'session-waiting', [string] $Id = $script:idOne) {
    return [pscustomobject]@{ Id = $Id; Kind = $Kind; Label = $Label; Source = $Source; Page = $Page }
}

# The toast document read back as ordinary System.Xml, or $null when it is not well-formed.
function ConvertTo-SystemXml($ToastXml) {
    try {
        $document = New-Object System.Xml.XmlDocument
        $document.LoadXml($ToastXml.GetXml())
        return $document
    } catch {
        return $null
    }
}

# --- Part 1: the toast XML ---
$hostileLabels = [ordered]@{
    'metacharacters and quotes'      = 'Fish & <Chips> "double" ''single'''
    'entities'                       = 'a&amp;b &#60;script&#62; &lt;/text&gt; &#x26;'
    'cdata markers'                  = ']]> <![CDATA[x]]> <!-- c -->'
    'a closing tag and a new element' = '</text><text>injected</text></binding><toast launch="e:x">'
    'an attribute break-out'         = '" launch="session-insights:open?page=settings" x="'
    'a processing instruction'       = '<?xml version="1.0"?><?pi x?>'
    'only metacharacters, 64 long'   = ('&<>"''' * 13).Substring(0, 64)
    'non-ASCII'                      = 'Caf' + [char]0xE9 + ' ' + [char]0x2713 + ' ' + [char]0x65E5 + [char]0x672C
    'edge spaces'                    = '  padded  '
    'the empty label'                = ''
}
$pageForms = [ordered]@{
    'sessions'        = 'sessions'
    'settings'        = 'settings'
    'changelog'       = 'changelog'
    'session, lower'  = "session/$($script:idOne)"
    'session, upper'  = "session/$($script:idTwo)"
}

foreach ($caseName in $hostileLabels.Keys) {
    $label = $hostileLabels[$caseName]
    $xml = New-ToastXml (New-TestEntry -Label $label)
    Assert-That ($null -ne $xml) "toast XML is built for the label case: $caseName"
    if ($null -eq $xml) { continue }
    $parsed = ConvertTo-SystemXml $xml
    Assert-That ($null -ne $parsed) "toast XML is well-formed for the label case: $caseName"
    if ($null -eq $parsed) { continue }
    $elementNames = @($parsed.SelectNodes('//*') | ForEach-Object { $_.Name })
    Assert-That (($elementNames -join ',') -ceq 'toast,visual,binding,text,text,text') "the label never becomes markup, the document has exactly toast, visual, binding and three text elements: $caseName"
    $texts = @($parsed.SelectNodes('//text'))
    Assert-That ($texts.Count -eq 3 -and $texts[0].InnerText -ceq $label) "the first text node equals the label as plain text: $caseName"
    Assert-That ($parsed.DocumentElement.Attributes.Count -eq 2 -and $parsed.DocumentElement.GetAttribute('launch') -ceq 'session-insights:open?page=sessions' -and $parsed.DocumentElement.GetAttribute('activationType') -ceq 'protocol') "the label cannot change the toast's attributes: $caseName"
    if ($label.Contains('<')) {
        Assert-That (-not $xml.GetXml().Contains($label)) "the raw label with markup characters is not in the document text unescaped: $caseName"
    }
    $notification = $null
    try { $notification = [Windows.UI.Notifications.ToastNotification, Windows.UI.Notifications, ContentType = WindowsRuntime]::new($xml) } catch { $notification = $null }
    Assert-That ($null -ne $notification) "Windows accepts the document as a toast, not shown: $caseName"
}

# A label at the cap passes, one over is dropped.
Assert-That ($null -ne (New-ToastXml (New-TestEntry -Label ('x' * 64)))) 'a label of 64 characters builds a toast'
Assert-That ($null -eq (New-ToastXml (New-TestEntry -Label ('x' * 65)))) 'a label of 65 characters gives no XML'
Assert-That ($null -eq (New-ToastXml (New-TestEntry -Label ('&' * 5000)))) 'a very long label gives no XML'

# Control characters are refused wherever they sit, as the poll does.
foreach ($code in 0, 1, 8, 9, 10, 13, 27, 127, 133) {
    $control = [string][char]$code
    Assert-That ($null -eq (New-ToastXml (New-TestEntry -Label ("a${control}b")))) "a label with control character $code gives no XML"
}
Assert-That ($null -eq (New-ToastXml (New-TestEntry -Label ("tail" + [char]10)))) 'a label ending in a newline gives no XML'
$labelNotText = New-TestEntry
$labelNotText.Label = 5
Assert-That ($null -eq (New-ToastXml $labelNotText)) 'a label that is not a string gives no XML'
$labelMissing = New-TestEntry
$labelMissing.Label = $null
Assert-That ($null -eq (New-ToastXml $labelMissing)) 'a missing label gives no XML'

# The visible text is the label, the source's display name and fixed text; nothing else reaches the document.
$withExtras = New-TestEntry -Label 'my-project' -Source 'copilot' -Id $script:idOne
$withExtras | Add-Member -NotePropertyName Title -NotePropertyValue 'SECRET TITLE FROM A PROMPT'
$withExtras | Add-Member -NotePropertyName Path -NotePropertyValue 'C:\data\secret-project'
$withExtras | Add-Member -NotePropertyName Token -NotePropertyValue 'tok_AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA'
$xml = New-ToastXml $withExtras
$text = if ($xml) { $xml.GetXml() } else { '' }
Assert-That ($null -ne $xml) 'a poll entry with extra properties still builds a toast'
Assert-That (-not $text.Contains('SECRET TITLE') -and -not $text.Contains('secret-project') -and -not $text.Contains('tok_')) 'no title, path or token property of the entry is in the toast document'
Assert-That (-not $text.ToLowerInvariant().Contains($script:idOne.ToLowerInvariant()) -and -not $text.Contains('3f2b8f0e')) 'the incident id is not anywhere in the toast document, visible or not'
$parsed = ConvertTo-SystemXml $xml
$texts = if ($parsed) { @($parsed.SelectNodes('//text')) } else { @() }
Assert-That ($texts.Count -eq 3 -and $texts[0].InnerText -ceq 'my-project' -and $texts[1].InnerText -ceq 'Copilot' -and $texts[2].InnerText -ceq $script:fixedText) 'the visible text is exactly the label, the source name and the fixed text (copilot)'
$parsed = ConvertTo-SystemXml (New-ToastXml (New-TestEntry -Source 'claude'))
$texts = if ($parsed) { @($parsed.SelectNodes('//text')) } else { @() }
Assert-That ($texts.Count -eq 3 -and $texts[1].InnerText -ceq 'Claude' -and $texts[2].InnerText -ceq $script:fixedText) 'the visible text is exactly the label, the source name and the fixed text (claude)'
$parsed = ConvertTo-SystemXml (New-ToastXml (New-TestEntry -Kind 'disk-watcher'))
$texts = if ($parsed) { @($parsed.SelectNodes('//text')) } else { @() }
Assert-That ($texts.Count -eq 3 -and $texts[2].InnerText -ceq $script:fixedText) 'the fixed text does not depend on the kind'

# Values outside the closed lists and the grammar give no XML.
$refusedEntries = [ordered]@{
    'a wrong-case page'          = (New-TestEntry -Page 'Sessions')
    'a page with a trailing slash' = (New-TestEntry -Page 'sessions/')
    'a page with a path climb'   = (New-TestEntry -Page '../x')
    'a session page with no id'  = (New-TestEntry -Page 'session/not-a-guid')
    'a page with a newline'      = (New-TestEntry -Page "sessions`n")
    'a page with a query'        = (New-TestEntry -Page 'sessions?x=1')
    'a page with a percent'      = (New-TestEntry -Page 'sessions%41')
    'a page with a quote'        = (New-TestEntry -Page 'sessions"')
    'a page with a space'        = (New-TestEntry -Page 'sessions ')
    'a page with a leading dash' = (New-TestEntry -Page '-sessions')
    'an empty page'              = (New-TestEntry -Page '')
    'a source with markup'       = (New-TestEntry -Source 'claude<x>')
    'a source in the wrong case' = (New-TestEntry -Source 'Claude')
    'an empty source'            = (New-TestEntry -Source '')
    'an unknown kind'            = (New-TestEntry -Kind 'evil')
    'a bad id'                   = (New-TestEntry -Id 'not-a-guid')
    'an id with a quote'         = (New-TestEntry -Id ($script:idOne + '"'))
}
foreach ($caseName in $refusedEntries.Keys) {
    Assert-That ($null -eq (New-ToastXml $refusedEntries[$caseName])) "toast XML is refused for $caseName"
}
Assert-That ($null -eq (New-ToastXml $null)) 'toast XML is refused for no entry'
Assert-That ($null -eq (New-ToastXml 'sessions')) 'toast XML is refused for a plain string'

# --- Part 2: the launch link, against the accepted links of the launcher executable's shared vectors ---
# The executable's own tests (LaunchVectorsTests) run every accepted link of this file through its link rule, so a link
# in the list is one the executable acts on. A session link carries a different id per toast: only its case is kept, and
# the id is swapped for the one the list holds.
$launcherVectors = Get-Content -LiteralPath $vectorsPath -Raw | ConvertFrom-Json
$acceptedLinks = @($launcherVectors.links.accepted)
$vectorIdLower = [regex]::Match(($acceptedLinks -cmatch '/[0-9a-f]{8}-')[0], '[0-9a-f-]{36}\z').Value
$vectorIdUpper = [regex]::Match(($acceptedLinks -cmatch '/[0-9A-F]{8}-')[0], '[0-9A-F-]{36}\z').Value
Assert-That ($acceptedLinks.Count -ge 4 -and $vectorIdLower.Length -eq 36 -and $vectorIdUpper.Length -eq 36) 'test setup: the shared vectors list accepted links, with a lower-case and an upper-case session id'

# True when the link is in the accepted list of the shared vectors.
function Test-LinkAccepted([string] $Link) {
    $form = [regex]::Replace($Link, '(?<=page=session/)[0-9A-Fa-f-]{36}\z', {
            param($match)
            if ($match.Value -cmatch '[A-F]') { $vectorIdUpper } else { $vectorIdLower }
        })
    return ($acceptedLinks -ccontains $form)
}

Assert-That (Test-LinkAccepted 'session-insights:open?page=sessions') 'test setup: the accepted list holds a plain link'
Assert-That (-not (Test-LinkAccepted 'session-insights:open?page=sessions%41')) 'test setup: the accepted list does not hold a link with a percent sign'
Assert-That (-not (Test-LinkAccepted 'session-insights:open?page=Sessions')) 'test setup: the accepted list does not hold a link outside the grammar'

foreach ($caseName in $pageForms.Keys) {
    $page = $pageForms[$caseName]
    $xml = New-ToastXml (New-TestEntry -Page $page)
    $parsed = ConvertTo-SystemXml $xml
    $link = if ($parsed) { $parsed.DocumentElement.GetAttribute('launch') } else { '' }
    Assert-That ($link -ceq "session-insights:open?page=$page") "the launch link has the scheme, the action and the page unchanged: $caseName"
    Assert-That ($link -cnotmatch '[%"''\\\s\p{Cc}]' -and -not $link.StartsWith('-') -and $link.Length -le 100) "the launch link has no percent sign, quote, backslash, whitespace, control character or leading dash, and is short: $caseName"
    Assert-That ($link -cmatch '^[A-Za-z0-9:?=/-]+\z') "the launch link holds only letters, digits and : ? = / -: $caseName"
    Assert-That (Test-LinkAccepted $link) "the launch link is in the accepted list of the shared vectors: $caseName"
    Assert-That ($parsed.DocumentElement.GetAttribute('activationType') -ceq 'protocol') "the toast activates by protocol: $caseName"
}

# --- Part 3: Tag and Group ---
$identity = Get-ToastIdentity (New-TestEntry -Id $script:idOne -Kind 'disk-watcher')
$sha = [System.Security.Cryptography.SHA256]::Create()
$digest = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($script:idOne))
$sha.Dispose()
$expectedTag = (($digest | ForEach-Object { $_.ToString('x2') }) -join '').Substring(0, 16)
Assert-That ($null -ne $identity -and $identity.Tag -cmatch '^[0-9a-f]{16}\z') 'the Tag is 16 lower-case hex characters'
Assert-That ($null -ne $identity -and $identity.Tag -ceq $expectedTag) 'the Tag is the first 16 hex characters of the SHA-256 of the incident id'
Assert-That ($null -ne $identity -and $identity.Group -ceq 'disk-watcher') 'the Group is the incident kind, a closed-list value'
$again = Get-ToastIdentity (New-TestEntry -Id $script:idOne -Kind 'disk-watcher')
Assert-That ($null -ne $again -and $again.Tag -ceq $identity.Tag) 'the Tag is stable for one id'
$other = Get-ToastIdentity (New-TestEntry -Id $script:idTwo -Kind 'disk-watcher')
Assert-That ($null -ne $other -and $other.Tag -cne $identity.Tag) 'a different id gives a different Tag'
Assert-That ($null -ne $identity -and -not $identity.Tag.Contains('-') -and -not $script:idOne.Replace('-', '').Contains($identity.Tag)) 'the Tag is not a piece of the id'
Assert-That ($null -eq (Get-ToastIdentity (New-TestEntry -Id 'not-a-guid'))) 'an invalid id gives no Tag'
Assert-That ($null -eq (Get-ToastIdentity (New-TestEntry -Kind 'evil'))) 'an unknown kind gives no Group'
Assert-That ($null -eq (Get-ToastIdentity $null)) 'no entry gives no Tag'

# --- Part 4: registration check, read-only ---
$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('toast-tests-' + [guid]::NewGuid().ToString('N'))
$registryRoot = 'Software\SessionInsightsToastTest-' + [guid]::NewGuid().ToString('N')
$savedDataRoot = $env:SessionInsights__DataRoot
New-Item -ItemType Directory -Path $tempRoot | Out-Null
try {
    $appFolder = 'C:\toast-test-app'
    $commandKey = "$registryRoot\Classes\session-insights\shell\open\command"
    $classesKey = "$registryRoot\Classes"
    $ownCommand = '"' + (Join-Path $appFolder 'SessionInsights.Open.exe') + '" "%1"'
    function Set-TestCommand([string] $Value) {
        $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($commandKey)
        try { $key.SetValue('', $Value) } finally { $key.Close() }
    }

    Assert-That (-not (Test-NotificationRegistration -AppFolder $appFolder -ClassesKey $classesKey)) 'registration: false when the scheme key is missing'
    Set-TestCommand $ownCommand
    Assert-That (Test-NotificationRegistration -AppFolder $appFolder -ClassesKey $classesKey) 'registration: true when the command names this folder''s launcher'
    Assert-That ((Get-ProtocolCommandValue -ClassesKey $classesKey) -ceq $ownCommand) 'registration: the command value is read back unchanged'
    Assert-That (Test-NotificationRegistration -AppFolder $appFolder.ToUpperInvariant() -ClassesKey $classesKey) 'registration: the folder is compared without regard to case'
    Set-TestCommand ('"C:\other-folder\SessionInsights.Open.exe" "%1"')
    Assert-That (-not (Test-NotificationRegistration -AppFolder $appFolder -ClassesKey $classesKey)) 'registration: false when the key names another folder'
    Set-TestCommand ('"' + (Join-Path $appFolder 'SomethingElse.exe') + '" "%1"')
    Assert-That (-not (Test-NotificationRegistration -AppFolder $appFolder -ClassesKey $classesKey)) 'registration: false when the key names another executable in this folder'
    Set-TestCommand ('"' + (Join-Path $appFolder 'SessionInsights.Open.exe') + '"')
    Assert-That (-not (Test-NotificationRegistration -AppFolder $appFolder -ClassesKey $classesKey)) 'registration: false when the command has no link argument'
    Set-TestCommand ($ownCommand + ' --extra')
    Assert-That (-not (Test-NotificationRegistration -AppFolder $appFolder -ClassesKey $classesKey)) 'registration: false when the command has more than the launcher and the link'
    Set-TestCommand ($ownCommand + ' ')
    Assert-That (-not (Test-NotificationRegistration -AppFolder $appFolder -ClassesKey $classesKey)) 'registration: false when the value has a trailing character'
    Assert-That (-not (Test-NotificationRegistration -AppFolder '' -ClassesKey $classesKey)) 'registration: false for an empty folder'
    Assert-That (-not (Test-NotificationRegistration -AppFolder $appFolder -ClassesKey ($registryRoot + '\Missing'))) 'registration: false when the classes key itself is missing'

    # The check changes nothing: after all the reads above the one value is as the test last set it, and no key was added.
    $probe = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($commandKey)
    $subKeyCount = 0
    try { $subKeyCount = $probe.SubKeyCount } finally { $probe.Close() }
    Assert-That ($subKeyCount -eq 0) 'registration: reading adds no key'

    $detectionFunctions = @('Get-ProtocolCommandValue', 'Test-NotificationRegistration', 'ConvertTo-WindowsStateName', 'Get-WindowsNotificationState')
    $writeCommands = @('Set-ItemProperty', 'New-ItemProperty', 'New-Item', 'Remove-Item', 'Remove-ItemProperty', 'Set-Item', 'Clear-Item', 'Clear-ItemProperty', 'Rename-Item', 'Rename-ItemProperty', 'Copy-Item', 'Move-Item', 'Out-File', 'Set-Content', 'Add-Content', 'Clear-Content', 'New-PSDrive', 'reg', 'reg.exe', 'regedit', 'Invoke-Expression', 'iex', 'Start-Process')
    $writeMethods = @('SetValue', 'CreateSubKey', 'DeleteSubKey', 'DeleteSubKeyTree', 'DeleteValue', 'WriteAllText', 'WriteAllBytes', 'AppendAllText', 'Create', 'Move', 'Replace', 'Delete', 'Copy', 'SetAccessControl', 'Flush')
    foreach ($functionName in $detectionFunctions) {
        $functionAst = $script:functionAsts[$functionName]
        $badCommands = @(Find-Nodes $functionAst { param($n) $n -is [System.Management.Automation.Language.CommandAst] -and $writeCommands -contains $n.GetCommandName() })
        Assert-That ($badCommands.Count -eq 0) "$functionName runs no command that writes the registry or a file"
        $badMethods = @(Find-Nodes $functionAst { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $writeMethods -contains $n.Member.Value })
        Assert-That ($badMethods.Count -eq 0) "$functionName calls no method that writes the registry or a file"
        $openCalls = @(Find-Nodes $functionAst { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $n.Member.Value -ceq 'OpenSubKey' })
        $writableOpens = @($openCalls | Where-Object { $_.Arguments.Count -ne 1 })
        Assert-That ($writableOpens.Count -eq 0) "$functionName opens every registry key with one argument, so read-only"
        $registryDrive = @(Find-Nodes $functionAst { param($n) $n -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $n.Value -cmatch '^(HK[A-Z]+:|HKEY_)' })
        Assert-That ($registryDrive.Count -eq 0) "$functionName names no registry drive path that a provider cmdlet could write"
    }
    $registryReads = @(Find-Nodes $script:functionAsts['Get-ProtocolCommandValue'] { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $n.Member.Value -ceq 'OpenSubKey' })
    Assert-That ($registryReads.Count -eq 1) 'Get-ProtocolCommandValue reads the registry through one read-only OpenSubKey call'

    # --- Part 5: the Windows state ---
    foreach ($name in 'Enabled', 'DisabledForApplication', 'DisabledForUser', 'DisabledByGroupPolicy', 'DisabledByManifest') {
        Assert-That ((ConvertTo-WindowsStateName $name) -ceq $name) "the Windows notification setting $name maps to the same wire value"
    }
    foreach ($odd in $null, '', 'enabled', 'Unknown', 'NotRegistered', 'Blocked', 7, 'Enabled ', 'Enabled","x":"y') {
        Assert-That ((ConvertTo-WindowsStateName $odd) -ceq 'Unknown') 'a setting outside the Windows list maps to Unknown'
    }
    [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($registryRoot, $false)
    Assert-That ((Get-WindowsNotificationState -AppFolder $appFolder -Aumid 'SessionInsights.Desktop' -ClassesKey $classesKey) -ceq 'NotRegistered') 'the state is NotRegistered when the scheme registration is absent'
    Set-TestCommand $ownCommand
    $state = Get-WindowsNotificationState -AppFolder $appFolder -Aumid 'SessionInsights.Desktop' -ClassesKey $classesKey
    Assert-That (@('Unknown', 'Enabled', 'DisabledForApplication', 'DisabledForUser', 'DisabledByGroupPolicy', 'DisabledByManifest') -ccontains $state) 'with the registration present the state is a Windows state or Unknown, never NotRegistered and never anything else'
    $state = Get-WindowsNotificationState -AppFolder $appFolder -Aumid ("bad`0 id" * 40) -ClassesKey $classesKey
    Assert-That ($state -ceq 'Unknown') 'a failing Windows read gives Unknown and does not throw'

    # --- Part 6: the status file ---
    $closedSet = @('Unknown', 'Enabled', 'DisabledForApplication', 'DisabledForUser', 'DisabledByGroupPolicy', 'DisabledByManifest', 'NotRegistered')
    # The server's reader is the authority on the wire values: its mapping, read from its source, is the writer's list.
    $readerText = [System.IO.File]::ReadAllText($readerPath)
    $mapped = @([regex]::Matches($readerText, 'ValueEquals\("([A-Za-z]+)"\)') | ForEach-Object { $_.Groups[1].Value })
    Assert-That ($mapped.Count -eq 6 -and (@($mapped | Sort-Object) -join ',') -ceq ((@($closedSet | Where-Object { $_ -cne 'Unknown' }) | Sort-Object) -join ',')) 'the six values the server reader maps are exactly the writer''s values besides Unknown (Unknown is the reader''s default)'
    Assert-That ($readerText.Contains('FileName = "notifications-state.json"') -and $readerText.Contains('windowsState')) 'the server reader reads notifications-state.json and the property windowsState'

    $dataRoot = Join-Path $tempRoot 'data'
    New-Item -ItemType Directory -Path $dataRoot | Out-Null
    $target = Join-Path $dataRoot 'notifications-state.json'
    foreach ($value in $closedSet) {
        $written = Write-NotificationStateFile -State $value -DataRoot $dataRoot
        $bytes = if (Test-Path -LiteralPath $target) { [System.IO.File]::ReadAllBytes($target) } else { [byte[]]@() }
        $content = [System.Text.Encoding]::UTF8.GetString($bytes)
        Assert-That ($written -eq $true -and $content -ceq ('{"windowsState":"' + $value + '"}')) "the status file for $value holds exactly the one property and nothing else"
        Assert-That ($bytes.Length -lt 3 -or -not ($bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)) "the status file for $value has no byte order mark"
        $json = $null
        try { $json = $content | ConvertFrom-Json } catch { $json = $null }
        Assert-That ($null -ne $json -and @($json.PSObject.Properties).Count -eq 1 -and $json.windowsState -ceq $value) "the status file for $value parses to one string property"
    }
    $listing = @(Get-ChildItem -LiteralPath $dataRoot -Force | ForEach-Object { $_.Name })
    Assert-That (($listing -join ',') -ceq 'notifications-state.json') 'the data folder holds only the status file afterwards, no temp file is left'
    $parentListing = @(Get-ChildItem -LiteralPath $tempRoot -Force | ForEach-Object { $_.Name })
    Assert-That (($parentListing -join ',') -ceq 'data') 'nothing was written beside the data folder'

    # A value outside the closed list is not written, and leaves an existing file alone.
    [void] (Write-NotificationStateFile -State 'Enabled' -DataRoot $dataRoot)
    foreach ($bad in $null, '', 'enabled', 'ENABLED', 'disabled-for-application', 'Blocked', 'Enabled ', "Enabled`n", 'Enabled","other":"x', 'Enabled"}', 1) {
        $written = Write-NotificationStateFile -State $bad -DataRoot $dataRoot
        $content = [System.IO.File]::ReadAllText($target)
        Assert-That ($written -eq $false -and $content -ceq '{"windowsState":"Enabled"}') 'a value outside the closed list is refused and the existing file stays'
    }
    $freshRoot = Join-Path $tempRoot 'fresh'
    New-Item -ItemType Directory -Path $freshRoot | Out-Null
    [void] (Write-NotificationStateFile -State 'Disabled' -DataRoot $freshRoot)
    [void] (Write-NotificationStateFile -State $null -DataRoot $freshRoot)
    Assert-That (@(Get-ChildItem -LiteralPath $freshRoot -Force).Count -eq 0) 'a refused value creates no file at all'

    # The first write has no file to replace; later ones replace it.
    Remove-Item -LiteralPath $target -Force
    Assert-That ((Write-NotificationStateFile -State 'Enabled' -DataRoot $dataRoot) -eq $true -and [System.IO.File]::ReadAllText($target) -ceq '{"windowsState":"Enabled"}') 'the first write creates the file'
    Assert-That ((Write-NotificationStateFile -State 'DisabledByGroupPolicy' -DataRoot $dataRoot) -eq $true -and [System.IO.File]::ReadAllText($target) -ceq '{"windowsState":"DisabledByGroupPolicy"}') 'a later write replaces the file, also with a longer value'
    Assert-That ((Write-NotificationStateFile -State 'Enabled' -DataRoot $dataRoot) -eq $true -and [System.IO.File]::ReadAllText($target) -ceq '{"windowsState":"Enabled"}') 'a later write replaces the file, also with a shorter value'

    # Atomic: a reader that never stops sees only whole files while the writer alternates a short and a long value.
    $flag = [hashtable]::Synchronized(@{ Stop = $false })
    $readerScript = {
        param($Path, $Flag)
        $good = 0
        $bad = 0
        while (-not $Flag.Stop) {
            $content = $null
            try {
                $stream = [System.IO.File]::Open($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, ([System.IO.FileShare]::ReadWrite -bor [System.IO.FileShare]::Delete))
                try {
                    $reader = New-Object System.IO.StreamReader($stream)
                    $content = $reader.ReadToEnd()
                } finally { $stream.Dispose() }
            } catch { continue }
            if ($content -ceq '{"windowsState":"Enabled"}' -or $content -ceq '{"windowsState":"DisabledByGroupPolicy"}') { $good++ } else { $bad++ }
        }
        return [pscustomobject]@{ Good = $good; Bad = $bad }
    }
    $concurrent = [powershell]::Create().AddScript($readerScript).AddArgument($target).AddArgument($flag)
    $concurrentHandle = $concurrent.BeginInvoke()
    $allWritten = $true
    try {
        for ($round = 0; $round -lt 150; $round++) {
            $value = if ($round % 2 -eq 0) { 'DisabledByGroupPolicy' } else { 'Enabled' }
            if ((Write-NotificationStateFile -State $value -DataRoot $dataRoot) -ne $true) { $allWritten = $false }
        }
    } finally {
        $flag.Stop = $true
    }
    $seen = $concurrent.EndInvoke($concurrentHandle) | Select-Object -First 1
    $concurrent.Dispose()
    Assert-That ($null -ne $seen -and $seen.Good -gt 0) 'the concurrent reader read the file while it was being replaced'
    Assert-That ($null -ne $seen -and $seen.Bad -eq 0) 'a concurrent reader never sees an empty, partial or mixed file (atomic replace)'
    Assert-That ($allWritten) 'every write of the atomic round succeeded against a reader that shares the file'

    # Same folder, AST: the temp file is built from the data folder, never from the temp folder or the current directory.
    $writer = $script:functionAsts['Write-NotificationStateFile']
    $writerText = $writer.Extent.Text
    Assert-That ($writerText -cnotmatch 'GetTempPath|GetTempFileName|\$env:TEMP|\$env:TMP|Get-Location|\$PWD') 'the status writer does not use the temp folder or the current directory'
    $replaceCalls = @(Find-Nodes $writer { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Static -and $n.Expression.TypeName.Name -ceq 'System.IO.File' -and $n.Member.Value -ceq 'Replace' })
    $moveCalls = @(Find-Nodes $writer { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Static -and $n.Expression.TypeName.Name -ceq 'System.IO.File' -and $n.Member.Value -ceq 'Move' })
    $writeCalls = @(Find-Nodes $writer { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Static -and $n.Expression.TypeName.Name -ceq 'System.IO.File' -and $n.Member.Value -ceq 'WriteAllText' })
    Assert-That ($replaceCalls.Count -eq 1 -and $replaceCalls[0].Arguments.Count -eq 3 -and $replaceCalls[0].Arguments[2].Extent.Text -ceq '[NullString]::Value') 'the status writer replaces an existing file with [System.IO.File]::Replace(temp, target, [NullString]::Value), the call that works on Windows PowerShell 5.1 (a plain $null becomes an empty string there and is refused as an illegal path)'
    Assert-That ($moveCalls.Count -eq 1 -and $moveCalls[0].Arguments.Count -eq 2) 'the status writer creates a missing file with [System.IO.File]::Move(temp, target), which has no overwrite flag on .NET Framework'
    Assert-That ($writeCalls.Count -eq 1) 'the status writer writes content in one place, the temp file'
    $targetWrites = @(Find-Nodes $writer { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Static -and $n.Member.Value -cmatch '^(WriteAll|AppendAll|Create|Open|Copy)' -and $n.Arguments.Count -ge 1 -and $n.Arguments[0].Extent.Text -match 'target' })
    Assert-That ($targetWrites.Count -eq 0) 'the status writer never writes the target directly'
    $outputCommands = @(Find-Nodes $writer { param($n) $n -is [System.Management.Automation.Language.CommandAst] -and @('Write-Host', 'Write-Output', 'Write-Error', 'Write-Warning', 'Write-Verbose', 'Write-Debug', 'Out-File', 'Add-Content', 'Set-Content', 'Tee-Object') -contains $n.GetCommandName() })
    Assert-That ($outputCommands.Count -eq 0) 'the status writer prints and logs nothing'
    $emitted = @(& { Write-NotificationStateFile -State 'Enabled' -DataRoot $dataRoot } *>&1)
    Assert-That ($emitted.Count -eq 1 -and $emitted[0] -is [bool]) 'the status writer emits only its boolean result'

    # Failures stay silent: a locked target, a missing folder, a folder that is a file.
    $lock = [System.IO.File]::Open($target, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
    $lockedResult = $null
    $lockedThrew = $false
    try {
        try { $lockedResult = Write-NotificationStateFile -State 'DisabledForUser' -DataRoot $dataRoot } catch { $lockedThrew = $true }
    } finally { $lock.Dispose() }
    Assert-That (-not $lockedThrew -and $lockedResult -eq $false) 'a target locked by another process: the writer returns false and does not throw'
    Assert-That ([System.IO.File]::ReadAllText($target) -ceq '{"windowsState":"Enabled"}') 'a locked target keeps its old content'
    Assert-That (@(Get-ChildItem -LiteralPath $dataRoot -Force | ForEach-Object { $_.Name }).Count -eq 1) 'a failed write leaves no temp file behind'
    $missingResult = $null
    $missingThrew = $false
    try { $missingResult = Write-NotificationStateFile -State 'Enabled' -DataRoot (Join-Path $tempRoot 'does-not-exist') } catch { $missingThrew = $true }
    Assert-That (-not $missingThrew -and $missingResult -eq $false -and -not (Test-Path -LiteralPath (Join-Path $tempRoot 'does-not-exist'))) 'a missing data folder: false, no throw, and the folder is not created'
    $fileAsFolder = Join-Path $tempRoot 'a-file'
    [System.IO.File]::WriteAllText($fileAsFolder, 'x')
    $notFolderThrew = $false
    $notFolderResult = $null
    try { $notFolderResult = Write-NotificationStateFile -State 'Enabled' -DataRoot $fileAsFolder } catch { $notFolderThrew = $true }
    Assert-That (-not $notFolderThrew -and $notFolderResult -eq $false) 'a data folder that is a file: false and no throw'
    $nullRootThrew = $false
    try { [void] (Write-NotificationStateFile -State 'Enabled' -DataRoot $null) } catch { $nullRootThrew = $true }
    Assert-That (-not $nullRootThrew) 'no data folder: no throw'

    # When to write: on a change, and before the file goes stale. The server trusts a file for 60 s.
    $t0 = [DateTime]::new(2030, 1, 1, 12, 0, 0, [DateTimeKind]::Utc)
    Assert-That (Test-StatusWriteDue -State 'Enabled' -LastState $null -LastAttempt ([DateTime]::MinValue) -Now $t0) 'a write is due when nothing was written yet'
    Assert-That (-not (Test-StatusWriteDue -State 'Enabled' -LastState 'Enabled' -LastAttempt $t0 -Now $t0.AddMilliseconds(250))) 'no write is due on the next tick with the same state'
    Assert-That (-not (Test-StatusWriteDue -State 'Enabled' -LastState 'Enabled' -LastAttempt $t0 -Now $t0.AddSeconds(29))) 'no write is due 29 s after the last one with the same state'
    Assert-That (Test-StatusWriteDue -State 'Enabled' -LastState 'Enabled' -LastAttempt $t0 -Now $t0.AddSeconds(30)) 'a write is due 30 s after the last one, well before the 60 s the server trusts it'
    Assert-That (Test-StatusWriteDue -State 'DisabledForUser' -LastState 'Enabled' -LastAttempt $t0 -Now $t0.AddMilliseconds(250)) 'a write is due at once when the state changed'
    Assert-That (Test-StatusWriteDue -State 'Enabled' -LastState 'Enabled' -LastAttempt $t0 -Now $t0.AddHours(-1)) 'a write is due when the clock went backwards'

    # The same rule through the real function, against the data folder the tray uses for its token file.
    $env:SessionInsights__DataRoot = $dataRoot
    Assert-That ((Get-NotificationDataRoot) -ceq $dataRoot) 'the status file goes to the data folder the token file uses (the data root variable)'
    $env:SessionInsights__DataRoot = $null
    Assert-That ((Get-NotificationDataRoot) -ceq (Join-Path $env:LOCALAPPDATA 'SessionInsights')) 'without the variable the data folder is the per-user SessionInsights folder'
    $env:SessionInsights__DataRoot = $dataRoot
    Remove-Item -LiteralPath $target -Force
    $script:statusLastState = $null
    $script:statusLastAttempt = [DateTime]::MinValue
    function Read-TargetText { if (Test-Path -LiteralPath $target) { return [System.IO.File]::ReadAllText($target) } return $null }
    Update-NotificationStatus -State 'Enabled' -Now $t0
    Assert-That ((Read-TargetText) -ceq '{"windowsState":"Enabled"}') 'the first update writes the file'
    Remove-Item -LiteralPath $target -Force
    Update-NotificationStatus -State 'Enabled' -Now $t0.AddMilliseconds(250)
    Update-NotificationStatus -State 'Enabled' -Now $t0.AddSeconds(15)
    Assert-That ($null -eq (Read-TargetText)) 'ticks with the same state inside 30 s do not write'
    Update-NotificationStatus -State 'Enabled' -Now $t0.AddSeconds(31)
    Assert-That ((Read-TargetText) -ceq '{"windowsState":"Enabled"}') 'an unchanged state is written again once the file is nearly stale'
    Remove-Item -LiteralPath $target -Force
    Update-NotificationStatus -State 'DisabledForApplication' -Now $t0.AddSeconds(32)
    Assert-That ((Read-TargetText) -ceq '{"windowsState":"DisabledForApplication"}') 'a changed state is written at once'
    Remove-Item -LiteralPath $target -Force
    Update-NotificationStatus -State 'NotAState' -Now $t0.AddSeconds(100)
    Assert-That ($null -eq (Read-TargetText)) 'a value outside the closed list is never written'
    # A failed write is retried after the interval, not on every tick, and never throws into the tick.
    $script:statusLastState = 'Enabled'
    $script:statusLastAttempt = $t0
    $updateThrew = $false
    $env:SessionInsights__DataRoot = (Join-Path $tempRoot 'does-not-exist')
    try { Update-NotificationStatus -State 'DisabledForUser' -Now $t0.AddSeconds(5) } catch { $updateThrew = $true }
    Assert-That (-not $updateThrew) 'an update against an unwritable folder does not throw into the tick'
    $env:SessionInsights__DataRoot = $dataRoot
    Update-NotificationStatus -State 'DisabledForUser' -Now $t0.AddSeconds(6)
    Assert-That ($null -eq (Read-TargetText)) 'after a failed write the next tick does not try again at once'
    Update-NotificationStatus -State 'DisabledForUser' -Now $t0.AddSeconds(36)
    Assert-That ((Read-TargetText) -ceq '{"windowsState":"DisabledForUser"}') 'after a failed write the next attempt comes with the refresh interval'

    # --- Part 7: the token is never involved ---
    foreach ($functionName in $script:functionNames | Where-Object { $_ -cne 'ConvertTo-DashboardRoute' }) {
        $functionAst = $script:functionAsts[$functionName]
        $calls = @(Find-Nodes $functionAst { param($n) $n -is [System.Management.Automation.Language.CommandAst] -and @('Read-ApiToken', 'Get-LaunchUrl', 'Open-Dashboard', 'Invoke-NotificationPoll') -contains $n.GetCommandName() })
        Assert-That ($calls.Count -eq 0) "$functionName never calls Read-ApiToken, Get-LaunchUrl, Open-Dashboard or the poll"
        Assert-That ($functionAst.Extent.Text -cnotmatch '(?i)token') "$functionName never mentions a token"
        $sinks = @(Find-Nodes $functionAst { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and @('Start', 'SendAsync', 'GetAsync', 'PostAsync', 'DownloadString') -contains $n.Member.Value })
        Assert-That ($sinks.Count -eq 0) "$functionName starts no process and sends no request"
    }
    $reserved = @('url', 'fallback', 'token', 'psi', 'matches', 'request', 'client', 'response', 'body', 'parsed', 'incidents', 'incident', 'route')
    foreach ($functionName in $script:functionNames | Where-Object { $_ -cne 'ConvertTo-DashboardRoute' }) {
        $reservedUse = @(Find-Nodes $script:functionAsts[$functionName] { param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] -and $reserved -contains $n.VariablePath.UserPath.ToLowerInvariant() })
        Assert-That ($reservedUse.Count -eq 0) "$functionName uses none of the thirteen reserved variable names"
    }

    # --- Part 8: no string-built XML anywhere in the toast function ---
    $toastAst = $script:functionAsts['New-ToastXml']
    $domCalls = @(Find-Nodes $toastAst { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and @('CreateElement', 'CreateTextNode', 'SetAttribute', 'AppendChild') -contains $n.Member.Value })
    Assert-That ($domCalls.Count -ge 8) 'the toast document is built with the DOM calls CreateElement, SetAttribute, CreateTextNode and AppendChild'
    $loadXml = @(Find-Nodes $toastAst { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and @('LoadXml', 'LoadXmlAsync') -contains $n.Member.Value })
    Assert-That ($loadXml.Count -eq 0) 'the toast function never loads XML from text'
    $hereStrings = @(Find-Nodes $toastAst { param($n) $n -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $n.StringConstantType -in 'DoubleQuotedHereString', 'SingleQuotedHereString' })
    Assert-That ($hereStrings.Count -eq 0) 'the toast function has no here-string'
    $angleStrings = @(Find-Nodes $toastAst { param($n) ($n -is [System.Management.Automation.Language.StringConstantExpressionAst] -or $n -is [System.Management.Automation.Language.ExpandableStringExpressionAst]) -and $n.Value -match '<' })
    Assert-That ($angleStrings.Count -eq 0) 'the toast function holds no string with a markup character'
    $expandable = @(Find-Nodes $toastAst { param($n) $n -is [System.Management.Automation.Language.ExpandableStringExpressionAst] })
    Assert-That ($expandable.Count -eq 0) 'the toast function builds no interpolated string, so no entry field is spliced into text'

    # --- Part 9: the real Windows wrappers never throw ---
    $throwawayAumid = 'SessionInsightsToastTest.' + [guid]::NewGuid().ToString('N')
    $wrapperThrew = $false
    $wrapperResults = @()
    try {
        $wrapperResults += (Invoke-ToastShow -Xml 'not a document' -Tag 't' -Group 'g' -Aumid $throwawayAumid)
        $wrapperResults += (Invoke-ToastShow -Xml $null -Tag 't' -Group 'g' -Aumid $throwawayAumid)
        $wrapperResults += (Invoke-ToastRemove -Tag 't' -Group 'g' -Aumid $throwawayAumid)
        $wrapperResults += (Invoke-ToastClear -Aumid $throwawayAumid)
        $wrapperResults += (Invoke-ToastRemove -Tag ('x' * 500) -Group ("bad`0") -Aumid ("bad`0" * 40))
        $wrapperResults += (Invoke-ToastClear -Aumid ("bad`0" * 40))
    } catch { $wrapperThrew = $true }
    Assert-That (-not $wrapperThrew) 'the show, remove and clear wrappers do not throw for a bad document, a bad Tag or a bad application id'
    Assert-That ($wrapperResults.Count -eq 6 -and @($wrapperResults | Where-Object { $_ -isnot [bool] }).Count -eq 0) 'each wrapper returns only a boolean'
    Assert-That ($wrapperResults[0] -eq $false -and $wrapperResults[1] -eq $false) 'showing something that is not a toast document fails (false)'

    # The notification carries the Tag and Group (so a repeat replaces the earlier toast) and expires on reboot.
    $note = New-ToastNotification -Xml (New-ToastXml (New-TestEntry)) -Tag 'abcd1234abcd1234' -Group 'session-waiting'
    Assert-That ($null -ne $note -and $note.Tag -ceq 'abcd1234abcd1234' -and $note.Group -ceq 'session-waiting') 'the notification carries the Tag and the Group it was given, so the same Tag replaces'
    Assert-That ($null -ne $note -and $note.ExpiresOnReboot -eq $true) 'the notification expires on reboot'
    Assert-That ($null -eq (New-ToastNotification -Xml $null -Tag 'a' -Group 'b') -and $null -eq (New-ToastNotification -Xml 'text' -Tag 'a' -Group 'b')) 'no notification is built from something that is not a toast document'

    # --- Part 10: the Windows Runtime display calls live only in the named functions ---
    $trayText = [System.IO.File]::ReadAllText($trayPath)
    $winrtNames = @('Get-WindowsNotificationState', 'New-ToastNotification', 'Invoke-ToastShow', 'Invoke-ToastRemove', 'Invoke-ToastClear')
    $totalMentions = [regex]::Matches($trayText, [regex]::Escape('Windows.UI.Notifications')).Count
    $insideMentions = 0
    foreach ($winrtName in $winrtNames) { $insideMentions += [regex]::Matches($script:functionAsts[$winrtName].Extent.Text, [regex]::Escape('Windows.UI.Notifications')).Count }
    Assert-That ($totalMentions -gt 0 -and $totalMentions -eq $insideMentions) 'the Windows notification types are named only inside the five named functions (the state read, the notification builder, show, remove, clear)'
    function Test-InsideFunction($Node, [string[]] $Names) {
        foreach ($insideName in $Names) {
            $container = $script:functionAsts[$insideName]
            if ($Node.Extent.StartOffset -ge $container.Extent.StartOffset -and $Node.Extent.EndOffset -le $container.Extent.EndOffset) { return $true }
        }
        return $false
    }
    $showCalls = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $n.Member.Value -ceq 'Show' })
    Assert-That ($showCalls.Count -eq 1 -and (Test-InsideFunction $showCalls[0] @('Invoke-ToastShow'))) 'the one Show call of a notifier is inside Invoke-ToastShow'
    $historyUses = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.MemberExpressionAst] -and $n.Member -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $n.Member.Value -ceq 'History' })
    Assert-That ($historyUses.Count -eq 2 -and @($historyUses | Where-Object { -not (Test-InsideFunction $_ @('Invoke-ToastRemove', 'Invoke-ToastClear')) }).Count -eq 0) 'the notification history is used only inside Invoke-ToastRemove and Invoke-ToastClear'
    $removeCalls = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $n.Member.Value -ceq 'Remove' -and $n.Expression.Extent.Text -match 'History' })
    Assert-That ($removeCalls.Count -eq 1 -and (Test-InsideFunction $removeCalls[0] @('Invoke-ToastRemove')) -and $removeCalls[0].Arguments.Count -eq 3 -and $removeCalls[0].Arguments[0].Extent.Text -ceq '$Tag' -and $removeCalls[0].Arguments[1].Extent.Text -ceq '$Group') 'a toast is removed from the history by its Tag and Group, in Invoke-ToastRemove only'
    $clearCalls = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $n.Member.Value -ceq 'Clear' -and $n.Expression.Extent.Text -match 'History' })
    Assert-That ($clearCalls.Count -eq 1 -and (Test-InsideFunction $clearCalls[0] @('Invoke-ToastClear')) -and $clearCalls[0].Arguments.Count -eq 1 -and $clearCalls[0].Arguments[0].Extent.Text -ceq '$Aumid') 'the history is cleared for the application id given, in Invoke-ToastClear only'
    $notifierCalls = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $n.Member.Value -ceq 'CreateToastNotifier' })
    Assert-That ($notifierCalls.Count -eq 2 -and @($notifierCalls | Where-Object { -not (Test-InsideFunction $_ @('Invoke-ToastShow', 'Get-WindowsNotificationState')) }).Count -eq 0) 'a notifier is created only to read the setting and to show'
    $aumidLiterals = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $n.Value -ceq 'SessionInsights.Desktop' })
    Assert-That ($aumidLiterals.Count -eq 1 -and $aumidLiterals[0].Parent.Parent.Extent.Text -match '^\$script:toastAumid\s*=') 'the application id literal SessionInsights.Desktop appears once, as the script-level toast application id'
    foreach ($displayName in 'Invoke-ToastShow', 'Invoke-ToastRemove', 'Invoke-ToastClear') {
        $paramNames = @($script:functionAsts[$displayName].Parameters | ForEach-Object { $_.Name.VariablePath.UserPath })
        Assert-That ($paramNames -ccontains 'Aumid' -and $script:functionAsts[$displayName].Extent.Text -cnotmatch '\$script:') "$displayName takes the application id as a parameter and reads no script variable"
    }
    # Each wrapper runs its Windows call inside a try block and answers true or false, never a Windows object.
    foreach ($displayName in 'Invoke-ToastShow', 'Invoke-ToastRemove', 'Invoke-ToastClear', 'New-ToastNotification') {
        $tries = @(Find-Nodes $script:functionAsts[$displayName] { param($n) $n -is [System.Management.Automation.Language.TryStatementAst] })
        Assert-That ($tries.Count -ge 1 -and $tries[0].CatchClauses.Count -ge 1) "$displayName guards its Windows call with try and catch"
    }

    # --- Part 11: which toasts are shown, removed or cleared (recording stubs for the three Windows calls) ---
    $script:calls = New-Object System.Collections.Generic.List[string]
    $script:shownXml = New-Object System.Collections.Generic.List[string]
    $script:showResult = $true
    $script:removeResult = $true
    $script:clearResult = $true
    $script:throwOn = ''
    function Invoke-ToastShow($Xml, [string] $Tag, [string] $Group, [string] $Aumid) {
        $script:calls.Add("show|$Tag|$Group|$Aumid")
        $script:shownXml.Add($Xml.GetXml())
        if ($script:throwOn -ceq 'show') { throw 'a stubbed Windows failure' }
        return $script:showResult
    }
    function Invoke-ToastRemove([string] $Tag, [string] $Group, [string] $Aumid) {
        $script:calls.Add("remove|$Tag|$Group|$Aumid")
        if ($script:throwOn -ceq 'remove') { throw 'a stubbed Windows failure' }
        return $script:removeResult
    }
    function Invoke-ToastClear([string] $Aumid) {
        $script:calls.Add("clear|$Aumid")
        if ($script:throwOn -ceq 'clear') { throw 'a stubbed Windows failure' }
        return $script:clearResult
    }
    function Reset-ToastRun {
        $script:toastShown = @{}
        $script:toastLastEnabled = $null
        $script:calls.Clear()
        $script:shownXml.Clear()
        $script:showResult = $true
        $script:removeResult = $true
        $script:clearResult = $true
        $script:throwOn = ''
    }
    function New-Outcome([bool] $Enabled, [object[]] $Entries = @()) { return [pscustomobject]@{ Enabled = $Enabled; Incidents = $Entries } }
    function Get-ToastTag($Entry) { return (Get-ToastIdentity $Entry).Tag }
    $aumid = $script:toastAumid
    $entryA = New-TestEntry -Label 'project-a' -Id $script:idOne -Kind 'session-waiting'
    $entryB = New-TestEntry -Label 'project-b' -Id $script:idTwo -Kind 'disk-watcher' -Source 'copilot'
    $entryC = New-TestEntry -Label 'project-c' -Id '11111111-2222-4333-8444-555555555555' -Kind 'session-waiting'
    $tagA = Get-ToastTag $entryA
    $tagB = Get-ToastTag $entryB
    $tagC = Get-ToastTag $entryC
    $registered = $true

    # Show: a validated incident is shown with its Tag and kind as Group, and the document is the one New-ToastXml builds.
    Reset-ToastRun
    Update-Toasts -Outcome (New-Outcome $true @($entryA)) -Registered $registered
    Assert-That (($script:calls -join ';') -ceq "show|$tagA|session-waiting|$aumid") 'a listed incident is shown once, with its Tag, its kind as Group and the toast application id'
    Assert-That ($script:shownXml.Count -eq 1 -and $script:shownXml[0] -ceq (New-ToastXml $entryA).GetXml()) 'the document shown is exactly the one New-ToastXml builds for the incident'
    Assert-That ($script:toastShown.ContainsKey($tagA) -and $script:toastShown[$tagA] -ceq 'session-waiting') 'the shown incident is remembered in memory by Tag and Group'
    Assert-That ($script:toastLastEnabled -eq $true) 'the switch as the poll reported it is remembered'

    # The same incident again: no repeat show, so the toast is not re-raised every poll.
    $script:calls.Clear()
    Update-Toasts -Outcome (New-Outcome $true @($entryA)) -Registered $registered
    Assert-That ($script:calls.Count -eq 0) 'the same incident on the next poll is not shown again and nothing is removed'

    # A new incident next to the old one: only the new one is shown.
    Update-Toasts -Outcome (New-Outcome $true @($entryA, $entryB)) -Registered $registered
    Assert-That (($script:calls -join ';') -ceq "show|$tagB|disk-watcher|$aumid") 'a new incident is shown, the old one is left alone'

    # An ended incident: removed from the history by Tag and Group, the others stay.
    $script:calls.Clear()
    Update-Toasts -Outcome (New-Outcome $true @($entryB)) -Registered $registered
    Assert-That (($script:calls -join ';') -ceq "remove|$tagA|session-waiting|$aumid") 'an incident the successful poll no longer lists is removed by its Tag and Group, nothing else is'
    Assert-That (-not $script:toastShown.ContainsKey($tagA) -and $script:toastShown.ContainsKey($tagB)) 'the removed incident is forgotten, the listed one is kept'

    # An empty list after a successful poll removes every toast that was shown.
    $script:calls.Clear()
    Update-Toasts -Outcome (New-Outcome $true @()) -Registered $registered
    Assert-That (($script:calls -join ';') -ceq "remove|$tagB|disk-watcher|$aumid" -and $script:toastShown.Count -eq 0) 'an empty list from a successful poll removes the remaining toast'

    # Unknown (the poll answered nothing usable): nothing is shown, removed or cleared, and nothing is forgotten.
    Reset-ToastRun
    $script:toastShown = @{ $tagA = 'session-waiting'; $tagB = 'disk-watcher' }
    $script:toastLastEnabled = $true
    Update-Toasts -Outcome $null -Registered $registered
    Assert-That ($script:calls.Count -eq 0) 'an unknown poll result shows, removes and clears nothing'
    Assert-That ($script:toastShown.Count -eq 2 -and $script:toastLastEnabled -eq $true) 'an unknown poll result changes no remembered state'
    $unknownPlan = Get-ToastPlan -Outcome $null -Shown $script:toastShown -LastEnabled $true
    Assert-That (@($unknownPlan.Show).Count -eq 0 -and @($unknownPlan.Remove).Count -eq 0 -and $unknownPlan.Clear -eq $false) 'the plan for an unknown result is empty, not an empty list of incidents'
    foreach ($garbage in 'text', 5, (New-Object psobject), ([pscustomobject]@{ Enabled = 'yes'; Incidents = @() }), ([pscustomobject]@{ Enabled = $false })) {
        $garbagePlan = Get-ToastPlan -Outcome $garbage -Shown $script:toastShown -LastEnabled $true
        Assert-That (@($garbagePlan.Show).Count -eq 0 -and @($garbagePlan.Remove).Count -eq 0 -and $garbagePlan.Clear -eq $false) 'a malformed poll result gives an empty plan'
    }

    # The switch off: nothing is shown. On to off clears everything of this application once, and forgets it all.
    Reset-ToastRun
    Update-Toasts -Outcome (New-Outcome $true @($entryA, $entryB)) -Registered $registered
    $script:calls.Clear()
    Update-Toasts -Outcome (New-Outcome $false @()) -Registered $registered
    Assert-That (($script:calls -join ';') -ceq "clear|$aumid") 'turning the switch from on to off clears the toasts of this application, once'
    Assert-That ($script:toastShown.Count -eq 0 -and $script:toastLastEnabled -eq $false) 'after the clear nothing is remembered as shown and the switch is remembered as off'
    $script:calls.Clear()
    Update-Toasts -Outcome (New-Outcome $false @()) -Registered $registered
    Update-Toasts -Outcome (New-Outcome $false @($entryA)) -Registered $registered
    Assert-That ($script:calls.Count -eq 0) 'while the switch stays off nothing is shown and nothing is cleared again, even if incidents are listed'
    Update-Toasts -Outcome (New-Outcome $true @($entryA)) -Registered $registered
    Assert-That (($script:calls -join ';') -ceq "show|$tagA|session-waiting|$aumid") 'turning the switch on again shows the listed incident'

    # A first poll that already says off (a fresh tray) shows nothing and clears nothing.
    Reset-ToastRun
    Update-Toasts -Outcome (New-Outcome $false @($entryA)) -Registered $registered
    Assert-That ($script:calls.Count -eq 0 -and $script:toastLastEnabled -eq $false) 'a first successful poll with the switch off shows nothing'
    # An unknown result between on and off does not count as a change: the clear waits for a successful poll.
    Reset-ToastRun
    Update-Toasts -Outcome (New-Outcome $true @($entryA)) -Registered $registered
    $script:calls.Clear()
    Update-Toasts -Outcome $null -Registered $registered
    Update-Toasts -Outcome (New-Outcome $false @()) -Registered $registered
    Assert-That (($script:calls -join ';') -ceq "clear|$aumid") 'an unknown poll between on and off changes nothing; the clear comes with the next successful poll that says off'

    # A clear that fails is retried by the next successful poll that still says off.
    Reset-ToastRun
    Update-Toasts -Outcome (New-Outcome $true @($entryA)) -Registered $registered
    $script:calls.Clear()
    $script:clearResult = $false
    Update-Toasts -Outcome (New-Outcome $false @()) -Registered $registered
    $script:clearResult = $true
    Update-Toasts -Outcome (New-Outcome $false @()) -Registered $registered
    Assert-That (($script:calls -join ';') -ceq "clear|$aumid;clear|$aumid" -and $script:toastShown.Count -eq 0) 'a failed clear is tried again on the next successful poll'

    # Restart: nothing is stored, so the first successful poll shows a still-open incident again, with the same Tag.
    Reset-ToastRun
    Update-Toasts -Outcome (New-Outcome $true @($entryA)) -Registered $registered
    $firstRunCalls = $script:calls -join ';'
    Reset-ToastRun
    Update-Toasts -Outcome (New-Outcome $true @($entryA)) -Registered $registered
    Assert-That (($script:calls -join ';') -ceq $firstRunCalls -and $firstRunCalls -ceq "show|$tagA|session-waiting|$aumid") 'after a restart the first successful poll shows a still-open incident again with the same Tag, so it replaces the old toast'
    $stored = @(Find-Nodes $script:functionAsts['Update-Toasts'] { param($n) $n -is [System.Management.Automation.Language.CommandAst] -and @('Set-Content', 'Out-File', 'Add-Content', 'Export-Clixml', 'Set-ItemProperty', 'New-ItemProperty') -contains $n.GetCommandName() })
    $storedCalls = @(Find-Nodes $script:functionAsts['Update-Toasts'] { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and @('WriteAllText', 'WriteAllLines', 'WriteAllBytes', 'SetValue', 'CreateSubKey') -contains $n.Member.Value })
    Assert-That ($stored.Count -eq 0 -and $storedCalls.Count -eq 0) 'the notified set is kept in memory only: Update-Toasts writes no file or registry value'

    # No registration: no toast and no state change, however the poll answered.
    Reset-ToastRun
    Update-Toasts -Outcome (New-Outcome $true @($entryA)) -Registered $false
    Update-Toasts -Outcome (New-Outcome $false @()) -Registered $false
    Assert-That ($script:calls.Count -eq 0 -and $script:toastShown.Count -eq 0 -and $null -eq $script:toastLastEnabled) 'without the registration nothing is shown, removed or cleared'
    Update-Toasts -Outcome (New-Outcome $true @($entryA)) -Registered $true
    Assert-That (($script:calls -join ';') -ceq "show|$tagA|session-waiting|$aumid") 'once the registration is present the incident is shown'

    # Same incident listed twice, and entries that fail validation.
    Reset-ToastRun
    $badEntry = New-TestEntry -Id 'not-a-guid'
    Update-Toasts -Outcome (New-Outcome $true @($entryA, $entryA, $badEntry, $null, 'text')) -Registered $registered
    Assert-That (($script:calls -join ';') -ceq "show|$tagA|session-waiting|$aumid") 'an incident listed twice is shown once, and an entry that fails validation is skipped'
    $unbuildable = New-TestEntry -Page 'Sessions'
    Reset-ToastRun
    Update-Toasts -Outcome (New-Outcome $true @($unbuildable)) -Registered $registered
    Assert-That ($script:calls.Count -eq 0 -and $script:toastShown.Count -eq 0) 'an incident whose toast document cannot be built is not shown and not remembered'

    # Failures: a show that fails is not remembered and is tried again; a remove that fails is tried again.
    Reset-ToastRun
    $script:showResult = $false
    Update-Toasts -Outcome (New-Outcome $true @($entryA)) -Registered $registered
    Assert-That ($script:toastShown.Count -eq 0) 'a show that failed is not remembered as shown'
    $script:showResult = $true
    $script:calls.Clear()
    Update-Toasts -Outcome (New-Outcome $true @($entryA)) -Registered $registered
    Assert-That (($script:calls -join ';') -ceq "show|$tagA|session-waiting|$aumid") 'a show that failed is tried again on the next poll'
    $script:removeResult = $false
    $script:calls.Clear()
    Update-Toasts -Outcome (New-Outcome $true @()) -Registered $registered
    Update-Toasts -Outcome (New-Outcome $true @()) -Registered $registered
    Assert-That (($script:calls -join ';') -ceq "remove|$tagA|session-waiting|$aumid;remove|$tagA|session-waiting|$aumid" -and $script:toastShown.ContainsKey($tagA)) 'a remove that failed keeps the incident and is tried again'

    # Overlapping or failing Windows calls never throw into the tick, and one failure does not stop the others.
    $threw = $false
    foreach ($failing in 'show', 'remove', 'clear') {
        Reset-ToastRun
        $script:throwOn = $failing
        try {
            Update-Toasts -Outcome (New-Outcome $true @($entryA, $entryB)) -Registered $registered
            Update-Toasts -Outcome (New-Outcome $true @($entryB)) -Registered $registered
            Update-Toasts -Outcome (New-Outcome $false @()) -Registered $registered
            Update-Toasts -Outcome (New-Outcome $true @($entryC)) -Registered $registered
        } catch { $threw = $true }
    }
    Assert-That (-not $threw) 'a Windows call that throws (show, remove or clear) never throws out of Update-Toasts'
    Reset-ToastRun
    $script:throwOn = 'show'
    Update-Toasts -Outcome (New-Outcome $true @($entryA, $entryB)) -Registered $registered
    Assert-That ($script:calls.Count -eq 2) 'a show that throws for one incident does not stop the next incident from being tried'
    Reset-ToastRun
    Update-Toasts -Outcome (New-Outcome $true @($entryA, $entryB)) -Registered $registered
    $script:calls.Clear()
    $script:throwOn = 'remove'
    Update-Toasts -Outcome (New-Outcome $true @($entryC)) -Registered $registered
    Assert-That ($script:calls.Count -eq 3 -and @($script:calls | Where-Object { $_ -like 'show|*' }).Count -eq 1) 'a remove that throws does not stop the other removes or the show'
    $updateAst = $script:functionAsts['Update-Toasts']
    $windowsCalls = @(Find-Nodes $updateAst { param($n) $n -is [System.Management.Automation.Language.CommandAst] -and @('Invoke-ToastShow', 'Invoke-ToastRemove', 'Invoke-ToastClear') -contains $n.GetCommandName() })
    $unguarded = @($windowsCalls | Where-Object {
        $call = $_
        @(Find-Nodes $updateAst { param($n) $n -is [System.Management.Automation.Language.TryStatementAst] -and $call.Extent.StartOffset -ge $n.Body.Extent.StartOffset -and $call.Extent.EndOffset -le $n.Body.Extent.EndOffset -and $n.CatchClauses.Count -ge 1 }).Count -lt 2
    })
    Assert-That ($windowsCalls.Count -eq 3 -and $unguarded.Count -eq 0) 'each of the three Windows calls in Update-Toasts sits inside its own try and the function-wide try'

    # The plan is a pure decision: it reads its arguments only.
    Assert-That ($script:functionAsts['Get-ToastPlan'].Extent.Text -cnotmatch '\$script:' -and @(Find-Nodes $script:functionAsts['Get-ToastPlan'] { param($n) $n -is [System.Management.Automation.Language.CommandAst] -and @('Invoke-ToastShow', 'Invoke-ToastRemove', 'Invoke-ToastClear') -contains $n.GetCommandName() }).Count -eq 0) 'Get-ToastPlan reads no script variable and calls no Windows function'

    # --- Part 12: the test item ---
    Reset-ToastRun
    Update-Toasts -Outcome (New-Outcome $false @()) -Registered $true
    $testParams = @($script:functionAsts['Invoke-TestNotification'].Parameters | ForEach-Object { $_.Name.VariablePath.UserPath })
    Assert-That (($testParams -join ',') -ceq 'Registered') 'Invoke-TestNotification takes only whether the registration is present: no switch value, no incident, no text'
    Assert-That ($script:functionAsts['New-TestToastXml'].Parameters.Count -eq 0 -and $null -eq $script:functionAsts['New-TestToastXml'].Body.ParamBlock) 'the test document takes no parameter, so no incident or server text can reach it'
    foreach ($fixedName in 'New-TestToastXml', 'Invoke-TestNotification') {
        $scriptVariables = @(Find-Nodes $script:functionAsts[$fixedName] { param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] -and $n.VariablePath.UserPath -cmatch '^script:' } | ForEach-Object { $_.VariablePath.UserPath })
        $unexpected = @($scriptVariables | Where-Object { $_ -cne 'script:toastAumid' })
        Assert-That ($unexpected.Count -eq 0) "$fixedName reads no script state but the application id (not the poll result, the switch or the notified set)"
    }
    $testXml = New-TestToastXml
    $testParsed = ConvertTo-SystemXml $testXml
    $testTexts = if ($testParsed) { @($testParsed.SelectNodes('//text') | ForEach-Object { $_.InnerText }) } else { @() }
    Assert-That ($null -ne $testParsed -and $testTexts.Count -eq 3 -and $testTexts[0] -ceq 'Test notification' -and $testTexts[1] -ceq 'Session Insights' -and $testTexts[2] -ceq 'Click to open the notification settings.') 'the test document holds exactly the fixed text'
    Assert-That ($null -ne $testParsed -and $testParsed.DocumentElement.GetAttribute('launch') -ceq 'session-insights:open?page=settings' -and $testParsed.DocumentElement.GetAttribute('activationType') -ceq 'protocol' -and $testParsed.DocumentElement.Attributes.Count -eq 2) 'the test document opens the settings page through the same protocol link the real toasts use'
    Assert-That ($null -ne $testParsed -and (Test-LinkAccepted $testParsed.DocumentElement.GetAttribute('launch'))) 'the test toast link is in the accepted list of the shared vectors'
    $testElements = if ($testParsed) { @($testParsed.SelectNodes('//*') | ForEach-Object { $_.Name }) } else { @() }
    Assert-That (($testElements -join ',') -ceq 'toast,visual,binding,text,text,text') 'the test document has the same shape as an incident document'
    $testNotification = New-ToastNotification -Xml $testXml -Tag 'test-notification' -Group 'test'
    Assert-That ($null -ne $testNotification) 'Windows accepts the test document as a toast, not shown'

    # Shown with the switch off, shown with it on, never any incident data, never a poll.
    foreach ($switchState in $false, $true, $null) {
        Reset-ToastRun
        $script:toastLastEnabled = $switchState
        $script:toastShown = @{ $tagA = 'session-waiting' }
        $outcomeResult = Invoke-TestNotification -Registered $true
        $shownTest = $script:shownXml.Count -eq 1 -and $script:shownXml[0] -ceq $testXml.GetXml()
        Assert-That ($outcomeResult -ceq 'Shown' -and ($script:calls -join ';') -ceq "show|test-notification|test|$aumid" -and $shownTest) "the test item shows the fixed toast with the fixed Tag and Group (the switch is remembered as: $switchState)"
        Assert-That ($script:toastShown.Count -eq 1 -and $script:toastShown.ContainsKey($tagA) -and $script:toastLastEnabled -eq $switchState) "the test item changes no remembered incident or switch state ($switchState)"
    }
    Reset-ToastRun
    $script:showResult = $false
    Assert-That ((Invoke-TestNotification -Registered $true) -ceq 'Failed') 'a test toast Windows would not show is reported as Failed'
    Reset-ToastRun
    $script:throwOn = 'show'
    $testThrew = $false
    $testThrowResult = $null
    try { $testThrowResult = Invoke-TestNotification -Registered $true } catch { $testThrew = $true }
    Assert-That (-not $testThrew -and $testThrowResult -ceq 'Failed') 'a throwing Windows call is reported as Failed, not thrown'
    Reset-ToastRun
    Assert-That ((Invoke-TestNotification -Registered $false) -ceq 'NotRegistered' -and $script:calls.Count -eq 0) 'without the registration the test item shows nothing and answers NotRegistered, so the tray can tell the user'

    # The tray menu: the item, its place, its handler.
    $menuAdds = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member.Value -ceq 'Add' -and $n.Expression.Extent.Text -ceq '$menu.Items' -and $n.Arguments.Count -eq 1 -and $n.Arguments[0] -is [System.Management.Automation.Language.StringConstantExpressionAst] })
    $menuLabels = @($menuAdds | Sort-Object { $_.Extent.StartOffset } | ForEach-Object { $_.Arguments[0].Value })
    $testIndex = [array]::IndexOf($menuLabels, 'Show a test notification')
    Assert-That ($testIndex -ge 0 -and @($menuLabels | Where-Object { $_ -ceq 'Show a test notification' }).Count -eq 1) 'the tray menu has one item "Show a test notification", added once'
    $testItemHidden = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -ceq '$testNotification.Visible' -and $n.Right.Extent.Text -ceq '$false' })
    Assert-That ($testItemHidden.Count -eq 1) 'the test item is created hidden, so it shows only once the version and install state are known'
    # The visibility rule: preview builds and source installs only, never a plain release, hidden while unknown.
    Assert-That (-not (Get-TestItemVisibility -Version '1.2.3' -SourceInstall $false)) 'a plain x.y.z release does not show the test item'
    Assert-That ((Get-TestItemVisibility -Version '1.2.3-preview' -SourceInstall $false) -eq $true) 'an x.y.z-preview build shows the test item'
    Assert-That (-not (Get-TestItemVisibility -Version $null -SourceInstall $false)) 'an unknown version hides the test item'
    Assert-That (-not (Get-TestItemVisibility -Version '' -SourceInstall $false)) 'an empty version hides the test item'
    Assert-That ((Get-TestItemVisibility -Version '1.2.3' -SourceInstall $true) -eq $true) 'a source install shows the test item, also with a plain x.y.z version'
    Assert-That ((Get-TestItemVisibility -Version '1.2.3-preview' -SourceInstall $true) -eq $true) 'a source install shows the test item, also with a preview version'
    Assert-That (-not (Get-TestItemVisibility -Version '1.2.3-previews' -SourceInstall $false)) 'a version that only starts like a preview does not show the test item'
    Assert-That ($testIndex -gt [array]::IndexOf($menuLabels, 'Open changelog') -and $testIndex -lt [array]::IndexOf($menuLabels, 'Quit Session Insights')) 'the test item sits with the open actions, before the version and update items and the quit item'
    Assert-That (-not $trayText.Contains('Show a test notification...')) 'the test item label follows the menu''s sentence case with no ellipsis'
    $testItemAssign = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and $n.Right.Extent.Text -ceq "`$menu.Items.Add('Show a test notification')" })
    $testItemVariable = if ($testItemAssign.Count -eq 1) { $testItemAssign[0].Left.Extent.Text } else { '' }
    $testHandlers = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member.Value -ceq 'add_Click' -and $testItemVariable -and $n.Expression.Extent.Text -ceq $testItemVariable })
    Assert-That ($testItemAssign.Count -eq 1 -and $testHandlers.Count -eq 1) 'the test item has one click handler'
    if ($testHandlers.Count -eq 1) {
        $handlerText = $testHandlers[0].Arguments[0].Extent.Text
        $handlerCommands = @(Find-Nodes $testHandlers[0] { param($n) $n -is [System.Management.Automation.Language.CommandAst] } | ForEach-Object { $_.GetCommandName() })
        Assert-That (@($handlerCommands | Where-Object { $_ -ceq 'Invoke-TestNotification' }).Count -eq 1 -and @($handlerCommands | Where-Object { $_ -ceq 'Open-Dashboard' -or $_ -ceq 'Get-LaunchUrl' -or $_ -ceq 'Read-ApiToken' }).Count -eq 0) 'the test item handler runs Invoke-TestNotification and never opens the dashboard or builds an address'
        Assert-That ($handlerText -cnotmatch 'pollOutcome|toastLastEnabled|toastShown|Enabled') 'the test item handler does not look at the poll result or the switch, so it works with the switch off'
        Assert-That ($handlerText -cmatch 'Run Setup again' -and $handlerText -cmatch 'NotRegistered') 'when the registration is missing the handler shows a balloon that tells the user to run Setup again'
        Assert-That (@(Find-Nodes $testHandlers[0] { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member.Value -ceq 'ShowBalloonTip' }).Count -eq 2) 'the handler shows a balloon for NotRegistered and one for a failed show, and stays silent only after a shown toast'
    }
    # The source-install signal is a marker file that install-task.ps1 writes next to the tray; no marker means a release install.
    $markerFolder = Join-Path ([System.IO.Path]::GetTempPath()) ('si-marker-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $markerFolder | Out-Null
    try {
        Assert-That (-not (Test-SourceInstallMarker -AppFolder $markerFolder)) 'a folder without the marker is not a source install'
        Assert-That (-not (Test-SourceInstallMarker -AppFolder (Join-Path $markerFolder 'missing'))) 'a missing folder is not a source install'
        New-Item -ItemType Directory -Path (Join-Path $markerFolder 'source-install.marker') | Out-Null
        Assert-That (-not (Test-SourceInstallMarker -AppFolder $markerFolder)) 'a folder named like the marker is not the marker'
        Remove-Item -LiteralPath (Join-Path $markerFolder 'source-install.marker') -Recurse
        Set-Content -LiteralPath (Join-Path $markerFolder 'source-install.marker') -Value 'x'
        Assert-That ((Test-SourceInstallMarker -AppFolder $markerFolder) -eq $true) 'a folder with the marker file is a source install'
        Assert-That ((Get-TestItemVisibility -Version '1.0.0' -SourceInstall (Test-SourceInstallMarker -AppFolder $markerFolder)) -eq $true) 'a marked install shows the test item with a plain version'
        Remove-Item -LiteralPath (Join-Path $markerFolder 'source-install.marker')
        Assert-That (-not (Get-TestItemVisibility -Version '1.0.0' -SourceInstall (Test-SourceInstallMarker -AppFolder $markerFolder))) 'an unmarked plain release does not show the test item'
        Assert-That ((Get-TestItemVisibility -Version '1.0.0-preview' -SourceInstall (Test-SourceInstallMarker -AppFolder $markerFolder)) -eq $true) 'an unmarked preview build shows the test item'
    } finally {
        Remove-Item -LiteralPath $markerFolder -Recurse -Force -ErrorAction SilentlyContinue
    }
    $visibilityAssigns = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -ceq '$script:testNotification.Visible' })
    $visibilityFromRule = @($visibilityAssigns | Where-Object { $_.Right.Extent.Text -cmatch 'Get-TestItemVisibility -Version \$result\.CurrentVersion -SourceInstall \(Test-SourceInstallMarker -AppFolder \$PSScriptRoot\)' })
    Assert-That ($visibilityAssigns.Count -eq 1 -and $visibilityFromRule.Count -eq 1) 'the test item visibility is set once, from the rule, when the version and install state are read'
    Assert-That (@(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -ceq 'Open-Dashboard' }).Count -eq 4) 'Open-Dashboard is called exactly four times (the three clicks and the pending open)'

    # --- Part 13: the tick ---
    $tickCalls = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member.Value -ceq 'add_Tick' -and $n.Expression.Extent.Text -ceq '$pollTimer' })
    Assert-That ($tickCalls.Count -eq 1) 'the poll timer has one tick handler'
    if ($tickCalls.Count -eq 1) {
        $tick = $tickCalls[0]
        $tickCommands = @(Find-Nodes $tick { param($n) $n -is [System.Management.Automation.Language.CommandAst] })
        $names = @($tickCommands | ForEach-Object { $_.GetCommandName() })
        $completeCalls = @($tickCommands | Where-Object { $_.GetCommandName() -ceq 'Complete-NotificationPoll' })
        $toastCalls = @($tickCommands | Where-Object { $_.GetCommandName() -ceq 'Update-Toasts' })
        Assert-That ($completeCalls.Count -eq 1 -and $toastCalls.Count -eq 1 -and $toastCalls[0].Extent.StartOffset -gt $completeCalls[0].Extent.StartOffset) 'the tick applies the toasts once, after it has taken the finished poll'
        $outcomeArgs = @($toastCalls[0].CommandElements | Where-Object { $_.Extent.Text -ceq '$script:pollOutcome' })
        Assert-That ($outcomeArgs.Count -eq 1) 'the tick hands Update-Toasts the poll outcome and nothing derived from it'
        $guardIf = @(Find-Nodes $tick { param($n) $n -is [System.Management.Automation.Language.IfStatementAst] -and $n.Clauses[0].Item2.Extent.Text -match 'Update-Toasts' })
        Assert-That ($guardIf.Count -ge 1 -and $guardIf[0].Clauses[0].Item1.Extent.Text -match 'notificationPoll') 'the tick applies the toasts only when a poll just finished, not on every tick'
        Assert-That (@($names | Where-Object { @('Invoke-ToastShow', 'Invoke-ToastRemove', 'Invoke-ToastClear', 'Invoke-TestNotification') -ccontains $_ }).Count -eq 0) 'the tick calls no Windows toast function directly'
        $statusCalls = @($tickCommands | Where-Object { $_.GetCommandName() -ceq 'Update-NotificationStatus' })
        $stateCalls = @($tickCommands | Where-Object { $_.GetCommandName() -ceq 'Get-WindowsNotificationState' })
        Assert-That ($statusCalls.Count -eq 1 -and $stateCalls.Count -eq 1) 'the tick writes the status file from the Windows state, once'
        Assert-That ($stateCalls.Count -eq 1 -and $stateCalls[0].Extent.Text -match '\$script:toastAumid' -and $stateCalls[0].Extent.Text -match '\$PSScriptRoot') 'the Windows state is read for this folder and the toast application id'
        Assert-That ($tick.Extent.Text -cnotmatch '(?i)token') 'the tick handler never mentions a token'
    }
    foreach ($statusName in 'Update-Toasts', 'Invoke-TestNotification', 'Update-NotificationStatus') {
        Assert-That (@(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.CommandAst] -and $n.GetCommandName() -ceq $statusName }).Count -ge 1) "$statusName is called from the tray"
    }

    # --- Part 14: -ClearNotifications, the uninstaller's switch (a permanent contract) ---
    $clearParams = @($trayAst.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -ceq 'ClearNotifications' })
    Assert-That ($clearParams.Count -eq 1 -and $clearParams[0].StaticType -eq [System.Management.Automation.SwitchParameter]) 'CONTRACT: tray.ps1 declares a switch parameter named ClearNotifications (an uninstaller of any earlier version may call it)'
    Assert-That ($clearParams.Count -eq 1 -and $clearParams[0].DefaultValue -eq $null -and $clearParams[0].Attributes.Count -eq 1) 'CONTRACT: ClearNotifications is a plain switch with no default and no other attribute'
    $clearBlocks = @($trayAst.EndBlock.Statements | Where-Object { $_ -is [System.Management.Automation.Language.IfStatementAst] -and $_.Clauses.Count -eq 1 -and $_.Clauses[0].Item1.Extent.Text -ceq '$ClearNotifications' })
    Assert-That ($clearBlocks.Count -eq 1) 'CONTRACT: tray.ps1 branches on ClearNotifications once, at script level'
    if ($clearBlocks.Count -eq 1) {
        $clearBody = $clearBlocks[0].Clauses[0].Item2
        $clearStatements = @($clearBody.Statements)
        $clearCommandsInBody = @(Find-Nodes $clearBody { param($n) $n -is [System.Management.Automation.Language.CommandAst] } | ForEach-Object { $_.GetCommandName() })
        $exits = @(Find-Nodes $clearBody { param($n) $n -is [System.Management.Automation.Language.ExitStatementAst] })
        Assert-That ($clearStatements.Count -eq 2 -and $clearCommandsInBody.Count -eq 1 -and $clearCommandsInBody[0] -ceq 'Invoke-ToastClear' -and $exits.Count -eq 1 -and $clearStatements[1] -is [System.Management.Automation.Language.ExitStatementAst]) 'CONTRACT: the ClearNotifications branch clears the toasts of this application and exits, and does nothing else'
        Assert-That ($exits.Count -eq 1 -and $exits[0].Pipeline.Extent.Text -ceq '0') 'CONTRACT: the ClearNotifications branch exits with 0 even if Windows refused the clear, so an uninstall never fails on it'
        Assert-That ($clearBody.Extent.Text -match '\$script:toastAumid') 'the ClearNotifications branch clears the toast application id of the tray'
        $branchStart = $clearBlocks[0].Extent.StartOffset
        $firstTrayThing = @('$notify = New-Object', '$menu = New-Object', '$timer = New-Object', '$pollTimer = New-Object', '[System.Windows.Forms.Application]::Run()', '[void] (Start-NotificationPoll', '& $startProbe', '& $script:startUpdateCheck') | ForEach-Object { $trayText.IndexOf($_) }
        Assert-That (@($firstTrayThing | Where-Object { $_ -lt 0 }).Count -eq 0 -and @($firstTrayThing | Where-Object { $_ -lt $branchStart }).Count -eq 0) 'CONTRACT: the ClearNotifications branch comes before the tray icon, the menu, every timer and the first probe or poll'
        $clearFunctionEnd = $script:functionAsts['Invoke-ToastClear'].Extent.EndOffset
        Assert-That ($branchStart -gt $clearFunctionEnd) 'the ClearNotifications branch comes after Invoke-ToastClear is defined'
    }
    # Run for real: a copy of tray.ps1 with a throwaway application id, so no real toast is touched. A tray that started would
    # run until it is killed; the switch must end the process by itself, with exit code 0.
    $clearRun = Join-Path $tempRoot 'clear-run'
    New-Item -ItemType Directory -Path $clearRun | Out-Null
    $copyText = $trayText.Replace("'SessionInsights.Desktop'", "'$throwawayAumid'")
    Assert-That ($copyText -cne $trayText -and $copyText -cnotmatch 'SessionInsights\.Desktop') 'test setup: the copy of tray.ps1 uses the throwaway application id'
    $copyPath = Join-Path $clearRun 'tray.ps1'
    [System.IO.File]::WriteAllText($copyPath, $copyText, [System.Text.UTF8Encoding]::new($true))
    $startInfo = New-Object System.Diagnostics.ProcessStartInfo
    $startInfo.FileName = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $startInfo.Arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + $copyPath + '" -ClearNotifications'
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.WorkingDirectory = $clearRun
    $clearProcess = [System.Diagnostics.Process]::Start($startInfo)
    $ended = $clearProcess.WaitForExit(90000)
    if (-not $ended) { try { $clearProcess.Kill() } catch { } }
    $clearExit = if ($ended) { $clearProcess.ExitCode } else { -1 }
    $clearProcess.Dispose()
    Assert-That ($ended) 'tray.ps1 -ClearNotifications ends by itself (no tray was started)'
    Assert-That ($ended -and $clearExit -eq 0) 'tray.ps1 -ClearNotifications exits with 0'
} finally {
    $env:SessionInsights__DataRoot = $savedDataRoot
    try { [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($registryRoot, $false) } catch { }
    if (Test-Path -LiteralPath $tempRoot) { Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue }
}

Write-Host "Assertions run: $($script:assertionCount)"
if ($script:failures.Count -gt 0) {
    Write-Host "Tray toast tests failed: $($script:failures.Count) assertion(s)."
    exit 1
}
Write-Host 'Tray toast tests passed.'
