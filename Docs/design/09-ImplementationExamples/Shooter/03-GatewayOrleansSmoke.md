# Shooter Gateway、Orleans 与 Smoke 验收

> 文档类型：Shooter 服务端接入流程与验收概览
> 事实基线：2026-08-19
> 本文说明 Shooter 项目如何通过 Gateway 和 Orleans 把 staged loading、战斗运行时、状态同步推送和 Smoke 串成服务端权威闭环；应用编排仅供接入参考。

## 1. 设计目标

Shooter 服务端链路要解决：

- 客户端如何创建/加入/准备/开始房间；
- 房间如何转成战斗初始化参数；
- 战斗 runtime 如何被 Orleans 托管；
- 输入如何进入服务端权威模拟；
- 状态同步如何推送回客户端；
- late join、reconnect、stale snapshot 如何验证。

## 2. 客户端房间流程

`ShooterRoomGatewayFlow` 封装常见流程：

1. create room；
2. join room；
3. set ready；
4. owner begin loading；
5. 执行 `ClientLoadingPipeline` 并上传 progress；
6. report assets loaded；
7. 等待 Room 进入 InBattle 并解析 battleId；
8. subscribe state sync；
9. select world start anchor。

```mermaid
sequenceDiagram
    participant Client as ShooterRoomGatewayFlow
    participant Gateway as Gateway
    participant Room as RoomGrain

    Client->>Gateway: CreateRoom
    Gateway->>Room: InitializeAsync
    Client->>Gateway: JoinRoom
    Gateway->>Room: JoinMemberAsync
    Client->>Gateway: SetReady
    Gateway->>Room: SetReadyAsync
    Client->>Gateway: BeginLoading
    Gateway->>Room: BeginLoadingAsync
    Client->>Client: ClientLoadingPipeline and progress upload
    Client->>Gateway: ReportAssetsLoaded
    Gateway->>Room: ReportAssetsLoadedWithResultAsync
    Room->>Room: last member immediately commits battle
    Room-->>Client: RoomStateChanged phase InBattle
    Client->>Gateway: SubscribeStateSync
```

正式 TCP opCode 106 已固定返回 `Conflict`，不能再作为客户端主流程。HTTP/Admin/Sandbox 仍能调用兼容 `StartBattleAsync`，但该入口绕过加载屏障，不属于 `ShooterRoomGatewayFlow` 的正式协议。

### 2.1 正式 Unity 路径

> 当前实现：2026-11-27 按仓库本地源码与序列化资产核对（E0–E2），仅限 Starter 多人入口到首次基线；不表示本轮已运行联机。

