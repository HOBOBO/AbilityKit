param(
    [int]$TcpPort = 44201,
    [int]$HostTimeoutSeconds = 60,
    [string]$Configuration = 'Release',
    [ValidateSet('moba-settled-frame-sync-v2', 'moba-state-sync-authority')]
    [string]$SyncTemplateId = 'moba-settled-frame-sync-v2',
    [int]$SendLatencyMs = 0,
    [int]$ReceiveLatencyMs = 0,
    [int]$JitterMs = 0,
    [int]$NetworkSeed = 1,
    [switch]$PredictionProbe,
    [switch]$PredictionNetworkOnly,
    [switch]$PredictionSkills,
    [switch]$PredictionRealFault,
    [switch]$PredictionRealDrift,
    [switch]$StateMovementPrediction,
    [string]$PredictionScenario = '',
    [ValidateSet('LateRemote', 'Match', 'OmitCast', 'OmitActiveCast', 'OppositeMovement')]
    [string]$PredictionMode = 'LateRemote',
    [ValidateRange(1, 3)]
    [int]$PredictionPeerSkillSlot = 1,
    [string]$NetworkControlFile = '',
    [ValidateRange(2, 300)]
    [int]$PredictionSeconds = 4,
    [switch]$UpdateNetworkOnly,
    [int]$SiloPort = ($TcpPort + 200),
    [int]$OrleansGatewayPort = ($TcpPort + 201),
    [string]$ArtifactRoot = '',
    [string]$BuildArtifactsPath = '',
    [switch]$NoBuild,
    [switch]$NoCleanup
)

# MOBA multiprocess smoke 编排脚本。
#
# 当前拓扑：1 个 host-only Orleans silo 进程 + 1 个 client-only 场景进程。
# 场景进程通过独立 TCP 连接使两名玩家进入同一房间。
# 默认验证 V2 结算推帧、补帧、重绑定及拒绝；状态同步模板验证快照和可靠事件 ACK。
# -PredictionProbe 另外装配正式预测客户端，逐帧核对服务器证据；
# -PredictionSkills 加入双方技能（至少运行 6 秒）。
# -PredictionRealFault 仅供本地移动预测 probe，在客户端最终确认帧注入真实 Transform 故障并验证精确定位。
# -PredictionRealDrift 延后交付真实远端结算，跨首次预测和重演的连续16帧递增真实 Transform X 偏移。
# -UpdateNetworkOnly -NetworkControlFile <运行目录>/network-control.json
# 只更新运行中的双向延迟/抖动，无需重连；旧排队包按原时间继续投递。
# 运行报告与控制文件必须在仓库 local/Logs/ 下。
#
# 该拓扑验证 silo 与客户端场景的进程隔离，但 owner/member 尚未拆分为两个操作系统进程。
# 若要覆盖客户端进程级崩溃和重启，需要增加外部 room id、owner/member role、
# 房间创建就绪协调及跨进程结果汇总协议。

