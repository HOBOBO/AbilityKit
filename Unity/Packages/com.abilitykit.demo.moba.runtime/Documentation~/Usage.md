# MOBA Runtime 使用与源码导航

安装条件和职责见[包入口](../README.md)。已有宿主的最小接入顺序是：从[启动链路](../Runtime/Docs/StartupChainGuide.md)确认所用世界蓝图与 Bootstrap 入口，再从[服务装配](../Runtime/Docs/ServiceRegistrationGuide.md)和[系统顺序](../Runtime/Docs/SystemOrderGuide.md)核对注册及帧驱动，不自行复制另一套执行链。

## 运行时代码导航

本包是 MOBA 示例的运行时，不是通用玩法框架。先按业务职责找代码，再按具体类型定位；不要把可选玩法放进对局基础流程目录。

| 职责 | 源码入口 | 归类规则 |
| --- | --- | --- |
| 对局基础流程 | [`Application/Gameplay/Match`](../Runtime/Application/Gameplay/Match) | 对局阶段、规则契约、变量、结果与重生调度。这里的“基础”指 MOBA 示例，不是 AbilityKit Core。 |
| 示例玩法扩展 | [`Application/Gameplay/Extensions`](../Runtime/Application/Gameplay/Extensions) | 兵线、建筑、死亡竞赛计分及具体限时规则；兵线与建筑共用的既有驱动器放在扩展根下。扩展目录不代表可独立安装或裁剪。 |
| 对局与触发器集成 | [`Application/Gameplay/Triggering`](../Runtime/Application/Gameplay/Triggering) | 玩法事件、绑定、校验和载荷适配，不放玩法规则本体。 |
| 技能运行时 | [`Application/Skills`](../Runtime/Application/Skills) | `Cast` 管输入、施法状态与取消清理；`Pipeline` 管阶段编排与帧推进；`Passive` 管被动订阅；`Economy` 管费用、冷却与提交。`Modifiers`、`Derived`、`Triggering` 分别承载参数解析、派生施法和技能专属触发适配。 |
| 共享触发执行 | [`Application/Services/Triggering/Execution`](../Runtime/Application/Services/Triggering/Execution) | 执行来自技能、Buff、HFSM 等来源的效果与 Trigger Plan，不归技能模块独占。 |
| Buff 运行时 | [`Application/Buffs`](../Runtime/Application/Buffs) | 根目录是 Buff 服务入口；`Core` 管实例和上下文，`Lifecycle` 管应用、结束和来源认领，`Systems` 管帧内驱动，`Triggering` 管事件与阶段效果适配，`Recovery` 管 Buff 本域的状态恢复。世界级回滚编排仍在 `Application/Rollback`。 |
| 其他战斗领域 | [`Application/Services`](../Runtime/Application/Services)、[`Application/Systems`](../Runtime/Application/Systems) | 投射物、区域等仍按现有服务与系统目录定位，尚未迁移。 |
| 领域数据、装配与回滚 | [`Domain`](../Runtime/Domain)、[`Infrastructure`](../Runtime/Infrastructure)、[`Worlds`](../Runtime/Worlds)、[`Application/Rollback`](../Runtime/Application/Rollback) | 分别查领域数据、配置和基础设施、世界蓝图、恢复适配。不要因为目录归类变更而改变系统装配或恢复语义。 |

运行时上下文的包内用法见[上下文模块指南](../Runtime/Application/Services/Context/README.md)。跨包身份、快照恢复设计和测试证据不在包内维护，见仓库 MOBA 专题索引。

## 可选 GM 输入

2026-12-02 局部核校：位置、当前资源以及既有调试创建/切英雄命令由原输入合同注册表分发。普通宿主不安装策略时，这些受限输入默认拒绝；移动、施法不受影响。测试宿主在构建世界前显式装配：

```csharp
var gmSwitch = new WorldInputCommandSwitch(true, MobaGmCapabilities.EditActor);
options.Modules.Add(new MobaGmModule(gmSwitch));
// 在宿主输入线程关闭后续新请求；已结算及历史重演保持原准入。
gmSwitch.Enabled = false;
```

`WorldInputCommandSwitch` 位于 `AbilityKit.Ability.Host`，`MobaGmModule` 和能力常量位于 `AbilityKit.Demo.Moba.Services`。也可实现框架策略，按玩家等条件授权。客户端与服务器各自由可信宿主装配；客户端开关不能授权服务器。View 会话可通过非序列化的 `BattleStartConfig.AdditionalWorldModules` 传入模块，网络启动数据不携带授权。

