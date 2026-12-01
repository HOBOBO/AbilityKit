# 12.2 Gateway、Room 与 Battle 主链路设计

> 文档类型：服务端请求编排、房间状态机与战斗提交设计
> 事实基线：2026-08-16
> 协议口径：正式 TCP 客户端走 staged loading；HTTP/Admin/Sandbox 直启属于兼容或受控入口
> 部分核校（2026-11-27）：复核开战入口、加载屏障、提交与失败边界（§3、§5–6、§11 的相关段落）；不更新其余章节的历史事实基线。本轮为源码核校，未运行联机链路。
> 同日续核：§8 的中途加入、重连、清理与两类同步恢复入口，证据仅限源码及现有调用链。
> 同日续核：§8.3 区分主动退出、房主关闭和遗弃回收，注明可验证的资源边界。
> 同日续核：§8.4 核对玩法终局、结果可见性、客户端退场与服务端宿主销毁的分界。

## 1. 能力定位

本篇解释一次服务器玩法流程如何从 Gateway 进入 Orleans，再落到 RoomGrain 和 BattleLogicHostGrain。重点不是协议字段罗列，而是状态归属和职责分界：

1. Gateway 负责接入、路由、会话上下文和错误映射。
2. RoomDirectoryGrain 负责房间目录和房间摘要。
3. RoomGrain 负责成员、准备、玩法房间状态、战斗启动、late join 和关闭。
4. BattleFrameSyncGrain 负责帧同步 relay 型战斗的时钟与 observer。
5. BattleLogicHostGrain 负责权威 BattleWorld、输入缓冲、Tick、状态同步推送和诊断。
6. ServerGameplayModuleCatalog 决定不同 RoomType 走哪种同步模板和运行时。

## 2. 源码入口

| 主题 | 源码入口 | 说明 |
|------|----------|------|
| Gateway 路由 | `Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Core/GatewayRequestRouter.cs` | opCode 到 handler，超时和异常映射 |
| Handler 注册 | `Server/Orleans/src/AbilityKit.Server.Analyzers/Generators/Gateway/GatewayHandlerRegistrationGenerator.cs` | GatewayHandlerAttribute 生成注册代码 |
| 房间目录 | `Server/Orleans/src/AbilityKit.Orleans.Grains/Rooms/RoomDirectoryGrain.cs` | Create/List/Notify/Remove Room |
| 房间 Grain | `Server/Orleans/src/AbilityKit.Orleans.Grains/Rooms/RoomGrain.cs` | Join/Ready/Command/BeginLoading/ReportAssetsLoaded/CancelLoading/Tick/LateJoin/Close |
| 房间状态机 | `Server/Orleans/src/AbilityKit.Orleans.Grains/Rooms/RoomStateMachine.cs` | BeginLoading/ReportAssetsLoaded/CancelLoading/PrepareCommit/CommitBattleStarted/RollbackBattleCommit 纯函数转换 |
| 房间生命周期 | `Server/Orleans/src/AbilityKit.Orleans.Grains/Rooms/RoomLifecyclePolicy.cs` | Lobby/Loading/Starting/InBattle/Closing/Closed/Expired |
| 房间线协议模型 | `Server/Orleans/src/AbilityKit.Orleans.Contracts/Rooms/RoomModels.cs` | RoomSummary、RoomSnapshot、RoomMemberState、RoomPhase 与请求/响应模型 |
| 房间持久状态 | `Server/Orleans/src/AbilityKit.Orleans.Grains/Persistence/RoomPersistentState.cs` | Grain 内部持久化成员、玩法状态、启动代次、Battle commit 与命令去重记录 |
| 加载请求模型 | `Server/Orleans/src/AbilityKit.Orleans.Contracts/Rooms/RoomLoadingModels.cs` | BeginLoadingRequest、ReportAssetsLoadedRequest、CancelLoadingRequest |
| InitSpec 哈希 | `Server/Orleans/src/AbilityKit.Orleans.Grains/Rooms/RoomBattleInitSpecHasher.cs` | BattleInitParams 稳定哈希计算 |
| RoomStateChanged 推送 | `Server/Orleans/src/AbilityKit.Orleans.Grains/Rooms/RoomStatePushBuilder.cs` | 构建 RoomStateChanged push payload（Grains 内联映射，不依赖 Gateway mapper） |
| 战斗路线 | `Server/Orleans/src/AbilityKit.Orleans.Grains/Rooms/RoomFrameSyncRoute.cs` | FrameSync 与 BattleRuntime 启动决策 |
| 战斗主机 | `Server/Orleans/src/AbilityKit.Orleans.Grains/Battle/BattleLogicHostGrain.cs` | 权威战斗世界和状态推送 |
| 玩法模块 | `Server/Orleans/src/AbilityKit.Orleans.Grains/Gameplay/ServerGameplayModuleCatalog.cs` | RoomAdapter、BattleRuntimeAdapter、WorldBlueprint 注册 |
| Gateway 加载 Handler | `Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Handlers/BeginLoadingHandler.cs`、`ReportAssetsLoadedHandler.cs`、`CancelLoadingHandler.cs`、`GetSnapshotHandler.cs` | opCode 112-115 请求处理 |
| StartBattle 废弃 Handler | `Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Handlers/StartRoomBattleHandler.cs` | opCode 106 固定返回 Conflict |
| Wire 映射 | `Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Handlers/RoomGatewayWireMapper.cs` | wire DTO ↔ Grain 请求映射（含 BeginLoading/ReportAssetsLoaded/CancelLoading） |

## 3. 请求主链路

正式多人模式启动流程采用分阶段协议，取代旧的直接 `StartBattle`。主链路覆盖 Lobby 准备、加载屏障、最后上报即时 commit 与状态推送：

