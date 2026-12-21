<#
.SYNOPSIS
两个独立 Unity 工程连接同一可控服务器，验证正式房间与战斗入口。
.DESCRIPTION
StateSyncPrediction 使用图形 batchmode 和初始化前有限配方，输出结构化恢复与 HUD 证据，
不保存截图。OwnerProject 与 MemberProject 须使用独立 Library；所有运行报告写入 local/Logs。
LocalStateSyncServerAssembly 可指定本仓库隔离构建的 MobaSmoke 程序集；脚本只清理自身启动的进程。
NetworkControlPath 接受 Revision、SendLatencyMs、ReceiveLatencyMs、JitterMs、Seed；
运行中可用 Server/Orleans/tools/run_moba_multiprocess_smoke.ps1 的 UpdateNetworkOnly 修改。
两个 Unity 的实际应用回执分别在 owner/member-result.json.network.jsonl；不使用 .applied.json 作为回执。
四个 StateSyncRecipe 仅装配已有有限资格，不自动授予普通英雄、活动 Trigger 或任意 Buff 预测能力。
StateSyncCaster 选择本局唯一施法端（默认 owner）；另一端验证权威 HUD，交换角色使用新对局。
StateSyncMovement 与 StateSyncPrediction 一起使用，验证 v4 双端方向反转、停止收敛和同 Tick 预测误差，不计为施法验收。
RequireMovementRebase 额外要求移动端至少一次非零移动跨 Tick 重演；默认只记录覆盖情况，同 Tick 或停止重演不计入。
IsolateRepeatedCandidateValidation 仅用于本地 v4 移动实验，保留首个候选完整校验；后续配置引用与触发计划重复校验开销待处理，实验不能替代完整验收。
TraceStateSyncDispatch 在本地移动验收中单独记录时钟响应派发区间到两端的 .rtt.jsonl，不改变校验策略。
.EXAMPLE
./tools/run_moba_unity_headless_multiplayer.ps1 -OwnerProject C:/Workspace/gitProject/Unity-HeadlessOwner -MemberProject C:/Workspace/gitProject/Unity-HeadlessMember -StateSyncPrediction -StateSyncRecipe pipeline-buff-motion -GatewayPort 42201 -SiloPort 42211 -OrleansGatewayPort 42212 -LocalStateSyncServerAssembly local/Logs/build/bin/AbilityKit.Orleans.MobaSmoke/release/AbilityKit.Orleans.MobaSmoke.dll -NetworkControlPath local/Logs/network-control.json -OutputRoot local/Logs/moba-dual-unity
#>
[CmdletBinding()]
param(
    [string]$OwnerProject,
    [string]$MemberProject,
    [string]$UnityExe = 'C:\Program Files\Unity\Hub\Editor\2022.3.62f1\Editor\Unity.exe',
    [string]$GatewayHost = '127.0.0.1',
    [int]$GatewayPort = 4000,
    [string]$GatewayRegion = 'dev',
    [string]$GatewayServerId = 'local',
    [string]$SyncTemplateId = 'moba-settled-frame-sync-v2',
    [int]$SyncModel = 1,
    [int]$TimeoutSeconds = 240,
    [ValidateRange(1, 5)]
    [int]$CompileWarmupAttempts = 3,
    [ValidateRange(10, 300)]
    [int]$ClientStartupTimeoutSeconds = 180,
    [string]$OutputRoot,
    [switch]$SkipCompileWarmup,
    [switch]$ColdRestart,
    [switch]$SummonRejection,
    [switch]$StateSyncPrediction,
    [switch]$StateSyncMovement,
    [ValidateSet('pipeline-only', 'buff-only', 'pipeline-buff', 'pipeline-buff-motion')]
    [string]$StateSyncRecipe = 'pipeline-buff-motion',
    [ValidateSet('owner', 'member')]
    [string]$StateSyncCaster = 'owner',
    [string]$NetworkControlPath,
    [string]$LocalStateSyncServerAssembly,
    [int]$SiloPort = 42111,
    [int]$OrleansGatewayPort = 42112,
    [switch]$EnableConfirmedAuthorityWorld,
    [switch]$IsolateRepeatedCandidateValidation,
    [switch]$RequireMovementRebase,
    [switch]$TraceStateSyncDispatch
)

$ErrorActionPreference = 'Stop'
$verifyFrameReplacement = $env:ABILITYKIT_MOBA_FRAME_REPLACEMENT_SMOKE -eq '1'
if ($verifyFrameReplacement -and (-not $ColdRestart -or $GatewayHost -notin @('127.0.0.1', 'localhost') -or $SyncTemplateId -ne 'moba-settled-frame-sync-v2')) {
    throw 'Frame replacement smoke requires settled FrameSync, ColdRestart and a loopback GM server.'
}
if ($ColdRestart -and $SummonRejection) {
    throw 'Use separate runs for cold restart and summon rejection.'
}
if ($StateSyncMovement -and -not $StateSyncPrediction) { throw 'StateSyncMovement requires StateSyncPrediction.' }
if ($RequireMovementRebase -and -not $StateSyncMovement) { throw 'RequireMovementRebase requires StateSyncMovement.' }
if (($IsolateRepeatedCandidateValidation -or $TraceStateSyncDispatch) -and (-not $StateSyncMovement -or
    [string]::IsNullOrWhiteSpace($LocalStateSyncServerAssembly) -or $GatewayHost -notin @('127.0.0.1', 'localhost'))) {
    throw 'Candidate validation isolation or dispatch tracing requires local StateSync movement with a loopback scenario server.'
}
if ($StateSyncPrediction) {
    if ($ColdRestart -or $SummonRejection -or $EnableConfirmedAuthorityWorld) { throw 'StateSync prediction is an independent probe mode.' }
    $SyncTemplateId = 'moba-state-sync-authority'
    $SyncModel = 2
}
if ([string]::IsNullOrWhiteSpace($OwnerProject)) {
    $OwnerProject = Join-Path $PSScriptRoot '..\Unity'
}
if ([string]::IsNullOrWhiteSpace($MemberProject)) {
    $MemberProject = Join-Path $PSScriptRoot '..\..\Unity-Instance2'
}
if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $PSScriptRoot ('..\local\Logs\moba-unity-headless')
}
$OwnerProject = (Resolve-Path $OwnerProject).Path
$MemberProject = (Resolve-Path $MemberProject).Path
$UnityExe = (Resolve-Path $UnityExe).Path
$OutputRoot = [System.IO.Path]::GetFullPath($OutputRoot)

if ($OwnerProject -eq $MemberProject) {
    throw 'OwnerProject and MemberProject must have independent Library directories.'
}
if (-not (Test-Path (Join-Path $OwnerProject 'Assets') -PathType Container) -or
    -not (Test-Path (Join-Path $MemberProject 'Assets') -PathType Container)) {
    throw 'Both Unity project paths must contain an Assets directory.'
}

if ($LocalStateSyncServerAssembly) {
    if (-not $StateSyncPrediction -or $GatewayHost -notin @('127.0.0.1', 'localhost')) { throw 'Local scenario hosting requires StateSync prediction on loopback.' }
    $LocalStateSyncServerAssembly = (Resolve-Path $LocalStateSyncServerAssembly).Path
}

$runId = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss-fff')
$runDirectory = Join-Path $OutputRoot $runId
New-Item -ItemType Directory -Path $runDirectory -Force | Out-Null

$roomPath = Join-Path $runDirectory 'room.json'
$movementSignalPath = Join-Path $runDirectory 'start-movement.signal'
$skillSignalPath = Join-Path $runDirectory 'start-skill.signal'
$ownerObservedSignalPath = Join-Path $runDirectory 'owner-observed.signal'
$memberObservedSignalPath = Join-Path $runDirectory 'member-observed.signal'
$ownerStatePath = Join-Path $runDirectory 'owner-state.json'
$memberStatePath = Join-Path $runDirectory 'member-state.json'
$ownerEventsPath = Join-Path $runDirectory 'owner-events.jsonl'
$memberEventsPath = Join-Path $runDirectory 'member-events.jsonl'
$ownerResultPath = Join-Path $runDirectory 'owner-result.json'
$memberResultPath = Join-Path $runDirectory 'member-result.json'
$ownerRestartStatePath = Join-Path $runDirectory 'owner-restart-state.json'
$ownerRestartEventsPath = Join-Path $runDirectory 'owner-restart-events.jsonl'
$ownerRestartResultPath = Join-Path $runDirectory 'owner-restart-result.json'
$coldReconnectSignalPath = Join-Path $runDirectory 'cold-reconnect-completed.signal'
$ownerLogPath = Join-Path $runDirectory 'owner-unity.log'
$ownerRestartLogPath = Join-Path $runDirectory 'owner-restart-unity.log'
$memberLogPath = Join-Path $runDirectory 'member-unity.log'
$ownerCompileLogPath = Join-Path $runDirectory 'owner-compile.log'
$memberCompileLogPath = Join-Path $runDirectory 'member-compile.log'
$ownerAccount = "moba-unity-owner-$runId"
$memberAccount = "moba-unity-member-$runId"
$executeMethod = 'AbilityKit.Game.Test.UnitTest.MobaMultiplayerHeadlessClientCommand.Run'

