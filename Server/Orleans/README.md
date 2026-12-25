# AbilityKit Orleans 服务器

本指南用于在 Windows 本机启动和排查 Orleans Host 与 HTTP/TCP Gateway。跨进程职责、部署角色与生产限制见 [Orleans 运行时与部署设计](../../Docs/design/12-ServerArchitecture/01-OrleansRuntimeAndDeployment.md)。

> 核校范围（2026-11-27）：当前启动/停止脚本、profile 配置及 Gateway 健康端点已对照源码；仅实跑只读 profile 列举，未启动服务或运行联机验收。

## 项目

- `AbilityKit.Orleans.Contracts`: Grain 接口、DTO 和共享结果状态码。
- `AbilityKit.Orleans.Grains`: 房间、战斗和玩法 Grain 实现。
- `AbilityKit.Orleans.Gateway`: HTTP/TCP 网关和房间操作错误映射。
- `AbilityKit.Orleans.Host`: 独立的 silo 宿主。
- `AbilityKit.Orleans.ShooterSmoke`: 自托管 Shooter TCP 网关端到端冒烟运行器。
- `AbilityKit.Orleans.MobaSmoke`: MOBA TCP 协议冒烟及独立服务器下的预测回滚验收客户端。
- `AbilityKit.Orleans.Grains.Tests`: Grain 与运行时适配器测试。
- `AbilityKit.Orleans.Gateway.Tests`: 网关集成、配置与协议兼容测试。

## 本地启动

从 `Server/Orleans/` 目录运行下列 PowerShell 命令。Host 和 Gateway 工程面向 `net10.0`，需要 .NET 10 SDK；相关端口应留给当前实例。先列出 profile（不会启动或清理进程），再启动默认开发环境：

```powershell
.\tools\start_abilitykit.ps1 -ListProfiles
.\tools\start_abilitykit.ps1 -Profile dev
```

配置来源是 [abilitykit_launch_profiles.json](tools/abilitykit_launch_profiles.json)，默认 profile 是 `dev`。下表列出常用端口；多 Silo profile 的完整端口以 `silos` 列表为准。

| Profile | HTTP / Admin | 客户端游戏 TCP | 首个 Host 的 Silo / Orleans client gateway | 用途 |
| --- | --- | --- | --- | --- |
| `dev` | `5001` | `4000` | `11111` / `30000` | 默认单 Silo |
| `dev-scaled` | `5031` | `4030` | `11411` / `30300` | 本地多 Silo 配置，不验证按角色放置 Grain |
| `ops-a` | `5011` | `4010` | `11211` / `30100` | 并行本地环境 A |
| `ops-b` | `5021` | `4020` | `11311` / `30200` | 并行本地环境 B |

`dev` 启动后，管理页是 `http://localhost:5001/admin`；游戏客户端连 `127.0.0.1:4000`，不是 HTTP 端口或 Orleans client gateway 端口。

在 Windows 的仓库 Unity 工程中，可从「工具（Tools）→ AbilityKit → 示例 → MOBA → 本地服务器」启动、查看状态或停止本仓库管理的服务。启动复用 `dev` 启动器并传入 `-NoCleanup -LoopbackOnly -HiddenWindows`：只绑定本机回环，检测到占用就拒绝启动，不结束已有进程。运行日志位于 `local/Logs/moba-local-server/<本次运行>/`，其中 `launcher.log` 是构建与启动检查日志，`dev/` 下是 Host 和网关日志。服务器不会随 Unity 退出。同一仓库的双开工程共享这组服务；停止前请确认没有需要继续的对局。通过健康端点和游戏 TCP 检查不等于联机对局已验证。

要在状态同步或结算帧同步训练中用左侧 HUD 切英雄，启动时选「启动并启用 GM」，客户端战斗配置也须启用 `EnableGmTools`（MOBA 示例配置已启用）。已在运行的服务器须先停止再重新启动并建房。选择「启动（不启用 GM）」不会授予服务器 GM 权限，普通部署也仍默认关闭。结算帧同步只在换角帧完成后更新角色，不回滚到换角以前；旧的非结算帧同步模式不支持战斗中换角。包含换角的训练局需要服务端和所有客户端使用相同版本，更新后请重建训练局。