```mermaid
sequenceDiagram
    participant Client as TCP Client or Smoke
    participant Gateway as Gateway Pipeline
    participant Router as GatewayRequestRouter
    participant Handler as Gateway Handler
    participant Directory as RoomDirectoryGrain
    participant Room as RoomGrain
    participant Battle as BattleLogicHostGrain
    participant Frame as BattleFrameSyncGrain

    Client->>Gateway: TCP create or join
    Gateway->>Router: opCode, seq, payload, session context
    Router->>Handler: HandleAsync
    Handler->>Directory: CreateRoom
    Directory->>Room: InitializeAsync
    Handler->>Room: Join, SetLobbyReady, GameplayCommand (PickHero)
    Client->>Handler: TCP BeginLoading through Gateway
    Handler->>Room: BeginLoadingWithResultAsync
    Note over Room: 冻结 roster, LaunchGeneration++, 设 LoadingDeadline
    Room-->>Client: RoomStateChanged push (phase=Loading, revision)
    Client->>Handler: TCP ReportAssetsLoaded through Gateway
    Handler->>Room: ReportAssetsLoadedWithResultAsync
    Note over Room: 标记成员 AssetsLoaded, 幂等
    opt 屏障满足，进入 Starting/Pending
        Room->>Room: 当前调用内 CommitBattleAsync / PrepareCommit
        opt 路线需要权威世界
            Room->>Battle: InitializeBattleWithResultAsync
            Battle-->>Room: WorldStartAnchor and optional InitialCheckpoint
        end
        opt 初始化尚未失败且路线需要 FrameSync
            Room->>Frame: InitializeAsync with optional InitialCheckpoint
        end
        opt 初始化和房间提交成功
            Room->>Room: Persist InBattle/Committed
            Room-->>Client: RoomStateChanged push (InBattle)
        end
    end
    Handler->>Room: GetSnapshotAsync
    Handler-->>Client: WireRoomOperationRes through Gateway
```

### 3.1 开战入口与可观察结果

| 入口 | 执行者与前置 | 看什么结果 |
| --- | --- | --- |
| 正式 TCP：`BeginLoading`（112）→ `ReportAssetsLoaded`（113） | Gateway 校验会话并调用 `RoomGrain`；房主发起，锁定名单成员按当代 manifest 上报完成 | 判断 `WireRoomOperationRes.Success/Applied/ErrorCode` 和 `Snapshot.Phase`。传输层 `Ok` 只表示 handler 回了业务结果，不等于请求已应用或已开战 |
| 旧 TCP `StartBattle`（106） | [StartRoomBattleHandler](../../../Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Handlers/StartRoomBattleHandler.cs) 固定返回 `Conflict`，不调用 `RoomGrain` | 收到的是迁移提示，不会进入战斗提交 |
| 兼容直启：`POST /api/rooms/start-battle`、`POST /api/admin/rooms/start-battle`，以及 `ShooterSandboxGrain` 内部调用 | 都调用 `RoomGrain.StartBattleAsync`。先校验房主；已有 battleId 时返回既有结果，否则要求房间仍对大厅操作开放（`Lobby`），并通过玩法 `CanStart` | 成功返回战斗标识与起始锚点。新一轮以 `LegacyStartBattle` 直接进入 `Starting` 并共用 commit；不等 roster 加载完成，也不是 `Starting` 阶段的恢复入口 |