function New-ClientArguments {
    param(
        [string]$ProjectPath,
        [string]$Role,
        [string]$Account,
        [string]$StatePath,
        [string]$EventsPath,
        [string]$ResultPath,
        [string]$LogPath,
        [string]$RunMode = 'hotResume'
    )

    $arguments = @(
        '-batchmode',
        $(if (-not $StateSyncPrediction) { '-nographics' }),
        '-projectPath', $ProjectPath,
        '-executeMethod', $executeMethod,
        '-mobaHeadlessRole', $Role,
        '-mobaHeadlessAccount', $Account,
        '-mobaHeadlessRunMode', $RunMode,
        '-mobaHeadlessRoomPath', $roomPath,
        '-mobaHeadlessMovementSignal', $movementSignalPath,
        '-mobaHeadlessSkillSignal', $skillSignalPath,
        '-mobaHeadlessOwnerObservedSignal', $ownerObservedSignalPath,
        '-mobaHeadlessMemberObservedSignal', $memberObservedSignalPath,
        '-mobaHeadlessColdReconnectSignal', $coldReconnectSignalPath,
        '-mobaHeadlessState', $StatePath,
        '-mobaHeadlessEvents', $EventsPath,
        '-mobaHeadlessResult', $ResultPath,
        '-mobaHeadlessTimeoutSeconds', $TimeoutSeconds,
        '-mobaHeadlessSyncTemplate', $SyncTemplateId,
        '-mobaHeadlessSyncModel', $SyncModel,
        '-mobaHeadlessStateSyncRecipe', $StateSyncRecipe,
        '-mobaHeadlessStateSyncCaster', $StateSyncCaster,
        '-mobaHeadlessStateSyncMovement', $StateSyncMovement.IsPresent.ToString(),
        '-mobaHeadlessIsolateRepeatedCandidateValidation', $IsolateRepeatedCandidateValidation.IsPresent.ToString(),
        '-mobaHeadlessTraceStateSyncDispatch', $TraceStateSyncDispatch.IsPresent.ToString(),
        '-mobaHeadlessEnableConfirmedAuthorityWorld', $(if ($EnableConfirmedAuthorityWorld) { '1' } else { '0' }),
        '-gatewayHost', $GatewayHost,
        '-gatewayPort', $GatewayPort,
        '-gatewayRegion', $GatewayRegion,
        '-gatewayServerId', $GatewayServerId,
        '-logFile', $LogPath
    )
    if ($NetworkControlPath) { $arguments += @('-mobaHeadlessNetworkControl', [System.IO.Path]::GetFullPath($NetworkControlPath)) }
    return $arguments | Where-Object { $null -ne $_ }
}

function Read-ClientState {
    param([string]$Path)
    if (-not (Test-Path $Path -PathType Leaf)) { return $null }
    try {
        return Get-Content $Path -Raw | ConvertFrom-Json
    }
    catch {
        return $null
    }
}

function Get-AccountActor {
    param($State, [string]$AccountId)
    if (-not $State -or -not $State.actors) { return $null }
    return $State.actors | Where-Object { $_.accountId -eq $AccountId } | Select-Object -First 1
}

function Get-OwnerActor {
    param($State, [string]$OwnerAccountId)
    return Get-AccountActor $State $OwnerAccountId
}

function Assert-LocalControlOwnership {
    param(
        $State,
        [string]$ExpectedAccountId,
        [string]$Label
    )

    $actor = Get-AccountActor $State $ExpectedAccountId
    if (-not $actor) {
        throw "$Label did not expose an authoritative actor for account '$ExpectedAccountId'."
    }
    if ([string]::IsNullOrWhiteSpace([string]$State.localPlayerId) -or
        [string]$State.localPlayerId -ne [string]$actor.playerId) {
        throw "$Label local player ownership mismatch. account=$ExpectedAccountId, localPlayer=$($State.localPlayerId), authoritativePlayer=$($actor.playerId)"
    }
    if ([int]$State.localActorId -le 0 -or [int]$State.localActorId -ne [int]$actor.actorId) {
        throw "$Label local actor ownership mismatch. account=$ExpectedAccountId, localActor=$($State.localActorId), authoritativeActor=$($actor.actorId), player=$($actor.playerId), team=$($actor.teamId)"
    }

    return $actor
}

function Measure-MovementPose {
    param($Samples, [int]$ActorId, [bool]$Caster, [int]$StopFrame, [int]$TurnEndTick, $Target)

    $epsilon = 0.02
    $first = $Samples[0]
    $last = $Samples[-1]
    $peak = $first.x
    $viewPeak = $null
    $returnDistance = $viewReturnDistance = $maxError = $maxSlide = $maxResidual = 0.0
    $predictions = @{}
    $matched = $stableTicks = 0
    $stableStart = $stop = $previous = $authorityTurn = $viewTurn = $null
    foreach ($sample in $Samples) {
        if ($sample.actorId -ne $ActorId -or $sample.tick -le 0 -or
            ($previous -and ($sample.frame -le $previous.frame -or $sample.tick -lt $previous.tick -or $sample.seconds -lt $previous.seconds))) {
            throw 'Invalid StateSync pose identity or sample order.'
        }
        foreach ($value in @($sample.x, $sample.z, $sample.viewX, $sample.viewZ, $sample.seconds, $sample.predictedX, $sample.predictedZ)) {
            if ($null -eq $value -or [double]::IsNaN($value) -or [double]::IsInfinity($value)) { throw 'Invalid StateSync pose value.' }
        }
        if ($sample.tick -lt $TurnEndTick) {
            if ($sample.x -gt $peak) {
                $peak = $sample.x
                $returnDistance = 0.0
                $authorityTurn = $null
            }
            if ($peak - $first.x -gt $epsilon) {
                $returnDistance = [Math]::Max($returnDistance, ($peak - $sample.x))
                if (!$authorityTurn -and $returnDistance -gt $epsilon) { $authorityTurn = $sample }
            }
            if ($sample.visible) {
                if ($null -eq $viewPeak) { $viewPeak = $viewStart = $sample.viewX }
                if ($sample.viewX -gt $viewPeak) {
                    $viewPeak = $sample.viewX
                    $viewReturnDistance = 0.0
                    $viewTurn = $null
                }
                if ($viewPeak - $viewStart -gt $epsilon) {
                    $viewReturnDistance = [Math]::Max($viewReturnDistance, ($viewPeak - $sample.viewX))
                    if (!$viewTurn -and $viewReturnDistance -gt $epsilon) { $viewTurn = $sample }
                }
            }
        } elseif (!$viewTurn -and $sample.visible -and $null -ne $viewPeak -and
            $viewPeak - $viewStart -gt $epsilon -and $viewPeak - $sample.viewX -gt $epsilon) {
            $viewTurn = $sample
        }
        if ($Caster -and $sample.predicted -and $sample.predictedTick -gt $sample.tick -and !$predictions.ContainsKey($sample.predictedTick)) {
            $predictions[$sample.predictedTick] = $sample
        }
        if ($predictions.ContainsKey($sample.tick)) {
            $prior = $predictions[$sample.tick]
            $predictions.Remove($sample.tick)
            $matched++
            $errorDistance = [Math]::Sqrt([Math]::Pow($prior.predictedX - $sample.x, 2) + [Math]::Pow($prior.predictedZ - $sample.z, 2))
            $maxError = [Math]::Max($maxError, $errorDistance)
        }
        if ($Caster -and $sample.frame -eq $StopFrame) { $stop = $sample }
        $authorityError = [Math]::Sqrt([Math]::Pow($Target.x - $sample.x, 2) + [Math]::Pow($Target.z - $sample.z, 2))
        $viewError = [Math]::Sqrt([Math]::Pow($Target.x - $sample.viewX, 2) + [Math]::Pow($Target.z - $sample.viewZ, 2))
        if ($stop -and $sample.visible) {
            $slide = [Math]::Sqrt([Math]::Pow($stop.viewX - $sample.viewX, 2) + [Math]::Pow($stop.viewZ - $sample.viewZ, 2))
            $maxSlide = [Math]::Max($maxSlide, $slide)
        }
        if ($sample.visible -and $authorityError -le $epsilon -and $viewError -le $epsilon -and (!$Caster -or $stop)) {
            if (!$stableStart) { $stableStart = $sample; $stableTicks = 1 }
            elseif ($previous.tick -ne $sample.tick) { $stableTicks++ }
        } else { $stableStart = $null; $stableTicks = 0 }
        if ($last.seconds - $sample.seconds -le 1.0 -and $sample.visible) {
            $maxResidual = [Math]::Max($maxResidual, [Math]::Max($authorityError, $viewError))
        }
        $previous = $sample
    }
    $stableSeconds = if ($stableStart) { $last.seconds - $stableStart.seconds } else { 0 }
    $reversed = $peak - $first.x -gt $epsilon -and $returnDistance -gt $epsilon -and
        $null -ne $viewPeak -and $viewPeak - $viewStart -gt $epsilon -and $viewReturnDistance -gt $epsilon
    $settleMs = $turnLagMs = $null
    if ($stop -and $stableStart) { $settleMs = 1000 * ($stableStart.seconds - $stop.seconds) }
    if ($authorityTurn -and $viewTurn) { $turnLagMs = 1000 * ($viewTurn.seconds - $authorityTurn.seconds) }
    return [ordered]@{
        success = $reversed -and $stableTicks -ge 3 -and $stableSeconds -ge 1.0 -and
            (!$Caster -or ($stop.visible -and $matched -gt 0))
        samples = $Samples.Count; reversed = $reversed; forward = $peak - $first.x; backward = $returnDistance
        viewForward = $viewPeak - $viewStart; viewBackward = $viewReturnDistance; turnViewMinusAuthorityMs = $turnLagMs
        lateViewReturn = $null -ne $viewTurn -and $viewTurn.tick -ge $TurnEndTick
        stableTicks = $stableTicks; stableSeconds = $stableSeconds; finalWindowMaxResidual = $maxResidual
        stopToStableMs = $settleMs; maxViewTravelAfterStop = $maxSlide
        matchedPredictionTicks = $matched; maxSameTickError = $maxError; lastTick = $last.tick
    }
}

