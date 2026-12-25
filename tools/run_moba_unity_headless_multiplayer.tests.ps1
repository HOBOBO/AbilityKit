$ErrorActionPreference = 'Stop'
$runner = Join-Path $PSScriptRoot 'run_moba_unity_headless_multiplayer.ps1'
$tokens = $null; $parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($runner, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors.Count) { throw ($parseErrors | Out-String) }
foreach ($name in @('Compare-StateSyncTickWindow', 'Measure-StateSyncTickReference')) {
    $node = $ast.Find({ param($item) $item -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $item.Name -eq $name }, $true)
    if (!$node) { throw "Missing runner function: $name" }
    Invoke-Expression $node.Extent.Text
}

function New-TestWindow {
    $sample = [pscustomobject]@{ published = $true; snapshot = 20; baselineTick = 10; targetTick = 12
        PlayerId = 1; ActorId = 7; EntityVersion = 2; InputGeneration = 'test-generation'; worldIdKey = '18446744073709551614'
        terminalThrough = 3; baselineImport = @{ status = 'Matched'; expected = @{ Tick = 10; X = 1; Z = 2 } }; ledger = @{ status = 'Matched' }
        replaySteps = @(
            [pscustomobject]@{ tick = 11; observationTick = 11; x = 2; z = 2; commands = @([pscustomobject]@{ Sequence = 4; EntityVersion = 2; originalTick = 11; isMove = $true }) },
            [pscustomobject]@{ tick = 12; observationTick = 12; x = 3; z = 2; commands = @() }
        ) }
    $rows = @{}
    foreach ($tick in 10..12) {
        $player = [pscustomobject]@{ PlayerId = 1; ActorId = 7; EntityVersion = 2; InputGeneration = 'test-generation'
            TerminalThrough = $(if ($tick -eq 10) { 3 } else { 4 }); X = $tick - 9; Z = 2 }
        $rows[$tick] = [pscustomobject]@{ Tick = $tick; Complete = $true; WorldId = $sample.worldIdKey
            Players = @($player); Inputs = @() }
    }
    $rows[11].Inputs = @([pscustomobject]@{ PlayerId = 1; ActorId = 7; EntityVersion = 2; InputGeneration = 'test-generation'
        Sequence = 4; IsMove = $true; Disposition = 'Executed' })
    return @{ Sample = $sample; Rows = $rows }
}

function Assert-Reference {
    param([string]$Name, [scriptblock]$Modify, [string]$Status, [int]$Compared, [string]$Reason = '', $Difference = $null)
    $fixture = New-TestWindow
    & $Modify $fixture.Sample $fixture.Rows
    $actual = Compare-StateSyncTickWindow $fixture.Sample $fixture.Rows
    if ($actual.status -ne $Status -or $actual.comparedTicks -ne $Compared -or
        [string]$actual.reason -ne $Reason -or $actual.firstDifferentTick -ne $Difference) {
        throw "$Name failed: $($actual | ConvertTo-Json -Compress -Depth 6)"
    }
    Write-Host "PASS $Name"
}

Assert-Reference 'ExactTick' {} 'Matched' 2
Assert-Reference 'RebasedAtActualTick' { param($sample,$rows) $sample.replaySteps[0].commands[0].originalTick = 10; $sample.ledger.status = 'NotComparable' } 'Matched' 2
Assert-Reference 'MissingTick' { param($sample,$rows) $rows.Remove(12) } 'NotComparable' 1 'MissingScopedTick'
Assert-Reference 'DifferentBeforeGap' { param($sample,$rows) $rows[11].Players[0].X = 9; $rows.Remove(12) } 'Different' 1 'MissingScopedTick' 11
Assert-Reference 'DifferentPose' { param($sample,$rows) $rows[12].Players[0].X = 9 } 'Different' 2 '' 12
Assert-Reference 'WrongExecutionTick' { param($sample,$rows) $rows[12].Inputs = $rows[11].Inputs; $rows[11].Inputs = @() } 'NotComparable' 0 'InputTimelineMismatch'
Assert-Reference 'PeerInput' { param($sample,$rows) $rows[11].Inputs[0].PlayerId = 2 } 'NotComparable' 0 'InputTimelineMismatch'
Assert-Reference 'RejectedInput' { param($sample,$rows) $rows[11].Inputs[0].Disposition = 'Rejected' } 'NotComparable' 0 'InputTimelineMismatch'
Assert-Reference 'WrongGeneration' { param($sample,$rows) $rows[11].Players[0].InputGeneration = 'other' } 'NotComparable' 0 'MissingScopedTick'
Assert-Reference 'WrongLifetime' { param($sample,$rows) $rows[11].Players[0].EntityVersion = 3 } 'NotComparable' 0 'MissingScopedTick'
Assert-Reference 'IncompleteCommit' { param($sample,$rows) $rows[11].Complete = $false } 'NotComparable' 0 'MissingScopedTick'
Assert-Reference 'WatermarkGap' { param($sample,$rows) $rows[11].Players[0].TerminalThrough = 5 } 'NotComparable' 0 'TerminalWatermarkMismatch'
Assert-Reference 'WrongBaseline' { param($sample,$rows) $rows[10].Players[0].X = 0 } 'NotComparable' 0 'AuthorityBaselineDifferent'
Assert-Reference 'LedgerDifferent' { param($sample,$rows) $sample.ledger.status = 'Different' } 'NotComparable' 0 'IncompleteReplayEvidence'
Assert-Reference 'ImportDifferent' { param($sample,$rows) $sample.baselineImport.status = 'Different' } 'NotComparable' 0 'UnverifiedBaselineImport'