判断阶段看 Room 快照或 `RoomStateChanged`；缺失推送时可通过 `GetSnapshot`（115）重新读取。客户端看到的 `InBattle` 与战斗标识对应 Room 内部提交完成，不代表客户端已订阅战斗流或应用初始权威数据。正式 Shooter 的后续交接见 [Unity 接入路径](../09-ImplementationExamples/Shooter/03-GatewayOrleansSmoke.md#21-正式-unity-路径)。

### 3.2 大厅开战前置与拒绝条件

正式 TCP 的 `Start Match` 发起 `BeginLoading`，不调用兼容直启。要分开看**客户端按钮、玩法可开始状态、Room 是否接受请求**：

| 检查层 | 当前行为 |
| --- | --- |
| 客户端按钮 | [Shooter](../../../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Documentation~/Multiplayer.md#开战前置与排错)用本地大厅阶段、操作忙碌、房主身份和快照 `CanStart`；[MOBA](../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Documentation~/Usage.md#开战前置与排错)另外按连接、快照新鲜度、在线人数与准备/英雄状态计算展示。自动开始走各自的示例策略，不保证与手动按钮的可用条件完全相同。 |
| 玩法条件 | `RoomSnapshot.CanStart` 来自玩法适配器，而成员的 `Ready`/`LobbyReady` 来自 Room 成员状态。[Shooter 适配器](../../../Server/Orleans/src/AbilityKit.Orleans.Grains/Gameplays/Shooter/Rooms/ShooterRoomGameplayAdapter.cs)要求达到玩法最低人数且全员玩法 `Ready`；[MOBA 适配器](../../../Server/Orleans/src/AbilityKit.Orleans.Grains/Gameplays/Moba/Rooms/MobaRoomGameplayAdapter.cs)还要求人数在上下限内及完整 loadout（队伍、英雄、等级、属性、普攻和技能）。配置请求另检查同队英雄冲突。 |
| 服务端准入 | [RoomGrain.BeginLoadingWithResultAsync](../../../Server/Orleans/src/AbilityKit.Orleans.Grains/Rooms/RoomGrain.cs)未命中命令去重时先查 `ValidateBeginLoading`（失败为 `InvalidOperation`），再由 [RoomStateMachine.BeginLoading](../../../Server/Orleans/src/AbilityKit.Orleans.Grains/Rooms/RoomStateMachine.cs)按顺序检查 `Lobby`、当前房主、可选 `ExpectedRevision`、名单非空且全员在线；分别可能返回 `InvalidPhase`、`NotOwner`、`RevisionConflict` 或 `InvalidOperation`。两套正式客户端都会带当前房间版本。实际进入 `Loading` 才意味着本轮开始。 |

成功提交玩法配置会重置**该成员**的 `LobbyReady`，失败不提交这次变更；并非整个阵容都取消准备。当前 MOBA loadout 更新保留玩法槽位自己的 `Ready`，[`MobaRoomState`](../../../Unity/Packages/com.abilitykit.demo.moba.host/Runtime/Moba/Shared/Room/MobaRoomState.cs) 与 Room 成员准备位在重新准备前可能不一致，不能用 `CanStart` 单独替代成员准备状态。正式 MOBA 的 `Ready` 先配置再发准备请求，把两步的结果分别检查。本节记录现状，不把统一两种准备位当成已实现机制。

房主断线会标记离线但保留成员资格；有在线候选时迁移给最早加入的在线成员，原房主重连不会覆盖仍在线的新房主。主动离房会移除成员并按剩余在线名单选择房主；新房主仍需重新核对当前名单、在线状态和版本。对应状态机用例与 MOBA 大厅呈现用例仅是源码交叉证据，不能代替多人端到端验证。

## 4. Gateway 路由设计

GatewayRequestRouter 的职责很克制：

| 行为 | 说明 |
|------|------|
| 根据 opCode 取 handler | 未注册返回 UnhandledOpCode |
| 为请求创建 timeout token | RequestTimeoutMs 大于 0 时自动 CancelAfter |
| 调用 handler.HandleAsync | 传入 GatewayRequest 和 GatewaySessionContext |
| 捕获超时 | 转换为 GatewayStatusCode.Timeout |
| 捕获异常 | 转换为 GatewayStatusCode.Exception |

这意味着业务错误不应依赖异常穿透到 transport 层。Room/Gateway 层需要把可预期失败映射成明确状态码或 HTTP error response。

## 5. RoomGrain 状态机

RoomGrain 内部状态由几个关键字段构成：

| 字段 | 含义 |
|------|------|
| `_summary` | 房间摘要，包含 RoomId、RoomType、Owner、MaxPlayers 等 |
| `_directoryKey` | RoomDirectoryGrain 的 key，用于通知房间列表变化 |
| `_gameplay` | 当前 RoomType 对应的 IRoomGameplayAdapter |
| `_gameplayState` | 玩法房间阶段状态，例如英雄选择、准备、loadout |
| `_members` | 房间成员、在线状态、bot 状态、AssetsLoaded 标记 |
| `_closed` | 房间是否对大厅动作关闭 |
| `_battleId` | 已启动战斗 ID，当前用 RoomId 作为 battleId |
| `_worldId` | 战斗世界 ID |
| `_worldStartAnchor` | 客户端对齐服务器世界时间的锚点 |
| `Launch` (`RoomLaunchPersistentState`) | 启动代际：`Generation`（只增不减）、`ManifestVersion`、`LoadingDeadlineUnixMs`、`LaunchManifestHash` |
| `BattleCommit` (`RoomBattleCommitPersistentState`) | 战斗提交状态：`CommitId`、`InitSpecHash`、`Status`、`BattleId`、`WorldId`、`WorldStartAnchor`、`AttemptCount`、`LastError`、`Generation` |
| `Revision` | 房间状态单调递增版本号，每次状态变更 +1，用于乐观并发与 push 排序 |
| `LastEventSequence` | 事件序列号，用于客户端检测 push 缺口（gap） |
| `_abandonedRoomCleanupTimer` | 全部真实客户端离线后的单次宽限 timer；状态持久化/恢复后重算 |

下图只画启动相关转换；Room 生命周期的开放和清理规则另见 §8：

```mermaid
stateDiagram-v2
    [*] --> Lobby
    Lobby --> Loading: BeginLoading (owner, roster frozen, Generation++)
    Loading --> Starting: last member ReportAssetsLoaded (immediate commit)
    Lobby --> Starting: compatibility StartBattle (no loading barrier)
    Starting --> InBattle: CommitBattleStarted (idempotent Battle init)
    Loading --> Lobby: CancelLoading or Tick timeout (keep Generation)
    Starting --> Starting: CommitRetry below attempt limit
    Starting --> Lobby: CommitFailed (limit reached or forced rollback)
```

各阶段语义：

| 阶段 | 允许的动作 | 不变量 |
|------|-----------|--------|
| Lobby | Join、SetLobbyReady、PickHero、BeginLoading（owner） | roster 可变；`IsOpenForLobbyActions=true` |
| Loading | ReportAssetsLoaded、CancelLoading（owner） | roster 冻结；`LaunchGeneration` 已递增；`LoadingDeadlineUnixMs` 已设置 |
| Starting | 完成屏障的上报调用内提交；仍为 Pending 时须有实际入口再触发；CancelLoading 不允许 | `BattleCommit.Status=Pending`；首次写入的 CommitId/InitSpecHash 在尝试期间保留 |
| InBattle | SubmitBattleInput、LateJoin、Reconnect | `BattleCommit.Status=Committed`；battleId/worldId 已确定 |
| Closing | 主动退出后无人或无在线房主候选时可达 | Leave 路径移出目录并请求停用；不等于 `Closed` 或战斗已销毁 |
| Closed | 房主关闭可直接写入该阶段 | Room 写入终态并清理目录和映射；不等于删除持久记录或销毁战斗 |
| Expired | 遗弃回收后在当前 activation 内设置 | `AllClientsDisconnectedTimeout`；按已提交战斗标识销毁宿主，并移除映射、目录和持久状态，见 §8.3 |

### 5.1 加载屏障与即时提交

正式流程用加载屏障取代直接 `StartBattle`，确保所有成员在进入战斗前完成资源加载：

```mermaid
flowchart TB
    Lobby[Lobby phase] --> Begin[owner: BeginLoading]
    Begin --> Freeze[冻结 roster, Generation++, 设 LoadingDeadline]
    Freeze --> Loading[Loading phase]
    Loading --> Report[每个成员: ReportAssetsLoaded]
    Report --> CheckAll{所有成员 AssetsLoaded?}
    CheckAll -->|否| Wait[等待或 Tick 检查超时]
    Wait --> Report
    CheckAll -->|是| Starting[Starting phase, BattleCommit=Pending]
    Starting --> Commit[当前上报调用内立即 CommitBattleAsync]
    Wait -->|超时| Timeout[LoadingDeadline 到期]
    Timeout --> BackLobby[回 Lobby，保留 Generation]
    Loading --> Cancel[owner: CancelLoading]
    Cancel --> BackLobby
```

关键设计点：

| 机制 | 语义 |
|------|------|
| LaunchGeneration 隔离 | 新的 `BeginLoading` 递增 `Generation`；取消和加载超时只重置本轮屏障，保留代次。按阶段及代次区分旧请求，见[取消加载与重开](#511-取消加载与重开) |
| roster 冻结 | 开始时校验名单非空且全在线，锁定本轮 roster。加载期间若有成员有效离开，当前加载轮次结束，不会缩小名单后继续提交 |
| 进度与完成 | `ReportLoadingProgress` 更新进度，即使到 100% 也不代表完成；屏障要求名单内每个成员用 `ReportAssetsLoaded` 标记完成且匹配本轮 manifest 版本与哈希 |
| 超时回 Lobby | `TickAsync` 执行时若已超过 `LoadingDeadlineUnixMs`，将 `Loading` 回退到 `Lobby`，不递增 `Generation` |
| owner 迁移 | owner 离线且仍有在线成员时，按 `JoinOrdinal` 选择最早在线成员；若所有成员都离线则保留原 owner，等待其重连或遗弃清理。显式 Leave 则从剩余在线成员中选择 owner |
| RoomStateChanged push | 房间通知链尝试向在线成员推送 `RoomStateChanged`（opCode 9004），携带 phase、revision、LaunchGeneration、battle identity；不保证每个变更都被客户端收到 |

正常推进不等待 Tick：最后一个成员的上报使房间进入 `Starting/Pending`，同一次调用立即尝试提交。若提交方法正常返回，Grain 用最新持久状态决定本次上报的业务结果：只有 `InBattle/Committed` 才返回本次提交成功；否则返回失败并带提交错误。若调用抛异常则由 Gateway 映射。未满足屏障的上报或进度成功不代表房间已提交。

当前没有可依赖的 Tick 自动补偿：`RoomGrain.TickAsync` 虽然保留 `Starting/Pending` 的提交分支，但 [RoomStateMachine.Tick](../../../Server/Orleans/src/AbilityKit.Orleans.Grains/Rooms/RoomStateMachine.cs) 对该阶段返回 `NoChange`，上层会提前返回。Loading 超时也指 `TickAsync` 被调用时执行的规则，不是房间存在独立 Loading 定时器。若仍为 `Starting/Pending`，未命中命令去重且得到成功状态机结果的加载上报可以再次触发提交，即使该次状态机结果没有变更；重放相同已记录的 `(AccountId, CommandId)` 只回放结果。这里描述的是服务端条件，不代表客户端已实现自动重试。

#### 5.1.1 取消加载与重开

| 时点 | 当前行为与排查依据 |
| --- | --- |
| 房主取消 | [CancelLoadingHandler](../../../Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Handlers/CancelLoadingHandler.cs) → `RoomGrain.CancelLoadingWithResultAsync` → `RoomStateMachine.CancelLoading`。未命中命令去重时，仅 `Loading` 且请求者为房主才接受；提供的 `ExpectedRevision` 不匹配时返回 `RevisionConflict`。已在 `Starting` 或已回 `Lobby` 则是 `InvalidPhase`，不能用重复取消中断提交。 |
| 取消或 Tick 超时回到 Lobby | `ResetToLobby` 清空锁定名单、截止时间、manifest 和成员加载进度/完成标记，保留成员及其 `LobbyReady`，也保留当前 `LaunchGeneration`。同代有效格式的进度或完成上报若此时才到达，由 `Lobby` 阶段拒绝。 |
| 再次开始 | `BeginLoading` 重新校验可开战条件、冻结名单、分配新代次；此后上轮格式合法的进度和完成上报在状态机内返回 `NoChange`，不把旧完成计入新屏障。区分 `InvalidPhase`、`RevisionConflict` 和 `NoChange`，不要只看 Gateway 外层响应成功。 |

请求成功与成员视图更新是两个观察点：变更落库后才触发房间通知，仍要比对成员看到的阶段、`RoomRevision` 和新 `LaunchGeneration`。现有 [RoomStateMachineTests](../../../Server/Orleans/src/AbilityKit.Orleans.Grains.Tests/Rooms/RoomStateMachineTests.cs) 覆盖房主取消保留代次、非房主/错误阶段拒绝、Tick 超时和旧代次完成上报；这些断言不验证正式界面、推送到达或加载任务收尾。

### 5.2 幂等 Battle commit

Starting 阶段的 Battle 初始化采用幂等 commit，避免重复创建战斗世界：

| 概念 | 说明 |
|------|------|
| CommitId 格式 | `roomId:LaunchGeneration`（首次 commit 时确定，后续不可变） |
| InitSpecHash | 由 `RoomBattleInitSpecHasher.Compute(BattleInitParams)` 计算，对战斗初始化参数做稳定哈希 |
| AlreadyInitialized 幂等 | Room 保存 CommitId；Battle Host 按 battleId 定位，已有世界时检查已存与请求的 InitSpecHash（两者均非空且不同时拒绝），否则复用既有锚点与可选初始检查点。Battle Host 不用 CommitId 做校验 |
| CommitId 冲突 | Room 的 `PrepareCommit` 若发现已存 CommitId 与请求不同则拒绝覆盖 |
| HashMismatch rollback | Battle 返回 `InitSpecHashMismatch` 时强制按上限 1 回退：`Lobby / CommitFailed`，清理本轮名单、加载标记和提交身份，不在此步递增 `Generation`；下一次 `BeginLoading` 才递增 |
| AttemptCount 重试 | 进入普通回滚分支时增加失败计数；小于 3 时保留 `Starting/Pending`、记录 `CommitRetry`，达到 3 时按 `Lobby / CommitFailed` 收束。阈值不是自动重试调度，也不覆盖所有异常 |

commit 流程源码入口：[RoomGrain](../../../Server/Orleans/src/AbilityKit.Orleans.Grains/Rooms/RoomGrain.cs) 的 `CommitBattleAsync` → `ExecuteCommitAsync` / `RollbackCommitAsync`，状态转换由 `RoomStateMachine.PrepareCommit` / `RoomStateMachine.CommitBattleStarted` / `RoomStateMachine.RollbackBattleCommit` 计算。

## 6. 房间启动战斗路线

正式流程由 `Starting` 阶段的提交触发（见 [5.2 幂等 Battle commit](#52-幂等-battle-commit)）。`RoomGrain.ExecuteCommitAsync` 根据 RoomType 和同步模板决定启动哪类宿主。

| 路线 | 条件 | 启动对象 | 说明 |
|------|------|----------|------|
| Frame relay only | runtime mode 是 `FrameRelayOnly` | BattleFrameSyncGrain | 只负责帧时钟与帧包 relay，不创建权威 BattleWorld |
| Battle world | profile 要求 Battle runtime | BattleLogicHostGrain | 创建权威世界，接收输入，Tick 后推送状态 |
| Battle world + frame sync | runtime mode 是 `BattleWorldWithFrameSync` | 先 BattleLogicHostGrain，后 BattleFrameSyncGrain | Room 将 runtime 返回的可选 `InitialCheckpoint` 传给帧同步初始化；帧时钟推进 runtime。MOBA 默认模板属于该路线 |
| Unsupported template | 模板不在 profile 中 | Room 路由到 Battle runtime，由 Battle 初始化拒绝 | `UnsupportedSyncTemplate` 走普通失败分支；如达到尝试上限，回到 Lobby，不回 Loading |

路线由 RoomFrameSyncRoute 计算，输入来自 ServerGameplayModuleCatalog 的 sync profile。

兼容入口与正式 TCP 的前置和结果见 [§3.1](#31-开战入口与可观察结果)。共享 commit 不改变会话的主同步模式，FrameSync 的 `InitialCheckpoint` 也不等价于 StateSync 初始全量快照。

## 7. BattleLogicHostGrain 运行流程

BattleLogicHostGrain 是权威战斗主机。它包含四个关键子系统：

| 子系统 | 职责 |
|--------|------|
| BattleHostState | 当前 worldId、battleId、frame、tickRate |
| BattleInputBuffer | 按 accepted frame 缓冲输入 |
| BattleTickDriver | 每 Tick 提交输入并推进运行时世界 |
| BattleSnapshotPublisher | 给 StateSync observer 推送 full/delta snapshot |

```mermaid
flowchart TB
    Init[InitializeBattleAsync]
    Resolve[Resolve ServerGameplayModule and SyncTemplate]
    Adapter[Create IBattleRuntimeSession]
    Start[RuntimeSession.Start]
    Cleanup[StopBattleRuntime and DestroyBattleWorld]
    Timer[Register Orleans Timer]
    Input[SubmitInputAsync]
    Schedule[BattleInputFrameScheduler]
    Buffer[BattleInputBuffer]
    Tick[OnTickAsync]
    RuntimeInput[RuntimeSession.SubmitInputs]
    RuntimeTick[RuntimeSession.Tick]
    Snapshot[CreateStateSyncPush]
    Observers[StateSyncObserverGrain]
    Destroy[DestroyAsync]

    Init --> Resolve --> Adapter --> Start --> Timer
    Start -->|failed| Cleanup
    Input --> Schedule --> Buffer
    Timer --> Tick
    Tick --> RuntimeInput
    Buffer --> RuntimeInput
    RuntimeInput --> RuntimeTick
    RuntimeTick --> Snapshot --> Observers
    Destroy --> Adapter
```

## 8. Late Join 与 Reconnect

先区分三个独立状态：**成员**由 Room 持久状态决定，`account → room` 是查找索引；**连接**由 Gateway 的 `connectionId`、会话绑定及各类推送订阅管理；**战斗恢复**由客户端按当前同步模式另行订阅和恢复。任一层成功都不能替代下一层。

| 入口 | Room 当前行为 | 返回与限制 |
| --- | --- | --- |
| [RestoreRoom](../../../Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Handlers/RestoreRoomHandler.cs) | 按会话账号查 account-room mapping，再调用 `RoomGrain.RestoreAsync`。只恢复已知成员在线状态，不创建成员 | `InBattle` 返回 `Reconnect`，非战斗返回 `TeamLobby`；没有 mapping 时返回无活动房间，Grain 返回无活动房间时清理对应 mapping。外层 `Ok` 不等于找到房间 |
| [JoinRoom](../../../Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Handlers/JoinRoomHandler.cs)：`InBattle` 的已有成员 | 恢复该成员在线状态，不再次调用 Battle Host 加入玩家 | 返回 `Reconnect`；成功后 Gateway 更新 mapping、连接上下文并尝试绑定 Room 推送 |
| `JoinRoom`：`InBattle` 的新成员 | 先检查容量，在局部副本准备成员和玩法状态；适配器提供 `PlayerInitInfo` 时调用 `BattleLogicHostGrain.JoinPlayerAsync`，然后才持久化 Room | 返回 `LateJoin`。远端明确拒绝时对局部玩法状态执行 `Leave`，不提交成员；这不是跨 Grain 事务。若无 battleId 或适配器未给出玩家初始化参数，会跳过远端加入，不能只凭 `LateJoin` 推断战斗世界已新增玩家 |

[RoomGrain](../../../Server/Orleans/src/AbilityKit.Orleans.Grains/Rooms/RoomGrain.cs) 的 `RestoreAsync`、`JoinExistingBattleAsync` 分别处理这两类路径。成功恢复或加入时，Room 推送绑定只用于房间状态；不恢复 StateSync 或 FrameSync 战斗流，也不证明客户端已确认首帧。

### 8.1 连接关闭、离线宽限与遗弃清理

连接关闭不等价于业务 Leave。[GatewayTransportHandler.OnClosed](../../../Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Core/GatewayTransportHandler.cs) 取消该连接的请求队列并尝试投递成员清理，随后注销连接并通知 FrameSync、StateSync、Room 各自清理绑定。账号是否已绑定到其他连接，会在**入队前**与**任务开始时**各检查一次；[GatewayRoomMembershipService](../../../Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Core/GatewayRoomMembershipService.cs) 再检查账号当前 mapping 是否仍指向旧连接记录的房间。它们是执行前的防护，不是跨 Gateway/Grain 的原子连接交接。

身份仍匹配时，Gateway 只调用 `MarkOfflineWithResultAsync()`：

1. `MarkOfflineWithResultAsync` 本身保留成员和 mapping；能否恢复取决于房间和成员是否仍存在，不是每个玩家独立获得固定一分钟重连窗口。
2. 离线 owner 若还有在线 peer，owner 立即转移给最早加入的在线成员，但原 owner 仍是离线成员。
3. `NotMember` 表示 mapping 已陈旧，Gateway 才尝试按账号和旧 roomId 清除这条 mapping。
4. 显式 Leave 走独立命令，有阶段限制，不能用断线处理替代，见 §8.3。

`AbandonedRoomCleanupPolicy` 只在房间非 Closing/Closed/Expired、至少存在一个非 Bot 客户端、且所有非 Bot 客户端都有离线时间时生效。截止时间是最后一名真实客户端离线时间加 1 分钟；在线 Bot 不会阻止清理。任一客户端重连会清除其 `OfflineSinceTicks`，timer 随持久化状态刷新而取消或重算。

```mermaid
sequenceDiagram
    participant Transport as GatewayTransportHandler
    participant Membership as GatewayRoomMembershipService
    participant Room as RoomGrain
    participant Battle as BattleLogicHostGrain
    participant Frame as BattleFrameSyncGrain
    participant Stores as Mapping Directory RoomStore

    Transport->>Transport: cancel request queue and enqueue cleanup if not rebound
    par connection cleanup
        Transport->>Transport: unregister connection and close push bindings
    and queued membership cleanup
        Transport->>Membership: run task if account not rebound
    end
    Membership->>Membership: verify current room mapping
    Membership->>Room: MarkOfflineWithResultAsync
    Room->>Room: persist offline state and schedule grace timer
    alt client reconnects before deadline
        Room->>Room: Reconnect and cancel cleanup condition
    else all real clients remain offline for one minute
        Room->>Battle: DestroyAsync if battle exists
        Room->>Frame: DestroyAsync if world exists
        Room->>Stores: clear mappings, directory and runtime state
        Room->>Room: Expired and DeactivateOnIdle
    end
```

遗弃回收的触发、失败和逐资源验收见 [§8.3](#83-退出关闭与遗弃回收)。

### 8.2 按同步模式恢复战斗

| 当前路线 | 重新接入与恢复 | 可观察的完成条件 |
| --- | --- | --- |
| StateSync（以正式 Shooter 为例） | [SubscribeStateSync](../../../Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Handlers/SubscribeStateSyncHandler.cs) 为连接重绑 observer，可靠事件游标使用 `EventEpoch/LastEventAck`。正式 Shooter 对 `LateJoin/Reconnect` 再显式调用 [RequestFullStateSync](../../../Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Handlers/RequestFullStateSyncHandler.cs) 请求权威全量 | 请求被接受不等于全量已到达并应用。看客户端是否对当前世界导入全量基线；可靠事件水位不代替快照基线或输入确认。见 [Shooter 正式 Unity 路径](../09-ImplementationExamples/Shooter/03-GatewayOrleansSmoke.md#21-正式-unity-路径) |
| FrameSync（以 MOBA SettledFrame 路线为例） | [SettledFrameHandlers](../../../Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Handlers/SettledFrameHandlers.cs) 独立订阅，核对 room/battle/world 与运行代际。客户端保留同代 checkpoint 时从已消费帧之后补齐；无 checkpoint 时向服务器请求从 frame 0 起的记录，再按顺序应用。非 Settled 的 `SubscribeFrameSync` 是另一入口，不能替代本路订阅 | 看当前代次的检查点与连续权威帧是否实际消费到订阅给出的恢复目标。服务端没有所需历史时不能宣称恢复完成，不自动改走 StateSync 全量。参见 [MOBA 实际消费者](../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/Net/MobaSettledFrameSession.cs) |

主同步模式仍由战斗模板和会话决定；附带状态推送不接管帧时钟。FrameSync 的检查点/帧游标与 StateSync 的快照 ID、可靠事件水位、输入确认分别归各自链路。此处所列为源码入口，不是两条联机路径均已验收的证明。

### 8.3 退出、关闭与遗弃回收

目录不可见、账号解除绑定、Room 持久状态移除、战斗宿主销毁和连接取消订阅是不同结果。以下以 [RoomGrain](../../../Server/Orleans/src/AbilityKit.Orleans.Grains/Rooms/RoomGrain.cs) 和 [RoomStateMachine](../../../Server/Orleans/src/AbilityKit.Orleans.Grains/Rooms/RoomStateMachine.cs) 为准：

| 入口 | 当前负责释放 | 不应推断 |
| --- | --- | --- |
| 主动退出：TCP [`LeaveRoom`](../../../Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Handlers/LeaveRoomHandler.cs)、HTTP room/Admin `leave` | `Lobby` 或 `Loading` 才接受。移除该成员、更新玩法状态并清理其账号映射；房主退出时重选在线房主。正在加载时结束当前轮、清名单与完成标记；无人或无可用房主时进入 `Closing`，移出目录并请求 Grain 停用 | `InBattle` 返回 `InvalidPhase`，不会移除战斗玩家；`Closing` 不等于整房间持久记录删除或战斗释放 |
| 房主关闭：HTTP room/Admin `close` → `CloseAsync` | 验证房主后写入 `Closed/OwnerClosed`，清成员和玩法状态，清原成员的账号映射、移出目录并请求 Grain 停用。不是只允许大厅的 `Leave`，也可关闭战斗中的 Room | 不调用 Battle 或 FrameSync 的 `DestroyAsync`，不删除 Room 持久记录；`Closed` 不参与遗弃策略，不能指望遗弃 timer 补做战斗销毁 |
| 遗弃回收：`CleanupAbandonedRoomAsync` | 满足 [§8.1](#81-连接关闭离线宽限与遗弃清理) 后，按已提交 `BattleId` 销毁 Battle Host，再按非零 `WorldId` 调用 FrameSync 销毁。然后清成员映射、移除目录、删除 Room runtime store，最后将当前 activation 标为 `Expired`、清 Room 推送绑定并请求停用 | `Expired` 在此路径不是继续持久化的墓碑；非零 `WorldId` 也不证明该房原先启用了 FrameSync。没有已提交标识时，不能依赖该路径回收提交未完成的宿主 |

**入口差异。** TCP 先核对账号当前 mapping。没有绑定时返回幂等 `NoChange`；请求目标与当前房间不符时拒绝。业务成功后清当前连接的 `RoomId`、解绑该连接的 Room 推送，不因此断开会话或清理全部战斗订阅。HTTP room/Admin 路径直接按请求的 roomId 调用 Grain，不走这段 TCP 连接清理。Shooter Sandbox 的 `StopAsync` 先显式销毁 Battle Host，再关闭房间；这不是通用 `CloseAsync` 的效果。

**失败与重试。** 回收顺序跨多个 Grain/store，不是事务。遗弃 timer 回调抛错后，在仍满足遗弃条件时至少延迟 30 秒再尝试；已执行的副作用不会回滚。显式 `TickAsync` 检查同一条件，但不是自动重试调度器。房主关闭先持久化 `Closed`，如果后续步骤抛出异常，再次 `CloseAsync` 会因终态提前返回，不能当作重试补偿入口。

**如何确认完成。** 对照发起动作与目标资源，不只看接口 `Success`、房间列表或某一条推送：

| 检查对象 | 观察点 |
| --- | --- |
| 成员、房主和加载 | Room 快照中的成员、owner、phase 与加载标记；TCP Leave 区分 `Applied` 和幂等 `NoChange` |
| 映射与目录 | 旧账号映射应不再指向该 Room；目录应不再列出已关闭或回收的 Room。不能由目录为空推断持久记录已删除 |
| Room 持久状态 | 通过 `IRoomStateStore` 检查：房主关闭后应为 `Closed`；遗弃路径成功后 runtime state 被移除，不要求还能读到 `Expired` |
| 战斗宿主 | 分别检查 Battle Host 是否停 Tick、释放运行时与 observer，以及 FrameSync 是否停止帧时钟并清 observer、输入历史和记录；Room 终态不是这两项的证据 |

[RoomMembershipIntegrationTests](../../../Server/Orleans/src/AbilityKit.Orleans.Gateway.Tests/RoomMembershipIntegrationTests.cs) 中的 Leave 用例可核对幂等、旧映射、房主迁移；显式 Tick 用例只断言映射与目录移除，不验证 timer 自发执行、已开战宿主销毁或中途失败收敛。相关后端用例可从现有 `shooter-integration` 门禁进入；本批未执行。

### 8.4 战斗终局、结果投递与退场

**玩法已结算、客户端已看到结果、会话已退出、宿主已释放，是四件事。** 当前 Room/Battle 主链没有将这些步骤串成统一的自动结算关房流程。排查应分别取证：

| 检查点 | 当前实现与观察点 |
| --- | --- |
| 权威玩法进入终局 | 由玩法世界写终局。Shooter 在战斗系统内写 `Victory`、`Defeat` 或 `Ended`，记录 `MatchCompletedFrame`；该 Tick 可以执行完才返回 `false`，不表示终局帧没执行，也不是 Room 的关闭信号。见 [Shooter 玩法内核](../09-ImplementationExamples/Shooter/13-BattleGameplayKernelDeepDive.md) |
| 结果被投递并应用 | Shooter 的结构化/packed 快照含终局元数据。内部时钟的 `BattleLogicHostGrain.OnTickAsync` 仍按 `WorldTicked`、observer 及快照间隔决定常规推送，不是检测 `MatchFinal` 后强制投递或等待客户端确认。不要把玩法端 `Tick` 返回值直接当宿主的 `WorldTicked`：Shooter adapter 在推进后比较 driver frame。分别检查权威读数、客户端收到的 payload 和客户端应用后的当前世界状态 |
| 客户端退出 | Shooter [远端 PlayMode 宿主](../../../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Unity/PlayMode/ShooterRemoteStateSyncPlayModeHost.cs) 的 `Stop` 释放本地 launcher 与 world，它不是战斗中 `LeaveRoom` 或服务端销毁命令。MOBA [结算 Feature](../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/Features/Settlement/BattleEndSettlementFeature.cs) 在客户端 `Battle.End` 阶段读取已投影的玩法结果；返回按钮提交本地 flow 命令，由 [退出协调器](../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Logic/Flow/BattleFlowExitCoordinator.cs) 等待本地 Feature 清理。进入结算页或返回大厅不证明服务端已销毁 |
| 服务端释放 | `MatchFinal`、客户端 `Dispose` 或 Room `Closed` 均不等于 `DestroyAsync`。按实际入口独立确认 Battle/FrameSync 停止、订阅释放及 Room 目录、映射、存储结果，见 [§8.3](#83-退出关闭与遗弃回收)。断开连接仍遵循 [§8.1](#81-连接关闭离线宽限与遗弃清理) 的成员离线与遗弃策略 |

本节的 Shooter 投递证据限定于 StateSync；MOBA 只核对了结算投影和本地退场，不据此断言 FrameSync 有统一的终局消息、自动关房或结果确认。可执行验证与观察边界见 [Shooter 终局证据](../09-ImplementationExamples/Shooter/07-SmokeValidationCases.md#61-终局证据分层)。

### 8.5 观战订阅与参战身份

晚加入请求成为新成员，重连恢复已有成员；两者都不等于观战。协议中的 observer 或 spectator 也不能单凭命名视为同一种角色。

| 当前路线 | 身份与授权 | 已核对的消费入口 |
| --- | --- | --- |
| MOBA SettledFrame 观战 | [SubscribeSettledFrame](../../../Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Handlers/SettledFrameHandlers.cs) 要求已鉴权连接、`InBattle`、支持 FrameSync 的 Room 及匹配的 room/battle/world 绑定。`Spectator=true` 不要求账号在该 Room 的成员表或账号映射中；它只创建只读订阅，不加入 Room 或分配玩家。补帧仍校验当前绑定与代际；[SubmitFrameInput](../../../Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Handlers/SubmitFrameInputHandler.cs) 要求参战绑定，拒绝以观战绑定提交。 | MOBA 有 [包内观战接口](../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Documentation~/Usage.md#观战入口与接入边界)，正式大厅未接入。现有 [MobaSmoke](../../../Server/Orleans/src/AbilityKit.Orleans.MobaSmoke/Program.cs) 用独立观战连接查询补帧并比较同一结算记录；该断言不验证 Unity 观战 UI、从零追帧渲染或观战断线恢复。 |
| Shooter StateSync observer | 正式 Shooter 的 observer 承接参战会话的状态投递。[玩法适配器](../../../Server/Orleans/src/AbilityKit.Orleans.Grains/Gameplays/Shooter/Battle/ShooterBattleRuntimeAdapter.cs) 的死亡观察者回退仍先解析已有玩家，再把兴趣中心回退到竞技场中心，不创建旁观身份。 | [正式 Shooter 多人界面](../../../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Documentation~/Multiplayer.md#观战与参战的区别)没有独立观战入口。这里仅说明该示例的装配，不把所有 StateSync observer 解释为参战者或观战者。 |

观战运行时、观战表现和大厅入口分别核校；找到可调用的 API 或 Smoke 用例不等于正式界面已接通。本节未重新运行相应测试或 Smoke。

## 9. StateSync Observer

StateSync 的订阅目标是 IStateSyncObserverGrain。BattleLogicHostGrain 订阅 observer 后会：

| 场景 | 行为 |
|------|------|
| Subscribe | 保存 observer context，必要时推 full snapshot |
| RequestFullSnapshot | 针对指定 observer 生成 full snapshot |
| Tick publish | 根据 BattleSnapshotSyncPolicy 判断是否推送 |
| Observer-aware runtime | 允许 runtime 按 observer context 生成兴趣范围或个性化快照 |
| Unsubscribe/Destroy | 清理 observer registry 和 context |

这为 Shooter 这类纯状态同步玩法提供了兴趣范围、重连补帧、full snapshot 恢复的扩展点。

## 10. 多玩法接入模型

ServerGameplayModuleCatalog 让 MOBA 和 Shooter 共享服务器主链路，但保留玩法差异：

| 模块字段 | MOBA | Shooter |
|----------|------|---------|
| Grain 规范 RoomType | `battle` | `shooter` |
| 兼容/HTTP 展示 RoomType | `moba`，进入 directory/registry 前正规化为 `battle` | `shooter` |
| RoomAdapter | MobaRoomGameplayAdapter | ShooterRoomGameplayAdapter |
| BattleRuntimeAdapter | MobaBattleRuntimeAdapter | ShooterBattleRuntimeAdapter |
| WorldBlueprint | MobaLobbyWorldBlueprint、MobaBattleWorldBlueprint | ShooterBattleWorldBlueprint |
| 默认同步 | `frame-sync-authority`，Lockstep capability，BattleWorldWithFrameSync | `state-sync-authority`，每帧 packed、每 30 帧 full |
| 可选同步 | 无其他模板 | predict rollback、interpolation、batch、mass battle、hybrid、pure-state 等 |
| 默认开战人数 | 由 MOBA tags/adapter 约束 | 2 名 ready 玩家 |

新增玩法不应该复制 Gateway/Room/Battle 主链路，而应该新增：

1. GameplayRoomDescriptor。
2. IRoomGameplayAdapter。
3. IBattleRuntimeAdapter。
4. IWorldBlueprint。
5. SyncProfile 模板。
6. 对应 Gateway/Admin/Snapshot 验收用例。

## 11. 失败处理原则

| 层级 | 失败处理 |
|------|----------|
| Gateway Router | 未注册 opCode、超时、异常转为统一 GatewayStatusCode |
| Gateway Handler | 业务失败转为协议响应或 HTTP error mapper |
| RoomGrain | 校验 owner/member/phase/capacity；断线只标离线，遗弃清理按宽限策略执行 |
| Room to Battle | Late join 的远端明确拒绝发生在 Room 成员持久化之前；跨 Grain 不是事务，见 §8 |
| BattleLogicHost | 未初始化、world mismatch、input frame invalid、runtime start fail 都返回明确 result |
| Runtime Adapter | Start/Join/MountBotAI 失败通过 Result 返回，不让异常成为常规控制流 |

Battle runtime 启动失败时，`BattleLogicHostGrain` 会调用 `StopBattleRuntime()`：释放 timer 和 runtime session；Shooter session 的 `Dispose()` 最终调用 `DestroyBattleWorld`。因此当前风险重点是跨 Grain commit 的重试与业务清理，而不是“Start 失败后 world 必然泄漏”。

跨 Grain 提交不是事务：双宿主路线先初始化 Battle runtime，再调用 `BattleFrameSyncGrain.InitializeAsync`；如果后者抛异常，当前 `ExecuteCommitAsync` 未在该调用周围捕获并回滚，也不会在同一分支销毁已初始化的 runtime。此时不能把房间视为已提交，也不能把普通失败计数上限当作覆盖这条异常的自动恢复保证。

遗弃路径只按已持久化的 `BattleId/WorldId` 尝试销毁宿主，不能当作启动部分失败的兜底补偿；见 [§8.3](#83-退出关闭与遗弃回收)。

## 12. 验收路径

| 证据等级 | 可执行入口 | 覆盖内容 | 粒度限制 |
|------|------------|----------|----------|
| E0-E2 | Contracts、handlers、Room/Battle/adapters 与真实消费者 | 机制存在且被示例接入 | 行为正确或失败路径完整 |
| E3 | Gateway、Grains、Shooter Smoke Harness tests | 状态机、commit、故障矩阵、协议与 harness 契约 | 大部分不经过真实 TCP；测试名含 E2E 不等于多进程 |
| E4 | MOBA/Shooter 单进程与多进程 Smoke artifact | 对应 TCP、拓扑、恢复和 replay 场景在当次运行成立 | localhost 不等于跨机器生产集群 |
| E5 | CI 中实际启用的命令与 artifact gate | 明确触发条件下阻断回归 | runner、脚本或契约测试存在本身不构成门禁 |

服务端运行面的验收治理要求是：Smoke 输出、Gateway/Grain/Smoke Harness 测试和回放校验进入同一组门禁，并在报告中记录实际 profile、拓扑与 artifact。单项构建成功或某个测试类名包含 `E2E`，都不能替代端到端运行证据。

2026-08-16 本批 Release E3 结果为 Gateway `162/162`、Grains `232/232`、Shooter Smoke Harness `33/33`。其中 Gateway/Grains 覆盖断线离线保留、rebound 防护、1 分钟遗弃策略、RoomType/能力声明和 Shooter adapter/catalog；Harness 只验证 Smoke runner/script 契约。本批没有运行真实 MOBA/Shooter Smoke，因此不产生新的 TCP 或多进程 E4 artifact。

---

> 文档版本：v3.1
> 更新日期：2026-08-16
> 更新责任：Room phase、loading opCode、commit 或 runtime route 变化时同步复核。