| 能力 | 命令和限制 |
| --- | --- |
| `EditActor` | 设置受控存活角色的位置、HP。位置要求无 ActorBrain 且运动源只有普通 Locomotion，保留普通移动、旋转及缩放，不取消运动或补物理 Tick。HP 要求大于零且不超过实时上限，不产生伤害、治疗或死亡事件。 |
| `EditOtherResources` | Mana/Rage 还须同时具有 `EditActor`；资源必须已存在且在实时上限内。状态同步首批没有完整资源投影，因此不授此能力。 |
| `Cooldowns` | `DebugResetCooldowns`（3034），仅重置提交玩家当前存活英雄的 Active/Ultimate/ParallelActive 自身冷却。保留共享/全局冷却、充能、资源、Cast 和经济事务；使用独立能力 `moba.gm.cooldowns`。 |
| `Lifecycle` | 既有 `DebugSpawnUnit`、`DebugReplaceHero`，复用原生命周期事务。帧同步预测宿主不授予；接口统一不代表已支持跨英雄替换回滚。 |

载荷由协议包 `MobaGmInputCodec` 构建，handler 按执行帧的 PlayerActorMap 解析提交者当前角色，不接受客户端指定任意实体。便捷入口 `BattleInputCommandFactory`、`IBattleDebugCommandService.TrySetPosition/TrySetResource` 只构建并提交正式输入；“已提交”须等待权威执行结果。

场景作者可在既有 `CommandBlock` 中使用 `gm.set_position`（x/y/z）、`gm.set_resource`（resource/value）、`gm.replace_hero`（heroId）、`gm.reset_cooldowns`（空参数），统一绑定器位于 View Testing。冷却载荷由 `MobaGmInputCodec.SerializeResetCooldowns()` 构造，v1 仅含版本字节，拒绝多余数据。Tick k 对应场景第 k+1 个输入帧，同帧竞争、未知或多余参数明确拒绝。旧 `move_to` 转为位置输入。别名决定提交玩家，首批不支持跨所有者或非玩家目标。

自身冷却的领域操作为 `MobaSkillEconomyService.ResetOwnSkillCooldowns`，原本地训练方法委托它；不增加 GM 专用恢复状态。FrameSync 仍由原冷却 Provider 恢复并按已接受输入重演。StateSync 通过普通玩家/技能完整基线投影结果，不增加 GM 回执或专用恢复链。

### 状态同步玩家与技能基线

`MobaStateSyncPlayerBaselineCapture` 从保留的开局玩家名单、当前玩家映射、角色代际及正式技能槽捕获完整绑定；`MobaSkillStateSnapshotService.CaptureEntries` 提供同 Tick 可重复的只读技能投影，不推进原 FrameSync emitter 游标。该状态与 GM 开关无关，普通施法和初次入场使用同一捕获入口。

`MobaLogicWorldStateImporter` 的显式正 `EntityVersion` 角色导入要求有效英雄配置，并在修改世界前准备技能骨架。它只补齐用于身份和正式 HFSM 定义选择的模板，不执行出生、被动激活或本地玩法 Tick；运行冷却由权威 SkillState 展示，不能把模板初值当作完整客户端经济状态。零代际调用保留原角色/投射物导入合同，帧同步跨英雄恢复资格不变。捕获或导入失败不得发布部分玩家/HUD 基线；实际导入不承诺任意 Provider 事务性。

开局 setup 复用 [`MobaGmActorOperations`](../Runtime/Application/Services/Input/MobaGmActorOperations.cs) 的初始属性、位置和正式技能等级操作，在首帧/首检查点之前由测试宿主执行。它保留旧夹具赋值含义（包括超上限初始资源），不等同于运行中 GM 的值域；状态同步客户端应导入权威基线，不能再执行 setup。位置、资源仍由原组件 Provider 恢复，没有每条 GM 独立的 Provider 或旧值日志。Unity 回滚预览的资源视觉反馈当前只观察 HP，不能用它证明 Mana/Rage 的可视反馈。

### 标准普通移动的可选恢复依赖

[`MobaAuthoritativeMovementAnchor.TryCapture`](../Runtime/Application/Services/Motion/MobaMotionStateSync.cs)
由宿主传入已结算 Tick，捕获主控代际、完整 pose、持续 MoveInput、实际属性组静默求值的移速和门禁。
`HasIsolatedLocomotion` 仅准入无碰撞求解器或本世界拥有的标准求解器，以及唯一正式世界空间 Locomotion
（允许暂时无来源）。额外 Motion、未知 solver、碰撞事件 sink、HitTrigger 或不可转向均不获得该资格。

标准求解器附带 [`MobaMovementCollisionBaseline`](../Runtime/Application/Services/Motion/MobaMovementCollisionBaseline.cs)：
完整 World 障碍的局部形状、变换、原 ColliderId、同后端参数、来源/修订/最早观测 Tick。
宿主必须将其绑定同一次权威快照及输入终结；缺截面不等于空障碍。v1 编解码预检数量、ID、有限几何、
字节和 Grid 重建预算，拒绝无法证明可安全重建的内容。`CreateWorld()` 只构造独立碰撞数据，
不创建 Actor 或触发出生业务；正常初始化和候选通过 `CreateStandardSolver` 复用同一标准约束。

