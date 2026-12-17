# MOBA View Runtime 使用与源码导航

> 文档类型：使用指南
> 适用范围：`com.abilitykit.demo.moba.view.runtime`；多人加载、离场、恢复和观战边界针对已装配 Starter、Gateway 和远端 SettledFrame 战斗的示例。
> 核校状态：部分核校；Starter 开战、离场与观战维持 2026-11-27 的只读核校。末节 StateSync 显式预测宿主按 2026-12-07 N5-A 独立验证，不代表 Starter 或双 Unity 联机已验收。
> 事实基线：2026-11-27（多人流程）；2026-12-07（末节 StateSync 显式预测宿主）

版本和安装见[包入口](../README.md)。从已有示例的客户端装配路径进入，不直接启动数据投影或兼容传输对象。

| 要查看的职责 | 随包入口 |
| --- | --- |
| 启动、进入对局及退出的客户端流程 | [流程规格](../Runtime/Game/App/Flow/MobaFlowSpec.md)、[装配源码](../Runtime/Game/App/Flow/Composition) |
| 表现逻辑、Unity 适配及 UI 归属 | [当前视图目录布局](../Document/ViewRuntimeDirectoryLayout.md) |
| 启动菜单、根调试及战斗调试 | [启动与调试入口](../Runtime/Game/App/Flow/Boot/README.md)、[战斗调试边界](../Runtime/Game/Battle/Debug/README.md) |
| 旧版 API 的维护边界 | [兼容定义](../Runtime/Game/Battle/Legacy/README.md)；仅在边界适配，不作为新接入入口 |

View 负责表现与会话流程。表现播放、OnGUI 或本地调试操作不定义权威战斗规则；状态与同步策略仍由示例所用的运行时及宿主契约决定。

## 开战前置与排错

1. 成员点 `Ready` 时，当前正式大厅先提交示例配置选出的完整 loadout，再发送准备请求；`Not Ready` 只撤销准备。同队英雄冲突会拒绝配置；通过自定义宿主更新 loadout 后，看到本人的 `Ready` 被清除时需重新准备。正式大厅的 `Ready` 会重新选择示例 loadout，不是只切一个准备标志。
2. 房主看大厅提示：`Synchronizing the latest room state.` 先等快照更新；`Waiting for players (...)` 查在线人数；`Waiting for ... player(s) to be ready.` 查在线成员准备与英雄选择；`Waiting for server start confirmation.` 表示界面的准备检查已满足但快照尚不允许开始，先查人数约束和完整 loadout。配置开启自动准备或自动开始时仍应看实际房间阶段，不能把自动化当成开战确认。
3. 房主迁移后，由当前 `Owner` 在 `Start Match` 可用时操作。若原房主只是断线、仍留在名单中，服务端仍要求所有名单成员在线。若按钮可点但请求被拒绝，先看错误和最新房间快照，不把本地人数、`Ready` 或房主提示当成服务端已接受。

源码入口：[大厅按钮与提示](../Runtime/Game/App/Flow/Boot/Lobby/FormalLobbyPresenter.cs)和[大厅命令协调器](../Runtime/Game/App/Flow/Boot/Lobby/FormalLobbyCommandCoordinator.cs)。

## 取消加载与重开

1. 加载页的 `Cancel Match Start` 仅房主且没有忙碌的大厅操作时可用。以服务端房间阶段为准：只接受 `Loading`，不接受 `Starting`；按钮可用不保证取消成功。
2. 成员看界面是否从 `Local progress` 回到房间大厅；收到从 `Loading` 或 `Starting` 回到 `Lobby` 的房间变更时，界面会提示取消、超时或成员离开。回到大厅时客户端取消旧轮次的加载任务并释放该阶段的资源；留在房间不等于还在同一加载轮次。
3. 房主等 `Start Match` 可用后手动重开，不要把等待自动开始当成重试步骤。成员按新轮次的加载计划重新上报完成，旧轮次的进度或本地已缓存资源不能代替新上报。取消提示失败时，先看房主身份、房间阶段及版本是否变化；进入 `Starting` 后不再从加载页反复取消。

源码入口：[大厅界面](../Runtime/UI/App/Lobby/FormalLobbyRenderer.cs)和[房间流程控制器](../Runtime/Logic/Flow/Multiplayer/MultiplayerRoomFlowController.cs)。

## 多人离场与恢复

| 所在位置 | 操作与预期 |
| --- | --- |
| 正式大厅的 Lobby / Loading 房间页 | `Leave Room` 发送离房请求，成功后回房间列表；有房间时，`Back` 也须先通过离房检查并成功离房才返回 Starter。按钮不可用或请求失败时先查当前 Room 阶段和操作错误。 |
| 大厅操作失败页 | `Return to Rooms` 刷新列表；若本地仍记录房间，先检查能否离房并执行 Leave，不是绕过战斗阶段的强制退房入口。 |
| 战斗结算页 | `Return to Lobby` 请求本地流程返回，等待战斗 Feature 清理。它不是 `Leave Room`、关房或服务端宿主销毁。开发调试面板的 `Return Lobby` 在 `InMatch` 隐藏，不是正式对局中的退场按钮。 |

