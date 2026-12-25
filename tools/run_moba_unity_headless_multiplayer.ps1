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
NetworkControlRole 默认 both；指定 owner 或 member 时只向该端传入控制路径，并核对两端的应用回执。
CompareWorlds 要求初始双端均采到本地角色的预测与灰色确认模型，不验证截图像素。
FrameSyncEvidence 仅用于回环 settled V2 CompareWorlds 热恢复验收，额外保存逐确认帧有限字段账本并生成同帧报告；不作为权威参照。
RequireDelayRecovery 要求单端接收延迟先开启后解除，移动停止获确认后连续三个不同确认帧的距离不超过 0.02。
DelaySweep 在单端移动时自动切换 0/90/180/0 ms 接收延迟，要求逐档配对、延迟期间分离和解除后停步收敛；不与手动控制文件混用。
四个 StateSyncRecipe 仅装配已有有限资格，不自动授予普通英雄、活动 Trigger 或任意 Buff 预测能力。
StateSyncCaster 选择本局唯一施法端（默认 owner）；另一端验证权威 HUD，交换角色使用新对局。
StateSyncMovement 与 StateSyncPrediction 一起使用，验证 v4 双端方向反转、停止收敛和同 Tick 预测误差，不计为施法验收。
StateSyncMoveCast 与 StateSyncPrediction、CompareWorlds 一起使用，验证 v4 三段移动、两次施法和每次远端灰色对照恢复。
StateSyncReplaceHero 复用本地 StateSyncMoveCast 场景的 GM 授权，第二次对照恢复后切英雄并由新角色完成第三段移动。
StateSyncLobbyRounds 在同一对客户端中返回大厅并恢复进行中的房间，每轮独立验收移动和施法，换英雄仅在最后一轮执行。
StateSyncReplacementHeroId 指定换人验收的目标英雄，默认保留 3007；两端必须观测到同一权威绑定。
RequireMovementRebase 额外要求移动端至少一次非零移动跨 Tick 重演；默认只记录覆盖情况，同 Tick 或停止重演不计入。
IsolateRepeatedCandidateValidation 仅用于本地 v4 移动实验，保留首个候选完整校验；后续配置引用与触发计划重复校验开销待处理，实验不能替代完整验收。
TraceStateSyncDispatch 在本地移动验收中单独记录时钟响应派发区间到两端的 .rtt.jsonl，不改变校验策略。
ExperimentPausedHolds 仅用于本地状态同步移动对照，记录两端同向暂停恢复的实际发布次数。
ExperimentStartLast 只在本地移动验收中将纯起步后置到当前追帧末步，停止与技能保持原序。
RequireStartLast 要求开启 ExperimentStartLast 且操控端实际后置至少一次起步；默认未命中只警告。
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
    [switch]$StateSyncMoveCast,
    [ValidateRange(1, 8)][int]$StateSyncLobbyRounds = 1,
    [switch]$StateSyncReplaceHero,
    [ValidateRange(1, 2147483647)]
    [int]$StateSyncReplacementHeroId = 3007,
    [ValidateSet('pipeline-only', 'buff-only', 'pipeline-buff', 'pipeline-buff-motion')]
    [string]$StateSyncRecipe = 'pipeline-buff-motion',
    [ValidateSet('owner', 'member')]
    [string]$StateSyncCaster = 'owner',
    [string]$NetworkControlPath,
    [string]$LocalStateSyncServerAssembly,
    [int]$SiloPort = 42111,
    [int]$OrleansGatewayPort = 42112,
    [switch]$EnableConfirmedAuthorityWorld,
    [switch]$CompareWorlds,
    [switch]$FrameSyncEvidence,
    [switch]$RequireDelayRecovery,
    [switch]$DelaySweep,
    [ValidateSet('both', 'owner', 'member')]
    [string]$NetworkControlRole = 'both',
    [switch]$IsolateRepeatedCandidateValidation,
    [switch]$RequireMovementRebase,
    [switch]$ExperimentPausedHolds,
    [switch]$ExperimentStartLast,
    [switch]$TraceStateSyncDispatch,
    [switch]$RequireStartLast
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
if ($StateSyncReplaceHero -and !$StateSyncMoveCast) { throw 'StateSyncReplaceHero requires StateSyncMoveCast.' }
if ($StateSyncLobbyRounds -gt 1 -and (!$StateSyncMoveCast -or !$LocalStateSyncServerAssembly -or $DelaySweep)) {
    throw 'Lobby re-entry requires local StateSyncMoveCast without DelaySweep.'
}
if ($PSBoundParameters.ContainsKey('StateSyncReplacementHeroId') -and !$StateSyncReplaceHero) {
    throw 'StateSyncReplacementHeroId requires StateSyncReplaceHero.'
}
if ($StateSyncMoveCast -and (!$StateSyncPrediction -or !$CompareWorlds -or $StateSyncMovement -or
    $StateSyncRecipe -ne 'pipeline-buff-motion' -or !$LocalStateSyncServerAssembly)) {
    throw 'StateSyncMoveCast requires local v4 pipeline-buff-motion, StateSyncPrediction and CompareWorlds, without movement-only mode.'
}
if ($DelaySweep) {
    if ($NetworkControlPath -or ($StateSyncPrediction -and !$StateSyncMoveCast)) {
        throw 'DelaySweep requires automatic control and either FrameSync or StateSyncMoveCast.'
    }
    $RequireDelayRecovery = $true
}
if ($RequireDelayRecovery -and (!$CompareWorlds -or $NetworkControlRole -eq 'both' -or
    ($StateSyncPrediction -and ((!$StateSyncMovement -and !$DelaySweep) -or $StateSyncCaster -ne $NetworkControlRole)))) {
    throw 'RequireDelayRecovery needs comparison and single-client network control on a moving client.'
}
if ($RequireMovementRebase -and -not $StateSyncMovement) { throw 'RequireMovementRebase requires StateSyncMovement.' }
if ($RequireStartLast -and -not $ExperimentStartLast) { throw 'RequireStartLast requires ExperimentStartLast.' }
if (($IsolateRepeatedCandidateValidation -or $TraceStateSyncDispatch -or $ExperimentPausedHolds -or $ExperimentStartLast) -and (-not $StateSyncMovement -or
    [string]::IsNullOrWhiteSpace($LocalStateSyncServerAssembly) -or $GatewayHost -notin @('127.0.0.1', 'localhost'))) {
    throw 'Prediction experiments and dispatch tracing require local StateSync movement with a loopback scenario server.'
}
if ($CompareWorlds -and -not $StateSyncPrediction -and ($SyncTemplateId -ne 'moba-settled-frame-sync-v2' -or $EnableConfirmedAuthorityWorld -or $SummonRejection)) { throw 'Comparison requires StateSync or a settled V2 movement probe without the legacy confirmed world.' }
if ($FrameSyncEvidence -and (!$CompareWorlds -or $StateSyncPrediction -or $ColdRestart -or $GatewayHost -notin @('127.0.0.1', 'localhost'))) { throw 'FrameSyncEvidence requires loopback settled V2 CompareWorlds and single-scope hot resume.' }
if ($NetworkControlRole -ne 'both' -and (-not ($StateSyncPrediction -or $CompareWorlds) -or (!$NetworkControlPath -and !$DelaySweep))) { throw 'Scoped control requires StateSyncPrediction or CompareWorlds and NetworkControlPath or DelaySweep.' }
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
        $(if (-not $StateSyncPrediction -and -not $CompareWorlds) { '-nographics' }),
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
        '-mobaHeadlessStateSyncMoveCast', $StateSyncMoveCast.IsPresent.ToString(),
        '-mobaHeadlessStateSyncLobbyRounds', $StateSyncLobbyRounds,
        '-mobaHeadlessStateSyncReplaceHero', $StateSyncReplaceHero.IsPresent.ToString(),
        '-mobaHeadlessStateSyncReplacementHeroId', $StateSyncReplacementHeroId.ToString([Globalization.CultureInfo]::InvariantCulture),
        '-mobaHeadlessIsolateRepeatedCandidateValidation', $IsolateRepeatedCandidateValidation.IsPresent.ToString(),
        '-mobaHeadlessTraceStateSyncDispatch', $TraceStateSyncDispatch.IsPresent.ToString(),
        '-mobaHeadlessExperimentPausedHolds', $ExperimentPausedHolds.IsPresent.ToString(),
        '-mobaHeadlessExperimentStartLast', $ExperimentStartLast.IsPresent.ToString(),
        '-mobaHeadlessEnableConfirmedAuthorityWorld', $(if ($EnableConfirmedAuthorityWorld) { '1' } else { '0' }),
        '-mobaHeadlessCompareWorlds', $(if ($CompareWorlds) { '1' } else { '0' }),
        '-mobaHeadlessFrameSyncEvidence', $(if ($FrameSyncEvidence) { '1' } else { '0' }),
        '-gatewayHost', $GatewayHost,
        '-gatewayPort', $GatewayPort,
        '-gatewayRegion', $GatewayRegion,
        '-gatewayServerId', $GatewayServerId,
        '-logFile', $LogPath
    )
    if ($NetworkControlPath -and $NetworkControlRole -in @('both', $Role)) { $arguments += @('-mobaHeadlessNetworkControl', [System.IO.Path]::GetFullPath($NetworkControlPath)) }
    if ($DelaySweep -and $Role -eq $NetworkControlRole) { $arguments += @('-mobaHeadlessDelaySweep', '1') }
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
    $displacementEpsilon = 0.0001
    $groups = [ordered]@{}
    foreach ($name in 'bothMoved', 'predictionOnly', 'authorityOnly', 'neitherMoved') {
        $groups[$name] = [ordered]@{ ticks = 0; replayTicks = 0; maxSameTickError = $null }
    }
    $stopMatches = [System.Collections.Generic.List[object]]::new()
    $matched = $matchedReplay = $stableTicks = $predictionTicks = $clockOnlySamples = 0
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
        $ahead = $Caster -and $sample.predictedTick -gt $sample.tick
        if ($ahead -and !$sample.predicted) { $clockOnlySamples++ }
        $previousReplayTick = $sample.tick
        foreach ($pose in $sample.replayPoses) {
            if (!$ahead -or !$sample.predicted -or $pose.tick -le $previousReplayTick -or $pose.tick -ge $sample.predictedTick -or
                $null -eq $pose.x -or $null -eq $pose.z -or [double]::IsNaN($pose.x) -or [double]::IsInfinity($pose.x) -or
                [double]::IsNaN($pose.z) -or [double]::IsInfinity($pose.z)) { throw 'Invalid published movement replay pose.' }
            $previousReplayTick = $pose.tick
            if (!$predictions.ContainsKey($pose.tick)) {
                $predictions[$pose.tick] = @{ x = $pose.x; z = $pose.z; replay = $true; origin = $sample }
                $predictionTicks++
            }
        }
        if ($ahead -and $sample.predicted -and !$predictions.ContainsKey($sample.predictedTick)) {
            $predictions[$sample.predictedTick] = @{ x = $sample.predictedX; z = $sample.predictedZ; replay = $false; origin = $sample }
            $predictionTicks++
        }
        if ($predictions.ContainsKey($sample.tick)) {
            $prior = $predictions[$sample.tick]
            $predictions.Remove($sample.tick)
            $matched++
            if ($prior.replay) { $matchedReplay++ }
            $errorDistance = [Math]::Sqrt([Math]::Pow($prior.x - $sample.x, 2) + [Math]::Pow($prior.z - $sample.z, 2))
            $maxError = [Math]::Max($maxError, $errorDistance)
            $origin = $prior.origin
            $predictedDistance = [Math]::Sqrt([Math]::Pow($prior.x - $origin.x, 2) + [Math]::Pow($prior.z - $origin.z, 2))
            $authorityDistance = [Math]::Sqrt([Math]::Pow($sample.x - $origin.x, 2) + [Math]::Pow($sample.z - $origin.z, 2))
            $category = if ($predictedDistance -gt $displacementEpsilon) {
                if ($authorityDistance -gt $displacementEpsilon) { 'bothMoved' } else { 'predictionOnly' }
            } elseif ($authorityDistance -gt $displacementEpsilon) { 'authorityOnly' } else { 'neitherMoved' }
            $group = $groups[$category]
            $group.ticks++
            if ($prior.replay) { $group.replayTicks++ }
            if ($group.ticks -eq 1 -or $errorDistance -gt $group.maxSameTickError) { $group.maxSameTickError = $errorDistance }
            if ($origin.stopFrame -gt 0 -and $origin.frame -gt $origin.stopFrame -and $origin.moving -eq $false -and $category -ne 'neitherMoved') {
                $stopMatches.Add([ordered]@{ stopFrame = $origin.stopFrame; originFrame = $origin.frame; baselineTick = $origin.tick
                    tick = $sample.tick; replay = $prior.replay; category = $category; error = $errorDistance
                    predictedDisplacement = $predictedDistance; authorityDisplacement = $authorityDistance })
            }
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
        predictionTicks = $predictionTicks; clockOnlySamples = $clockOnlySamples
        matchedHeadTicks = $matched - $matchedReplay; matchedReplayTicks = $matchedReplay
        displacement = [ordered]@{ epsilon = $displacementEpsilon; groups = $groups; afterHudStop = $stopMatches.ToArray() }
        matchedPredictionTicks = $matched; maxSameTickError = $(if ($matched) { $maxError }); lastTick = $last.tick
    }
}

function Assert-StateSyncMoveStops {
    param($Mover)
    if (!$mover.moveCast -or @($mover.moveStops).Count -ne 3 -or $mover.PendingCount -ne 0 -or
        $mover.LastInputSequence -ne $mover.TerminalThrough) { throw 'Incomplete move/cast/return sequence.' }
    $previousStop = 0
    foreach ($stop in $mover.moveStops) {
        if ($stop.startTick -le $previousStop -or $stop.stopTick -le $stop.startTick -or
            $stop.signedDistance -le 0.01 -or $stop.stopSequence -le $stop.moveSequence) { throw 'Missing confirmed HUD movement.' }
        $previousStop = $stop.stopTick
    }
}