恢复策略属于宿主：在私有候选导入 pose/输入并沿正式 Motion System 重演，全部完成后才发布；
依赖缺失或修订变化时暂停，不能用最新障碍解释旧 pending。需要完整恢复时以新的已提交基线建立候选，
旧宿主不能自动恢复预测。该能力不包含活动技能状态、动态单位阻挡、动态移速历史或任意复杂对象重建；
不接管 FrameSync 的检查点或确认帧。关闭预测不要求逐帧捕获或保存碰撞历史。

### 受控单弹体技能恢复

`Application/Services/StateSync/Prediction` 持有唯一的内部技能候选、会话和恢复计划，供现有 Unity、
编辑器与 .NET 客户端适配共享。宿主先提交权威基线，再将同次完整名单、玩家/技能投影及可选技能恢复值
交给原会话；领域不持有网络时钟、收件人或输入确认游标。正式 Tick、来源、retain 和 allocator 保持原所有权。

内部接入按职责分离：`LocalStateSyncCommittedBaseline` 只读核验同次提交及玩家/技能基线，
各领域 Cut 提供充分状态和静默恢复，`LocalStateSyncBattleRecoveryPlan` 统一检查依赖并先预检后导入，
`LocalStateSyncCastSession` 负责输入历史、追平和最终发布。新增模块复用这套编排，
不另建确认游标或候选发布器；`*.Network.cs` 只适配值，不参与模拟 Tick 或正常生命周期。

内部诊断 `LastRecoveryFailure` 标识有效提交的证明缺口或失败阶段，具体领域原因仍查看原异常。
开启 `MeasureRecovery` 后，成功发布的 `Restore` 包含候选创建，`Create` 是其子区间，
`Replay`、`Publish` 和旧世界 `Release` 分开记录原始 Stopwatch ticks；不得重复累加 Create。
这些值不含先前网络处理、权威导入或候选预装配成本；计时与诊断不参与准入或输入裁剪。

网络 N1 仅准入显式受控配置：最多两个固定角色、零/一枚有限寿命的无命中直线弹体，本地主控产生输入。
配置在初始化前装配并核对指纹；不清空运行中的被动或持续对象。缺失、错代际、名单/槽位/来源不一致及
历史不足时撤下候选，不能以失败载荷裁剪输入。后续完整截面重新准入；成功追平前不发布候选或补发历史事件。
此内部适配不是所有英雄默认可用的通用网络对象图恢复 API，普通移动及 FrameSync 仍使用各自既有恢复契约。
无命中依赖的空碰撞层中，弹体碰撞注册号属于各候选的局部索引；稳定身份由弹体、Actor 和实体代际绑定。
服务器此前创建/清理过弹体不要求候选消耗相同注册序号；此规则不放宽带命中依赖切片的碰撞身份合同。

### 有限受管位移恢复

同一内部候选和会话可消费显式 v2 的有限 Motion 基线：最多两个固定角色，本地技能输入、至多两条无命中或落地回调的
FixedDelta 来源和静止 Locomotion。领域恢复保留精确 raw 时间、来源身份、Policy、Pipeline/Continuous 次序与 allocator，
经完整预检后静默构造来源，再由正式 System 推进；不按英雄或技能 ID 选择恢复算法。

宿主必须证明标准 Solver、全部角色碰撞体及空 World 层。角色帧末姿态与碰撞同步阶段采样的姿态分别保存，
恢复不补跑碰撞同步；缺失覆盖、额外形状、未知依赖或跨代际时撤下候选并保留不能确认覆盖的输入。
该资格不包含活动 Buff/Trigger、运行中技能 Pipeline、Path、命中/落地回调、世界障碍或与活动弹体的组合。
它复用既有输入历史、追平和发布流程，保持 FrameSync 的检查点/输入恢复契约独立。

### 有限 Pipeline 与计时 Buff 恢复

显式 v3 基线在同一候选上组合有限 Pipeline、计时 Buff 和可选 N2 Motion；不为各组合建立独立会话。
上限为两个固定角色、一个来源 Cast/活动 Runner、八个自施自受计时 Buff 和两条受管 FixedDelta。
只重演本地主控输入，远端继续消费权威状态。Pipeline 可独立于 Motion 存活，Buff 也可在 Cast 释放后保留原来源。

活动 Runner 必须已提交扣费，当前为 Delay 或效果全部消费完的 Timeline，未来阶段仅允许 Delay。
Buff 必须 Active、有限时长，无周期、Modifier、Tag、订阅及增删效果；支持原标准计时 HUD。
原领域负责阶段树、配置 revision、冻结标量、输入来源身份、context/retain、精确 raw 时间和 allocator；
全体 Continuous 只保存一份完整次序。恢复静默绑定原身份，不重新施法、AddBuff、扣费或补发历史效果。

