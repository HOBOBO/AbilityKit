# MOBA View Runtime 使用与源码导航

> 文档类型：使用指南
> 适用范围：`com.abilitykit.demo.moba.view.runtime`；多人加载、离场、恢复和观战边界针对已装配 Starter、Gateway 和远端 SettledFrame 战斗的示例。
> 核校状态：部分核校；Starter 开战、离场与观战维持 2026-11-27 的只读核校。末节 StateSync 显式预测宿主按 2026-12-07 N5-A 独立验证，不代表 Starter 或双 Unity 联机已验收。
> 事实基线：2026-11-27（多人流程）；2026-12-07（StateSync 显式预测宿主）；2026-12-21（玩法投影订阅接入）

版本和安装见[包入口](../README.md)。从已有示例的客户端装配路径进入，不直接启动数据投影或兼容传输对象。

| 要查看的职责 | 随包入口 |
| --- | --- |
| 启动、进入对局及退出的客户端流程 | [流程规格](../Runtime/Game/App/Flow/MobaFlowSpec.md)、[装配源码](../Runtime/Game/App/Flow/Composition) |
| 表现逻辑、Unity 适配及 UI 归属 | [当前视图目录布局](../Document/ViewRuntimeDirectoryLayout.md) |
| 启动菜单、根调试及战斗调试 | [启动与调试入口](../Runtime/Game/App/Flow/Boot/README.md)、[战斗调试边界](../Runtime/Game/Battle/Debug/README.md) |
| 旧版 API 的维护边界 | [兼容定义](../Runtime/Game/Battle/Legacy/README.md)；仅在边界适配，不作为新接入入口 |

View 负责表现与会话流程。表现播放、OnGUI 或本地调试操作不定义权威战斗规则；状态与同步策略仍由示例所用的运行时及宿主契约决定。

## 表现扩展选路

先区分三类需求：**复用已有配置字段**、**给现有载荷增加视图消费者**、**增加载荷或生命周期语义**。第一类不改共享消费代码；第二类优先接现有快照或模块；第三类先按 [MOBA 机制准入](../../../../Docs/MobaMechanismGovernance.md) 提案，不用英雄、技能或资源 ID 在共享执行链里补分支。

| 要做什么 | 从哪里改 | 实际消费者 | 清理与恢复要验什么 |
| --- | --- | --- | --- |
| 换特效资源，调挂点、缩放或生命周期 | `T-特效表.xlsx`；从生产表发布，不手改 `Resources/vfx` 或 `Resources/luban` | [`VfxDatabase`](../Runtime/Logic/Presentation/Vfx/VfxDatabase.cs) 将模板转成请求，现有 Unity 播放器执行 | 验证所用来源实际读取这些字段；按既有策略验自然结束、跟随对象移除或对局退出 |
| 调整主动技能的动画和演出时点 | ActionEditor 的技能表现时间轴；不是技能按钮表，也不在时间轴中补结算 | [`MonoCharacterHfsmView`](../Runtime/Game/Battle/Presentation/View/MonoCharacterHfsmView.cs) 驱动 [`MobaSkillPresentationTimelineRuntime`](../Runtime/Logic/Presentation/Timeline/MobaSkillPresentationTimelineRuntime.cs) | 验证播放时点与打断、结束、退出后清理；权威命中反馈仍从原结算来源消费 |
| 调整技能按钮、瞄准图样或冷却展示 | `J-技能表现表.xlsx` 中已有表现选项；冷却数值仍看 `SkillState` | [战斗 HUD](../Runtime/UI/Battle/BattleHudFeature.cs) 与 [`Skills`](../Runtime/UI/Battle/Skills) | 按当前主控 Actor 匹配；验证换角色、重挂及冷却归零，不推算玩法可用性 |
| 给已有 Tag 换图标、头顶文字或世界特效 | 保留 Tag 玩法定义；在 `J-标签状态表现表.xlsx` 的 `TagHudPresentations` 选通道，世界特效引用已发布 `VfxId` | HUD 和[世界 Cue 处理器](../Runtime/Game/Battle/Presentation/ViewEvents/BattlePresentationCueViewEventHandler.cs) 共用 [`BattleTagPresentationResolver`](../Runtime/Platform/Unity/Presentation/BattleTagPresentationResolver.cs)，各自决定如何消费 | 验证配置只开启预期通道、Tag 移除后撤下持久展示，恢复不重播头顶文字 |
| 给既有状态增加持久展示 | 优先复用已有 `PresentationCue`、`ShieldState`、`ActorIndicatorState` 等载荷；只改变显示方式不新增快照 | HUD 从 [`BattleHudSnapshotController`](../Runtime/UI/Battle/BattleHudSnapshotController.cs) 接收；世界 Cue 从 [`BattleSnapshotViewAdapter`](../Runtime/Game/Battle/Presentation/ViewEvents/Snapshot/BattleSnapshotViewAdapter.cs) 接收 | 验证结束或空活动基线清除旧实例、缺失通道不按空集处理、重挂和换代后无旧回调 |
| 替换玩法对局 HUD、投影或结算 UI | 使用玩法表现 profile 和宿主模块注册表；见下一节，不把模式状态塞进英雄配置 | `IGameplayProjectionModule`、`IGameplayHudModule` 与结算 Feature 各自消费 | 验证依赖缺失、重复挂载、部分绑定失败和退出；UI 只释放自己创建的节点和订阅 |

