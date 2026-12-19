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
#
# $Exempt is the one function whose body leaves the file-wide sink checks (R-b): only tray.ps1 passes it, and only
# Invoke-NotificationPoll. Copies are still followed through the whole file, so the names the poll's token chain uses stay
# token copies everywhere else; the body itself is checked by Test-PollBody.
function Test-Opener([string] $File, $Ast, $Exempt = $null) {
    $inExempt = { param($node) $null -ne $Exempt -and (Test-Inside $node $Exempt) }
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
    if ($null -ne $Exempt) {
        # With the poll in the file, the set of token copies is exactly the five source names and the eight chain names.
        # A ninth name that touches the chain would become a token copy file-wide, and must be seen here.
        $expectedCopies = @('url', 'fallback', 'token', 'psi', 'matches', 'request', 'client', 'response', 'body', 'parsed', 'incidents', 'incident', 'route')
        Assert-That ((@($forbidden | Sort-Object) -join ',') -ceq (@($expectedCopies | Sort-Object) -join ',')) "$File has exactly the thirteen reserved token-copy names"
    }
    $commands = @(Find-Nodes $Ast { param($n) $n -is [System.Management.Automation.Language.CommandAst] } | Where-Object { -not (& $inExempt $_) })
    $passed = @($commands | Where-Object {
            $command = $_
            $names = $forbidden
            @($command.CommandElements | Select-Object -Skip 1 | ForEach-Object {
                    Find-Nodes $_ { param($m) & $isSource $m $names }
                }).Count -gt 0
        })
    Assert-That ($passed.Count -eq 0) "$File passes no URL, token or ProcessStartInfo to any command as a parameter value"

    # A value piped into a command binds a parameter just as an argument does: nothing before a command in a pipeline may be a source.
    $piped = @(Find-Nodes $Ast { param($n) $n -is [System.Management.Automation.Language.PipelineAst] -and $n.PipelineElements.Count -gt 1 } | Where-Object { -not (& $inExempt $_) } | Where-Object {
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
    $misplaced = @($sources | Where-Object { -not (& $inExempt $_) -and -not (Test-AllowedSourcePosition $_) })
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

# --- Invoke-NotificationPoll: the checks that replace the file-wide value-flow checks for its body (S-c, S-e, S-g) ---
# The poll sends the token as a request header, so the file-wide checks cannot hold inside it: the request, the client that
# sends it and everything read from the response become token copies. These rules name the only places the token, the
# request and any value downstream of them may appear in the body. The statements they compare against are the whole
# contract; a change to the poll that needs another position changes this list in the same commit.
$script:pollListenerCheck = 'if ((Get-ListenerState -Port $Port -ServerExe $ServerExe) -cne ''Installed'') { return $null }'
$script:pollTokenRead = '$token = Read-ApiToken'
$script:pollTokenGuard = 'if (-not $token) { return $null }'
$script:pollHeaderAdd = '$request.Headers.Add(''X-Session-Insights-Token'', $token)'
$script:pollSendCall = '$client.SendAsync($request)'
$script:pollRouteStatement = '$route = ConvertTo-DashboardRoute ([string]$incident.page)'
$script:pollParseStatement = '$parsed = ConvertFrom-Json -InputObject $body -ErrorAction Stop'
$script:pollUnknownReturn = 'return $null'
$script:pollResultReturn = 'return [pscustomobject]@{ Enabled = [bool]$parsed.enabled; Incidents = $incidents }'
$script:pollCommandNames = @('Get-ListenerState', 'Read-ApiToken', 'Add-Type', 'ConvertFrom-Json', 'ConvertTo-DashboardRoute')
$script:pollTypeNames = @('System.Net.Http.HttpClientHandler', 'System.Net.Http.HttpClient', 'System.Net.Http.HttpRequestMessage', 'System.Net.Http.HttpMethod', 'TimeSpan', 'int', 'string', 'bool', 'array', 'pscustomobject')

# The node's text on one line, so a statement can be compared with its expected text whatever its layout.
function Get-FlatText($Node) {
    return ([regex]::Replace($Node.Extent.Text, '\s+', ' ')).Trim()
}

# A variable's name without its scope prefix, lower case, as the value-flow checks compare them.
function Get-VariableKey($Node) {
    return ($Node.VariablePath.UserPath -replace '^[A-Za-z]+:', '').ToLowerInvariant()
}

# True when the node is a statement of its own: one command or expression, alone in a statement list, without redirection.
function Test-StatementLevel($Node) {
    $language = 'System.Management.Automation.Language'
    $expression = $Node.Parent
    if ($expression -isnot [type] "$language.CommandExpressionAst" -or $expression.Redirections.Count -gt 0) { return $false }
    $pipeline = $expression.Parent
    if ($pipeline -isnot [type] "$language.PipelineAst" -or $pipeline.PipelineElements.Count -ne 1) { return $false }
    return ($pipeline.Parent -is [type] "$language.StatementBlockAst") -or ($pipeline.Parent -is [type] "$language.NamedBlockAst")
}

# The variables that can hold the token or something derived from it: the seeds, and every variable assigned from, looped
# over, or filled by a method call from one of them (the same copy rules as the file-wide check).
function Get-TaintedNames($Root, [string[]] $Seeds) {
    $language = 'System.Management.Automation.Language'
    $names = @($Seeds)
    $pairs = New-Object System.Collections.Generic.List[object]
    foreach ($assignment in (Find-Nodes $Root { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] })) {
        $pairs.Add(@($assignment.Right, $assignment.Left))
    }
    foreach ($loop in (Find-Nodes $Root { param($n) $n -is [System.Management.Automation.Language.ForEachStatementAst] })) {
        $pairs.Add(@($loop.Condition, $loop.Variable))
    }
    foreach ($call in (Find-Nodes $Root { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Arguments.Count -gt 0 })) {
        $pairs.Add(@($call.Arguments, $call.Expression))
    }
    do {
        $before = $names.Count
        foreach ($pair in $pairs) {
            $known = $names
            $copies = @(foreach ($from in @($pair[0])) { Find-Nodes $from { param($m) $m -is [System.Management.Automation.Language.VariableExpressionAst] -and $known -contains (Get-VariableKey $m) } })
            if ($copies.Count -eq 0) { continue }
            foreach ($target in @(Find-Nodes $pair[1] { param($m) $m -is [System.Management.Automation.Language.VariableExpressionAst] })) {
                $key = Get-VariableKey $target
                if ($names -notcontains $key) { $names += $key }
            }
        }
    } while ($names.Count -gt $before)
    return $names
}

function Test-PollBody($Function) {
    $language = 'System.Management.Automation.Language'
    $name = 'Invoke-NotificationPoll'
    $body = $Function.Body
    $statements = @($body.EndBlock.Statements)

    # S-c: the listener check comes first and the function returns unknown unless the result is Installed; only then the token is read, once.
    Assert-That ($statements.Count -ge 3) "$name has its opening statements"
    if ($statements.Count -ge 3) {
        Assert-That (($statements[0] -is [type] "$language.IfStatementAst") -and (Get-FlatText $statements[0]) -ceq $script:pollListenerCheck) "$name asks Get-ListenerState first and returns unknown unless the result is Installed"
        Assert-That ((Get-FlatText $statements[1]) -ceq $script:pollTokenRead) "$name reads the token second, right after the listener check"
        Assert-That (($statements[2] -is [type] "$language.IfStatementAst") -and (Get-FlatText $statements[2]) -ceq $script:pollTokenGuard) "$name returns unknown when there is no token"
    }
    $listenerCalls = Find-Commands $body @('Get-ListenerState')
    $readCalls = Find-Commands $body @('Read-ApiToken')
    Assert-That ($listenerCalls.Count -eq 1 -and $readCalls.Count -eq 1 -and $listenerCalls[0].Extent.EndOffset -le $readCalls[0].Extent.StartOffset) "$name calls Get-ListenerState once and Read-ApiToken once, the listener check first"
    $installedLiterals = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $n.Value -ceq 'Installed' })
    Assert-That ($installedLiterals.Count -eq 1) "$name compares the listener result with Installed once"

    # S-g, the token: three places, and no other.
    $tokenNodes = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] -and (Get-VariableKey $n) -ceq 'token' })
    $headerAdds = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and (Get-FlatText $n) -ceq $script:pollHeaderAdd })
    $tokenReads = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and (Get-FlatText $n) -ceq $script:pollTokenRead })
    $tokenGuards = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.IfStatementAst] -and (Get-FlatText $n) -ceq $script:pollTokenGuard })
    $tokenPlaces = @($tokenReads + $tokenGuards + $headerAdds)
    $tokenPerPlace = @($tokenPlaces | ForEach-Object { $place = $_; @($tokenNodes | Where-Object { Test-Inside $_ $place }).Count })
    Assert-That ($tokenReads.Count -eq 1 -and $tokenGuards.Count -eq 1 -and $headerAdds.Count -eq 1 -and $tokenNodes.Count -eq 3 -and @($tokenPerPlace | Where-Object { $_ -ne 1 }).Count -eq 0) "$name uses the token only in its read, in the no-token check and in the one request header add"
    Assert-That ($headerAdds.Count -eq 1 -and (Test-StatementLevel $headerAdds[0])) "$name adds the token header in a statement of its own"

    # S-g, the request: its creation, that header add, the send and its disposal.
    $requestNodes = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] -and (Get-VariableKey $n) -ceq 'request' })
    $creations = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and (Get-FlatText $n.Left) -ceq '$request' -and (Get-FlatText $n.Right).StartsWith('[System.Net.Http.HttpRequestMessage]::new(') })
    $sends = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and (Get-FlatText $n) -ceq $script:pollSendCall })
    $disposals = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and (Get-FlatText $n) -ceq '$request.Dispose()' })
    $requestPlaces = @($creations + $headerAdds + $sends + $disposals)
    $requestPerPlace = @($requestPlaces | ForEach-Object { $place = $_; @($requestNodes | Where-Object { Test-Inside $_ $place }).Count })
    Assert-That ($creations.Count -eq 1 -and $sends.Count -eq 1 -and $disposals.Count -eq 1 -and $requestNodes.Count -eq 4 -and @($requestPerPlace | Where-Object { $_ -ne 1 }).Count -eq 0) "$name uses the request only in its creation, the header add, the send and its disposal"
    Assert-That ($disposals.Count -eq 1 -and (Test-StatementLevel $disposals[0])) "$name disposes the request in a statement of its own"

    # S-g, everything downstream: the chain is exactly the named one, and a value of it never reaches a command, a pipeline,
    # a redirection, a string, a log or a return, except through the two named exceptions.
    $tainted = @(Get-TaintedNames $body @('token'))
    Assert-That ((@($tainted | Sort-Object) -join ',') -ceq 'body,client,incident,incidents,parsed,request,response,route,token') "$name keeps the token chain to the eight named variables and the token"
    $isTainted = { param($m) $m -is [System.Management.Automation.Language.VariableExpressionAst] -and $tainted -contains (Get-VariableKey $m) }

    $commands = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.CommandAst] })
    $unexpected = @($commands | Where-Object { $script:pollCommandNames -cnotcontains $_.GetCommandName() })
    Assert-That ($unexpected.Count -eq 0) "$name calls only Get-ListenerState, Read-ApiToken, Add-Type, ConvertFrom-Json and ConvertTo-DashboardRoute"
    $leaking = @($commands | Where-Object {
            $command = $_
            $hits = @($command.CommandElements | Select-Object -Skip 1 | ForEach-Object { Find-Nodes $_ { param($m) & $isTainted $m } })
            $statement = if ($command.Parent -is [type] "$language.PipelineAst" -and $command.Parent.PipelineElements.Count -eq 1) { $command.Parent.Parent } else { $null }
            $named = $statement -is [type] "$language.AssignmentStatementAst" -and @($script:pollParseStatement, $script:pollRouteStatement) -ccontains (Get-FlatText $statement)
            $hits.Count -gt 0 -and -not $named
        })
    Assert-That ($leaking.Count -eq 0) "$name passes no token, request or response value to a command, except ConvertFrom-Json on the body and ConvertTo-DashboardRoute on the page"
    $parses = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and (Get-FlatText $n) -ceq $script:pollParseStatement })
    $routes = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and (Get-FlatText $n) -ceq $script:pollRouteStatement })
    Assert-That ($parses.Count -eq 1 -and $routes.Count -eq 1) "$name has the two named exceptions once each"

    $pipes = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.PipelineAst] -and $n.PipelineElements.Count -gt 1 })
    Assert-That ($pipes.Count -eq 0) "$name has no pipeline"
    $redirections = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.FileRedirectionAst] -or $n -is [System.Management.Automation.Language.MergingRedirectionAst] })
    Assert-That ($redirections.Count -eq 0) "$name has no redirection"
    $strings = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.ExpandableStringExpressionAst] } | Where-Object {
            @(Find-Nodes $_ { param($m) & $isTainted $m }).Count -gt 0
        })
    Assert-That ($strings.Count -eq 0) "$name expands no token, request or response value into a string"
    $escapes = @(Find-Nodes $body {
            param($n)
            $n -is [System.Management.Automation.Language.ThrowStatementAst] -or $n -is [System.Management.Automation.Language.ExitStatementAst] -or
            $n -is [System.Management.Automation.Language.ScriptBlockExpressionAst] -or $n -is [System.Management.Automation.Language.TrapStatementAst]
        })
    Assert-That ($escapes.Count -eq 0) "$name has no throw, exit, trap or script block"
    $catches = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.CatchClauseAst] })
    $badCatches = @($catches | Where-Object { (Get-FlatText $_.Body) -cne "{ $($script:pollUnknownReturn) }" })
    Assert-That ($catches.Count -eq 1 -and $badCatches.Count -eq 0) "$name turns any failure into the unknown result and nothing else"

    $returns = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.ReturnStatementAst] })
    $badReturns = @($returns | Where-Object { @($script:pollUnknownReturn, $script:pollResultReturn) -cnotcontains (Get-FlatText $_) })
    Assert-That ($returns.Count -gt 0 -and $badReturns.Count -eq 0) "$name returns only the unknown result or the parsed switch with the validated incidents"
    Assert-That ($statements.Count -gt 0 -and (Get-FlatText $statements[$statements.Count - 1]) -ceq $script:pollResultReturn -and @($returns | Where-Object { (Get-FlatText $_) -ceq $script:pollResultReturn }).Count -eq 1) "$name returns the switch and the incidents once, as its last statement"

    # The list inside an @(...) is a value, not a statement of the body: the statement that holds the @(...) is checked itself.
    $bare = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.PipelineAst] -and ($n.Parent -is [System.Management.Automation.Language.StatementBlockAst] -or $n.Parent -is [System.Management.Automation.Language.NamedBlockAst]) -and $n.Parent.Parent -isnot [System.Management.Automation.Language.ArrayExpressionAst] } | Where-Object {
            @('Add-Type -AssemblyName System.Net.Http', $script:pollHeaderAdd, '$request.Dispose()', '$response.Dispose()', '$client.Dispose()') -cnotcontains (Get-FlatText $_)
        })
    Assert-That ($bare.Count -eq 0) "$name has no statement that writes a value to the output"

    $badAssignments = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] } | Where-Object {
            $carries = @(Find-Nodes $_.Right { param($m) & $isTainted $m }).Count -gt 0
            $plain = $_.Left -is [type] "$language.VariableExpressionAst" -and -not $_.Left.Splatted -and $_.Left.VariablePath.IsUnqualified -and @('Equals', 'PlusEquals') -contains [string] $_.Operator
            $carries -and -not $plain
        })
    Assert-That ($badAssignments.Count -eq 0) "$name stores a token, request or response value only in a plain local variable"
    $allowedCalls = @($script:pollHeaderAdd, $script:pollSendCall, '$request.Dispose()', '$response.Dispose()', '$client.Dispose()', '$response.Content.ReadAsStringAsync()')
    $badCalls = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] } | Where-Object {
            $call = $_
            $onTainted = @(Find-Nodes $call.Expression { param($m) & $isTainted $m }).Count -gt 0
            # Arguments is $null, not empty, for a call without arguments.
            $withTainted = $false
            if ($call.Arguments) { $withTainted = @($call.Arguments | ForEach-Object { Find-Nodes $_ { param($m) & $isTainted $m } }).Count -gt 0 }
            ($onTainted -or $withTainted) -and $allowedCalls -cnotcontains (Get-FlatText $call)
        })
    Assert-That ($badCalls.Count -eq 0) "$name calls a method on, or with, a token, request or response value only for the header add, the send, the content read and the disposals"

    $reservedElsewhere = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] -and @('url', 'fallback', 'psi', 'matches') -contains (Get-VariableKey $n) })
    Assert-That ($reservedElsewhere.Count -eq 0) "$name uses none of the names url, fallback, psi and matches (the address variable is not called url)"

    # Validation of the answer: a field that is not a string of the right shape drops the incident (V24). Pinned here by
    # shape; what the guards accept and refuse at run time is tested with the runspace in the next step.
    $loops = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.ForEachStatementAst] })
    Assert-That ($loops.Count -eq 1 -and $loops[0].Variable.VariablePath.UserPath -ceq 'incident' -and (Get-FlatText $loops[0].Condition) -ceq '$parsed.incidents') "$name loops once over the parsed incidents"
    if ($loops.Count -eq 1) {
        $loopStatements = @($loops[0].Body.Statements)
        $guardFor = { param($field) @($loopStatements | Where-Object { $_ -is [System.Management.Automation.Language.IfStatementAst] -and $_.Clauses.Count -eq 1 -and $null -eq $_.ElseClause -and (Get-FlatText $_.Clauses[0].Item2) -ceq '{ continue }' -and (Get-FlatText $_.Clauses[0].Item1).StartsWith("`$incident.$field -isnot [string] -or ") }) }
        $idGuard = @(& $guardFor 'id')
        $kindGuard = @(& $guardFor 'kind')
        $labelGuard = @(& $guardFor 'label')
        $sourceGuard = @(& $guardFor 'source')
        Assert-That ($idGuard.Count -eq 1 -and (Get-FlatText $idGuard[0].Clauses[0].Item1).Contains('-cnotmatch ''^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\z''')) "$name drops an incident whose id is not a GUID in D form"
        Assert-That ($kindGuard.Count -eq 1 -and (Get-FlatText $kindGuard[0].Clauses[0].Item1).Contains('@(''disk-watcher'', ''session-waiting'') -cnotcontains $incident.kind')) "$name drops an incident whose kind is not in the closed list"
        Assert-That ($labelGuard.Count -eq 1 -and (Get-FlatText $labelGuard[0].Clauses[0].Item1).Contains('$incident.label.Length -gt 64') -and (Get-FlatText $labelGuard[0].Clauses[0].Item1).Contains('-cmatch ''\p{Cc}''')) "$name drops an incident whose label is over 64 characters or holds a control character"
        Assert-That ($sourceGuard.Count -eq 1 -and (Get-FlatText $sourceGuard[0].Clauses[0].Item1).Contains('@(''copilot'', ''claude'') -cnotcontains $incident.source')) "$name drops an incident whose source is not in the closed list"
        $routeIndex = -1
        for ($i = 0; $i -lt $loopStatements.Count; $i++) { if ((Get-FlatText $loopStatements[$i]) -ceq $script:pollRouteStatement) { $routeIndex = $i } }
        $lastGuard = ($idGuard + $kindGuard + $labelGuard + $sourceGuard | ForEach-Object { $loopStatements.IndexOf($_) } | Measure-Object -Maximum).Maximum
        Assert-That ($routeIndex -gt $lastGuard -and $routeIndex + 3 -eq $loopStatements.Count -and (Get-FlatText $loopStatements[$routeIndex + 2]) -ceq '$incidents += [pscustomobject]@{ Id = $incident.id; Kind = $incident.kind; Label = $incident.label; Source = $incident.source; Page = [string]$incident.page }') "$name checks the page against the shared grammar after the field checks and adds the incident last, as the only add"
        Assert-That ($routeIndex -ge 0 -and $routeIndex + 1 -lt $loopStatements.Count -and (Get-FlatText $loopStatements[$routeIndex + 1]) -ceq 'if ($null -eq $route) { continue }') "$name drops an incident whose page is not in the shared grammar"
        Assert-That ((Get-FlatText $loopStatements[0]) -ceq 'if ($incident -isnot [pscustomobject]) { continue }') "$name drops an element that is not an object"
    }
    Assert-That ((@(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.IfStatementAst] -and (Get-FlatText $n).StartsWith('if ($parsed -isnot [pscustomobject] -or $parsed.enabled -isnot [bool] -or $parsed.incidents -isnot [array]) { return $null }') })).Count -eq 1) "$name treats an answer without a boolean switch and an incident array as unknown"

    # S-e: the request goes through a handler that sets UseProxy to false, and no cmdlet or other client is used.
    $proxyAssignments = @(Find-Assignments $body '$handler.UseProxy')
    $handlerCreations = @(Find-Assignments $body '$handler' | Where-Object { (Get-FlatText $_.Right) -ceq '[System.Net.Http.HttpClientHandler]::new()' })
    $clientNews = @(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Static -and $n.Expression -is [System.Management.Automation.Language.TypeExpressionAst] -and $n.Expression.TypeName.FullName -ceq 'System.Net.Http.HttpClient' })
    Assert-That ($proxyAssignments.Count -eq 1 -and (Get-FlatText $proxyAssignments[0].Right) -ceq '$false') "$name sets UseProxy to false on its handler"
    Assert-That ($handlerCreations.Count -eq 1 -and $clientNews.Count -eq 1 -and (Get-FlatText $clientNews[0]) -ceq '[System.Net.Http.HttpClient]::new($handler)') "$name builds its one HttpClient from that handler"
    if ($proxyAssignments.Count -eq 1 -and $handlerCreations.Count -eq 1 -and $clientNews.Count -eq 1) {
        Assert-That ($handlerCreations[0].Extent.EndOffset -le $proxyAssignments[0].Extent.StartOffset -and $proxyAssignments[0].Extent.EndOffset -le $clientNews[0].Extent.StartOffset) "$name sets UseProxy after it creates the handler and before it creates the client"
    }
    $redirectAssignments = @(Find-Assignments $body '$handler.AllowAutoRedirect')
    Assert-That ($redirectAssignments.Count -eq 1 -and (Get-FlatText $redirectAssignments[0].Right) -ceq '$false') "$name sets AllowAutoRedirect to false on its handler, so a redirect is never followed"
    if ($redirectAssignments.Count -eq 1 -and $proxyAssignments.Count -eq 1 -and $clientNews.Count -eq 1) {
        Assert-That ($proxyAssignments[0].Extent.EndOffset -le $redirectAssignments[0].Extent.StartOffset -and $redirectAssignments[0].Extent.EndOffset -le $clientNews[0].Extent.StartOffset) "$name sets AllowAutoRedirect after UseProxy and before it creates the client"
    }
    $web = @(Find-Commands $body @('Invoke-WebRequest', 'iwr', 'Invoke-RestMethod', 'irm', 'curl', 'wget', 'New-Object'))
    Assert-That ($web.Count -eq 0) "$name uses no Invoke-WebRequest, Invoke-RestMethod or New-Object"
    $typeNames = @(@(Find-Nodes $body { param($n) $n -is [System.Management.Automation.Language.TypeExpressionAst] -or $n -is [System.Management.Automation.Language.TypeConstraintAst] } | ForEach-Object { $_.TypeName.FullName }) | Sort-Object -Unique)
    $otherTypes = @($typeNames | Where-Object { $script:pollTypeNames -cnotcontains $_ })
    Assert-That ($otherTypes.Count -eq 0) "$name uses only the HttpClient types and the plain value types it needs"
    $loadCalls = @(Find-Commands $body @('Add-Type'))
    $assemblyArgument = if ($loadCalls.Count -eq 1) { Get-NamedArgument $loadCalls[0] 'AssemblyName' } else { $null }
    Assert-That ($loadCalls.Count -eq 1 -and $assemblyArgument -and $assemblyArgument.Extent.Text -ceq 'System.Net.Http') "$name loads System.Net.Http with Add-Type -AssemblyName"
    $timeouts = @(Find-Assignments $body '$client.Timeout')
    Assert-That ($timeouts.Count -eq 1 -and (Get-FlatText $timeouts[0].Right) -ceq '[TimeSpan]::FromSeconds(3)') "$name gives its client a three second timeout"
    $addresses = @(Find-Assignments $body '$address')
    Assert-That ($addresses.Count -eq 1 -and (Get-FlatText $addresses[0].Right) -ceq '"http://127.0.0.1:$Port/api/v1/notifications/pending"') "$name builds its address from the loopback address and the port"
    $localhostNames = @(Find-Nodes $body { param($n) ($n -is [System.Management.Automation.Language.StringConstantExpressionAst] -or $n -is [System.Management.Automation.Language.ExpandableStringExpressionAst]) -and $n.Extent.Text -match 'localhost|\[::1\]' })
    Assert-That ($localhostNames.Count -eq 0) "$name never addresses the loopback by name"
}