function Assert-StateSyncRemoteCasts {
    param($OwnerEvidence, $MemberEvidence)
    $observer = if ($StateSyncCaster -eq 'owner') { $memberEvidence } else { $ownerEvidence }
    $remote = $observer.remoteObservation
    $casterEvidence = if ($StateSyncCaster -eq 'owner') { $ownerEvidence } else { $memberEvidence }
    if (!$remote -or $observer.caster -or !$casterEvidence.caster -or $casterEvidence.casts -ne 2 -or
        @($remote.cycles).Count -ne $casterEvidence.casts) {
        throw ('Expected one remote Buff cycle per cast: ' + ($remote | ConvertTo-Json -Depth 4 -Compress))
    }
    $previousPair = 0
    foreach ($cycle in $remote.cycles) {
        if ($cycle.firstHudTick -le $previousPair -or $cycle.firstFallbackTick -lt $cycle.firstHudTick -or
            $cycle.firstFallbackTick -gt $cycle.firstExpiryTick -or $cycle.firstExpiryTick -le $cycle.firstHudTick -or
            $cycle.firstPredictionAfterExpiryTick -le $cycle.firstExpiryTick -or
            $cycle.firstTintedPairAfterExpiryTick -lt $cycle.firstPredictionAfterExpiryTick -or
            $cycle.firstTintedPairAfterExpiryTick -gt $remote.lastAuthorityTick -or
            $cycle.predictionFrame -le 0 -or $cycle.tintedFrame -lt $cycle.predictionFrame) {
            throw ('Missing independent StateSync prediction or tinted pair after Buff expiry: ' + ($cycle | ConvertTo-Json -Compress))
        }
        $previousPair = $cycle.firstTintedPairAfterExpiryTick
    }
}

function Assert-StateSyncLobbyRounds {
    param($FinalOwner, $FinalMember)
    $generations = [System.Collections.Generic.HashSet[guid]]::new()
    for ($round = 1; $round -le $StateSyncLobbyRounds; $round++) {
        $final = $round -eq $StateSyncLobbyRounds
        $suffix = if ($final) { '' } else { ".round-$round" }
        $pair = @{}
        foreach ($role in 'owner','member') {
            $path = if ($role -eq 'owner') { $ownerResultPath + $suffix } else { $memberResultPath + $suffix }
            $sample = if (!$final) { Get-Content -LiteralPath "$path.state-sync.json" -Encoding UTF8 -Raw -ErrorAction Stop | ConvertFrom-Json }
                      elseif ($role -eq 'owner') { $FinalOwner } else { $FinalMember }
            $generation = [guid]::Empty
            if ($sample.success -ne $true -or ![guid]::TryParse($sample.inputGeneration, [ref]$generation) -or
                $generation -eq [guid]::Empty -or !$generations.Add($generation)) {
                throw "Round $round ${role}: failed probe or missing/reused input generation."
            }
            if (!$final) {
                $actor = if ($role -eq 'owner') { $ownerActorAtStart } else { $memberActorAtStart }
                Assert-ComparisonEvidence $sample "$role round $round" $actor $path
                if ($sample.replacement.actor -gt 0) { throw "Round $round ${role}: premature hero replacement." }
            }
            if ($env:ABILITYKIT_MOBA_HUD_SMOKE -eq '1') {
                $hud = Get-Content -LiteralPath "$path.hud.json" -Encoding UTF8 -Raw -ErrorAction Stop | ConvertFrom-Json
                if ($hud.latency -notmatch '\d+\s*ms' -or $hud.disabledConfirmed -le 0 -or
                    $hud.confirmed -lt $hud.disabledConfirmed -or $hud.predicted -le $hud.confirmed) {
                    throw "Round $round ${role}: missing latency or prediction toggle recovery."
                }
            }
            $pair[$role] = $sample
        }
        if (!$final) {
            try {
                Assert-StateSyncMoveStops $pair[$StateSyncCaster]
                Assert-StateSyncRemoteCasts $pair.owner $pair.member
            } catch { throw "Round ${round}: $_" }
        }
        [ordered]@{ round = $round; ownerGeneration = $pair.owner.inputGeneration; memberGeneration = $pair.member.inputGeneration
            casts = $pair[$StateSyncCaster].casts; terminalThrough = $pair[$StateSyncCaster].TerminalThrough }
    }
}