实际入口见 [大厅界面](../Runtime/UI/App/Lobby/FormalLobbyRenderer.cs)、[大厅命令协调器](../Runtime/Game/App/Flow/Boot/Lobby/FormalLobbyCommandCoordinator.cs)和[战斗退出协调器](../Runtime/Logic/Flow/BattleFlowExitCoordinator.cs)。

### 断线及排错

| 现象或操作 | 确认项 |
| --- | --- |
| 大厅出现 `Restoring multiplayer session...` 或 `Reconnect` | 前者表示恢复正在进行；后者是自动重试耗尽后的重试入口。重建连接不代表房间成员已恢复。重启后从原账号、原区服进入；启用 `RestoreRoomOnEntry` 才在进入大厅时查询活跃房间，没有活跃房间时刷新列表。 |
| 战斗内用 `Pause Client` 模拟断线 | 在 `Battle Control (FrameSync Demo)` 窗口操作，服务端继续推进。点 `Resume & Catch Up` 重新鉴权、订阅同一战斗的权威帧，并补齐缺失历史；入口见 [战斗控制窗口](../Runtime/Game/Battle/Debug/BattleDebugOnGUIFeature.cs)。 |
| 连接已恢复，但画面或输入仍未恢复 | 先查原房间成员资格和当前战斗代际，再查 [SettledFrame 会话](../Runtime/Game/Battle/Client/Session/Features/Net/MobaSettledFrameSession.cs)的检查点及连续权威帧是否实际消费到订阅给出的恢复目标；[暂停控制器](../Runtime/Game/App/Flow/MobaBattlePauseController.cs)还等待重演结束才解除恢复输入门禁。收到补帧响应不等于追齐。 |
| 窗口报 `Error`，仍显示暂停 | 核对鉴权、订阅及所需历史是否可用。恢复失败保持输入冻结，可用时重试 `Resume & Catch Up`；不会降级为 StateSync 全量快照。整房间遗弃宽限不是个人重连期限。 |

## 观战入口与接入边界

- [正式大厅](../Runtime/UI/App/Lobby/FormalLobbyRenderer.cs)没有独立的观战按钮；`Join` 是请求成为参战成员，已有账号通过原会话恢复。战斗的 `Resume & Catch Up` 也是恢复参战，不会切换为观战。
- 自定义宿主可使用 [BattleSessionFeature.TryStartSpectating](../Runtime/Game/Battle/Client/Session/Features/Net/BattleSessionFeature.Spectator.cs)。调用方提供独立的已鉴权连接、目标战局下发的 SettledFrame 计划，以及与目标战局蓝图一致的世界工厂。观战使用独立世界，只消费权威结算帧，不提交玩家输入；[ShowSpectatorView](../Runtime/Game/Battle/Client/Session/Features/Presentation/BattleSessionFeature.Projection.cs) 是单独的表现挂载接口，不是大厅按钮。
- 启动成功只表示订阅和本地驱动已建立。确认画面追上时，要看帧零检查点与后续连续权威帧是否已经应用；缺失帧不会用空输入补齐。遇到断线或历史不可用，检查 `SpectatorFault`，重新观战需要用新连接启动，不回退到旧流。结束时等待 `StopSpectatingAsync` 清理本地订阅回调和观战世界；调用方负责关闭其传入的连接。

## 对局录制

在 `BattleRunModeConfig` 中将运行模式选为 `Record`，再选择录制范围：

- `InputsAndHashes`（默认）：写入优化二进制 `.bin`，保留输入与调用链能提供的哈希，不写快照。需要与原对局一致的开局配置才能从头重演。
- `WithSnapshots`：在同样的输入和哈希上追加录制链收到的快照；可选二进制 `.bin` 或用于排查的 JSON。不请求额外快照，不改变同步模式、世界恢复或检查点语义。

本入口使用内置 codec，不读取或修改进程级覆盖。现有内置 `.bin` / JSON 回放仍可读；早期通过外部安装器产出的 MemoryPack 文件须交给匹配的 codec，不属于本入口的格式契约。成功关闭并写入文件时，`[BattleRecord]` 日志报告实际 codec、轨道范围和各轨条数。

## StateSync 显式预测宿主的生命周期

此入口供受控测试宿主显式装配，不会让正式大厅或普通 HUD 自动启用技能预测。在同一执行线上，由同一个 `AuthoritativeStateRecoveryRuntime` 负责开代、绑定候选和输入、确认伤害订阅及结束；不要在业务模块另存 pending、终结水位或恢复时钟。内部准入观测用于区分全量门禁、覆盖不足、未协商和退役，不能替代具体领域的恢复预检。