# --- New-PollPowerShell and the tick wiring (S-d) ---
# The poll runs in a background runspace that starts from an InitialSessionState holding exactly the functions the poll
# reaches, each copied from its single definition. Nothing about the request (token, address, response) is handed to the
# runspace: the poll reads its own data. tray-poll.tests.ps1 runs the real thing; these checks pin the shape.
$script:pollRunspaceFunctions = @('Invoke-NotificationPoll', 'Get-ListenerState', 'Test-InstalledServerListening', 'Read-ApiToken', 'ConvertTo-DashboardRoute')
$script:pollReservedNames = @('url', 'fallback', 'token', 'psi', 'matches', 'request', 'client', 'response', 'body', 'parsed', 'incidents', 'incident', 'route')

# The functions defined in the file that the named function reaches by command name, itself included (transitive closure).
function Get-FunctionClosure($Ast, [string] $Root) {
    $defined = @{}
    foreach ($definition in (Find-Nodes $Ast { param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] })) { $defined[$definition.Name] = $definition }
    $seen = New-Object System.Collections.Generic.List[string]
    $queue = New-Object System.Collections.Generic.Queue[string]
    $queue.Enqueue($Root)
    while ($queue.Count -gt 0) {
        $current = $queue.Dequeue()
        if ($seen -contains $current -or -not $defined.ContainsKey($current)) { continue }
        $seen.Add($current)
        foreach ($command in (Find-Nodes $defined[$current] { param($n) $n -is [System.Management.Automation.Language.CommandAst] })) {
            $commandName = [string] $command.GetCommandName()
            if ($commandName -and $defined.ContainsKey($commandName)) { $queue.Enqueue($commandName) }
        }
    }
    return @($seen)
}