Admin 页面构建、开发代理与 404 排查见 [Admin Console 使用指南](../AdminConsole/README.md)。这是本地开发和验收入口，不是已鉴权的生产管理面；部署限制见 [Admin 设计](../../Docs/design/12-ServerArchitecture/03-WebAdminConsoleDesign.md#63-会话校验与部署边界)。

并行开发可用端口和集群 ID 不同的 `ops-a`、`ops-b`。默认构建 Host 和 Gateway；已有对应构建配置的产物时，才加 `-NoBuild`。

```powershell
.\tools\start_abilitykit.ps1 -Profile ops-a,ops-b
```

只改 HTTP 和游戏 TCP 时，可用 `-GatewayPort` 和 `-TcpPort`。如需更改 Silo 监听、Orleans client gateway 或 primary Silo 端口，请使用 `-ProfileConfig` 指向自定义配置并更新相应 `silos` 条目：即使默认 `dev` 只有一个 Silo，显式 `silos` 也优先于顶层 Silo 端口参数。不要用端口覆盖让多个 profile 共用同一监听端口。

[`restart_all.ps1`](tools/restart_all.ps1) 是兼容入口，会传入自身的构建配置和端口默认值；按 profile 启动时优先使用 [`start_abilitykit.ps1`](tools/start_abilitykit.ps1)。

## 健康检查与排错

```powershell
Invoke-RestMethod 'http://localhost:5001/health/ready'
Invoke-RestMethod 'http://localhost:5001/health/live'
Test-NetConnection -ComputerName 127.0.0.1 -Port 4000
```

这里用的是 `dev` 的默认端口。先区分 HTTP 健康响应与游戏 TCP 可达；二者都正常也不证明登录、房间或战斗链路可用。旧写法 `/health` 不是当前 Gateway 的健康端点。各检查的准确含义见[启动顺序与健康语义](../../Docs/design/12-ServerArchitecture/01-OrleansRuntimeAndDeployment.md#51-本地启动顺序与健康语义)。

- 若启动器提示 Orleans client gateway 未监听并跳过 Gateway，先查 `logs/<instanceName>/host-<Role>-<SiloPort>.log` 和对应的 Orleans 端口，不要先排查 Admin 或游戏 TCP。
- 若 Host 已监听但 HTTP 或游戏 TCP 不通，查 `logs/<instanceName>/gateway.log`、实际 profile 的端口配置及占用情况。上述是开发服务日志；测试报告另存仓库根的 `local/Logs/`。

## 停止与清理

启动默认按所选配置的端口清理监听进程；只有确认是本机专用端口才运行。`-NoCleanup` 跳过清理（不会释放已占用的端口）；并行开发时不要使用会额外按项目命令行匹配进程的 `-CleanAll`。

只有一套开发环境运行时，可用停止脚本：

```powershell
.\tools\stop_abilitykit.ps1 -Profile dev
```

若启动时使用了自定义配置文件或有效端口覆盖，停止时须传入相同配置文件和对应端口参数。**停止脚本并不按实例隔离**：除按端口清理外，[`stop_abilitykit.ps1`](tools/stop_abilitykit.ps1) 还按 Host/Gateway 项目名匹配 `dotnet` 命令行，可能停止其他 profile。并行运行时，只结束已核对属于目标实例的 Host/Gateway 进程，不要用此脚本做隔离停止。

## Shooter 冒烟验证

从仓库根运行统一门禁，测试结果放在 `local/Logs/`。两条入口覆盖不同范围，不以本地启动检查代替：

```powershell
.\tools\run_test_gate.ps1 -Gate shooter-integration -ResultsDirectory local/Logs/test-gates
.\tools\run_test_gate.ps1 -Gate shooter-multiprocess -ResultsDirectory local/Logs/test-gates
```

`shooter-integration` 执行 Gateway、Grains 与 Smoke 契约测试；`shooter-multiprocess` 执行 TEST-01B 的 `minimal` 故障预设。[`run_shooter_smoke.ps1`](tools/run_shooter_smoke.ps1) / [`run_shooter_smoke.bat`](tools/run_shooter_smoke.bat) 仍可用于单进程自托管调试，不能当作两个独立客户端均为真实房间成员的验收。Smoke 拓扑和协议证据见 [Shooter 设计专题](../../Docs/design/09-ImplementationExamples/Shooter/03-GatewayOrleansSmoke.md#9-smokerunner-验收链路)。

## MOBA 帧同步：选择 TCP 或 KCP

大厅、登录和房间准备保持 TCP。远程帧同步在创建战斗启动计划时读取当前预设引用的 `BattleGatewayConfig`：将「帧同步战斗传输」设为 `KCP`，填写「战斗 KCP 端口（UDP）」；「KCP 会话编号」默认是 `1`，须与服务端 `AbilityKit:Gateway:Kcp:ConversationId` 一致。默认仍为 `TCP`，状态同步不使用此选择；同一场对局的重连保持原设置，不支持热切换。

Unity 编辑器可通过「Tools → AbilityKit → 示例 → MOBA → 本地服务器 → 启动本地服务器（含 KCP）…」启动本机的 TCP 与 KCP 监听。已有普通本地服务器需用同一菜单下的停止入口结束后再启动。默认 KCP 地址是 `127.0.0.1:4000`（UDP，与 TCP 4000 可共存）。其他本地启动方式可按需配置 `AbilityKit:Gateway:Kcp:Enabled`、`Host` 和 `Port`；现有 Gateway 默认不启用 KCP。战斗窗口显示实际传输与订阅状态，UDP 本地初始化或 HTTP 健康检查通过不代表战斗订阅成功。

接入替代传输时，客户端实现 `ITransport` 并通过 `BattleWireTransportProfileSO` 提供显示名称、端口和实例工厂，将资产赋给「帧同步传输配置覆盖（可选）」。工厂每次应创建新连接实例，且只捕获开战时的配置。服务端在 Gateway 装配层注册自己的监听服务，通过 `IChannelListener` / `IServerChannel` 把可靠有序的双向字节流接给 `GatewayChannelListenerAdapter`，由适配器复用成帧、会话和请求分发；同步协议与恢复逻辑不随传输替换。KCP 目前仅为运行时可选，Unity 客户端装配包与 Gateway 仍保留其构建依赖。

用现有双客户端场景验证大厅和战斗（默认使用本地 `local/Logs/`）：

```powershell
./Server/Orleans/tools/run_moba_smoke.ps1 -TcpPort 41971 -BattleKcpPort 41971
```

省略 `-BattleKcpPort` 即为全 TCP 基线。网络模拟器注入的是应用协议消息延迟或丢弃，不模拟传输层的数据报丢失；不要用该结果推导 KCP 底层重传性能。

## MOBA 真实连接预测回滚与网络调参

本节操作说明于 2026-12-01 对照源码和本地运行核校，证据等级 E4，仅覆盖 Windows 本机回环环境。唯一入口是 [`run_moba_multiprocess_smoke.ps1`](tools/run_moba_multiprocess_smoke.ps1)，消费者为 MOBA 联机验收及既有 `moba-multiprocess` gate；脚本与场景由 MOBA Multiplayer 维护。需要 .NET 10 SDK 和仓库运行资源，从仓库根执行。脚本只结束自己启动的服务器，端口被占用时直接失败，可更换 `-TcpPort`。

拓扑为独立 Orleans silo/Gateway 进程和独立场景客户端进程；两名玩家及预测连接位于同一个客户端进程。服务器按自己的时钟推进，经正式 TCP V2 结算推帧；客户端使用正式 `ClientPredictionDriverModule` 和 MOBA 回滚注册表。本地移动同时进入预测队列和 TCP 上行，远端移动仅经 TCP 提交，促使客户端纠正未知输入。每秒继续提交本地转向输入，方便观察调参后的上行变化。移动及一槽位生命周期用例理想帧领先 12 帧；二、三槽位技能用例领先 24 帧，并让远端转向发生于本地施法后第 6 帧，覆盖活动位移重演。这里的时机和领先量是验收策略，不替代 Unity 会话的正式时间同步。

```powershell
$run = Join-Path (Get-Location) 'local/Logs/moba-prediction/manual'
./Server/Orleans/tools/run_moba_multiprocess_smoke.ps1 `
  -TcpPort 45201 -PredictionProbe -PredictionSeconds 120 -ArtifactRoot $run
```

周期输入在客户端追平当前理想帧后提交，冷启动追帧期间暂缓新输入，避免验收器向已处理帧提交；服务器的过期输入拒绝规则保持有效。等客户端日志出现 `MOBA_PREDICTION_LIVE_READY` 后，在第二个终端调整该次运行。此命令不构建、不重启或重新连接：

```powershell
$control = Join-Path (Get-Location) 'local/Logs/moba-prediction/manual/network-control.json'
./Server/Orleans/tools/run_moba_multiprocess_smoke.ps1 -UpdateNetworkOnly `
  -NetworkControlFile $control -SendLatencyMs 180 -ReceiveLatencyMs 120 `
  -JitterMs 15 -NetworkSeed 41

# 恢复零延迟；每次更新自动增加 Revision。
./Server/Orleans/tools/run_moba_multiprocess_smoke.ps1 -UpdateNetworkOnly `
  -NetworkControlFile $control -SendLatencyMs 0 -ReceiveLatencyMs 0 -JitterMs 0
```

发送、接收延迟及双向抖动单位均为毫秒，范围 0..60000；随机种子便于重现中间件的抽样，不保证进程调度完全相同。启动参数用于场景中的各条客户端连接，帧同步运行中调参作用于当前预测连接，状态同步配方模式则轮询并更新各玩家连接。参数作用于正式连接中间件中的游戏包，分别模拟上行交付和下行交付延迟；不改变系统网卡，也不调整服务器时钟。已排队的包继续按旧参数投递，新包用新参数；降低延迟可能导致新包先到，结算接收器负责有序消费。应用结果写入 `network-control.json.applied.json` 并输出 `MOBA_NETWORK_CONTROL_APPLIED`，以应用回执为准。工具不启用丢包或断线注入。超过当前预测窗口或请求超时的条件可能使验收超时失败。

所有报告与控制文件写入 `local/Logs/`。目录应每次运行独立；相同控制文件会保留已有参数。已有 Release 构建后可加 `-NoBuild`，避免重复构建。`summary.json` 记录进程编排结果，`prediction-summary.json` 仅在严格验收通过时生成；`prediction-corrected.jsonl` 保留客户端纠正后的帧末样本，`authority-<battleId>.jsonl` 为服务端旁路证据，`network-evidence.json` 包含参数历史、真实包延迟决策和统计。旁路证据不进入游戏协议，也不供客户端模拟使用。恢复失败或逐帧对账失败都使运行返回非零，失败时仍保存客户端帧样本和网络证据。

2026-12-02 更新的采样在世界 `IWorldFrameGuard.CompleteFrame` 成功后执行，覆盖每次正式 Tick（含重演），不在未结算的 Cleanup 中捕获，也不修改生产守卫。服务器旁路记录角色身份、位置/血量 hash、HFSM 动作和领域活动计数。待确认删除的额外实体必须匹配服务器的实体代数、删除请求帧和原因，并满足客户端确认门限；最终确认帧必须清空额外实体。

客户端与独立前向参考世界逐帧严格比较正式预测注册表的全部 Provider 摘要。参考世界只执行 TCP 实际收到的结算记录，使用被检帧记录的确认及回收门限，不执行 Restore、不导入被检快照、不使用服务器取证文件驱动模拟。这个对照验证恢复后的充分状态；服务器对照另验证实际玩法结果。二者分工是因为即时确认的服务器可先删除实体，其完整恢复名单不能直接等同于客户端的延迟确认名单。报告分别记录活跃及预测/重演的 Pipeline、Triggering、技能 Motion 和 Buff/子弹/AOE/动作帧；活动或重演计数为零不能算相应机制已覆盖。

可直接复用当前技能预览的配方，输入编译、帧零属性和技能等级设置与编辑器共用 `MobaBattleScenarioFrameInputs`：

```powershell
./Server/Orleans/tools/run_moba_multiprocess_smoke.ps1 -PredictionProbe `
  -PredictionScenario src/AbilityKit.Demo.Moba.BattleScenario.Runner/Flows/SkillPresentation/lux/lux-q-frame-rollback.battlescenario `
  -PredictionMode LateRemote -PredictionSeconds 30 `
  -SendLatencyMs 30 -ReceiveLatencyMs 180 -JitterMs 10 -TcpPort 45301 `
  -ArtifactRoot (Join-Path (Get-Location) 'local/Logs/moba-prediction/preview-network')
```

`PredictionMode` 支持 `LateRemote`、`Match`、`OmitCast`、`OmitActiveCast`、`OppositeMovement`，不兼容配方所选输入时明确拒绝。每个角色分别走真实房间连接、选角和输入；所有提交者先订阅结算流，本地玩家由预测连接提交。配方模式禁用旧 smoke 的固定技能/周期转向，按配方实际时间线（含尾部等待）完成后再收敛；运行时长至少为 `PredictionSeconds`。该测试宿主只补齐配方的帧零位置/属性和关闭初始 Brain，不在运行中直接改位姿。配方模式显式装配 `CreateLocalMobaTestCatalog()`，允许同队重复英雄靶子；许可由本地宿主选择，客户端标签不能开启，普通房间仍按正式选角限制执行。结构/Continuous/Motion 未覆盖的恢复资格仍由正式预检拒绝。

回滚配方的纠正采样按完成的预测帧控制：除 `Match` 外，测试宿主暂缓向正式结算接收器交付选中输入帧及其后的真实 TCP 记录，直到客户端已预测完成选中帧后的 5 帧；`OmitActiveCast` 为 19 帧，其测试预测窗口下限为 24 帧。早于选中帧的记录正常交付，释放后不再次扣留。它不改变服务器时钟、输入内容或结算记录，也不调用手工 Restore；回滚仍由正式预测驱动处理。该策略保证采样不依赖首次技能执行或进程调度是否恰好落入毫秒延迟窗口，并非仅靠网络延迟自然触发的测试。`prediction-summary.json` 的 `correctionDelivery` 记录目标帧、预测门槛、实际释放预测帧、扣留记录数及目标帧是否实际重演；这些宿主交付记录与中间件的网络延迟统计分开。目标帧未实际重演、恢复失败或逐帧对账不一致均失败。`Match` 及未指定配方的普通网络探针不使用此采样策略。

配方输入在模拟前编译并冻结为固定目标帧、载荷及帧零玩家实体代数；本宿主仍不支持跨英雄替换预测。发送任务只观察 TCP 泵已收到的服务器帧，在该帧后 90 帧范围内独立安排上行，不等待客户端预测或重演推进。这个测试提前量在服务端既有 120 帧未来输入上限以内，不改变准入规则；超过传输/调度预算而被服务器拒绝的输入仍使验收失败，不能改目标帧或重试成另一条输入。`scenarioSendLeadFrames` 记录该测试设置。

活动 Trigger Scheduler 的专用组合沿用本入口：

```powershell
./Server/Orleans/tools/run_moba_multiprocess_smoke.ps1 -PredictionProbe `
  -PredictionScenario src/AbilityKit.Demo.Moba.BattleScenario.Runner/Flows/Smoke/trigger-scheduler-frame-rollback.battlescenario `
  -PredictionMode LateRemote -SendLatencyMs 30 -ReceiveLatencyMs 180 -JitterMs 10 `
  -TcpPort 46601 -ArtifactRoot local/Logs/moba-prediction/trigger-scheduler
```

该 fixture 的唯一活动调度消费者是本 smoke 宿主：`frame-rollback-trigger-scheduler-probe` 标签显式安装 `MobaTriggerSchedulerProbe`，仅接受 30Hz 帧同步。普通 Unity 预览和 LiveSim 不消费这个测试标签，不应将它加入英雄预览通过矩阵。修改组合时维护 fixture 与宿主装配，再用本命令重建复验；不修改生产英雄 Trigger 资源。当前作者源的 schedule 均为即时节点，不能据原英雄配方的通过结果推断活动 Scheduler 已覆盖。

组合在帧零用原 `ScheduledTriggerPlanExecutable`/`SequenceTriggerPlanExecutable` 注册周期根，由正式 `MobaTriggerExecutionTickSystem` 推进：每轮两个 50ms 定时项、一个 90ms 定时项与一个执行三次的 70ms 周期项。根持续运行至世界释放，子项按既有规则结束。回调仅写帧内诊断见证，不产生伤害或其他玩法效果，不参与未来决策或快照。权威进度、顺序、次数和分配游标仍只由原 Scheduler 与 10019 保存。

验收逐帧比较服务器、预测客户端、独立前向参考世界的完整 10019 载荷和实际回调顺序，并核对人工列出的到期帧。非 `Match` 模式额外要求：目标帧确实重演；Tick 前载荷精确等于恢复检查点且有等待项；预测后新增了定义并完成过原等待项；重演实际执行到期回调且次数/顺序一致。恢复期间若产生回调，下一帧的见证门禁直接失败。`prediction-summary.json` 的 `triggerRestoreEvidence` 给出等待数、游标、已完成等待项和撤下定义数；`trigger-replay.jsonl` 保存每次重演的 Tick 前/后载荷与调用。可配合前述网络工具运行中调参；配方的交付门槛仍需与自然延迟分开说明。

这验证 T1 同一有效历史、原定义仍保留的恢复合同，不证明缺失定义重建、跨分支旧快照、跨进程基线、生产技能延迟上下文、External/Interrupt 联网组合、规模或 Unity Player/AOT。状态同步继续使用自身权威基线，该测试标签明确拒绝在状态同步模式使用。

`run_moba_multiprocess_smoke.ps1` 使用带 BOM 的 UTF-8，以便 Windows PowerShell 5.1 与显式 UTF-8 读取获得相同脚本。不要只去掉 BOM：默认 ANSI 解码曾使含中文文本附近的赋值被错误吞入其他词法区域，解析器仍报告零语法错误，最终恢复 `$ErrorActionPreference` 时却取到空值。该问题属于宿主脚本，不是 Scheduler 恢复失败。

首条输入基准取客户端已完成帧与最新收到服务器帧的较大值，再提前 30 帧；普通探针也要求首条本地输入被权威队列接受。配方的实际运行时长取输入时间线、结束条件、尾部结算及 `PredictionSeconds` 的最大要求；客户端进程超时按该时长加既有 60 秒启动/收敛余量，预测服务器至少保留该时长加 90 秒。它修复了长配方仍按默认 4 秒计算进程预算的问题，不放宽帧级收敛和对账断言。

服务器取证文件持续追加时，读者以允许并发写入的共享方式读取完整 JSONL 行，只验收从帧零到本次目标帧的连续前缀。末尾半行等待写完，不当作损坏数据，也不因后续帧继续追加而等待整个文件关闭；完整行损坏、帧号缺失或重复立即失败。证据等待上限为 10 秒，超时报告已完整读取的最后帧和半行长度。旁路证据仍仅用于验收，不作为客户端推进或恢复的输入。

技能测试使用现有生产配置，廉颇本地一技能配合小乔指定槽位，至少运行 6 秒：

```powershell
./Server/Orleans/tools/run_moba_multiprocess_smoke.ps1 -PredictionProbe `
  -PredictionSkills -PredictionPeerSkillSlot 2 -PredictionSeconds 8 `
  -ReceiveLatencyMs 100 -TcpPort 45205
```

小乔二、三槽位已完成本地真实连接验收；二槽位组合另已观测到活动 Pipeline 和技能 Motion 的回滚重演。当前样本未观测到活动 Triggering 调度。一槽位曾触发的无控制器 Launcher 恢复拒绝，现已按有限 D9 处理：使用已有目标组件、任务、物理弹体和来源所有权验证其合法存留，只恢复 Launcher；未知策略及损坏检查点仍拒绝。`-PredictionPeerSkillSlot 1` 可复验该组合，具体纠正帧取决于实际时序，不保证命中该边界；精确边界由正式 Battle Registry 契约用例覆盖。实现、共用校验与本轮验收范围见 [通用性审查与 D9 修订](../../plans/MobaCompletedLauncherRollbackDecision.2026-12-01.md)，没有新增已结束发射账本。日志还报告被动/BUFF 表现动作缺少 emitter 400001 配置，该动作被拒绝；当前对账验证不证明该表现效果正确。Unity 图形客户端手工联机、表现资源播放及任意英雄组合未由此入口验证。

已完成的 FrameSync `-PredictionProbe` 本地运行可关闭所有服务后离线复核，不需再次启动模拟或网络：

```powershell
dotnet Server/Orleans/src/AbilityKit.Orleans.MobaSmoke/bin/Release/net10.0/AbilityKit.Orleans.MobaSmoke.dll --framesync-compare local/Logs/<run-directory>
```

入口只消费同一运行目录的 `framesync-confirmed.jsonl`、`framesync-reference.jsonl` 和双方清单，输出 `framesync-offline-report.json`。校验运行/战局/代次、构建标识、启动参数、有限类型化配置摘要、请求范围及文本证据摘要；缺清单、串场或损坏为 `NotComparable`，缺帧为 `EvidenceIncomplete`，输入或状态差异为 `Difference`，只有 `MatchedCoveredState` 返回退出码 0。旧批次没有清单，不能直接认定一致。配置覆盖及参照边界见[帧同步诊断](../../Docs/design/07-NetworkSynchronization/03.2-FrameStatePredictionRollback.md#38-帧同步确认帧专项诊断2026-12-24-局部核校)。

普通状态同步回归使用同一入口的 `-SyncTemplateId moba-state-sync-authority`，不加 `-PredictionProbe`。它通过真实输入、同一权威帧的双方移动快照、全量恢复推送及可靠事件 ACK 验证该链，不将其结果作为帧同步预测通过的证据。

### 可选 GM 配方的两链复验

正式 Host 与 MobaSmoke 宿主均支持 `AbilityKit:Moba:Gm:Enabled`，默认 `false`。仅在本地测试时通过命令行 `--AbilityKit:Moba:Gm:Enabled true` 或对应配置显式开启；启用后 FrameSync 授予位置/HP 与自身冷却能力，结算帧训练另授换角（不授其它生命周期权限），StateSync 保持既有生命周期能力。客户端 `EnableGmTools` 只控制发起，不授权服务器。此配置不依赖配方标签；配方测试仍有自己的显式模块装配，不能用配方成功证明正式服务器默认开关。

冷却配方为 `src/AbilityKit.Demo.Moba.BattleScenario.Runner/Flows/Smoke/gm-cooldown-network.battlescenario`，由下面同一入口的 `-PredictionScenario` 消费，使用 `-PredictionMode LateRemote` 或 `Match`。它包含施法、`gm.reset_cooldowns {}`、再次施法；修改源配方后通过原入口复跑。StateSync 分支还验证完整玩家/技能基线、两名玩家的连续换角、提前重置及再施法，以及丢弃中间推送后的完整重同步。该载体属于一般游戏状态，与 GM 开关无关；协议和客户端提交合同见 [D6 决策](../../plans/MobaScenarioGmCommandsDecision.2026-12-02.md#9-d6statesync-玩家绑定与技能状态的可恢复基线已确认实施中)。

2026-12-02 局部核校：首批配方为 `src/AbilityKit.Demo.Moba.BattleScenario.Runner/Flows/SkillPresentation/lux/lux-gm-position-health-frame-rollback.battlescenario`。它由现有 Unity 技能预览、LiveSim 和本入口消费，内容是移动、位置、HP、后续施法。修改场景源文件后通过这些消费者重跑，不手改生成报告。命令绑定和开关合同见 [MOBA Runtime 使用契约](../../Unity/Packages/com.abilitykit.demo.moba.runtime/Documentation~/Usage.md#可选-gm-输入)。

```powershell
$scenario = 'src/AbilityKit.Demo.Moba.BattleScenario.Runner/Flows/SkillPresentation/lux/lux-gm-position-health-frame-rollback.battlescenario'
./Server/Orleans/tools/run_moba_multiprocess_smoke.ps1 -PredictionProbe `
  -PredictionScenario $scenario -PredictionMode LateRemote `
  -SendLatencyMs 60 -ReceiveLatencyMs 100 -JitterMs 10 -TcpPort 45401 `
  -ArtifactRoot local/Logs/moba-prediction/gm-frame

# 配方模式可切换到状态同步；此处验证权威执行和实际导入，不运行客户端 GM 预测。
./Server/Orleans/tools/run_moba_multiprocess_smoke.ps1 -NoBuild -PredictionProbe `
  -PredictionScenario $scenario -SyncTemplateId moba-state-sync-authority `
  -SendLatencyMs 50 -ReceiveLatencyMs 80 -JitterMs 10 -TcpPort 45401 `
  -ArtifactRoot local/Logs/moba-prediction/gm-state
```

帧同步还可使用 `-PredictionMode Match`；报告增加 `executedGmInputs`，严格要求每条 GM 在收到的结算帧中具有唯一 Executed 项及原载荷，排除双方共同拒绝的假通过。每帧仍与服务器玩法证据及独立前向世界全 Provider 摘要核对。此测试宿主显式授权位置/资源，预测世界不授权生命周期操作；普通宿主没有默认开启 GM。

状态同步配方分支显式授位置/HP、自身冷却及既有英雄替换能力，不授缺少完整网络投影的 Mana/Rage。它分别在两条连接收到状态后，创建独立 replica 并调用 `MobaLogicWorldStateImporter.Import`，核查位置和 HP；玩家基线另外验证绑定、槽位和服务器冷却值，并要求主动请求后的更新帧完整状态。通过时输出 `state-gm-verdict.json`（含载荷字节/解码采样），各连接网络证据为 `state-network-<index>.json`。此 TCP 场景当前订阅 legacy 快照，不能代替 Unity fixed 基线/HUD 消费，也不证明跨英雄替换预测回滚。

运行中调参仍用上面的 `-UpdateNetworkOnly` 命令及本次控制文件；状态同步配方通常很快完成，应在日志出现首条 `MOBA_NETWORK_CONTROL_APPLIED` 后调整，并核对回执 Revision。只写入文件、没有运行中应用回执，不能算热调通过。Unity 图形客户端真实联机仍属单独验收项。

StateSync 配方可追加 `-StateMovementPrediction`，从开局固定 scoped movement-proof 来源，在 GM 步骤后、首次换角前验证标准碰撞普通移动。该选项要求 `-PredictionProbe -PredictionScenario` 和 `-SyncTemplateId moba-state-sync-authority`，复用同一脚本与网络控制文件。候选从 schema 6 的同次证明及完整 World 障碍重建，复用正式 Motion System，权威 replica 只导入。起点走正式 GM 并等待服务器确认，测试提前量为有限 16 Tick；当前验收覆盖 180/40 与 40/180 毫秒收发延迟、10 毫秒抖动，不保证任意延迟都通过。

N1 单弹体预测沿用本入口，显式配方在服务端和候选初始化前装配同一指纹。它只覆盖两个固定角色、零/一枚无命中依赖的有限直线弹体，复用唯一 CastSession 和正式 World Tick；普通联机 HUD 不会因此自动启用技能预测。范围、状态账本和本机证据见 [N1 决策](../../plans/MobaStateSyncProjectileDecision.2026-11-25.md)。

```powershell
./Server/Orleans/tools/run_moba_multiprocess_smoke.ps1 -Configuration Debug -PredictionProbe `
  -SyncTemplateId moba-state-sync-authority -PredictionMode Match -PredictionSeconds 60 `
  -PredictionScenario src/AbilityKit.Demo.Moba.BattleScenario.Runner/Flows/Smoke/skill-straight-flight-network.battlescenario `
  -SendLatencyMs 180 -ReceiveLatencyMs 40 -JitterMs 10 -TcpPort 44421 `
  -ArtifactRoot local/Logs/moba-prediction/skill-flight

# 运行中修改两条连接的网络条件；核对两条应用日志以及 applied.json，不能只看写入成功。
./Server/Orleans/tools/run_moba_multiprocess_smoke.ps1 -UpdateNetworkOnly `
  -NetworkControlFile "$PWD/local/Logs/moba-prediction/skill-flight/network-control.json" `
  -SendLatencyMs 40 -ReceiveLatencyMs 180 -JitterMs 10
```

短寿命配方改用同目录 `skill-straight-flight-short-network.battlescenario`。固定矩阵分别运行两种收发延迟，热调另作一轮；验收读取 `state-skill-verdict.json`、逐截面 `state-skill-samples.json` 和网络证据。预热的新世界各消费一次，不代表持续重建性能已通过。共享 Projectile 的 FrameSync 回归仍用同配方、模板 `moba-settled-frame-sync-v2` 与 `-PredictionMode OmitCast`，读取独立 `prediction-summary.json`。

N2-A 有限 Motion 复用相同入口和控制文件，将配方替换为同目录 `skill-finite-motion-long-network.battlescenario`、`skill-finite-motion-short-network.battlescenario` 或 `skill-finite-motion-two-sources-network.battlescenario`。它们在初始化前装配无 World 障碍的同指纹配置，通过正式 SkillInput/Cast/Dash/Continuous/Motion 链执行；状态恢复只接受两个固定角色、至多两条无 Hit/Landing 回调的有限 FixedDelta 和静止 Locomotion。正式英雄资源不修改。

```powershell
./Server/Orleans/tools/run_moba_multiprocess_smoke.ps1 -Configuration Debug -PredictionProbe `
  -SyncTemplateId moba-state-sync-authority -PredictionSeconds 20 `
  -PredictionScenario src/AbilityKit.Demo.Moba.BattleScenario.Runner/Flows/Smoke/skill-finite-motion-two-sources-network.battlescenario `
  -SendLatencyMs 180 -ReceiveLatencyMs 40 -JitterMs 10 -NetworkSeed 41 -TcpPort 44431 `
  -ArtifactRoot local/Logs/moba-prediction/skill-motion
```

运行中仍以 `-UpdateNetworkOnly` 指向本次 `skill-motion/network-control.json`，核对两条连接应用 revision。Motion 结果复用 `state-skill-verdict.json` 和逐 Tick 样本，包含来源/次序、raw 计时和期望/实际位移。FrameSync 单独去掉状态模板参数，分别以 `-PredictionMode OmitCast` 和 `LateRemote` 验证预测撤回和活动位移重演。完整有限边界和本机矩阵见 [N2-A 决策](../../plans/MobaStateSyncProjectileDecision.2026-11-25.md#n2活动-motion-的网络值与逐-tick-观测2026-12-04n2-a-已完成有限验收)；普通 HUD、双 Unity 联机、活动 Buff/Trigger 和运行中技能 Pipeline 不由该配方获得资格。

N3-A 使用同目录 `skill-execution-pipeline-only-network.battlescenario`、`skill-execution-buff-only-network.battlescenario`、`skill-execution-pipeline-buff-network.battlescenario` 和 `skill-execution-pipeline-buff-motion-network.battlescenario`。同一正式技能入口组合已扣费的有限等待 Pipeline、无附加效果计时 Buff 和可选 N2 Motion；GM 只重置冷却，不直接创建运行对象。

N4-B-P 为上述四配方各增加 `-movement-move-first.battlescenario` 和 `-movement-press-first.battlescenario`，验证同 Tick 移动/Press 两种顺序。登录后先走正式目录声明，再按当前连接订阅输入来源；2007 批次一次提交、排帧一次，原 handler 和 Tick 处理，只有提交后的原终结账本才确认输入。4026/v4 提供完整 Locomotion 和 MoveInput，旧 v3 仍只支持空闲移动。整批原样重试核对首次入队 Tick，不把入队应答当成执行确认。

例如将下面命令的场景改为 `skill-execution-pipeline-buff-motion-network-movement-move-first.battlescenario`；另以 40/180 ms 和 `press-first` 分别复现其他组合。运行产物仍在指定 `ArtifactRoot`，热调继续使用同一 `network-control.json`。如默认输出被其他服务占用，可用 `-BuildArtifactsPath <local/Logs/.../build>` 指定隔离构建路径，之后 `-NoBuild` 必须传同一路径。该参数只改变构建和程序集定位，不另设测试入口。

```powershell
./Server/Orleans/tools/run_moba_multiprocess_smoke.ps1 -Configuration Debug -PredictionProbe `
  -SyncTemplateId moba-state-sync-authority -PredictionSeconds 6 -HostTimeoutSeconds 180 `
  -PredictionScenario src/AbilityKit.Demo.Moba.BattleScenario.Runner/Flows/Smoke/skill-execution-pipeline-buff-motion-network.battlescenario `
  -SendLatencyMs 180 -ReceiveLatencyMs 40 -JitterMs 10 -NetworkSeed 41 -TcpPort 44451 `
  -ArtifactRoot local/Logs/moba-prediction/skill-execution
```

场景成功完成后另写出 `state-skill-recovery.json`，逐投递记录结果、恢复失败阶段、pending/历史数量及处理耗时；
Ignored 不借用上一条测量。成功候选的 `RestoreIncludingCreateMs` 包含 `CreateMs`，另列 Replay/Publish/Release，
不得重复相加创建成本。`DeliveryMs` 不含网络排队、先前权威导入或预装配世界，不能作为生产端到端性能结果。

固定延迟矩阵分别跑 180/40 和 40/180 ms；热调另作一轮，沿 `-UpdateNetworkOnly` 修改该次网络控制文件并核对两个连接实际应用新 revision。宿主与客户端共同采用显式超时预算，测试仍要求真实活动 Runner/Buff/Motion 恢复和 pending 重演，不能用空窗口通过。`state-skill-verdict.json` 记录各域恢复次数、拒绝撤回、到期不复活、缺域/重复/迟到及全量恢复；对端只核对权威冷却，不算敌方技能预测。FrameSync 同配方单独用结算帧模板跑 `OmitCast`/`LateRemote` 并比较正式 Provider，不使用 v3 恢复。拓扑为本地独立服务端进程与双 TCP 连接客户端进程；Unity 提交测试、双 Unity 联机和性能验收分开报告。完整准入及预算见 [N3-A 决策](../../plans/MobaStateSyncProjectileDecision.2026-11-25.md)。

分段结果为 `state-movement-open-verdict.json` 和 `state-movement-wall-slide-reverse-verdict.json`：均要求提前预测、校正、pending 重演、停止收敛；墙段另外要求阻挡、滑动和反向离墙。之后仅在候选边界故意省略一次真实快照的依赖，验证暂停且零重演，再请求服务器全量、重建候选并验证新移动收敛。此注入不改变服务器地图；几何变更的修订合同另由测试覆盖。未知 Solver、额外来源或缺依赖仍明确拒绝并保存 `state-movement-unavailable.json`。完整范围见 [标准碰撞移动合同](../../Docs/design/07-NetworkSynchronization/03.2-FrameStatePredictionRollback.md#44-标准碰撞普通移动的联网截面2026-12-03-已确认并实施)。这不是 Unity HUD 在线技能预测；不传该选项仍可独立验证 GM/玩家基线。
