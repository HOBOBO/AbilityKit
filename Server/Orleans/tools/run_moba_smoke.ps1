param(
    [switch]$NoBuild,
    [string]$Configuration = 'Debug',
    [int]$TcpPort = 41101,
    [ValidateRange(0,65535)][int]$BattleKcpPort = 0,
    [int]$SiloPort = ($TcpPort + 200),
    [int]$OrleansGatewayPort = ($TcpPort + 201),
    [int]$SendLatencyMs = 0,
    [int]$ReceiveLatencyMs = 0,
    [int]$JitterMs = 0,
    [int]$NetworkSeed = 1,
    [string]$ArtifactRoot = '',
    [switch]$NoCleanup
)

$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Resolve-Path (Join-Path $scriptDir '..\..\..')
$project = Join-Path $repoRoot 'Server\Orleans\src\AbilityKit.Orleans.MobaSmoke\AbilityKit.Orleans.MobaSmoke.csproj'

if (-not (Test-Path $project)) {
    throw "MOBA smoke project was not found: $project"
}

if ($SendLatencyMs -lt 0 -or $SendLatencyMs -gt 60000 -or
    $ReceiveLatencyMs -lt 0 -or $ReceiveLatencyMs -gt 60000 -or
    $JitterMs -lt 0 -or $JitterMs -gt 60000) {
    throw 'Latency and jitter values must be within 0..60000 ms.'
}
$ports = @($TcpPort, $SiloPort, $OrleansGatewayPort)
if ($ports | Where-Object { $_ -lt 1 -or $_ -gt 65535 } | Select-Object -First 1) {
    throw 'TCP and Orleans port values must stay within 1..65535.'
}
if (($ports | Select-Object -Unique).Count -ne $ports.Count) {
    throw 'TCP, Orleans silo, and Orleans gateway ports must be distinct.'
}
if ($NoCleanup) {
    Write-Host 'NoCleanup is retained for compatibility; this runner never stops unrelated processes.' -ForegroundColor DarkGray
}
foreach ($port in $ports) {
    $probe = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, $port)
    try { $probe.Start() }
    catch { throw "Required local port $port is already in use; choose another port set or stop its owner explicitly." }
    finally { $probe.Stop() }
}

$artifactRoot = if ([string]::IsNullOrWhiteSpace($ArtifactRoot)) {
    Join-Path $repoRoot (Join-Path 'local\Logs\moba-smoke' (Get-Date -Format 'yyyyMMdd-HHmmss'))
} else { [System.IO.Path]::GetFullPath($ArtifactRoot) }
New-Item -ItemType Directory -Path $artifactRoot -Force | Out-Null

$commonArgs = @(
    '-p:UseSharedCompilation=false',
    '-p:nodeReuse=false'
)

if (-not $NoBuild) {
    Write-Host 'Building MOBA smoke project...' -ForegroundColor Cyan
    $buildLog = Join-Path $artifactRoot 'moba-smoke-build.log'
    & dotnet build $project -c $Configuration @commonArgs *> $buildLog
    if ($LASTEXITCODE -ne 0) {
        throw "MOBA smoke build failed with exit code $LASTEXITCODE. See $buildLog."
    }
}
$assembly = Join-Path (Split-Path -Parent $project) "bin\$Configuration\net10.0\AbilityKit.Orleans.MobaSmoke.dll"
if (-not (Test-Path -LiteralPath $assembly)) {
    throw "MOBA smoke assembly was not found: $assembly"
}

if ($BattleKcpPort -ne 0) {
    $udpProbe = [System.Net.Sockets.UdpClient]::new([System.Net.Sockets.AddressFamily]::InterNetwork)
    try {
        $udpProbe.ExclusiveAddressUse = $true
        $udpProbe.Client.Bind([System.Net.IPEndPoint]::new([System.Net.IPAddress]::Loopback, $BattleKcpPort))
    }
    catch { throw "本地 UDP 端口 $BattleKcpPort 已被占用，请改用其他端口。" }
    finally { $udpProbe.Dispose() }
}
$battleTransport = if ($BattleKcpPort -eq 0) { 'TCP' } else { "KCP (UDP $BattleKcpPort)" }
Write-Host "运行 MOBA 双客户端验收：大厅 TCP $TcpPort，战斗 $battleTransport。" -ForegroundColor Cyan
$clientLog = Join-Path $artifactRoot 'moba-smoke.log'
Push-Location (Split-Path -Parent $project)
try {
    & dotnet $assembly --tcp-port $TcpPort --battle-kcp-port $BattleKcpPort `
        --send-latency-ms $SendLatencyMs --receive-latency-ms $ReceiveLatencyMs --jitter-ms $JitterMs --network-seed $NetworkSeed `
        --AbilityKit:Orleans:SiloPort $SiloPort --AbilityKit:Orleans:GatewayPort $OrleansGatewayPort `
        *> $clientLog
    if ($LASTEXITCODE -ne 0) {
        throw "MOBA smoke failed with exit code $LASTEXITCODE. See $clientLog."
    }
}
finally {
    Pop-Location
}
[ordered]@{
    result = 'passed'
    tcpPort = $TcpPort
    battleKcpPort = $BattleKcpPort
    orleansSiloPort = $SiloPort
    orleansGatewayPort = $OrleansGatewayPort
    sendLatencyMs = $SendLatencyMs
    receiveLatencyMs = $ReceiveLatencyMs
    jitterMs = $JitterMs
    networkSeed = $NetworkSeed
    clientLog = $clientLog
} | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $artifactRoot 'summary.json')
Write-Host 'MOBA two-client smoke PASSED.' -ForegroundColor Green