function Test-PollRunspace($Ast, $PollFunction) {
    $language = 'System.Management.Automation.Language'
    $creators = @(Find-Functions $Ast 'New-PollPowerShell')
    Assert-That ($creators.Count -eq 1) 'tray.ps1 defines New-PollPowerShell exactly once'
    if ($creators.Count -ne 1) { return }
    $creator = $creators[0]
    Assert-That ([object]::ReferenceEquals($creator.Parent.Parent, $Ast)) 'New-PollPowerShell is defined at script level in tray.ps1'

    # The five names are the closure of the poll: a new helper the poll calls must be added to the runspace and to this list together.
    $closure = @(Get-FunctionClosure $Ast 'Invoke-NotificationPoll')
    Assert-That ((@($closure | Sort-Object) -join ',') -ceq (@($script:pollRunspaceFunctions | Sort-Object) -join ',')) 'the functions tray.ps1 defines that Invoke-NotificationPoll reaches are exactly the five the runspace holds'

    # Exactly five definitions, each read from the single definition through ${function:<name>}, and only here.
    $sources = @(Find-Nodes $creator { param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] -and $n.VariablePath.UserPath -clike 'function:*' })
    $sourceNames = @($sources | ForEach-Object { $_.VariablePath.UserPath.Substring('function:'.Length) })
    Assert-That ($sources.Count -eq 5 -and (@($sourceNames | Sort-Object) -join ',') -ceq (@($script:pollRunspaceFunctions | Sort-Object) -join ',')) 'New-PollPowerShell copies exactly the five functions, each through ${function:<name>}'
    $copiedElsewhere = @(Find-Nodes $Ast { param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] -and $n.VariablePath.UserPath -clike 'function:*' } | Where-Object { -not (Test-Inside $_ $creator) })
    Assert-That ($copiedElsewhere.Count -eq 0) 'tray.ps1 reads a function definition through the function: drive only inside New-PollPowerShell'
    $tables = @(Find-Nodes $creator { param($n) $n -is [System.Management.Automation.Language.HashtableAst] })
    $tableOk = $tables.Count -eq 1 -and $tables[0].KeyValuePairs.Count -eq 5
    if ($tableOk) {
        foreach ($pair in $tables[0].KeyValuePairs) {
            $valueText = Get-FlatText $pair.Item2
            $keyText = $pair.Item1.Value
            if ($valueText -cne ('${function:' + $keyText + '}')) { $tableOk = $false }
        }
    }
    Assert-That $tableOk 'New-PollPowerShell pairs each of the five names with its own ${function:<name>}'

    # One session state: built by CreateDefault, with one function entry type, kept in a script variable and built once.
    $stateTypes = @(Find-Nodes $Ast { param($n) ($n -is [System.Management.Automation.Language.TypeExpressionAst] -or $n -is [System.Management.Automation.Language.TypeConstraintAst]) -and $n.TypeName.FullName -match 'InitialSessionState' })
    $stateOutside = @($stateTypes | Where-Object { -not (Test-Inside $_ $creator) })
    Assert-That ($stateTypes.Count -ge 1 -and $stateOutside.Count -eq 0) 'tray.ps1 names InitialSessionState only inside New-PollPowerShell'
    $defaultCalls = @(Find-Nodes $creator { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Static -and $n.Member.Value -ceq 'CreateDefault' -and $n.Expression.TypeName.FullName -match 'InitialSessionState$' })
    $entryNews = @(Find-Nodes $creator { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Static -and $n.Member.Value -ceq 'new' -and $n.Expression -is [System.Management.Automation.Language.TypeExpressionAst] -and $n.Expression.TypeName.FullName -match 'SessionStateFunctionEntry$' })
    Assert-That ($defaultCalls.Count -eq 1 -and $entryNews.Count -eq 1) 'New-PollPowerShell starts from CreateDefault and creates function entries in one place'
    $stateAssignments = @(Find-Nodes $Ast { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -ceq '$script:pollSessionState' })
    $guarded = @($stateAssignments | Where-Object { $assignment = $_; @(Find-Nodes $creator { param($n) $n -is [System.Management.Automation.Language.IfStatementAst] -and (Get-FlatText $n.Clauses[0].Item1) -ceq '$null -eq $script:pollSessionState' -and (Test-Inside $assignment $n.Clauses[0].Item2) }).Count -eq 1 })
    Assert-That ($stateAssignments.Count -eq 2 -and $guarded.Count -eq 1) 'the session state is a script variable, set to $null once and built once inside New-PollPowerShell, then reused'

    # The runspace stops on an error, so a missing function ends the poll as unknown before anything is sent: the session
    # state carries one variable entry, ErrorActionPreference = Stop, added to its Variables.
    $variableNews = @(Find-Nodes $creator { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Static -and $n.Member.Value -ceq 'new' -and $n.Expression -is [System.Management.Automation.Language.TypeExpressionAst] -and $n.Expression.TypeName.FullName -match 'SessionStateVariableEntry$' })
    $variableAdds = @(Find-Nodes $creator { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member.Value -ceq 'Add' -and $n.Expression.Extent.Text -ceq '$state.Variables' })
    $stopEntry = $variableNews.Count -eq 1 -and $variableNews[0].Arguments.Count -ge 2 -and $variableNews[0].Arguments[0].Extent.Text -ceq "'ErrorActionPreference'" -and $variableNews[0].Arguments[1].Extent.Text -ceq "'Stop'"
    Assert-That ($stopEntry -and $variableAdds.Count -eq 1 -and $variableAdds[0].Arguments.Count -eq 1 -and (Test-Inside $variableNews[0] $variableAdds[0])) 'the session state in New-PollPowerShell carries one variable entry, ErrorActionPreference = Stop, so the runspace stops on an error'

    # What the runspace is given: the command, and two parameters that are not data of the request.
    $created = @(Find-Nodes $creator { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Static -and $n.Member.Value -ceq 'Create' -and $n.Expression.TypeName.FullName -match 'powershell$' })
    Assert-That ($created.Count -eq 1 -and $created[0].Arguments.Count -eq 1 -and $created[0].Arguments[0].Extent.Text -ceq '$script:pollSessionState') 'New-PollPowerShell creates its one PowerShell from the shared session state'
    $members = @(Find-Nodes $creator { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member -is [System.Management.Automation.Language.StringConstantExpressionAst] })
    $argumentCalls = @($members | Where-Object { @('AddArgument', 'AddParameters', 'AddScript', 'AddStatement') -ccontains $_.Member.Value })
    Assert-That ($argumentCalls.Count -eq 0) 'New-PollPowerShell passes the poll no argument list, script text or statement'
    $commandCalls = @($members | Where-Object { $_.Member.Value -ceq 'AddCommand' })
    Assert-That ($commandCalls.Count -eq 1 -and $commandCalls[0].Arguments.Count -eq 1 -and $commandCalls[0].Arguments[0].Extent.Text -ceq "'Invoke-NotificationPoll'") 'New-PollPowerShell adds exactly one command, Invoke-NotificationPoll'
    $parameterCalls = @($members | Where-Object { $_.Member.Value -ceq 'AddParameter' })
    $parameterTexts = @($parameterCalls | ForEach-Object { (Get-FlatText $_.Arguments[0]) + '=' + (Get-FlatText $_.Arguments[1]) })
    Assert-That ($parameterCalls.Count -eq 2 -and @($parameterCalls | Where-Object { $_.Arguments.Count -ne 2 }).Count -eq 0 -and (@($parameterTexts | Sort-Object) -join ',') -ceq "'Port'=`$Port,'ServerExe'=`$ServerExe") 'New-PollPowerShell passes the poll only -Port and -ServerExe, taken from its own parameters'
    $reservedInCreator = @(Find-Nodes $creator { param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] -and $script:pollReservedNames -contains (Get-VariableKey $n) })
    Assert-That ($reservedInCreator.Count -eq 0) 'New-PollPowerShell uses none of the reserved token, request and response names'
    $pollNames = @(Find-Nodes $Ast { param($n) $n -is [System.Management.Automation.Language.StringConstantExpressionAst] -and $n.Value -ceq 'Invoke-NotificationPoll' } | Where-Object { -not (Test-Inside $_ $creator) })
    Assert-That ($pollNames.Count -eq 0 -and (Find-Commands $Ast @('Invoke-NotificationPoll')).Count -eq 0) 'only New-PollPowerShell names Invoke-NotificationPoll: the UI thread never runs the poll itself'

    # The tick: one start, one place that takes the answer, and the poll starts only after a healthy probe.
    $starters = @(Find-Functions $Ast 'Start-NotificationPoll')
    $finishers = @(Find-Functions $Ast 'Complete-NotificationPoll')
    Assert-That ($starters.Count -eq 1 -and $finishers.Count -eq 1) 'tray.ps1 defines Start-NotificationPoll and Complete-NotificationPoll once each'
    $creatorCalls = @(Find-Commands $Ast @('New-PollPowerShell'))
    Assert-That ($creatorCalls.Count -eq 1 -and $starters.Count -eq 1 -and (Test-Inside $creatorCalls[0] $starters[0])) 'New-PollPowerShell is called from Start-NotificationPoll only'
    if ($starters.Count -eq 1) {
        $first = @($starters[0].Body.EndBlock.Statements)[0]
        Assert-That ($first -is [type] "$language.IfStatementAst" -and (Get-FlatText $first) -ceq 'if ($script:notificationPoll) { return $false }') 'Start-NotificationPoll skips the poll when one is still running'
    }
    $tick = Get-HandlerBlock $Ast '$pollTimer' 'add_Tick'
    Assert-That ($null -ne $tick) 'the pollTimer has one Tick handler'
    if ($null -ne $tick) {
        $startCalls = @(Find-Commands $tick @('Start-NotificationPoll'))
        $completeCalls = @(Find-Commands $tick @('Complete-NotificationPoll'))
        Assert-That ($startCalls.Count -eq 1 -and $completeCalls.Count -eq 1) 'the Tick handler starts a poll once and takes a finished one once'
        if ($startCalls.Count -eq 1) {
            $startGuards = @(Find-Nodes $tick { param($n) $n -is [System.Management.Automation.Language.IfStatementAst] -and (Get-FlatText $n.Clauses[0].Item1) -ceq '$up' -and (Test-Inside $startCalls[0] $n.Clauses[0].Item2) })
            Assert-That ($startGuards.Count -ge 1) 'the Tick handler starts a poll only after a healthy probe'
            $portArgument = Get-NamedArgument $startCalls[0] 'Port'
            $exeArgument = Get-NamedArgument $startCalls[0] 'ServerExe'
            Assert-That ($portArgument -and $portArgument.Extent.Text -ceq '$Port' -and $exeArgument -and $exeArgument.Extent.Text -ceq "(Join-Path `$PSScriptRoot 'SessionInsights.Web.exe')") 'the Tick handler polls its own port and checks the installed server path'
        }
    }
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
# Stands in for Get-ListenerState the same way: the state a case asks for, and the calls it received.
function Get-ListenerState([int] $Port, [string] $ServerExe) {
    [void] $script:stateCalls.Add(@($Port, $ServerExe))
    return $script:stateResult
}
'@
$script:stateCalls = New-Object System.Collections.ArrayList
$script:stateResult = 'None'
# The launch outcomes of the builder for every combination of the two stubs and ServerUp (shared with the other launcher tests).
$script:launcherGuardRows = @((Get-Content -LiteralPath (Join-Path $PSScriptRoot 'fixtures\launcher-vectors.json') -Raw | ConvertFrom-Json).launcherGuard)
# The listening rows on the dashboard port, in either address family, and the state they read as (shared with the C# tests).
$script:listenerRowVectors = @((Get-Content -LiteralPath (Join-Path $PSScriptRoot 'fixtures\launcher-vectors.json') -Raw | ConvertFrom-Json).listenerRows)