生产源与发布步骤见 [Luban MOBA 配置说明](../../../../LubanConfig/Moba/README.md)。Tag 的资源路径与旧实例键兼容规则保持不变；标签表现解析不持有活动状态、不播放特效，也不决定是否重播事件。

复用现有 Cue 载荷时，世界视图与[确认帧诊断](../Runtime/Game/Battle/Client/Session/Features/Sim/ConfirmedViewEventPipelineFactory.cs) 共用 `ViewEventSourceModePolicy`：`SnapshotOnly` 和 `Hybrid` 接收快照，`TriggerOnly` 不收 Cue 快照。`TriggerOnly` 和 `Hybrid` 只在所选世界提供事件总线时接线。两边独立释放订阅；诊断输出不是实际画面，也不决定伤害飘字的来源。

Tag 配置中的世界特效只替换特效 ID 和时长；启停与预测拒绝仍由 [`BattlePresentationCueResolver`](../Runtime/Logic/Presentation/Adapter/BattlePresentationCueResolver.cs) 决策，完整活动基线仍由世界 Cue 消费者对账。测试持久 Cue 时要指定实际的 `Domain`，不能用未声明域的临时事件代替。

**持久表现至少走查两条真实入口。** FrameSync 从世界后续正常采集的活动基线重建；无显式预测的 StateSync HUD 可从最近成功权威提交定向初始化，显式预测仍由原预测合成路径发布。先在对应链验正常更新、解绑与重挂，再验断线或回滚后的持久实例与瞬时反馈；一条链通过不能替代另一条链，也不要为新视图改用另一条链的恢复游标。

排查世界表现时，先从快照或 Trigger 适配器确认输入，再到 [`ViewEventSinkFactory`](../Runtime/Game/Battle/Presentation/Features/View/Shared/ViewEventSinkFactory.cs) 查看实际装配的处理器。`BattleViewEventSink` 负责分发、帧更新和清理，不是路由注册表。组装时连接同一视图内的投射物和 Cue；未接正式入口的 Actor 死亡、复活特效不参与组装，不影响召唤物的既有事件或 Actor 退场路由。

## 玩法投影模块的订阅接入

本节按 2026-12-21 源码和本地无头测试增量核校，不提升其他章节的验收状态。

[`IGameplayProjectionModule`](../Runtime/Logic/Flow/TeamDeathmatchProjectionModule.cs) 位于不引用 UnityEngine 的 Flow 程序集。实现 `Bind(ISnapshotDispatcher snapshots, BattleGameplayPresentationState state)`，通过传入接口订阅公共玩法快照，在 `Dispose` 中撤销自己持有的订阅。不要将接口转换为 `FrameSnapshotDispatcher`，也不要自行取得会话上的原始分发器绕过绑定。

[`BattleGameplayPresentationFeature`](../Runtime/Game/Battle/Presentation/Gameplay/BattleGameplayPresentationFeature.cs) 从资料和现有模块注册表选择投影，提供与当前来源绑定的分发作用域。类型化订阅和 `SnapshotReceived` 的每个回调执行前均检查绑定；来源分发器被替换或 `BattleContext` 路由换代后，旧订阅立即停止消费，下一次 Tick 再清理并重建。纯 `IBattleGameplayPresentationSource` 没有代际，只能识别来源和分发器身份变化。

绑定中途失败会撤销作用域已建立的全部订阅、尝试释放模块，再将原绑定异常传给阶段宿主；模块释放异常逐项记录，不阻断其余清理。若宿主仍允许该 Feature 继续 Tick，可以重新尝试绑定。释放顺序先关闭作用域，再释放模块，不能在模块 `Dispose` 中依赖快照回调写入表现状态。作用域借用分发器；解码器注册仍属于原路由表，不随订阅清理撤销。