function Test-MovementConvergence {
    param($Owner, $Member, $OwnerPath, $MemberPath, [int]$ActorId, [bool]$OwnerControls)

    if ($ActorId -le 0 -or $Owner.trackedActor -ne $ActorId -or $Member.trackedActor -ne $ActorId -or
        $Owner.caster -ne $OwnerControls -or $Member.caster -eq $OwnerControls) { throw 'Movement actor binding mismatch.' }
    $localPath = if ($OwnerControls) { $OwnerPath } else { $MemberPath }
    $remotePath = if ($OwnerControls) { $MemberPath } else { $OwnerPath }
    $stopFrame = if ($OwnerControls) { $Owner.lastStopFrame } else { $Member.lastStopFrame }
    $localRows = @(Get-Content -LiteralPath "$localPath.poses.jsonl" -Encoding UTF8 | ConvertFrom-Json)
    $remoteRows = @(Get-Content -LiteralPath "$remotePath.poses.jsonl" -Encoding UTF8 | ConvertFrom-Json)
    $nextPulse = $localRows | Where-Object { $_.stopFrame -gt 0 -and $_.moving } | Select-Object -First 1
    if (!$nextPulse -or !$remoteRows.Count -or $stopFrame -le $nextPulse.stopFrame) { throw 'Missing isolated reversal or final stop samples.' }
    $target = $localRows[-1]
    $localPose = Measure-MovementPose $localRows $ActorId $true $stopFrame $nextPulse.tick $target
    $remotePose = Measure-MovementPose $remoteRows $ActorId $false 0 $nextPulse.tick $target
    return [ordered]@{ success = $localPose.success -and $remotePose.success; actorId = $ActorId
        targetX = $target.x; targetZ = $target.z; caster = $localPose; observer = $remotePose }
}

function Get-MovementRebaseCoverage {
    param($Mover, [bool]$Required)

    $moves = $Mover.rebasedMoves
    if ($moves -isnot [int] -and $moves -isnot [long] -or $moves -lt 0) { throw 'Invalid movement rebase count.' }
    return [ordered]@{ required = $Required; observed = $moves -gt 0; rebasedMoves = $moves; rebasedStops = $Mover.rebasedStops }
}

function Get-MovementClockSamples {
    param([string]$MoverPath)

    $index = @{}
    if (Test-Path -LiteralPath "$MoverPath.rtt.jsonl") {
        foreach ($row in (Get-Content -LiteralPath "$MoverPath.rtt.jsonl" -Encoding UTF8 | ConvertFrom-Json)) {
            if ($row.Samples -le 0) { continue }
            $key = [string]$row.Samples
            if ($index.ContainsKey($key)) { $index[$key] = $null; continue }
            $index[$key] = $null
            if ($null -eq $row.SampleStartedSeconds -or $null -eq $row.postedSeconds -or
                $null -eq $row.startedSeconds -or $null -eq $row.readySeconds -or $null -eq $row.SampleReceivedSeconds -or
                $row.SampleStartedSeconds -lt 0 -or $row.SampleStartedSeconds -gt $row.postedSeconds -or
                $row.postedSeconds -gt $row.startedSeconds -or $row.startedSeconds -gt $row.readySeconds -or
                $row.readySeconds -gt $row.SampleReceivedSeconds) { continue }
            $index[$key] = $row
        }
    }
    return $index
}

function Measure-MovementInputTiming {
    param($Budget, $ClockSamples, $Candidates, $Frequency)

    if (!$Budget) { return $null }
    $clock = $ClockSamples[[string]$Budget.RoundTripSample]
    $dispatch = $null
    if ($clock -and $clock.SampleStartedSeconds -eq $Budget.RoundTripStartedSeconds -and
        $clock.SampleReceivedSeconds -eq $Budget.RoundTripReceivedSeconds -and $clock.SampleReceivedSeconds -le $Budget.NowSeconds) {
        $dispatch = [ordered]@{ sample = $clock.Samples
            conditioning = $clock.conditioning
            requestToPostMs = 1000.0 * ($clock.postedSeconds - $clock.SampleStartedSeconds)
            queueMs = 1000.0 * ($clock.startedSeconds - $clock.postedSeconds)
            callbackMs = 1000.0 * ($clock.readySeconds - $clock.startedSeconds)
            readyToSampleMs = 1000.0 * ($clock.SampleReceivedSeconds - $clock.readySeconds) }
    }
    $creations = if ($Frequency -gt 0 -and $null -ne $Budget.ReceivedSeconds -and $Budget.NowSeconds -ge $Budget.ReceivedSeconds) {
        foreach ($candidate in $Candidates) {
            if (!$candidate.initialized -or $candidate.startedTicks -le 0 -or $candidate.completedTicks -lt $candidate.startedTicks -or
                $candidate.startedTicks / $Frequency -lt $Budget.ReceivedSeconds -or $candidate.completedTicks / $Frequency -gt $Budget.NowSeconds) { continue }
            [ordered]@{ name = $candidate.name; totalMs = $candidate.totalMs; triggerAssemblyMs = $candidate.triggerAssemblyMs
                triggerConvertMs = $candidate.triggerConvertMs; triggerParsedHits = $candidate.triggerParsedHits; isolated = $candidate.isolate }
        }
    }
    return [ordered]@{ dispatch = $dispatch; candidatesWithinSnapshotAge = @($creations | Where-Object { $_ }) }
}

function Measure-MovementReplayWindows {
    param($Flow, $Recoveries, $Samples = @{})

    $moves = @($Flow | Where-Object { $_.Kind -eq 'Predicted' -and !$_.Rejected -and ($_.MoveX -ne 0 -or $_.MoveZ -ne 0) })
    $replayed = @{}
    foreach ($entry in $Flow) {
        if ($entry.Kind -eq 'Replayed' -and !$entry.Rejected) {
            $replayed["$($entry.Snapshot):$($entry.Sequence)"] = $entry
        }
    }
    $commands = @($Flow | Where-Object { $_.Kind -in 'Submitted','AuthorityOnly' })
    $counts = @{}
    $windows = foreach ($recovery in @($Recoveries.Values | Where-Object { $_ -and $_.terminalProof -and $_.networkRecovery } | Sort-Object snapshot)) {
        if ($recovery.terminalProof.SnapshotId -ne $recovery.snapshot -or $recovery.networkRecovery.SnapshotId -ne $recovery.snapshot) { continue }
        $eligibleMoves = @($moves | Where-Object { $_.Snapshot -lt $recovery.snapshot -and
            $_.Sequence -gt $recovery.terminalProof.TerminalThrough -and $_.Sequence -le $recovery.LastInputSequence -and
            $_.OriginalTick -le $recovery.AuthorityTick })
        if (!$eligibleMoves.Count) { continue }
        $pending = @($commands | Where-Object { $_.Snapshot -lt $recovery.snapshot -and
            $_.Sequence -gt $recovery.terminalProof.TerminalThrough -and $_.Sequence -le $recovery.LastInputSequence })
        $overtaken = @($pending | Where-Object { $_.OriginalTick -le $recovery.AuthorityTick } | Sort-Object OriginalTick)
        $available = if ($null -ne $recovery.ClockTick) { $recovery.ClockTick - $recovery.AuthorityTick }
        $span = if ($overtaken.Count) { $overtaken[-1].OriginalTick - $overtaken[0].OriginalTick + 1 }
        $next = $pending | Where-Object { $_.OriginalTick -gt $recovery.AuthorityTick } | Sort-Object OriginalTick | Select-Object -First 1
        $constraint = if ($pending.Count -eq $recovery.PendingCount -and $span -gt 0 -and $null -ne $available) {
            if ($span -gt $available) { 'InsufficientReplayTicks' }
            elseif ($next -and $next.OriginalTick -le $recovery.AuthorityTick + $span) { 'WouldOvertakeNextInput' }
        }
        $barriers = foreach ($command in $pending) {
            if ($command.Kind -ne 'AuthorityOnly') { continue }
            $sample = $Samples["$($command.OriginalTick):$($command.Sequence)"]
            [ordered]@{ sequence = $command.Sequence; clockReason = $(if ($sample.AuthorityOnly) { $sample.clockReason }) }
        }
        foreach ($move in $eligibleMoves) {
            $replay = $replayed["$($recovery.snapshot):$($move.Sequence)"]
            $outcome = $recovery.networkRecovery.result
            if ($outcome -eq 'Published') {
                $outcome = if ($replay -and $replay.Tick -gt $recovery.AuthorityTick) { 'Rebased' } else { 'PublishedWithoutReplayEvidence' }
            } elseif ($outcome -eq 'AuthorityOnly') {
                $outcome = 'AuthorityOnly:' + $recovery.LastRecoveryFailure
            }
            $counts[$outcome]++
            [ordered]@{ sequence = $move.Sequence; originalTick = $move.OriginalTick; snapshot = $recovery.snapshot
                authorityTick = $recovery.AuthorityTick; terminalThrough = $recovery.terminalProof.TerminalThrough
                executionTick = $replay.Tick; outcome = $outcome; availableReplayTicks = $available
                observedOvertakenSpanTicks = $span; pendingAuthorityOnly = @($barriers | Where-Object { $_ })
                observedPending = $pending.Count; expectedPending = $recovery.PendingCount
                nextPendingTick = $next.OriginalTick; observedSpacingConstraint = $constraint }
        }
    }
    return [ordered]@{ predictedNonzero = $moves.Count; counts = $counts; windows = @($windows) }
}