网络转换独立于领域恢复算法，section 最多 512 KiB，阶段最多 64 个且深度最多 8，
SharedData/标量黑板各最多 32 项，Buff/HUD 各最多 8 项。未知种类、缺域、引用或配置失配在全体导入前拒绝；
导入失败则丢弃私有候选。v1/v2 的布局和准入保持各自版本合同，FrameSync 继续使用原检查点重演。
该资格不包含未来玩法效果、角色模式/HFSM 所有者、活动 Trigger、带效果 Buff、Path/Launcher/AOE、
活动弹体组合，也不代表普通 HUD 自动开启任意技能预测或规模性能已验证。

### 状态同步候选的配置生命周期

显式网络预测验证宿主在绑定时创建一个仅用于读取恢复设置的空闲世界。首次符合恢复条件的截面领取该世界，后续请求仍创建独立世界。绑定失败或宿主提前退役会释放尚未交付的世界；已交付的世界仍由原候选独占。候选配方在一次配置加载内复用同源属性模板行，不跨世界共享可写配置。

显式启用配置复用时，同一资源版本只保留已校验的配置模板和一组按最大表增长的临时数组，计入原有载荷预算。每张表交付或失败后清空对象引用和遍历标记；资源变化、退役或加载失败时不沿用旧版本。重入走原加载路径。每个候选仍独占可写配置、实体和运行服务；已恢复或已释放的世界不能交给新候选。此优化不改变 FrameSync 或权威导入顺序。

### 内部同 Tick 输入批次

原候选会话通过 `AdvanceBatch(scope, tick, commands)` 封存至多八条有序方向移动/无附载 Press，
整体校验通过后才消费连续序号；空 Tick 同样封存。旧单条入口适配同一账本，历史最多 32 Tick、pending 最多 64 条命令。
网络主控只预测本次绑定已协商、可恢复的输入。`LocalStateSyncInputPolicy` 在绑定时复制槽位名单，当前宿主仍只提供两个已协商槽位；只接收无附载 Press，方向移动另需 v4 和移动能力。v3 多命令及未覆盖指令继续发给权威，保留原序号屏障，不重演其玩法载荷。

扩展槽位时，先验证同一权威截面的技能及相关状态覆盖，再由宿主传入名单；不能仅靠增加槽位开放网络预测。新增输入类型还需同时验证封存、候选恢复、首次执行与重演一致、缺失覆盖时回退。该策略不授予玩法权限，也不影响 FrameSync。

首次预测与恢复重演按同一批次顺序执行原玩法入口，只推进一次世界，不采集设备或重新发送输入。
`LastReplay.Commands` 是完整命令列表，旧 `Input` 仅表示首条序号。

主控开启方向移动预测时，若权威基线已到达或越过未终结输入，只允许将原本全为方向移动的批次（含停止）重排到候选世界。
首批放在基线后的第一个已有空 Tick，后续越界批次保留原间隔，不跨越后续命令。原始 Tick 必须仍在最近 32 Tick 内；
没有足够的空 Tick、混合批次、输入屏障、仅允许空输入追平时均退回权威。执行 Tick 取 `LastReplay.Tick`，
`Commands` 保留原始 Tick 和序号；每次从原账本按权威终态过滤，既不重发也不提前确认。技能 Press 不重排。

有限执行域的本地移动组合必须显式捕获 `localMovement: true`：完整 Locomotion/MoveInput、来源次序、
固定自身关系、标准 Solver 和空 World 层均须覆盖。v1/v2/v3 仍拒绝非空闲 Locomotion。
显式 v4 才保存独立的 Locomotion 输入和 MoveInput 存在性/方向；两者来自不同采样时点，不能互相推导。
v4 复用原经济、上下文、Runner、Buff、Motion 验证与恢复计划，不增加另一条玩法执行链。

受控网络宿主须先完成正式目录协商，再绑定当前连接的 scoped 订阅，使用
`MobaStateSyncInputBatchRequest` 一次提交 1–8 条连续序号的命令。整个批次只排帧一次并原子入队；
业务拒绝后仍逐条分发，最后只推进一次世界。入队回执不能替代同次提交的逐命令终结证明。
整批原样重试在保留窗口内返回首次入队事实，部分重叠或内容变化整体拒绝；过期回执不会重置防重序号。
网络移动候选还须显式绑定已协商的恢复版本 4，且每次提供完整同次 v4 section；缺失时撤下候选并保留未终结输入。
普通 HUD 自动启用、任意英雄/效果、双 Unity 和规模性能不由此内部合同保证。
