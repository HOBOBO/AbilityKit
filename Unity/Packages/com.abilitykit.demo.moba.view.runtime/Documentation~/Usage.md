# MOBA View Runtime 使用与源码导航

> 文档类型：使用指南
> 适用范围：`com.abilitykit.demo.moba.view.runtime`；多人加载、离场、恢复和观战边界针对已装配 Starter、Gateway 和远端 SettledFrame 战斗的示例。
> 核校状态：部分核校；已核对开战前置、加载取消与重开、离场、重连、权威帧追赶和观战接口，未运行 Unity 或联机验收。
> 事实基线：2026-11-27（仅多人开战前置、加载取消与重开、离场、恢复与观战）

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