function Measure-MovementPrediction {
    param([string]$MoverPath)

    if (!(Test-Path -LiteralPath "$MoverPath.movement-flow.jsonl") -or !(Test-Path -LiteralPath "$MoverPath.updates.jsonl")) {
        return $null
    }
    $flow = @(Get-Content -LiteralPath "$MoverPath.movement-flow.jsonl" -Encoding UTF8 | ConvertFrom-Json)
    $clockSamples = Get-MovementClockSamples $MoverPath
    $candidates = @()
    if (Test-Path -LiteralPath "$MoverPath.creation.jsonl") {
        $candidates = @(Get-Content -LiteralPath "$MoverPath.creation.jsonl" -Encoding UTF8 | ConvertFrom-Json)
    }
    $samples = @{}
    Get-Content -LiteralPath "$MoverPath.updates.jsonl" -Encoding UTF8 | ConvertFrom-Json | ForEach-Object {
        $batch = $_.consumedInput
        if ($batch -and $batch.Count -gt 0) {
            for ($offset = 0; $offset -lt $batch.Count; $offset++) {
                $key = "$($batch.Tick):$($batch.Sequence - $offset)"
                if (!$samples.ContainsKey($key)) { $samples[$key] = $batch }
            }
        }
    }
    $predicted = @{}
    foreach ($event in $flow) {
        if ($event.Kind -eq 'Predicted') { $predicted[$event.Sequence] = $event }
    }
    $lastAuthority = 0
    $barrierStart = $null
    $barrierTicks = 0L
    $frequency = $null
    $recoveries = @{}
    if (Test-Path -LiteralPath "$MoverPath.recovery.jsonl") {
        Get-Content -LiteralPath "$MoverPath.recovery.jsonl" -Encoding UTF8 | ConvertFrom-Json | ForEach-Object {
            if ($null -eq $frequency) { $frequency = $_.stopwatchFrequency }
            if ($_.snapshot -gt 0) {
                $revision = [string]$_.snapshot
                if ($recoveries.ContainsKey($revision)) { $recoveries[$revision] = $null }
                else { $recoveries[$revision] = $_ }
            }
        }
    }
    $publications = @()
    if (Test-Path -LiteralPath "$MoverPath.usage.jsonl") {
        $publications = @(Get-Content -LiteralPath "$MoverPath.usage.jsonl" -Encoding UTF8 | ConvertFrom-Json | Where-Object Kind -eq 'Published')
    }
    $windows = [System.Collections.Generic.List[object]]::new()
    $publicationIndex = 0
    $firstTerminalTicks = 0L
    $previousMove = $null
    $directionStart = $null
    $holdShadow = [ordered]@{
        holds = 0; previousTerminal = 0; segmentTerminal = 0; segmentPending = 0; unknown = 0
        pureBatches = 0; pureMs = 0.0; allPreviousTerminalBatches = 0; allSegmentTerminalBatches = 0
        allSegmentTerminalMs = 0.0; partialSegmentTerminalBatches = 0; mixedBatches = 0
    }
    $movementKinds = @{}
    $authorityKinds = @{}
    $pendingExtensions = [System.Collections.Generic.Queue[object]]::new()
    $holdAuthority = [ordered]@{ candidates = 0; unmatchedProof = 0; missingMotion = 0; noInput = 0
        differentDirection = 0; matchingUnknownRunners = 0; matchingWithRunners = 0; matchingWithoutRunners = 0 }
    $shadow = [ordered]@{ compared = 0; leadRecovered = 0; priorBarrier = 0; newOverLimit = 0; rawOverLimit = 0 }
    $counts = @{}
    $inputs = foreach ($entry in $flow) {
        if ($entry.Kind -eq 'Terminal' -and $null -ne $barrierStart) {
            if ($entry.TerminalThrough -lt $barrierStart.Sequence) { continue }
            if ($null -eq $firstTerminal) {
                $firstTerminal = $entry.Timestamp
                $previousTerminal = $entry.Timestamp
            }
            $covered = 0
            $holds = 0
            $segmentCovered = 0
            $previousCovered = 0
            $batchStart = $previousTerminal
            while ($pendingExtensions.Count -gt 0 -and $pendingExtensions.Peek().sequence -le $entry.TerminalThrough) {
                $extension = $pendingExtensions.Dequeue()
                $extension.terminalThrough = $entry.TerminalThrough
                $extension.terminalSnapshot = $entry.Snapshot
                $covered++
                if ($extension.kind -eq 'hold') {
                    $holds++
                    if ($extension.holdEvidence -in 'previousTerminal','segmentTerminal') { $segmentCovered++ }
                    if ($extension.holdEvidence -eq 'previousTerminal') { $previousCovered++ }
                }
                if ($frequency -gt 0) { $extension.additionalMs = 1000.0 * ($entry.Timestamp - $previousTerminal) / $frequency }
                $previousTerminal = $entry.Timestamp
            }
            if ($holds -gt 0 -and $entry.Timestamp -gt $batchStart) {
                if ($holds -ne $covered) { $holdShadow.mixedBatches++ }
                else {
                    $holdShadow.pureBatches++
                    if ($frequency -gt 0) { $holdShadow.pureMs += 1000.0 * ($entry.Timestamp - $batchStart) / $frequency }
                    if ($previousCovered -eq $holds) { $holdShadow.allPreviousTerminalBatches++ }
                    if ($segmentCovered -eq $holds) {
                        $holdShadow.allSegmentTerminalBatches++
                        if ($frequency -gt 0) { $holdShadow.allSegmentTerminalMs += 1000.0 * ($entry.Timestamp - $batchStart) / $frequency }
                    } elseif ($segmentCovered -gt 0) { $holdShadow.partialSegmentTerminalBatches++ }
                }
            }
            if ($entry.TerminalThrough -lt $lastAuthority) { continue }
            $firstTerminalTicks += $firstTerminal - $barrierStart.Timestamp
            $barrierTicks += $entry.Timestamp - $barrierStart.Timestamp
            $windows.Add([ordered]@{
                firstSequence = $barrierStart.Sequence; lastSequence = $lastAuthority; authorityInputs = $authorityInputs
                firstTerminalMs = $(if ($frequency -gt 0) { 1000.0 * ($firstTerminal - $barrierStart.Timestamp) / $frequency });
                extensionMs = $(if ($frequency -gt 0) { 1000.0 * ($entry.Timestamp - $firstTerminal) / $frequency });
                blockedBeforeFirst = $blockedBefore; blockedAfterFirst = $blockedAfter
                firstKind = $firstKind; extensions = $extensions.ToArray()
                closedAt = $entry.Timestamp; terminalSnapshot = $entry.Snapshot; publicationSnapshot = $null; terminalToPublishMs = $null
            })
            $barrierStart = $null
        }
        if ($entry.Kind -notin 'AuthorityOnly','Submitted') { continue }
        $stop = $entry.MoveX -eq 0 -and $entry.MoveZ -eq 0
        $kind = if ($null -eq $previousMove -or $entry.Sequence -ne ($previousMove.Sequence + 1)) {
            if ($stop) { 'initialStop' } else { 'initialMove' }
        } elseif ($previousMove.MoveX -eq $entry.MoveX -and $previousMove.MoveZ -eq $entry.MoveZ) {
            if ($stop) { 'repeatStop' } else { 'hold' }
        } elseif ($stop) { 'stop' }
        elseif ($previousMove.MoveX -eq 0 -and $previousMove.MoveZ -eq 0) { 'start' }
        else { 'change' }
        $holdEvidence = $null
        if ($kind -ne 'hold') { $directionStart = $entry.Sequence }
        else {
            $holdShadow.holds++
            $holdEvidence = if ($null -eq $entry.TerminalThrough -or $entry.TerminalThrough -lt 0 -or
                $entry.TerminalThrough -ge $entry.Sequence -or $directionStart -le 0) { 'unknown' }
            elseif ($entry.TerminalThrough -ge $previousMove.Sequence) { 'previousTerminal' }
            elseif ($entry.TerminalThrough -ge $directionStart) { 'segmentTerminal' }
            else { 'segmentPending' }
            $holdShadow[$holdEvidence]++
        }
        $authorityEvidence = $null
        if ($holdEvidence -in 'previousTerminal','segmentTerminal') {
            $holdAuthority.candidates++
            $recovery = $recoveries[[string]$entry.Snapshot]
            $proof = $recovery.terminalProof
            $motion = $recovery.authorityMovement
            $authorityEvidence = if (!$proof -or $proof.SnapshotId -ne $entry.Snapshot -or $proof.Tick -ne $recovery.tick -or
                $proof.TerminalThrough -ne $entry.TerminalThrough -or $proof.PlayerId -ne $recovery.player -or
                !$proof.InputGeneration -or $proof.InputGeneration -ne $recovery.inputGeneration -or
                !$proof.StreamGeneration -or $proof.StreamGeneration -ne $recovery.stream -or
                $proof.ActorId -le 0 -or $proof.EntityVersion -le 0) { 'unmatchedProof' }
            elseif ($motion.HasMoveInput -isnot [bool]) { 'missingMotion' }
            elseif (!$motion.HasMoveInput) { 'noInput' }
            elseif ($null -eq $motion.MoveInputX -or $null -eq $motion.MoveInputZ) { 'missingMotion' }
            elseif ($motion.MoveInputX -ne $entry.MoveX -or $motion.MoveInputZ -ne $entry.MoveZ) { 'differentDirection' }
            elseif ($motion.runnerCount -isnot [int] -and $motion.runnerCount -isnot [long] -or $motion.runnerCount -lt 0) { 'matchingUnknownRunners' }
            elseif ($motion.runnerCount -gt 0) { 'matchingWithRunners' }
            else { 'matchingWithoutRunners' }
            $holdAuthority[$authorityEvidence]++
        }
        $previousMove = $entry
        $movementKinds[$kind]++
        $barrier = $lastAuthority -gt $entry.TerminalThrough
        $authorityOnly = $entry.Kind -eq 'AuthorityOnly'
        if ($authorityOnly) {
            $authorityKinds[$kind]++
            if ($null -eq $barrierStart) {
                if ($windows.Count -gt 0) { $windows[-1].nextBarrierAt = $entry.Timestamp }
                $barrierStart = $entry
                $firstTerminal = $null
                $authorityInputs = $blockedBefore = $blockedAfter = 0
                $firstKind = $kind
                $extensions = [System.Collections.Generic.List[object]]::new()
            } else {
                $extension = [ordered]@{ sequence = $entry.Sequence; kind = $kind; additionalMs = $null
                    holdEvidence = $holdEvidence; terminalThrough = $null; terminalSnapshot = $null }
                $extensions.Add($extension)
                $pendingExtensions.Enqueue($extension)
            }
            $authorityInputs++
            $lastAuthority = $entry.Sequence
        }
        if ($entry.MoveX -eq 0 -and $entry.MoveZ -eq 0) { continue }
        $sample = $samples["$($entry.OriginalTick):$($entry.Sequence)"]
        $prediction = $predicted[$entry.Sequence]
        $reason = if ($prediction) {
            if ($prediction.Rejected) { 'Rejected' } else { 'Predicted' }
        } elseif (!$sample -or $sample.AuthorityOnly -ne $authorityOnly) { 'Unknown' }
        elseif ($authorityOnly) {
            if ($sample.clockReason -and $sample.clockReason -ne 'None') { $sample.clockReason } else { 'Unknown' }
        } elseif ($sample.CommandBarrier) { 'CommandBarrier' }
        elseif ($barrier) { 'PendingAuthorityBarrier' }
        elseif ($sample.HadPrediction -eq $false) { 'NoPublishedWorld' }
        else { 'Unknown' }
        $budget = $sample.budget
        $overlap = $null
        if ($null -ne $budget.RoundTripStartedSeconds -and $null -ne $budget.RoundTripReceivedSeconds -and
            $null -ne $budget.ReceivedSeconds -and $null -ne $budget.NowSeconds -and
            $budget.RoundTripStartedSeconds -le $budget.RoundTripReceivedSeconds -and
            $budget.RoundTripReceivedSeconds -le $budget.NowSeconds -and $budget.ReceivedSeconds -le $budget.NowSeconds) {
            $overlap = [Math]::Max(0.0, $budget.RoundTripReceivedSeconds -
                [Math]::Max([double]$budget.RoundTripStartedSeconds, [double]$budget.ReceivedSeconds))
        }
        if ($sample.AuthorityOnly -eq $authorityOnly -and $sample.clockReason -in 'None','LeadLimit' -and
            $null -ne $budget.shadowLeadTicks -and $null -ne $budget.rawLeadTicks -and $budget.maxLeadTicks -gt 0) {
            $shadow.compared++
            if ($budget.shadowLeadTicks -le $budget.maxLeadTicks) {
                if ($budget.rawLeadTicks -gt $budget.maxLeadTicks) { $shadow.rawOverLimit++ }
                if ($sample.clockReason -eq 'LeadLimit' -and $budget.EstimatedLeadTicks -gt $budget.maxLeadTicks) {
                    $shadow.leadRecovered++
                    if ($barrier) { $shadow.priorBarrier++ }
                }
            } elseif ($sample.clockReason -eq 'None') { $shadow.newOverLimit++ }
        }
        $counts[$reason]++
        if ($reason -eq 'PendingAuthorityBarrier' -and $null -ne $barrierStart) {
            if ($null -eq $firstTerminal) { $blockedBefore++ } else { $blockedAfter++ }
        }
        [ordered]@{ sequence = $entry.Sequence; tick = $entry.OriginalTick; reason = $reason; kind = $kind
            directionStart = $directionStart; holdEvidence = $holdEvidence
            authoritySnapshot = $entry.Snapshot; authorityEvidence = $authorityEvidence
            terminalThrough = $entry.TerminalThrough; snapshot = $sample.budget.SnapshotId
            leadTicks = $sample.budget.EstimatedLeadTicks; snapshotAgeSeconds = $sample.budget.SnapshotAgeSeconds
            roundTripSeconds = $budget.RoundTripSeconds; roundTripSample = $budget.RoundTripSample
            timing = Measure-MovementInputTiming $budget $clockSamples $candidates $frequency
            rawRoundTripSeconds = $budget.RawRoundTripSeconds; firstObservedDelaySeconds = $budget.FirstObservedDelaySeconds
            rawRoundTripSnapshotOverlapSeconds = $overlap; priorAuthorityBarrier = $barrier
            shadowRoundTripSeconds = $budget.shadowRoundTripSeconds; shadowLeadTicks = $budget.shadowLeadTicks
            rawLeadTicks = $budget.rawLeadTicks; maxLeadTicks = $budget.maxLeadTicks }
    }
    foreach ($window in $windows) {
        while ($publicationIndex -lt $publications.Count -and
            ($publications[$publicationIndex].Timestamp -lt $window.closedAt -or
             $publications[$publicationIndex].Snapshot -lt $window.terminalSnapshot)) { $publicationIndex++ }
        if ($publicationIndex -lt $publications.Count) {
            $publication = $publications[$publicationIndex]
            if ($null -eq $window.nextBarrierAt -or $publication.Timestamp -lt $window.nextBarrierAt) {
                $window.publicationSnapshot = $publication.Snapshot
                if ($frequency -gt 0) { $window.terminalToPublishMs = 1000.0 * ($publication.Timestamp - $window.closedAt) / $frequency }
                $publicationIndex++
            }
        }
        $window.Remove('closedAt')
        $window.Remove('nextBarrierAt')
    }
    $closedMs = if ($frequency -gt 0) { 1000.0 * $barrierTicks / $frequency }
    if ($frequency -le 0) { $holdShadow.pureMs = $holdShadow.allSegmentTerminalMs = $null }
    return [ordered]@{ nonzeroInputs = @($inputs).Count; counts = $counts; inputs = @($inputs); holdShadow = $holdShadow
        replayWindows = Measure-MovementReplayWindows $flow $recoveries $samples
        movementKinds = $movementKinds; authorityKinds = $authorityKinds; holdAuthority = $holdAuthority
        shadow = $shadow; authorityBarrier = [ordered]@{ closedWindows = $windows.Count; windows = $windows.ToArray()
            firstTerminalMs = $(if ($frequency -gt 0) { 1000.0 * $firstTerminalTicks / $frequency });
            extensionMs = $(if ($frequency -gt 0) { 1000.0 * ($barrierTicks - $firstTerminalTicks) / $frequency });
            closedMilliseconds = $closedMs; stillOpen = $null -ne $barrierStart } }
}