| 阶段 | 谁负责、实际依据 | 如何确认 |
| --- | --- | --- |
| 登录和选场景 | [`StarterController`](../../../../Unity/Packages/com.abilitykit.demo.starter/Runtime/StarterController.cs) 在登录后发布玩法与多人启动请求，加载 [`StarterConfig.asset`](../../../../Unity/Packages/com.abilitykit.demo.starter/Configs/StarterConfig.asset) 指定的 `ShooterDemoGameplayScene`，选中 `shooter-multiplayer` 组合 Profile | 场景中的正式控制器消费一次性请求；直接打开场景不等于已登录进场 |
| 有效配置 | [组合 Profile](../../../../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Composition/Profiles/ShooterMultiplayerProfile.asset) 选择 [`ShooterMultiplayerDemoRoot.prefab`](../../../../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Composition/Prefabs/ShooterMultiplayerDemoRoot.prefab)。Prefab 的控制器引用 [`Configs/ShooterMultiplayerProfile.asset`](../../../../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Configs/ShooterMultiplayerProfile.asset)，建房模板为 `mass-battle-lod-aoi-sample-block`，启用自动 Ready/Start。组合选择资产和玩法配置同名但职责不同；[`ServerGameplayCatalog`](../../../../Server/Orleans/src/AbilityKit.Orleans.Grains/Gameplay/ServerGameplayCatalog.cs) 的 `state-sync-authority` 是服务端缺省 | 调整示例配置应检查场景 → 组合 Profile → Prefab → 配置的实际引用；加入已有房间按服务端返回的能力装配，不能用本地 Profile 推定已加入房间的模板 |
| Room 与 Loading | [`ShooterFormalMultiplayerController`](../../../../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Unity/PlayMode/ShooterFormalMultiplayerController.cs) 先尝试恢复已有房间，否则回房间列表；[`ShooterRoomSessionController`](../../../../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Client/Room/ShooterRoomSessionController.cs) 负责准备、加载和等待战斗。自动 Start 仍要求房主且权威快照 `CanStart`；服务器负责加载屏障与 commit | 看 Room 的成员、Ready、加载进度及 `InBattle`，不把单机模拟玩家当作 Room 成员 |
| 战斗交接 | 控制器在 `InBattle` 后把 launcher 交给远程宿主，使用 `RestoreOnly` 恢复本房间，不再次 Join 或失败后自动建新房。正式恢复路径的状态订阅由战斗数据面持有，[`ShooterRoomGatewayFlow`](../../../../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Client/Gateway/ShooterRoomGatewayFlow.cs) 不在房间连接上重复订阅 | `InBattle` 仅表示 Room 已进入战斗，不等于状态订阅和投影已就绪；交接失败由正式控制器保留房间供重试 |
| 初始基线 | [`ShooterRemoteStateSyncConnectionFlow`](../../../../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/PlayMode/ShooterRemoteStateSyncConnectionFlow.cs) 只对判定为 LateJoin/Reconnect 的入口要求显式全量同步；[`ShooterInitialFullStateSyncCoordinator`](../../../../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Unity/PlayMode/ShooterInitialFullStateSyncCoordinator.cs) 等待全量请求被接受并观察客户端应用结果 | ACK 不等于已导入基线；超时要区分请求阶段和等待应用阶段。不要把该显式分支描述为所有入口都会执行 |

这个表描述当前 Starter 消费链，不替换其他宿主、兼容入口或下文历史 Smoke 证据。包内操作见[正式联机接入](../../../../Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Documentation~/Multiplayer.md)。

## 3. Gateway 请求路由

`GatewayRequestRouter` 通过 opcode 找 handler，然后统一处理：

- 未注册 opcode；
- 请求超时；
- handler 异常；
- 外部取消。

这使 Shooter 房间流程不需要直接知道 Orleans Grain 的实现，只需要通过 Gateway 协议发送请求。

## 4. RoomGrain 状态机

`RoomGrain` 的正式生命周期由 `RoomPersistentState`、`RoomStateMachine` 与玩法 adapter 共同维护：

| 状态字段 | 作用 |
|----------|------|
| `_summary` | 房间摘要 |
| `_gameplay` | gameplay adapter |
| `_gameplayState` | Shooter 房间私有状态 |
| `_members` | 成员跟踪 |
| `Launch.Generation` | 每轮 loading 的单调代次，隔离过期上报 |
| `Launch.LoadingDeadlineUnixMs` | Loading 超时边界 |
| `BattleCommit` | CommitId、InitSpecHash、attempt、pending/committed 状态 |
| `_battleId/_worldId/_worldStartAnchor` | commit 成功后的战斗身份与时间锚点 |