同局路由重绑保留已有玩法状态，切换对局沿用已有状态重置规则；绑定失败不回滚已完成的表现状态写入。该入口与 [`BattleOutcomeFeature`](../Runtime/Game/Battle/Presentation/Gameplay/BattleOutcomeFeature.cs) 共用绑定校验，但结算身份、权威结果和同步恢复规则各自保持原契约。分发器同步派发，允许在类型化回调内释放已有订阅：尚未执行的已释放回调立即停止，其他消费者保持顺序；回调内新增订阅的派发时机没有保证。

[`BattleSyncFeature`](../Runtime/Game/Battle/Presentation/Snapshots/BattleSyncFeature.cs) 只在所需订阅全部成功后缓存绑定身份；缺少正式路由会撤销本次已安装的订阅并向阶段宿主报告异常。补齐路由且宿主仍允许 Tick 时可重试。[`ViewEventAdapterLifecycle`](../Runtime/Game/Battle/Presentation/Features/View/Shared/ViewEventAdapterLifecycle.cs) 复用同一快照绑定校验，并在每次投递前确认接收器仍是当前视图的 `EventSink`。替换接收器或路由换代后，旧快照回调立即停止；下一次 Refresh 再安装新订阅。构造失败会先撤销部分订阅，成功绑定上的重复 Tick / Refresh 不会重复订阅。Trigger 仍独立按原来源策略接线。

ActorSpawn / ActorDespawn 由正式 Battle 注册表的命令处理器唯一消费；`BattleSyncFeature` 负责 CharacterAction、StateHash 和按插值开关选择的直接 Transform。单独挂载该 Feature 不会安装 Actor 生命周期处理器，宿主须装配 Battle 注册表。确认帧侧也沿用同一分工，不再重复订阅出生和退场。

正式会话、确认帧侧和虚拟会话宿主均通过绑定作用域装配 raw 管线及命令处理器：先准备订阅，绑定上下文后固定本次代际，再允许消费。同一分发器重新绑定也会使旧作用域失效；旧宿主释放不会清除新绑定。Pipeline 附加相同作用域的有效性查询，在解码前及每个 Stage 前复核；Stage 内换代或释放会中止旧管线后续阶段及嵌套派发。已进入的回调和已完成写入不回滚，直接持有公共分发器的外部消费者仍须自行采用绑定守卫。

正式会话宿主在创建及发布路由前校验 `EnabledSnapshotRegistryIds`：null / 空数组表示全部；非空时按大小写精确匹配，拒绝未知、null 或空标识，并要求同时包含 `battle` 与 `shared`。当前宿主的实体生命周期命令、姿态、动作、时钟和其他表现消费者依赖两者；不能只裁剪注册表却保留消费者。验证失败由既有会话控制器清理本次装配，允许后续重试；重建仍先释放本宿主旧路由，不提供失败回滚到旧路由的事务保证。独立消费者可自行使用通用 Builder 组合注册表。

Actor 快照批量消费在实体创建、补组件、VFX 清理与退场通知之后复核路由代际和实体运行时归属。回调更换路由后停止旧批次；销毁只解绑捕获的旧实体，保留回调中新建的同 ActorId 映射。这不是批次事务：已完成的工厂创建、身份记录和其他写入不会撤销，工厂内部也不提供回调期间的原子创建。

**接口迁移：** `IGameplayProjectionModule.Bind` 的首参数由 `FrameSnapshotDispatcher` 改为已有 `ISnapshotDispatcher`。实现者需修改方法签名并重新编译；这是源码实现和二进制接口变更。使用具体分发器调用已更新模块的源码仍可编译。本次不保留绕过作用域的旧签名适配入口；自定义模块仍通过现有注册表在项目装配中注册。

### 新增玩法表现模块的接入验收

新增模块沿用 `GameplayPresentationProfileCatalog` 与 `GameplayPresentationModuleRegistry`，由 `UnityMobaFeatureFactoryProvider` 在创建 Feature 注册表前执行 `ValidateCatalog`。投影、HUD 和结算的 ID 均须注册；这一步只校验引用，不执行工厂。运行时创建模块时拒绝空结果，错误包含模块种类及 ID，工厂自身异常原样传播。工厂应返回由该宿主管理的新实例；工厂在返回前抛出时，其内部已创建但尚未交出的资源由工厂负责清理。