function Wait-UnityProjectAvailable {
    param(
        [string]$ProjectPath,
        [string]$Label
    )

    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    $reportedOwners = ''
    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        $owners = @(Get-CimInstance Win32_Process -Filter "Name = 'Unity.exe'" -ErrorAction SilentlyContinue |
            Where-Object {
                $_.CommandLine -and
                $_.CommandLine.IndexOf($ProjectPath, [StringComparison]::OrdinalIgnoreCase) -ge 0
            })
        if ($owners.Count -eq 0) {
            if ($reportedOwners) {
                Write-Host "Unity project became available for $Label. Project=$ProjectPath" -ForegroundColor DarkCyan
            }
            return
        }

        $ownerIds = ($owners | ForEach-Object { $_.ProcessId }) -join ','
        if ($ownerIds -ne $reportedOwners) {
            Write-Host "Waiting for Unity project $Label to become available. pid=$ownerIds, project=$ProjectPath" -ForegroundColor Yellow
            $reportedOwners = $ownerIds
        }
        Start-Sleep -Milliseconds 500
    }

    throw "Unity project remained in use for $Label after $TimeoutSeconds seconds. pid=$reportedOwners, project=$ProjectPath"
}

function Invoke-CompileWarmup {
    param(
        [string]$ProjectPath,
        [string]$LogPath,
        [string]$Label
    )

    for ($attempt = 1; $attempt -le $CompileWarmupAttempts; $attempt++) {
        $attemptLogPath = if ($attempt -eq 1) {
            $LogPath
        }
        else {
            $directory = Split-Path -Parent $LogPath
            $name = [System.IO.Path]::GetFileNameWithoutExtension($LogPath)
            $extension = [System.IO.Path]::GetExtension($LogPath)
            Join-Path $directory "$name-attempt$attempt$extension"
        }

        Write-Host "Warming Unity script compilation for $Label (attempt $attempt/$CompileWarmupAttempts). Project=$ProjectPath" -ForegroundColor DarkCyan
        $process = Start-Process -FilePath $UnityExe -ArgumentList @(
            '-batchmode',
            '-nographics',
            '-projectPath', $ProjectPath,
            '-quit',
            '-logFile', $attemptLogPath
        ) -PassThru -WindowStyle Hidden
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
            throw "Unity compile warmup timed out for $Label after $TimeoutSeconds seconds."
        }
        $process.Refresh()
        if ($process.ExitCode -eq 0) {
            return
        }

        $logText = Read-WarmupLog -Path $attemptLogPath
        $hasCompilerErrors = $logText -match '(?m): error CS\d+:'
        $isSharingViolation = $logText.Contains('-1073741757')
        if ($hasCompilerErrors -or -not $isSharingViolation -or $attempt -eq $CompileWarmupAttempts) {
            throw "Unity compile warmup failed for $Label. exit=$($process.ExitCode), log=$attemptLogPath"
        }

        Write-Warning "Unity compiler sharing violation during $Label warmup; retrying with a fresh compiler server. log=$attemptLogPath"
    }
}