宿主必须先成功提交权威状态，再交付同次覆盖与终结证明。缺少证明时保留尚未终结的输入，停止候选不撤销权威提交；暂停也不代表输入 epoch 已结束。只有原有限配方与协商版本可进入技能恢复，未知模块保持拒绝。

结束时使用原 `StopAsync` 等待代际持有的恢复执行和清理结果。输入退订、伤害退订和候选释放各自独立，异常不会跳过其余资源，重复结束不会再次释放旧资源。清理回调若开始新代，旧结果及旧清理不能修改新绑定；结构摘除期间重入开代会明确拒绝。同步 `Dispose` 保留异步观察和异常日志，不能用它声称异步恢复已经结束。该合同只约束 StateSync 宿主，不改变 FrameSync 的检查点及权威输入时钟。

源码入口：[权威恢复宿主](../Runtime/Game/Battle/Client/Session/Features/StateSync/AuthoritativeStateRecoveryRuntime.cs)。本节事实基线为 2026-12-07 的 N5-A：正式恢复入口 Unity 108/108，另有本地独立服务器＋双 TCP 27/27（StateSync 25、FrameSync 2，含双连接实际热调）。两种证据分列，TCP 场景不经过本 Unity 绑定；不覆盖双 Unity、普通 HUD 自动装配、Player/AOT 或规模性能。

2026-12-07 增补：宿主内部 `CommittedTiming` 只观测成功权威提交的身份、Tick、原始服务器 ticks 和本地单调处理时间；相邻间隔不跨代际、流或全量恢复门禁。它不包括宿主入口前的传输排队，不是服务器当前 Tick、输入确认或正式预测时钟，也不改变 HUD 启用规则。失败/重复快照不会更新观测，结束宿主即清空；时间异常只撤下诊断，不阻断普通权威同步。


### StateSync 显式网络 HUD 接线

`BattleSessionFeature.AttachHostedNetworkHudBattleCast` 仅供显式有限配方宿主调用，须先选择 StateSync scoped 输入/技能恢复并完成版本、配置指纹和主控身份协商。世界工厂每次返回独立候选。入口装配失败会撤下本次绑定；不是正式大厅的自动启用开关。

绑定后设备和 HUD 在每次 Update 只采样一次，原固定步入口不再重复推进此候选；每次 Update 总共最多五个 Tick。目标来自同次成功权威提交的本地入口与新鲜 RTT，不能把网络工具中的上下行延迟传给预测器。`CommittedTiming` 仍只用于诊断。

原输入账本同时追踪可预测命令和权威屏障。GM、Release/Cancel 等未获预测资格的输入走权威路线；屏障未被合法连续终结覆盖时暂停候选，未知载荷不进入重演。暂停预测不等于禁止权威提交；容量不足时不消费新手势，待合法终结释放空间。发送故障保留原账本并停止当前绑定，应沿原会话生命周期排错或重新装配，不能清空 pending 来假装恢复。

当前接点尚未完成双独立 Unity/HUD 验收；普通房间、任意英雄及活动 Trigger 不因接口存在而获得预测资格。该接点只改变 StateSync 选择的输入路线，不改变 FrameSync 的提交、检查点或时钟合同。

联网有限配方每局选择一个主控施法端，另一端验证权威 Buff/HUD；交换施法端使用新对局，不能让当前仅覆盖本地主控的恢复器接纳远端活动上下文。验收同时采样确认前活动、实际 pending 重演、运动期间主视图姿态、HUD 实例去重和到期撤下；仅收到权威 Buff 或显示图标不代表预测成功。

候选装配可显式复用本次会话的不可变配置文本描述。配方覆盖在独立解码后执行，各候选持有自己的 DTO、运行表和 Trigger 数据库；资源内容变化使描述失效，容量超限及坏描述返回原加载路径。该优化不复用世界、Cue、黑板或可变配置对象，也不改变恢复资格及 500ms 静默预算。

联网有限配方候选同时显式提供会话私有的 Trigger Runtime 文档持有者：单文档最多 2Mi UTF-16 代码单元，整个来源版本最多 256 项/8MiB。每次重新核对来源顺序、目录名单和精确内容；缺失、变化、失败或超限使旧版本失效。目录保持原聚合算法，各候选仍通过正式工厂绑定自身 Cue 与全局/Owner 黑板；默认 FrameSync、服务器及普通房间不启用该持有者。解析复用减少的成本须由实际联网恢复测量验收，不能替代确认前预测活动和 pending 重演证据。

本地合同已覆盖 v3/v4 输入封套使用原分配器、HUD 一次消费、GM 在等待时钟时提交、错误玩家拒绝、封装期间换代停止发送，以及绑定退役后撤下 HUD 和普通输入路由。封装期间换代返回未提交，已封存账本仍按旧代生命周期清理；同步/异步发送失败不伪装成权威终结。这些用例使用 StubConnection，不能作为正式房间或双 Unity 联机证据。