$ErrorActionPreference = 'Stop'
if ($PredictionScenario) {
    if (-not $PredictionProbe) { throw '-PredictionScenario requires -PredictionProbe.' }
    $PredictionScenario = (Resolve-Path -LiteralPath $PredictionScenario).Path
}
if ($StateMovementPrediction -and (-not $PredictionScenario -or $SyncTemplateId -ne 'moba-state-sync-authority')) {
    throw '-StateMovementPrediction requires a StateSync -PredictionScenario.'
}
$scriptDir = $PSScriptRoot
$repoRoot = Resolve-Path (Join-Path $scriptDir '..\..\..')
$ports = @($TcpPort, ($TcpPort + 100), $SiloPort, $OrleansGatewayPort)
if ($ports | Where-Object { $_ -lt 1 -or $_ -gt 65535 } | Select-Object -First 1) {
    throw 'TCP and Orleans port values must stay within 1..65535.'
}
if (($ports | Select-Object -Unique).Count -ne $ports.Count) {
    throw 'TCP, gateway health, Orleans silo, and Orleans gateway ports must be distinct.'
}
if ($SendLatencyMs -lt 0 -or $SendLatencyMs -gt 60000 -or
    $ReceiveLatencyMs -lt 0 -or $ReceiveLatencyMs -gt 60000 -or
    $JitterMs -lt 0 -or $JitterMs -gt 60000) {
    throw 'Latency and jitter values must be within 0..60000 ms.'
}
$logsRoot = [System.IO.Path]::GetFullPath((Join-Path $repoRoot 'local\Logs')) + [System.IO.Path]::DirectorySeparatorChar
function Assert-LocalLogPath([string]$PathValue) {
    $resolved = [System.IO.Path]::GetFullPath($PathValue)
    if (-not $resolved.StartsWith($logsRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'Runtime artifacts and network control files must stay under local/Logs/.'
    }
    return $resolved
}
if ($UpdateNetworkOnly) {
    if (-not $NetworkControlFile) { throw '-UpdateNetworkOnly requires the running session NetworkControlFile path.' }
    $controlPath = Assert-LocalLogPath $NetworkControlFile
    $revision = 1
    if (Test-Path -LiteralPath $controlPath) {
        $revision = 1 + [int]((Get-Content -LiteralPath $controlPath -Raw | ConvertFrom-Json).Revision)
    }
    $control = [ordered]@{ Revision = $revision; SendLatencyMs = $SendLatencyMs; ReceiveLatencyMs = $ReceiveLatencyMs; JitterMs = $JitterMs; Seed = $NetworkSeed }
    $temporary = $controlPath + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
    $control | ConvertTo-Json | Set-Content -LiteralPath $temporary -Encoding utf8
    Move-Item -LiteralPath $temporary -Destination $controlPath -Force
    Write-Host "Network revision $revision written: $controlPath; application acknowledgement: $controlPath.applied.json"
    return
}
$artifactRoot = if ([string]::IsNullOrWhiteSpace($ArtifactRoot)) {
    Join-Path $repoRoot (Join-Path 'local\Logs\moba-multiprocess' (Get-Date -Format 'yyyyMMdd-HHmmss'))
} else { [System.IO.Path]::GetFullPath($ArtifactRoot) }
$artifactRoot = Assert-LocalLogPath $artifactRoot
New-Item -ItemType Directory -Path $artifactRoot -Force | Out-Null
if ($PredictionNetworkOnly -and -not $PredictionProbe) { throw '-PredictionNetworkOnly requires -PredictionProbe.' }
if ($PredictionProbe -and $SyncTemplateId -ne 'moba-settled-frame-sync-v2' -and -not $PredictionScenario) {
    throw '-PredictionProbe requires settled frame sync; a scenario may also validate StateSync execution and import.'
}
if ($PredictionSkills -and (-not $PredictionProbe -or $PredictionSeconds -lt 6)) { throw '-PredictionSkills requires -PredictionProbe and -PredictionSeconds of at least 6.' }
if ($PredictionRealFault -and $PredictionRealDrift) { throw 'Choose only one real fault mode.' }
if (($PredictionRealFault -or $PredictionRealDrift) -and (!$PredictionProbe -or $PredictionSkills -or $PredictionScenario -or $SyncTemplateId -ne 'moba-settled-frame-sync-v2')) { throw 'Real fault modes require the settled FrameSync movement probe.' }
if ($PredictionProbe) {
    if (-not $NetworkControlFile) { $NetworkControlFile = Join-Path $artifactRoot 'network-control.json' }
    $NetworkControlFile = Assert-LocalLogPath $NetworkControlFile
    if (-not (Test-Path -LiteralPath $NetworkControlFile)) {
        [ordered]@{ Revision = 1; SendLatencyMs = $SendLatencyMs; ReceiveLatencyMs = $ReceiveLatencyMs; JitterMs = $JitterMs; Seed = $NetworkSeed } |
            ConvertTo-Json | Set-Content -LiteralPath $NetworkControlFile -Encoding utf8
    }
    Write-Host "Live network control: $NetworkControlFile"
    $HostTimeoutSeconds = [Math]::Max($HostTimeoutSeconds, $PredictionSeconds + 90)
}

if ($NoCleanup) {
    Write-Host 'NoCleanup is retained for compatibility; this runner never stops unrelated processes.' -ForegroundColor DarkGray
}
foreach ($port in $ports) {
    $probe = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, $port)
    try {
        $probe.Start()
    }
    catch {
        throw "Required local port $port is already in use; choose another port set or stop its owner explicitly."
    }
    finally {
        $probe.Stop()
    }
}