function Read-WarmupLog {
    param([string]$Path)

    $deadline = [DateTime]::UtcNow + [TimeSpan]::FromSeconds(10)
    do {
        try {
            if (Test-Path $Path -PathType Leaf) {
                return [System.IO.File]::ReadAllText($Path)
            }
        }
        catch [System.IO.IOException] {
            Start-Sleep -Milliseconds 200
            continue
        }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)

    throw "Unity warmup log was not readable after 10 seconds. log=$Path"
}

$ownerProcess = $null
$memberProcess = $null
$ownerRestartProcess = $null
$localServerProcess = $null
try {
    Wait-UnityProjectAvailable -ProjectPath $OwnerProject -Label 'owner'
    Wait-UnityProjectAvailable -ProjectPath $MemberProject -Label 'member'
    if ($LocalStateSyncServerAssembly) {
        if (@($GatewayPort, $SiloPort, $OrleansGatewayPort | Select-Object -Unique).Count -ne 3) { throw 'Local server ports must be distinct.' }
        foreach ($port in @($GatewayPort, $SiloPort, $OrleansGatewayPort)) {
            $probe = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, $port)
            try { $probe.Start() } finally { $probe.Stop() }
        }
        $scenarioSuffix = if ($StateSyncMovement) { '-movement-move-first' } else { '' }
        $scenario = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot "../src/AbilityKit.Demo.Moba.BattleScenario.Runner/Flows/Smoke/skill-execution-$StateSyncRecipe-network$scenarioSuffix.battlescenario"))
        $serverLog = Join-Path $runDirectory 'server-out.log'
        $localServerProcess = Start-Process -FilePath dotnet -ArgumentList @(
            ('"' + $LocalStateSyncServerAssembly + '"'), '--host-only', '--tcp-port', $GatewayPort,
            '--host-timeout-seconds', ([Math]::Min(3600, $TimeoutSeconds * 4)),
            '--sync-template', $SyncTemplateId, '--AbilityKit:Orleans:SiloPort', $SiloPort,
            '--AbilityKit:Orleans:GatewayPort', $OrleansGatewayPort,
            '--prediction-evidence-root', ('"' + (Join-Path $runDirectory 'server') + '"'),
            '--prediction-scenario', ('"' + $scenario + '"'), '--prediction-mode', 'Match'
        ) -WorkingDirectory (Join-Path $PSScriptRoot '../Server/Orleans/src/AbilityKit.Orleans.MobaSmoke') `
            -WindowStyle Hidden -PassThru -RedirectStandardOutput $serverLog -RedirectStandardError (Join-Path $runDirectory 'server-err.log')
        $deadline = [DateTime]::UtcNow.AddSeconds(60)
        while ([DateTime]::UtcNow -lt $deadline) {
            $localServerProcess.Refresh()
            if ($localServerProcess.HasExited) { throw "Local server failed. See $serverLog" }
            if ((Test-Path $serverLog) -and (Select-String -Path $serverLog -Pattern 'MOBA_SMOKE_HOST_READY' -Quiet)) { break }
            Start-Sleep -Milliseconds 200
        }
    }
    if (-not (Get-NetTCPConnection -State Listen -LocalPort $GatewayPort -ErrorAction SilentlyContinue)) {
        throw "No Gateway listener on port $GatewayPort. Supply a local scenario host or start the development services."
    }
    if (-not $SkipCompileWarmup) {
        Wait-UnityProjectAvailable -ProjectPath $OwnerProject -Label 'owner warmup'
        Invoke-CompileWarmup -ProjectPath $OwnerProject -LogPath $ownerCompileLogPath -Label 'owner'
        Wait-UnityProjectAvailable -ProjectPath $MemberProject -Label 'member warmup'
        Invoke-CompileWarmup -ProjectPath $MemberProject -LogPath $memberCompileLogPath -Label 'member'
    }

    Wait-UnityProjectAvailable -ProjectPath $OwnerProject -Label 'owner client'
    Wait-UnityProjectAvailable -ProjectPath $MemberProject -Label 'member client'

    $initialRunMode = if ($StateSyncPrediction) { 'stateSyncPrediction' } elseif ($SummonRejection) { 'summonRejection' } elseif ($ColdRestart) { 'coldRestartSource' } else { 'hotResume' }
    Write-Host "Starting Unity owner client. Project=$OwnerProject, mode=$initialRunMode" -ForegroundColor Cyan
    $ownerProcess = Start-Process -FilePath $UnityExe -ArgumentList (New-ClientArguments `
        -ProjectPath $OwnerProject -Role 'owner' -Account $ownerAccount `
        -StatePath $ownerStatePath -EventsPath $ownerEventsPath `
        -ResultPath $ownerResultPath -LogPath $ownerLogPath -RunMode $initialRunMode) -PassThru -WindowStyle Hidden

    $startupTimer = [System.Diagnostics.Stopwatch]::StartNew()
    while ($startupTimer.Elapsed.TotalSeconds -lt $ClientStartupTimeoutSeconds) {
        $ownerProcess.Refresh()
        if ($ownerProcess.HasExited) {
            throw "Unity owner client exited before writing startup state. exit=$($ownerProcess.ExitCode), log=$ownerLogPath"
        }
        if (Read-ClientState $ownerStatePath) {
            break
        }
        Start-Sleep -Milliseconds 500
    }
    if (-not (Read-ClientState $ownerStatePath)) {
        throw "Unity owner client did not write startup state within $ClientStartupTimeoutSeconds seconds. log=$ownerLogPath"
    }

    Write-Host "Owner startup state is available; starting Unity member client. Project=$MemberProject" -ForegroundColor Cyan
    $memberProcess = Start-Process -FilePath $UnityExe -ArgumentList (New-ClientArguments `
        -ProjectPath $MemberProject -Role 'member' -Account $memberAccount `
        -StatePath $memberStatePath -EventsPath $memberEventsPath `
        -ResultPath $memberResultPath -LogPath $memberLogPath -RunMode $initialRunMode) -PassThru -WindowStyle Hidden

    $timer = [System.Diagnostics.Stopwatch]::StartNew()
    $movementSignaled = $false
    $skillSignaled = $false
    $lastOwnerStage = ''
    $lastMemberStage = ''
    $lastOwnerRestartStage = ''
    $coldRestartStarted = $false

    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        $ownerProcess.Refresh()
        if ($ownerRestartProcess) { $ownerRestartProcess.Refresh() }
        $memberProcess.Refresh()
        $ownerState = if ($coldRestartStarted) {
            Read-ClientState $ownerRestartStatePath
        } else {
            Read-ClientState $ownerStatePath
        }
        $memberState = Read-ClientState $memberStatePath

        if ($ownerState -and $ownerState.stage -ne $lastOwnerStage) {
            $lastOwnerStage = $ownerState.stage
            Write-Host "Owner: $($ownerState.stage) - $($ownerState.detail)"
        }
        if ($memberState -and $memberState.stage -ne $lastMemberStage) {
            $lastMemberStage = $memberState.stage
            Write-Host "Member: $($memberState.stage) - $($memberState.detail)"
        }

        if (-not $movementSignaled -and
            $ownerState.stage -eq 'BattleReady' -and
            $memberState.stage -eq 'BattleReady') {
            New-Item -ItemType File -Path $movementSignalPath -Force | Out-Null
            $movementSignaled = $true
            Write-Host 'Both clients are battle-ready; movement synchronization probe started.' -ForegroundColor Cyan
        }

        if (-not $skillSignaled -and
            $ownerState.stage -eq 'SkillReady' -and
            $memberState.stage -eq 'SkillReady') {
            New-Item -ItemType File -Path $skillSignalPath -Force | Out-Null
            $skillSignaled = $true
            Write-Host 'Both clients completed movement validation; skill synchronization probe started.' -ForegroundColor Cyan
        }

        if ($ColdRestart -and -not $coldRestartStarted -and
            $ownerState.stage -eq 'WaitingForProcessTermination' -and
            $memberState.stage -eq 'WaitingForColdReconnect') {
            Write-Host 'Cold restart checkpoint reached; terminating the owner Unity process.' -ForegroundColor Yellow
            Stop-Process -Id $ownerProcess.Id -Force -ErrorAction Stop
            $ownerProcess.WaitForExit(10000) | Out-Null
            Wait-UnityProjectAvailable -ProjectPath $OwnerProject -Label 'owner cold reconnect'
            Start-Sleep -Seconds 2
            Write-Host 'Restarting owner with the same account; formal lobby must restore the active battle.' -ForegroundColor Cyan
            $ownerRestartProcess = Start-Process -FilePath $UnityExe -ArgumentList (New-ClientArguments `
                -ProjectPath $OwnerProject -Role 'owner' -Account $ownerAccount `
                -StatePath $ownerRestartStatePath -EventsPath $ownerRestartEventsPath `
                -ResultPath $ownerRestartResultPath -LogPath $ownerRestartLogPath `
                -RunMode 'coldReconnect') -PassThru -WindowStyle Hidden
            $coldRestartStarted = $true
            $lastOwnerStage = ''
            continue
        }

        $activeOwnerProcess = if ($coldRestartStarted) { $ownerRestartProcess } else { $ownerProcess }
        if ($activeOwnerProcess.HasExited -and $memberProcess.HasExited) { break }
        if ($activeOwnerProcess.HasExited -and $activeOwnerProcess.ExitCode -ne 0) { break }
        if ($memberProcess.HasExited -and $memberProcess.ExitCode -ne 0) { break }
        Start-Sleep -Milliseconds 500
    }

    $activeOwnerProcess = if ($coldRestartStarted) { $ownerRestartProcess } else { $ownerProcess }
    $activeOwnerResultPath = if ($coldRestartStarted) { $ownerRestartResultPath } else { $ownerResultPath }
    $activeOwnerProcess.Refresh()
    $memberProcess.Refresh()
    $clientFailed = ($activeOwnerProcess.HasExited -and $activeOwnerProcess.ExitCode -ne 0) -or
                    ($memberProcess.HasExited -and $memberProcess.ExitCode -ne 0)
    if ($clientFailed) {
        foreach ($process in @($ownerProcess, $ownerRestartProcess, $memberProcess)) {
            if ($process -and -not $process.HasExited) {
                Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
                $process.WaitForExit(10000) | Out-Null
                $process.Refresh()
            }
        }
    }
    if (-not $activeOwnerProcess.HasExited -or -not $memberProcess.HasExited) {
        throw "Unity headless clients did not finish within $TimeoutSeconds seconds."
    }
    if ($activeOwnerProcess.ExitCode -ne 0 -or $memberProcess.ExitCode -ne 0) {
        throw "Unity client failed. ownerExit=$($activeOwnerProcess.ExitCode), memberExit=$($memberProcess.ExitCode)."
    }
    if (-not (Test-Path $activeOwnerResultPath) -or -not (Test-Path $memberResultPath)) {
        throw 'One or both Unity result files are missing.'
    }

    $ownerResult = Get-Content $activeOwnerResultPath -Raw | ConvertFrom-Json
    $memberResult = Get-Content $memberResultPath -Raw | ConvertFrom-Json
    if (-not $ownerResult.success -or -not $memberResult.success) {
        throw "Client assertion failed. owner='$($ownerResult.message)', member='$($memberResult.message)'."
    }

    $ownerState = $ownerResult.state
    $memberState = $memberResult.state
    if ($ownerState.roomId -ne $memberState.roomId -or
        $ownerState.battleId -ne $memberState.battleId -or
        $ownerState.worldId -ne $memberState.worldId) {
        throw 'Clients did not converge on the same room, battle, and world identifiers.'
    }
    if ($ownerState.playerCount -lt 2 -or $memberState.playerCount -lt 2) {
        throw 'Both clients must observe two authoritative room members.'
    }
    $initialOwnerState = if ($ColdRestart) { Read-ClientState $ownerStatePath } else { $ownerState }
    $initialOwnerLocalActor = Assert-LocalControlOwnership $initialOwnerState $ownerAccount 'owner before recovery'
    $finalOwnerLocalActor = Assert-LocalControlOwnership $ownerState $ownerAccount 'owner after recovery'
    $memberLocalActor = Assert-LocalControlOwnership $memberState $memberAccount 'member'
    if ($ColdRestart -and
        ([string]$initialOwnerLocalActor.playerId -ne [string]$finalOwnerLocalActor.playerId -or
         [int]$initialOwnerLocalActor.actorId -ne [int]$finalOwnerLocalActor.actorId -or
         [int]$initialOwnerLocalActor.teamId -ne [int]$finalOwnerLocalActor.teamId -or
         [int]$initialOwnerLocalActor.heroId -ne [int]$finalOwnerLocalActor.heroId)) {
        throw "Cold reconnect changed owner control identity. before=player:$($initialOwnerLocalActor.playerId)/actor:$($initialOwnerLocalActor.actorId)/team:$($initialOwnerLocalActor.teamId)/hero:$($initialOwnerLocalActor.heroId), after=player:$($finalOwnerLocalActor.playerId)/actor:$($finalOwnerLocalActor.actorId)/team:$($finalOwnerLocalActor.teamId)/hero:$($finalOwnerLocalActor.heroId)"
    }
    if (-not [bool]$initialOwnerState.soloLobbyVerified) {
        throw 'Owner did not verify that the room stayed in Lobby before the second client joined.'
    }
    if (-not $StateSyncPrediction -and ($ownerState.syncMode -ne 'Lockstep' -or $memberState.syncMode -ne 'Lockstep')) {
        throw "FrameSync probe ran with an unexpected mode. owner=$($ownerState.syncMode), member=$($memberState.syncMode)"
    }
    if ($StateSyncPrediction) {
        $ownerEvidence = Get-Content ($ownerResultPath + '.state-sync.json') -Raw | ConvertFrom-Json
        $memberEvidence = Get-Content ($memberResultPath + '.state-sync.json') -Raw | ConvertFrom-Json
        if (-not $ownerEvidence.success -or -not $memberEvidence.success -or
            $ownerState.syncMode -ne 'SnapshotAuthority' -or $memberState.syncMode -ne 'SnapshotAuthority' -or
            $ownerEvidence.inputGeneration -eq $memberEvidence.inputGeneration) {
            throw 'StateSync evidence, mode or independent input generations failed.'
        }
        if ($StateSyncMovement -and (-not $ownerEvidence.movementOnly -or -not $memberEvidence.movementOnly)) {
            throw 'Missing StateSync movement probe evidence.'
        }
        $probeMode = if ($StateSyncMovement) { 'StateSyncMovement' } else { 'StateSyncPrediction' }
        if ($IsolateRepeatedCandidateValidation) {
            $probeMode = 'StateSyncMovementValidationIsolation'
            foreach ($evidence in @($ownerEvidence, $memberEvidence)) {
                if (-not $evidence.firstCandidateValidated -or $evidence.isolatedCandidates -lt 1 -or
                    $evidence.isolatedCandidates -ne ($evidence.candidateCount - 1)) {
                    throw 'Missing full first candidate or repeated validation isolation evidence.'
                }
            }
        }
        $report = @{ success = $true; mode = $probeMode; recipe = $StateSyncRecipe; owner = $ownerEvidence; member = $memberEvidence }
        if ($StateSyncMovement) {
            $ownerControls = $StateSyncCaster -eq 'owner'
            $actorId = if ($ownerControls) { $ownerState.localActorId } else { $memberState.localActorId }
            $report.movement = Test-MovementConvergence $ownerEvidence $memberEvidence $ownerResultPath $memberResultPath $actorId $ownerControls
            $mover = if ($ownerControls) { $ownerEvidence } else { $memberEvidence }
            $report.movementRebase = Get-MovementRebaseCoverage $mover $RequireMovementRebase.IsPresent
            $moverPath = if ($ownerControls) { $ownerResultPath } else { $memberResultPath }
            $report.movementPrediction = Measure-MovementPrediction $moverPath
            $report.success = $report.movement.success -and (!$report.movementRebase.required -or $report.movementRebase.observed)
        }
        $report |
            ConvertTo-Json -Depth 12 | Set-Content (Join-Path $runDirectory 'summary.json') -Encoding UTF8
        if ($StateSyncMovement -and !$report.movement.success) { throw "StateSync movement convergence failed. Evidence=$runDirectory" }
        if (!$report.success) { throw "Required non-zero cross-tick movement replay was not observed. Evidence=$runDirectory" }
        Write-Host "$probeMode dual Unity passed. Evidence=$runDirectory" -ForegroundColor Green
        return
    }
    if ($SummonRejection) {
        $ownerEvidence = Get-Content -LiteralPath "$ownerResultPath.summon.json" -Raw | ConvertFrom-Json
        $memberEvidence = Get-Content -LiteralPath "$memberResultPath.summon.json" -Raw | ConvertFrom-Json
        if ($ownerEvidence.frame -ne $memberEvidence.frame -or $ownerEvidence.roster -cne $memberEvidence.roster -or
            $ownerEvidence.authoritySequence -ne $memberEvidence.authoritySequence -or
            $ownerEvidence.ownerVersion -ne $memberEvidence.ownerVersion -or
            $ownerEvidence.ownerActor -ne $memberEvidence.ownerActor -or
            $ownerEvidence.predictionKey -ne $memberEvidence.predictionKey -or
            $ownerEvidence.restoreFrame -ne ($ownerEvidence.frame - 1) -or $ownerEvidence.spawnActor -le 0 -or
            $memberEvidence.spawnActor -ne 0) {
            throw 'Dual Unity summon rejection evidence did not converge at the same authoritative frame.'
        }
        Write-Host "MOBA Unity summon rejection PASSED. frame=$($ownerEvidence.frame) restore=$($ownerEvidence.restoreFrame) predicted=$($ownerEvidence.spawnActor):$($ownerEvidence.spawnVersion) roster=$($ownerEvidence.roster)"
        Write-Host "Artifacts: $runDirectory"
        return
    }
    if (-not $verifyFrameReplacement -and (-not [bool]$initialOwnerState.skillValidated -or -not [bool]$memberState.skillValidated)) {
        throw 'Both clients must observe the owner skill synchronization probe.'
    }
    # 热恢复或真实进程冷重启验收；member 全程在线且服务器继续模拟。
    if (-not [bool]$ownerState.pauseResumeValidated -or -not [bool]$memberState.pauseResumeValidated) {
        throw "In-battle recovery was not validated by both clients. owner=$($ownerState.pauseResumeValidated), member=$($memberState.pauseResumeValidated)"
    }
    if ($ColdRestart) {
        if (-not [bool]$ownerState.coldRecoveryObserved -or
            -not [bool]$ownerState.coldInputFreezeObserved -or
            -not [bool]$ownerState.catchUpRequestCompleted -or
            [int]$ownerState.catchUpPayloadCount -lt 1 -or
            [int]$ownerState.catchUpFrameCount -lt 1 -or
            [int]$ownerState.pausedAtFrame -ne -1) {
            throw "Cold-start lockstep recovery evidence is incomplete. source=$($ownerState.pausedAtFrame), payloads=$($ownerState.catchUpPayloadCount), frames=$($ownerState.catchUpFrameCount), freeze=$($ownerState.coldInputFreezeObserved)"
        }
    }
    elseif ([int]$ownerState.resumedAtFrame -le [int]$ownerState.pausedAtFrame) {
        throw "Owner resumed frame did not advance past the paused frame. paused=$($ownerState.pausedAtFrame), resumed=$($ownerState.resumedAtFrame)"
    }
    if ($verifyFrameReplacement) {
        $frame = [int]$initialOwnerState.replacementFrame
        $actor = [int]$initialOwnerState.replacementActorId
        if ($frame -le 0 -or $actor -le 0 -or
            [int]$memberState.replacementFrame -ne $frame -or [int]$ownerState.replacementFrame -ne $frame -or
            [int]$memberState.replacementActorId -ne $actor -or [int]$ownerState.replacementActorId -ne $actor) {
            throw 'Both clients and the cold-reconnected owner must observe the same replacement actor and restore floor.'
        }
        @{ success = $true; mode = 'FrameReplacementColdRestart'; replacementFrame = $frame; replacementActorId = $actor; catchUpFrames = $ownerState.catchUpFrameCount; resumedAtFrame = $ownerState.resumedAtFrame } |
            ConvertTo-Json | Set-Content (Join-Path $runDirectory 'summary.json') -Encoding UTF8
        Write-Host "FrameSync HUD hero replacement and cold restart passed. Actor=$actor RestoreFloor=$frame Evidence=$runDirectory" -ForegroundColor Green
        return
    }
    foreach ($observedState in @($initialOwnerState, $memberState)) {
        if ([double]$observedState.skillTargetDamage -lt 0.01) {
            throw "Skill target damage was not observed by $($observedState.role). damage=$($observedState.skillTargetDamage)"
        }
        $projectileHitObserved = @($observedState.skillProjectileEvents) |
            Where-Object { $_ -like 'kind=Hit,*' } |
            Select-Object -First 1
        if (-not $projectileHitObserved) {
            throw "Skill projectile hit was not observed by $($observedState.role). events=$($observedState.skillProjectileEvents -join ';')"
        }
    }
    if ([long]$ownerState.roomPushCount -lt 1 -or [long]$memberState.roomPushCount -lt 1) {
        throw "Both clients must receive authoritative room pushes. owner=$($ownerState.roomPushCount), member=$($memberState.roomPushCount)"
    }
    if ([long]$ownerState.roomRefreshFallbackCount -ne 0 -or
        [long]$memberState.roomRefreshFallbackCount -ne 0) {
        throw "Room push sequence required a snapshot fallback. owner=$($ownerState.roomRefreshFallbackCount), member=$($memberState.roomRefreshFallbackCount)"
    }
    if ([int]$initialOwnerState.skillSubmitAttemptCount -lt 1 -or
        [int]$initialOwnerState.skillSubmitSuccessCount -lt 1) {
        throw "Owner skill input was not submitted successfully. attempts=$($initialOwnerState.skillSubmitAttemptCount), successes=$($initialOwnerState.skillSubmitSuccessCount)"
    }

    $ownerActorFromOwner = Get-OwnerActor $ownerState $ownerAccount
    $ownerActorFromMember = Get-OwnerActor $memberState $ownerAccount
    if (-not $ownerActorFromOwner -or -not $ownerActorFromMember -or
        -not $ownerActorFromOwner.hasPosition -or -not $ownerActorFromMember.hasPosition) {
        throw 'Owner actor position was not observable from both clients.'
    }

    $dx = [double]$ownerActorFromOwner.x - [double]$ownerActorFromMember.x
    $dy = [double]$ownerActorFromOwner.y - [double]$ownerActorFromMember.y
    $dz = [double]$ownerActorFromOwner.z - [double]$ownerActorFromMember.z
    $positionDelta = [Math]::Sqrt($dx * $dx + $dy * $dy + $dz * $dz)
    if ($positionDelta -gt 0.35) {
        throw "Final owner actor positions diverged across clients. delta=$positionDelta"
    }

    $runtimeDx = [double]$ownerActorFromOwner.runtimeX - [double]$ownerActorFromMember.runtimeX
    $runtimeDy = [double]$ownerActorFromOwner.runtimeY - [double]$ownerActorFromMember.runtimeY
    $runtimeDz = [double]$ownerActorFromOwner.runtimeZ - [double]$ownerActorFromMember.runtimeZ
    $runtimePositionDelta = [Math]::Sqrt(
        $runtimeDx * $runtimeDx +
        $runtimeDy * $runtimeDy +
        $runtimeDz * $runtimeDz)
    if ($runtimePositionDelta -gt 0.35) {
        throw "Predicted logic worlds diverged for the owner actor. delta=$runtimePositionDelta"
    }
    if ([long]$ownerState.predictionDroppedLocalInputBatches -ne 0 -or
        [long]$memberState.predictionDroppedLocalInputBatches -ne 0) {
        throw "Prediction dropped local input. owner=$($ownerState.predictionDroppedLocalInputBatches), member=$($memberState.predictionDroppedLocalInputBatches)"
    }
    if ([bool]$ownerState.predictionReplaying -or [bool]$memberState.predictionReplaying) {
        throw "Prediction replay did not settle. owner=$($ownerState.predictionReplaying), member=$($memberState.predictionReplaying)"
    }
    if ([long]$ownerState.predictionRollbackRestoreFailed -ne 0 -or
        [long]$memberState.predictionRollbackRestoreFailed -ne 0) {
        throw "Prediction rollback restore failed. owner=$($ownerState.predictionRollbackRestoreFailed), member=$($memberState.predictionRollbackRestoreFailed)"
    }
    if ([long]$ownerState.predictionReplayTimeoutCount -ne 0 -or
        [long]$memberState.predictionReplayTimeoutCount -ne 0) {
        throw "Prediction replay timed out. owner=$($ownerState.predictionReplayTimeoutCount), member=$($memberState.predictionReplayTimeoutCount)"
    }

    Write-Host ''
    $acceptanceName = if ($ColdRestart) { 'cold-restart reconnect' } else { 'hot pause/resume' }
    Write-Host "MOBA Unity two-client $acceptanceName headless acceptance PASSED." -ForegroundColor Green
    Write-Host "RoomId=$($ownerState.roomId) BattleId=$($ownerState.battleId) WorldId=$($ownerState.worldId)"
    Write-Host "Ownership: owner=account:$ownerAccount/player:$($finalOwnerLocalActor.playerId)/actor:$($finalOwnerLocalActor.actorId)/team:$($finalOwnerLocalActor.teamId)/hero:$($finalOwnerLocalActor.heroId), member=account:$memberAccount/player:$($memberLocalActor.playerId)/actor:$($memberLocalActor.actorId)/team:$($memberLocalActor.teamId)/hero:$($memberLocalActor.heroId)"
    Write-Host "Recovery: mode=$acceptanceName source=$($ownerState.pausedAtFrame) resumed=$($ownerState.resumedAtFrame), catchUpFrames=$($ownerState.catchUpFrameCount), memberFrameKeptAdvancing=$($memberState.pauseResumeValidated)"
    Write-Host "Lobby gate: soloLobbyVerified=$($initialOwnerState.soloLobbyVerified), finalPlayers=$($ownerState.playerCount)"
    Write-Host "Room push: owner=$($ownerState.roomPushAppliedCount)/$($ownerState.roomPushCount), member=$($memberState.roomPushAppliedCount)/$($memberState.roomPushCount), fallback=0"
    Write-Host "Frames: mode=$($ownerState.syncMode), owner=$($ownerState.frame), member=$($memberState.frame), positionDelta=$($positionDelta.ToString('F3')), runtimeDelta=$($runtimePositionDelta.ToString('F3'))"
    Write-Host "Trajectory: ownerSamples=$($initialOwnerState.movementSampleCount), ownerMaxBackward=$([double]$initialOwnerState.maxBackwardMovement), memberSamples=$($memberState.movementSampleCount), memberMaxBackward=$([double]$memberState.maxBackwardMovement)"
    Write-Host "Skill: ownerDisplacement=$([double]$initialOwnerState.maxSkillDisplacement), memberDisplacement=$([double]$memberState.maxSkillDisplacement), submits=$($initialOwnerState.skillSubmitSuccessCount)/$($initialOwnerState.skillSubmitAttemptCount)"
    Write-Host "Hit effects: ownerDamage=$([double]$initialOwnerState.skillTargetDamage), memberDamage=$([double]$memberState.skillTargetDamage), ownerRuntimeRise=$([double]$initialOwnerState.skillTargetRuntimeRise), memberRuntimeRise=$([double]$memberState.skillTargetRuntimeRise), ownerPresentedRise=$([double]$initialOwnerState.skillTargetPresentedRise), memberPresentedRise=$([double]$memberState.skillTargetPresentedRise), landed=$($initialOwnerState.skillTargetLanded)/$($memberState.skillTargetLanded)"
    Write-Host "Prediction: ownerRollbacks=$($ownerState.predictionRollbackCount), memberRollbacks=$($memberState.predictionRollbackCount), ownerMismatches=$($ownerState.predictionMismatchCount), memberMismatches=$($memberState.predictionMismatchCount), ownerDroppedLocal=$($ownerState.predictionDroppedLocalInputBatches), memberDroppedLocal=$($memberState.predictionDroppedLocalInputBatches), settled=$(-not $ownerState.predictionReplaying -and -not $memberState.predictionReplaying)"
    Write-Host "Artifacts: $runDirectory"
}
finally {
    if ($localServerProcess -and -not $localServerProcess.HasExited) { Stop-Process -Id $localServerProcess.Id -Force -ErrorAction SilentlyContinue }
    foreach ($process in @($ownerProcess, $ownerRestartProcess, $memberProcess)) {
        if ($process -and -not $process.HasExited) {
            Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
        }
    }
}