# The tray's pending-open step for a pending open, its deadline, and whether the last probe answered (shared vectors).
$script:pendingOpenVectors = @((Get-Content -LiteralPath (Join-Path $PSScriptRoot 'fixtures\launcher-vectors.json') -Raw | ConvertFrom-Json).pendingOpen)

# The tray's foreign-listener notice for a listener state and whether it is shown already (shared vectors).
$script:foreignNoticeVectors = @((Get-Content -LiteralPath (Join-Path $PSScriptRoot 'fixtures\launcher-vectors.json') -Raw | ConvertFrom-Json).foreignNotice)

# The stub case for one listener-row vector: one stubbed connection row per vector row, in the order given.
function Get-ListenerRowCase($Vector) {
    $ids = @(); $addresses = @(); $paths = @{}
    $index = 0
    foreach ($row in @($Vector.rows)) {
        $id = 100 + $index
        $index++
        $ids += $id
        $addresses += [string] $row.address
        if ($row.process -ceq 'installed') { $paths[$id] = 'C:\app\SessionInsights.Web.exe' }
        elseif ($row.process -ceq 'other') { $paths[$id] = 'C:\other\x.exe' }
    }
    return @{ Pids = $ids; Addresses = $addresses; Paths = $paths }
}

# Runs the URL builder copies in the calling function's own scope, so each case sees only its own text.
function Invoke-BuilderCases([string] $Label, [string] $FunctionText, [string] $DataRoot) {
    . ([scriptblock]::Create((Use-AppRoot $FunctionText)))
    . ([scriptblock]::Create($script:ownerStubText))
    $script:ownerCalls.Clear()
    $script:stateCalls.Clear()
    $script:ownerResult = $true
    $script:stateResult = 'None'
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

    # Another process holds the port: nothing is opened (the builder throws a fixed id, with no output).
    $script:ownerResult = $false
    $script:stateResult = 'Other'
    $foreign = @(try { Get-LaunchUrl -Port 5180 -Path '' -ServerUp $true -StartingPageUri $starting *>&1 } catch { $_ })
    Assert-That ($foreign.Count -eq 1 -and $foreign[0] -is [System.Management.Automation.ErrorRecord] -and $foreign[0].FullyQualifiedErrorId -ceq 'SessionInsights.AnotherListener') "$Label up, another process listens on the port: opens nothing"
    $foreignChangelog = @(try { Get-LaunchUrl -Port 5180 -Path 'changelog' -ServerUp $true -StartingPageUri $starting *>&1 } catch { $_ })
    Assert-That ($foreignChangelog.Count -eq 1 -and $foreignChangelog[0] -is [System.Management.Automation.ErrorRecord] -and $foreignChangelog[0].FullyQualifiedErrorId -ceq 'SessionInsights.AnotherListener') "$Label up, changelog, another process listens on the port: opens nothing"

    # Nothing listens although the server was reported up: the startup page, without a token.
    $script:stateResult = 'None'
    $gone = @(Get-LaunchUrl -Port 5180 -Path '' -ServerUp $true -StartingPageUri $starting *>&1)
    Assert-That ($gone.Count -eq 1 -and $gone[0] -ceq "$starting#port=5180") "$Label up, nothing listens: starting page with the port only"
    Assert-That (-not $gone[0].Contains($valid)) "$Label up, nothing listens: result does not contain the token"
    $goneChangelog = @(Get-LaunchUrl -Port 5180 -Path 'changelog' -ServerUp $true -StartingPageUri $starting *>&1)
    Assert-That ($goneChangelog.Count -eq 1 -and $goneChangelog[0] -ceq "$starting#port=5180&path=changelog") "$Label up, changelog, nothing listens: starting page with port and path"

    # The token file is not read at all unless the check for the installed server passed.
    $script:tokenReads = 0
    & {
        function Read-ApiToken { $script:tokenReads++; return $null }
        $script:ownerResult = $false
        $script:stateResult = 'Other'
        try { [void] (Get-LaunchUrl -Port 5180 -Path '' -ServerUp $true -StartingPageUri $starting) } catch { $null = $_ }
        $readsWhenOther = $script:tokenReads
        $script:stateResult = 'Installed'
        [void] (Get-LaunchUrl -Port 5180 -Path '' -ServerUp $true -StartingPageUri $starting)
        $readsWhenChanged = $script:tokenReads
        $script:ownerResult = $true
        [void] (Get-LaunchUrl -Port 5180 -Path '' -ServerUp $true -StartingPageUri $starting)
        Assert-That ($readsWhenOther -eq 0) "$Label up, another process listens on the port: the token file is not read"
        Assert-That ($readsWhenChanged -eq 0) "$Label up, the listener changed after the check: the token file is not read"
        Assert-That ($script:tokenReads -eq 1) "$Label up, listener is the installed server: the token file is read once"
    }

    # Every combination of ServerUp, the installed-server check and the listener state, from the shared vectors.
    Assert-That ($script:launcherGuardRows.Count -eq 12) "$Label the shared vectors hold all 12 launch guard rows"
    foreach ($row in $script:launcherGuardRows) {
        $script:ownerResult = [bool] $row.installed
        $script:stateResult = [string] $row.state
        $script:ownerCalls.Clear()
        $script:stateCalls.Clear()
        $rowName = "$Label server up $($row.serverUp), installed check $($row.installed), state $($row.state)"
        $result = @(try { Get-LaunchUrl -Port 5180 -Path '' -ServerUp ([bool] $row.serverUp) -StartingPageUri $starting *>&1 } catch { $_ })
        if ($row.kind -ceq 'nothing') {
            Assert-That ($result.Count -eq 1 -and $result[0] -is [System.Management.Automation.ErrorRecord] -and $result[0].FullyQualifiedErrorId -ceq 'SessionInsights.AnotherListener') "$rowName opens nothing"
        } elseif ($row.kind -ceq 'startup') {
            Assert-That ($result.Count -eq 1 -and $result[0] -ceq "$starting#port=5180") "$rowName opens the startup page"
        } else {
            Assert-That ($result.Count -eq 1 -and $result[0] -ceq "http://127.0.0.1:5180/#token=$valid") "$rowName opens the dashboard with the token"
        }
        $stateExpected = if ($row.kind -ceq 'dashboard') { 0 } else { 1 }
        Assert-That ($script:stateCalls.Count -eq $stateExpected) "$rowName looks at the listener state $stateExpected time(s)"
        if ($script:stateCalls.Count -eq 1) {
            Assert-That ($script:stateCalls[0][0] -eq 5180 -and $script:stateCalls[0][1] -ceq (Join-Path $script:appRoot 'SessionInsights.Web.exe')) "$rowName asks about the port and the installed server path"
        }
    }
    # -NoStartupPage: where the startup page was returned, the call throws NotReady instead; everything else is unchanged.
    foreach ($row in $script:launcherGuardRows) {
        $script:ownerResult = [bool] $row.installed
        $script:stateResult = [string] $row.state
        $rowName = "$Label -NoStartupPage, server up $($row.serverUp), installed check $($row.installed), state $($row.state)"
        $result = @(try { Get-LaunchUrl -Port 5180 -Path '' -ServerUp ([bool] $row.serverUp) -StartingPageUri $starting -NoStartupPage *>&1 } catch { $_ })
        if ($row.kind -ceq 'nothing') {
            Assert-That ($result.Count -eq 1 -and $result[0] -is [System.Management.Automation.ErrorRecord] -and $result[0].FullyQualifiedErrorId -ceq 'SessionInsights.AnotherListener') "$rowName still opens nothing"
        } elseif ($row.kind -ceq 'startup') {
            Assert-That ($result.Count -eq 1 -and $result[0] -is [System.Management.Automation.ErrorRecord] -and $result[0].FullyQualifiedErrorId -clike 'SessionInsights.NotReady,*') "$rowName raises NotReady instead of returning the startup page"
        } else {
            Assert-That ($result.Count -eq 1 -and $result[0] -ceq "http://127.0.0.1:5180/#token=$valid") "$rowName still opens the dashboard with the token"
        }
    }
    $script:ownerResult = $true
    $script:stateResult = 'None'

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
        $addresses = @(if ($script:ownerCase.ContainsKey('Addresses')) { $script:ownerCase.Addresses })
        $index = 0
        foreach ($listenerPid in $script:ownerCase.Pids) {
            $address = if ($index -lt $addresses.Count) { $addresses[$index] } else { '127.0.0.1' }
            $index++
            [pscustomobject]@{ OwningProcess = $listenerPid; LocalAddress = $address }
        }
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
    # Every row on the port counts, in either address family: only the installed server on 127.0.0.1 reads as Installed.
    Assert-That ($script:listenerRowVectors.Count -eq 16) "$Label listener rows: the vectors file holds V1 to V16"
    foreach ($vector in $script:listenerRowVectors) {
        $outcome = Invoke-ListenerStateCase $FunctionText (Get-ListenerRowCase $vector)
        Assert-That ($outcome.Count -eq 1 -and $outcome[0] -is [string] -and $outcome[0] -ceq $vector.expected) "$Label listener rows $($vector.case): $($vector.expected)"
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
        $addresses = @(if ($script:ownerCase.ContainsKey('Addresses')) { $script:ownerCase.Addresses })
        $index = 0
        foreach ($listenerPid in $script:ownerCase.Pids) {
            $address = if ($index -lt $addresses.Count) { $addresses[$index] } else { '127.0.0.1' }
            $index++
            [pscustomobject]@{ OwningProcess = $listenerPid; LocalAddress = $address }
        }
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
    # The list is compared across the two files that carry the functions: the tray and the Start Menu launcher.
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
                    Assert-That ($null -ne $outcome.NetArgs -and $null -eq $outcome.NetArgs.LocalAddress) "$copy listener check asks for every listener on the port, not only one address"
                    Assert-That ($null -ne $outcome.NetArgs -and $outcome.NetArgs.LocalPort -eq 4455) "$copy listener check asks for the given port"
                    Assert-That ($null -ne $outcome.NetArgs -and $outcome.NetArgs.State -ceq 'Listen') "$copy listener check asks for the Listen state"
                }
            }

            foreach ($vector in $script:listenerRowVectors) {
                $outcome = Invoke-OwnerCase $text (Get-ListenerRowCase $vector)
                $installed = $vector.expected -ceq 'Installed'
                Assert-That ($outcome.Result.Count -eq 1 -and $outcome.Result[0] -is [bool] -and $outcome.Result[0] -eq $installed) "$copy listener check, rows $($vector.case): $installed"
            }

            # The real lookup against real sockets of this process, bound to the loopback addresses only (the any address
            # raises a firewall prompt on a developer machine; the stubbed rows above cover it).
            $real = & {
                . ([scriptblock]::Create($text))
                $ownExe = (Get-Process -Id $PID).Path
                $v4 = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
                $v4.Start()
                $v6 = $null
                $v6Only = $null
                try {
                    $port = $v4.LocalEndpoint.Port
                    $row = @(Get-NetTCPConnection -LocalPort $port -State Listen)
                    $alone = Get-ListenerState -Port $port -ServerExe $ownExe
                    $foreign = Get-ListenerState -Port $port -ServerExe 'C:\not\the\installed\SessionInsights.Web.exe'
                    $withV6 = $null
                    try {
                        $v6 = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::IPv6Loopback, $port)
                        $v6.Start()
                        $withV6 = Get-ListenerState -Port $port -ServerExe $ownExe
                    } catch { $v6 = $null }
                    $v6OnlyState = $null
                    try {
                        $v6Only = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::IPv6Loopback, 0)
                        $v6Only.Start()
                        $v6OnlyState = Get-ListenerState -Port $v6Only.LocalEndpoint.Port -ServerExe $ownExe
                    } catch { $v6Only = $null }
                    [pscustomobject]@{ Addresses = @($row | ForEach-Object { [string] $_.LocalAddress }); Alone = $alone; Foreign = $foreign; WithV6 = $withV6; V6OnlyState = $v6OnlyState }
                } finally {
                    $v4.Stop()
                    if ($null -ne $v6) { $v6.Stop() }
                    if ($null -ne $v6Only) { $v6Only.Stop() }
                }
            }
            Assert-That ($real.Addresses.Count -eq 1 -and $real.Addresses[0] -ceq '127.0.0.1') "$copy real socket: the 127.0.0.1 listener's row says LocalAddress 127.0.0.1"
            Assert-That ($real.Alone -ceq 'Installed') "$copy real socket: this process alone on 127.0.0.1 reads as the installed server"
            Assert-That ($real.Foreign -ceq 'Other') "$copy real socket: another program's path on 127.0.0.1 reads as Other"
            if ($null -ne $real.WithV6) { Assert-That ($real.WithV6 -ceq 'Other') "$copy real socket: a listener on ::1 next to the server reads as Other" }
            if ($null -ne $real.V6OnlyState) { Assert-That ($real.V6OnlyState -ceq 'Other') "$copy real socket: a listener on ::1 alone reads as Other" }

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
    Assert-That ($openCalls.Count -eq 4) 'tray.ps1 calls Open-Dashboard exactly four times (open, changelog, left click, pending open)'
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

    # The opener catches the nothing-to-open case by its exact id, shows the fixed balloon text and rethrows anything else.
    if ($openers.Count -eq 1 -and $trayUrlCalls.Count -eq 1) {
        $openerTries = @(Find-Nodes $openers[0] { param($n) $n -is [System.Management.Automation.Language.TryStatementAst] })
        Assert-That ($openerTries.Count -eq 1 -and $openerTries[0].CatchClauses.Count -eq 1 -and $null -eq $openerTries[0].Finally) 'tray.ps1 Open-Dashboard has one try with one catch'
        if ($openerTries.Count -eq 1 -and $openerTries[0].CatchClauses.Count -eq 1) {
            $openerTry = $openerTries[0]
            $openerCatch = $openerTry.CatchClauses[0]
            Assert-That ((Test-Inside $trayUrlCalls[0] $openerTry.Body) -and @(Find-ProcessStarts $openers[0] | Where-Object { Test-Inside $_ $openerTry.Body }).Count -eq 1) 'tray.ps1 Open-Dashboard runs the address lookup and the one process start inside the try'
            $idIfs = @(Find-Nodes $openerCatch.Body { param($n) $n -is [System.Management.Automation.Language.IfStatementAst] -and $n.Clauses[0].Item1.Extent.Text -ceq '$_.FullyQualifiedErrorId -ceq ''SessionInsights.AnotherListener''' })
            Assert-That ($idIfs.Count -eq 1 -and $idIfs[0].Clauses.Count -eq 2 -and $idIfs[0].Clauses[1].Item1.Extent.Text -ceq '$_.FullyQualifiedErrorId -clike ''SessionInsights.NotReady,*''' -and $null -ne $idIfs[0].ElseClause -and $idIfs[0].ElseClause.Statements.Count -eq 1 -and $idIfs[0].ElseClause.Statements[0] -is [System.Management.Automation.Language.ThrowStatementAst]) 'tray.ps1 Open-Dashboard catches SessionInsights.AnotherListener and SessionInsights.NotReady by their exact ids and rethrows any other error'
            $balloons = @(Find-Nodes $openerCatch.Body { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member.Value -ceq 'ShowBalloonTip' })
            Assert-That ($balloons.Count -eq 1 -and $balloons[0].Arguments.Count -eq 4 -and $balloons[0].Arguments[1].Extent.Text -ceq '''Session Insights''') 'tray.ps1 Open-Dashboard shows one balloon titled Session Insights when nothing is opened'
            if ($balloons.Count -eq 1 -and $balloons[0].Arguments.Count -eq 4) {
                $balloonText = $balloons[0].Arguments[2]
                $balloonTemplate = 'Dashboard not opened. Another program is using port $Port, or Session Insights cannot check which program it is. Close that program and try again.'
                Assert-That ($balloonText -is [System.Management.Automation.Language.ExpandableStringExpressionAst] -and $balloonText.Value -ceq $balloonTemplate -and $balloonText.NestedExpressions.Count -eq 1 -and $balloonText.NestedExpressions[0].Extent.Text -ceq '$Port') 'tray.ps1 Open-Dashboard balloon text is the fixed template and its only variable is $Port'
            }
            $catchSources = @(Find-Nodes $openerCatch.Body { param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] -and @('psi', 'url', 'token', 'fallback') -contains $n.VariablePath.UserPath.ToLowerInvariant() })
            Assert-That ($catchSources.Count -eq 0) 'tray.ps1 Open-Dashboard catch refers to no address or token'
        }
    }

    # --- Pending open and foreign-listener notice (tray): the pure functions, and how the tick uses them ---
    $stepFunctions = @(Find-Functions $trayAst 'Get-PendingOpenStep')
    Assert-That ($stepFunctions.Count -eq 1) 'tray.ps1 defines Get-PendingOpenStep exactly once'
    if ($stepFunctions.Count -eq 1) {
        $stepNow = [DateTime]::new(2026, 1, 1, 12, 0, 0)
        foreach ($row in $script:pendingOpenVectors) {
            $step = & { . ([scriptblock]::Create($stepFunctions[0].Extent.Text)); Get-PendingOpenStep -Now $stepNow -Deadline $stepNow.AddSeconds([int] $row.deadlineIn) -Up ([bool] $row.up) -HasPending ([bool] $row.pending) }
            Assert-That ($step -ceq $row.step) "pending open step, $($row.case): $($row.step)"
        }
    }
    $noticeFunctions = @(Find-Functions $trayAst 'Get-ForeignListenerNotice')
    Assert-That ($noticeFunctions.Count -eq 1) 'tray.ps1 defines Get-ForeignListenerNotice exactly once'
    if ($noticeFunctions.Count -eq 1) {
        foreach ($row in $script:foreignNoticeVectors) {
            $notice = & { . ([scriptblock]::Create($noticeFunctions[0].Extent.Text)); Get-ForeignListenerNotice -State ([string] $row.state) -Shown ([bool] $row.shown) }
            Assert-That ($notice -ceq $row.result) "foreign listener notice, $($row.case): $($row.result)"
        }
        # A second show only after a reset: feed a sequence of states through the function and the shown flag it implies.
        $shown = $false
        $sequence = foreach ($state in 'Other', 'Other', 'Installed', 'Other', 'None', 'Other') {
            $notice = & { . ([scriptblock]::Create($noticeFunctions[0].Extent.Text)); Get-ForeignListenerNotice -State $state -Shown $shown }
            if ($notice -ceq 'show') { $shown = $true } elseif ($notice -ceq 'reset') { $shown = $false }
            $notice
        }
        Assert-That (($sequence -join ',') -ceq 'show,none,reset,show,reset,show') 'the foreign listener notice shows once per appearance and again only after the port was clean'
    }
    $foreignBalloons = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] -and $n.Member.Value -ceq 'ShowBalloonTip' -and $n.Extent.Text -match 'Notifications and update notices paused' })
    Assert-That ($foreignBalloons.Count -eq 1 -and $foreignBalloons[0].Arguments[2] -is [System.Management.Automation.Language.ExpandableStringExpressionAst] -and $foreignBalloons[0].Arguments[2].NestedExpressions.Count -eq 1 -and $foreignBalloons[0].Arguments[2].NestedExpressions[0].Extent.Text -ceq '$Port') 'the foreign listener balloon is one fixed text whose only variable is the port (no path, process or user)'
    $dueSets = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -ceq '$script:foreignCheckDue' -and $n.Right.Extent.Text -ceq '$Now.AddMinutes(5)' })
    Assert-That ($dueSets.Count -eq 1) 'the foreign listener check runs at most every 5 minutes'
    $pendingCalls = @(Find-Commands $trayAst @('Get-PendingOpenStep'))
    $serverUpSets = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -ceq '$script:serverUp' -and $n.Right.Extent.Text -ceq '$up' })
    Assert-That ($pendingCalls.Count -eq 1 -and $serverUpSets.Count -eq 1 -and $serverUpSets[0].Extent.EndOffset -le $pendingCalls[0].Extent.StartOffset) 'the pending open step is evaluated after the tick has set $script:serverUp from the probe'
    $pendingOpenCalls = @(Find-Commands $trayAst @('Open-Dashboard') | Where-Object { $_.Extent.Text -match '-Pending' })
    Assert-That ($pendingOpenCalls.Count -eq 1 -and $pendingOpenCalls[0].Extent.Text -ceq 'Open-Dashboard -Path $script:pendingOpen.Path -Pending') 'the tick opens a pending path with Open-Dashboard -Pending, and nowhere else'
    if ($openers.Count -eq 1) {
        $pendingParam = @($openers[0].Parameters | Where-Object { $_.Name.VariablePath.UserPath -ceq 'Pending' })
        Assert-That ($pendingParam.Count -eq 1 -and $pendingParam[0].StaticType -eq [System.Management.Automation.SwitchParameter]) 'Open-Dashboard has a -Pending switch'
        $clears = @(Find-Nodes $openers[0] { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -ceq '$script:pendingOpen' -and $n.Right.Extent.Text -ceq '$null' })
        Assert-That ($clears.Count -eq 2) 'Open-Dashboard clears the pending open after an open and when another listener is found'
        $arms = @(Find-Nodes $openers[0] { param($n) $n -is [System.Management.Automation.Language.IfStatementAst] -and $n.Clauses[0].Item1.Extent.Text -ceq '-not $Pending -and -not $wasUp' })
        Assert-That ($arms.Count -eq 1 -and $arms[0].Extent.Text -match 'pendingOpenSeconds') 'only a click (not a pending open) made while the server was down arms a pending open'
    }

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

    # The launcher body catches the nothing-to-open case by its exact id, silently, and rethrows anything else.
    if ($launcherUrlCalls.Count -eq 1 -and $launcherProcessStarts.Count -eq 1) {
        $launcherTries = @(Find-Nodes $launcherAst { param($n) $n -is [System.Management.Automation.Language.TryStatementAst] -and (Test-Inside $launcherUrlCalls[0] $n.Body) })
        Assert-That ($launcherTries.Count -eq 1 -and $launcherTries[0].CatchClauses.Count -eq 1 -and $null -eq $launcherTries[0].Finally) 'start-session-insights.ps1 runs the address lookup inside one try with one catch'
        if ($launcherTries.Count -eq 1 -and $launcherTries[0].CatchClauses.Count -eq 1) {
            $launcherCatch = $launcherTries[0].CatchClauses[0]
            Assert-That (Test-Inside $launcherProcessStarts[0] $launcherTries[0].Body) 'start-session-insights.ps1 starts the process inside the same try'
            $launcherIdIfs = @(Find-Nodes $launcherCatch.Body { param($n) $n -is [System.Management.Automation.Language.IfStatementAst] -and $n.Clauses[0].Item1.Extent.Text -ceq '$_.FullyQualifiedErrorId -ceq ''SessionInsights.AnotherListener''' })
            Assert-That ($launcherIdIfs.Count -eq 1 -and $null -ne $launcherIdIfs[0].ElseClause -and $launcherIdIfs[0].ElseClause.Statements.Count -eq 1 -and $launcherIdIfs[0].ElseClause.Statements[0] -is [System.Management.Automation.Language.ThrowStatementAst]) 'start-session-insights.ps1 catches SessionInsights.AnotherListener by its exact id and rethrows any other error'
            $launcherCatchOutput = @(Find-Nodes $launcherCatch.Body { param($n) $n -is [System.Management.Automation.Language.CommandAst] -or $n -is [System.Management.Automation.Language.InvokeMemberExpressionAst] })
            Assert-That ($launcherCatchOutput.Count -eq 0) 'start-session-insights.ps1 shows and runs nothing when it catches SessionInsights.AnotherListener'
        }
    }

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

    # --- The Start Menu launcher's detached flow, run against stubs: what opens, in which order, what it waits for, and how often the token is read ---
    # The flow is the early listener check and the two-pass loop. Its one Process.Start is replaced by a recorder here, so
    # the test starts nothing; every other line runs as written, including the real Get-LaunchUrl (only the listener
    # lookups, the health wait and the token read are stubbed, and the token read is counted).
    $launcherSource = Get-Content -LiteralPath $launcherPath -Raw
    $flowIfs = @($launcherAst.EndBlock.Statements | Where-Object { $_ -is [System.Management.Automation.Language.IfStatementAst] -and $_.Clauses[0].Item1.Extent.Text -match 'Get-ListenerState' })
    $flowLoops = @($launcherAst.EndBlock.Statements | Where-Object { $_ -is [System.Management.Automation.Language.ForEachStatementAst] })
    $realLaunchUrl = @(Find-Functions $launcherAst 'Get-LaunchUrl')
    Assert-That ($flowIfs.Count -eq 1 -and $flowLoops.Count -eq 1 -and $realLaunchUrl.Count -eq 1 -and $flowIfs[0].Extent.EndOffset -le $flowLoops[0].Extent.StartOffset) 'the launcher checks the listener once, before its loop of two passes'
    if ($flowIfs.Count -eq 1 -and $flowLoops.Count -eq 1 -and $realLaunchUrl.Count -eq 1) {
        $flowText = $launcherSource.Substring($flowIfs[0].Extent.StartOffset, $flowLoops[0].Extent.EndOffset - $flowIfs[0].Extent.StartOffset)
        $startCall = '[void][System.Diagnostics.Process]::Start($psi)'
        Assert-That ($flowText.Contains($startCall)) 'the launcher flow holds the one Process.Start call'
        $flowText = $flowText.Replace($startCall, '$script:flowOpens += $psi.FileName')
        # A scriptblock made from text has no $PSScriptRoot: the stubs ignore the path, so any folder will do.
        $flowText = $flowText.Replace('$PSScriptRoot', "'C:\app'")
        $launchText = $realLaunchUrl[0].Extent.Text.Replace('$PSScriptRoot', "'C:\app'").Replace('function Get-LaunchUrl(', 'function Get-LaunchUrlReal(')
        $flowCases = [ordered]@{
            'another program on the port at the start' = @{ Start = 'Other'; Health = @(); Launch = @(); Opens = @(); Waits = @(); Tokens = 0 }
            'the server answers at once and is the installed server' = @{ Start = 'Installed'; Health = @($true); Launch = @('Installed'); Opens = @('D'); Waits = @(0); Tokens = 1 }
            'the server answers only after the wait' = @{ Start = 'None'; Health = @($false, $true); Launch = @('None', 'Installed'); Opens = @('S', 'D'); Waits = @(0, 180); Tokens = 1 }
            'the server never answers' = @{ Start = 'None'; Health = @($false, $false); Launch = @('None'); Opens = @('S'); Waits = @(0, 180); Tokens = 0 }
            'another program takes the port during the wait' = @{ Start = 'None'; Health = @($false, $true); Launch = @('None', 'Other'); Opens = @('S'); Waits = @(0, 180); Tokens = 0 }
            'the server answers after the wait but nothing listens at the re-check' = @{ Start = 'None'; Health = @($false, $true); Launch = @('None', 'None'); Opens = @('S', 'S'); Waits = @(0, 180); Tokens = 0 }
            'the first answer is a foreign listener at the re-check' = @{ Start = 'Installed'; Health = @($true); Launch = @('Other'); Opens = @(); Waits = @(0); Tokens = 0 }
        }
        foreach ($caseName in $flowCases.Keys) {
            $case = $flowCases[$caseName]
            $run = & {
                $script:flowOpens = @()
                $script:flowWaits = @()
                $script:tokenReads = 0
                $script:flowCurrent = $null
                $script:flowHealth = [System.Collections.Generic.Queue[object]]::new([object[]] $case.Health)
                $script:flowLaunch = [System.Collections.Generic.Queue[string]]::new([string[]] $case.Launch)
                $script:flowStart = $case.Start
                # The state each lookup reports: the start state for the early check, then the re-check state of the call in progress.
                function Get-ListenerState([int] $Port, [string] $ServerExe) { if ($null -ne $script:flowCurrent) { return $script:flowCurrent }; return $script:flowStart }
                function Test-InstalledServerListening([int] $Port, [string] $ServerExe) { return ($script:flowCurrent -ceq 'Installed') }
                function Read-ApiToken { $script:tokenReads++; return ('A' * 43) }
                function Wait-ServerHealthy([int] $Port, [int] $TimeoutSeconds) {
                    $script:flowWaits += $TimeoutSeconds
                    return [bool] $script:flowHealth.Dequeue()
                }
                . ([scriptblock]::Create($launchText))
                function Get-LaunchUrl([int] $Port, [string] $Path, [bool] $ServerUp, [string] $StartingPageUri) {
                    $script:flowCurrent = $script:flowLaunch.Dequeue()
                    return (Get-LaunchUrlReal -Port $Port -Path $Path -ServerUp $ServerUp -StartingPageUri $StartingPageUri)
                }
                $Port = 5180
                $WaitSeconds = 180
                $startingPageUri = 'file:///C:/app/wwwroot/starting.html'
                $outcome = @(try { & ([scriptblock]::Create($flowText)) *>&1 } catch { $_ })
                $kinds = @($script:flowOpens | ForEach-Object { if ($_ -like 'file:*') { 'S' } elseif ($_ -like 'http://127.0.0.1:5180/*') { 'D' } else { '?' } })
                [pscustomobject]@{ Opens = $kinds; Waits = @($script:flowWaits); Tokens = $script:tokenReads; Output = $outcome }
            }
            $opensText = $run.Opens -join ','
            Assert-That ($opensText -ceq ($case.Opens -join ',') -and ($run.Waits -join ',') -ceq ($case.Waits -join ',') -and $run.Tokens -eq $case.Tokens -and $run.Output.Count -eq 0) "launcher flow, $($caseName): opens [$($case.Opens -join ',')], health waits [$($case.Waits -join ',')], token reads $($case.Tokens) (got opens [$opensText], waits [$($run.Waits -join ',')], token reads $($run.Tokens), output: $(($run.Output | Out-String).Trim()))"
        }
    }

    # --- Tray tick: the interval, the foreign-listener check and the pending open's address ---
    # The 15 s probe interval is restored only after the Restart grace window, never inside it.
    $intervalSets = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] -and $n.Left.Extent.Text -ceq '$timer.Interval' -and $n.Right.Extent.Text -ceq '15000' })
    $intervalSets = @($intervalSets | Where-Object { $up = $_.Parent; while ($null -ne $up -and -not ($up -is [System.Management.Automation.Language.ScriptBlockExpressionAst])) { $up = $up.Parent }; $null -ne $up })
    $unguarded = @($intervalSets | Where-Object {
            $node = $_
            $parent = $node.Parent
            $guarded = $false
            while ($null -ne $parent -and -not ($parent -is [System.Management.Automation.Language.FunctionDefinitionAst])) {
                if ($parent -is [System.Management.Automation.Language.IfStatementAst]) {
                    foreach ($clause in $parent.Clauses) {
                        if ($clause.Item2.Extent.StartOffset -le $node.Extent.StartOffset -and $node.Extent.EndOffset -le $clause.Item2.Extent.EndOffset -and $clause.Item1.Extent.Text -match 'graceUntil') { $guarded = $true }
                    }
                }
                $parent = $parent.Parent
            }
            -not $guarded
        })
    Assert-That ($intervalSets.Count -ge 2 -and $unguarded.Count -eq 0) 'every place that restores the 15 s probe interval in the tray sits behind the Restart grace check'

    # A pending open never opens a startup page: its Get-LaunchUrl call passes -NoStartupPage:$Pending.
    if ($trayUrlCalls.Count -eq 1) {
        $noStartup = @($trayUrlCalls[0].CommandElements | Where-Object { $_ -is [System.Management.Automation.Language.CommandParameterAst] -and $_.ParameterName -ceq 'NoStartupPage' })
        Assert-That ($noStartup.Count -eq 1 -and $null -ne $noStartup[0].Argument -and $noStartup[0].Argument.Extent.Text -ceq '$Pending') 'the tray Get-LaunchUrl call passes -NoStartupPage:$Pending, so a pending open never opens a startup page'
    }

    # The tick calls the foreign-listener update once, only after a probe that answered; the update itself is run with stubs.
    $updateCalls = @(Find-Commands $trayAst @('Update-ForeignListenerNotice'))
    $updateFunctions = @(Find-Functions $trayAst 'Update-ForeignListenerNotice')
    Assert-That ($updateCalls.Count -eq 1 -and $updateFunctions.Count -eq 1) 'the tray defines Update-ForeignListenerNotice once and calls it once'
    if ($updateCalls.Count -eq 1 -and $updateFunctions.Count -eq 1) {
        $callIf = $updateCalls[0].Parent
        while ($null -ne $callIf -and -not ($callIf -is [System.Management.Automation.Language.IfStatementAst])) { $callIf = $callIf.Parent }
        Assert-That ($null -ne $callIf -and $callIf.Clauses[0].Item1.Extent.Text -ceq '$up' -and (Test-Inside $updateCalls[0] $callIf.Clauses[0].Item2)) 'the tick calls Update-ForeignListenerNotice only after a probe that answered'
        $updateText = $updateFunctions[0].Extent.Text.Replace('$PSScriptRoot', "'C:\app'")
        Add-Type -AssemblyName System.Windows.Forms
        $balloonRun = & {
            $script:balloons = @()
            $script:lookups = 0
            $Port = 5180
            $notify = [pscustomobject]@{}
            Add-Member -InputObject $notify -MemberType ScriptMethod -Name ShowBalloonTip -Value { param($ms, $title, $text, $icon) $script:balloons += $text }
            $script:foreignCheckDue = [DateTime]::MinValue
            $script:foreignNoticeShown = $false
            $script:listenerNow = 'Other'
            function Get-ListenerState([int] $Port, [string] $ServerExe) { $script:lookups++; return $script:listenerNow }
            . ([scriptblock]::Create($noticeFunctions[0].Extent.Text))
            . ([scriptblock]::Create($updateText))
            $t0 = [DateTime]::new(2026, 1, 1, 12, 0, 0)
            Update-ForeignListenerNotice -Now $t0
            $afterFirst = $script:balloons.Count
            Update-ForeignListenerNotice -Now $t0.AddMinutes(1)
            $withinLimit = $script:balloons.Count
            $lookupsWithinLimit = $script:lookups
            Update-ForeignListenerNotice -Now $t0.AddMinutes(6)
            $stillShown = $script:balloons.Count
            $script:listenerNow = 'Installed'
            Update-ForeignListenerNotice -Now $t0.AddMinutes(12)
            $script:listenerNow = 'Other'
            Update-ForeignListenerNotice -Now $t0.AddMinutes(18)
            [pscustomobject]@{ AfterFirst = $afterFirst; WithinLimit = $withinLimit; StillShown = $stillShown; Total = $script:balloons.Count; LookupsWithinLimit = $lookupsWithinLimit; Lookups = $script:lookups; Text = $script:balloons[0] }
        }
        Assert-That ($balloonRun.AfterFirst -eq 1 -and $balloonRun.WithinLimit -eq 1 -and $balloonRun.StillShown -eq 1 -and $balloonRun.Total -eq 2) 'the tick update shows the balloon once per appearance, at most every 5 minutes, and again only after the port was clean'
        Assert-That ($balloonRun.LookupsWithinLimit -eq 1 -and $balloonRun.Lookups -eq 5 - 1) 'the listener lookup runs at most once per 5 minutes (calls at 0, 1, 6, 12 and 18 minutes look it up 4 times, not 5)'
        Assert-That ($balloonRun.Text -ceq 'Notifications and update notices paused. Another program is using port 5180, or Session Insights cannot check which program it is. They resume when this clears.') 'the foreign listener balloon says what is true (another program, or no way to check) and names no path or process'
    }

    # --- Both scripts: where fragments are built, and no other way to open a URL ---
    $pollFunctions = @(Find-Functions $trayAst 'Invoke-NotificationPoll')
    $bannedCommands = @('Invoke-Item', 'ii', 'start', 'saps', 'explorer', 'explorer.exe')
    $checkedFiles = @(@('tray.ps1', $trayAst), @('start-session-insights.ps1', $launcherAst))
    foreach ($pair in $checkedFiles) {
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
        if ($file -ceq 'tray.ps1') {
            # R-a: the tray reads the token once to open a page and once per poll, and nowhere else.
            $readsInBuilder = @($allReads | Where-Object { $builder.Count -eq 1 -and (Test-Inside $_ $builder[0]) })
            $readsInPoll = @($allReads | Where-Object { $pollFunctions.Count -eq 1 -and (Test-Inside $_ $pollFunctions[0]) })
            Assert-That ($allReads.Count -eq 2 -and $readsInBuilder.Count -eq 1 -and $readsInPoll.Count -eq 1) "$file calls Read-ApiToken exactly twice: once inside Get-LaunchUrl and once inside Invoke-NotificationPoll"
        } else {
            Assert-That ($allReads.Count -eq 1 -and $builder.Count -eq 1 -and (Test-Inside $allReads[0] $builder[0])) "$file calls Read-ApiToken exactly once, inside Get-LaunchUrl"
        }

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

        # R-b: only tray.ps1, and only the body of Invoke-NotificationPoll, is exempt from the file-wide checks.
        $exempt = if ($file -ceq 'tray.ps1' -and $pollFunctions.Count -eq 1) { $pollFunctions[0] } else { $null }
        Test-Opener $file $ast $exempt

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

            # While another process listens on the port the builder opens nothing: one listener-state lookup inside the
            # guard, whose own if holds only the throw, before the guard's return and before the token read.
            $listenerCalls = @(Find-Commands $builder[0] @('Get-ListenerState'))
            $throwStatements = @(Find-Nodes $builder[0] { param($n) $n -is [System.Management.Automation.Language.ThrowStatementAst] })
            Assert-That ($listenerCalls.Count -eq 1 -and $throwStatements.Count -eq 1) "$file Get-LaunchUrl looks at the listener state once and throws once"
            $guardIfs = @(Find-Nodes $builder[0] { param($n) $n -is [System.Management.Automation.Language.IfStatementAst] -and $n.Clauses[0].Item1.Extent.Text -match '^\s*-not\s+\$ServerUp\s+-or\s+-not\s+\(\s*Test-InstalledServerListening\b' })
            Assert-That ($guardIfs.Count -eq 1) "$file Get-LaunchUrl has one guard on the server state and the installed-server check"
            if ($listenerCalls.Count -eq 1 -and $throwStatements.Count -eq 1 -and $guardIfs.Count -eq 1 -and $readCalls.Count -eq 1) {
                $guardBody = $guardIfs[0].Clauses[0].Item2
                Assert-That (Test-Inside $listenerCalls[0] $guardBody) "$file Get-LaunchUrl looks at the listener state inside the guard"
                $statePort = Get-NamedArgument $listenerCalls[0] 'Port'
                $stateExe = Get-NamedArgument $listenerCalls[0] 'ServerExe'
                Assert-That ($statePort -and $statePort.Extent.Text -ceq '$Port' -and $stateExe -and $stateExe.Extent.Text -ceq '(Join-Path $PSScriptRoot ''SessionInsights.Web.exe'')') "$file Get-LaunchUrl asks about its own port and the installed server path"
                $throwIfs = @(Find-Nodes $guardBody { param($n) $n -is [System.Management.Automation.Language.IfStatementAst] -and (Test-Inside $listenerCalls[0] $n.Clauses[0].Item1) })
                Assert-That ($throwIfs.Count -eq 1 -and $throwIfs[0].Clauses.Count -eq 1 -and $null -eq $throwIfs[0].ElseClause) "$file Get-LaunchUrl has one if on the listener state, without an else"
                if ($throwIfs.Count -eq 1 -and $throwIfs[0].Clauses.Count -eq 1) {
                    Assert-That ($throwIfs[0].Clauses[0].Item1.Extent.Text -ceq '(Get-ListenerState -Port $Port -ServerExe (Join-Path $PSScriptRoot ''SessionInsights.Web.exe'')) -ceq ''Other''') "$file Get-LaunchUrl throws only when the listener state is Other"
                    $throwBody = @($throwIfs[0].Clauses[0].Item2.Statements)
                    Assert-That ($throwBody.Count -eq 1 -and $throwBody[0].Extent.Text -ceq 'throw ''SessionInsights.AnotherListener''') "$file Get-LaunchUrl does only the throw of SessionInsights.AnotherListener when another process listens"
                    $guardReturns = @(Find-Nodes $guardBody { param($n) $n -is [System.Management.Automation.Language.ReturnStatementAst] })
                    Assert-That ($guardReturns.Count -eq 1 -and $throwIfs[0].Extent.EndOffset -le $guardReturns[0].Extent.StartOffset -and $throwIfs[0].Extent.EndOffset -le $readCalls[0].Extent.StartOffset) "$file Get-LaunchUrl checks the listener state before the guard's return and before the token read"
                }
                Assert-That (@(Find-Commands $guardBody @('Read-ApiToken')).Count -eq 0) "$file Get-LaunchUrl does not read the token inside the guard"
            }
        }
    }

    # --- Invoke-NotificationPoll (tray.ps1 only; H3: one function, one token sink shape) ---
    Assert-That ($pollFunctions.Count -eq 1) 'tray.ps1 defines Invoke-NotificationPoll exactly once'
    Assert-That ((Find-Functions $launcherAst 'Invoke-NotificationPoll').Count -eq 0) 'start-session-insights.ps1 defines no Invoke-NotificationPoll, so it keeps the strict token rule'
    if ($pollFunctions.Count -eq 1) {
        Assert-That ($pollFunctions[0].Parent.Parent -is [System.Management.Automation.Language.ScriptBlockAst] -and [object]::ReferenceEquals($pollFunctions[0].Parent.Parent, $trayAst)) 'Invoke-NotificationPoll is defined at script level in tray.ps1'
        Test-PollBody $pollFunctions[0]
        Test-PollRunspace $trayAst $pollFunctions[0]

        # The eight names of the token chain belong to the poll body alone. Anywhere else in tray.ps1 they would be token
        # copies for the file-wide checks, and the tick handler and toast code would trip them (or hide a real leak).
        foreach ($chainName in 'request', 'client', 'response', 'body', 'parsed', 'incidents', 'incident', 'route') {
            $usedElsewhere = @(Find-Nodes $trayAst { param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] -and (Get-VariableKey $n) -ceq $chainName } | Where-Object { -not (Test-Inside $_ $pollFunctions[0]) })
            Assert-That ($usedElsewhere.Count -eq 0) "tray.ps1 uses the name $chainName only inside Invoke-NotificationPoll"
        }
    }

} finally {
    $env:SessionInsights__DataRoot = $savedDataRoot
    $env:LOCALAPPDATA = $savedLocalAppData
    if (Test-Path -LiteralPath $tempRoot) { Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue }
}