正式入口由最后一名锁定成员的完成上报立即触发服务端提交。共用的[开战入口与可观察结果](../../12-ServerArchitecture/02-GatewayRoomBattleFlow.md#31-开战入口与可观察结果)及[提交失败边界](../../12-ServerArchitecture/02-GatewayRoomBattleFlow.md#52-幂等-battle-commit)以服务端设计为准，不把 Tick 当成恢复后的自动重试保证。Shooter 客户端看到 `InBattle` 后还需要完成 §2.1 的战斗交接和首次基线应用。

## 5. ShooterRoomGameplayAdapter

`ShooterRoomGameplayAdapter` 把通用房间语义转成 Shooter 战斗语义。

它负责：

- 声明 room type；
- 创建 Shooter room state；
- 判断所有玩家是否 ready；
- 构造房间玩家快照；
- 构造 late join 玩家；
- 构造 `BattleInitParams`；
- 通过 room id 生成确定性 world id。

默认房间不是单人即开：`ShooterGameplay.DefaultMinPlayers` 和 `DefaultMaxPlayers` 都是 2，adapter 还要求当前所有玩家 ready。`minPlayers` 可由 Room tag 覆盖，但覆盖是项目场景配置，不应被文档写成服务端默认。加载阶段同样由 Room 成员身份驱动，本地 runtime payload 中预填两个玩家不会增加 Room 成员。

## 6. ShooterBattleRuntimeAdapter

`ShooterBattleRuntimeAdapter` 是 Orleans battle host 与 Shooter runtime 的桥。

其 session 负责：

| 方法 | 职责 |
|------|------|
| `Start` | 创建 Shooter battle world，解析 runtime port，调用 StartGame |
| `JoinPlayer` | late join 或补充玩家 |
| `MountBotAi` | 挂载 bot AI |
| `SubmitInputs` | 解码 Shooter input opcode 并提交 runtime |
| `Tick` | 调用 runtime.Tick |
| `GetSnapshot` | 读取 actor snapshot |
| `CreateStateSyncPush` | 导出 packed 或 pure-state payload |

```mermaid
sequenceDiagram
    participant Host as BattleLogicHostGrain
    participant Adapter as ShooterBattleRuntimeAdapter.Session
    participant World as ServerBattleWorldManager
    participant Runtime as ShooterBattleRuntimePort

    Host->>Adapter: Start(initParams)
    Adapter->>World: Create Shooter battle world
    World-->>Adapter: IWorld
    Adapter->>Runtime: StartGame(payload)
    Host->>Adapter: SubmitInputs(inputFrame)
    Adapter->>Runtime: SubmitInput(frame, commands)
    Host->>Adapter: Tick(deltaTime)
    Adapter->>Runtime: Tick(deltaTime)
    Host->>Adapter: CreateStateSyncPush
    Adapter->>Runtime: ExportPackedSnapshot/ExportPureStateSnapshot
```

输入边界是严格协议：adapter 只接受 `ShooterOpCodes.Input.PlayerCommand`，payload 必须恰好解出一个 command，playerId 必须匹配，所有浮点字段必须为有限值。未知 opcode、畸形 payload、多 command、身份不匹配和 NaN/Infinity 都被拒绝。

## 7. BattleFrameSyncGrain

`BattleFrameSyncGrain` 是独立帧同步 Grain。

它负责：

- 按 tick rate 推进 frame；
- 按 frame 缓存输入；
- timer 触发帧推送；
- catch up 时限制单次推进帧数；
- 通知 observer `FramePushedEvent`。

这层适合用于 lockstep 或需要独立帧输入同步的房间。

它不是 Shooter 默认开战路径。`ShooterServerSyncTemplateCatalog` 当前注册的 Shooter 模板全部属于 StateSync，默认 `state-sync-authority` 使用 `BattleWorld`；`RoomFrameSyncRoute` 因此不会为默认 Shooter 房间初始化 `BattleFrameSyncGrain`。该 Grain 是服务端通用能力和 MOBA 当前路线的一部分，在 Shooter 文档中保留它是为了解释可选基础设施，而不是声明默认依赖。

## 8. StateSyncPush

Shooter battle session 会根据同步配置构造 `StateSyncPush`。

packed 模式下通常包含：

- worldId；
- frame；
- timestamp；
- actor snapshots；
- full snapshot 标记；
- payload opcode；
- serialized packed payload。

pure-state 模式则会根据配置导出 full baseline 或 delta，并交由 Gateway 推送给订阅者。

当前服务端 template policy 的关键节奏如下：

| 模板 | Payload | snapshot/full interval | 额外策略 |
|------|---------|------------------------|----------|
| `state-sync-authority`（默认） | Packed | `1/30` | Room 声明 `AuthoritativeInterpolation` |
| `predict-rollback-authority` | Packed | `1/1` | 每个权威 snapshot 都是 full，供预测重演导入 |
| `batch-state-low-frequency` | PureState | `60/300` | active budget 1024 |
| `mass-battle-lod-aoi` | PureState | `3/450` | active budget 2048，observer AOI `24/30`，LOD `3/9/30`，插值延迟 3 帧 |

interval 是服务端发送政策；full interval 不能被简写成“Shooter 每帧 full”，AOI 也不能继续沿用旧的 `48/60` 数值。

## 9. SmokeRunner 验收链路

`ShooterSmokeRunner` 是端到端验收入口。它不仅验证能跑通，还验证协议语义。

主要验收项：

| 验收项 | 意义 |
|--------|------|
| Gateway 连接与 guest 登录 | 网络入口可用 |
| 创建 presentation/runtime | 客户端本地会话可运行 |
| 等待 packed snapshot push | 服务端状态同步可达 |
| ApplyGatewayPush 返回 AppliedPackedSnapshot | 客户端能应用权威快照 |
| packed frame 等于 runtime/presentation frame | 帧对齐 |
| packed hash 与 runtime hash 分别非零 | 两侧都生成有效摘要；当前总硬断言不要求逐值相等 |
| 提交输入 | 输入链路可达服务端 |
| stale snapshot 返回 IgnoredStaleSnapshot | 过期帧保护有效 |
| presentation player count | 表现投影正确 |
| late join projection | 晚加入恢复有效 |
| reconnect projection | 重连恢复有效 |

```mermaid
sequenceDiagram
    participant Smoke as ShooterSmokeRunner
    participant Gateway as GatewayConnection
    participant Room as Orleans Room/Battle
    participant Client as ShooterClientSession
    participant Runtime as Client Runtime

    Smoke->>Gateway: Open + Tick
    Smoke->>Gateway: LoginGuest
    Smoke->>Gateway: CreateReadyLoadCommitAndSubscribe
    Gateway->>Room: staged loading, commit and subscribe
    Room-->>Smoke: StateSyncPush packed snapshot
    Smoke->>Client: ApplyGatewayPush
    Client->>Runtime: ImportPackedSnapshot
    Smoke->>Runtime: ComputeStateHash
    Smoke->>Gateway: Submit smoke inputs
    Room-->>Smoke: 后续 snapshot
    Smoke->>Client: Apply stale snapshot
    Client-->>Smoke: IgnoredStaleSnapshot
    Smoke->>Smoke: late join / reconnect projection checks
```

## 10. Smoke 覆盖的协议风险

Shooter smoke 不只是探活，它覆盖同步协议中最容易出问题的点：

- 服务端和客户端帧号不一致；
- hash 不一致；
- stale snapshot 被错误应用；
- 重连后 baseline 缺失；
- late join 看到的世界状态不完整；
- presentation 与 runtime 状态脱节。

证据必须分层阅读：源码与示例是 E0-E2，Gateway/Grain/Smoke Harness 自动测试是 E3，实际运行产生的日志、Replay、manifest 和 diagnostic 才是 E4，CI 明确配置触发与阻断才是 E5。默认单进程同进程托管 Silo/Gateway，但客户端仍走真实 TCP；`--server`/`--client` 和多进程脚本才形成独立进程边界。本批没有重新运行 Smoke，不新增 E4 日期。

## 11. 源码索引

| 模块 | 源码 |
|------|------|
| 房间流程 | `Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Client/Gateway/ShooterRoomGatewayFlow.cs` |
| Gateway 路由 | `Server/Orleans/src/AbilityKit.Orleans.Gateway/Gateway/Core/GatewayRequestRouter.cs` |
| RoomGrain | `Server/Orleans/src/AbilityKit.Orleans.Grains/Rooms/RoomGrain.cs` |
| Shooter 房间适配 | `Server/Orleans/src/AbilityKit.Orleans.Grains/Gameplays/Shooter/Rooms/ShooterRoomGameplayAdapter.cs` |
| Shooter 战斗适配 | `Server/Orleans/src/AbilityKit.Orleans.Grains/Gameplays/Shooter/Battle/ShooterBattleRuntimeAdapter.cs` |
| FrameSync Grain | `Server/Orleans/src/AbilityKit.Orleans.Grains/FrameSync/BattleFrameSyncGrain.cs` |
| Smoke Runner | `Server/Orleans/src/AbilityKit.Orleans.ShooterSmoke/Runner/ShooterSmokeRunner.cs` |

---

> 文档版本：v3.3
> 更新日期：2026-11-27（§2.1 为正式 Unity 接入静态核校，§4 对齐服务端开战与提交口径）
> 更新责任：ShooterRoomGatewayFlow、Room commit、input validation、payload 或 Smoke 断言变化时同步复核。