function Assert-ComparisonEvidence {
    param($Sample, [string]$Role, [int]$ActorId, [string]$ResultPath)
    if ($ActorId -le 0 -or $Sample.comparisonActor -ne $ActorId -or $Sample.comparisonSamples -lt 1 -or
        $Sample.comparisonTintVerified -isnot [bool] -or !$Sample.comparisonTintVerified) {
        throw "Missing paired models or incorrect confirmed tint for $Role actor $ActorId."
    }
    if (!$RequireDelayRecovery -or $Role -ne $NetworkControlRole) { return }
    $receipts = @(Get-Content -LiteralPath "$ResultPath.network.jsonl" -Encoding UTF8 | ConvertFrom-Json)
    $last = $receipts[-1]
    if ($DelaySweep) {
        $phases = @(Get-Content -LiteralPath "$ResultPath.sweep.jsonl" -Encoding UTF8 | ConvertFrom-Json)
        $expected = @(0, 90, 180, 0)
        if ($phases.Count -ne 4 -or $receipts.Count -ne 4) { throw "Incomplete delay sweep for $Role." }
        $movingActor = if ($StateSyncMoveCast) { $Sample.moveStops[0].actorId } else { $ActorId }
        $previous = 0
        for ($index = 0; $index -lt 4; $index++) {
            $receipt = $receipts[$index]
            $phase = $phases[$index]
            if ($receipt.Revision -ne ($index + 1) -or $receipt.ReceiveLatencyMs -ne $expected[$index] -or
                !$receipt.IsEnabled -or $receipt.ConnectionId -ne $last.ConnectionId -or $receipt.AttachmentVersion -ne $last.AttachmentVersion -or
                $receipt.SendLatencyMs -ne 0 -or $receipt.JitterMs -ne 0 -or $receipt.Seed -ne 41 -or
                $phase.Revision -ne $receipt.Revision -or $phase.Latency -ne $expected[$index] -or $phase.actor -ne $movingActor -or
                $phase.samples -lt 3 -or $phase.firstConfirmed -le $previous -or $phase.lastConfirmed -lt ($phase.firstConfirmed + 2) -or
                ($phase.Latency -gt 0 -and ($phase.lead -lt 1 -or $phase.maxDistance -le 0.02))) {
                throw "Invalid delay sweep evidence for $Role at phase $index."
            }
            $previous = $phase.lastConfirmed
        }
        if ($StateSyncMoveCast) {
            foreach ($stop in $Sample.moveStops) {
                if ($stop.stableSamples -lt 3 -or $stop.revision -ne '4' -or $stop.stopTick -le $previous -or
                    $stop.error -gt 0.02) { throw 'Missing stable post-release move/cast stop.' }
            }
        } elseif ($Sample.stoppedConfirmed -le $previous) { throw 'Stop did not follow delay release.' }
    }
    $delayed = @($receipts | Where-Object { $_.ReceiveLatencyMs -gt 0 -and $_.SendLatencyMs -eq 0 -and
        $_.IsEnabled -eq $true -and $_.Revision -lt $last.Revision -and $_.ConnectionId -eq $last.ConnectionId -and
        $_.AttachmentVersion -eq $last.AttachmentVersion })
    if (!$delayed.Count -or !$last.ConnectionId -or !$last.IsEnabled -or $last.ReceiveLatencyMs -ne 0 -or
        $last.SendLatencyMs -ne 0 -or $last.JitterMs -ne 0 -or [string]$last.Revision -ne $Sample.networkRevision -or
        $Sample.stoppedRevision -ne $Sample.networkRevision -or $Sample.stoppedActor -ne $ActorId -or
        $Sample.stoppedConfirmed -lt 1 -or $Sample.stoppedSamples -lt 3 -or
        $Sample.stoppedDistance -isnot [ValueType] -or $Sample.stoppedDistance -is [bool] -or
        !([double]$Sample.stoppedDistance -ge 0 -and [double]$Sample.stoppedDistance -le 0.02)) {
        throw "Missing receive-delay release or stable post-ack comparison on $Role."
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

function Get-MovementStartPlacementCoverage {
    param($Mover, $LeadShadow, [bool]$Required)

    $observed = $Mover.startLastEnabled -and $Mover.deferredMoveStarts -gt 0 -and $Mover.startPrefixTicks -gt 0
    $pairs = @($LeadShadow.clockPairs | Where-Object { $null -ne $_ })
    $leadLimited = @($pairs | Where-Object { $_.move.clockReason -eq 'LeadLimit' })
    return [ordered]@{ enabled = $Mover.startLastEnabled; required = $Required; observed = $observed
        deferredMoveStarts = $Mover.deferredMoveStarts; startPrefixTicks = $Mover.startPrefixTicks
        linkedMoveStopPairs = $pairs.Count; leadLimitedMovesInPairs = $leadLimited.Count }
}

function Get-MovementRebaseCoverage {
    param($Mover, [bool]$Required)

    $moves = $Mover.rebasedMoves
    if ($moves -isnot [int] -and $moves -isnot [long] -or $moves -lt 0) { throw 'Invalid movement rebase count.' }
    return [ordered]@{ required = $Required; observed = $moves -gt 0; rebasedMoves = $moves; rebasedStops = $Mover.rebasedStops }
}

function Compare-StateSyncTickWindow {
    param($Sample, [hashtable]$AuthorityByTick)

    $steps = @($Sample.replaySteps)
    $result = [ordered]@{ snapshot = $Sample.snapshot; baselineTick = $Sample.baselineTick; targetTick = $Sample.targetTick
        status = 'NotComparable'; reason = $null; ticks = $steps.Count; matchedTicks = 0; comparedTicks = 0
        firstDifferentTick = $null; firstUncomparableTick = $null; firstDifference = $null; firstUncomparableEvidence = $null }
    if (!$Sample.published -or !$Sample.baselineImport.expected -or $null -eq $Sample.replaySteps) {
        $result.reason = 'MissingPublishedEvidence'; return $result
    }
    if ($steps.Count -eq 0) { $result.status = 'NotRequired'; return $result }
    if ($Sample.baselineImport.status -ne 'Matched') {
        $result.reason = 'UnverifiedBaselineImport'; return $result
    }
    if ($Sample.ledger.status -eq 'Different' -or $steps.Count -ne ($Sample.targetTick - $Sample.baselineTick) -or
        $null -eq $Sample.terminalThrough -or !$Sample.worldIdKey -or !$Sample.InputGeneration) {
        $result.reason = 'IncompleteReplayEvidence'; return $result
    }
    $through = [long]$Sample.terminalThrough
    $baseline = $AuthorityByTick[[int]$Sample.baselineTick]
    $scope = @($baseline.Players | Where-Object { $_.PlayerId -eq $Sample.PlayerId -and $_.ActorId -eq $Sample.ActorId -and
        $_.EntityVersion -eq $Sample.EntityVersion -and $_.InputGeneration -eq $Sample.InputGeneration })
    if (!$baseline -or !$baseline.Complete -or $baseline.WorldId -cne $Sample.worldIdKey -or $scope.Count -ne 1 -or
        $null -eq $scope[0].TerminalThrough -or $scope[0].TerminalThrough -ne $through -or
        $Sample.baselineImport.expected.Tick -ne $Sample.baselineTick) {
        $result.reason = 'MissingScopedBaseline'; $result.firstUncomparableTick = $Sample.baselineTick; return $result
    }
    if ($null -eq $scope[0].X -or $null -eq $scope[0].Z -or $null -eq $Sample.baselineImport.expected.X -or
        $null -eq $Sample.baselineImport.expected.Z -or
        [single]$scope[0].X -ne [single]$Sample.baselineImport.expected.X -or
        [single]$scope[0].Z -ne [single]$Sample.baselineImport.expected.Z) {
        $result.reason = 'AuthorityBaselineDifferent'; $result.firstUncomparableTick = $Sample.baselineTick; return $result
    }
    $tick = [int]$Sample.baselineTick
    foreach ($step in $steps) {
        $tick++
        $authority = $AuthorityByTick[$tick]
        $player = @($authority.Players | Where-Object { $_.PlayerId -eq $Sample.PlayerId -and $_.ActorId -eq $Sample.ActorId -and
            $_.EntityVersion -eq $Sample.EntityVersion -and $_.InputGeneration -eq $Sample.InputGeneration })
        if (!$authority -or !$authority.Complete -or $authority.WorldId -cne $Sample.worldIdKey -or $player.Count -ne 1) {
            $result.reason = 'MissingScopedTick'; break
        }
        if ($step.tick -ne $tick -or $step.observationTick -ne $tick -or $step.rejection -or
            $null -eq $step.commands -or $null -eq $authority.Inputs -or
            $null -eq $step.x -or $null -eq $step.z -or $null -eq $player[0].X -or $null -eq $player[0].Z) {
            $result.reason = 'IncompleteReplayStep'; break
        }
        $commands = @($step.commands)
        $executed = @($authority.Inputs)
        if ($commands.Count -ne $executed.Count) { $result.reason = 'InputTimelineMismatch'; break }
        for ($index = 0; $index -lt $commands.Count; $index++) {
            $command = $commands[$index]; $input = $executed[$index]
            if (!$command.isMove -or !$input.IsMove -or $input.Disposition -cne 'Executed' -or
                $input.PlayerId -ne $Sample.PlayerId -or $input.ActorId -ne $Sample.ActorId -or
                $input.EntityVersion -ne $Sample.EntityVersion -or $command.EntityVersion -ne $Sample.EntityVersion -or
                $input.InputGeneration -ne $Sample.InputGeneration -or $input.Sequence -ne $command.Sequence -or
                $command.Sequence -ne ($through + 1) -or $command.originalTick -le 0 -or $command.originalTick -gt $tick) {
                $result.reason = 'InputTimelineMismatch'; break
            }
            $through++
        }
        if ($result.reason) { break }
        if ($null -eq $player[0].TerminalThrough -or $player[0].TerminalThrough -ne $through) { $result.reason = 'TerminalWatermarkMismatch'; break }
        $result.comparedTicks++
        if ([single]$player[0].X -eq [single]$step.x -and [single]$player[0].Z -eq [single]$step.z) {
            $result.matchedTicks++
        } elseif ($null -eq $result.firstDifferentTick) {
            $result.firstDifferentTick = $tick
            $result.firstDifference = [ordered]@{ expected = @{ x = $player[0].X; z = $player[0].Z }
                actual = @{ x = $step.x; z = $step.z } }
        }
    }
    if ($result.reason) {
        $result.firstUncomparableTick = $tick
        $result.firstUncomparableEvidence = [ordered]@{ replayTick = $step.tick; observationTick = $step.observationTick
            authorityPresent = $null -ne $authority; authorityComplete = $authority.Complete
            replayCommands = $step.commands; authorityInputs = $authority.Inputs
            verifiedTerminalThrough = $through; authorityTerminalThrough = $(if ($player.Count -eq 1) { $player[0].TerminalThrough }) }
    }
    if ($null -ne $result.firstDifferentTick) { $result.status = 'Different' }
    elseif ($result.comparedTicks -eq $steps.Count) { $result.status = 'Matched' }
    return $result
}

function Measure-StateSyncTickReference {
    param([string]$MoverPath, [string]$ServerRoot, [string]$BattleId)

    $path = "$MoverPath.recovery-diagnostic.jsonl"
    $report = [ordered]@{ projection = 'InputAlignedAuthorityPositionXZ'; causalReplayVerified = $false
        reason = 'ExternalStateAndInputValuesNotIndependentlyProven'; authorityRows = 0; windows = @()
        replayTicks = 0; comparedTicks = 0; matchedTicks = 0 }
    if (!(Test-Path -LiteralPath $path)) { return $report }
    $worlds = @{}
    foreach ($file in @(Get-ChildItem -LiteralPath $ServerRoot -Filter 'statesync-ticks-*.jsonl' -File -ErrorAction SilentlyContinue)) {
        foreach ($line in (Get-Content -LiteralPath $file.FullName -Encoding UTF8)) {
            try { $row = $line | ConvertFrom-Json -ErrorAction Stop } catch { continue }
            if ($row.BattleId -cne $BattleId -or !$row.WorldId -or $row.Tick -lt 0) { continue }
            if (!$worlds.ContainsKey([string]$row.WorldId)) { $worlds[[string]$row.WorldId] = @{} }
            $byTick = $worlds[[string]$row.WorldId]
            $key = [int]$row.Tick
            if ($byTick.ContainsKey($key)) { $byTick[$key] = $null } else { $byTick[$key] = $row }
            $report.authorityRows++
        }
    }
    foreach ($sample in (Get-Content -LiteralPath $path -Encoding UTF8 | ConvertFrom-Json)) {
        if (!$sample.published -or !$sample.replaySteps -or !$sample.worldIdKey) { continue }
        $byTick = $worlds[[string]$sample.worldIdKey]
        if ($null -eq $byTick) { $byTick = @{} }
        $window = Compare-StateSyncTickWindow $sample $byTick
        if ($window.reason -eq 'InputTimelineMismatch' -and $window.firstUncomparableEvidence.replayCommands) {
            $window.firstUncomparableEvidence['authorityCommandFacts'] = @(
                foreach ($command in $window.firstUncomparableEvidence.replayCommands) {
                    foreach ($row in $byTick.Values) {
                        if (!$row -or !$row.Complete) { continue }
                        foreach ($input in $row.Inputs) {
                            if ($input.PlayerId -eq $sample.PlayerId -and $input.ActorId -eq $sample.ActorId -and
                                $input.EntityVersion -eq $sample.EntityVersion -and $input.InputGeneration -eq $sample.InputGeneration -and
                                $input.Sequence -eq $command.Sequence) {
                                [ordered]@{ sequence = $input.Sequence; tick = $row.Tick; disposition = $input.Disposition }
                            }
                        }
                    }
                }
            )
        }
        $report.windows += $window
        $report.replayTicks += $window.ticks
        $report.comparedTicks += $window.comparedTicks
        $report.matchedTicks += $window.matchedTicks
    }
    return $report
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

function Get-MovementIntervalOverlapMs {
    param($Intervals, [double]$StartMs, [double]$EndMs)

    $overlap = 0.0
    foreach ($interval in $Intervals) {
        if ($interval.start -ge $EndMs) { break }
        if ($interval.end -le $StartMs) { continue }
        $overlap += [Math]::Min($interval.end, $EndMs) - [Math]::Max($interval.start, $StartMs)
    }
    return $overlap
}

function Measure-MovementSystemServices {
    param($Install, $System, $Services, $Scale)

    if (!$System -or !$Services -or $Install.startedTicks -le 0) { return $null }
    $cursor = $Install.startedTicks
    $start = $end = $null
    foreach ($segment in $Install.segments) {
        if ($null -eq $segment.ticks -or $segment.ticks -lt 0) { return $null }
        if ($segment.kind -eq 'system' -and $segment.name -eq $System.name) {
            if ($null -ne $start) { return $null }
            $start = $cursor
            $end = $cursor + $segment.ticks
        }
        $cursor += $segment.ticks
    }
    if ($cursor -ne $Install.completedTicks -or $null -eq $start) { return $null }
    $covered = 0L
    $cursor = $start
    $factories = foreach ($sample in ($Services | Sort-Object startedTicks,completedTicks)) {
        if (!$sample.service -or $sample.startedTicks -le 0 -or $sample.completedTicks -lt $sample.startedTicks) { return $null }
        if ($sample.completedTicks -le $start -or $sample.startedTicks -ge $end) { continue }
        if ($sample.startedTicks -lt $start -or $sample.completedTicks -gt $end -or $sample.succeeded -ne $true) { return $null }
        if ($sample.completedTicks -gt $cursor) {
            $covered += $sample.completedTicks - [Math]::Max([long]$cursor, [long]$sample.startedTicks)
            $cursor = $sample.completedTicks
        }
        [ordered]@{ service = $sample.service; inclusiveMs = ($sample.completedTicks - $sample.startedTicks) * $Scale }
    }
    if (!$factories) { return $null }
    return [ordered]@{ coveredMs = $covered * $Scale; untracedMs = ($end - $start - $covered) * $Scale; factories = @($factories) }
}

function Measure-MovementCandidateReuse {
    param($Build, $Services, $Scale)

    if (!$Build.initialized -or $Scale -le 0 -or !$Services) { return $null }
    $factories = @{}
    foreach ($sample in $Services) {
        if ($sample.service -notin 'MobaConfigDatabase','TriggerPlanJsonDatabase') { continue }
        if ($factories.ContainsKey($sample.service) -or $sample.succeeded -ne $true -or
            $sample.startedTicks -lt $Build.startedTicks -or $sample.completedTicks -gt $Build.completedTicks -or
            $sample.completedTicks -lt $sample.startedTicks) { return $null }
        $factories[$sample.service] = ($sample.completedTicks - $sample.startedTicks) * $Scale
    }
    if ($factories.Count -ne 2) { return $null }
    return [ordered]@{
        config = [ordered]@{ factoryMs = $factories.MobaConfigDatabase; descriptionHits = $Build.descriptionHits
            valueHits = $Build.configValueHits; fallbacks = $Build.descriptionFallbacks; retained = $Build.retainedDescriptions
            verificationMs = $Build.configVerificationMs; loadMs = $Build.configLoadMs; materializeMs = $Build.configMaterializeMs
            decodeMs = $Build.configDecodeMs; freezeMs = $Build.configFreezeMs; retainedPayloadBytes = $Build.configRetainedPayloadBytes }
        trigger = [ordered]@{ factoryMs = $factories.TriggerPlanJsonDatabase; documentHits = $Build.triggerDocumentHits
            parsedHits = $Build.triggerParsedHits; sourceMs = $Build.triggerSourceMs; assemblyMs = $Build.triggerAssemblyMs
            decodeMs = $Build.triggerDecodeMs; copyMs = $Build.triggerCopyMs; expandMs = $Build.triggerExpandMs
            convertMs = $Build.triggerConvertMs; retainedPayloadBytes = $Build.triggerRetainedPayloadBytes }
    }
}

function Measure-MovementCandidateLifetime {
    param([string]$ClientPath, $Creations, $Frequency, $Samples)

    if (!(Test-Path -LiteralPath "$ClientPath.takes.jsonl") -or !(Test-Path -LiteralPath "$ClientPath.usage.jsonl")) { return $null }
    $takes = @{}
    $snapshots = @{}
    foreach ($take in (Get-Content -LiteralPath "$ClientPath.takes.jsonl" -Encoding UTF8 | ConvertFrom-Json)) {
        $key = [string]$take.snapshot
        if (!$take.name -or !$key -or $takes.ContainsKey($take.name) -or $snapshots.ContainsKey($key) -or
            $take.stopwatchFrequency -ne $Frequency -or $take.startedTicks -le 0 -or $take.completedTicks -lt $take.startedTicks) { return $null }
        $takes[$take.name] = $take
        $snapshots[$key] = [System.Collections.Generic.List[object]]::new()
    }
    foreach ($eventRow in (Get-Content -LiteralPath "$ClientPath.usage.jsonl" -Encoding UTF8 | ConvertFrom-Json)) {
        $key = [string]$eventRow.Snapshot
        if ($snapshots.ContainsKey($key)) { $snapshots[$key].Add($eventRow) }
    }
    $servicesByWorld = @{}
    if (Test-Path -LiteralPath "$ClientPath.services.jsonl") {
        foreach ($sample in (Get-Content -LiteralPath "$ClientPath.services.jsonl" -Encoding UTF8 | ConvertFrom-Json)) {
            if ($sample.world) { $servicesByWorld[$sample.world] += @($sample) }
        }
    }
    $installs = @{}
    if (Test-Path -LiteralPath "$ClientPath.install.jsonl") {
        foreach ($install in (Get-Content -LiteralPath "$ClientPath.install.jsonl" -Encoding UTF8 | ConvertFrom-Json)) {
            if (!$install.world -or $installs.ContainsKey($install.world)) { return $null }
            $installs[$install.world] = $install
        }
    }
    $scale = 1000.0 / $Frequency
    $seen = @{}
    $rows = foreach ($build in $Creations) {
        if (!$build.name -or $seen.ContainsKey($build.name)) { return $null }
        $seen[$build.name] = $true
        $take = $takes[$build.name]
        $events = $snapshots[[string]$take.snapshot]
        $published = @($events | Where-Object Kind -eq 'Published')
        $retired = @($events | Where-Object Kind -eq 'Retired')
        if ($take -and (!$build.initialized -or $build.completedTicks -gt $take.completedTicks -or
            ($take.prewarmed -and $build.completedTicks -gt $take.startedTicks) -or
            (!$take.prewarmed -and $build.startedTicks -lt $take.startedTicks))) { return $null }
        if ($published.Count -gt 1 -or $retired.Count -gt 1 -or
            ($published.Count -and $published[0].Timestamp -lt $take.completedTicks) -or
            ($retired.Count -and (!$published.Count -or $retired[0].Timestamp -lt $published[0].Timestamp))) { return $null }
        $startMs = $build.startedTicks * $scale
        $endMs = $build.completedTicks * $scale
        $validationMs = $null
        $validators = foreach ($detail in $installs[$build.name].details) {
            if ($detail.kind -eq 'plan' -and $detail.name -eq 'validation' -and
                $detail.startedTicks -ge $build.startedTicks -and $detail.completedTicks -le $build.completedTicks -and
                $detail.completedTicks -ge $detail.startedTicks) {
                $validationMs = ($detail.completedTicks - $detail.startedTicks) * $scale
            }
            if ($detail.kind -ne 'validator') { continue }
            if ($detail.startedTicks -lt $build.startedTicks -or $detail.completedTicks -gt $build.completedTicks -or
                $detail.completedTicks -lt $detail.startedTicks) { return $null }
            [pscustomobject]@{ name = $detail.name; ms = ($detail.completedTicks - $detail.startedTicks) * $scale }
        }
        $segments = foreach ($segment in $installs[$build.name].segments) {
            if ($segment.kind -notin 'system','stage' -or !$segment.name -or $null -eq $segment.ticks -or $segment.ticks -lt 0) { continue }
            [pscustomobject]@{ kind = $segment.kind; name = $segment.name; ms = $segment.ticks * $scale }
        }
        $slowestSystem = $segments | Where-Object kind -eq 'system' | Sort-Object ms -Descending | Select-Object -First 1
        $overlaps = foreach ($sample in $Samples) {
            foreach ($direction in 'send','receive') {
                $window = $sample[$direction]
                $ms = [Math]::Min($endMs, $window.dispatchedMs) - [Math]::Max($startMs, $window.dueMs)
                if ($ms -gt 0) { [ordered]@{ sample = $sample.sample; direction = $direction; ms = $ms } }
            }
        }
        [pscustomobject]@{
            name = $build.name; initialized = $build.initialized; isolated = $build.isolate; totalMs = $build.totalMs
            installerMs = $build.throughInstallerMs; configLoadMs = $build.configLoadMs; triggerAssemblyMs = $build.triggerAssemblyMs
            triggerParsedHits = $build.triggerParsedHits; triggerSourceMs = $build.triggerSourceMs
            triggerDecodeMs = $build.triggerDecodeMs; triggerCopyMs = $build.triggerCopyMs
            triggerExpandMs = $build.triggerExpandMs; triggerConvertMs = $build.triggerConvertMs
            validationPlanMs = $validationMs
            slowestSystem = $slowestSystem
            systemServices = Measure-MovementSystemServices $installs[$build.name] $slowestSystem $servicesByWorld[$build.name] $scale
            databaseReuse = Measure-MovementCandidateReuse $build $servicesByWorld[$build.name] $scale
            slowestStage = $segments | Where-Object kind -eq 'stage' | Sort-Object ms -Descending | Select-Object -First 1
            validators = @($validators | Sort-Object ms -Descending | Select-Object -First 3)
            taken = $null -ne $take; prewarmed = $take.prewarmed; snapshot = $take.snapshot; frame = $take.frame
            published = $published.Count -eq 1; retired = $retired.Count -eq 1
            receiveToPublishMs = $(if ($published.Count -and $null -ne $take.receivedSeconds) { $published[0].Timestamp * $scale - 1000.0 * $take.receivedSeconds })
            activeMs = $(if ($retired.Count) { ($retired[0].Timestamp - $published[0].Timestamp) * $scale })
            worldReads = @($events | Where-Object Kind -eq 'WorldRead').Count
            observationReads = @($events | Where-Object Kind -eq 'ObservationRead').Count
            inputSteps = @($events | Where-Object Kind -eq 'InputStep').Count
            emptySteps = @($events | Where-Object Kind -eq 'EmptyStep').Count
            updates = @($events | Where-Object Kind -like 'Update:*' | ForEach-Object { $_.Kind })
            queueOverlaps = @($overlaps)
        }
    }
    if (@($rows | Where-Object taken).Count -ne $takes.Count) { return $null }
    $onDemand = @($rows | Where-Object { $_.taken -and !$_.prewarmed } | Sort-Object totalMs)
    [ordered]@{ created = @($rows).Count; taken = @($rows | Where-Object taken).Count
        published = @($rows | Where-Object published).Count; stepped = @($rows | Where-Object { $_.inputSteps -or $_.emptySteps }).Count
        onDemand = $onDemand.Count
        onDemandP50Ms = $(if ($onDemand.Count) { $onDemand[[Math]::Ceiling(0.50 * $onDemand.Count) - 1].totalMs })
        onDemandP95Ms = $(if ($onDemand.Count) { $onDemand[[Math]::Ceiling(0.95 * $onDemand.Count) - 1].totalMs })
        candidates = @($rows) }
}

function Get-MovementCreationIntervals {
    param([string]$ClientPath, $Frequency, [ref]$CreationRows)

    if ($Frequency -le 0 -or !(Test-Path -LiteralPath "$ClientPath.creation.jsonl")) { return $null }
    $scale = 1000.0 / $frequency
    $creations = @(Get-Content -LiteralPath "$ClientPath.creation.jsonl" -Encoding UTF8 | ConvertFrom-Json | Sort-Object startedTicks)
    if (!$creations.Count) { return $null }
    if ($null -ne $CreationRows) { $CreationRows.Value = $creations }
    $intervals = [System.Collections.Generic.List[object]]::new()
    foreach ($creation in $creations) {
        if ($creation.startedTicks -le 0 -or $creation.completedTicks -lt $creation.startedTicks) { return $null }
        $start = $creation.startedTicks * $scale
        $end = $creation.completedTicks * $scale
        if ($intervals.Count -and $start -le $intervals[-1].end) {
            $intervals[-1].end = [Math]::Max($intervals[-1].end, $end)
        } else {
            $intervals.Add(@{ start = $start; end = $end })
        }
    }
    return ,$intervals
}

function Measure-MovementQueueOverlap {
    param([string]$ClientPath)

    $clocks = Get-MovementClockSamples $ClientPath
    if (!$clocks.Count -or !(Test-Path -LiteralPath "$ClientPath.recovery.jsonl")) { return $null }
    $frequency = $null
    foreach ($recovery in (Get-Content -LiteralPath "$ClientPath.recovery.jsonl" -Encoding UTF8 | ConvertFrom-Json)) {
        if ($recovery.stopwatchFrequency -le 0 -or ($frequency -and $frequency -ne $recovery.stopwatchFrequency)) { return $null }
        $frequency = $recovery.stopwatchFrequency
    }
    $creations = $null
    $intervals = Get-MovementCreationIntervals $ClientPath $frequency ([ref]$creations)
    if (!$intervals) { return $null }
    $scale = 1000.0 / $frequency
    $totals = [ordered]@{}
    foreach ($direction in 'send','receive') {
        $totals[$direction] = [ordered]@{ overdue = 0; overlapping = 0; overrunMs = 0.0; overlapMs = 0.0 }
    }
    $totals.dispatch = [ordered]@{ rawRttMs = 0.0; queueMs = 0.0; overlapMs = 0.0; overlapping = 0 }
    $fields = 'beforeSendMs','sendScheduledMs','sendOverrunMs','betweenQueuesMs','receiveScheduledMs','receiveOverrunMs','afterReceiveMs'
    $samples = foreach ($clock in ($clocks.Values | Where-Object { $_.conditioning } | Sort-Object Samples)) {
        $queue = $clock.conditioning
        $started = [Math]::Floor($clock.SampleStartedSeconds * 1000.0)
        $posted = [Math]::Floor($clock.postedSeconds * 1000.0)
        $cursor = $started
        $valid = $queue.Sequence -gt 0
        foreach ($field in $fields) {
            $duration = $queue.$field
            if (($duration -isnot [int] -and $duration -isnot [long]) -or $duration -lt 0) { $valid = $false; break }
            $cursor += $duration
        }
        if (!$valid -or $cursor -ne $posted) { continue }
        $due = $started + $queue.beforeSendMs + $queue.sendScheduledMs
        $sample = [ordered]@{ sample = $clock.Samples; sequence = $queue.Sequence }
        foreach ($direction in 'send','receive') {
            $overrun = $queue.($direction + 'OverrunMs')
            $dispatched = $due + $overrun
            $overlap = Get-MovementIntervalOverlapMs $intervals $due $dispatched
            $sample[$direction] = [ordered]@{ dueMs = $due; dispatchedMs = $dispatched; overlapMs = $overlap }
            $summary = $totals[$direction]
            if ($overrun -gt 0) { $summary.overdue++ }
            if ($overlap -gt 0) { $summary.overlapping++ }
            $summary.overrunMs += $overrun
            $summary.overlapMs += $overlap
            $due = $dispatched + $queue.betweenQueuesMs + $queue.receiveScheduledMs
        }
        $dispatch = [ordered]@{
            rawRttMs = 1000.0 * ($clock.SampleReceivedSeconds - $clock.SampleStartedSeconds)
            queueMs = 1000.0 * ($clock.startedSeconds - $clock.postedSeconds)
            overlapMs = Get-MovementIntervalOverlapMs $intervals (1000.0 * $clock.postedSeconds) (1000.0 * $clock.startedSeconds)
        }
        $sample.dispatch = $dispatch
        $totals.dispatch.rawRttMs += $dispatch.rawRttMs
        $totals.dispatch.queueMs += $dispatch.queueMs
        $totals.dispatch.overlapMs += $dispatch.overlapMs
        if ($dispatch.overlapMs -gt 0) { $totals.dispatch.overlapping++ }
        $sample
    }
    return [pscustomobject]@{ clockSamples = $clocks.Count; matchedSamples = @($samples).Count
        totals = $totals; samples = @($samples)
        candidateLifetime = Measure-MovementCandidateLifetime $ClientPath $creations $frequency @($samples) }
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

function Get-MovementReplaySpacing {
    param($Pending, $Recovery)

    $overtaken = @($Pending | Where-Object { $_.OriginalTick -le $Recovery.AuthorityTick } | Sort-Object OriginalTick)
    $available = if ($null -ne $Recovery.ClockTick) { $Recovery.ClockTick - $Recovery.AuthorityTick }
    $span = if ($overtaken.Count) { $overtaken[-1].OriginalTick - $overtaken[0].OriginalTick + 1 }
    $next = $Pending | Where-Object { $_.OriginalTick -gt $Recovery.AuthorityTick } | Sort-Object OriginalTick | Select-Object -First 1
    $constraint = if ($Pending.Count -eq $Recovery.PendingCount -and $span -gt 0 -and $null -ne $available) {
        if ($span -gt $available) { 'InsufficientReplayTicks' }
        elseif ($next -and $next.OriginalTick -le $Recovery.AuthorityTick + $span) { 'WouldOvertakeNextInput' }
    }
    [ordered]@{ availableReplayTicks = $available; observedOvertakenSpanTicks = $span
        nextPendingTick = $next.OriginalTick; observedSpacingConstraint = $constraint }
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
        $spacing = Get-MovementReplaySpacing $pending $recovery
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
                executionTick = $replay.Tick; outcome = $outcome; availableReplayTicks = $spacing.availableReplayTicks
                observedOvertakenSpanTicks = $spacing.observedOvertakenSpanTicks; pendingAuthorityOnly = @($barriers | Where-Object { $_ })
                observedPending = $pending.Count; expectedPending = $recovery.PendingCount
                nextPendingTick = $spacing.nextPendingTick; observedSpacingConstraint = $spacing.observedSpacingConstraint }
        }
    }
    return [ordered]@{ predictedNonzero = $moves.Count; counts = $counts; windows = @($windows) }
}

function Get-MovementHeldTicks {
    param($Pending, $Recovery, $Samples)

    $proof = $Recovery.terminalProof
    if (!$proof.InputGeneration -or $proof.InputGeneration -ne $Recovery.inputGeneration -or
        !$proof.StreamGeneration -or $proof.StreamGeneration -ne $Recovery.stream -or
        $proof.PlayerId -ne $Recovery.player -or $proof.ActorId -le 0 -or $proof.EntityVersion -le 0 -or
        $Recovery.networkRecovery.Tick -ne $Recovery.AuthorityTick) { return $null }
    $head = $Recovery.ClockTick
    $first = $Pending[0]
    $ticks = [System.Collections.Generic.List[long]]::new()
    foreach ($command in $Pending) {
        $tick = $command.OriginalTick
        $batch = $Samples["${tick}:$($command.Sequence)"]
        if ($command.Kind -ne 'Submitted' -or $batch.AuthorityOnly -ne $false -or $batch.CommandBarrier -ne $false -or
            $batch.Count -ne 1 -or $batch.Sequence -ne $command.Sequence -or $tick -gt $head -or
            ($ticks.Count -and $tick -le $ticks[-1]) -or $null -eq $command.MoveX -or $null -eq $command.MoveZ -or
            ($command.MoveX -eq 0 -and $command.MoveZ -eq 0) -or $command.MoveX -ne $first.MoveX -or
            $command.MoveZ -ne $first.MoveZ) { return $null }
        $ticks.Add($tick)
    }
    return ,$ticks.ToArray()
}

function Measure-MovementHeldPairReplay {
    param($Flow, $Commands, $Recoveries, $Samples, $Publications)

    $hits = [System.Collections.Generic.List[object]]::new()
    $unverified = [System.Collections.Generic.List[long]]::new()
    $groups = @($Flow | Where-Object Kind -eq 'Replayed' | Group-Object Snapshot)
    foreach ($group in $groups) {
        $rows = $group.Group
        $first = $rows[0]
        if ($rows.Count -lt 2 -or $first.Tick -le $first.OriginalTick -or
            $rows[1].Tick -le $rows[1].OriginalTick -or
            $rows[1].Tick - $first.Tick -ge $rows[1].OriginalTick - $first.OriginalTick) { continue }
        $snapshot = $first.Snapshot
        $recovery = $Recoveries[[string]$snapshot]
        $proof = $recovery.terminalProof
        $baseline = $recovery.AuthorityTick
        $network = $recovery.networkRecovery
        $published = @($Publications | Where-Object Snapshot -eq $snapshot)
        $pending = @($Commands | Where-Object { $_.Snapshot -lt $snapshot -and
            $_.Sequence -gt $proof.TerminalThrough -and $_.Sequence -le $recovery.LastInputSequence })
        $ticks = Get-MovementHeldTicks $pending $recovery $Samples
        $motion = $recovery.authorityMovement
        if ($baseline -le 0 -or $proof.SnapshotId -ne $snapshot -or $proof.Tick -ne $baseline -or
            $proof.TerminalThrough -ne $recovery.TerminalThrough -or $null -eq $proof.TerminalThrough -or
            $network.SnapshotId -ne $snapshot -or $network.result -notin 'Published','Deferred' -or
            ($network.result -eq 'Published' -and $recovery.HasPrediction -ne $true) -or
            $published.Count -ne 1 -or $published[0].Tick -ne $recovery.ClockTick -or
            $published[0].Timestamp -le 0 -or $published[0].Timestamp -gt $first.Timestamp -or
            $rows.Count -lt 3 -or $rows.Count -ne $recovery.PendingCount -or $rows.Count -ne $pending.Count -or
            $rows.Count -ne $recovery.LastInputSequence - $proof.TerminalThrough -or
            !$ticks -or $ticks[0] -le 0 -or $ticks[1] -gt $baseline -or $ticks[2] -lt $baseline + 3 -or
            $ticks[1] - $ticks[0] + 1 -gt $recovery.ClockTick - $baseline -or
            $recovery.ClockTick - $ticks[0] -ge 32 -or $motion.HasMoveInput -ne $true -or
            $motion.runnerCount -ne 0 -or $motion.MoveInputX -ne $first.MoveX -or $motion.MoveInputZ -ne $first.MoveZ) {
            $unverified.Add($snapshot)
            continue
        }
        $expected = $ticks.Clone()
        $expected[0] = $baseline + 1
        $expected[1] = $ticks[2] - 1
        for ($index = 0; $index -lt $rows.Count; $index++) {
            $row = $rows[$index]
            $command = $pending[$index]
            if ($row.Sequence -ne $proof.TerminalThrough + $index + 1 -or $row.Sequence -ne $command.Sequence -or
                $row.TerminalThrough -ne $proof.TerminalThrough -or $row.OriginalTick -ne $ticks[$index] -or
                $row.Tick -ne $expected[$index] -or $row.MoveX -ne $command.MoveX -or $row.MoveZ -ne $command.MoveZ -or
                $row.Rejected -ne $false -or $command.Rejected -ne $false -or $command.Timestamp -le 0 -or
                $command.Timestamp -gt $published[0].Timestamp -or $row.Timestamp -lt $first.Timestamp) { break }
        }
        if ($index -ne $rows.Count) { $unverified.Add($snapshot); continue }
        $hits.Add([ordered]@{ snapshot = $snapshot; baseline = $baseline; firstSequence = $first.Sequence
            originalTicks = $ticks; executionTicks = $expected; result = $network.result })
    }
    [ordered]@{ replaySnapshots = $groups.Count; inferredHits = $hits.Count; windows = $hits.ToArray()
        unverifiedCompressedSnapshots = $unverified.ToArray() }
}

function Get-MovementDirectionFitShadow {
    param($Pending, $Recovery, $Samples)

    if ($Recovery.HasPrediction -ne $false) { return $null }
    $ticks = Get-MovementHeldTicks $Pending $Recovery $Samples
    if (!$ticks) { return $null }
    $first = $Pending[0]
    $baseline = $Recovery.AuthorityTick
    $head = $Recovery.ClockTick
    $prefixCount = @($ticks | Where-Object { $_ -le $baseline }).Count
    if (!$prefixCount -or $prefixCount -eq $ticks.Count) { return $null }
    $fixedSlots = $ticks[$prefixCount] - $baseline - 1
    $fixed = $null
    if ($prefixCount -le $fixedSlots) {
        $fixed = for ($index = 0; $index -lt $prefixCount; $index++) {
            $translated = $baseline + 1 + ($ticks[$index] - $ticks[0])
            [Math]::Min([long]$translated, [long]($ticks[$prefixCount] - $prefixCount + $index))
        }
    }
    $cursor = [long]$baseline
    $shifted = 0
    $forward = foreach ($tick in $ticks) {
        $cursor = [Math]::Max($cursor + 1, $tick)
        if ($tick -gt $baseline -and $cursor -gt $tick) { $shifted++ }
        $cursor
    }
    $motion = $Recovery.authorityMovement
    [ordered]@{ originalTicks = $ticks; baseline = $baseline; head = $head
        prefixCount = $prefixCount; fixedSlots = $fixedSlots; fixedPrefixTicks = @($fixed | Where-Object { $null -ne $_ })
        forwardTicks = $(if ($cursor -le $head) { ,$forward } else { $null })
        shiftedSuffixCount = $shifted; overflowTicks = [Math]::Max(0L, ($cursor - $head))
        authorityDirectionMatches = $(if ($motion.HasMoveInput -is [bool] -and $null -ne $motion.MoveInputX -and $null -ne $motion.MoveInputZ) {
            $motion.HasMoveInput -and $motion.MoveInputX -eq $first.MoveX -and $motion.MoveInputZ -eq $first.MoveZ
        }) }
}

function Get-MovementBlockEvidence {
    param($Entry, $Sample, $Authority, $Terminal, $Recovery, $Commands, $Usage, $Frequency, $Samples)

    $result = [ordered]@{ hadPrediction = $Sample.HadPrediction; lastAuthority = $Authority
        authorityTerminalSnapshot = $Terminal.Snapshot; recoveryResult = $null; recoveryFailure = $null
        spacing = $null; lastPublished = $null; lastRetired = $null; beforeRetirement = $null
        nextPublished = $null; waitToPublishMs = $null }
    if ($Recovery -and $Recovery.networkRecovery.SnapshotId -eq $Entry.Snapshot -and
        $Recovery.terminalProof.SnapshotId -eq $Entry.Snapshot -and $Recovery.terminalProof.Tick -eq $Recovery.AuthorityTick -and
        $Recovery.terminalProof.TerminalThrough -eq $Entry.TerminalThrough -and $Recovery.LastInputSequence -lt $Entry.Sequence) {
        $result.recoveryResult = $Recovery.networkRecovery.result
        $result.recoveryFailure = $Recovery.LastRecoveryFailure
        $pending = @($Commands | Where-Object { $_.Snapshot -lt $Entry.Snapshot -and
            $_.Sequence -gt $Entry.TerminalThrough -and $_.Sequence -le $Recovery.LastInputSequence })
        if ($Recovery.networkRecovery.result -eq 'AuthorityOnly' -and $null -ne $Recovery.ClockTick -and
            $Recovery.AuthorityTick -gt 0 -and $pending.Count -eq $Recovery.PendingCount -and $pending.Count -gt 0 -and
            $Recovery.LastInputSequence - $Entry.TerminalThrough -eq $pending.Count) {
            $complete = $true
            for ($index = 0; $index -lt $pending.Count; $index++) {
                if ($pending[$index].Sequence -ne $Entry.TerminalThrough + $index + 1 -or
                    $pending[$index].OriginalTick -le 0) { $complete = $false; break }
            }
            if ($complete) {
                $result.spacing = Get-MovementReplaySpacing $pending $Recovery
                if ($null -eq $result.spacing.observedOvertakenSpanTicks) { $result.spacing = $null }
                elseif (!$result.spacing.observedSpacingConstraint) { $result.spacing.observedSpacingConstraint = $null }
                elseif ($Samples -and $Recovery.LastRecoveryFailure -eq 4 -and
                    $result.spacing.observedSpacingConstraint -eq 'WouldOvertakeNextInput') {
                    $result.directionFitShadow = Get-MovementDirectionFitShadow $pending $Recovery $Samples
                }
            }
        }
    }
    if ($Entry.Timestamp -le 0) { return $result }
    $previous = $null
    foreach ($eventRow in $Usage) {
        if ($eventRow.Timestamp -gt $Entry.Timestamp) {
            if ($eventRow.Kind -ne 'Published') { continue }
            $result.nextPublished = $eventRow.Snapshot
            if ($Frequency -gt 0) { $result.waitToPublishMs = 1000.0 * ($eventRow.Timestamp - $Entry.Timestamp) / $Frequency }
            break
        }
        if ($eventRow.Kind -eq 'Published') { $result.lastPublished = $eventRow.Snapshot }
        if ($eventRow.Kind -eq 'Retired') {
            $result.lastRetired = $eventRow.Snapshot
            $result.beforeRetirement = if ($previous.Snapshot -eq $eventRow.Snapshot -and
                $previous.Kind -match '^(NextSnapshot|Update):') { $previous.Kind } else { $null }
        }
        $previous = $eventRow
    }
    return $result
}

function Measure-MovementHoldBarrierShadow {
    param($Commands, $Inputs, $Recoveries, $Samples)

    $holds = @{}
    foreach ($inputRow in $Inputs) {
        if ($inputRow.kind -eq 'hold' -and $inputRow.reason -eq 'LeadLimit' -and $inputRow.priorAuthorityBarrier) {
            $holds[[string]$inputRow.sequence] = $inputRow
        }
    }
    $counts = @{}
    $windows = foreach ($recovery in @($Recoveries.Values | Where-Object {
        $_ -and $_.LastRecoveryFailure -eq 7 -and $_.networkRecovery.result -eq 'AuthorityOnly'
    } | Sort-Object snapshot)) {
        $through = $recovery.TerminalThrough
        $pending = @($Commands | Where-Object { $_.Snapshot -lt $recovery.snapshot -and
            $_.Sequence -gt $through -and $_.Sequence -le $recovery.LastInputSequence })
        $barriers = @($pending | Where-Object Kind -eq 'AuthorityOnly')
        $extensions = @($barriers | Where-Object { $holds.ContainsKey([string]$_.Sequence) })
        if (!$extensions.Count) { continue }
        $proof = $recovery.terminalProof
        $motion = $recovery.authorityMovement
        $known = $null -ne $through -and $through -ge 0 -and $recovery.PendingCount -eq $pending.Count -and
            $recovery.LastInputSequence - $through -eq $pending.Count -and $recovery.networkRecovery.SnapshotId -eq $recovery.snapshot -and
            $proof.SnapshotId -eq $recovery.snapshot -and $proof.TerminalThrough -eq $through -and
            $proof.Tick -eq $recovery.AuthorityTick -and $recovery.networkRecovery.Tick -eq $proof.Tick -and
            $proof.InputGeneration -and $proof.InputGeneration -eq $recovery.inputGeneration -and
            $proof.StreamGeneration -and $proof.StreamGeneration -eq $recovery.stream -and
            $proof.PlayerId -eq $recovery.player -and $proof.ActorId -gt 0 -and $proof.EntityVersion -gt 0
        $direction = $extensions[0]
        $changed = $stopped = $commandBarrier = $false
        for ($index = 0; $index -lt $pending.Count; $index++) {
            $command = $pending[$index]
            $sample = $Samples["$($command.OriginalTick):$($command.Sequence)"]
            if ($command.Sequence -ne $through + $index + 1 -or $command.Rejected -ne $false -or
                $null -eq $command.MoveX -or $null -eq $command.MoveZ -or $command.OriginalTick -le 0 -or
                $sample.AuthorityOnly -ne ($command.Kind -eq 'AuthorityOnly') -or $sample.CommandBarrier -isnot [bool] -or
                $sample.Tick -ne $command.OriginalTick -or $sample.Sequence -ne $command.Sequence -or $sample.Count -ne 1) {
                $known = $false
            }
            if ($sample.CommandBarrier) { $commandBarrier = $true }
            if ($command.MoveX -eq 0 -and $command.MoveZ -eq 0) { $stopped = $true }
            elseif ($command.MoveX -ne $direction.MoveX -or $command.MoveZ -ne $direction.MoveZ) { $changed = $true }
        }
        $confirmed = 0
        $segmentPending = $false
        foreach ($extension in $extensions) {
            $hold = $holds[[string]$extension.Sequence]
            $source = $Recoveries[[string]$extension.Snapshot]
            $prior = $source.terminalProof
            if (!$prior -or $prior.SnapshotId -ne $extension.Snapshot -or $prior.Tick -ne $source.AuthorityTick -or
                $prior.TerminalThrough -ne $extension.TerminalThrough -or $prior.TerminalThrough -gt $through -or
                $prior.InputGeneration -ne $proof.InputGeneration -or $prior.StreamGeneration -ne $proof.StreamGeneration -or
                $prior.PlayerId -ne $proof.PlayerId -or $prior.ActorId -ne $proof.ActorId -or $prior.EntityVersion -ne $proof.EntityVersion -or
                $hold.holdEvidence -eq 'unknown' -or $hold.directionStart -le 0) { $known = $false }
            if ($hold.directionStart -gt $through) { $segmentPending = $true }
            if ($hold.authorityEvidence -eq 'matchingWithoutRunners') { $confirmed++ }
        }
        $outcome = if (!$known) { 'IncompleteEvidence' }
            elseif ($commandBarrier) { 'CommandBarrier' }
            elseif ($stopped) { 'Stop' }
            elseif ($changed) { 'DirectionChange' }
            elseif ($extensions.Count -ne $barriers.Count) { 'OtherBarrier' }
            elseif ($segmentPending) { 'SegmentPending' }
            elseif ($motion.HasMoveInput -isnot [bool] -or $null -eq $motion.MoveInputX -or $null -eq $motion.MoveInputZ -or
                $null -eq $motion.runnerCount -or $motion.runnerCount -lt 0) { 'IncompleteEvidence' }
            elseif (!$motion.HasMoveInput -or $motion.MoveInputX -ne $direction.MoveX -or $motion.MoveInputZ -ne $direction.MoveZ) { 'AuthorityMismatch' }
            elseif ($motion.runnerCount -gt 0) { 'ActiveRunner' }
            elseif ($recovery.clock.reason -ne 'None') { 'ClockUnavailable' }
            elseif ($confirmed -eq $barriers.Count) { 'ConfirmedAtSubmission' }
            else { 'ConfirmedOnlyAtRecovery' }
        $counts[$outcome]++
        [ordered]@{ snapshot = $recovery.snapshot; terminalThrough = $through; lastSequence = $recovery.LastInputSequence
            barrierSequences = @($barriers | ForEach-Object Sequence); confirmedAtSubmission = $confirmed; outcome = $outcome }
    }
    [ordered]@{ counts = $counts; windows = @($windows) }
}

function Measure-MovementHoldAdmission {
    param($Recoveries)

    $counts = @{}
    $windows = foreach ($recovery in @($Recoveries.Values | Where-Object { $_.pausedHold } | Sort-Object snapshot)) {
        $decision = $recovery.pausedHold
        $network = $recovery.networkRecovery
        $outcome = if ($network.SnapshotId -ne $recovery.snapshot -or $network.Tick -ne $recovery.AuthorityTick -or
            !$decision.decision -or !$decision.recovery) { 'IncompleteEvidence' }
            elseif ($decision.decision -ne 'Admitted') { $decision.decision }
            elseif ($decision.recovery -ne 'None') { 'Admitted:' + $decision.recovery }
            else { 'Admitted:' + $network.result }
        $counts[$outcome]++
        [ordered]@{ snapshot = $recovery.snapshot; outcome = $outcome; sequence = $decision.sequence
            terminalThrough = $recovery.TerminalThrough; lastSequence = $recovery.LastInputSequence }
    }
    [ordered]@{ counts = $counts; windows = @($windows) }
}

function Measure-MovementStopReplay {
    param($MatchesAfterStop, $Updates, $Flow, $Recoveries, [string]$MoverPath)

    if (!$MatchesAfterStop.Count) { return }
    $poses = @{}
    foreach ($pose in (Get-Content -LiteralPath "$MoverPath.poses.jsonl" -Encoding UTF8 | ConvertFrom-Json)) {
        $poses[$pose.frame] = $pose
    }
    foreach ($case in $MatchesAfterStop) {
        $stop = $Updates[$case.stopFrame]
        $origin = $Updates[$case.originFrame]
        $pose = $poses[$case.originFrame]
        $result = [ordered]@{ tick = $case.tick; originFrame = $case.originFrame; stopSequence = $null
            submittedTick = $null; replayedTick = $null; terminalThroughAtMatch = $null; maxTravelFromPreStop = $null }
        $proofs = @($Recoveries.Values | Where-Object { $_.tick -eq $case.tick -and $_.terminalProof.Tick -eq $case.tick -and
            $_.terminalProof.SnapshotId -eq $_.snapshot -and $_.terminalProof.ActorId -eq $pose.actorId })
        if ($proofs.Count -eq 1) { $result.terminalThroughAtMatch = $proofs[0].terminalProof.TerminalThrough }
        if ($stop -and $origin.HasPrediction -and $origin.AuthorityTick -eq $case.baselineTick -and
            $origin.ClockTick -eq $pose.predictedTick -and $origin.PublishedRevision -gt 0) {
            $commands = @($Flow | Where-Object { $_.Sequence -gt $stop.LastInputSequence -and $_.Sequence -le $origin.LastInputSequence -and
                $_.Kind -in 'Submitted', 'AuthorityOnly' })
            if ($commands.Count -and $commands[0].Sequence -eq $stop.LastInputSequence + 1 -and
                !@($commands | Where-Object { $_.MoveX -ne 0 -or $_.MoveZ -ne 0 -or $_.Rejected }).Count) {
                $result.stopSequence = $commands[0].Sequence
                $result.submittedTick = $commands[0].OriginalTick
                $replayed = @($Flow | Where-Object { $_.Kind -eq 'Replayed' -and $_.Snapshot -eq $origin.PublishedRevision -and
                    $_.Sequence -eq $result.stopSequence -and $_.OriginalTick -eq $result.submittedTick -and
                    $_.MoveX -eq 0 -and $_.MoveZ -eq 0 -and !$_.Rejected })
                if ($replayed.Count -eq 1) { $result.replayedTick = $replayed[0].Tick }
            }
        }
        if ($result.replayedTick -gt $case.baselineTick -and $result.replayedTick -le $case.tick) {
            $previous = $pose
            $beforeStop = $null
            $travel = 0.0
            $head = @{ tick = $pose.predictedTick; x = $pose.predictedX; z = $pose.predictedZ }
            foreach ($point in @($pose.replayPoses) + @($head)) {
                if (!$point -or $point.tick -ne $previous.tick + 1) { break }
                if ($point.tick -eq $result.replayedTick) { $beforeStop = $previous }
                if ($beforeStop) {
                    $distance = [Math]::Sqrt([Math]::Pow($point.x - $beforeStop.x, 2) + [Math]::Pow($point.z - $beforeStop.z, 2))
                    $travel = [Math]::Max($travel, $distance)
                    if ($point.tick -eq $case.tick) { $result.maxTravelFromPreStop = $travel; break }
                }
                $previous = $point
            }
        }
        $result
    }
}

function Get-MovementSendIndex {
    param([string]$MoverPath, [string]$Generation)

    $index = @{}
    if (!$MoverPath -or !(Test-Path -LiteralPath "$MoverPath.move-send.jsonl")) { return $index }
    $requests = @{}
    foreach ($send in (Get-Content -LiteralPath "$MoverPath.move-send.jsonl" -Encoding UTF8 | ConvertFrom-Json)) {
        if ($send.Generation -ne $Generation -or $send.Sequence -le 0 -or $send.Request -le 0) { continue }
        $key = [string]$send.Sequence
        $request = [string]$send.Request
        if ($requests.ContainsKey($request)) {
            $index[$requests[$request]] = $index[$key] = $null
            continue
        }
        $requests[$request] = $key
        if ($index.ContainsKey($key) -or $send.frequency -le 0 -or $send.captureTicks -le 0 -or
            $send.submitTicks -lt $send.captureTicks -or $send.observedMs -le 0 -or
            $send.dueMs -lt $send.observedMs -or $send.dispatchedMs -lt $send.dueMs -or
            $send.observedMs -lt [math]::Floor(1000.0 * $send.submitTicks / $send.frequency)) {
            $index[$key] = $null
            continue
        }
        $index[$key] = $send
    }
    return $index
}

function Measure-MovementCatchUpTrace {
    param($Move, $Stop, $Usage, $Frequency)

    if (!$Usage -or $Frequency -le 0 -or $Move.snapshot -ne $Stop.snapshot -or
        $Move.ledgerTicks -le 0 -or $Stop.ledgerTicks -le $Move.ledgerTicks) { return $null }
    $ready = $first = $last = $null
    $emptySteps = $updates = 0
    foreach ($entry in $Usage) {
        if ($entry.Snapshot -ne $Move.snapshot) { continue }
        if ($entry.Timestamp -le $Move.ledgerTicks) {
            if ($entry.Kind -like 'Update:*') { $ready = $entry }
            continue
        }
        if (!$ready -or $ready.Kind -ne 'Update:Ready' -or $ready.Tick -ne $Move.requested - 1) { return $null }
        if ($entry.Kind -eq 'InputStep') {
            if (!$first) {
                if ($entry.Tick -ne $Move.requested -or $entry.Timestamp -gt $Stop.ledgerTicks) { return $null }
                $first = $entry
                continue
            }
            if ($entry.Tick -ne $Stop.requested -or $entry.Timestamp -lt $Stop.ledgerTicks -or
                !$last -or $last.Kind -ne 'Update:Ready' -or $last.Tick -ne $Stop.requested - 1 -or
                $last.Timestamp -gt $Stop.ledgerTicks -or $emptySteps -ne $Stop.requested - $Move.requested - 1) { return $null }
            return [ordered]@{ emptySteps = $emptySteps; interveningUpdates = $updates - 1
                readyToStopLedgerMs = ($Stop.ledgerTicks - $ready.Timestamp) * 1000.0 / $Frequency }
        }
        if ($entry.Kind -eq 'EmptyStep') {
            if (!$first -or $last -or $entry.Tick -ne $Move.requested + $emptySteps + 1) { return $null }
            $emptySteps++
        } elseif ($entry.Kind -like 'Update:*') {
            if (!$first -or ($last -and $last.Kind -ne 'Update:NoSteps')) { return $null }
            $last = $entry
            $updates++
        } elseif ($entry.Kind -in 'Retired','Published') { return $null }
    }
    return $null
}

function Get-MovementPlacementEdge {
    param($Previous, $Command, $Sample)

    if (!$Sample -or $Sample.Tick -ne $Command.OriginalTick -or $Sample.Count -lt 1) { return 'Unknown' }
    if ($Sample.Count -gt 1) { return 'MixedBatch' }
    if ($Sample.Sequence -ne $Command.Sequence -or $Command.Rejected -ne $false -or
        $null -eq $Command.MoveX -or $null -eq $Command.MoveZ) { return 'Unknown' }
    if ($Sample.CommandBarrier -ne $false -or $Sample.AuthorityOnly -ne $false -or
        $Command.Kind -ne 'Submitted') { return 'Blocked' }
    if ($Command.MoveX -eq 0 -and $Command.MoveZ -eq 0) { return 'Stop' }
    if (!$Previous -or $Previous.sequence + 1 -ne $Command.Sequence -or
        $Previous.requested -ge $Command.OriginalTick -or $Previous.edge -in 'Blocked','MixedBatch' -or
        $null -eq $Previous.moveX -or $null -eq $Previous.moveZ) { return 'Unknown' }
    if ($Previous.edge -eq 'Stop') { return 'Start' }
    if (!$Previous.moving) { return 'Unknown' }
    if ($Previous.moveX -eq $Command.MoveX -and $Previous.moveZ -eq $Command.MoveZ) { return 'Hold' }
    return 'Turn'
}

function Measure-MovementPlacementShadow {
    param($Move, $Stop, $StartDecision, $EndDecision, $Trace, $TickRate, $CaptureMs)

    if (!$Trace -or $Trace.emptySteps -le 0 -or $Move.edge -ne 'Start' -or $Stop.edge -ne 'Stop' -or
        $Move.kind -ne 'Submitted' -or $Stop.kind -ne 'Submitted' -or
        $StartDecision.clockReason -ne 'None' -or $EndDecision.clockReason -ne 'None' -or
        $EndDecision.clockSteps -lt 1 -or $StartDecision.clockSteps -ne $Trace.emptySteps + 1) { return $null }
    $moveShift = $Trace.emptySteps
    $stopShift = $EndDecision.clockSteps - 1
    $moveTick = $Move.requested + $moveShift
    if ($moveTick -ne $Stop.requested - 1 -or $moveTick -gt $StartDecision.clockTarget -or
        $Stop.requested + $stopShift -gt $EndDecision.clockTarget -or
        $moveShift -gt $Move.availableLead -or $stopShift -gt $Stop.availableLead) { return $null }

    $moveDispatch = [Math]::Max([long]$Move.current, [long]$moveTick)
    $scenarios = foreach ($placement in 'MoveLastStopFirst', 'BothLast') {
        $delay = if ($placement -eq 'BothLast') { $stopShift } else { 0 }
        $stopTick = $Stop.requested + $delay
        $stopDispatch = [Math]::Max([long]$Stop.current, [long]$stopTick)
        $gap = $stopTick - $moveTick
        $gapMs = $null
        if ($TickRate -gt 0) { $gapMs = $gap * 1000.0 / $TickRate }
        [ordered]@{ placement = $placement; stopShiftTicks = $delay; requestGapTicks = $gap; requestGapMs = $gapMs
            requestMinusCaptureMs = $(if ($null -ne $gapMs -and $null -ne $CaptureMs) { $gapMs - $CaptureMs })
            fixedArrivalDispatchGapTicks = $stopDispatch - $moveDispatch
            fixedArrivalStopDelayTicks = $stopDispatch - $Stop.dispatched }
    }
    return [ordered]@{ moveShiftTicks = $moveShift; scenarios = @($scenarios) }
}

function Measure-MovementLeadLimit {
    param($Row, $Budget, $Usage)

    if ($Budget.maxLeadTicks -le 0 -or $null -eq $Budget.EstimatedLeadTicks -or $Budget.EstimatedLeadTicks -lt 0) { return $null }
    $update = $null
    foreach ($entry in $Usage) {
        if ($entry.Timestamp -gt $Row.ledgerTicks) { break }
        if ($entry.Kind -like 'Update:*') { $update = $entry }
    }
    $candidateLead = $null
    if ($update.Kind -eq 'Update:LeadLimit' -and $update.Snapshot -eq $Row.snapshot -and
        $update.Tick -eq $Row.requested - 1 -and $update.Tick -ge $Budget.CompletedTick) {
        $candidateLead = $update.Tick - $Budget.CompletedTick
    }
    $limit = $Budget.maxLeadTicks
    return [ordered]@{ maxLeadTicks = $limit; estimatedLeadTicks = $Budget.EstimatedLeadTicks
        estimateOverLimit = $Budget.EstimatedLeadTicks -gt $limit
        candidateLeadTicks = $candidateLead; candidateOverLimit = $(if ($null -ne $candidateLead) { $candidateLead -gt $limit })
        targetOverflow = $Budget.EstimatedLeadTicks -gt [int]::MaxValue - $Budget.CompletedTick
        snapshotAgeSeconds = $Budget.SnapshotAgeSeconds; roundTripSeconds = $Budget.RoundTripSeconds
        rawRoundTripSeconds = $Budget.RawRoundTripSeconds; rawLeadTicks = $Budget.rawLeadTicks
        rawEstimateOverLimit = $(if ($null -ne $Budget.rawLeadTicks) { $Budget.rawLeadTicks -gt $limit }) }
}

function Get-MovementServerLogTime {
    param([string]$Line)

    $stamp = [datetime]::MinValue
    if ($Line.Length -ge 23 -and [datetime]::TryParseExact($Line.Substring(0, 23), 'yyyy-MM-dd HH:mm:ss.fff',
        [cultureinfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref]$stamp)) { return $stamp }
}

function Measure-MovementDeliveryGap {
    param($Move, $Stop, $FirstSend, $LastSend)

    $client = $null
    if ($Move.send -and $Stop.send -and $FirstSend.frequency -gt 0 -and $FirstSend.frequency -eq $LastSend.frequency -and
        $FirstSend.captureTicks -le $LastSend.captureTicks -and $FirstSend.submitTicks -le $LastSend.submitTicks) {
        $scale = 1000.0 / $FirstSend.frequency
        $client = [ordered]@{ ledgerGapMs = ($Stop.ledgerTicks - $Move.ledgerTicks) * $scale
            submitGapMs = ($LastSend.submitTicks - $FirstSend.submitTicks) * $scale
            enqueueGapMs = $Stop.send.observedMs - $Move.send.observedMs
            dueGapMs = $Stop.send.dueMs - $Move.send.dueMs
            moveOverrunMs = $Move.send.overrunMs; stopOverrunMs = $Stop.send.overrunMs
            moveCreationOverlapMs = $Move.send.creationOverlapMs; stopCreationOverlapMs = $Stop.send.creationOverlapMs
            outboundGapMs = $Stop.send.dispatchedMs - $Move.send.dispatchedMs }
    }
    $server = [ordered]@{ admissionGapTicks = $Stop.current - $Move.current
        moveLateTicks = $Move.lateTicks; stopLateTicks = $Stop.lateTicks
        moveWaitTicks = $Move.dispatched - $Move.current; stopWaitTicks = $Stop.dispatched - $Stop.current }
    if ($Move.admittedAt -and $Stop.admittedAt -and $Move.dispatchedAt -and $Stop.dispatchedAt -and
        $Move.admittedAt -le $Stop.admittedAt -and $Move.dispatchedAt -le $Stop.dispatchedAt -and
        $Move.admittedAt -le $Move.dispatchedAt -and $Stop.admittedAt -le $Stop.dispatchedAt) {
        $server.admissionGapMs = ($Stop.admittedAt - $Move.admittedAt).TotalMilliseconds
        $server.dispatchGapMs = ($Stop.dispatchedAt - $Move.dispatchedAt).TotalMilliseconds
        $server.moveWaitMs = ($Move.dispatchedAt - $Move.admittedAt).TotalMilliseconds
        $server.stopWaitMs = ($Stop.dispatchedAt - $Stop.admittedAt).TotalMilliseconds
    }
    return [ordered]@{ client = $client; server = $server }
}

function Measure-MovementClockPair {
    param($Move, $Stop, $Samples, $Recoveries, $Sends, $Execution, $TickRate, $Usage)

    $gap = $Stop.requested - $Move.requested
    $captureMs = $null
    if ($Move.send -and $Stop.send) {
        $first = $Sends[[string]$Move.sequence]
        $last = $Sends[[string]$Stop.sequence]
        if ($first.frequency -gt 0 -and $first.frequency -eq $last.frequency -and $last.captureTicks -ge $first.captureTicks) {
            $captureMs = ($last.captureTicks - $first.captureTicks) * 1000.0 / $first.frequency
        }
    }
    $decisions = foreach ($row in $Move, $Stop) {
        $key = "$($row.requested):$($row.sequence)"
        $sample = $Samples[$key]
        $budget = $sample.budget
        $recovery = $Recoveries[[string]$row.snapshot]
        $verified = $row.snapshot -gt 0 -and $budget.SnapshotId -eq $row.snapshot -and
            $budget.CompletedTick -gt 0 -and $recovery.tick -eq $budget.CompletedTick -and
            $sample.AuthorityOnly -is [bool] -and $sample.AuthorityOnly -eq ($row.kind -eq 'AuthorityOnly') -and
            $sample.clockReason -and $null -ne $sample.clockSteps -and $sample.clockSteps -ge 0
        [ordered]@{ sequence = $row.sequence; snapshot = $row.snapshot; kind = $row.kind
            leadLimit = $(if ($verified -and $sample.clockReason -eq 'LeadLimit') { Measure-MovementLeadLimit $row $budget $Usage })
            baseline = $(if ($verified) { $budget.CompletedTick }); lead = $(if ($verified) { $row.requested - $budget.CompletedTick })
            clockReason = $sample.clockReason; clockSteps = $sample.clockSteps; clockTarget = $sample.clockTarget
            hadPrediction = $sample.HadPrediction; predictedObserved = $Execution[$key] -contains 'Predicted'
            replayedObserved = $Execution[$key] -contains 'Replayed' }
    }
    $start, $end = $decisions
    $pattern = 'Unknown'
    $baselineDelta = $leadDelta = $null
    if ($null -ne $start.baseline -and $null -ne $end.baseline -and $end.baseline -ge $start.baseline) {
        $baselineDelta = $end.baseline - $start.baseline
        $leadDelta = $end.lead - $start.lead
        if ($start.snapshot -ne $end.snapshot) {
            if ($baselineDelta -gt 0 -and $leadDelta -eq 0) { $pattern = 'BaselineAligned' }
            else { $pattern = 'ChangedSnapshotMixed' }
        } elseif ($gap -eq 0) { $pattern = 'SameSnapshotNoAdvance' }
        elseif ($gap -gt 1 -and $gap -eq $start.clockSteps) { $pattern = 'SameSnapshotMultiStepMatch' }
        else { $pattern = 'SameSnapshotOther' }
    }
    $catchUpTrace = $null
    if ($pattern -eq 'SameSnapshotMultiStepMatch' -and $start.predictedObserved -and $end.predictedObserved) {
        $frequency = $Recoveries[[string]$Move.snapshot].stopwatchFrequency
        $catchUpTrace = Measure-MovementCatchUpTrace $Move $Stop $Usage $frequency
    }
    $requestMs = $requestMinusCaptureMs = $null
    if ($TickRate -gt 0) {
        $requestMs = $gap * 1000.0 / $TickRate
        if ($null -ne $captureMs) { $requestMinusCaptureMs = $requestMs - $captureMs }
    }
    return [ordered]@{ pattern = $pattern; requestGapTicks = $gap; baselineDeltaTicks = $baselineDelta
        delivery = Measure-MovementDeliveryGap $Move $Stop $Sends[[string]$Move.sequence] $Sends[[string]$Stop.sequence]
        requestGapMs = $requestMs; requestMinusCaptureMs = $requestMinusCaptureMs
        leadDeltaTicks = $leadDelta; captureGapMs = $captureMs; dispatchGapTicks = $Stop.dispatched - $Move.dispatched
        move = $start; stop = $end; catchUpTrace = $catchUpTrace; moveEdge = $Move.edge; stopEdge = $Stop.edge
        placementShadow = Measure-MovementPlacementShadow $Move $Stop $start $end $catchUpTrace $TickRate $captureMs }
}

function Measure-MovementLeadShadow {
    param($Flow, $Samples, $Recoveries, [string]$ServerLog, [string]$BattleId, [string]$MoverPath, $Usage)

    if (!$ServerLog -or !$BattleId -or !(Test-Path -LiteralPath $ServerLog)) { return $null }
    $scope = @($Recoveries.Values | Where-Object { $_ -and $_.player -gt 0 -and $_.inputGeneration } |
        ForEach-Object { "$($_.player):$($_.inputGeneration)" } | Sort-Object -Unique)
    if ($scope.Count -ne 1) { return $null }
    $sends = Get-MovementSendIndex $MoverPath ($scope[0].Split(':')[1])
    $frequencies = @($Recoveries.Values | Where-Object { $_ } | ForEach-Object { $_.stopwatchFrequency } | Sort-Object -Unique)
    $creationIntervals = $null
    if ($frequencies.Count -eq 1) { $creationIntervals = Get-MovementCreationIntervals $MoverPath $frequencies[0] }
    $sendMatches = 0
    $receipts = @{}
    $dispatches = @{}
    $tickRates = @{}
    foreach ($line in (Get-Content -LiteralPath $ServerLog -Encoding UTF8)) {
        if ($line -match 'Initializing battle - BattleId: ([\da-f-]+), .*?TickRate: (\d+), .*?SyncMode: StateSync,' -and
            $Matches[1].Replace('-', '') -eq $BattleId.Replace('-', '')) {
            $tickRates[$Matches[2]] = $true
        }
        if ($line -notmatch 'StateSync (batch admission|dispatch) Battle=([\da-f-]+) Player=(\d+) Generation=([\da-f-]+) (.+)$') { continue }
        if ($Matches[2].Replace('-', '') -ne $BattleId.Replace('-', '') -or "$($Matches[3]):$($Matches[4])" -ne $scope[0]) { continue }
        $fields = $Matches[5]
        if ($fields -match '^First=(\d+) Count=1 Requested=(\d+) Current=(\d+) Accepted=True Scheduled=(\d+) Status=(Accepted|RemappedLate)\s*$') {
            $key = $Matches[1]
            if ($receipts.ContainsKey($key)) { $receipts[$key] = $null; continue }
            $receipts[$key] = @{ request = [long]$Matches[2]; current = [long]$Matches[3]; scheduled = [long]$Matches[4]
                loggedAt = Get-MovementServerLogTime $line }
        } elseif ($fields -match '^Sequence=(\d+) Tick=(\d+) Ordinal=(\d+) SubmittedCount=(\d+) InputCount=(\d+)\s*$') {
            $key = $Matches[1]
            if ($dispatches.ContainsKey($key) -or $Matches[4] -ne $Matches[5] -or [int]$Matches[3] -ge [int]$Matches[5]) {
                $dispatches[$key] = $null; continue
            }
            $dispatches[$key] = @{ tick = [long]$Matches[2]; ordinal = [int]$Matches[3]; loggedAt = Get-MovementServerLogTime $line }
        }
    }
    if (!$receipts.Count) { return $null }
    $tickRate = if ($tickRates.Count -eq 1 -and [long]@($tickRates.Keys)[0] -gt 0) { [long]@($tickRates.Keys)[0] }
    $execution = @{}
    foreach ($event in $Flow) {
        if ($event.Kind -in 'Predicted','Replayed' -and $event.Rejected -eq $false) {
            $key = "$($event.OriginalTick):$($event.Sequence)"
            $execution[$key] = @($execution[$key]) + $event.Kind
        }
    }
    $clockPairs = [System.Collections.Generic.List[object]]::new()
    $placementEdges = @{}
    $previous = $null
    $rows = [System.Collections.Generic.List[object]]::new()
    $pairs = [System.Collections.Generic.List[object]]::new()
    $total = 0
    foreach ($command in $Flow) {
        if ($command.Kind -notin 'Submitted', 'AuthorityOnly') { continue }
        $total++
        $key = [string]$command.Sequence
        $receipt = $receipts[$key]
        $dispatch = $dispatches[$key]
        $sample = $Samples["$($command.OriginalTick):$key"]
        $budget = $sample.budget
        $edge = Get-MovementPlacementEdge $previous $command $sample
        $placementEdges[$edge]++
        if (!$receipt -or !$dispatch -or $receipt.request -ne $command.OriginalTick -or
            $receipt.scheduled -ne [Math]::Max($receipt.request, $receipt.current) -or $dispatch.tick -ne $receipt.scheduled -or
            $sample.Count -ne 1 -or $sample.Sequence -ne $command.Sequence -or $command.Rejected -or
            $null -eq $command.MoveX -or $null -eq $command.MoveZ) { $previous = $null; continue }
        $room = 0L
        if ($command.Kind -eq 'Submitted' -and !$sample.AuthorityOnly -and !$sample.CommandBarrier -and
            $budget.CompletedTick -gt 0 -and $budget.maxLeadTicks -gt 0 -and $receipt.request -gt $budget.CompletedTick) {
            $room = [Math]::Max(0L, [long]$budget.CompletedTick + [long]$budget.maxLeadTicks - $receipt.request)
        }
        $row = [ordered]@{ sequence = $command.Sequence; moving = $command.MoveX -ne 0 -or $command.MoveZ -ne 0
            snapshot = $command.Snapshot; kind = $command.Kind; ledgerTicks = $command.Timestamp
            edge = $edge; moveX = $command.MoveX; moveZ = $command.MoveZ
            requested = $receipt.request; current = $receipt.current; dispatched = $dispatch.tick; ordinal = $dispatch.ordinal
            admittedAt = $receipt.loggedAt; dispatchedAt = $dispatch.loggedAt
            lateTicks = [Math]::Max(0L, $receipt.current - $receipt.request); availableLead = $room
            targetGap = $(if ($sample.clockTarget -gt 0) { $sample.clockTarget - $receipt.request }) }
        $send = $sends[$key]
        if ($send -and $send.Tick -eq $row.requested -and $command.Timestamp -ge $send.captureTicks -and
            $command.Timestamp -le $send.submitTicks -and $send.frequency -eq $Recoveries[[string]$command.Snapshot].stopwatchFrequency) {
            $scale = 1000.0 / $send.frequency
            $row.send = [ordered]@{ request = $send.Request; captureToLedgerMs = ($command.Timestamp - $send.captureTicks) * $scale
                ledgerToSubmitMs = ($send.submitTicks - $command.Timestamp) * $scale
                submitToQueueMs = $send.observedMs - [math]::Floor($send.submitTicks * $scale)
                scheduledMs = $send.dueMs - $send.observedMs; overrunMs = $send.dispatchedMs - $send.dueMs
                observedMs = $send.observedMs; dueMs = $send.dueMs; dispatchedMs = $send.dispatchedMs }
            if ($creationIntervals) {
                $row.send.creationOverlapMs = Get-MovementIntervalOverlapMs $creationIntervals $send.dueMs $send.dispatchedMs
            }
            $sendMatches++
        }
        $rows.Add($row)
        if ($previous.moving -and !$row.moving -and $row.sequence -eq $previous.sequence + 1 -and
            ($row.dispatched -gt $previous.dispatched -or
            ($row.dispatched -eq $previous.dispatched -and $row.ordinal -gt $previous.ordinal))) {
            $clockPairs.Add((Measure-MovementClockPair $previous $row $Samples $Recoveries $sends $execution $tickRate $Usage))
            if ($row.requested -gt $previous.requested) { $pairs.Add(@{ move = $previous; stop = $row }) }
        }
        $previous = $row
    }
    $scenarios = foreach ($extra in 0, 2, 4, 6, 8) {
        $collapsed = $shortened = $extended = $inverted = $recovered = $addedStopTicks = 0
        foreach ($pair in $pairs) {
            $move = $pair.move
            $stop = $pair.stop
            $start = [Math]::Max($move.current, $move.requested + [Math]::Min([long]$extra, $move.availableLead))
            $end = [Math]::Max($stop.current, $stop.requested + [Math]::Min([long]$extra, $stop.availableLead))
            $duration = $end - $start
            $wanted = $stop.requested - $move.requested
            if ($duration -lt 0) { $inverted++ }
            elseif ($duration -eq 0) { $collapsed++ }
            elseif ($duration -lt $wanted) { $shortened++ }
            elseif ($duration -gt $wanted) { $extended++ }
            if ($move.dispatched -eq $stop.dispatched -and $duration -gt 0) { $recovered++ }
            $addedStopTicks += $end - $stop.dispatched
        }
        [ordered]@{ extraTicks = $extra; collapsed = $collapsed; shortened = $shortened; extended = $extended
            inverted = $inverted; recoveredFromZero = $recovered; totalAddedStopTicks = $addedStopTicks }
    }
    return [ordered]@{ submitted = $total; linked = $rows.Count; sendMatches = $sendMatches; positiveAdjacentPairs = $pairs.Count
        fixedArrivalScenarios = @($scenarios); tickRate = $tickRate; placementEdges = $placementEdges
        clockPairs = $clockPairs.ToArray(); commands = $rows.ToArray() }
}

function Measure-MovementPrediction {
    param([string]$MoverPath, $MatchesAfterStop = @(), [string]$ServerLog, [string]$BattleId)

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
    $stopUpdates = @{}
    foreach ($case in $MatchesAfterStop) {
        $stopUpdates[$case.stopFrame] = $stopUpdates[$case.originFrame] = $null
    }
    Get-Content -LiteralPath "$MoverPath.updates.jsonl" -Encoding UTF8 | ConvertFrom-Json | ForEach-Object {
        if ($stopUpdates.ContainsKey($_.frame)) { $stopUpdates[$_.frame] = $_ }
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
    $usage = @()
    if (Test-Path -LiteralPath "$MoverPath.usage.jsonl") {
        $usage = @(Get-Content -LiteralPath "$MoverPath.usage.jsonl" -Encoding UTF8 | ConvertFrom-Json)
    }
    $lastTimestamp = 0L
    foreach ($eventRow in $usage) {
        if ($eventRow.Timestamp -le 0 -or $eventRow.Timestamp -lt $lastTimestamp) { $usage = @(); break }
        $lastTimestamp = $eventRow.Timestamp
    }
    $publications = @($usage | Where-Object Kind -eq 'Published')
    $commands = [System.Collections.Generic.List[object]]::new()
    $authoritySource = $authorityTerminal = $null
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
    $blockedByBatch = [ordered]@{ first = 0; pureHold = 0; mixed = 0; other = 0; unresolved = 0 }
    $waiting = 0
    $holdAuthority = [ordered]@{ candidates = 0; unmatchedProof = 0; missingMotion = 0; noInput = 0
        differentDirection = 0; matchingUnknownRunners = 0; matchingWithRunners = 0; matchingWithoutRunners = 0 }
    $shadow = [ordered]@{ compared = 0; leadRecovered = 0; priorBarrier = 0; newOverLimit = 0; rawOverLimit = 0 }
    $counts = @{}
    $inputs = foreach ($entry in $flow) {
        if ($entry.Kind -eq 'Terminal' -and $null -ne $barrierStart) {
            if ($entry.TerminalThrough -lt $barrierStart.Sequence) { continue }
            $initialBatch = $null -eq $firstTerminal
            if ($initialBatch) {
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
            if ($initialBatch -or $covered -gt 0) {
                $category = if ($initialBatch) { 'first' } elseif ($holds -eq $covered) { 'pureHold' }
                    elseif ($holds -gt 0) { 'mixed' } else { 'other' }
                $blockedByBatch[$category] += $waiting
                $batches.Add([ordered]@{ kind = $category; blocked = $waiting; terminalThrough = $entry.TerminalThrough
                    snapshot = $entry.Snapshot; extensions = $covered; holds = $holds
                    milliseconds = $(if ($frequency -gt 0) { 1000.0 * ($entry.Timestamp - $waitStart) / $frequency }) })
                $waiting = 0
                $waitStart = $entry.Timestamp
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
            $authorityTerminal = $entry
            $firstTerminalTicks += $firstTerminal - $barrierStart.Timestamp
            $barrierTicks += $entry.Timestamp - $barrierStart.Timestamp
            $windows.Add([ordered]@{
                firstSequence = $barrierStart.Sequence; lastSequence = $lastAuthority; authorityInputs = $authorityInputs
                firstTerminalMs = $(if ($frequency -gt 0) { 1000.0 * ($firstTerminal - $barrierStart.Timestamp) / $frequency });
                extensionMs = $(if ($frequency -gt 0) { 1000.0 * ($entry.Timestamp - $firstTerminal) / $frequency });
                blockedBeforeFirst = $blockedBefore; blockedAfterFirst = $blockedAfter
                firstKind = $firstKind; firstClockReason = $firstClockReason; extensions = $extensions.ToArray()
                terminalBatches = $batches.ToArray()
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
        $commands.Add($entry)
        $sample = $samples["$($entry.OriginalTick):$($entry.Sequence)"]
        if ($authorityOnly) {
            $authoritySource = [ordered]@{ sequence = $entry.Sequence; kind = $kind
                clockReason = $(if ($sample.AuthorityOnly) { $sample.clockReason }) }
            $authorityTerminal = $null
            $authorityKinds[$kind]++
            if ($null -eq $barrierStart) {
                if ($windows.Count -gt 0) { $windows[-1].nextBarrierAt = $entry.Timestamp }
                $barrierStart = $entry
                $firstTerminal = $null
                $authorityInputs = $blockedBefore = $blockedAfter = 0
                $firstKind = $kind
                $firstClockReason = $authoritySource.clockReason
                $waitStart = $entry.Timestamp
                $batches = [System.Collections.Generic.List[object]]::new()
                $extensions = [System.Collections.Generic.List[object]]::new()
            } else {
                $extension = [ordered]@{ sequence = $entry.Sequence; kind = $kind; additionalMs = $null
                    clockReason = $authoritySource.clockReason
                    holdEvidence = $holdEvidence; terminalThrough = $null; terminalSnapshot = $null }
                $extensions.Add($extension)
                $pendingExtensions.Enqueue($extension)
            }
            $authorityInputs++
            $lastAuthority = $entry.Sequence
        }
        if ($entry.MoveX -eq 0 -and $entry.MoveZ -eq 0) { continue }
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
        if ($reason -eq 'PendingAuthorityBarrier' -and $null -eq $barrierStart) { $blockedByBatch.unresolved++ }
        if ($reason -eq 'PendingAuthorityBarrier' -and $null -ne $barrierStart) {
            $waiting++
            if ($null -eq $firstTerminal) { $blockedBefore++ } else { $blockedAfter++ }
        }
        $blockEvidence = $null
        if ($reason -in 'PendingAuthorityBarrier','NoPublishedWorld') {
            $blockEvidence = Get-MovementBlockEvidence $entry $sample $authoritySource $authorityTerminal $recoveries[[string]$entry.Snapshot] $commands $usage $frequency $samples
        }
        [ordered]@{ sequence = $entry.Sequence; tick = $entry.OriginalTick; reason = $reason; kind = $kind
            blockEvidence = $blockEvidence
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
    $blockedByBatch.unresolved += $waiting
    return [ordered]@{ nonzeroInputs = @($inputs).Count; counts = $counts; inputs = @($inputs); holdShadow = $holdShadow
        replayWindows = Measure-MovementReplayWindows $flow $recoveries $samples
        heldPairReplay = Measure-MovementHeldPairReplay $flow $commands $recoveries $samples $publications
        holdBarrierShadow = Measure-MovementHoldBarrierShadow $commands $inputs $recoveries $samples
        holdAdmission = Measure-MovementHoldAdmission $recoveries
        stopReplay = @(Measure-MovementStopReplay $MatchesAfterStop $stopUpdates $flow $recoveries $MoverPath)
        leadShadow = Measure-MovementLeadShadow $flow $samples $recoveries $ServerLog $BattleId $MoverPath $usage
        movementKinds = $movementKinds; authorityKinds = $authorityKinds; holdAuthority = $holdAuthority
        shadow = $shadow; authorityBarrier = [ordered]@{ closedWindows = $windows.Count; windows = $windows.ToArray()
            blockedByTerminalBatch = $blockedByBatch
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
        $scenarioSuffix = if ($StateSyncMovement -or $StateSyncMoveCast) { '-movement-move-first' } else { '' }
        $scenario = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot "../src/AbilityKit.Demo.Moba.BattleScenario.Runner/Flows/Smoke/skill-execution-$StateSyncRecipe-network$scenarioSuffix.battlescenario"))
        $serverLog = Join-Path $runDirectory 'server-out.log'
        $localServerProcess = Start-Process -FilePath dotnet -ArgumentList @(
            ('"' + $LocalStateSyncServerAssembly + '"'), '--host-only', '--tcp-port', $GatewayPort,
            '--host-timeout-seconds', ([Math]::Min(3600, $TimeoutSeconds * 4)),
            '--sync-template', $SyncTemplateId, '--AbilityKit:Orleans:SiloPort', $SiloPort,
            '--AbilityKit:Orleans:GatewayPort', $OrleansGatewayPort,
            '--prediction-evidence-root', ('"' + (Join-Path $runDirectory 'server') + '"'),
            '--prediction-scenario', ('"' + $scenario + '"'), '--prediction-mode', 'Match'
            $(if ($StateSyncMovement -and $TraceStateSyncDispatch) { '--state-sync-tick-evidence' })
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
            $ownerActorAtStart = $ownerState.localActorId
            $memberActorAtStart = $memberState.localActorId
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
    if ($FrameSyncEvidence) {
        $confirmedThrough = [Math]::Min([int]$ownerResult.state.confirmedFrame, [int]$memberResult.state.confirmedFrame)
        & python -B -X utf8 (Join-Path $PSScriptRoot 'moba_framesync_peer_report.py') $runDirectory --through $confirmedThrough
        if ($LASTEXITCODE -ne 0) { throw "FrameSync peer evidence did not match. See $runDirectory/framesync-peer-report.json" }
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
    if ($CompareWorlds -and -not $StateSyncPrediction) {
        Assert-ComparisonEvidence $initialOwnerState 'owner' $ownerActorAtStart $ownerResultPath
        Assert-ComparisonEvidence $memberState 'member' $memberActorAtStart $memberResultPath
        if ($NetworkControlRole -ne 'both') {
            $controlled = if ($NetworkControlRole -eq 'owner') { $initialOwnerState } else { $memberState }
            $other = if ($NetworkControlRole -eq 'owner') { $memberState } else { $initialOwnerState }
            $otherRole = if ($NetworkControlRole -eq 'owner') { 'member' } else { 'owner' }
            $receipt = Get-Content -LiteralPath (Join-Path $runDirectory "$NetworkControlRole-result.json.network.jsonl") -Tail 1 | ConvertFrom-Json
            if (-not $controlled.networkRevision -or [string]$receipt.Revision -ne $controlled.networkRevision -or
                $other.networkRevision -or (Test-Path -LiteralPath (Join-Path $runDirectory "$otherRole-result.json.network.jsonl"))) {
                throw 'Settled network control receipts do not match the requested single client.'
            }
        }
        foreach ($sample in @($initialOwnerState, $memberState)) {
            if ($sample.comparisonSamples -lt 1 -or $sample.comparisonLead -lt 1) { throw 'Missing settled comparison or positive prediction lead.' }
        }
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
        if ($StateSyncMoveCast) {
            $probeMode = 'StateSyncMoveCast'
            $mover = if ($StateSyncCaster -eq 'owner') { $ownerEvidence } else { $memberEvidence }
            if ($StateSyncReplaceHero) {
                $probeMode = 'StateSyncReplaceHero'
                $peer = if ($StateSyncCaster -eq 'owner') { $memberEvidence } else { $ownerEvidence }
                $swap = $mover.replacement
                if (!$swap -or $swap.actor -le 0 -or $swap.previousActor -le 0 -or $swap.actor -eq $swap.previousActor -or
                    $swap.actor -ne $peer.replacement.actor -or $swap.previousActor -ne $peer.replacement.previousActor -or
                    $swap.hero -ne $StateSyncReplacementHeroId -or $peer.replacement.hero -ne $swap.hero -or $peer.replacement.tick -le 0 -or
                    $swap.requestTick -le 0 -or $swap.tick -le $swap.requestTick -or $swap.tick -gt $mover.moveStops[2].startTick -or
                    $mover.moveStops[0].actorId -ne $swap.previousActor -or $mover.moveStops[1].actorId -ne $swap.previousActor -or
                    $mover.moveStops[2].actorId -ne $swap.actor) { throw 'Missing replacement binding, paired tint or subsequent movement.' }
            }
            Assert-StateSyncMoveStops $mover
        }
        if ($IsolateRepeatedCandidateValidation) {
            $probeMode = 'StateSyncMovementValidationIsolation'
            foreach ($evidence in @($ownerEvidence, $memberEvidence)) {
                if (-not $evidence.firstCandidateValidated -or $evidence.isolatedCandidates -lt 1 -or
                    $evidence.isolatedCandidates -ne ($evidence.candidateCount - 1)) {
                    throw 'Missing full first candidate or repeated validation isolation evidence.'
                }
            }
        }
        if ($CompareWorlds) {
            Assert-ComparisonEvidence $ownerEvidence 'owner' $ownerState.localActorId $ownerResultPath
            Assert-ComparisonEvidence $memberEvidence 'member' $memberState.localActorId $memberResultPath
            if (!$StateSyncMovement -and $StateSyncRecipe -ne 'pipeline-only') {
                Assert-StateSyncRemoteCasts $ownerEvidence $memberEvidence
            }
        }
        $report = @{ success = $true; mode = $probeMode; recipe = $StateSyncRecipe; owner = $ownerEvidence; member = $memberEvidence; compareWorlds = $CompareWorlds.IsPresent }
        if ($StateSyncLobbyRounds -gt 1) {
            $report.lobbyRounds = @(Assert-StateSyncLobbyRounds $ownerEvidence $memberEvidence)
        }
        if ($NetworkControlRole -ne 'both') {
            $controlledPath = if ($NetworkControlRole -eq 'owner') { $ownerResultPath } else { $memberResultPath }
            $otherPath = if ($NetworkControlRole -eq 'owner') { $memberResultPath } else { $ownerResultPath }
            $controlled = if ($NetworkControlRole -eq 'owner') { $ownerEvidence } else { $memberEvidence }
            $other = if ($NetworkControlRole -eq 'owner') { $memberEvidence } else { $ownerEvidence }
            $receipt = Get-Content -LiteralPath ($controlledPath + '.network.jsonl') -Tail 1 | ConvertFrom-Json
            if (-not $controlled.networkRevision -or [string]$receipt.Revision -ne $controlled.networkRevision -or
                $other.networkRevision -or (Test-Path -LiteralPath ($otherPath + '.network.jsonl'))) {
                throw 'Network control receipts do not match the requested single client.'
            }
            $report.networkControl = @{ role = $NetworkControlRole; lastApplied = $receipt }
        }
        if ($StateSyncMovement) {
            foreach ($evidence in @($ownerEvidence, $memberEvidence)) {
                if ($evidence.pausedHoldsEnabled -ne $ExperimentPausedHolds.IsPresent -or
                    $null -eq $evidence.pausedHoldPublications -or $evidence.pausedHoldPublications -lt 0 -or
                    (!$ExperimentPausedHolds -and $evidence.pausedHoldPublications -ne 0)) {
                    throw 'Missing or inconsistent paused hold experiment evidence.'
                }
                if ($evidence.startLastEnabled -ne $ExperimentStartLast.IsPresent -or
                    $null -eq $evidence.deferredMoveStarts -or $null -eq $evidence.startPrefixTicks -or
                    $evidence.deferredMoveStarts -lt 0 -or $evidence.startPrefixTicks -lt $evidence.deferredMoveStarts -or
                    $evidence.startPrefixTicks -gt 4 * $evidence.deferredMoveStarts -or
                    (!$ExperimentStartLast -and $evidence.deferredMoveStarts -ne 0)) {
                    throw 'Missing or inconsistent start placement evidence.'
                }
            }
            $ownerControls = $StateSyncCaster -eq 'owner'
            $actorId = if ($ownerControls) { $ownerState.localActorId } else { $memberState.localActorId }
            $report.movement = Test-MovementConvergence $ownerEvidence $memberEvidence $ownerResultPath $memberResultPath $actorId $ownerControls
            $mover = if ($ownerControls) { $ownerEvidence } else { $memberEvidence }
            $report.movementRebase = Get-MovementRebaseCoverage $mover $RequireMovementRebase.IsPresent
            $moverPath = if ($ownerControls) { $ownerResultPath } else { $memberResultPath }
            $report.movementPrediction = Measure-MovementPrediction $moverPath $report.movement.caster.displacement.afterHudStop `
                $(if ($LocalStateSyncServerAssembly) { $serverLog }) $ownerState.battleId
            $report.movementStartPlacement = Get-MovementStartPlacementCoverage $mover $report.movementPrediction.leadShadow $RequireStartLast.IsPresent
            if ($ExperimentStartLast -and !$report.movementStartPlacement.observed) {
                Write-Warning 'Start placement was enabled but the mover deferred no starts. This run cannot establish placement effects.'
            }
            if ($TraceStateSyncDispatch -or $IsolateRepeatedCandidateValidation) {
                $report.queueOverlap = [ordered]@{ owner = Measure-MovementQueueOverlap $ownerResultPath
                    member = Measure-MovementQueueOverlap $memberResultPath }
            }
            if ($TraceStateSyncDispatch -and $LocalStateSyncServerAssembly) {
                $tickReference = Measure-StateSyncTickReference $moverPath (Join-Path $runDirectory 'server') $ownerState.battleId
                $tickReference | ConvertTo-Json -Depth 12 | Set-Content (Join-Path $runDirectory 'statesync-tick-reference.json') -Encoding UTF8
                $report.stateSyncTickReference = [ordered]@{ authorityRows = $tickReference.authorityRows
                    windows = $tickReference.windows.Count; replayTicks = $tickReference.replayTicks
                    comparedTicks = $tickReference.comparedTicks; matchedTicks = $tickReference.matchedTicks
                    differentWindows = @($tickReference.windows | Where-Object status -eq 'Different').Count
                    causalReplayVerified = $false }
            }
            $report.success = $report.movement.success -and (!$report.movementRebase.required -or $report.movementRebase.observed) -and
                (!$report.movementStartPlacement.required -or $report.movementStartPlacement.observed)
        }
        $report |
            ConvertTo-Json -Depth 12 | Set-Content (Join-Path $runDirectory 'summary.json') -Encoding UTF8
        if ($StateSyncMovement -and !$report.movement.success) { throw "StateSync movement convergence failed. Evidence=$runDirectory" }
        if ($RequireStartLast -and !$report.movementStartPlacement.observed) { throw "Required deferred movement start was not observed. Evidence=$runDirectory" }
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
        if ($CompareWorlds -and (!$initialOwnerState.replacementTintVerified -or !$memberState.replacementTintVerified -or
            $initialOwnerState.replacementSkillId -le 0 -or
            $initialOwnerState.replacementSkillId -ne $memberState.replacementSkillId -or
            $initialOwnerState.replacementSkillFrame -le $frame -or $memberState.replacementSkillFrame -le $frame -or
            $initialOwnerState.skillSubmitSuccessCount -le 0)) { throw 'Missing post-replacement cast or peer cooldown evidence.' }
        @{ success = $true; mode = 'FrameReplacementColdRestart'; replacementFrame = $frame; replacementActorId = $actor; replacementSkillId = $initialOwnerState.replacementSkillId; catchUpFrames = $ownerState.catchUpFrameCount; resumedAtFrame = $ownerState.resumedAtFrame } |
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