$project = Join-Path $repoRoot 'Server\Orleans\src\AbilityKit.Orleans.MobaSmoke\AbilityKit.Orleans.MobaSmoke.csproj'
$projectDirectory = Split-Path -Parent $project

if (-not $NoBuild) {
    Write-Host 'Building MOBA smoke project...' -ForegroundColor Cyan
    $buildLog = Join-Path $artifactRoot 'moba-smoke-build.log'
    $isolatedBuildArgs = if ($BuildArtifactsPath) { @('--artifacts-path', (Assert-LocalLogPath $BuildArtifactsPath)) } else { @() }
    & dotnet build $project -c $Configuration -m:1 -p:UseSharedCompilation=false -p:nodeReuse=false @isolatedBuildArgs *> $buildLog
    if ($LASTEXITCODE -ne 0) {
        throw "MOBA smoke build failed with exit code $LASTEXITCODE. See $buildLog."
    }
}
$assembly = if ($BuildArtifactsPath) {
    Join-Path (Assert-LocalLogPath $BuildArtifactsPath) "bin\AbilityKit.Orleans.MobaSmoke\$($Configuration.ToLowerInvariant())\AbilityKit.Orleans.MobaSmoke.dll"
} else { Join-Path $projectDirectory "bin\$Configuration\net10.0\AbilityKit.Orleans.MobaSmoke.dll" }
if (-not (Test-Path -LiteralPath $assembly)) {
    throw "MOBA smoke assembly was not found: $assembly"
}

# Phase 1: 启动独立的 host-only silo 进程。
Write-Host "Starting host-only MOBA silo on port $TcpPort..." -ForegroundColor Cyan
$siloProc = Start-Process -FilePath 'dotnet' -ArgumentList @(
    ('"' + $assembly + '"'), '--host-only', '--tcp-port', $TcpPort, '--host-timeout-seconds', $HostTimeoutSeconds,
    '--sync-template', $SyncTemplateId, '--AbilityKit:Orleans:SiloPort', $SiloPort,
    '--AbilityKit:Orleans:GatewayPort', $OrleansGatewayPort,
    '--prediction-evidence-root', ('"' + $(if ($PredictionProbe) { $artifactRoot } else { '' }) + '"'),
    '--prediction-scenario', ('"' + $PredictionScenario + '"'), '--prediction-mode', $PredictionMode
) -WorkingDirectory $projectDirectory -PassThru -WindowStyle Hidden -RedirectStandardOutput (Join-Path $artifactRoot 'moba-silo-out.log') -RedirectStandardError (Join-Path $artifactRoot 'moba-silo-err.log')

