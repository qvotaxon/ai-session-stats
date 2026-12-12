<#
.SYNOPSIS
  Tests how the launchers (tray.ps1 and start-session-insights.ps1) build the dashboard URL and when they open it.
.DESCRIPTION
  Plain script with a local Assert, like the other PowerShell tests here. It parses both launchers (AST), runs the
  URL builder against a temporary data root with made-up tokens, and checks the wiring structurally. Assertion
  messages never carry a URL or a token.
#>
$ErrorActionPreference = 'Stop'

$scriptsRoot = Split-Path -Parent $PSScriptRoot
$trayPath = Join-Path $scriptsRoot 'tray.ps1'
$launcherPath = Join-Path $scriptsRoot 'start-session-insights.ps1'

$script:failures = New-Object System.Collections.Generic.List[string]

$script:assertionCount = 0

function Assert-That([bool] $Condition, [string] $Message) {
    $script:assertionCount++
    if (-not $Condition) {
        $script:failures.Add($Message)
        Write-Host "FAIL: $Message"
    }
}

function New-TestToken {
    $bytes = New-Object byte[] 32
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    return [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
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

function Find-Functions($Ast, [string] $Name) {
    return @(Find-Nodes $Ast { param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $Name })
}

function Find-Commands($Ast, [string[]] $Names) {
    return @(Find-Nodes $Ast {
            param($n)
            $n -is [System.Management.Automation.Language.CommandAst] -and ($Names -contains $n.GetCommandName())
        })
}

function Test-Inside($Node, $Container) {
    return ($Node.Extent.StartOffset -ge $Container.Extent.StartOffset) -and ($Node.Extent.EndOffset -le $Container.Extent.EndOffset)
}

# Value of -Name <value> on a command, or $null when the parameter is absent.
function Get-NamedArgument($Command, [string] $Name) {
    $elements = $Command.CommandElements
    for ($i = 0; $i -lt $elements.Count; $i++) {
        $element = $elements[$i]
        if ($element -is [System.Management.Automation.Language.CommandParameterAst] -and $element.ParameterName -eq $Name) {
            if ($element.Argument) { return $element.Argument }
            if ($i + 1 -lt $elements.Count) { return $elements[$i + 1] }
        }
    }
    return $null
}

# Every [System.Diagnostics.Process]::Start(...) call.
function Find-ProcessStarts($Ast) {
    return @(Find-Nodes $Ast {
            param($n)
            $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and
            $n.Static -and $n.Member.Value -eq 'Start' -and
            $n.Expression -is [System.Management.Automation.Language.TypeExpressionAst] -and
            $n.Expression.TypeName.Name -match '(^|\.)Process$'
        })
}

# Every assignment whose left side is exactly the given text, for example '$psi.FileName'.
function Find-Assignments($Ast, [string] $LeftText) {
    return @(Find-Nodes $Ast {
            param($n)
            $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -ceq $LeftText
        })
}

# Checks the one way a launcher opens the dashboard: the URL goes from Get-LaunchUrl's return value straight into
# ProcessStartInfo.FileName and the process API starts it. No command ever receives the URL as a parameter value.
function Test-Opener([string] $File, $Ast) {
    $creations = Find-Assignments $Ast '$psi'
    $fileNames = Find-Assignments $Ast '$psi.FileName'
    $shell = Find-Assignments $Ast '$psi.UseShellExecute'
    $starts = Find-ProcessStarts $Ast
    $urlCalls = Find-Commands $Ast @('Get-LaunchUrl')
    Assert-That ($creations.Count -eq 1 -and $fileNames.Count -eq 1 -and $shell.Count -eq 1 -and $starts.Count -eq 1) "$File has exactly one ProcessStartInfo, one FileName, one UseShellExecute and one Process.Start"
    Assert-That ($urlCalls.Count -eq 1) "$File calls Get-LaunchUrl exactly once"
    if ($creations.Count -ne 1 -or $fileNames.Count -ne 1 -or $shell.Count -ne 1 -or $starts.Count -ne 1 -or $urlCalls.Count -ne 1) { return }

    Assert-That ($creations[0].Right.Extent.Text -ceq '[System.Diagnostics.ProcessStartInfo]::new()') "$File creates the ProcessStartInfo with its own constructor call"
    Assert-That ($shell[0].Right.Extent.Text -ceq '$true') "$File sets UseShellExecute to true"
    $right = $fileNames[0].Right
    Assert-That ($right -is [System.Management.Automation.Language.PipelineAst] -and $right.PipelineElements.Count -eq 1 -and [object]::ReferenceEquals($right.PipelineElements[0], $urlCalls[0])) "$File assigns the Get-LaunchUrl return value directly to FileName"
    Assert-That ($starts[0].Arguments.Count -eq 1 -and $starts[0].Arguments[0].Extent.Text -ceq '$psi') "$File passes the ProcessStartInfo, and nothing else, to Process.Start"
    $statements = Find-Nodes $Ast { param($n) $n -is [System.Management.Automation.Language.PipelineAst] -and $n.Extent.Text -ceq '[void][System.Diagnostics.Process]::Start($psi)' }
    Assert-That ($statements.Count -eq 1) "$File discards the Process.Start result in a statement of its own"
    Assert-That ([object]::ReferenceEquals($creations[0].Parent, $fileNames[0].Parent) -and [object]::ReferenceEquals($creations[0].Parent, $shell[0].Parent)) "$File sets up the ProcessStartInfo in one block"
    Assert-That ($creations[0].Extent.StartOffset -lt $fileNames[0].Extent.StartOffset -and $fileNames[0].Extent.StartOffset -lt $shell[0].Extent.StartOffset -and $shell[0].Extent.StartOffset -lt $starts[0].Extent.StartOffset) "$File creates, fills and then starts the ProcessStartInfo in that order"
    Assert-That ((Test-Inside $starts[0] $creations[0].Parent) -and (Test-Inside $creations[0] $creations[0].Parent)) "$File starts the process in the block that set it up"

    # The URL is never a parameter value: no command gets Get-LaunchUrl, Read-ApiToken, the URL variables or FileName as an argument,
    # nor a variable that was assigned from any of those (copies are followed until the set stops growing).
    # The token's own origin is a source too: the file-content readers this test knows (the .NET calls ReadAllText, ReadAllLines,
    # ReadAllBytes, ReadLines, OpenText and OpenRead, and Get-Content with its aliases gc, cat and type), and $Matches, which
    # holds the token after a -cmatch. Paths (Join-Path and the variables holding them) are not sources, only content is.
    $forbidden = @('url', 'fallback', 'token', 'psi', 'matches')
    $isSource = {
        param($m, $names)
        ($m -is [System.Management.Automation.Language.VariableExpressionAst] -and $names -contains ($m.VariablePath.UserPath -replace '^[A-Za-z]+:', '').ToLowerInvariant()) -or
        ($m -is [System.Management.Automation.Language.MemberExpressionAst] -and $m.Member.Value -eq 'FileName') -or
        ($m -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and @('ReadAllText', 'ReadAllLines', 'ReadAllBytes', 'ReadLines', 'OpenText', 'OpenRead') -contains [string] $m.Member.Value) -or
        ($m -is [System.Management.Automation.Language.CommandAst] -and @('Get-LaunchUrl', 'Read-ApiToken', 'Get-Content', 'gc', 'cat', 'type') -contains $m.GetCommandName())
    }
    # Copies are made by assignment (the left side becomes forbidden), by a foreach loop over a forbidden value (the loop
    # variable becomes forbidden) and by a method call that receives a forbidden value, such as $list.Add($url) (the
    # variable the method is called on becomes forbidden, and so do its elements).
    $copyPairs = New-Object System.Collections.Generic.List[object]
    foreach ($assignment in (Find-Nodes $Ast { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] })) {
        $copyPairs.Add(@($assignment.Right, $assignment.Left))
    }
    foreach ($loop in (Find-Nodes $Ast { param($n) $n -is [System.Management.Automation.Language.ForEachStatementAst] })) {
        $copyPairs.Add(@($loop.Condition, $loop.Variable))
    }
    foreach ($call in (Find-Nodes $Ast { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Arguments.Count -gt 0 })) {
        $copyPairs.Add(@($call.Arguments, $call.Expression))
    }
    do {
        $before = $forbidden.Count
        foreach ($pair in $copyPairs) {
            $names = $forbidden
            $copies = @(foreach ($from in @($pair[0])) { Find-Nodes $from { param($m) & $isSource $m $names } })
            if ($copies.Count -eq 0) { continue }
            foreach ($target in @(Find-Nodes $pair[1] { param($m) $m -is [System.Management.Automation.Language.VariableExpressionAst] })) {
                $name = ($target.VariablePath.UserPath -replace '^[A-Za-z]+:', '').ToLowerInvariant()
                if ($forbidden -notcontains $name) { $forbidden += $name }
            }
        }
    } while ($forbidden.Count -gt $before)
    $commands = Find-Nodes $Ast { param($n) $n -is [System.Management.Automation.Language.CommandAst] }
    $passed = @($commands | Where-Object {
            $command = $_
            $names = $forbidden
            @($command.CommandElements | Select-Object -Skip 1 | ForEach-Object {
                    Find-Nodes $_ { param($m) & $isSource $m $names }
                }).Count -gt 0
        })
    Assert-That ($passed.Count -eq 0) "$File passes no URL, token or ProcessStartInfo to any command as a parameter value"

    # A value piped into a command binds a parameter just as an argument does: nothing before a command in a pipeline may be a source.
    $piped = @(Find-Nodes $Ast { param($n) $n -is [System.Management.Automation.Language.PipelineAst] -and $n.PipelineElements.Count -gt 1 } | Where-Object {
            $elements = @($_.PipelineElements)
            $names = $forbidden
            $hit = $false
            for ($i = 1; $i -lt $elements.Count; $i++) {
                if ($elements[$i] -isnot [System.Management.Automation.Language.CommandAst]) { continue }
                for ($j = 0; $j -lt $i; $j++) {
                    if (@(Find-Nodes $elements[$j] { param($m) & $isSource $m $names }).Count -gt 0) { $hit = $true }
                }
            }
            $hit
        })
    Assert-That ($piped.Count -eq 0) "$File pipes no URL, token or ProcessStartInfo into any command"

    # The two checks above list the ways a value can leave; this one lists the only places it may appear, so a sink nobody
    # thought of (redirection, a bare statement, a method call, interpolation in another statement) fails too. Every
    # source (the URL values, FileName, the token, and every copy found above) must sit in one of the allowed positions.
    $sources = @(Find-Nodes $Ast { param($m) & $isSource $m $forbidden })
    $misplaced = @($sources | Where-Object { -not (Test-AllowedSourcePosition $_) })
    Assert-That ($misplaced.Count -eq 0) "$File uses the URL, token and ProcessStartInfo only in the opener's FileName assignment and Process.Start call, in Get-LaunchUrl and in Read-ApiToken"
}

# True when the source node sits in an allowed position. Walks from the node up to the statement that holds it; every
# step must be a plain value step (no command argument, no pipeline element, no redirection, no method call, no
# sub-expression), and the statement must be one of the allowed shapes.
function Test-AllowedSourcePosition($Source) {
    $language = 'System.Management.Automation.Language'
    $commandAst = [type] "$language.CommandAst"
    if ($Source -is $commandAst -and $Source.Redirections.Count -gt 0) { return $false }

    $function = $Source.Parent
    while ($function -and $function -isnot [type] "$language.FunctionDefinitionAst") { $function = $function.Parent }
    $inBuilder = $function -and @('Get-LaunchUrl', 'Read-ApiToken') -contains $function.Name

    $child = $Source
    $node = $Source.Parent
    while ($node) {
        $name = $node.GetType().Name
        if ($name -eq 'AssignmentStatementAst') {
            $leftText = $node.Left.Extent.Text
            $rightText = $node.Right.Extent.Text
            # Only a plain local variable may take a value: not $env:, $global:, $script:, a property or an index.
            if ($inBuilder -and $node.Left -is [type] "$language.VariableExpressionAst" -and -not $node.Left.Splatted -and $node.Left.VariablePath.IsUnqualified -and @('Equals', 'PlusEquals') -contains [string] $node.Operator) { return $true }
            if ($leftText -ceq '$psi' -and $rightText -ceq '[System.Diagnostics.ProcessStartInfo]::new()') { return $true }
            if ($leftText -ceq '$psi.UseShellExecute' -and $rightText -ceq '$true') { return $true }
            if ($leftText -ceq '$psi.FileName' -and $node.Right -is [type] "$language.PipelineAst" -and $node.Right.PipelineElements.Count -eq 1 -and
                $node.Right.PipelineElements[0] -is $commandAst -and $node.Right.PipelineElements[0].GetCommandName() -eq 'Get-LaunchUrl' -and $node.Right.PipelineElements[0].Redirections.Count -eq 0) { return $true }
            return $false
        }
        if ($name -eq 'ReturnStatementAst') { return $inBuilder }
        if ($name -eq 'PipelineAst') {
            if ($node.Parent -is [type] "$language.IfStatementAst") { return ($inBuilder -and $node.PipelineElements.Count -eq 1) }
            if ($node.PipelineElements.Count -ne 1) { return $false }
            $isStart = $node.Extent.Text -ceq '[void][System.Diagnostics.Process]::Start($psi)'
            $isStatement = $node.Parent -is [type] "$language.StatementBlockAst" -or $node.Parent -is [type] "$language.NamedBlockAst"
            if ($isStart -and $isStatement) { return $true }
        }
        elseif ($name -eq 'CommandExpressionAst') {
            if ($node.Redirections.Count -gt 0) { return $false }
        }
        elseif (@('ExpandableStringExpressionAst', 'BinaryExpressionAst', 'UnaryExpressionAst', 'ParenExpressionAst', 'MemberExpressionAst', 'ConvertExpressionAst', 'InvokeMemberExpressionAst') -notcontains $name) {
            return $false
        }
        # The one method call a builder function may make on a value is .Trim() with no arguments, on the value itself.
        $isTrim = $name -eq 'InvokeMemberExpressionAst' -and $inBuilder -and $node.Member.Value -ceq 'Trim' -and $node.Arguments.Count -eq 0 -and [object]::ReferenceEquals($node.Expression, $child)
        if ($name -eq 'InvokeMemberExpressionAst' -and -not $isTrim -and $node.Extent.Text -cne '[System.Diagnostics.Process]::Start($psi)') { return $false }
        if ($name -eq 'ConvertExpressionAst' -and $node.Extent.Text -cne '[void][System.Diagnostics.Process]::Start($psi)') { return $false }
        $child = $node
        $node = $node.Parent
    }
    return $false
}

function Test-ScriptServerUpAssignment($Ast, [scriptblock] $Predicate) {
    $assignments = Find-Nodes $Ast {
        param($n)
        $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and
        $n.Left -is [System.Management.Automation.Language.VariableExpressionAst] -and
        $n.Left.VariablePath.UserPath -eq 'script:serverUp'
    }
    return @($assignments | Where-Object { & $Predicate $_ })
}

function Get-HandlerBlock($Ast, [string] $Target, [string] $Event) {
    $calls = Find-Nodes $Ast {
        param($n)
        $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and
        $n.Member.Value -eq $Event -and $n.Expression.Extent.Text -eq $Target
    }
    if ($calls.Count -ne 1) { return $null }
    $block = @($calls[0].Arguments | Where-Object { $_ -is [System.Management.Automation.Language.ScriptBlockExpressionAst] })
    if ($block.Count -ne 1) { return $null }
    return $block[0]
}

# A function copy made from text has no script folder, so the builder cases give it one: the text under test with
# $PSScriptRoot replaced by a fixed application folder. The wiring checks read the unreplaced source.
$script:appRoot = 'C:\app'
function Use-AppRoot([string] $FunctionText) {
    return $FunctionText.Replace('$PSScriptRoot', "'$($script:appRoot)'")
}

# Stands in for Test-InstalledServerListening, so the URL builder cases never look at the real listener on the port.
$script:ownerCalls = New-Object System.Collections.ArrayList
$script:ownerResult = $true
$script:ownerStubText = @'
function Test-InstalledServerListening([int] $Port, [string] $ServerExe) {
    [void] $script:ownerCalls.Add(@($Port, $ServerExe))
    return $script:ownerResult
}
'@

# Runs the URL builder copies in the calling function's own scope, so each case sees only its own text.
function Invoke-BuilderCases([string] $Label, [string] $FunctionText, [string] $DataRoot) {
    . ([scriptblock]::Create((Use-AppRoot $FunctionText)))
    . ([scriptblock]::Create($script:ownerStubText))
    $script:ownerCalls.Clear()
    $script:ownerResult = $true
    $tokenFile = Join-Path $DataRoot 'token'
    $starting = 'file:///C:/app/wwwroot/starting.html'
    $valid = New-TestToken

    [System.IO.File]::WriteAllText($tokenFile, $valid)
    $up = @(Get-LaunchUrl -Port 5180 -Path '' -ServerUp $true -StartingPageUri $starting *>&1)
    Assert-That ($up.Count -eq 1 -and $up[0] -is [string]) "$Label up: one string output"
    Assert-That ($up[0] -ceq "http://127.0.0.1:5180/#token=$valid") "$Label up with a valid token file: dashboard root with the token fragment"

    $changelog = @(Get-LaunchUrl -Port 5180 -Path 'changelog' -ServerUp $true -StartingPageUri $starting *>&1)
    Assert-That ($changelog[0] -ceq "http://127.0.0.1:5180/changelog#token=$valid") "$Label up, changelog: /changelog path with the token fragment"

    $other = @(Get-LaunchUrl -Port 5180 -Path 'sessions' -ServerUp $true -StartingPageUri $starting *>&1)
    Assert-That ($other[0] -ceq "http://127.0.0.1:5180/#token=$valid") "$Label up, unknown path: treated as empty"

    $port = @(Get-LaunchUrl -Port 1234 -Path '' -ServerUp $true -StartingPageUri $starting *>&1)
    Assert-That ($port[0] -ceq "http://127.0.0.1:1234/#token=$valid") "$Label up, port 1234: uses the port"

    [System.IO.File]::WriteAllText($tokenFile, "`r`n$valid`r`n")
    $padded = @(Get-LaunchUrl -Port 5180 -Path '' -ServerUp $true -StartingPageUri $starting *>&1)
    Assert-That ($padded[0] -ceq "http://127.0.0.1:5180/#token=$valid") "$Label up, CRLF-padded token file: accepted after trim"

    $read = @(Read-ApiToken *>&1)
    Assert-That ($read.Count -eq 1 -and $read[0] -is [string] -and $read[0] -ceq $valid) "$Label Read-ApiToken: one string output"

    $badValues = [ordered]@{
        'too short'   = $valid.Substring(0, 42)
        'too long'    = $valid + 'A'
        'plus sign'   = '+' + $valid.Substring(1)
        'dot'         = '.' + $valid.Substring(1)
        'empty'       = ''
    }
    foreach ($name in $badValues.Keys) {
        [System.IO.File]::WriteAllText($tokenFile, $badValues[$name])
        $bad = @(Get-LaunchUrl -Port 5180 -Path '' -ServerUp $true -StartingPageUri $starting *>&1)
        Assert-That ($bad[0] -ceq 'http://127.0.0.1:5180/') "$Label up, token file ${name}: no fragment"
        $badChangelog = @(Get-LaunchUrl -Port 5180 -Path 'changelog' -ServerUp $true -StartingPageUri $starting *>&1)
        Assert-That ($badChangelog[0] -ceq 'http://127.0.0.1:5180/changelog') "$Label up, changelog, token file ${name}: no fragment"
        $badRead = @(Read-ApiToken *>&1)
        Assert-That ($badRead.Count -eq 1 -and $null -eq $badRead[0]) "$Label Read-ApiToken, token file ${name}: one null output"
    }

    Remove-Item -LiteralPath $tokenFile -Force
    $missing = @(Get-LaunchUrl -Port 5180 -Path '' -ServerUp $true -StartingPageUri $starting *>&1)
    Assert-That ($missing.Count -eq 1 -and $missing[0] -ceq 'http://127.0.0.1:5180/') "$Label up, missing token file: no fragment"
    $missingRead = @(Read-ApiToken *>&1)
    Assert-That ($missingRead.Count -eq 1 -and $null -eq $missingRead[0]) "$Label Read-ApiToken, missing token file: one null output"

    [System.IO.File]::WriteAllText($tokenFile, $valid)
    $down = @(Get-LaunchUrl -Port 5180 -Path '' -ServerUp $false -StartingPageUri $starting *>&1)
    Assert-That ($down.Count -eq 1 -and $down[0] -is [string]) "$Label down: one string output"
    Assert-That ($down[0] -ceq "$starting#port=5180") "$Label down with a valid token file: starting page with the port only"
    Assert-That (-not $down[0].Contains($valid)) "$Label down with a valid token file: result does not contain the token"
    $downChangelog = @(Get-LaunchUrl -Port 5180 -Path 'changelog' -ServerUp $false -StartingPageUri $starting *>&1)
    Assert-That ($downChangelog[0] -ceq "$starting#port=5180&path=changelog") "$Label down, changelog: starting page with port and path"
    Assert-That (-not $downChangelog[0].Contains($valid)) "$Label down, changelog: result does not contain the token"

    # The server answering is not enough: the process listening on the port must be the installed server.
    $script:ownerCalls.Clear()
    $checked = @(Get-LaunchUrl -Port 4321 -Path '' -ServerUp $true -StartingPageUri $starting *>&1)
    Assert-That ($script:ownerCalls.Count -eq 1 -and $script:ownerCalls[0][0] -eq 4321 -and $script:ownerCalls[0][1] -ceq (Join-Path $script:appRoot 'SessionInsights.Web.exe')) "$Label up: the listener check gets the port and the installed server path"
    Assert-That ($checked.Count -eq 1 -and $checked[0] -ceq "http://127.0.0.1:4321/#token=$valid") "$Label up, listener is the installed server: dashboard with the token fragment"

    $script:ownerResult = $false
    $foreign = @(Get-LaunchUrl -Port 5180 -Path '' -ServerUp $true -StartingPageUri $starting *>&1)
    Assert-That ($foreign.Count -eq 1 -and $foreign[0] -ceq "$starting#port=5180") "$Label up, listener is not the installed server: starting page with the port only"
    Assert-That (-not $foreign[0].Contains($valid)) "$Label up, listener is not the installed server: result does not contain the token"
    $foreignChangelog = @(Get-LaunchUrl -Port 5180 -Path 'changelog' -ServerUp $true -StartingPageUri $starting *>&1)
    Assert-That ($foreignChangelog.Count -eq 1 -and $foreignChangelog[0] -ceq "$starting#port=5180&path=changelog") "$Label up, changelog, listener is not the installed server: starting page with port and path"

    # The token file is not read at all when the listener is not the installed server.
    $script:tokenReads = 0
    & {
        function Read-ApiToken { $script:tokenReads++; return $null }
        $script:ownerResult = $false
        [void] (Get-LaunchUrl -Port 5180 -Path '' -ServerUp $true -StartingPageUri $starting)
        $readsWhenForeign = $script:tokenReads
        $script:ownerResult = $true
        [void] (Get-LaunchUrl -Port 5180 -Path '' -ServerUp $true -StartingPageUri $starting)
        Assert-That ($readsWhenForeign -eq 0) "$Label up, listener is not the installed server: the token file is not read"
        Assert-That ($script:tokenReads -eq 1) "$Label up, listener is the installed server: the token file is read once"
    }
    $script:ownerResult = $true

    # -Page: a page from the shared grammar gives its route, with the token fragment and no query.
    $sessionId = '0a1b2c3d-4e5f-6789-abcd-ef0123456789'
    $pageRoutes = [ordered]@{
        'sessions'              = 'sessions'
        'settings'              = 'settings'
        'changelog'             = 'changelog'
        "session/$sessionId"    = "sessions/$sessionId"
    }
    $pageUrls = @()
    foreach ($pageName in $pageRoutes.Keys) {
        $paged = @(Get-LaunchUrl -Port 5180 -Path '' -Page $pageName -ServerUp $true -StartingPageUri $starting *>&1)
        $pageUrls += $paged[0]
        Assert-That ($paged.Count -eq 1 -and $paged[0] -ceq "http://127.0.0.1:5180/$($pageRoutes[$pageName])#token=$valid") "$Label up, -Page ${pageName}: its route with the token fragment"
    }
    # An invalid -Page gives what -Path '' gives, even when -Path asks for something else.
    $rootUrl = "http://127.0.0.1:5180/#token=$valid"
    foreach ($badPage in @('Sessions', 'sessions/', 'x', 'sessions?a=b', "session/$sessionId/x", '%73essions', 'machine')) {
        $badPaged = @(Get-LaunchUrl -Port 5180 -Path '' -Page $badPage -ServerUp $true -StartingPageUri $starting *>&1)
        Assert-That ($badPaged.Count -eq 1 -and $badPaged[0] -ceq $rootUrl) "$Label up, invalid -Page ${badPage}: same as -Path ''"
    }
    $badPagedChangelog = @(Get-LaunchUrl -Port 5180 -Path 'changelog' -Page 'Settings' -ServerUp $true -StartingPageUri $starting *>&1)
    Assert-That ($badPagedChangelog.Count -eq 1 -and $badPagedChangelog[0] -ceq $rootUrl) "$Label up, invalid -Page with -Path changelog: same as -Path ''"
    # An empty -Page leaves -Path as it was.
    $emptyPaged = @(Get-LaunchUrl -Port 5180 -Path 'changelog' -Page '' -ServerUp $true -StartingPageUri $starting *>&1)
    Assert-That ($emptyPaged.Count -eq 1 -and $emptyPaged[0] -ceq "http://127.0.0.1:5180/changelog#token=$valid") "$Label up, empty -Page: -Path decides"
    # With the server down, a page never carries the token; only the changelog adds its path to the startup page.
    $downSettings = @(Get-LaunchUrl -Port 5180 -Path '' -Page 'settings' -ServerUp $false -StartingPageUri $starting *>&1)
    Assert-That ($downSettings.Count -eq 1 -and $downSettings[0] -ceq "$starting#port=5180") "$Label down, -Page settings: starting page with the port only"
    $downPageChangelog = @(Get-LaunchUrl -Port 5180 -Path '' -Page 'changelog' -ServerUp $false -StartingPageUri $starting *>&1)
    Assert-That ($downPageChangelog.Count -eq 1 -and $downPageChangelog[0] -ceq "$starting#port=5180&path=changelog") "$Label down, -Page changelog: starting page with port and path"

    foreach ($candidate in (@($up[0], $changelog[0], $port[0], $down[0], $downChangelog[0], $downSettings[0]) + $pageUrls)) {
        Assert-That (-not $candidate.Contains('?')) "$Label no URL contains a query string"
    }
}

# The page grammar: a closed list of names plus session/<GUID D>, matched against the whole raw value, case-sensitively.
function Invoke-GrammarCases([string] $Label, [string] $FunctionText) {
    . ([scriptblock]::Create((Use-AppRoot $FunctionText)))
    $lower = '0a1b2c3d-4e5f-6789-abcd-ef0123456789'
    $upper = $lower.ToUpperInvariant()
    $mixed = '0A1b2C3d-4E5f-6789-aBcD-eF0123456789'
    # Pairs, not a hashtable: hashtable keys ignore case, and the upper-case id must stay a separate case.
    $allowed = @(
        , @('sessions', 'sessions')
        , @('settings', 'settings')
        , @('changelog', 'changelog')
        , @("session/$lower", "sessions/$lower")
        , @("session/$upper", "sessions/$upper")
        , @("session/$mixed", "sessions/$mixed")
    )
    foreach ($pair in $allowed) {
        $route = @(ConvertTo-DashboardRoute -Page $pair[0] *>&1)
        Assert-That ($route.Count -eq 1 -and $route[0] -is [string] -and $route[0] -ceq $pair[1]) "$Label grammar accepts $($pair[0]): one string, its route"
    }

    $arabicDigit = [string][char] 0x0661
    $rejected = [ordered]@{
        'a capitalised name'            = 'Sessions'
        'an upper-case name'            = 'SESSIONS'
        'a capitalised settings'        = 'Settings'
        'a mixed-case changelog'        = 'ChangeLog'
        'a capitalised session prefix'  = "Session/$lower"
        'an upper-case session prefix'  = "SESSION/$lower"
        'a percent-encoded name'        = '%73essions'
        'a percent sign'                = 'sessions%00'
        'a double quote'                = 'sessions"'
        'a backslash'                   = 'sessions\x'
        'a space'                       = 'sessions '
        'a leading space'               = ' sessions'
        'a tab'                         = "sessions`t"
        'a newline'                     = "sessions`n"
        'a carriage return'             = "sessions`r"
        'a newline inside'              = "sess`nions"
        'a trailing newline on a session' = "session/$lower`n"
        'overlong'                      = ('a' * 5000)
        'an overlong name'              = ('sessions' + ('s' * 300))
        'dot dot'                       = '..'
        'a parent path'                 = 'session/../settings'
        'a question mark'               = 'sessions?x=1'
        'a hash'                        = 'sessions#x'
        'empty'                         = ''
        'machine'                       = 'machine'
        'braces'                        = '{sessions}'
        'a braced id'                   = "session/{$lower}"
        'a second slash'                = "session/$lower/x"
        'a trailing slash'              = 'sessions/'
        'a leading slash'               = '/sessions'
        'a bare prefix'                 = 'session/'
        'the prefix without a slash'    = "session$lower"
        'an id without hyphens'         = 'session/0a1b2c3d4e5f6789abcdef0123456789'
        'an id one character short'     = 'session/' + $lower.Substring(1)
        'an id one character long'      = "session/${lower}0"
        'a non-hex id'                  = 'session/0a1b2c3d-4e5f-6789-abcd-ef012345678g'
        'an id with a Unicode digit'    = ('session/' + $arabicDigit + $lower.Substring(1))
        'sessions with an id'           = "sessions/$lower"
        'a name and a second page'      = 'sessions/settings'
    }
    foreach ($name in $rejected.Keys) {
        $result = @(ConvertTo-DashboardRoute -Page $rejected[$name] *>&1)
        Assert-That ($result.Count -eq 1 -and $null -eq $result[0]) "$Label grammar rejects $($name): one null output"
    }
    $nullResult = @(ConvertTo-DashboardRoute -Page $null *>&1)
    Assert-That ($nullResult.Count -eq 1 -and $null -eq $nullResult[0]) "$Label grammar rejects a null page: one null output"
}

# Runs Get-ListenerState against stubbed Get-NetTCPConnection and Get-Process, in the calling function's own scope.
function Invoke-ListenerStateCase([string] $FunctionText, [hashtable] $Case) {
    . ([scriptblock]::Create($FunctionText))
    $script:ownerCase = $Case
    function Get-NetTCPConnection {
        [CmdletBinding()]
        param($LocalAddress, $LocalPort, $State)
        if ($script:ownerCase.NetNotFound) {
            $PSCmdlet.ThrowTerminatingError([System.Management.Automation.ErrorRecord]::new([System.Exception]::new('no match'), 'CmdletizationQuery_NotFound_LocalPort', [System.Management.Automation.ErrorCategory]::ObjectNotFound, $null))
        }
        if ($script:ownerCase.NetThrows) { throw 'no connection' }
        foreach ($listenerPid in $script:ownerCase.Pids) { [pscustomobject]@{ OwningProcess = $listenerPid } }
    }
    function Get-Process {
        [CmdletBinding()]
        param($Id)
        if ($script:ownerCase.ProcessThrows -or -not $script:ownerCase.Paths.ContainsKey($Id)) { throw 'no process' }
        [pscustomobject]@{ Path = $script:ownerCase.Paths[$Id] }
    }
    $result = @(Get-ListenerState -Port 4455 -ServerExe 'C:\app\SessionInsights.Web.exe' *>&1)
    # The comma keeps a one-element result an array, so the caller can count what the function wrote.
    return , $result
}

# The three-way result: None (nothing listens), Installed (only the installed server listens), Other (anything else,
# including every failed lookup, so a failure never reads as Installed).
function Invoke-ListenerStateCases([string] $Label, [string] $FunctionText) {
    $ours = 'C:\app\SessionInsights.Web.exe'
    $cases = [ordered]@{
        'the installed server'                     = @{ Pids = @(100); Paths = @{ 100 = $ours }; Expected = 'Installed' }
        'the installed server, other casing'       = @{ Pids = @(100); Paths = @{ 100 = 'c:\APP\sessioninsights.web.EXE' }; Expected = 'Installed' }
        'another path'                             = @{ Pids = @(100); Paths = @{ 100 = 'C:\other\SessionInsights.Web.exe' }; Expected = 'Other' }
        'a null path'                              = @{ Pids = @(100); Paths = @{ 100 = $null }; Expected = 'Other' }
        'an empty path'                            = @{ Pids = @(100); Paths = @{ 100 = '' }; Expected = 'Other' }
        'no listener (empty result)'               = @{ Pids = @(); Paths = @{}; Expected = 'None' }
        'no listener (not found error)'            = @{ Pids = @(); Paths = @{}; NetNotFound = $true; Expected = 'None' }
        'a failing connection lookup'              = @{ Pids = @(100); Paths = @{ 100 = $ours }; NetThrows = $true; Expected = 'Other' }
        'a failing process lookup'                 = @{ Pids = @(100); Paths = @{ 100 = $ours }; ProcessThrows = $true; Expected = 'Other' }
        'two listeners, the second is another'     = @{ Pids = @(100, 200); Paths = @{ 100 = $ours; 200 = 'C:\other\x.exe' }; Expected = 'Other' }
        'two listeners, the first is another'      = @{ Pids = @(200, 100); Paths = @{ 100 = $ours; 200 = 'C:\other\x.exe' }; Expected = 'Other' }
        'two listeners, both the installed server' = @{ Pids = @(100, 101); Paths = @{ 100 = $ours; 101 = $ours }; Expected = 'Installed' }
    }
    foreach ($caseName in $cases.Keys) {
        $case = $cases[$caseName]
        $outcome = Invoke-ListenerStateCase $FunctionText $case
        Assert-That ($outcome.Count -eq 1 -and $outcome[0] -is [string] -and $outcome[0] -ceq $case.Expected) "$Label listener state, $($caseName): one string, $($case.Expected)"
    }
}

# Runs Test-InstalledServerListening against stubbed Get-NetTCPConnection and Get-Process, in the calling function's own scope.
function Invoke-OwnerCase([string] $FunctionText, [hashtable] $Case) {
    . ([scriptblock]::Create($FunctionText))
    $script:ownerNetArgs = $null
    $script:ownerCase = $Case
    function Get-NetTCPConnection {
        [CmdletBinding()]
        param($LocalAddress, $LocalPort, $State)
        $script:ownerNetArgs = @{ LocalAddress = $LocalAddress; LocalPort = $LocalPort; State = $State }
        if ($script:ownerCase.NetThrows) { throw 'no connection' }
        foreach ($listenerPid in $script:ownerCase.Pids) { [pscustomobject]@{ OwningProcess = $listenerPid } }
    }
    function Get-Process {
        [CmdletBinding()]
        param($Id)
        if ($script:ownerCase.ProcessThrows -or -not $script:ownerCase.Paths.ContainsKey($Id)) { throw 'no process' }
        [pscustomobject]@{ Path = $script:ownerCase.Paths[$Id] }
    }
    $result = @(Test-InstalledServerListening -Port 4455 -ServerExe 'C:\app\SessionInsights.Web.exe' *>&1)
    return [pscustomobject]@{ Result = $result; NetArgs = $script:ownerNetArgs }
}

function Invoke-WaitCase([string] $FunctionText, [int] $OkOnCall, [int] $TimeoutSeconds) {
    $body = @'
param($functionText, $okOnCall, $timeout)
$global:calls = New-Object System.Collections.ArrayList
$global:okOnCall = $okOnCall
function Invoke-WebRequest {
    [CmdletBinding()]
    param($Uri, [switch] $UseBasicParsing, $TimeoutSec)
    [void] $global:calls.Add([string] $Uri)
    if ($global:okOnCall -gt 0 -and $global:calls.Count -ge $global:okOnCall) { return [pscustomobject]@{ StatusCode = 200 } }
    throw 'down'
}
. ([scriptblock]::Create($functionText))
$work = [System.Diagnostics.Stopwatch]::StartNew()
$out = @(Wait-ServerHealthy -Port 5180 -TimeoutSeconds $timeout *>&1)
$work.Stop()
[pscustomobject]@{ Out = $out; Calls = @($global:calls); Elapsed = $work.Elapsed.TotalSeconds }
'@
    $ps = [powershell]::Create()
    try {
        [void] $ps.AddScript($body).AddArgument($FunctionText).AddArgument($OkOnCall).AddArgument($TimeoutSeconds)
        $stopwatch = [System.Diagnostics.Stopwatch]::StartNew()
        $handle = $ps.BeginInvoke()
        $finished = $handle.AsyncWaitHandle.WaitOne(10000)
        $stopwatch.Stop()
        if (-not $finished) {
            $ps.Stop()
            return [pscustomobject]@{ Finished = $false; Seconds = $stopwatch.Elapsed.TotalSeconds; Result = $null }
        }
        $result = @($ps.EndInvoke($handle))
        # Seconds is the time Wait-ServerHealthy itself took, measured inside the runspace, so runspace start-up on a cold
        # runner is not counted. The 10 s WaitOne above stays as the outer guard against a hang.
        $workSeconds = if ($result.Count -gt 0) { $result[0].Elapsed } else { $stopwatch.Elapsed.TotalSeconds }
        return [pscustomobject]@{ Finished = $true; Seconds = $workSeconds; Result = $(if ($result.Count -gt 0) { $result[0] } else { $null }) }
    } finally {
        $ps.Dispose()
    }
}

$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("launch-url-tests-" + [guid]::NewGuid().ToString('N'))
$dataRoot = Join-Path $tempRoot 'data'
$fakeLocalAppData = Join-Path $tempRoot 'localappdata'
$savedDataRoot = $env:SessionInsights__DataRoot
$savedLocalAppData = $env:LOCALAPPDATA

try {
    New-Item -ItemType Directory -Path $dataRoot -Force | Out-Null
    $env:SessionInsights__DataRoot = $dataRoot

    $trayAst = Read-ScriptAst $trayPath
    $launcherAst = Read-ScriptAst $launcherPath

    # --- Identity: exactly one definition of each shared function per file, and the copies are the same text ---
    $copies = @{ tray = ''; launcher = '' }
    $counts = @{ tray = 0; launcher = 0 }
    # The list is compared across the two files that exist today; the protocol entry point joins it as a third file.
    $sharedNames = @('Read-ApiToken', 'Test-InstalledServerListening', 'ConvertTo-DashboardRoute', 'Get-ListenerState', 'Get-LaunchUrl')
    foreach ($name in $sharedNames) {
        $inTray = Find-Functions $trayAst $name
        $inLauncher = Find-Functions $launcherAst $name
        Assert-That ($inTray.Count -eq 1) "tray.ps1 defines $name exactly once"
        Assert-That ($inLauncher.Count -eq 1) "start-session-insights.ps1 defines $name exactly once"
        if ($inTray.Count -eq 1 -and $inLauncher.Count -eq 1) {
            Assert-That ($inTray[0].Extent.Text -ceq $inLauncher[0].Extent.Text) "$name is identical in tray.ps1 and start-session-insights.ps1"
        }
        if ($inTray.Count -eq 1) { $copies['tray'] += $inTray[0].Extent.Text + "`n"; $counts['tray']++ }
        if ($inLauncher.Count -eq 1) { $copies['launcher'] += $inLauncher[0].Extent.Text + "`n"; $counts['launcher']++ }
    }
    $waitFunctions = Find-Functions $launcherAst 'Wait-ServerHealthy'
    Assert-That ($waitFunctions.Count -eq 1) 'start-session-insights.ps1 defines Wait-ServerHealthy exactly once'

    # --- URL builder, run against each copy ---
    foreach ($copy in 'tray', 'launcher') {
        # The cases run only when every shared function was found once; a longer list must not skip them silently.
        Assert-That ($counts[$copy] -eq $sharedNames.Count) "$copy has all $($sharedNames.Count) shared functions, so the builder and listener cases run"
        if ($counts[$copy] -eq $sharedNames.Count) {
            $text = $copies[$copy]
            $assertionsBefore = $script:assertionCount
            Invoke-BuilderCases $copy $text $dataRoot
            Invoke-GrammarCases $copy $text
            Invoke-ListenerStateCases $copy $text

            # The listener check, against stubbed lookups: only a listener that is the installed server passes.
            $ours = 'C:\app\SessionInsights.Web.exe'
            $ownerCases = [ordered]@{
                'the installed server'                = @{ Pids = @(100); Paths = @{ 100 = $ours }; Expected = $true }
                'the installed server, other casing'  = @{ Pids = @(100); Paths = @{ 100 = 'c:\APP\sessioninsights.web.EXE' }; Expected = $true }
                'another path'                        = @{ Pids = @(100); Paths = @{ 100 = 'C:\other\SessionInsights.Web.exe' }; Expected = $false }
                'a null path'                         = @{ Pids = @(100); Paths = @{ 100 = $null }; Expected = $false }
                'an empty path'                       = @{ Pids = @(100); Paths = @{ 100 = '' }; Expected = $false }
                'no listener'                         = @{ Pids = @(); Paths = @{}; Expected = $false }
                'a failing connection lookup'         = @{ Pids = @(100); Paths = @{ 100 = $ours }; NetThrows = $true; Expected = $false }
                'a failing process lookup'            = @{ Pids = @(100); Paths = @{ 100 = $ours }; ProcessThrows = $true; Expected = $false }
                'two listeners, the second is another'= @{ Pids = @(100, 200); Paths = @{ 100 = $ours; 200 = 'C:\other\x.exe' }; Expected = $false }
                'two listeners, the first is another' = @{ Pids = @(200, 100); Paths = @{ 100 = $ours; 200 = 'C:\other\x.exe' }; Expected = $false }
                'two listeners, both the installed server' = @{ Pids = @(100, 101); Paths = @{ 100 = $ours; 101 = $ours }; Expected = $true }
            }
            foreach ($caseName in $ownerCases.Keys) {
                $case = $ownerCases[$caseName]
                $outcome = Invoke-OwnerCase $text $case
                Assert-That ($outcome.Result.Count -eq 1 -and $outcome.Result[0] -is [bool] -and $outcome.Result[0] -eq $case.Expected) "$copy listener check, $($caseName): one bool, $($case.Expected)"
                if ($caseName -eq 'the installed server') {
                    Assert-That ($null -ne $outcome.NetArgs -and $outcome.NetArgs.LocalAddress -ceq '127.0.0.1') "$copy listener check asks for the 127.0.0.1 listener"
                    Assert-That ($null -ne $outcome.NetArgs -and $outcome.NetArgs.LocalPort -eq 4455) "$copy listener check asks for the given port"
                    Assert-That ($null -ne $outcome.NetArgs -and $outcome.NetArgs.State -ceq 'Listen') "$copy listener check asks for the Listen state"
                }
            }

            # Default data root: no override, %LOCALAPPDATA%\SessionInsights.
            $env:SessionInsights__DataRoot = $null
            $env:LOCALAPPDATA = $fakeLocalAppData
            try {
                $defaultRoot = Join-Path $fakeLocalAppData 'SessionInsights'
                New-Item -ItemType Directory -Path $defaultRoot -Force | Out-Null
                $defaultToken = New-TestToken
                [System.IO.File]::WriteAllText((Join-Path $defaultRoot 'token'), $defaultToken)
                $defaultUp = @(& {
                    . ([scriptblock]::Create((Use-AppRoot $text)))
                    . ([scriptblock]::Create($script:ownerStubText))
                    $script:ownerResult = $true
                    @(Get-LaunchUrl -Port 5180 -Path '' -ServerUp $true -StartingPageUri 'file:///C:/app/wwwroot/starting.html' *>&1)
                })
                Assert-That ($defaultUp.Count -eq 1 -and $defaultUp[0] -ceq "http://127.0.0.1:5180/#token=$defaultToken") "$copy default data root: token read from the local application data folder"
            } finally {
                $env:SessionInsights__DataRoot = $dataRoot
                $env:LOCALAPPDATA = $savedLocalAppData
            }

            $ranCases = $script:assertionCount - $assertionsBefore
            Write-Host "$copy cases ran: $ranCases assertions"
            Assert-That ($ranCases -gt 0) "$copy builder, grammar and listener cases ran"
        }

        # No shared function names the automatic $Matches variable: it holds the token after a -cmatch, and the value-flow
        # checks below treat it as a source.
        foreach ($sharedName in $sharedNames) {
            $sharedAst = if ($copy -ceq 'tray') { $trayAst } else { $launcherAst }
            foreach ($definition in (Find-Functions $sharedAst $sharedName)) {
                $matchRefs = @(Find-Nodes $definition { param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] -and $n.VariablePath.UserPath -ieq 'Matches' })
                Assert-That ($matchRefs.Count -eq 0) "$copy $sharedName does not reference `$Matches"
            }
        }
    }

    # --- Wait-ServerHealthy against a stubbed Invoke-WebRequest, in its own runspace with a time limit ---
    if ($waitFunctions.Count -eq 1) {
        $waitText = $waitFunctions[0].Extent.Text

        $up = Invoke-WaitCase $waitText 3 5
        Assert-That $up.Finished 'Wait-ServerHealthy returns when the third poll answers'
        if ($up.Finished) {
            Assert-That ($up.Result.Out.Count -eq 1 -and $up.Result.Out[0] -is [bool] -and $up.Result.Out[0] -eq $true) 'Wait-ServerHealthy returns exactly one object, true, when the server answers'
            Assert-That ($up.Result.Calls.Count -eq 3) 'Wait-ServerHealthy polled three times before the server answered'
            $wrongUris = @($up.Result.Calls | Where-Object { $_ -cne 'http://127.0.0.1:5180/health' })
            Assert-That ($wrongUris.Count -eq 0) 'Wait-ServerHealthy polls only the loopback health address'
        }

        $down = Invoke-WaitCase $waitText 0 2
        Assert-That $down.Finished 'Wait-ServerHealthy gives up when the server never answers'
        Assert-That ($down.Seconds -lt 4) 'Wait-ServerHealthy with a 2 s limit returns in under 4 s'
        if ($down.Finished) {
            Assert-That ($down.Result.Out.Count -eq 1 -and $down.Result.Out[0] -is [bool] -and $down.Result.Out[0] -eq $false) 'Wait-ServerHealthy returns exactly one object, false, on timeout'
        }
    }

    # --- Wiring: tray.ps1 ---
    Assert-That ((Find-Commands $trayAst @('Start-Process')).Count -eq 0) 'tray.ps1 has no Start-Process call'
    $openers = Find-Functions $trayAst 'Open-Dashboard'
    Assert-That ($openers.Count -eq 1) 'tray.ps1 defines Open-Dashboard exactly once'
    $trayUrlCalls = Find-Commands $trayAst @('Get-LaunchUrl')
    Assert-That ($trayUrlCalls.Count -eq 1) 'tray.ps1 calls Get-LaunchUrl exactly once'
    if ($openers.Count -eq 1 -and $trayUrlCalls.Count -eq 1) {
        $call = $trayUrlCalls[0]
        Assert-That (Test-Inside $call $openers[0]) 'the tray.ps1 Get-LaunchUrl call is inside Open-Dashboard'
        $serverUp = Get-NamedArgument $call 'ServerUp'
        Assert-That ($serverUp -and $serverUp.Extent.Text -ceq '$script:serverUp') 'the tray.ps1 Get-LaunchUrl call passes -ServerUp $script:serverUp'
        $pathArgument = Get-NamedArgument $call 'Path'
        Assert-That ($pathArgument -and $pathArgument.Extent.Text -ceq '$Path') 'the tray.ps1 Get-LaunchUrl call passes -Path $Path'
        $portArgument = Get-NamedArgument $call 'Port'
        Assert-That ($portArgument -and $portArgument.Extent.Text -ceq '$Port') 'the tray.ps1 Get-LaunchUrl call passes -Port $Port'
        $startingArgument = Get-NamedArgument $call 'StartingPageUri'
        Assert-That ($startingArgument -and $startingArgument.Extent.Text -ceq '$startingPageUri') 'the tray.ps1 Get-LaunchUrl call passes -StartingPageUri $startingPageUri'
    }
    $openCalls = Find-Commands $trayAst @('Open-Dashboard')
    Assert-That ($openCalls.Count -eq 3) 'tray.ps1 calls Open-Dashboard exactly three times (open, changelog, left click)'
    $changelogCalls = 0
    foreach ($handler in '$open', '$changelog', '$notify') {
        $handlerBlock = Get-HandlerBlock $trayAst $handler 'add_Click'
        Assert-That ($null -ne $handlerBlock) "tray.ps1 has one $handler click handler"
        if ($null -eq $handlerBlock) { continue }
        $handlerCalls = @(Find-Commands $handlerBlock @('Open-Dashboard'))
        Assert-That ($handlerCalls.Count -eq 1) "the tray.ps1 $handler click handler calls Open-Dashboard once"
        if ($handlerCalls.Count -ne 1) { continue }
        $path = Get-NamedArgument $handlerCalls[0] 'Path'
        if ($path) {
            Assert-That ($handler -ceq '$changelog' -and $path.Extent.Text.Trim("'", '"') -ceq 'changelog') 'only the changelog handler passes -Path, and it passes changelog'
            $changelogCalls++
        } else {
            Assert-That ($handler -cne '$changelog') 'the changelog handler passes -Path'
        }
    }
    Assert-That ($changelogCalls -eq 1) 'exactly one tray.ps1 Open-Dashboard call passes -Path changelog'

    $scriptLevel = Test-ScriptServerUpAssignment $trayAst {
        param($a)
        $a.Right.Extent.Text -ceq '$false' -and
        @(Find-Nodes $trayAst { param($n) ($n -is [System.Management.Automation.Language.ScriptBlockExpressionAst] -or $n -is [System.Management.Automation.Language.FunctionDefinitionAst]) -and (Test-Inside $a $n) }).Count -eq 0
    }
    Assert-That ($scriptLevel.Count -ge 1) 'tray.ps1 assigns $script:serverUp = $false at script level'

    $restartBlock = Get-HandlerBlock $trayAst '$restart' 'add_Click'
    Assert-That ($null -ne $restartBlock) 'tray.ps1 has one Restart server click handler'
    if ($restartBlock) {
        $inRestart = Test-ScriptServerUpAssignment $restartBlock { param($a) $a.Right.Extent.Text -ceq '$false' }
        Assert-That ($inRestart.Count -ge 1) 'the Restart server handler sets $script:serverUp to false'
    }

    $tickBlock = Get-HandlerBlock $trayAst '$pollTimer' 'add_Tick'
    Assert-That ($null -ne $tickBlock) 'tray.ps1 has one poll timer tick handler'
    if ($tickBlock) {
        $inTick = Test-ScriptServerUpAssignment $tickBlock { param($a) $a.Right.Extent.Text -ceq '$up' }
        Assert-That ($inTick.Count -ge 1) 'the poll tick sets $script:serverUp from the probe result'
        foreach ($assignment in $inTick) {
            $graceIfs = Find-Nodes $tickBlock {
                param($n)
                $n -is [System.Management.Automation.Language.IfStatementAst] -and
                (Test-Inside $assignment $n) -and
                (@($n.Clauses | Where-Object { $_.Item1.Extent.Text -match 'graceUntil' }).Count -gt 0)
            }
            Assert-That ($graceIfs.Count -eq 0) 'the poll tick sets $script:serverUp outside the grace-period check'
        }
    }

    # --- Wiring: start-session-insights.ps1 ---
    $launcherStarts = Find-Commands $launcherAst @('Start-Process')
    Assert-That ($launcherStarts.Count -eq 1) 'start-session-insights.ps1 has exactly one Start-Process call (the self-restart)'
    $detachedStarts = @($launcherStarts | Where-Object { $_.Extent.Text -match "'-Detached'|-Detached" })
    $launcherUrlCalls = Find-Commands $launcherAst @('Get-LaunchUrl')
    $launcherProcessStarts = Find-ProcessStarts $launcherAst
    Assert-That ($detachedStarts.Count -eq 1) 'the one launcher Start-Process starts the -Detached instance'
    Assert-That ($launcherUrlCalls.Count -eq 1 -and $launcherProcessStarts.Count -eq 1) 'the launcher has one Get-LaunchUrl call and one Process.Start call'

    if ($detachedStarts.Count -eq 1) {
        $restartText = $detachedStarts[0].Extent.Text
        Assert-That ($restartText -notmatch 'Get-LaunchUrl|#|token|Read-ApiToken') 'the self-restart carries no Get-LaunchUrl, fragment or token'
        Assert-That ($restartText -match 'powershell\.exe' -and $restartText -match 'WindowStyle\s+Hidden' -and $restartText -match 'WorkingDirectory') 'the self-restart is hidden and sets a working directory'

        $workingDirectory = Get-NamedArgument $detachedStarts[0] 'WorkingDirectory'
        Assert-That ($null -ne $workingDirectory -and $workingDirectory.Extent.Text -match '^\(\s*\[System\.IO\.Path\]::GetTempPath\(\)\s*\)$') 'the self-restart runs in the temporary folder, not in the application folder'

        $windowStyle = Get-NamedArgument $detachedStarts[0] 'WindowStyle'
        Assert-That ($null -ne $windowStyle -and $windowStyle.Extent.Text -ceq 'Hidden') 'the self-restart passes -WindowStyle Hidden'
        Assert-That ($detachedStarts[0].CommandElements.Count -eq 8 -and $detachedStarts[0].CommandElements[1].Extent.Text -ceq 'powershell.exe') 'the self-restart starts powershell.exe with only the window style, working directory and argument list'

        # The whole argument list, element by element. -File takes the script path in quotes, so an install path with a
        # space survives; without -ExecutionPolicy Bypass the hidden instance can be refused by the policy, and without
        # -Port it ignores the caller's port.
        $expectedArguments = @(
            "'-NoProfile'", "'-ExecutionPolicy'", "'Bypass'", "'-File'", '"`"$PSCommandPath`""',
            "'-Port'", '$Port', "'-WaitSeconds'", '$WaitSeconds', "'-Detached'"
        )
        $argumentList = Get-NamedArgument $detachedStarts[0] 'ArgumentList'
        $argumentElements = if ($argumentList -is [System.Management.Automation.Language.ArrayLiteralAst]) { @($argumentList.Elements) } else { @() }
        Assert-That ($argumentElements.Count -eq $expectedArguments.Count) 'the self-restart argument list has exactly ten elements'
        for ($i = 0; $i -lt [Math]::Min($argumentElements.Count, $expectedArguments.Count); $i++) {
            Assert-That ($argumentElements[$i].Extent.Text -ceq $expectedArguments[$i]) "the self-restart argument $($i + 1) is $($expectedArguments[$i])"
        }
    }

    $detachedParam = Find-Nodes $launcherAst {
        param($n) $n -is [System.Management.Automation.Language.ParameterAst] -and $n.Name.VariablePath.UserPath -eq 'Detached'
    }
    Assert-That ($detachedParam.Count -eq 1) 'start-session-insights.ps1 declares a -Detached parameter'

    if ($detachedStarts.Count -eq 1 -and $launcherUrlCalls.Count -eq 1 -and $launcherProcessStarts.Count -eq 1) {
        $selfStart = $detachedStarts[0]
        $urlStart = $launcherProcessStarts[0]
        $guards = Find-Nodes $launcherAst {
            param($n)
            $n -is [System.Management.Automation.Language.IfStatementAst] -and
            (Test-Inside $selfStart $n) -and
            (@($n.Clauses | Where-Object { $_.Item1.Extent.Text -match '^\s*(-not|!)\s*\$Detached\s*$' }).Count -gt 0)
        }
        Assert-That ($guards.Count -eq 1) 'the self-restart sits inside an if (-not $Detached) block'
        if ($guards.Count -eq 1) {
            $guard = $guards[0]
            $leaves = Find-Nodes $guard {
                param($n)
                ($n -is [System.Management.Automation.Language.ReturnStatementAst] -or $n -is [System.Management.Automation.Language.ExitStatementAst]) -and
                $n.Extent.StartOffset -gt $selfStart.Extent.StartOffset
            }
            Assert-That ($leaves.Count -ge 1) 'the non-detached instance leaves right after the self-restart'
            Assert-That ($urlStart.Extent.StartOffset -gt $guard.Extent.EndOffset) 'the URL open is outside the non-detached block, so it runs only on the -Detached path'
        }

        $call = $launcherUrlCalls[0]
        $serverUpArgument = Get-NamedArgument $call 'ServerUp'
        Assert-That ($serverUpArgument -is [System.Management.Automation.Language.VariableExpressionAst]) 'the launcher Get-LaunchUrl call passes -ServerUp a variable'
        if ($serverUpArgument -is [System.Management.Automation.Language.VariableExpressionAst]) {
            $variableName = $serverUpArgument.VariablePath.UserPath
            $assignments = Find-Nodes $launcherAst {
                param($n)
                $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                $n.Left -is [System.Management.Automation.Language.VariableExpressionAst] -and
                $n.Left.VariablePath.UserPath -eq $variableName -and
                (@(Find-Nodes $n.Right { param($m) $m -is [System.Management.Automation.Language.CommandAst] -and $m.GetCommandName() -eq 'Wait-ServerHealthy' }).Count -gt 0)
            }
            Assert-That ($assignments.Count -eq 1) 'the -ServerUp variable is assigned from Wait-ServerHealthy exactly once'
            if ($assignments.Count -eq 1) {
                Assert-That ($assignments[0].Extent.EndOffset -le $call.Extent.StartOffset) 'the Wait-ServerHealthy assignment comes before the URL is built'
                # The wait belongs to the detached instance: inside the non-detached block it would hold the shortcut's console, and so {app}, for the whole wait.
                Assert-That ($guards.Count -eq 1 -and $assignments[0].Extent.StartOffset -gt $guards[0].Extent.EndOffset) 'the Wait-ServerHealthy assignment starts after the non-detached block ends'
            }
        }
    }
    $waitCalls = Find-Commands $launcherAst @('Wait-ServerHealthy')
    Assert-That ($waitCalls.Count -eq 1) 'start-session-insights.ps1 calls Wait-ServerHealthy exactly once'

    $waitParam = Find-Nodes $launcherAst {
        param($n) $n -is [System.Management.Automation.Language.ParameterAst] -and $n.Name.VariablePath.UserPath -eq 'WaitSeconds'
    }
    Assert-That ($waitParam.Count -eq 1 -and $waitParam[0].DefaultValue -and $waitParam[0].DefaultValue.Extent.Text -eq '180') 'start-session-insights.ps1 has -WaitSeconds with default 180'

    # --- Both scripts: where fragments are built, and no other way to open a URL ---
    $bannedCommands = @('Invoke-Item', 'ii', 'start', 'saps', 'explorer', 'explorer.exe')
    foreach ($pair in @(@('tray.ps1', $trayAst), @('start-session-insights.ps1', $launcherAst))) {
        $file = $pair[0]
        $ast = $pair[1]
        $builder = Find-Functions $ast 'Get-LaunchUrl'
        $strings = Find-Nodes $ast {
            param($n)
            ($n -is [System.Management.Automation.Language.StringConstantExpressionAst] -or $n -is [System.Management.Automation.Language.ExpandableStringExpressionAst]) -and
            ($n.Extent.Text -match '#token=|#port=')
        }
        $outside = @($strings | Where-Object { $builder.Count -ne 1 -or -not (Test-Inside $_ $builder[0]) })
        Assert-That ($outside.Count -eq 0) "$file builds a #token= or #port= fragment only inside Get-LaunchUrl"

        # The token file is read in exactly one place, and that place is inside Get-LaunchUrl (after the listener check, see below).
        $allReads = Find-Commands $ast @('Read-ApiToken')
        Assert-That ($allReads.Count -eq 1 -and $builder.Count -eq 1 -and (Test-Inside $allReads[0] $builder[0])) "$file calls Read-ApiToken exactly once, inside Get-LaunchUrl"

        $variables = Find-Nodes $ast { param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] -and $n.VariablePath.UserPath -ieq 'startupUrl' }
        Assert-That ($variables.Count -eq 0) "$file has no startupUrl variable"

        $banned = @(Find-Nodes $ast {
                param($n)
                $n -is [System.Management.Automation.Language.CommandAst] -and
                ($bannedCommands -contains ([string] $n.GetCommandName()).ToLowerInvariant())
            })
        Assert-That ($banned.Count -eq 0) "$file opens URLs only through the process API (no Invoke-Item, start, saps or explorer)"

        # Tracing and transcripts record values without naming them, so no value-flow check can see them.
        $tracing = @(Find-Nodes $ast {
                param($n)
                $n -is [System.Management.Automation.Language.CommandAst] -and
                (@('set-psdebug', 'trace-command', 'start-transcript') -contains ([string] $n.GetCommandName()).ToLowerInvariant())
            })
        Assert-That ($tracing.Count -eq 0) "$file has no Set-PSDebug, Trace-Command or Start-Transcript"

        Test-Opener $file $ast

        # Get-LaunchUrl checks the listener before it reads the token file, for the installed server's own path.
        if ($builder.Count -eq 1) {
            $checkCalls = Find-Commands $builder[0] @('Test-InstalledServerListening')
            $readCalls = Find-Commands $builder[0] @('Read-ApiToken')
            Assert-That ($checkCalls.Count -eq 1 -and $readCalls.Count -eq 1) "$file Get-LaunchUrl calls the listener check once and Read-ApiToken once"
            if ($checkCalls.Count -eq 1 -and $readCalls.Count -eq 1) {
                Assert-That ($checkCalls[0].Extent.EndOffset -le $readCalls[0].Extent.StartOffset) "$file Get-LaunchUrl checks the listener before it reads the token file"
                $checkPort = Get-NamedArgument $checkCalls[0] 'Port'
                Assert-That ($checkPort -and $checkPort.Extent.Text -ceq '$Port') "$file Get-LaunchUrl checks the listener on its own port"
                $checkExe = Get-NamedArgument $checkCalls[0] 'ServerExe'
                Assert-That ($checkExe -and $checkExe.Extent.Text -ceq "(Join-Path `$PSScriptRoot 'SessionInsights.Web.exe')") "$file Get-LaunchUrl checks the listener against the installed server path"
                $guards = Find-Nodes $builder[0] {
                    param($n)
                    $n -is [System.Management.Automation.Language.IfStatementAst] -and
                    (Test-Inside $checkCalls[0] $n.Clauses[0].Item1) -and
                    $n.Clauses[0].Item1.Extent.Text -match '^\s*-not\s+\$ServerUp\s+-or\s+-not\s+\(\s*Test-InstalledServerListening\b'
                }
                Assert-That ($guards.Count -eq 1) "$file Get-LaunchUrl treats a listener that is not the installed server as the server being down"
            }
        }
    }
} finally {
    $env:SessionInsights__DataRoot = $savedDataRoot
    $env:LOCALAPPDATA = $savedLocalAppData
    if (Test-Path -LiteralPath $tempRoot) { Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue }
}

if ($script:failures.Count -gt 0) {
    Write-Host "Launch URL tests failed: $($script:failures.Count) assertion(s)."
    exit 1
}

Write-Host 'Launch URL tests passed.'