**只替换玩法 HUD：** 在本包已有的 Unity 装配中，从 `GameplayPresentationModuleRegistry.CreateStandard()` 起步，用 `RegisterHud` 为新实现注册一个新的 ID，再只替换目标玩法 profile 的 `HudModuleId`，保留 `ProjectionModuleId`、`SettlementModuleId` 和其他不相关字段。把 profile 与注册表一起交给 `UnityMobaFeatureFactoryProvider`；不要覆盖内置 ID，也不用重新注册默认投影或结算。新模块消费现有 `BattleGameplayPresentationState`，无需再订阅比分或复活快照。该接入点为包内装配入口，不是包外插件 API。

Feature 的安装依赖继续在 `MobaFeatureContract` 声明，交给现有阶段组合校验：`gameplay_presentation` 要求先安装 `session`，并提供 `IBattleGameplayPresentationSource`；跨阶段保留沿用 Battle 生命周期契约。该声明不自动推断模块需要哪些快照，也不自动启用路由。模块订阅的快照类型、操作码和对应宿主注册表须随接入说明列明；当前标准投影依赖 GameplayClock、GameplayMatch、GameplayRespawn，正式宿主仍要求 `battle` 和 `shared`。

| 验收项 | 预期行为 |
| --- | --- |
| 资料与依赖 | 缺模块注册、缺 session、缺来源端口或依赖顺序错误，在创建 Feature 前报告；资料校验不得执行模块工厂。 |
| 工厂失败 | 工厂抛错或返回空值，撤销宿主此前装好的时钟订阅；宿主仍允许 Tick 时可重试。 |
| 部分绑定失败 | 逐个缺少所需路由验证：已取得的订阅全部撤销，不再更新状态；补齐路由后重试可消费。模块 Dispose 抛错不能掩盖原绑定异常或阻断作用域清理。 |
| 重复挂载 | 同一 Feature、同一来源和状态的重复 OnAttach / Tick 不创建第二个模块；换来源或状态先释放旧绑定，再写入新目标。 |
| 卸载与重挂 | 重复 OnDetach 安全，卸载后的 Tick 不安装订阅；重新 OnAttach 创建新模块，旧模块不再消费。 |
| 来源退役 | 换 dispatcher 或同 dispatcher 路由换代后，旧 typed / raw 消费立即停止；同局保留与换局重置分别验收。 |

这些是模块接入合同，不提供绑定状态写入回滚、模块工厂或 Bind / Dispose 内递归挂载的事务保证，也不提供跨线程派发保证。纯模块还应直接通过 `ISnapshotDispatcher` 验证自身重复 Bind 和 Dispose 的令牌所有权，宿主作用域不会代替模块内部资源清理。

### 完整会话中的投影生命周期

同一局更换路由时，旧绑定立即失效，下一次 Tick 释放旧模块并绑定当前路由；已接收的玩法表现状态保留。进入新局由流程重置玩法表现和结算状态，再设置新局身份。`BattleOutcomeFeature` 更换来源或结算状态对象时也先退订，防止回调继续写入旧目标。

正式阶段的绑定失败遵循宿主故障策略：标准配置在安装失败或默认 `FaultFlow` Tick 失败时锁定流程并清理，不自动重试。前表的“可重试”以宿主允许继续调用为前提。正常权威结束保留结果供结算读取；会话失败返回大厅，不进入结算。返回期间先卸载投影消费者，再等待会话异步释放完成；清理未完成前不能进入下一局。

恢复接入须同时检查权威提交和消费者重绑：StateSync 缺少基线或世界导入失败时不发布已提交表现，成功后才由当前路由投递给 View Adapter 和 HUD。FrameSync 仍按其输入帧、检查点和重演合同恢复；两种模式复用投影消费，不共用恢复游标。

接入验收应覆盖 Prepare 到 InMatch 保留同一模块、同局换路由、返回后再开局、异步退出阻塞、会话失败和权威结束、安装及 Tick 绑定失败。重复 OnAttach / Tick 的幂等范围是同一个 Feature 实例；不能据此认为任意重复调用安装入口都会按 Feature ID 去重。

实际 HUD 的两层绑定要分别检查：路由更换时重绑 `BattleHudSnapshotController`，同一局、同一表现状态对象仍保留玩法 HUD 模块及其状态订阅；更换表现状态对象才重新创建玩法 HUD 模块。退出时先释放这些消费者，再等待会话完成异步清理。新局在收到快照前不显示上一局的时钟、比分或复活倒计时。