try {
    # 等待 silo ready
    $ready = $false
    $deadline = (Get-Date).AddSeconds([Math]::Min(30, $HostTimeoutSeconds))
    while ((Get-Date) -lt $deadline) {
        if ($siloProc.HasExited) {
            $siloProc.Refresh()
            throw "Host-only silo exited prematurely with code $($siloProc.ExitCode). See $(Join-Path $artifactRoot 'moba-silo-err.log')."
        }
        Start-Sleep -Seconds 1
        # 检查输出日志是否含 MOBA_SMOKE_HOST_READY
        $siloOutputPath = Join-Path $artifactRoot 'moba-silo-out.log'
        if (Test-Path $siloOutputPath) {
            $logContent = Get-Content $siloOutputPath -Raw -ErrorAction SilentlyContinue
            if ($logContent -match 'MOBA_SMOKE_HOST_READY') {
                $ready = $true
                Write-Host "MOBA silo is ready." -ForegroundColor Green
                break
            }
        }
    }

    if (-not $ready) {
        throw "Host-only silo did not signal ready within $([Math]::Min(30, $HostTimeoutSeconds)) seconds."
    }

    # Phase 2: 启动 client-only 场景进程连接外部 silo。
    # RunScenarioAsync 在该进程内创建 owner/member 两条 TCP 连接并加入同一房间。
    Write-Host "Running client-only MOBA smoke connecting to port $TcpPort..." -ForegroundColor Cyan
    Push-Location $projectDirectory
    try {
        $clientOut = Join-Path $artifactRoot 'moba-client-out.log'
        $predictionArgs = if ($PredictionProbe) { @('--prediction-probe', '--prediction-evidence-root', $artifactRoot, '--prediction-seconds', $PredictionSeconds) } else { @() }
        if ($PredictionSkills) { $predictionArgs += @('--prediction-skills', '--prediction-peer-skill-slot', $PredictionPeerSkillSlot) }
        if ($PredictionRealFault) { $predictionArgs += '--prediction-real-fault' }
        if ($PredictionRealDrift) { $predictionArgs += '--prediction-real-drift' }
        if ($PredictionScenario) { $predictionArgs += @('--prediction-scenario', $PredictionScenario, '--prediction-mode', $PredictionMode) }
        if ($StateMovementPrediction) { $predictionArgs += '--state-movement-prediction' }
        if ($PredictionNetworkOnly) { $predictionArgs += '--prediction-network-only' }
        if ($NetworkControlFile) { $predictionArgs += @('--network-control', [System.IO.Path]::GetFullPath($NetworkControlFile)) }
        # Windows PowerShell 不应在原生 stderr 的第一行中断，否则诊断堆栈会被截断。
        $previousPreference = $ErrorActionPreference
        try {
            $ErrorActionPreference = 'Continue'
            & dotnet $assembly --client-only --connect-port $TcpPort --sync-template $SyncTemplateId --host-timeout-seconds $HostTimeoutSeconds `
                --send-latency-ms $SendLatencyMs --receive-latency-ms $ReceiveLatencyMs --jitter-ms $JitterMs --network-seed $NetworkSeed `
                @predictionArgs `
                *> $clientOut
        }
        finally { $ErrorActionPreference = $previousPreference }
        if ($LASTEXITCODE -ne 0) {
            throw "Client-only MOBA smoke failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }

    [ordered]@{
        result = 'passed'
        syncTemplate = $SyncTemplateId
        tcpPort = $TcpPort
        orleansSiloPort = $SiloPort
        orleansGatewayPort = $OrleansGatewayPort
        sendLatencyMs = $SendLatencyMs
        receiveLatencyMs = $ReceiveLatencyMs
        jitterMs = $JitterMs
        networkSeed = $NetworkSeed
        predictionProbe = [bool]$PredictionProbe
        predictionNetworkOnly = [bool]$PredictionNetworkOnly
        predictionSkills = [bool]$PredictionSkills
        predictionRealFault = [bool]$PredictionRealFault
        predictionRealDrift = [bool]$PredictionRealDrift
        predictionAcceptance = $(if ($PredictionRealFault -or $PredictionRealDrift) { 'ExpectedDifferenceLocated' } else { 'Normal' })
        predictionScenario = $PredictionScenario
        stateMovementPrediction = [bool]$StateMovementPrediction
        predictionMode = $PredictionMode
        predictionPeerSkillSlot = $PredictionPeerSkillSlot
        networkControlFile = $NetworkControlFile
        predictionSeconds = $PredictionSeconds
        clientLog = (Join-Path $artifactRoot 'moba-client-out.log')
        siloStdout = (Join-Path $artifactRoot 'moba-silo-out.log')
        siloStderr = (Join-Path $artifactRoot 'moba-silo-err.log')
    } | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $artifactRoot 'summary.json')
    if ($PredictionRealFault -or $PredictionRealDrift) { Write-Host 'MOBA real simulation fault localization PASSED (expected difference).' -ForegroundColor Green }
    else { Write-Host "MOBA multiprocess smoke PASSED." -ForegroundColor Green }
}
catch {
    [ordered]@{ result = 'failed'; error = $_.Exception.Message; predictionProbe = [bool]$PredictionProbe; predictionRealFault = [bool]$PredictionRealFault; predictionRealDrift = [bool]$PredictionRealDrift;
        clientLog = (Join-Path $artifactRoot 'moba-client-out.log'); siloStdout = (Join-Path $artifactRoot 'moba-silo-out.log') } |
        ConvertTo-Json | Set-Content -LiteralPath (Join-Path $artifactRoot 'summary.json') -Encoding utf8
    throw
}
finally {
    if ($siloProc -and -not $siloProc.HasExited) {
        Write-Host "Stopping host-only silo..." -ForegroundColor DarkGray
        Stop-Process -Id $siloProc.Id -Force -ErrorAction SilentlyContinue
        $siloProc.WaitForExit(5000) | Out-Null
    }
}