# --- The startup page address: the shared vectors (startupUris) against the expression both launchers use ---
# Neither launcher has a function for this address: each builds it inline from its own folder. So the test checks that
# both files hold exactly that expression, and runs the same expression on every folder of the vectors under this runtime.
$startupVectors = @((Get-Content -LiteralPath (Join-Path $PSScriptRoot 'fixtures\launcher-vectors.json') -Raw | ConvertFrom-Json).startupUris)
$startupAssignment = '$startingPageUri = ([System.Uri](Join-Path $PSScriptRoot ''wwwroot\starting.html'')).AbsoluteUri'
Assert-That ($startupVectors.Count -ge 5) 'test setup: the shared vectors list startup page folders'
foreach ($startupFile in @($trayPath, $launcherPath)) {
    Assert-That ((Get-Content -LiteralPath $startupFile -Raw).Contains($startupAssignment)) "$(Split-Path -Leaf $startupFile) builds the startup page address from its own folder with the shared expression"
}
for ($row = 0; $row -lt $startupVectors.Count; $row++) {
    $startupAddress = ([System.Uri](Join-Path ([string] $startupVectors[$row].folder) 'wwwroot\starting.html')).AbsoluteUri
    Assert-That ($startupAddress -ceq [string] $startupVectors[$row].uri) "startup page vector $row gives the shared address"
}

if ($script:failures.Count -gt 0) {
    Write-Host "Launch URL tests failed: $($script:failures.Count) assertion(s)."
    exit 1
}

Write-Host "Assertions run: $($script:assertionCount)"
Write-Host 'Launch URL tests passed.'