HUD 准备的新模块在旧模块释放成功后才交给宿主持有；Bind、设置本地角色或释放旧模块失败时，都会释放尚未交接的新模块。回滚清理也抛错时，通过 `AggregateException` 同时保留原错误与清理错误，交由原宿主故障策略处理；不保证恢复旧模块已释放的 UI，也不回滚 Bind 已完成的外部写入。

HUD 根节点可能来自共享 `UIRoot.Main`。模块只拥有自己创建的 UI 子节点和状态订阅，不能销毁借用的根、Canvas 或其他消费者的节点，也不能用“清空根下全部子节点”代替自身释放。部分 Bind 失败后仍须允许宿主调用 Dispose 清理已创建的资源；正常退出应同时撤下玩法 HUD、输入 UI 和失败提示。共享层及退出前后由其他消费者创建的旁支继续保留；没有共享根时，HUD 自建的 Canvas 由 HUD 释放。

模块工厂返回前的资源由工厂负责，成功返回后才交给宿主；抛错或返回空值时宿主没有模块可释放，但仍清理已装配的 HUD 资源。首次设置本地角色属于模块交接前的准备；安装后的角色更新失败按原 Tick 故障策略卸载整套消费者，不自动重新创建模块。

StateSync 的技能按钮使用 `BuildEffectivePlayerLoadouts()` 提供的当前有效名单。完整权威玩家基线可以晚于启动载荷到达，启动名单为空不应阻止创建模板；已有权威名单时也不回退启动名单。世界和 Tick 成功提交后先更新玩家绑定，再经正式路由发布 SkillState 与活动 Cue 基线，使同一批技能状态落到当前角色模板上。角色解除绑定时撤下按钮、技能等级和状态；重连重新绑定路由后，按下一份成功提交的完整基线重建冷却及状态。

多玩家的技能状态按当前主控 Actor 过滤；不能仅凭技能 ID 或条目顺序判断本地角色。主控身份由宿主提供，完整权威基线负责解析对应 Actor；主控没有绑定时，即使远端英雄技能相同，也不推断本地角色。此合同不授予网络客户端切换认证玩家的权限。

无显式预测的 StateSync HUD 完成路由订阅后，会通过可选 `IBattleHudCommittedStateSource` 向会话请求定向初始化。恢复宿主独占最近成功提交的玩家身份及 SkillState、活动 Cue、ShieldState、ActorIndicatorState 载荷副本；初始化按此顺序直接交给当前 HUD，不经全局 dispatcher，不重播伤害、事件或飘字。`RefreshPresentationState()` 在该链返回真表示本次可用通道已投递；返回假也可能是回调重入后终止剩余通道，不保证撤销已经投递的内容。重复快照仍按原准入去重，不是补发入口。

初始化以提交时本地单调时间为锚，扣除自身冷却、充能恢复、共享和全局冷却的剩余毫秒，并重建一致的冷却展示时间戳；冷却到零可撤下冷却展示，但不推算充能次数、施法进度或其他玩法状态。正剩余时间的持久 Cue 同时扣除剩余并增加已过时间，到期项不再初始化；零或负剩余时间沿用活动基线的无计时含义，不能把未知 Tag 当成已过期 Buff。护盾和指示器没有计时字段，保持成功提交值。缺失通道不合成空集合、不沿用上一提交；显式空活动集保留结束标记。调用方可在后续正常提交中获得新状态。

断线、要求全量恢复、换代和退出撤销可初始化截面；失败快照不能替换缓存。请求及每个通道间检查当前恢复门禁、路由代际、主控玩家、Actor 与实体版本、消费者及截面引用；回调释放、重绑或新提交即停止旧批次。显式预测绑定拒绝此初始化并等待原预测合成发布。FrameSync 仍请求本世界后续正常采集的活动基线，返回真只代表登记，不接入权威截面缓存，也不改变帧时钟或恢复策略。

HUD 状态条只释放自己创建的节点：运行时采用延迟销毁，EditMode 采用同步销毁，角色移除与整体清理保持一致。该行为支持无头 EditMode 消费验收，不代表已验证 PlayMode 延迟销毁时序或双 Unity 联网。

标准结算 Feature 只在 End 进入时从保留的玩法状态生成独立摘要，不继续订阅旧会话。会话失败不展示结算；返回大厅时清除摘要和命令端口引用，下一场结果生成新摘要。无头接入验收可断言实际 UI 文本、对象释放和摘要内容；IMGUI 绘制、画面与真实联网恢复须另行验证。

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
