# MOBA 示例分层审查与优化方向

> 文档类型：现状审计与演进提案（会话推进、Cue 交接、旧入口及 `view.abstractions` 退役已落地）  
> 事实基线：2026-12-12，本地工作树（基于 `cbbc80b87`，包含未提交改动）  
> 核校状态：对照包、程序集和 .NET 工程，核对两条同步链从会话到表现的交接；第 4 节区分后续退役候选与正式路径，已运行验证见第 5 节。
> 增量核校：第 6、7 节记录 2026-12-21 的表现交接与订阅绑定收敛，含分别验证的双链证据及未通过的扩展英雄用例，不外推为全文或全量表现回归通过。
> 当前实现审阅入口：[第 8 节：表现层投影实现图解](#8-表现层投影实现图解2026-12-21源码核校)。2026-12-22 更新：从战斗世界到 Unity 模型、动画、VFX、HUD 和结算，按数据来源、写入权限、时序及恢复逐项核对。其余章节保留各批历史和验收范围。
> 后续实施：第 9 节继续统一玩法投影与结算的订阅生命周期，补充纯模块接入契约、接口迁移及当前测试证据；第 8 节对应边界已同步更新。
> 下一批实施：第 10 节补齐绑定失败清理与重试、类型化回调内安全退订和 Actor 批次换代中止；记录 Unity 无头定向 110/110 与适用边界。
> 后续统一：第 11 节将正式会话、确认帧侧与虚拟会话宿主的 raw 管线和命令订阅接入绑定作用域，并统一 Actor 生命周期消费归属；第 8 节图解同步反映该分工。
> 阶段边界：第 12 节补齐 Pipeline 阶段间的换代与释放中止、安全增删阶段，以及正式宿主必需注册表的装配校验。
> 会话验收：第 14 节沿真实流程域和阶段安装器验证换局、异步退出和故障策略，并组合 StateSync 恢复运行时与 View Adapter / HUD；区分本地受控会话与真实模拟链证据。
> 消费者验收：第 15 节将实际 HUD Feature、标准玩法 HUD 模块与结算 Feature 接入流程组合，核对 UI 文本、释放、摘要交接及扩展模块清理失败。
> 共享容器验收：第 16 节核对借用 UI 根的释放责任，以及 HUD 工厂、首次角色绑定和安装后角色更新失败时的宿主清理。
> 权威 HUD 验收：第 17 节连通 StateSync 实际世界提交与完整 HUD，修复空启动名单阻断模板和 EditMode 状态条清理问题。
> 多玩家与重挂：第 18 节保留原限制与方案，第 19 节记录已确认且实施的无显式预测 StateSync HUD 定向初始化。

## 1. 结论

优先解决**谁驱动模拟、谁持有视图、谁转换数据**，不以包的数量作为目标。纯表现规则已经有独立程序集和 .NET 消费者，值得保留；缺口主要在会话装配、协议到表现的交接，以及一个包内不同程序集的真实依赖。这里的「纯」指不依赖 UnityEngine、场景对象或平台设施，不等于框架通用，也不等于所有 C# 代码都应该放进表现层。

本文只讨论 MOBA 示例的跨包职责。快照、Cue 与表现调用细节见[现有表现专题](04-SnapshotPresentationPrediction.md)，状态同步恢复及已确认范围见[状态同步实施设计](52-MobaStateSyncClientWorldReconciliation.md)和[双链预测回滚方案](../../07-NetworkSynchronization/03.2-FrameStatePredictionRollback.md)。本提案不替代其语义，也不改变玩法、协议或恢复规则。

## 2. 首批实施前核对的边界缺口

| 优先级 | 现状与源码证据 | 影响与判断 |
| --- | --- | --- |
| P0 · 推进时序 | [`BattleSessionFeature.HostBridges`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/Core/BattleSessionFeature.HostBridges.cs#L167) 在 `TickPresentation` 先调用 `TickNetworkBattleCastUpdate`，再插值、呈现候选和同步投影视图。[预测时钟实现](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/StateSync/AuthoritativeStateRecoveryRuntime.PredictionClock.cs#L163) 确实会采样输入、写入账本/推进候选并发送输入。 | 这个方法不是可以随画面一并关掉的表现步骤。不能把它整体迁给 Unity View，也不能让它同时挂在两个阶段；否则有漏推进或重复消费输入的风险。这里核实的是调用耦合，不是声称该风险已经导致线上故障。 |
| P1 · 会话与 Unity 装配 | [`BattlePresentationSessionResources`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Platform/Unity/Presentation/BattlePresentationSessionResources.cs) 的投影视图创建同时处理来源/能力检查、上下文、事件订阅和 `Vector3`/`Camera`；[`BattleSessionFeature.World`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/Core/BattleSessionFeature.World.cs#L65) 用 `JsonUtility` 加载网络序列化模块配置。 | 会话实施仍不能直接在无 Unity 的宿主复用。[Unity 表现数据源](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Platform/Unity/Presentation/UnityBattlePresentationDataSource.cs) 已经把资源加载留在平台端，首批沿用这个方向。 |
| P1 · 抽象层泄漏 | 首批实施前，`view.abstractions` 标记 `noEngineReferences`，却直接引用 MOBA Runtime、Share、协议等程序集；包清单只声明 `world.networkfragments`。当时的旧 `IBattleViewEventSink` 暴露 `ISnapshotEnvelope` 和协议快照类型，与位置插值、飘字和投射物特效等纯规则混在一包。 | 补齐清单只能让依赖显式，不能消除泄漏。3B 删除了旧快照接口及依赖，第 4 批迁移有效规则后退役整包。 |
| P2 · 投影跨层往返 | [`StateSyncPredictionPresentation`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/StateSync/StateSyncPredictionPresentation.cs#L39) 取得已提交的权威 Cue 及本地候选，解码并合并，再编码为 `WorldStateSnapshot`，馈入 `FrameSnapshots`。 | 现有快照派发应继续兼容。先区分已准入候选筛选、合并规则和快照适配；不因为存在编解码就断言有性能问题。若以后改为类型化直达，须另行确认派发顺序、实例键、完整基线撤下和订阅语义。 |
| P2 · 构建边界不等价 | [`Presentation.Gameplay.csproj`](../../../../src/AbilityKit.Demo.Moba.Presentation.Gameplay/AbilityKit.Demo.Moba.Presentation.Gameplay.csproj) 链接纯表现源码，而 [.NET `View.Runtime.csproj`](../../../../src/AbilityKit.Demo.Moba.View.Runtime/AbilityKit.Demo.Moba.View.Runtime.csproj) 显式挑选源码；Unity 由 [View Runtime asmdef](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/com.abilitykit.demo.moba.view.runtime.asmdef) 和子程序集划分。 | 同名 .NET 工程跑通，不等于 Unity 整包或整个会话都可移植。依赖检查必须核对「文件由谁编译」「它实际依赖谁」「消费者能否单独装配」，不只搜 `using UnityEngine`。 |

## 3. 建议的职责归属

| 层 | 持有什么 | 不应持有什么 |
| --- | --- | --- |
| MOBA 战斗逻辑 | Actor/技能/Buff/弹体等状态、共享固定步长执行、已有领域输出与快照采集 | Unity 显示对象、UI 生命周期、某种客户端会话独占的恢复编排 |
| 客户端会话与同步适配 | 启停、时钟、输入、帧推进或权威基线恢复、候选发布、协议路由及转换；按同步模式选择策略 | `Camera`、资源实例化、HUD 布局，以及复制一份玩法规则 |
| 纯表现逻辑 | 可移植投影 DTO、角色/弹体视图状态、插值、Cue 对账与幂等、显示规则 | 协议游标推进、输入提交、恢复事务、直接读取或写入战斗世界、Unity API |
| Unity 表现与应用装配 | 场景、相机、资源、GameObject、动画/VFX/HUD 实例；应用入口连接会话、输入采样源与表现 | 作为输入/世界推进的必要消费者；在显示回调补发玩法效果 |

**依赖方向**：应用装配连接会话与 Unity 表现；会话使用共享战斗世界和同步适配；协议/快照适配向纯表现输入转换，纯表现只依赖必要契约；Unity 实现消费显示输出并持有平台资源。优先组合现有 `Presentation.Contracts/Core/Adapter` 和已有生命周期端口。`share` 包内已有 Contracts、ProtocolAdapter、SnapshotAdapter 等不同程序集，不按名字把整个包判为纯层或一次性搬迁。先收敛程序集，只有出现独立消费、发布或依赖约束时才拆 UPM 包；合包也必须先核对实际消费者与兼容承诺。

### 同步链不能合并成一种恢复流程

- **帧同步**：[`DefaultBattleSessionWorldInstaller`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/Sim/IBattleSessionWorldInstaller.cs) 的非状态同步安装分支进入 [`RemoteDrivenWorldInstaller`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/FrameSync/RemoteDrivenWorldInstaller.cs)；`TickRemoteDrivenSimulation` 进入帧同步本地模拟路径。权威输入帧和检查点重演在会话链中处理；预测/确认对照视图是读取方。模板附带状态推送时，不能把状态导入能力当作帧时钟或主同步模式。
- **状态同步**：同一安装入口按 `UsesStateSyncAuthority` 选择 [`StateSyncWorldRuntime`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/StateSync/StateSyncWorldRuntime.cs)；[`AuthoritativeStateRecoveryRuntime`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/StateSync/AuthoritativeStateRecoveryRuntime.cs) 管理权威导入，候选时钟与输入在当前会话中独立推进。表现只读已提交权威和已准入候选数据，不取得恢复所有权。快照 ID、可靠事件水位、状态同步输入确认和帧同步确认帧不能相互替代。

## 4. 推荐实施顺序与退出条件

| 批次 | 具体改动建议 | 验收与暂不触碰 |
| --- | --- | --- |
| 0 · 固定基线 | 补一张 `package.json → asmdef → .NET 编译源码 → 实际消费者` 依赖矩阵。先给 `TickPresentation` 内的推进、插值、呈现顺序及退出行为补行为基线，区分既有兼容例外和应拦截的新增依赖。 | 沿用 [`PureAssemblyBoundaryTests`](../../../../src/AbilityKit.Demo.Moba.Presentation.Core.Tests/PureAssemblyBoundaryTests.cs) 的测试归属，扩展检查到明确的直接/传递依赖及 Unity/.NET 源文件映射；按迁移切片收紧，不放宽已有约束，不新建平行 gate。 |
| 1 · 首个试点 | 在现有 View Runtime 内，只做「会话驱动、Unity 投影视图消费」。先让会话显式持有现有 `TickNetworkBattleCastUpdate` 调用，保持同一帧相对顺序、输入准入和只调用一次。再以一个帧同步预测/确认对照视图为最小装配切片：会话交付既有投影来源，Unity 侧持有相机、偏移和视图实例，通过现有路径连接。 | 无视图时会话仍推进；有视图时帧序、HUD 输入和呈现结果不变。覆盖重复注册、来源切换、事件解订阅、离开/重连清理；保留外部入口兼容壳（如需），只委托一份实现。暂不拆 UPM、变更时钟/输入账本语义或迁移全部 `BattleSessionFeature`，变更时序/所有权范围须先确认。 |
| 2 · 收敛数据交接 | 从一个 Cue 消费者入手，把协议载体留在路由适配，纯层只接收其实际需要的数据；盘点 `view.abstractions` 中的 DTO、规则和协议端口，再收敛引用。评估是否值得消除状态同步 Cue 的编码往返，不把它和第一批绑在一起。 | 保持字段、身份、顺序、去重、回滚/撤下、全量基线与失败处理。不要为了少一个映射而让纯层读世界容器；不改 wire、生成产物与英雄配置。 |
| 3 · 退役兼容 | 先统一 Unity Cue 消费入口，再删无消费者的旧协议 sink 与重复 Cue 模型；独立清理会话构造重载。见下方退役清单。 | 迁调用方与删旧入口同批；不增加同义 DTO、备用路由或永久转发壳。 |
| 4 · 退役旧抽象包 | 有效规则归入既有纯程序集，无消费者的类型不迁移。核对运行时、录制预览、测试和资源引用后退役 `view.abstractions`，不另拆包。 | 验证 Unity Runtime、Editor 和 .NET 消费；涉及发布时另测独立安装、Player/AOT 和生成注册。 |

首批确认范围是：**保持输入、时钟和恢复语义不变，先拆清会话推进与 Unity 投影视图装配，不新建包**。协议 DTO、公共接口和恢复所有权的契约变化不包含在首批之内。

### 首批落地

- `BattleSessionRuntime` 在装配 `SessionTickLoopController` 时传入会话步骤。该步骤在远端驱动与确认模拟之后、插值与视图之前调用一次，仍只对状态同步会话调用 `TickNetworkBattleCastUpdate`。首批保留的三参数构造在 3C 退役，`ISessionTickLoopPort` 不变。未改变输入账本、时钟、固定步长或恢复策略。
- 帧同步会话仍判断模式和世界是否就绪，并提供原有预测/确认来源；Unity 平台的 `BattlePresentationSessionResources` 负责对照视图 ID、零偏移、实例注册及失败清理。现有入口、资源生命周期和依赖程序集不变；没有把整个会话迁出 Unity View Runtime。

### 第二批落地：Cue 交接

- 正常快照订阅沿用 `PresentationCueSnapshotRoute` 解码和既有派发顺序。[`BattleSnapshotViewAdapter`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/ViewEvents/Snapshot/BattleSnapshotViewAdapter.cs) 检查订阅代际后，从信封提取表现帧号；VFX sink 只接收原顺序的 `PresentationCueData[]` 和帧号。`SourceFrame` 的优先级、非帧信封回退为 `0`、去重和回滚代际处理均不变。旧 sink 接口继续接收原信封，`BattleViewEventSink` 的旧方法委托给同一实现。
- `view.abstractions` 移除了对战斗 Runtime、完整 Share 等不使用的程序集引用。纯 DTO 和规则只需表现契约；保留的旧快照 sink 仍直接使用 MOBA Protocol 和 NetworkFragments，包清单按真实依赖声明，不再依赖整个项目的隐式可见性。旧接口签名和程序集身份不变，独立 UPM 安装尚未验收。
- 两条同步链共用上述消费边界；不改变任何同步链的生产、时钟、恢复或协议字段。状态同步 Cue 合并后的重新编码仍保留：它把完整活动基线送回既有派发器，不属于这次消费端整理。没有测量证据表明该往返是瓶颈；若要改为类型化直达，另行确认其他订阅者、完整基线结束标记、顺序与失败隔离的等价性。

### 兼容退役：迁完调用方，同批删除旧入口

目标是每种交接语义只保留一份契约和实现。第二批的兼容分支只是过渡；不保留旧签名的转发、不引入第三份 Cue DTO，也不把具有独立职责的订阅者误删。仓库的[发布清单](../../../../tools/publish/release-manifest.json)将 `com.abilitykit.demo.*` 排除在框架发布外，本地没有匹配的 MOBA 包标签；这是可收敛仓内示例 API 的证据，不是所有外部源码消费者均不存在的证明。

| 切片 | 现有调用方与证据 | 最终入口与同批删除项 | 回归与退出条件 |
| --- | --- | --- | --- |
| 3A · Unity Cue 唯一入口（已实施） | 正式 `BattleViewEventSink`、`DebugBattleViewEventSink` 和测试替身已统一实现运行时 `IBattleViewEventSink` 的 `ApplyPresentationCues`。重连用例使用正式路由与适配器，重建视图时显式解绑、重绑；Jhin 回滚用例保留定向筛选并传入实际帧号。 | `PresentationCueSnapshotRoute` 产出 `PresentationCueData[]`；`BattleSnapshotViewAdapter` 取帧号并调用唯一入口。已删除 `OnPresentationCueSnapshot(ISnapshotEnvelope, …)`、类型探测与回退、正式 sink 转发壳、过渡用 `IBattlePresentationCueConsumer` 和旧路专用替身。其他事件的信封口不改签。 | 定向回归覆盖帧信封、无帧回退、保留 `SourceFrame`、批次顺序与次数、代际/退订、空/分批基线与撤下、Debug 摘要。帧同步与状态同步分别记录，见第 5 节。 |
| 3B · 删除废弃快照契约和重复 Cue 模型（已实施） | 复核仓内源码及资源 GUID 后，删除 `AbilityKit.Demo.Moba.View.Abstractions.Battle.View.IBattleViewEventSink` 与只在该集合内部互引的 DTO、模型和静态 Resolver，四份源文件及 `.meta` 一并退役。 | 只保留 `Presentation.Contracts` 的 `PresentationCueData` 和 `Presentation.Adapter` 的 Resolver、Key、放置规则；录制仍读取既有快照条目，运行时与编辑器预览仍走正式实现。`view.abstractions` 不再引用 Contracts、MOBA Protocol 或 NetworkFragments，也不再声明任何 UPM 依赖，锁文件已由 Unity 解析更新。 | 纯程序集边界测试断言无引擎引用、无程序集引用、无包依赖。运行时和录制预览定向结果、Adapter 套件的未通过项分开记录，见第 5 节。 |
| 3C · 删除会话构造兼容（已实施） | `BattleSessionRuntime` 继续注入原有会话回调；原三参数构造的四处 Core 测试调用改为显式传 `null`。 | 仅保留四参数构造，无默认参数或转发重载。会话推进没有移回表现 port。 | .NET 定向验证无回调、无视图、零/多个固定步、无会话和非法步长，顺序仍为确认模拟 → 会话步骤 → 表现。两条同步链各自通过定向验收，见第 5 节。 |
| 4 · 归拢纯规则并退役抽象包（已实施） | 伤害文本、飘字颜色、采样时间和弹体快照特效选择迁入 [`Presentation.Core`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Logic/Presentation/Core)。HUD 和世界飘字共用文本格式化；运行时和编辑器预览共用配置到纯选型规则的适配。 | 保留 Unity 颜色、坐标、资源回退与放置适配；删除只转发文本和坐标的包装。无消费者的旧位置缓冲/插值、HUD/时钟/壳体端口及实体分类直接退役，现用插值链和 Unity 端口不变。已删除旧包及 Runtime、Editor、测试程序集引用，Unity 已更新锁文件。 | .NET 和 Unity EditMode 定向通过，覆盖纯规则、快照放置/资源回退、采样时间和录制预览。完整联机与 Player 未验证，见第 5 节。 |

### 第 5 批：收敛 Console / ET 的共享 Cue 入口（已实施）

| 宿主 | 退役证据与保留路径 |
| --- | --- |
| Console | [`ConsoleBattleBootstrapper`](../../../../src/AbilityKit.Demo.Moba.Console/Bootstrap/ConsoleBattleBootstrapper.cs) 的旧派发器只有创建、订阅和释放，没有输入。改前帧同步探针经正式 bootstrap 推进 3 帧，逻辑世界已有活动 Cue，旧派发器收到 0 条、VFX 0 个；状态同步向同一 bootstrap 所装配适配器的正式类型化推送回调注入本地数据，接收第 42 帧及 1 个 Actor，Cue 和 VFX 仍为 0（未建立网络连接）。已删私有派发器、旧 initializer、sink、presenter 和未装配的上下文槽位；在原 Tick 位置直接向 VFX manager 交接原有逻辑时间，保留同步后的 Actor 状态绑定、视图时间线及两种录制。没有另建 Console Cue 旁路。 |
| ET | [`ETMobaBattleDriver`](../../../../src/AbilityKit.Demo.ET.Logic/Model/Driver/ETMobaBattleDriver.cs) 的旧 Cue 解码只服务于 `DispatchViewSnapshot`，正式普通 sink 与自动化 sink 的末端均为空，仓内未发现其他注入。已删 ET 专属 Cue 解码及转发；`Presentation.SnapshotAdapter` 仍为 Actor、伤害等非 Cue 路由所用，不删引用。保留 `IETViewEventSink` 的帧 Tick 和非 Cue 快照路径。 |
| Share | 第 5 批删除共享 `IBattleViewEventSink.OnPresentationCueSnapshot`、基类列表转发与单条 hook、当时 `SnapshotViewAdapter` 的 Cue 订阅，以及只供此链的 `FrameSnapshotData` Cue 槽位；适配器整件在第 6 批退役。 |

只收敛仓内示例消费端；未改世界 Cue 采集、公共解码、时钟归属、恢复、协议或录制预览。若将来要求 Console 输出 Cue，先确认两条同步链各自的正式来源、顺序、基线/撤下及清理语义，再用类型化条目交接，不恢复旧包装。测试范围见第 5 节。

### 第 6 批：ET 资源装配对齐与 Share 旧适配器退役（已实施）

- **ET 资源只由宿主装配。** `ETBattleComponentSystem.InitializeBattle` 将调用者给出的 `ITextAssetLoader` 传到驱动，后者沿既有 `MobaSessionCoordinatorHost` 注册进世界。`ETTextAssetLoader` 对无后缀文本资源名映射到 `.json`，已带扩展名的文本与二进制路径不变。`ETBattleWorldFactory` 复用运行时计划工厂，以宿主 profile 读取已复制到 App 输出的 `luban/ability/ability_trigger_plans.json` 和 `luban/ability/rules`，不回退到旧目录，不修改发布物、技能配置或校验策略。
- **Share 不再提供旧适配器基类。** 仓内唯一 `SnapshotViewAdapter` 实例和 `BaseBattleViewEventSink` 子类都在同一胶水测试中；`IViewEventAdapter` 及两个子接口没有实现或引用，三份脚本的 GUID 无资源引用。示例包不在框架发布清单内，README 已去除旧入口。删除三份源文件及 `.meta`、胶水用例和替身；保留派发器自身的四项列表用例、ET 实现的共享 `IBattleViewEventSink`、Unity `BattleSnapshotViewAdapter` 和其他独立契约。
- **后续先盘点 ET 的开局与帧边界。** 对齐后正式 ET Demo 已进入战斗；两条冒烟同样出现 `AlreadyStarted`，并缺少 ActorSpawn、StateHash、事件快照。先沿实际 World 开局、ET 开局请求、输入执行和快照采集核对所有者及证据，再决定是否需要调整宿主驱动或更新测试夹具。不能仅凭超时断定原因，也不绕过断言、修改技能或替换同步时钟。本批未改这些行为。

### 第 7 批：ET 开局与快照消费收敛（已实施）

- **唯一开局。** 世界初始化时 `StartGameStage` 已应用 `MobaBattleStartPlan`、建立玩家 Actor 并准备首次出生输出；失败会中止初始化。ET 房间就绪只启动已初始化的 Tick，删除二次 game-start 请求、重复构造的出生数据和 `AlreadyStarted` 兼容分支。没有改动真实开局所有者。
- **唯一采集。** 原 `MobaBattleDriverHost.Step` 在无人注册位置回调时仍批量取快照，提前消费一次性输出；单独退役该回调后，两条 ET 冒烟都恢复两个 `ActorSpawn`，但仍没有 `StateHash`。`CollectSnapshots` 原先检查的是运行时门面不实现的 `IMobaBattleOutputPort`，因此只读一条，持续输出的 Transform 优先于 Hash。删除这个退化路径，宿主直接转发到 `IMobaBattleRuntimePort.CollectSnapshots`。ET 探针订阅派发器并读取缓存，没有独立采集快照。
- **输入只派发一次。** 已进入运行时派发的批次，无论全部处理、部分处理或无命令被处理，都不改帧重投；拒绝仍记录。两条冒烟的 ET 待处理队列从积压变为空。ET Demo 的计划仍标记 `SnapshotAuthority`，工厂实际用 `Local + Lockstep` 配置，ET 手动驱动本地固定步长；本批未据计划标签调整实际同步模式、输入归属或恢复语义。
- **下一批分开验证两个剩余路径。** 伤害用例已施放并进入冷却，但日志分别出现 dash 缺 Motion 和 `emit` 找不到 emitter，仍无预期伤害、耗蓝或事件；先核对发布资源及宿主装配，再比对用例与当前配置的预期。自流血用例的槽 4 已到运行时，但使用敌方目标时被 `skill.cast.noEligibleTarget` 拒绝；先核对发布版目标规则与用例夹具。另有 Demo 自动化提交固定玩家 `1` 的移动被权限拒绝，单独核对宿主玩家 ID 来源。不得通过英雄分支或降低断言掩盖差异。

### 第 8 批：ET 统一发布配置与自动化身份（已实施）

- **配置只用共享发布资产。** ET App 移除 40 份本地覆盖 JSON；配置预检读取应用输出中的 Luban 表、已发布 Flow 和编译 Trigger Plan，不回查旧目录。ET 本地房间主动槽与发布版廉颇一致，使用普攻 `10010001`，不再把未发布的 `10010401` 硬塞进玩家配置。
- **自动化脱离表现。** 组合根在世界开局成功后按本地 `PlayerId` 和运行时绑定初始化可选输入自动化，删除仅为该功能存在的快照 sink 和组合 sink。两条冒烟未再出现 `AuthorityRejected`；快照订阅仍由探针负责。
- **剩余失败分开处理。** 伤害探针仅将两次施法移到首帧执行之后，`Motion` 警告消失，但未出现伤害事件；`emit` 缺失 `400001` 仍出现，且该动作只产生表现请求，不能当成伤害失败的根因。正式 `10010101` 一级成本为 `0`，不可能满足旧用例要求的至少 `50` 耗蓝；当前敌方模板起始 HP 为 `50000`，旧用例使用绝对阈值 `150`。自流血旧用例仍提交槽 4 并被 `skill.cast.noEligibleTarget` 拒绝；当前正式技能表不包含 `10010401`，残留的编译 Trigger `10004` 不能使之成为合法技能。
- **下一批建议。** ET 伤害冒烟使用当前发布技能与可控距离，保留命中、冷却、防重复和一次资源扣减断言；资源断言选有已发布成本的技能，预先核对预期值。自流血如仍需独立覆盖，迁入显式测试夹具并验证 Buff 挂载、周期伤害和清理，不放回正式构建；否则由明确覆盖同类契约的已发布技能场景替代后再退役旧用例。两条正式用例的战斗断言和发布资产本批未改。

### 第 9 批：ET 与纯逻辑验收分层（已实施）

- **ET 只验收正式本地接线。** 配置预检与启动共用同一 JSON 用例，退役 C# 冒烟默认和后台自动化默认。以已发布的安妮 W `30030301` 验证移动、施法、目标实扣血、类型化命中和快照；第 100 帧在冷却期内重试，验证不追加伤害、不重复扣蓝、不重置冷却。门禁独立运行两次并比较战斗签名，产物留在 `local/Logs/`。
- **自流血只在逻辑测试夹具中验证。** 用测试专有 Buff 和计划覆盖自施挂载、两次周期实扣血、到期移除及不再扣血。删除旧 ET self-bleed 用例，不恢复旧技能或发布资产。
- **下一批先查 ET 装配。** 妲己 Q 初次施放已在 ET 进入冷却并扣费，但投射物启动报 `Projectile launch requires valid frame time`；安妮 W 的直接伤害通过，仍见 `emit` 缺少 emitter `400001`。分别核对 ET 固定步长注入、触发动作引用与发布表的正式来源。不把直伤通过当作投射物、表现资源或网络同步通过，也不恢复 ET 本地覆盖配置。

### 第 10 批：ET 本地帧时间接线与旧 Emit 引用盘点

- **帧时间缺口已修复。** `EntitasWorld.Tick` 推进 `IWorldClock`，不推进 `IFrameTime`；ET 手动驱动此前也未对齐后者，投射物校验读到零步长。ET 本地驱动现在先检查运行门禁和帧护栏，用已有 `IFrameTimeAligner` 对齐下一帧，再提交输入、驱动世界，并且只在帧提交后采集快照。没有新增时钟、改共享执行机制或接管任一网络同步链。
- **直伤与追踪弹分别验收。** 保留安妮 W 的冷却期拒绝回归，并新增妲己 W 的同一弹体生成、命中和实扣血。妲己 Q 的本地探针已出弹但未命中，不作为通过项；追踪弹通过不代表非追踪弹覆盖。
- **Emitter 并非 ET 漏装。** 当前 `emitters` 发布表和旧 ET 副本都只有 `1`、`2`；Git 修订 `baaa2c985` 移除了测试用 `400001`（`TestEmitterAoe` → `300001`）。触发作者源与已编译计划仍有 `20001`、`22001` 的引用；`20001` 订阅 `skill.cast.complete`，安妮直伤冒烟会触发这条过期引用，`22001` 则是 Callable，不能因未观察到调用就判定整条计划无消费者。
### 第 11 批：清理已退役 Emit 引用并同步 ET 配置

- **先修作者源，再重建运行时。** 从 `moba-buffs.trigger.json` 移除 `20001` 指向 `400001` 的 `emit`，保留 `skill.cast.complete` 和 `debug_log`。在隔离项目用正式入口导入、发布和核对；逐条比较确认编译计划只少这一动作，字符串表与黑板定义不变。只同步该作者源、Buff 模块及 Unity/Console 两份发布计划，不覆盖其他模块的工作中改动。ET 重新构建时直接取 Console 的 Luban 配置，不新增 ET 副本、过滤或兜底。
- **本批暂留 `22001`。** 它是 Callable，`emit` 是唯一动作；只删动作会触发空计划诊断 `TRG2005`。消费者与退役结论见第 12 批。

### 第 12 批：退役无消费者的 Callable `22001`

- **按实际加载路径核对消费者。** Unity、Console 的正式 Flow 聚合都没有 `10001`；命中 `22001` 的旧 Console `skill_flows_10001.json` 不在 Unity、Console 或 ET 的加载路径。现行 Luban 运行表、目录规则和正式 Flow 没有该引用；聚合内可传递计划 ID 的动作参数均为常量，不指向 `22001`。历史迁移源中的同 ID 定义不参与正式装载。
- **整条退役，不保留兼容桩。** 删除 Callable 作者定义和旧 Console Flow 分片，经正式导入、发布、核对后同步被动模块及两份执行计划。计划由 295 条变为 294 条，其他规则、字符串表和黑板不变。保留维迦模块原有的未发布编辑，不纳入本批发布；不改宿主或共享执行链。归档迁移源及其消费者另行盘点，不与运行时退役混在一起。

### 第 13 批：历史配置分发盘点（未改打包）

MSBuild 的 `GetCopyToOutputDirectoryItems` 与 `GetCopyToPublishDirectoryItems` 对 `Configs/` 计算出相同清单。按目标路径去重，Console 为 482 项、ET 为 288 项；差值来自 ET 已排除的非 Luban 旧触发目录。`.NET` MOBA Tests 和 AI Training Runner 当前也各复制 482 项；这是打包依赖证据，不等于它们读取了每个文件。

| `Configs/` 下的范围 | 当前消费者与下一步 |
| --- | --- |
| `ability/triggers/**` | Console 分发 194 项，ET 已排除。正式运行时不读；旧同步工具仍以 Console 这棵目录为目标，Unity 原目录仍被初次迁移入口和迁移测试读取。先停分发，不删源码侧文件。 |
| `luban/ability/triggers/**` | 两端各分发 87 项，但 Console 和 ET 的触发器加载配置都不扫描它；现行 Luban 导出也过滤这类拆分文档。列入第一步停分发。 |
| `luban/ability/ability_trigger_plans.json`、`luban/ability/rules/**` | 两端正式聚合与覆盖入口，必须保留。不能排除整个 `luban/ability/`。 |
| `moba/skill_flows.json`、`moba/character_bindings.json`、`moba/character_hfsm_*.json`、正式 Luban 表及标签清单 | 仍有生产读取路径。`moba/` 并非纯归档，不能按顶层目录一起排除。 |
| 旧触发聚合、清单和源快照、`ability_nodes`、其余旧 `moba` 表或分片、`.meta` | 当前未把这些路径统一判死。旧同步入口或 Luban 文档重建仍可能依赖其源码或生成链；先按文件核对，再决定仅停分发还是退役。 |

**推荐实施顺序。** 先停分发两棵 `triggers` 目录，实施和验收见第 14 批；训练、测试和仓库历史文件退役另行核对。

### 第 14 批：Console 与 ET 停分发旧触发目录

- 在两个应用的配置复制规则中排除 `Configs/ability/triggers/**` 与 `Configs/luban/ability/triggers/**`。构建和发布共用同一条排除规则；正式聚合、规则、Flow、HFSM、标签及 ET 内置冒烟用例不受影响。仓库中的迁移资源不删除，发布源与运行时加载代码不改。
- .NET MOBA Tests 和 AI Training Runner 的配置复制清单未变，不把应用打包结论当作测试夹具或训练输入的退役依据。两类项目的读取路径和隔离验证见第 15 批。

### 第 15 批：测试夹具与训练输入盘点（未改打包）

| 消费者 | 已确认的读取路径 | 收紧边界 |
| --- | --- | --- |
| MOBA Tests | 宿主类用例用输出目录 `Configs/` 装配正式运行时；`ProjectileControlTests` 直接读输出的 `moba/actor_state_machines.json`，`MobaModifierConsumerContractTests` 直接读 `luban/moba/modifier_parameters.json`。触发加载基线直接比较仓库内的 Unity、Console 发布资源。 | 不按 `moba/` 顶层整块裁剪，也不迁移依赖仓库源码路径的夹具；首批只排除两棵旧 `triggers`。 |
| AI Training Runner | MOBA 环境构造默认 `BattleStartConfig` 后进入 Console 正式宿主，使用同一套发布输入。`training/duel.json` 属于独立的 Console `--training-stdio` 默认入口，不是 Runner `--environment moba` 的输入。 | 首批仍只排除两棵旧 `triggers`，不把 Runner 的读取结论推广到 Console 训练管道。 |

**实施边界。** 仅将两棵旧 `triggers` 排除出构建和发布；测试夹具、训练输入和仓库迁移资源不动。实施与验收见第 16 批。

### 第 16 批：MOBA Tests 与 AI Training Runner 停分发旧触发目录

- 两个项目的配置复制项均排除 `Configs/ability/triggers/**` 与 `Configs/luban/ability/triggers/**`，保留其他配置的相对路径与来源。没有改加载器、训练行为、测试夹具或仓库迁移源。
- 重复复制规则按第 17 批的项目引用和实际产物验证结果退役。

### 第 17 批：MOBA Tests 与 AI Training Runner 复用 Console 配置复制

- 删除两个项目内直接复制 Console `Configs/` 的规则。MOBA Tests 直接引用 Console；Runner 经 MOBA AI 引用 Console。两者继续通过原项目引用使用 Console 定义的配置清单与旧目录排除规则；未改变引用图、配置归属、加载器或迁移源。
- 分别模拟单删和双删：构建复制清单的 201 项目标路径和源文件均未变化。单独查询 `GetCopyToPublishDirectoryItems` 未反映完整发布流程中的引用配置，因此以全新目录里的实际发布产物（含 `--no-build`）和哈希判定是否等价。引用 Runner 的 AI Inference Tests、Shooter Runtime Tests 的构建复制清单也未变化。
- ET App 的显式复制另见第 18 批，不把 Console 项目引用传递的结论推广到 ET。

### 第 18 批：确认 ET App 保留显式配置装配

- ET App 的项目引用图包含 MOBA Host，不包含 Console。App 从 Console 的发布资源目录显式复制共享 `Configs/`，不依赖 Console 宿主程序集；隔离去掉该项后，无项目引用补齐配置，因此保留此规则，不增加宿主依赖。
- `SmokeCases/damage.json` 由 ET App 单独复制，供不传用例路径时使用；追踪弹用例由 `tools/run_et_battle_smoke.ps1` 显式传入，不随应用默认分发。删除共享配置的探针仍带默认用例，但配置预检报 `ConfigRootMissing`；两类资源不能互替。
- ET 隐式配置回查的调用方和退役结果见第 19 批。

### 第 19 批：退役 ET 加载器的父目录回查

- [`ETTextAssetLoader`](../../../../src/AbilityKit.Demo.ET.Logic/Model/Platform/Config/ETTextAssetLoader.cs) 默认根固定为 `AppContext.BaseDirectory/Configs`，与 App 预检和打包目录一致。仓库内的进程启动与战斗服务模块均使用默认构造，未找到依赖嵌套目录回查的正式接入。删除父目录搜索和回退到应用根目录，保留调用方显式提供配置根及现有资产读取接口。
- Console 的默认查找和不同入口的消费差异见第 20 批。

### 第 20 批：Console 配置目录回退盘点（未改运行时）

[`ConsoleTextAssetLoader`](../../../../src/AbilityKit.Demo.Moba.Console/Bootstrap/ConsoleTextAssetLoader.cs) 的默认顺序为程序集同目录 `Configs/`、向上找第一处 `Configs/`、从程序集目录回退四级后拼接 `AbilityKit.Demo.Moba.Console/Configs`。最后一条会让缺配置的包读到源码树。显式传入根目录不走这条顺序；`ConsoleTriggerPlanTextSource` 的规则目录枚举也使用同一个加载器的根。

| 入口 | 生效路径与盘点结论 |
| --- | --- |
| Console 直接启动 / `--test` | 先由 `ConsoleConfigLoader` 读取 `luban/moba/battle_start.json`，再由 `ConsoleConfigModule` 装配共享配置。三种有配置的隔离布局均读到预期文件，但本轮直接启动均在玩家等级 `InvalidLevel` 处失败；同目录的正式布局也一样。普通启动链还不能作为回查退役的正向验收。 |
| Console `--training-stdio [match.json]` | 默认对局文件固定读程序集旁 `Configs/training/duel.json`，不回查；传入 `match.json` 只替换对局描述，不设置世界配置根。显式指定对局后，三个配置布局下 `reset`、`step`、`close` 的回复一致；完全无配置时 `reset` 与 `step` 返回失败。 |
| AI Training Runner `--environment moba` | 使用 `BattleStartConfig.CreateDefault()` 进入 Console 宿主，世界配置仍用默认加载器，不读取 `training/duel.json`。三个配置布局各跑两回合、240 步，摘要与 rollout 字节相同；没有配置时运行失败。 |
| .NET 测试 | 默认加载器读随测试产物复制的配置；Trigger Plan 基线和部分 Luban 用例显式传入发布资产目录来核对内容，不依赖默认回查。两种调用应保留各自契约。 |

- Console 直启的配置契约修复见第 21 批；动画动作计数失败与根目录回退分开处理。

### 第 21 批：从生产表恢复 Console 开局配置

- `J-战斗场景表.xlsx` 的「战斗开局」是 `battle_start.json` 的来源，旧 `BattlePlayer` 只有身份和站位等字段。将等级、属性模板、普攻、主动技能和单位类型补入生产表及 Luban 定义；保留原阵容、站位、AI 与同步模式。等级和类型沿用示例装配，技能和属性模板对齐正式角色及属性表，不采用 C# 默认阵容把首个主动技能当普攻的值。导出检查拒绝无效等级、空技能清单及无效引用，运行时仍要求显式装配。
- 用正式发布计划同步 Console 和 Unity 的 JSON、二进制及对应生成类型。仅发布开局相关六份产物，不一并更新既有 `model_animations` 漂移，不改运行时、配置回查或网络语义。直启使用既有 `SYNC_MODE=Lockstep` 覆盖做本地验收；生产表原有 `SnapshotAuthority` 未改，未连接状态同步服务。
- Console 两条默认回退已在第 22 批退役。

### 第 22 批：退役 Console 加载器的父目录和源码树回退

- [`ConsoleTextAssetLoader`](../../../../src/AbilityKit.Demo.Moba.Console/Bootstrap/ConsoleTextAssetLoader.cs) 和 ET 加载器一样，默认只从 `AppContext.BaseDirectory/Configs` 取配置，不再向上找 `Configs/`，也不回到源码项目。保留显式根、绝对路径读取、扩展名处理及供 `ConsoleTriggerPlanTextSource` 枚举规则的 `BasePath`；未改配置内容、复制规则、开局配置兜底或同步语义。
- 重复加载入口已在第 23 批退役。

### 第 23 批：删除未使用的 Console 配置加载入口

- 删除 `Bootstrap/ConfigurationLoader.cs`，不保留转发层。该类曾重复解析开局文件、构造配置数据库；仓库源码、项目引用方、工具和接入资料均未发现调用或受承诺的公开契约，仅内部指引列过类名。Console 项目是示例可执行程序，AI、LiveSim、测试通过项目引用消费其他类型；发布计划和 API 清单没有登记此入口。
- 保留 [`ConsoleConfigLoader`](../../../../src/AbilityKit.Demo.Moba.Console/Bootstrap/ConsoleConfigLoader.cs) 的直启和环境变量覆盖，以及 [`ConsoleConfigModule`](../../../../src/AbilityKit.Demo.Moba.Console/Bootstrap/ConsoleConfigModule.cs) 的世界配置装配。不改现行配置缺省、训练和 LiveSim 的显式开局构造、资源发布或同步语义。
- 直启开局文件兜底见第 24 批。

### 第 24 批：盘点 Console 直启的开局文件兜底（未改运行时）

[`ConsoleConfigLoader.LoadBattleStartConfig`](../../../../src/AbilityKit.Demo.Moba.Console/Bootstrap/ConsoleConfigLoader.cs) 在读不到文本、解析抛异常或反序列化为 `null` 时改用 `BattleStartConfig.CreateDefault()`；解析异常记警告，其他回退只记「使用默认配置」。非空对象已经被视为加载成功，直至 `ConsoleBattleBootstrapper` 构造时调用 `BuildPlan()` 才校验开局阵容。辅助命令 `--help`、`--list`、`--info` 在创建 bootstrapper 前返回。

| 发布包测试条件（仅替换开局 JSON） | Console `--test` 实测 |
| --- | --- |
| 原样发布 | 从文件加载，本地锁步开战，3/3，退出码 0。 |
| 文件缺失、空文件或 JSON `null` | 改用代码默认开局，开战且 3/3，退出码 0。保留同包 `battle_start.bytes` 并不会改变直启读取路径。 |
| JSON 语法错误 | 记录解析警告，仍用代码默认开局，开战且 3/3，退出码 0。 |
| JSON `{}` 或首位玩家等级为 0 | 先记录加载成功，随后分别因缺少显式玩家装配和 `InvalidLevel` 失败；未开战、未进入测试，但 `Program` 捕获异常后仍以 0 退出。 |

- 训练 stdio 和 Runner 不读直启开局文件：移除该 JSON 后，stdio 的 `reset`、`step`、`close` 回复不变，Runner 的固定种子摘要和 rollout 不变。LiveSim 和测试也有主动传入 `BattleStartConfig.CreateDefault()` 的调用；这些是显式开局模板，不属于文件兜底。
- **建议下一批（待确认）：** 对依赖发布开局文件的 Console 入口，要求随包 `Configs/luban/moba/battle_start.json` 可读、可解析为非空对象并通过现有开局校验。失败时报告配置路径和原因，不进入战斗、不等待输入、以非零状态退出；不回退到代码默认阵容或二进制。保留有效配置的 `SYNC_MODE` 覆盖、现有校验规则、辅助命令和显式开局调用。用本批七种布局复验，再回归正常开局及训练入口；不改发布源表、打包、玩法或同步协议。

**暂不改变：** `BattleHudFeature` 自己订阅类型化 Cue，和 VFX sink 是不同消费者。状态同步 `StateSyncPredictionPresentation` 合并已提交权威基线及本地活动 Cue 后仍通过派发器，不随这些退役批次删除这段编码/派发。若要优化直达，先拿出所有订阅者可见性、完整基线及撤下、批次顺序、代际和失败隔离的等价方案，再按治理确认；不让表现层接管同步游标、时钟或恢复。

## 5. 验证与限制

- **第 24 批证据**：2026-12-13，复用第 23 批 Console 和 Runner 发布包，201 项配置的路径及 SHA-256 与当前源文件一致。从独立工作目录、显式 `SYNC_MODE=Lockstep` 执行七组直启探针，核对加载日志、战斗启动、3/3 标记和退出码。训练 stdio 和 Runner 分别在缺失开局 JSON 时与第 23 批基线比对，Runner 完成 2 回合、240 步。没有重新构建或运行门禁、LiveSim 场景、Unity、联网同步；未改运行时或正式配置文件。证据：`local/Logs/dotnet/20261213-090038-console-battle-start-audit/`。

- **第 23 批证据**：2026-12-13，Console 和 Runner 重新发布，Console DLL 与 API XML 均不再包含 `LoadBattleConfig`；LiveSim 项目构建通过。Console 本地锁步 `--test` 3/3，门禁 33/33，扩展定向回归 52/52。发布包的 201 项配置与第 22 批一致；训练管道回复、Runner 两回合 240 步的摘要及 rollout 与基线一致，父目录和源码树回退的负例继续通过。未运行 LiveSim 场景、Unity、联网同步或全量测试。证据：`local/Logs/dotnet/20261213-083931-console-loader-retirement/`。

- **第 22 批证据**：2026-12-13，Console、Runner 独立发布，201 项配置路径和 SHA-256 一致，与第 21 批 Console 发布包及当前源文件一致。从独立工作目录运行，Console 本地锁步直启 `--test` 3/3；默认及显式对局文件的训练管道回复与第 21 批字节一致；Runner 固定种子完成 2 回合、240 步，摘要文本与 rollout 字节保持一致。仅父目录或仅模拟源码树有完整配置时，显式提供对局文件后的 stdio `reset` 与 Runner 均报世界标签清单缺失，不再消费旧目录。`moba-console-smoke` 33/33，.NET 扩展定向回归 52/52。未跑全量测试、Unity 或联网同步，未复核既有 `model_animations` 发布漂移。证据：`local/Logs/dotnet/20261213-082822-console-config-root/`。

- **第 21 批证据**：2026-12-13，六份开局产物与发布清单 SHA-256 一致；全量发布核对仍只报变更前同样的五份 `model_animations` 漂移。隔离 Console 发布包在本地锁步启动六个角色，`--test` 3/3；默认训练管道 `reset`、`step`、`close` 回复与上一包字节相同。Luban 测试 190/190，.NET 定向 52/52，覆盖开局 JSON/二进制装配、Console 冒烟、触发加载和 Runner 用例。未运行 Unity、联网同步或全量 .NET 测试。证据：`local/Logs/dotnet/20261213-console-battle-start/`。

- **第 20 批证据**：2026-12-13，复用已验证的 Console、Runner 发布包，所带 201 项配置与当前源文件哈希一致；用同目录、仅父目录、仅模拟源码树、完全缺失四种布局，从独立工作目录探测真实入口。直接启动的 `InvalidLevel` 也在第 19 批隔离构建中复现。使用第 19 批测试产物执行定向回归，108/109 通过；唯一失败为已发布角色动作 `play` 节点数预期 22、实际 19，不是资源找不到。未改运行时、配置或打包，未跑全量测试、Unity 或网络同步。证据：`local/Logs/dotnet/20261213-console-config-root-audit/`。

- **第 19 批证据**：2026-12-13，ET 加载器定向测试 2/2（默认根读取文本、显式根读取文本和字节）。新发布包的 201 项配置与第 18 批路径和 SHA-256 一致；直伤、追踪弹各两次通过，签名与第 18 批一致。相同配置仅放到应用的父目录时，旧包的直伤冒烟通过，新包预检报 `ConfigRootMissing`，直接冒烟也未使战斗运行时就绪，确认不是仅预检拦截。未改世界执行、同步时钟或恢复；未跑全量测试、Unity 或网络同步。证据：`local/Logs/dotnet/20261213-et-config-root/`。

- **第 18 批证据**：2026-12-12，构建与发布复制清单、全新 Debug 构建和两种发布产物（普通、`--no-build`）均显示，隔离移除显式规则会使配置从 201 项降为 0，默认用例字节不变。未变更规则的包与第 14 批配置路径和 SHA-256 一致，默认用例预检通过；ET 直伤与追踪弹各两次通过，各自签名一致。未跑全量测试、Unity 或网络同步。证据：`local/Logs/dotnet/20261212-et-config-copy-audit/`。

- **第 17 批证据**：2026-12-12，两个项目的 Debug 隔离构建、普通发布和 `--no-build` 发布各有 201 项配置，路径与 SHA-256 均与第 16 批一致，两棵旧 `triggers` 未进入产物。MOBA 定向测试 55/55；从 Runner 发布目录启动 MOBA、Shooter，固定种子各跑两个回合、240 步，JSONL 校验通过，rollout 字节与基线一致，摘要解码后文本一致。未跑全量测试、Unity 或网络同步。证据：`local/Logs/dotnet/20261212-moba-config-copy-dedup/`。

- **第 16 批证据**：2026-12-12，两个项目的 MSBuild 构建、发布清单均从 482 项减至 201 项；四个全新输出目录与第 15 批隔离验证的配置路径、SHA-256 完全一致。MOBA 定向测试 55/55；从训练发布包对 MOBA、Shooter 分别跑两个固定种子回合，每种 240 步，摘要、rollout 与裁剪前基线字节相同，JSONL 校验通过。未跑全量测试、Unity 或网络同步。证据：`local/Logs/dotnet/20261212-moba-test-training-packaging/`。

- **第 15 批证据**：2026-12-12，新构建的测试与训练包各有 482 项配置；只在隔离副本排除两棵旧 `triggers` 后各剩 201 项，其他配置字节不变。隔离测试 55/55，含 Console 冒烟、触发加载基线、投射物夹具、参数配置和训练用例。Runner 的 MOBA、Shooter 各用固定种子跑 2 个 episode，每种 240 步，基线与隔离副本的摘要、rollout 字节相同，JSONL 校验通过。证据：`local/Logs/dotnet/20261212-moba-test-training-config-audit/`。未修改项目打包规则，未跑全量测试、Unity 或网络同步。

- **第 14 批证据**：2026-12-12，构建和发布的 MSBuild 清单均只移除预期路径，Console 从 482 项减至 201 项，ET 从 288 项减至 201 项；四个全新输出目录的配置和用例路径与清单一致，文件哈希与输入一致。Console 冒烟 32/32，.NET 触发加载基线 11/11；ET 直伤与追踪弹各两次均通过，签名与第 12 批一致。未运行 Unity 或网络同步回归。证据：`local/Logs/dotnet/20261212-moba-trigger-packaging/`。

- **第 13 批证据**：2026-12-12，Console、ET、MOBA Tests、AI Training Runner 的 MSBuild 输出与发布复制项查询均成功，原始清单及汇总见 `local/Logs/dotnet/20261212-moba-config-distribution-audit/`。本批只盘点，未改打包规则，未重建或运行战斗回归。

- **第 12 批证据**：2026-12-12，正式导入、发布和隔离一致性检查通过；Unity EditMode 2/2，覆盖实际资源加载与 Console 生效规则一致性、完整启动配置校验。Console 冒烟 32/32；ET 重建产物采用同一份发布计划且不再携带旧分片，直伤与追踪弹各两次均通过，签名与第 11 批一致。未跑 Unity 实战表现或两条网络同步链。Luban 总检查仍仅报告既有的 5 份 `model_animations` 漂移。证据：`local/Logs/unity-manual/20261212-moba-callable-retirement/`、`local/Logs/dotnet/20261212-moba-callable-retirement/`、`local/Logs/test-gates/20261212-231107-moba-console-smoke/moba-console-smoke/gate-summary.json`。

- **第 11 批证据**：2026-12-12，隔离项目的正式导入、发布及一致性检查均通过，Unity/Console 执行计划字节相同，ET 构建输出复制的 Luban 计划与 Console 发布物字节相同。ET 两项配置预检通过；安妮 W 直伤与妲己 W 追踪弹各跑两次，均通过、签名一致，四份战斗日志均未出现 `400001` 警告。Console 冒烟 32/32，Unity 编辑器发布链定向 EditMode 3/3；未验收妲己 Q、Unity 实战表现或网络同步。`--check-published` 改前改后均仅报告 5 份 `model_animations` 产物漂移，未全量覆盖。证据：`local/Logs/unity-manual/20261212-et-emitter-sync/`、`local/Logs/dotnet/20261212-et-emitter-sync/`、`local/Logs/test-gates/20261212-224430-moba-console-smoke/moba-console-smoke/gate-summary.json`。

- **第 10 批证据 E3**：2026-12-12，ET 本地 `Lockstep` 的直伤与追踪弹各跑两次，配置预检、战斗和签名比较均通过。两种场景均无世界帧错位；妲己 W 每轮一个弹体、一次命中、一次伤害，目标从 `50000` 降到 `49681.62`，扣蓝 `65`。证据：`local/Logs/dotnet/20261212-214240-moba-et-frame-time/final-gate.log`。仍有旧 emitter 报警；未运行 Unity、网络帧同步或状态同步。

- **第 9 批证据 E3**：2026-12-12，ET 配置预检通过，本地 `Lockstep` 双次通过且签名一致；均命中一次，目标从 `560` 降至 `506.154`，一次扣蓝采样约 `69.947`（当帧有回蓝），初始冷却 `7000 ms` 未重启。两轮日志均记录运行时在第 100 帧拒绝槽 2 技能。逻辑定向测试 4/4 通过，含自流血完整生命周期。证据：`local/Logs/dotnet/20261212-183257-moba-et-published-smoke/gate.log`、`local/Logs/dotnet/20261212-183257-moba-et-published-smoke/cast-context.trx`。未修改共享战斗机制、发布数据或同步语义；未运行网络帧同步、状态同步或 Unity 验收。

- **第 4 批退役证据 E3**：2026-12-12，实施前 `moba-console-smoke` 32/32；实施后 .NET 纯规则与边界定向 13/13，Unity `2022.3.62f1` EditMode 定向 32/32。帧同步覆盖真实逻辑会话输入回放及预测回滚；状态同步覆盖单次预测预算与重连重建。另覆盖飘字、投射物特效与放置、采样时间、录制预览。未改协议、时钟或恢复策略；未运行完整联机、PlayMode、Player 或独立 UPM 安装。证据：`local/Logs/test-gates/20261212-170045-moba-console-smoke/moba-console-smoke/gate-summary.json`、`local/Logs/dotnet/20261212-170824-moba-view-abstractions-retirement/focused.trx`、`local/Logs/unity-manual/20261212-171022-moba-view-abstractions-retirement/focused.xml`。
- **首批 .NET 证据 E3**：时序和纯程序集定向 12/12 通过（含无视图、固定步数为零/多步、无会话和非法步长）。表现 Core 全量 135/136；未改动的弹体快照去重用例 `CompletedWindowIsBoundedAndAllowsAFirstTriggerVisualAfterExit` 失败，未纳入本批修复。
- **首批 Unity EditMode 证据 E3**：2026-12-12，Unity `2022.3.62f1` 定向 13/13：预测/对照视图 6 项（成对创建、无重复、缺少确认来源回退、来源切换与清理），真实逻辑会话的帧输入回放 3 项，状态同步权威基线与预测更新预算 4 项。证据：`local/Logs/unity-manual/20261212-155822-moba-layering/focused.xml`。较宽筛选未产出结果，停止后改跑定向，不视为通过。未运行双客户端联机、带状态推送的帧同步模板、PlayMode 或 Player。
- **第二批证据 E3**：2026-12-12，.NET 快照适配 41/41、Cue 与依赖边界定向 51/51；Unity `2022.3.62f1` EditMode 18/18，覆盖真实快照派发器中的帧信封、无帧回退、批次顺序、基线结束标记、兼容回调、代际与退订，以及状态同步本地 Buff Cue 合并。未重跑两条同步链的完整联机验收、PlayMode、Player 或独立 UPM 安装。证据：`local/Logs/dotnet/20261212-161240-moba-cue-layering/`、`local/Logs/unity-manual/20261212-161208-moba-cue-layering/verified.xml`。
- **3A 退役证据 E3**：2026-12-12，实施前 `moba-console-smoke` 32/32；实施后 Unity `2022.3.62f1` EditMode 定向 26/26。帧同步覆盖预测/对照视图及 Jhin W 命中回滚去重和下一次 Cue；状态同步覆盖本地 Buff Cue 合并及 Annie E 经正式路由重连重建、到期撤下。另覆盖 Debug 摘要、派发顺序、代际与退订。未跑完整联机、PlayMode、Player 或独立 UPM 安装。证据：`local/Logs/test-gates/20261212-163042-moba-console-smoke/moba-console-smoke/gate-summary.json`、`local/Logs/unity-manual/20261212-163821-moba-cue-retirement/focused.xml`。
- **3B 退役证据 E3**：2026-12-12，实施前 `moba-console-smoke` 32/32；实施后 .NET 纯程序集边界 3/3，Unity `2022.3.62f1` EditMode 定向 29/29，覆盖帧同步回滚、状态同步重连、正式 Cue 对账与录制预览。.NET `Presentation.Adapter.Tests` 全套 9/11，未改动的 `ExplicitPositionWinsWhileFollowTargetUsesActorPriority`（期望目标 `2`，实际 `0`）与 `PlayCueMapsPositionOffsetDurationScaleAndRadius`（期望 `Play`，实际 `EmitTransient`）失败；该 .NET 工程及其引用不编译被删的抽象包代码，未在本批修改对应规则。未跑完整联机、PlayMode、Player 或独立 UPM 安装。证据：`local/Logs/dotnet/20261212-164846-moba-cue-abstractions/`、`local/Logs/unity-manual/20261212-164846-moba-cue-abstractions/focused.xml`。
- **3C 退役证据 E3**：2026-12-12，实施前 `moba-console-smoke` 32/32；实施后 .NET 会话循环与程序集边界定向 13/13，Unity `2022.3.62f1` EditMode 定向 13/13。帧同步验证真实逻辑会话内的输入回放顺序及预测/对照视图；状态同步验证已提交权威基线与单次预测更新预算。仅移除构造兼容，不改两条链的时钟、协议或恢复策略；未跑完整联机、PlayMode 或 Player。证据：`local/Logs/test-gates/20261212-165452-moba-console-smoke/moba-console-smoke/gate-summary.json`、`local/Logs/dotnet/20261212-165652-moba-tick-constructor/focused.trx`、`local/Logs/unity-manual/20261212-165653-moba-tick-constructor/focused.xml`。
- **第 5 批证据**：2026-12-12，Console 改前/改后冒烟均 32/32，.NET Share 列表契约、Cue 生命周期、基线及 World 清理定向 24/24，Unity EditMode 定向 21/21（帧同步重演及 Cue 去重、状态同步已提交基线及重连、录制预览）。ET App 构建通过；本地探针用混合快照验证单 sink 和组合 sink 均跳过 Cue，ActorTransform 先派发到共享分发器，再按原顺序进入 sink。两条 ET 宿主冒烟在初始化阶段因 `ITextAssetLoader` / 已发布 tag workbook 要求未满足失败，未到快照派发；探针不能替代 ET 完整战斗或自动化验收。未运行 Console 状态同步网络联机、ET 帧同步、Unity PlayMode 或 Player。证据：`local/Logs/dotnet/20261212-173052-moba-host-cue-before/probe.log`、`local/Logs/test-gates/20261212-173437-moba-console-smoke/moba-console-smoke/gate-summary.json`、`local/Logs/dotnet/20261212-173943-moba-host-cue-focused/focused.trx`、`local/Logs/unity-manual/20261212-173544-moba-host-cue-retirement/focused.xml`、`local/Logs/dotnet/20261212-173630-moba-et-cue-after/`、`local/Logs/dotnet/20261212-174152-moba-et-cue-fixture/probe.log`。
- **第 6 批证据**：2026-12-12，Console 冒烟 32/32、.NET 定向 23/23（少一项已退役胶水用例）、Unity EditMode 定向 21/21（分别覆盖帧同步重演与 Cue 去重，以及状态同步权威基线与重连，另覆盖录制预览）。ET App 构建和配置检查通过；正式两条冒烟均从资源初始化失败推进到运行时 Ready、战斗已启动、两实体和 ActorTransform 可见，但均未达到战斗断言。伤害用例观察到技能运行及冷却，未观察到期望伤害或耗蓝；自流血用例未观察到期望冷却或伤害。未得到成功的一致性复跑，未运行网络联机、Unity PlayMode 或 Player。证据：`local/Logs/dotnet/20261212-175321-moba-et-published-assets/`、`local/Logs/test-gates/20261212-175048-moba-console-smoke/moba-console-smoke/gate-summary.json`、`local/Logs/dotnet/20261212-175237-moba-share-adapter-retirement/focused.trx`、`local/Logs/unity-manual/20261212-174939-moba-share-adapter-retirement/focused.xml`。
- **第 7 批证据**：2026-12-12，Console gate 32/32、.NET 定向 28/28，含帧同步检查点恢复、状态同步独立世界基线重建和重连契约。ET App 构建与配置检查通过；正式两条冒烟均看到 ActorTransform、两个 ActorSpawn 和 StateHash，不再报 `AlreadyStarted`，但均因战斗断言未满足退出（退出码 2），未取得成功的一致性复跑。未运行 ET 网络帧同步或状态同步、Unity EditMode、PlayMode 或 Player。证据：`local/Logs/dotnet/20261212-180226-moba-et-single-collector/`、`local/Logs/dotnet/20261212-180743-moba-et-host-alignment/`、`local/Logs/dotnet/20261212-180827-moba-et-host-focused/`、`local/Logs/test-gates/20261212-180950-moba-et-host-alignment/`。
- **第 8 批证据**：2026-12-12，隔离输出目录的 ET 构建和发布配置预检通过，`BattleScenarioRealSkillTests` 39/39。ET 本地 `Lockstep` 两条冒烟均保持出生、位置及 Hash 输出，固定玩家 `1` 的自动化拒绝消失，战斗断言仍失败（退出码 2）。延后施法探针只用于区分首帧初始化与剩余问题。未修改共享技能、同步时钟、协议或恢复；未重跑网络帧同步、状态同步或 Unity。证据：`local/Logs/dotnet/20261212-182212-moba-et-published-contract/`、`local/Logs/dotnet/20261212-182425-moba-et-damage-after-first-tick/`、`local/Logs/dotnet/20261212-182511-moba-published-skill-regression/published-skill.trx`。
- **后续帧同步**：沿现有正式技能重演/恢复验收与 [`PredictionViewInstanceTests`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Test/UnitTest/PredictionViewInstanceTests.cs) 验证输入帧与重演结果不因视图启停改变，确认/预测视图切换与清理不串；带状态推送的帧同步模板单独验证主帧时钟不变。
- **后续状态同步**：沿 [`AuthoritativeStateRecoveryRuntimeTests`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Test/UnitTest/Battle/Networking/Replication/AuthoritativeStateRecoveryRuntimeTests.cs) 和 [`StateSyncPredictionPlayModeSmokeTests`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Tests/PlayMode/StateSyncPredictionPlayModeSmokeTests.cs) 覆盖基线前/后、无视图、挂视图、候选暂停恢复、重连代际切换；比对输入实际只采样/提交一次以及已提交权威和候选输出。单元、宿主、PlayMode 结果各自记录；不把帧同步通过视作状态同步通过，反之亦然。
- **横切边界**：先复用现有测试与 [gate 配置](../../../../tools/test-gates.json) 的对应入口；本地报告写入 `local/Logs/`。共享战斗能力若有变动，分别验证两条真实调用路径。新机制、协议、所有权或恢复变更按 [MOBA 机制治理](../../../MobaMechanismGovernance.md) 先确认，不通过英雄专属分支解决通用边界问题。

## 6. 铺量前表现交接收敛（2026-12-21，已实施）

用户在本轮五项建议后明确回复“按上述推荐的顺序进行推进”，并授权使用主 Unity 工程及 Instance2，优先无头验证。本批按下表限定实施范围；不扩大预测准入、玩法机制、协议字段、时钟或恢复语义。

| 顺序 | 已确认范围 | 保持的契约与验收 |
| --- | --- | --- |
| 1 | 复现并消除 StateSync 提交权威 Cue 后又发布合并 Cue 的中间完整基线 | 仍经原快照分发器到 HUD、视图及原始观察者；未确认 Buff 不被中间结束标记撤下，权威独立路径与重连仍有效 |
| 2 | 显式限定候选字段及 Cue 覆盖，复用 Actor 创建、姿态、标脏及适用的基础销毁原语 | 主视图只覆盖已有实体姿态；独立视图可维护名单及 HP/Team/模型；有原因的 Despawn 保留通知，集合缺失不推定为死亡；插值保留先解绑再销毁 |
| 3 | 在现有恢复宿主内分开权威提交与已提交状态的表现发布 | 每个可重入边界保留代际校验；Skill/Cue/Shield/Indicator 不参与权威导入、输入确认或帧时钟 |
| 4 | 复用已提交 Cue 的解码缓存、无候选时原样发布载荷，消除冗余包装及可复用缓冲分配 | 保持完整空集结束标记、原始观察者、消费者隔离及订阅顺序；不增加 typed-only 旁路 |
| 5 | 在现有组件、文档与测试归属内完成收敛 | 不新增包、通用管理器、同义 DTO 或平行门禁；两条链分别记录实际验证结果 |

实施前证据：`HandleSnapshotCore` 在预测接纳后派发权威完整 Cue；`StateSyncPredictionPresentation.Present` 随后再派发合并完整 Cue；`BattlePresentationCueViewEventHandler` 在每个 `ActiveBaselineEnd` 按完整集合清理。新增用例在原实现实际收到 2 份完整集合，期望为 1，因此会出现清理候选独有实例的中间集合。该红灯只证明重复完整集合，未直接计数真实特效句柄的销毁与重建。

实现落点：`LocalPredictionBinding` 持有表现适配，退役时释放引用；权威提交和表现更新共用 `TryPublishCues`。`PublishCommittedPresentation` 在权威世界、复制游标及候选接纳之后执行；保留原分发器，并在首帧回调及 Shield → Indicator 间补齐换代检查。解码缓存以私有复制的权威载荷引用为键，发布去重还检查候选世界、候选 Tick、分发器及其路由绑定代际；原始观察者抛异常后允许重试，不撤销权威提交。没有候选合并时直接使用权威字节；候选本身的编码/解码往返仍保留，未引入类型化旁路或新服务 API。

Actor 创建与已解析姿态复用 `BattleSnapshotEntityApplier` 内部原语；快照与独立投影共用基础销毁，插值保留原有先解绑、再销毁的路径。适配入口继续持有覆盖与生命周期权限，快照通知后仍销毁通知前捕获的原实体，不在重入之后重新解析身份。插值完整名单和失效实体查找复用实例私有列表；标脏继续追加，由原刷新流程消费成功项，不增加全局去重集合或假定每帧清空。Actor 轻量位姿快照继续使用现有轻量生产方，不强制抽取全量 HP。

| 字段 / 生命周期 | 快照入口 | 远端状态插值 | 主视图候选 | 独立投影视图 |
| --- | --- | --- | --- | --- |
| 创建与移除 | Spawn / Despawn，维护版本、跟随特效及已知原因通知 | 按完整/增量名单创建移除；集合缺失不补退场原因 | 仅更新已有实体，不创建移除 | 有 Spawn 字段才创建，维护自己的活动集合 |
| 位姿 | 位置、归一化 Forward / 回退 | 位置、Yaw 转 Forward | 有 Core 字段时位置及四元数转 Forward | 有 Core 字段时位置及四元数转 Forward |
| 缩放 | 按既有字段与有效值检查写入 | 当前载荷不提供缩放 | 不覆盖 | 本批不扩展 Scale 消费 |
| HP / Team / 模型 | 保持既有独立状态消费者 | 本适配器只处理实体及位姿 | 不覆盖权威状态 | 分别按 Hp / TeamId / Spawn 掩码写入；仅 Hp 不覆盖位姿 |
| Cue | 原快照分发器 | 权威提交后的完整基线 | 仅存在 `PublishedRoster` 覆盖证明且候选采集成功时替换本地 Buff 域 | 沿用各视图来源的既有能力声明 |

覆盖依据：候选 `PublishedRoster` 的既有恢复预检包含完整角色名单与计时 Buff；没有该证明时保留权威本地 Buff，候选采集失败不等于完整空集合。明确覆盖且采集成功的空集合才撤下本地 Buff。其他 Actor、其他域及权威结束标记保持原顺序。该边界不能用于未来放宽 Buff 恢复白名单或预测配方。

本批证据（E3）：

| 验证 | 实际结果与覆盖 | 证据目录（均在 `local/Logs/`） |
| --- | --- | --- |
| 实施前门禁 | `moba-console-smoke` 33/33 | `test-gates/20261221-093319-moba-console-smoke/moba-console-smoke/` |
| 红灯复现 | 新增单用例失败：同次提交 2 份完整 Cue，期望 1 | `unity-manual/20261221-moba-presentation-red/` |
| 纯表现契约 | .NET 27/27：会话循环、Actor 投影规则、驱动与程序集边界 | `dotnet/20261221-moba-presentation/focused.trx` |
| 双链定向 | Unity EditMode 64/64：StateSync 基线、预测更新预算、合并完整 Cue、Annie E 护盾重连与到期；FrameSync Jhin W 真实命中回滚及 Cue 去重；另有 Actor 生命周期、稀疏字段和多视图回归 | `unity-manual/20261221-moba-presentation-regression2/` |
| 最终生命周期补充 | Unity EditMode 17/17：含 Cue 观察者异常重试、路由重新绑定补发、首帧与 Shield 回调换代中止、预测绑定退役，以及真实逻辑会话输入顺序/对应帧回放 3 项 | `unity-manual/20261221-moba-presentation-final/` |
| 最终 Actor 回归 | Unity EditMode 32/32：保留插值先解绑顺序后的快照/插值/独立投影生命周期及多视图契约 | `unity-manual/20261221-moba-actor-final/` |

Unity 均为主工程 `2022.3.62f1` 的 `-batchmode -nographics`，确认 NUnit XML 非零发现且全部通过。Instance2 的 Assets / Packages / ProjectSettings 为指向主工程的 Junction，Library 独立；本批无多进程对战需求，未启动 Instance2。未运行双客户端网络对战、带状态推送的帧同步模板联机、PlayMode、Player/AOT、独立 UPM 安装或性能基准；缓存收益仅由减少编码/解码及分配的路径事实支持，不声称帧耗时提升比例。候选 Cue 编码往返及更多字段消费留待实际性能证据与独立语义设计，不扩展本批范围。

仓库结构严格检查与暂存产物检查通过，未修改 gate。构建生成的 3 个已跟踪 DLL 已恢复为运行前版本；保留其他原有工作树改动。本节只核校本批范围，历史批次及未覆盖环境沿用各自证据声明。

## 7. 表现订阅与发布批次的绑定隔离（2026-12-21，已实施）

用户要求继续完善铺量前的基础表现衔接，暂缓带宽分析。本批恢复现有路由代际与退役契约，不增加协议、玩法、预测准入或恢复能力。

原实现仅按分发器引用判断是否重绑：路由退役后、下一次 Tick / HUD 重绑前，旧回调仍能写入表现；同一个分发器重新绑定时也不能识别新一代。StateSync 发布虽检查会话操作代际，但外部回调只更换路由时，剩余通道仍可能投递到退役路由或混入新路由。新增 10 个用例在旧实现均失败，证据为 `local/Logs/unity-manual/20261221-presentation-binding-red/`。

当前接入方式：

- [`BattleSubscriptionGroup`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Shared/Subscriptions/BattleSubscriptionGroup.cs) 内的绑定值捕获表现来源及分发器；来源为 `BattleContext` 时额外使用其既有路由代际。类型化订阅在每次调用前检查绑定有效性，令牌仍归原订阅组释放，不等待 Tick 才阻止旧消费。
- [`BattleSyncFeature`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/Snapshots/BattleSyncFeature.cs) 的角色生命周期、动作、位置与 Hash 接入该入口；同实例换代也触发下次 Tick 重绑和世界标记清理。Hash 调用协调目标后再次核对绑定，避免继续通知退役上下文。
- [`BattleHudSnapshotController`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/UI/Battle/BattleHudSnapshotController.cs) 的普通 HUD 与头顶通道共用该入口；是否已绑定同时核对来源身份，不能以共用分发器推断为同一来源。普通 HUD 绑定异常时释放部分成功的订阅并保留原异常，重绑只保留一份订阅。
- [`PublishCommittedPresentation`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/StateSync/AuthoritativeStateRecoveryRuntime.cs) 在首帧回调前固定捕获路由；在首帧、远端观测和每个表现通道之后检查操作代际、上下文及路由代际。回调换路由即停止旧批次，已经完成的权威提交、输入确认与时钟不撤销；不把剩余通道自动补到新视图。

后续在这两个消费入口新增表现通道时，沿用绑定值与订阅组，不另写一套分发器引用判断。纯 `IBattleGameplayPresentationSource` 仍只需现有窄接口，不要求逻辑世界或网络会话；该接口未暴露代际，因此仅保证来源及分发器身份校验，不能宣称任意纯来源均能识别同实例换代。

无头扩展回归为 264 项：256 通过、7 失败、1 跳过。其中基础衔接 206/206（状态同步恢复 165、玩法投影 21、HUD 11、Actor/Hash 路由 6、真实帧同步输入回放 3），新增的路由边界及 HUD 失败清理用例全部通过；StateSync Annie E 重连护盾恢复/到期、FrameSync Jhin W 真实回滚去重也分别通过。证据：`local/Logs/unity-manual/20261221-presentation-binding-green/results.xml`。

扩展英雄回归不得记为全绿：Annie 有 2 项 Tibbers 动画失败，Jhin 有 Q 命中特效 1 项及 R 时间轴特效 4 项失败；Annie Q 图像验收因无图形设备跳过。只读核对发现 Tibbers 与 R 对应的已跟踪表现时间轴 `groups` 为空，测试及这些资产相对 HEAD 均无差异；失败用例直接调用时间轴 / 模型 / 投射物消费者，不经过本批新增订阅绑定及 StateSync 发布入口。该事实不能替代改前完整复跑或解释 Q 命中特效的根因，因此保留失败记录，不调整玩法、发布资源或测试期望来消除红灯。

最终补充回归 52/52 通过，新增纯投影来源 HUD 绑定与分发器替换验收，证明不要求完整 `BattleContext`；保留路由退役、同实例换代、部分注册失败、StateSync 提交后隔离 / Annie E 重连，以及 FrameSync 真实输入回放 / Jhin W 回滚去重的实际路径。证据：`local/Logs/unity-manual/20261221-presentation-binding-final2/results.xml`。此前一次启动遇到主工程锁，在无本工程残留进程后重试成功，不计入测试发现或用例失败。

仓库结构严格检查、暂存产物检查与 `git diff --check` 通过，记录于 `local/Logs/dotnet/20261221-presentation-binding/`；本批无 gate 变更。Unity 产生的三个已跟踪生成 DLL 恢复为运行前版本，其他工作树改动保留。当前范围不包含 `BattleGameplayPresentationFeature` / `BattleOutcomeFeature` 及任意投影模块的全面迁移；未改变分发器关于回调内修改订阅列表的既有限制，也不对已经投递的多个通道提供事务回滚。均使用主工程 Unity `2022.3.62f1` 的 `-batchmode -nographics`；没有双客户端联机、PlayMode、Player/AOT 或性能基准结论。

## 8. 表现层投影实现图解（2026-12-21，源码核校）

**审阅基线：2026-12-22 当前工作树，源码核校，不是目标方案。** 范围是标准 MOBA Unity 客户端，覆盖主战斗视图和确认／预测投影视图的交界；不把 Console、ET、调试管线或其他示例当作同一客户端。

**实现结论：两条同步链复用表现消费者，但并非共用一条数据管线。** 玩法世界提供输出；会话决定何时采集、提交或发布；视图只把已选定的状态和事件转成画面。Actor 位姿可经一次直接投影写入表现 ECS，不必绕一趟快照编解码；短时事件和持久状态也不共享恢复规则。若预期是「所有画面只消费同一快照」或「所有视图重挂立即完整恢复」，当前实现并不满足这两条假设。

阅读顺序：先看 §8.1 总图和 §8.7 **从装配到画面**；再按 §8.3 的 Actor 写入表、§8.8 的载荷表定位具体对象；最后用 §8.6 清单核对设计预期。§8.2、§8.4、§8.5 用于追查具体分发、Cue 和路由换代问题。

### 8.1 两条同步链在哪里汇合

```mermaid
flowchart TB
    subgraph FS[帧同步会话]
        FI[权威输入帧] --> FW[RemoteDrivenWorldTickDriver<br/>固定步长模拟 / 检查点与重演]
        FW --> FP[SnapshotProvider / Drain<br/>本地模拟生成表现快照]
        FW --> FA[IActorProjectionProducer<br/>本地预测 / 结算后位姿纠正]
    end
    subgraph SS[状态同步会话]
        SI[权威状态快照<br/>全量 / 差量] --> SM[PrepareFixed / PrepareLegacy<br/>按既有基线还原状态]
        SM --> SC[AuthoritativeStateRecoveryRuntime<br/>权威导入 / 提交与候选接纳]
        SC --> SP[PublishCommittedPresentation<br/>Skill / Cue / Shield / Indicator]
        SC --> SO[ReplicationPipeline.ObserveRemote<br/>已还原的 Actor 样本]
        SO --> SR[插值缓冲与采样<br/>BattleRemoteInterpolationApplier]
        SC --> SA[已准入本地候选<br/>StateSyncPredictionPresentation]
    end
    FP --> D[FrameSnapshotDispatcher<br/>公共快照契约与分发]
    SP --> D
    D --> CMD[Battle 注册表命令处理器<br/>Actor 出生 / 退场]
    D --> BS[BattleSyncFeature<br/>动作 / 校验 / 可选直接位姿]
    D --> HUD[BattleHudSnapshotController<br/>HUD / 头顶状态]
    D --> GP[BattleGameplayPresentationFeature<br/>时钟 / 玩法投影模块]
    D --> OUT[BattleOutcomeFeature<br/>权威结果投影]
    D --> VA[BattleSnapshotViewAdapter<br/>转换到表现事件 Sink]
    VA --> VS[BattleViewEventSink<br/>Cue / 弹体 / 区域 / 飘字等消费者]
    TS[所选运行世界的本地事件总线] -. 按 ViewEventSourceMode 装配 .-> TA[BattleTriggerEventViewBridge / ViewAdapter]
    TA -.-> VS
    FA --> PB[PredictionViewBridge<br/>主视图只写已有角色位姿]
    SA --> PB
    BS --> AP[BattleSnapshotEntityApplier<br/>复用创建 / ApplyPose 等方法]
    CMD --> AP
    SR --> AP
    PB --> AP
    AP --> ECS[表现 ECS / Lookup]
    ECS --> BIND[视图 Binder / 模型同步]
    BIND --> UV[Unity 模型 / 动画 / VFX]
    VS --> UV
    HUD --> UI[Unity UI]
    GP --> UI
    GP --> ST[默认结算 Feature]
    OUT --> ST
```

- 帧同步的表现快照可以由客户端模拟世界本地产生：`RemoteDrivenWorldTickDriver` 经 `SessionWorldCatchUpController` 推进并将世界 `SnapshotProvider` 产出交给分发器。`FramePacket` 不等于服务端状态同步消息。即使模板附带状态推送，帧时钟、权威输入及检查点重演仍归帧同步会话。
- 状态同步的差量在基线还原阶段处理；远端插值观察的是 `materialized.Actors`。公共 Cue、Shield、Indicator 等通道沿当前各自的载荷契约发布，不由表现消费者自行维护网络差量基线。
- 图中直达 Actor 的路径确实存在；它们复用写入方法，不必为了复用消费者而重新编码为 `ActorTransform` 快照。
- Trigger 适配按 `SnapshotOnly / TriggerOnly / Hybrid` 选择装配，不能把虚线理解成默认重复投递。来源模式只选表现接线，不选择会话同步模式，也不截断 HUD、Actor 生命周期等独立快照消费者。可靠事件流及其独立水位不在图中展开，也不合并进快照 ID 或确认帧。
- 预测 / 确认等独立投影视图拥有自己的上下文、实体与路由实例；“复用”不意味着所有视图共享同一个分发器对象。

### 8.2 公共分发器内部并非一条串行转换管线

```mermaid
flowchart LR
    P[FramePacket<br/>可携带 WorldStateSnapshot] --> F[FrameSnapshotDispatcher.Feed]
    F --> E[1. FrameReceived]
    E --> H{有 Snapshot?}
    H -- 否 --> STOP[本信封结束]
    H -- 是 --> R[2. SnapshotReceived<br/>原始快照事件]
    R --> RS[绑定作用域<br/>每个 raw 回调前核对本代]
    RS --> PL[SnapshotPipeline<br/>独立解码 / 各 Stage 前复核绑定]
    R --> T[3. 类型化路由<br/>按 OpCode 解码与通知订阅者]
    T --> CS[绑定作用域<br/>每个类型化回调前核对本代]
    CS --> CMD[SnapshotCmdHandler<br/>生成注册的命令处理]
    T --> C[BattleSync / HUD / SnapshotViewAdapter 等]
```

`SnapshotRoutingBuilder` 在装配时把 Pipeline、CmdHandler 接到分发器，并按启用的 registry 注册解码器及处理器。图中的第 2 步调用原始快照事件订阅者，返回后才执行第 3 步；**并非每个载荷都先经某个 Pipeline Stage 转换后才交给类型化消费者**。Pipeline 和类型化分发各有自己的解码注册，不能根据这张图宣称全局只解码一次。

分发器在调用线程同步派发，没有在这里隐含异步队列。原始事件或解码器异常可传播给调用者，类型化订阅的异常由各订阅隔离记录；因此也不是所有处理器都保证成功的广播事务。第 10 节补齐类型化回调内释放已有订阅的支持；不承诺回调内新增订阅的派发时机，也不扩展为任意路由表修改。

### 8.3 Actor 谁能写哪些字段

| 路径 | 实体创建 / 移除 | 位姿 | HP / 阵营 / 模型 | 写入范围与依据 |
| --- | --- | --- | --- | --- |
| Battle 注册表命令 → `BattleSnapshotEntityApplier` | 唯一消费 Spawn / Despawn；保留身份检查及明确的退场语义 | Spawn 按既有合同初始化或更新姿态 | 既有出生元数据 | 正式会话和确认帧侧共用注册声明 |
| `BattleSyncFeature` → `BattleSnapshotEntityApplier` | 不重复消费生命周期 | 直接 ActorTransform；开启远端插值时不订阅此通道 | 不由该位姿适配器统一接管，沿用对应状态消费者 | 公共快照载荷与已有实体语义 |
| 远端插值 → `BattleRemoteInterpolationApplier` | 按投影名单及 full/delta 标记处理；无原因的集合移除不补死亡通知 | 位置、Yaw 转 Forward；复用 `ApplyPose` | 该适配器不写 | 开启客户端预测时排除由预测接管的本地 Actor；关闭时本地 Actor 也可随权威样本呈现 |
| 两链本地预测 → 主视图 `PredictionViewBridge` | 不创建、不移除 | 仅已有本地 Actor，要求 `Core` 字段；帧同步结算纠正另可补写已有 Actor 位姿 | 不写 | 构造只传 `EntityWorld + EntityLookup`，未提供拥有工厂的 `viewContext` |
| 独立投影视图 → `PredictionViewBridge.SyncAllActors` | 维护该视图自己的活动集合；新建要求 `Spawn` 字段与工厂 | 按 `Core` 字段写 | 按 `Hp / TeamId / Spawn` 掩码分别写，模型来自 Spawn | 独立 `viewContext`，不因此取得主视图实体或权威状态的所有权 |

`ActorProjectionData` 的字段掩码表达“这次数据可以覆盖什么”，不会因某个默认值为零就推断字段存在。独立视图的稀疏 `ApplyActor` 可只更新 HP；主视图同步入口仍要求 Core，不能把独立视图的字段能力外推给主视图。

表现阶段的实际调用顺序为：`TickRemoteInterpolation` → 状态同步 `PresentPrediction` → `SyncProjectionViews`。状态同步输入采样与候选推进已经放在独立推进阶段；`TickPresentation` 不负责推进其预测时钟。帧同步主视图的预测位姿覆盖在 `BattleSimulationRuntime.TickRemoteDriven` 中执行，不能把两链画成共享同一个预测呈现入口。

### 8.4 Cue 为什么不会先清空一次再补回来

```mermaid
flowchart TB
    A[CommittedCueBaseline<br/>已提交权威完整活动集] --> Q{候选有 PublishedRoster<br/>且 Cue 基线采集成功?}
    B[已准入本地候选 Cue] --> Q
    Q -- 否 / 覆盖未知 / 采集失败 --> O[保留原权威载荷]
    Q -- 是 --> M[Merge<br/>仅替换本地 Actor 的 Buff 活动条目]
    M --> K[保留其他 Actor / 其他域<br/>保留权威 ActiveBaselineEnd]
    K --> EN[编码合成完整基线]
    O --> D[同一个公共 Cue 发布出口<br/>FramePacket / WorldStateSnapshot]
    EN --> D
    D --> FD[FrameSnapshotDispatcher]
    FD --> VH[SnapshotViewAdapter → Cue Handler<br/>按实例键对账活动集合]
    FD --> HU[HUD Cue 消费者]
```

`PublishCommittedPresentation` 优先调用当前预测绑定的 `TryPublishCues`，由它选择合成载荷或原权威载荷；绑定不能承担发布时才回退到权威载荷。这样同一次发布不先投递一份权威完整集合、再投递一份候选集合，避免前者中途撤下仍应保留的预测 Buff。

这里的“成功空集合”和“没有可靠候选集合”不同：具备完整覆盖证明、采集成功但本地 Buff 为空时，可以撤下本地 Buff；没有证明或采集失败时保留权威 Buff。只替换本地 Buff 活动域，不扩大为候选任意技能、弹体或全世界状态覆盖。

发布去重使用权威基线引用、分发器引用、路由代际、候选引用和 Tick。候选在后续表现阶段变化时可以再次发布合成基线；“同一个出口”不等于“一份权威提交永远只广播一次”。当前仍存在合成载荷的编码 / 解码往返，没有新增类型化直达旁路，也没有本轮性能收益结论。

### 8.5 提交、回调与路由换代的边界

```mermaid
sequenceDiagram
    participant R as StateSync Recovery
    participant W as 权威世界与复制状态
    participant B as BattleContext 路由绑定
    participant P as 已捕获的表现路由
    participant C as 外部回调 / 消费者
    R->>W: 还原、导入并提交权威状态与游标
    R->>R: 完成候选接纳
    R->>B: 捕获 context / dispatcher / routingGeneration
    R->>C: FirstFrame 回调
    R->>R: 检查操作代际、上下文与路由代际
    R->>C: ObserveRemote(materialized Actors)
    R->>R: 再检查绑定
    loop Skill → 合成或权威 Cue → Shield → Indicator（有载荷才投递）
        R->>P: Feed 当前通道
        P->>C: 同步调用订阅者
        opt 回调更换或退役路由（包括复用同一 dispatcher）
            C->>B: 重新绑定表现路由，代际变化
        end
        R->>R: 返回后检查；失效则停止本批次剩余通道
    end
    Note over R,W: 已完成的权威提交不撤销
    Note over P,C: 已显示通道不回滚；剩余通道不自动补发到新路由
```

图中循环表示实际通道顺序和检查点；检查失败会提前返回，不继续后续通道。Indicator 为末通道，投递后没有下一通道需要阻断。发布侧检查发生在外部调用返回后；一个通道已经进入分发器时，不代表它的所有内部订阅都能被发布侧逐一拦截。

消费侧另有保护：`BattleSyncFeature`、`BattleHudSnapshotController`、`BattleOutcomeFeature` 通过 `BattleSubscriptionGroup.Subscribe(in BattleSnapshotBinding, ...)` 在每次类型化回调前核对捕获的来源、分发器以及 `BattleContext` 既有代际。`BattleGameplayPresentationFeature` 则向时钟与玩法模块提供 `BattleSnapshotSubscriptionScope`，内部复用相同绑定检查，原始快照事件也逐回调检查。`ViewEventAdapterLifecycle` 的六条快照订阅同样核对绑定，并确认 `EventSink` 仍是当前接收器。换接收器或同一分发器换代后，旧快照回调在下一次 Refresh 前就停止；Tick / Bind / Refresh 再释放旧令牌并连接新路由，成功绑定上的重复刷新不重订阅。Trigger 仍按自己的来源刷新，不因共用模式判断而继承快照代际契约。

从上述玩法入口通过传入接口建立订阅的自定义模块，享有同一保护；绕过接口自行取得分发器、异步保存后写状态或直接修改状态，不在此校验范围内。纯 `IBattleGameplayPresentationSource` 没有代际字段，当前只能验证来源及分发器身份；不能宣称它能识别任意同实例重绑。完整批次也不是多通道原子事务。

### 8.6 对照预期与后续扩展入口

下表的“若预期为”是供审阅者确认的判据，不代替用户确认。对不符合项，先定位分支与数据来源，再决定是否调整设计。

| 若预期为 | 当前实现 | 核对入口或差异 |
| --- | --- | --- |
| 两种同步方式只改变数据来源，不复制模型、HUD、VFX | 主要消费者和字段写入方法复用；帧时钟、恢复和候选交接独立 | §8.1：比较 FrameSync 和 StateSync 进入视图前的不同路径 |
| 所有表现通过一个分发器，按一份原子帧刷新 | 不满足：有直接 Actor 投影、插值、可选 Trigger；快照同步回调可能在批次中换代 | §8.2、§8.5：不要用收到一个载荷推断同帧其他域也已刷新 |
| 预测只能改善显示，不宣布权威结果 | 主视图预测 Bridge 只写已有 Actor 位姿；Cue 只在完整覆盖证明下替换本地 Buff 活动域；结算仍来自权威结果 | §8.3、§8.4：独立预测视图的字段权限不能外推到主视图 |
| 换局或换路由后旧消费立即停止 | 已纳入绑定守卫的快照消费者具备该保护；已进入的回调和已完成写入不撤销 | §8.5：检查消费者是否通过正确作用域接入，不把 Trigger 或外部自建订阅视为已自动覆盖 |
| HUD／世界视图重挂时都立即恢复全部展示 | 不满足：无显式预测 StateSync 可定向初始化持久 HUD；其他路径按既有后续采集／发布工作，也不补历史瞬时事件 | §8.8 和第 19 节：分别核对重挂时机、空集和缺失通道 |
| 只改比分 HUD，不改玩法世界、投影或结算 | 可以：新 HUD ID + 目标 profile，复用默认投影与结算 | §8.7：这是包内装配能力，不代表包外插件 API |

源码定位（下列路径均为本轮核校对象）：

| 关注点 | 源码入口 |
| --- | --- |
| 帧同步推进与快照产出接入 | [`RemoteDrivenWorldTickDriver`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/FrameSync/RemoteDrivenWorldTickDriver.cs)、[`SessionWorldCatchUpController`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/Controllers/SessionWorldCatchUpController.cs) |
| 状态还原、提交及发布 | [`AuthoritativeStateRecoveryRuntime`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/StateSync/AuthoritativeStateRecoveryRuntime.cs) |
| 路由装配与分发次序 | [`BattleSnapshotRoutingRuntime`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/Controllers/BattleSnapshotRoutingRuntime.cs)、[`FrameSnapshotDispatcher`](../../../../Unity/Packages/com.abilitykit.world.snapshot/Runtime/SnapshotRouting/FrameSnapshotDispatcher.cs)、[`SnapshotRoutingBuilder`](../../../../Unity/Packages/com.abilitykit.world.snapshot/Runtime/SnapshotRouting/SnapshotRoutingBuilder.cs) |
| 远端样本到 Actor | [`BattleReplicationRuntime`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/Net/BattleReplicationRuntime.cs)、[`BattleRemoteInterpolationApplier`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/Snapshots/BattleRemoteInterpolationApplier.cs) |
| Actor 掩码与写入权限 | [`PredictionViewBridge`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/Sim/PredictionViewBridge.cs)、[`BattleSimulationRuntime`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/Sim/BattleSimulationRuntime.cs)、[`BattleSnapshotEntityApplier`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/Snapshots/BattleSnapshotEntityApplier.cs) |
| Cue 选择、合成与去重 | [`StateSyncPredictionPresentation`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/StateSync/StateSyncPredictionPresentation.cs)、[`BattlePresentationCueViewEventHandler`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/ViewEvents/BattlePresentationCueViewEventHandler.cs) |
| 快照到公共表现消费者 | [`BattleSnapshotViewAdapter`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/ViewEvents/Snapshot/BattleSnapshotViewAdapter.cs)、[`BattleViewEventSink`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/ViewEvents/BattleViewEventSink.cs) |
| 订阅绑定与退役检查 | [`BattleSubscriptionGroup`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Shared/Subscriptions/BattleSubscriptionGroup.cs)、[`BattleSyncFeature`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/Snapshots/BattleSyncFeature.cs)、[`BattleHudSnapshotController`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/UI/Battle/BattleHudSnapshotController.cs)、[`ViewEventAdapterLifecycle`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/Features/View/Shared/ViewEventAdapterLifecycle.cs) |
| 表现阶段顺序 | [`BattleSessionFeature.HostBridges`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/Core/BattleSessionFeature.HostBridges.cs) |

### 8.7 从装配到画面

```mermaid
flowchart LR
    P[Prepare<br/>Context / Entity / Session<br/>玩法投影与权威结算状态] --> LOAD[连接 / 建世界 / 加载资源]
    LOAD --> I[InMatch<br/>Sync / Input / View / HUD]
    I --> E[表现 ECS / EntityLookup]
    E --> B[模型绑定与脏实体同步]
    B --> G[Unity 模型壳 / 位姿 / Animator]
    I --> S[ViewEventSink<br/>弹体 / 区域 / 飘字 / Cue]
    I --> H[玩法状态与角色状态 → HUD]
    I --> END[End<br/>场内 HUD 卸载 / 结算接管]
    END --> OUT[退出对局<br/>释放本局路由、状态与资源]
```

1. **阶段装配。** 标准 [`MobaBattleFlowProfile`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Logic/Flow/MobaBattleFlowProfile.cs) 在 Prepare 安装并跨阶段保留 Context、Entity、Session、Outcome、GameplayPresentation 及副本能力。InMatch 再安装场内 Sync、Input、View、HUD；End 由选中的结算 Feature 读取该局结果，不依赖仍存活的 HUD。退出整局后不复用旧局状态；借用的共享 UI 根不随单个 HUD 销毁，见第 14–16 节。
2. **会话时序。** [`SessionTickLoopController`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Logic/Presentation/Core/SessionTickLoopController.cs) 先执行符合预算的固定步，再调用远端驱动和确认侧模拟、会话的呈现前钩子，最后进入 `TickPresentation`。后者按 §8.3 的顺序处理远端插值、StateSync 候选呈现及独立投影视图。这是会话内的顺序，不是 Unity `Update`、`LateUpdate` 和所有快照回调的全局排序。
3. **实体到模型。** [`BattleViewEntitySyncController`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/View/BattleViewEntitySyncController.cs) 从表现实体构造输入，用模型同步器取得视图句柄并应用位姿；可读取 `CharacterAction` 的实体再绑定 `BattleCharacterHfsmComponent` 与 [`MonoCharacterHfsmView`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/View/MonoCharacterHfsmView.cs)，驱动 Animator 和技能表现时间轴。该视图 HFSM 不判定施法、命中或伤害。`BattleViewFeature` Tick 调用子模块更新脏实体、VFX 等，之后按本地主控更新镜头。确认／预测侧可以使用独立视图与能力掩码，不能假设一定启用主视图的全部事件和 VFX 消费。
4. **模块到 UI。** `BattleGameplayPresentationFeature` 选中 profile 并把时钟、比分、复活等投到局内状态；`BattleOutcomeFeature` 独立消费权威结算结果。`BattleHudFeature` 既承接技能和角色状态，也将玩法状态交给 profile 的 HUD 模块。只替换玩法 HUD 时，从标准注册表增加 HUD ID，只改 `HudModuleId`，不改共享逻辑、不重复订阅比分或复活快照。使用步骤见[包内接入说明](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Documentation~/Usage.md#新增玩法表现模块的接入验收)。

### 8.8 按画面元素排查

| 画面元素 | 实际输入与消费路径 | 重挂、退役或恢复时核对 |
| --- | --- | --- |
| 模型、出现与退场 | Battle 注册表命令处理 ActorSpawn / ActorDespawn；远端插值和独立投影也各有自己的集合维护边界，见 §8.3 | 缺字段不写默认值；插值的集合移除不伪造死亡原因；已完成的工厂操作不会因批次中途换代回滚 |
| 位置、朝向、动画 | 快照位姿、权威样本插值或已有 Actor 的预测覆盖；角色动作另走 `CharacterAction` 读取口，由视图绑定至 Animator 与时间轴 | 区分插值开启时的位姿写入者，以及当前看到的是主视图还是独立预测／确认视图 |
| 弹体、区域、伤害飘字 | `BattleSnapshotViewAdapter` 将相应载荷交给 `BattleViewEventSink`；可选 Trigger 接收伤害与弹体命中。普通视图与确认帧诊断共用模式判断，各自持有订阅 | `Hybrid` 常规伤害飘字选快照，不同时消费 Trigger；StateSync 禁止未确认 Trigger 伤害飘字。另有本地场景显式绑定的确认伤害入口，独占该视图飘字，不改线上接线；诊断行不等于画面去重结果 |
| Buff／Tag 世界特效与 HUD 提示 | `PresentationCue` 由世界 Cue Handler 与 HUD 分别消费；Tag 资源解释共用解析器，不共用活动实例 | 区分短时事件与持久活动基线。空活动基线可撤下旧实例，缺失载荷不是空集；恢复不能用活动集重播旧瞬时反馈。候选合成范围看 §8.4 |
| 技能栏、头顶护盾和指示器 | `BattleHudSnapshotController` 接 SkillState、ShieldState、ActorIndicatorState 等；技能栏按主控匹配，头顶按角色与实体生命周期消费 | 无显式预测 StateSync 重挂可经会话端口从最近成功提交截面定向初始化，仅补已提供的持久通道，并按既有规则衰减计时。显式预测保留原合成发布；FrameSync 只登记下一次世界活动基线采集，不走 StateSync 缓存。世界 Cue Sink 另走自身重绑请求，不承诺 HUD 的即时语义 |
| 时钟、比分、复活、结算 | 时钟和 TeamDeathmatch 投影写 `BattleGameplayPresentationState`；比分 HUD 读该状态，结算从 `BattleOutcomeState` 取权威结果并组装摘要 | 换同局路由不等于换局；结束切到结算后不再依赖旧 HUD 控件，换局不沿用旧比分或结算 |

### 8.9 核校与验证边界

本次只更新设计文档，按当前调用点核校（E0–E2），未重新运行 Unity。既有本地 EditMode 证据（E3）：事件接线回归 70/70，其中独立 StateSync 44 项、FrameSync 4 项，报告 `local/Logs/unity-manual/20261222-moba-view-source-wiring/verify/results.xml`；HUD 单模块替换与相关回归 134/134，报告 `local/Logs/unity-manual/20261222-145538-moba-hud-only-extension/instance2/results.xml`。其中 HUD 替换两项使用两种会话配置下的受控会话，单独选择的 StateSync 提交和 FrameSync 真会话用例才是对应同步链证据。持久 HUD 初始化完整回归及原有失败见 §19.3。以上不代表全量表现、Player/AOT、PlayMode、画面或双端联机验收。

## 9. 玩法投影与结算订阅统一（2026-12-21）

本批沿用户确认的表现框架统一方向，恢复已有来源绑定及退役隔离契约。实现仅改变表现订阅的衔接；FrameSync 输入帧、检查点与重演，以及 StateSync 权威导入、输入确认和快照基线仍由各自链路负责。

### 9.1 实现与模块边界

```mermaid
flowchart TB
    S[IBattleGameplayPresentationSource<br/>提供当前分发器] --> B[BattleSnapshotBinding<br/>来源 + 分发器 + 可用的既有代际]
    B --> G[BattleSubscriptionGroup<br/>令牌持有 / 逐项清理]
    G --> O[BattleOutcomeFeature<br/>沿用结算身份与权威结果规则]
    B --> SC[BattleSnapshotSubscriptionScope<br/>实现已有 ISnapshotDispatcher]
    SC --> CK[时钟订阅]
    SC --> PM[IGameplayProjectionModule<br/>纯 Flow 程序集]
    PM --> TP[类型化订阅 / 原始快照事件]
    TP --> V{每个回调前<br/>绑定仍有效且作用域未释放?}
    V -- 是 --> PS[BattleGameplayPresentationState]
    V -- 否 --> SK[停止旧消费]
    FAIL[绑定中途失败 / Detach / 更换路由] --> DIS[先关闭作用域与订阅<br/>再释放模块；异常逐项记录]
    DIS --> RETRY[宿主仍允许 Tick 时可重新绑定]
```

运行时入口：[`BattleGameplayPresentationFeature`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/Gameplay/BattleGameplayPresentationFeature.cs)、[`BattleOutcomeFeature`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/Gameplay/BattleOutcomeFeature.cs)、[`BattleSubscriptionGroup / BattleSnapshotSubscriptionScope`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Shared/Subscriptions/BattleSubscriptionGroup.cs)。

纯模块入口：[`IGameplayProjectionModule / TeamDeathmatchProjectionModule`](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Logic/Flow/TeamDeathmatchProjectionModule.cs)；其源码仍由 Unity 的纯 Flow 程序集及 `.NET AbilityKit.Game.Flow.Core` 复用，未加入 `BattleContext` 或 UnityEngine 依赖。模块通过已有注册表工厂装配，不另设一套可选接口绕过保护。

本批修复退役至下次 Tick 之间的写入窗口、同分发器换代未重绑、绑定中途失败遗留订阅及模块释放异常阻断清理。同局重绑保留状态，新局沿用原重置规则；无玩法模块时也以已成功的作用域识别绑定，避免仅因 `_projection == null` 每 Tick 重复订阅时钟。作用域清理不撤销全局解码器注册，不释放借用的分发器，也不回滚已完成的状态写入。

接口首参数由具体 `FrameSnapshotDispatcher` 收敛为已有 `ISnapshotDispatcher`。仓库仅一个模块实现与一个生产调用入口，均已迁移；外部实现者须修改签名并重新编译，不兼容旧二进制接口。独立消费者的完整接入与迁移说明维护在[包内使用指南](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Documentation~/Usage.md#玩法投影模块的订阅接入)。

### 9.2 验证与限制

使用主 Unity 工程、Unity `2022.3.62f1`、`-batchmode -nographics`。定向回归 `59/59`，报告 `local/Logs/unity-manual/20261221-projection-scope/results.xml`：

| 覆盖范围 | 真实测试入口 / 结果 |
| --- | --- |
| 玩法投影、结算、纯来源与绑定失败清理 | `BattleGameplayPresentationTests`：29/29；新增 7 例覆盖退役间隙、同实例换代、纯来源替换、任意自定义通道部分绑定及释放失败、原始回调中退役、结算订阅失败后重试 |
| 既有直接快照与 HUD 消费者 | `BattleSyncVirtualRouteTests` 6/6、`BattleHudMatchClockTests` 10/10、`BattleHudRespawnClockTests` 1/1 |
| StateSync 真实恢复与提交发布 | `AuthoritativeStateRecoveryRuntimeTests.CommittedPresentation_*` 8/8；`AnnieE_StateSyncReconnectRebuildsShieldThenRemovesItOnExpiry` 1/1 |
| FrameSync 真实逻辑重演与表现消费 | `FrameReplayDriverTests.Pump_RealLogicSession_*` 3/3；`JhinUnityPresentationConsumptionTests.W_PredictionRollbackDoesNotReplayImpactOrDropNextCue` 1/1 |

纯 `.NET` 新增模块直接消费测试：缺少第二通道时首通道必须撤销、补齐路由后可重绑、重复 Bind 不重复通知、Dispose 后停止通知。投影与结算定向用例 `3/3`，报告 `local/Logs/dotnet/20261221-projection-scope-contracts/results.trx`。初次编译因新增测试缺少两个命名空间失败，已补齐后重跑。

按既有统一入口执行 `moba-console-smoke`，修改前与修改后均为 `33/33`；最终报告为 `local/Logs/test-gates/20261221-131456-moba-console-smoke/moba-console-smoke/gate-summary.json`。仓库结构严格检查、暂存产物检查与 `git diff --check` 通过，日志在 `local/Logs/dotnet/20261221-projection-scope-checks/`。本批未新增门禁、测试工程或稳定工具入口；三份已跟踪生成 DLL 与本批 Unity 验证前的字节一致，未将本地报告放入提交。

扩跑 `AbilityKit.Game.View.Runtime.Tests` 为 `333/336`、3 项失败，报告 `local/Logs/dotnet/20261221-projection-scope-final/results.trx`。`MobaFlowConfigurationTests.LobbyFeatures_StateId_ClearBeforeEnter_DefaultEntryFeaturesOnly_NoActions` 期望 Feature 数量 2、实际 3；`BattleFlowExitCoordinatorTests.CleanupFailure_ReportsErrorAndRetainsBattleScope` 与 `SynchronousCleanupFailure_ReportsErrorAndRetainsBattleScope` 的清理失败待处理状态预期不符。对应实现与测试非本批修改，未放宽断言；没有本批修改前的完整同范围报告，不把这些失败宣称为已证明的历史失败。

本批不提供双客户端联机、PlayMode、Player/AOT、最终画面或性能证据；第 7 节扩展英雄的 7 个失败与 1 个跳过未由本批定向通过消除。纯来源同实例换代仍受其无代际契约限制。本批当时未改变类型化订阅列表的回调内修改限制；后续安全退订见第 10 节。证据为指定范围的 E3，不代表全量表现验收通过。

## 10. 绑定失败重试与批次回调退役（2026-12-21）

用户确认按下一批建议推进。本批恢复表现绑定的失败清理与重试，并补齐类型化回调内安全退订、Actor 批次的换代中止和实例清理；没有新增模块注册模型、同步协议或权威恢复状态。

### 10.1 实现流程

```mermaid
flowchart TD
    B[捕获来源与路由代际] --> S[依次安装所需订阅]
    S --> OK{全部成功?}
    OK -- 否 --> C[撤销部分订阅<br/>不缓存成功身份 / 抛出原异常]
    C --> R[宿主仍可 Tick 或 Refresh 时重试]
    OK -- 是 --> I[提交绑定身份<br/>重复刷新不再安装]
    I --> D[同步派发类型化回调]
    D --> U[回调释放订阅：标记撤销<br/>跳过待执行的已撤销消费者]
    U --> O[最外层派发结束后整理列表<br/>其他消费者保持顺序]
    D --> A[Actor 批次应用]
    A --> E[实体创建 / 补组件 / VFX 清理 / 退场通知]
    E --> G{路由代际与实体运行时仍有效?}
    G -- 否 --> STOP[停止当前后续写入及剩余条目]
    G -- 是 --> N[继续应用；退场只清理捕获实例的映射]
```

| 落点 | 当前行为 |
| --- | --- |
| `BattleSyncFeature` | 正式装配提供的 ActorSpawn、ActorDespawn、CharacterAction、StateHash，以及关闭远端插值时的 Transform 均须订阅成功。任一失败撤销整组，成功后才记录绑定。虚拟测试宿主也装配正式 Battle 与 Shared 注册表，不再依赖吞掉缺失生命周期路由的异常。 |
| `BattleSnapshotViewAdapter` / `ViewEventAdapterLifecycle` | 构造异常撤销部分订阅；释放先禁止消费且可重复调用。Lifecycle 只缓存成功实例，失败后的 Refresh 可以重试，Detach 先摘除引用再清理两类适配器。 |
| `FrameSnapshotDispatcher.Route<T>` | 派发期间退订使用撤销标记，嵌套派发也跳过已撤销项，最外层 finally 统一整理列表；没有逐次复制处理器数组。允许释放自身或尚未执行的其他订阅。 |
| `BattleSnapshotEntityApplier` / `BattleEntityLookup` | Spawn、Transform、Despawn 捕获当前路由代际及世界/Lookup，Spawn 另捕获工厂。进入后续条目及可重入调用返回后检查有效性；Despawn 在通知前捕获原实体，销毁后按 ActorId 定位并比较带版本实体 ID 再解绑，不逐 Actor 扫描映射表。 |

源码入口：[绑定 Feature](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/Snapshots/BattleSyncFeature.cs)、[适配器生命周期](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/Features/View/Shared/ViewEventAdapterLifecycle.cs)、[Actor 应用器](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/Snapshots/BattleSnapshotEntityApplier.cs)、[共享派发器](../../../../Unity/Packages/com.abilitykit.world.snapshot/Runtime/SnapshotRouting/FrameSnapshotDispatcher.cs)。独立使用合同同步于[包内指南](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Documentation~/Usage.md#玩法投影模块的订阅接入)。

### 10.2 验证与限制

本地使用主 Unity 工程、Unity `2022.3.62f1`、`-batchmode -nographics -runTests -testPlatform EditMode`。最终定向结果 `110/110`，报告 `local/Logs/unity-manual/20261221-projection-lifetime/accepted.xml`：

| 范围 | 结果与覆盖 |
| --- | --- |
| 直接同步绑定与虚拟帧链 | `BattleSyncVirtualRouteTests` 11/11：四个中途缺失通道的清理及重试、回调内 Detach 不跳过其他消费者、既有真实预测及断线追帧 |
| Snapshot Adapter | `ViewEventSourceModePolicyTests` 8/8：构造失败不遗留订阅、补齐路由后 Refresh 重试、重复刷新不重复消费、释放后停止 |
| Actor 批次与生命周期 | `MultiplayerEntitySnapshotAcceptanceTests` 30/30：创建/补组件时换代、Despawn 通知换代（含复用同 dispatcher）、通知或销毁回调内同 ActorId 新实例映射保留，以及原有协议与实体验收 |
| 玩法投影、结算与 HUD | 29 + 10 + 1，均通过 |
| StateSync 真实恢复与提交发布 | `CommittedPresentation_*` 8/8，Annie E 重连重建与到期撤下 1/1 |
| FrameSync 真实逻辑重演及表现 | `Pump_RealLogicSession_*` 3/3，Jhin W 预测回滚 Cue 消费 1/1 |
| Cue 适配与去重 | `PresentationCuePredictionReconciliationTests` 8/8 |

共享 `.NET AbilityKit.World.Snapshot.Tests` 为 `15/15`，含回调退订自身及待执行消费者、嵌套派发和后续 Feed 顺序；报告 `local/Logs/dotnet/20261221-projection-lifetime/snapshot.trx`。统一入口 `moba-console-smoke` 为 `33/33`，完整 gate 报告 `local/Logs/test-gates/20261221-projection-lifetime/20261221-143529-moba-console-smoke/moba-console-smoke/gate-summary.json`。

首轮 Unity 因新增测试错误引用 `FrameIndex` 命名空间而编译失败，修正后又因跨程序集辅助方法可见性编译失败；均已修复。首轮实际执行为 `107/110`：三项虚拟帧链测试缺少正式生命周期路由，已将其宿主补为 Battle + Shared 注册表后以相同范围复验至 `110/110`，未放宽断言。中间日志与失败结果保留在同一运行目录。最终结构严格检查、暂存产物检查及 `git diff --check` 的日志在 `local/Logs/dotnet/20261221-projection-lifetime/`；未新增 gate 或正式工具入口。

本批的直接清理与批次检查不提供已完成写入的回滚。工厂内部的创建及 Lookup 绑定仍是既有同步过程，不能据此声称任意工厂回调期间都具有事务性；原实体在路由退役后的最终释放由所属宿主负责。回调内新增订阅、任意路由表修改、多线程并发派发均未在本批开放。

FrameSync 仍按输入帧、检查点与重演恢复；StateSync 仍按权威状态基线导入和确认。本批只改两链复用的表现衔接与通用同步派发器，不将快照代际用于替代任一同步游标。没有双客户端联机、PlayMode、Player/AOT、画面或性能基准证据。

本节是该批次的历史验收记录。其后对 `ConfirmedViewSnapshotRuntime` 与生成命令处理器直接订阅的审查、raw 事件换代及 Actor 重复消费治理见第 11 节；Actor 生命周期的当前归属以第 8、11 节和包使用合同为准。

## 11. 会话路由作用域与 Actor 唯一消费（2026-12-21）

### 11.1 本批落实的当前合同

继续沿用户确认的下一批范围统一现有绑定守卫，未增加协议、玩法机制或同步恢复所有权。源码核查确认了两个实际缺口：`ConfirmedViewSnapshotRuntime` 的生成命令与直接订阅重复消费 ActorSpawn / ActorDespawn；正式会话的 `BattleSyncFeature` 也与命令处理器重复消费生命周期。重复退场在回调中新建同号 Actor 时可能误删新实例，不能仅凭应用器对不存在实体的幂等处理判定安全。

```mermaid
flowchart TB
    PREP[正式会话 / 确认帧侧 / 虚拟会话宿主] --> S[创建未激活的绑定作用域]
    S --> REG[通过已有注册表准备解码、raw 管线和类型化命令]
    REG --> B[装配成功后 BindSnapshotRouting]
    B --> ACT[Activate：固定本次来源、分发器和代际]
    ACT --> FEED[FrameSnapshotDispatcher.Feed]
    FEED --> RAW[raw 回调前检查绑定]
    RAW --> PL[SnapshotPipeline 的有序阶段<br/>当前合同：各 Stage 前复核绑定]
    FEED --> TYPED[类型化消费者前检查绑定]
    TYPED --> CMD[生成命令：唯一消费 Actor 出生和退场]
    TYPED --> DIRECT[直接投影：动作、姿态或校验]
    CMD --> AP[已有 Actor 应用器]
    DIRECT --> AP
    ACT --> RET[换代立即失效；后续由原宿主清理]
```

| 落点 | 当前实现与扩展合同 |
| --- | --- |
| `BattleSnapshotSubscriptionScope` | 沿用 `ISnapshotDispatcher`，新增内部准备/激活顺序。准备阶段允许注册但不消费；激活只能一次且必须对应当前绑定。同实例分发器重新绑定也使原作用域永久退役，不能通过再次 Activate 复活旧订阅。现有纯模块仍使用立即捕获绑定的构造入口。 |
| `BattleSnapshotRoutingRuntime` | `Create` 通过未激活作用域调用既有 `SnapshotRoutingBuilder`；`Bind` 发布完整上下文后激活；`Release` 先关闭作用域。Builder 本身不感知 MOBA 代际，原会话控制器仍负责失败清理。 |
| `ConfirmedViewSnapshotRuntime` | raw 管线、生成命令及 Transform / Hash 直接订阅共享作用域。所有订阅准备成功后才发布绑定，创建异常撤销本实例资源；Dispose 可重复且不会清除后继绑定。Spawn / Despawn 不再额外直接订阅。 |
| `BattleSyncFeature` | 只订阅 CharacterAction、StateHash 及未启用远端插值时的 Transform；仍在全部成功后缓存绑定并允许失败后重试。Actor 生命周期统一交给 Battle 注册表。仅挂载 Feature 而未装配 Battle 注册表不提供生命周期消费。 |
| `MobaVirtualBattleSyncRoute` | 使用相同的先准备后激活作用域，以及 Battle + Shared 注册表；上下文和会话仍归调用方。虚拟宿主构造失败也沿原 Dispose 撤销资源。 |

生成声明及生成物未修改，生成器无需增加 MOBA 特例。公共解码路由和分发顺序保持原合同：raw 事件先于类型化路由；管线独立解码；直接订阅公共 dispatcher 的消费者不会自动获得作用域守卫。

源码入口：[绑定作用域](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Shared/Subscriptions/BattleSubscriptionGroup.cs)、[正式会话路由](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/Controllers/BattleSnapshotRoutingRuntime.cs)、[确认帧路由](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/Sim/ConfirmedViewSnapshotRuntime.cs)、[虚拟会话宿主](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Testing/MobaVirtualBattleSyncRoute.cs)。

### 11.2 本轮证据与明确限制

主 Unity 工程被占用，本轮使用现有 `C:/Workspace/gitProject/Unity-Instance2` Junction 工程，Assets / Packages / ProjectSettings 指向当前工程；Editor `2022.3.62f1`，`-batchmode -nographics -runTests -testPlatform EditMode`。最终定向 **154/154**，报告 `local/Logs/unity-manual/20261221-projection-routing/second.xml`：

| 范围 | 结果与实际覆盖 |
| --- | --- |
| 正式会话生命周期 | `SessionSimulationLifecycleTests` 37/37，含正式路由 raw / command 换代隔离、同分发器换代及旧宿主释放保留新绑定 |
| Actor 协议及实体衔接 | `MultiplayerEntitySnapshotAcceptanceTests` 38/38，含确认帧侧旧命令和直接 Transform 停止写入、旧 raw 管线不复活，以及正式会话和确认帧侧生命周期只消费一次、退场回调中新建同号实体保留 |
| 作用域、直接同步与适配 | `BattleGameplayPresentationTests` 30/30；`BattleSyncVirtualRouteTests` 9/9；`ViewEventSourceModePolicyTests` 8/8。原两项生命周期缺失订阅用例随 Feature 职责退役，剩余两个部分安装失败用例验证动作订阅的撤销与重试；不是跳过失败用例。 |
| HUD 与 Cue 去重 | MatchClock 10/10、RespawnClock 1/1、`PresentationCuePredictionReconciliationTests` 8/8 |
| StateSync 真实链 | `CommittedPresentation_*` 8/8；Annie E 重连重建与到期撤下 1/1 |
| FrameSync 真实链 | `Pump_RealLogicSession_*` 3/3；Jhin W 预测回滚 Cue 消费 1/1 |

统一入口 `moba-console-smoke` 为 **33/33**，FullGate 报告 `local/Logs/test-gates/20261221-projection-routing/20261221-155221-moba-console-smoke/moba-console-smoke/gate-summary.json`。Unity 首轮因虚拟宿主新增的同名 `FrameSnapshotDispatcher` 引用歧义编译失败，补充明确别名后原范围通过，首轮日志保留。通过后测试仅调整缩进，未再改运行行为。

结构严格检查（含目标包链接）及暂存产物检查通过，报告在 `local/Logs/dotnet/20261221-projection-routing/`。全工作树 `git diff --check` 检出非本批 Trigger Module 资产的尾随空格，未改写其他工作；本批文件另行定向核验。

本节交付时，绑定检查只保护 raw 回调与类型化消费者入口，尚未覆盖一个 Pipeline raw 回调内部多个 Stage 之间的换代或释放。该历史缺口及按 registry 裁剪的宿主必需通道检查已在第 12 节继续处理；已完成写入、工厂内部过程、跨线程派发仍不因此获得事务保证。

FrameSync 的输入帧、检查点与重演合同，StateSync 的权威基线导入与输入确认合同均未变化。本轮没有双 Unity 联机、PlayMode、Player/AOT、画面或性能证据；此前全量 View Runtime 的 3 项未解决失败及扩展英雄历史失败也未据此宣称修复。

## 12. Pipeline 阶段生命周期与宿主装配校验（2026-12-21）

### 12.1 当前实现与分工

本批沿已确认的两项方向完善表现衔接，没有改变快照格式、玩法规则或同步恢复合同。

```mermaid
flowchart TD
    C[正式会话 Create] --> V{启用注册表是否合法}
    V -->|未知标识或缺少 battle / shared| ERR[装配失败并清理本次资源<br/>不发布半套路由，允许重试]
    V -->|null / 空表示全部，或显式完整集合| S[创建绑定作用域并装配路由]
    S --> B[发布绑定并激活本代]
    B --> F[Feed 原始快照]
    F --> G{Pipeline 未释放且绑定有效}
    G -->|是| D[捕获阶段视图并独立解码一次]
    D --> N{仍有未执行 Stage}
    N -->|否| OK[管线本次派发完成]
    N -->|是| G1{每个 Stage 前复核}
    G1 -->|有效| ST[执行一个 Stage，异常隔离]
    ST --> N
    G1 -->|换代或释放| END[停止旧管线剩余 Stage]
    G -->|无效| END
    F --> T[raw 返回后执行类型化路由<br/>命令仍由绑定作用域逐项守卫]
```

| 所有者 | 落点与契约 |
| --- | --- |
| 通用快照包 | `SnapshotPipeline` 新增有效性查询构造重载，外部 dispatcher 的 Builder 新增五参数重载。条件在解码前及各 Stage 前同步检查，可为空；条件异常与解码异常向调用方传播。框架只理解布尔条件，不持有 MOBA 代际、FrameSync 或 StateSync 策略。条件不自动约束类型化命令。 |
| 管线阶段集合 | 每次派发在解码前捕获有序数组视图；增删阶段时重建视图，退订标记对已捕获视图立即可见。退订自身或后续 Stage 不跳过无关 Stage；新增 Stage 不进入当前派发，嵌套和下一次派发可见。order 升序、同序注册顺序及单次解码复用不变。派发不复制列表，不据此宣称性能达标。 |
| Pipeline 生命周期 | Dispose 先进入终态，再解除 raw 订阅，可重复。已进入的阶段执行完毕；后续 Stage 和嵌套派发停止。释放后 Register / AddStage 抛 `ObjectDisposedException`，阶段令牌仍可安全释放。外部 dispatcher 的空 Dispose 合同未改，独立消费者继续接收。 |
| 三种 MOBA 宿主 | 正式会话、确认帧侧、虚拟会话均传入其已捕获作用域的 `IsCurrent`。正式会话委托捕获局部 scope，避免回调内重建后误读宿主字段的新 scope。原 raw / command 守卫与 Actor 唯一消费分工保留。 |
| 正式会话装配 | `BattleSnapshotRoutingRuntime.Create` 在创建及发布路由前验证选择；null / 空数组仍表示全部，其余 ID 按 Ordinal 精确匹配，未知、null、空标识报错。当前宿主实体生命周期命令依赖 battle，动作、姿态、时钟等表现依赖 shared，因此两者均必需；检查只在宿主，不塞入通用 Builder。 |

源码沿用第 11 节的三个宿主和绑定作用域，通用实现见 [SnapshotPipeline](../../../../Unity/Packages/com.abilitykit.world.snapshot/Runtime/SnapshotRouting/SnapshotPipeline.cs) 与 [SnapshotRoutingBuilder](../../../../Unity/Packages/com.abilitykit.world.snapshot/Runtime/SnapshotRouting/SnapshotRoutingBuilder.cs)。接入及失败语义分别维护在两个包的 `Documentation~/Usage.md`。

注册表验证失败不会发布本次半套路由，也不会清理其他宿主的既有绑定。会话控制器重建仍先释放自身旧路由；失败不回滚该旧路由。这里验证当前固定宿主依赖，没有引入按 Feature 自动推断依赖或静默补启注册表的规则。

### 12.2 验证与后续边界

Unity `2022.3.62f1` 使用现有 `C:/Workspace/gitProject/Unity-Instance2` Junction 工程，`-batchmode -nographics -runTests -testPlatform EditMode`，最终定向 **174/174**。报告 `local/Logs/unity-manual/20261221-projection-stages/third.xml`，同目录保留完整日志。

| 范围 | 本批结果 |
| --- | --- |
| 正式会话生命周期 | `SessionSimulationLifecycleTests` 47/47，新增必需项裁剪、未知/大小写/null/空标识拒绝，失败保留其他宿主绑定及随后重试，null / 空数组启用全部 |
| 实体快照及阶段衔接 | `MultiplayerEntitySnapshotAcceptanceTests` 46/46，新增正式会话和确认帧侧 Stage 内换代/释放、嵌套 Feed、Stage 内直接创建后继路由并继续消费 |
| 虚拟会话宿主 | `BattleSyncVirtualRouteTests` 11/11，含真实 session 注入后在 Stage 内换代/释放，旧阶段停止且独立消费者仍可接收 |
| 其余表现及 HUD | Gameplay 30/30、来源策略 8/8、MatchClock 10/10、RespawnClock 1/1、Cue 对账 8/8 |
| StateSync 真实链 | `CommittedPresentation_*` 8/8；Annie E 重连重建与到期撤下 1/1 |
| FrameSync 真实链 | `Pump_RealLogicSession_*` 3/3；Jhin W 预测回滚 Cue 消费 1/1 |

共享 `.NET AbilityKit.World.Snapshot.Tests` **22/22**，覆盖阶段自退订和待执行阶段撤销、阶段异常隔离、嵌套与后续派发顺序、新增阶段可见时机、解码/Stage 内 Dispose 及条件失效、释放后拒绝注册、解码异常传播后恢复。报告 `local/Logs/dotnet/20261221-projection-stages/snapshot-final.trx`。新增可空条件已正确标注，最终该编译输出无新增可空警告。

`moba-console-smoke` **33/33**，FullGate 报告 `local/Logs/test-gates/20261221-projection-stages/20261221-170829-moba-console-smoke/moba-console-smoke/gate-summary.json`。目标包结构严格检查、暂存产物检查与本批文件定向 `git diff --check` 均通过，日志位于本批 dotnet 运行目录。

首轮 Unity 定向 172/172；随后补入两项在 Stage 内直接构建后继路由的用例。第二轮因编译列表引用当时已不存在的其他编辑器源文件 `MobaStaticPlanReader.cs` 而停止，未执行测试；未改写该无关文件，重新启动导入后原定向范围与新增用例通过至 174/174，中间失败日志保留。

本批不回滚已进入 Stage 的部分写入，不提供多线程派发保证；类型化 dispatcher 内新增订阅的派发时机仍不在合同内。FrameSync 输入帧、检查点及重演与 StateSync 权威基线导入、输入确认分别保持原合同。两链的定向真实调用路径独立计数，不用共享包单测替代双链验证。

后续可优先把新增表现模块的消费者依赖与失败路径整理为接入验收项，再评估端到端多进程换局、恢复和重复挂载；只有出现真实热路径证据时再安排分配与重复解码优化。没有双 Unity 联机、PlayMode、Player/AOT、画面或性能基准证据，历史全量 View Runtime 及扩展英雄失败仍未由本批覆盖。

## 13. 表现模块的接入验收与重复挂载（2026-12-21）

### 13.1 依赖和生命周期的现有落点

本批完善新增模块铺量前的接入合同，复用既有资料、注册表、Feature 声明和订阅作用域；没有新增自动依赖推断或同步模式分支。核查发现 `BattleGameplayPresentationFeature.OnAttach` 更换状态对象后仍可能复用旧作用域：回调已捕获旧状态，后续快照会继续写向旧目标。本批在来源或状态对象变化时先清理旧绑定；相同目标重复挂载保持幂等，更换状态时重新建立该目标的绑定历史。

```mermaid
flowchart TD
    P[GameplayPresentationProfileCatalog] --> V[ValidateCatalog 校验 projection / HUD / settlement ID]
    V --> FC[MobaFeatureContract 声明安装顺序与来源端口]
    FC --> CV[现有组合校验器验证依赖<br/>不执行模块工厂]
    CV --> A[OnAttach 取得来源和状态]
    A --> SAME{仍是相同来源和状态<br/>且路由绑定有效}
    SAME -->|是| KEEP[保留当前模块与订阅]
    SAME -->|否| CLOSE[先关闭旧作用域并释放旧模块]
    CLOSE --> S[准备时钟订阅并创建投影模块]
    S --> MB[模块 Bind 借用 ISnapshotDispatcher]
    MB --> OK[成功后缓存绑定]
    S -->|工厂抛错或返回空值| FAIL[撤销本次订阅并报告原错误]
    MB -->|缺路由或部分绑定失败| FAIL
    FAIL --> RETRY[宿主仍允许 Tick 时重试]
    OK --> DETACH[OnDetach 关闭作用域并释放模块<br/>重复卸载安全，随后可重新挂载]
```

| 层次 | 当前实现与接入责任 |
| --- | --- |
| 资料和模块 | `UnityMobaFeatureFactoryProvider` 在创建 Feature 注册表前调用 `ValidateCatalog`，检查三类模块 ID，不实例化工厂。`GameplayPresentationModuleRegistry` 在实际 Create 时统一拒绝空 ID、未注册 ID 和工厂空结果，保留种类与 ID；工厂自身异常原样传播。工厂返回前已分配但未交出的资源仍由工厂清理。 |
| Feature 依赖 | 正式 `gameplay_presentation` 沿用 Battle 生命周期，要求 session 在前及 `IBattleGameplayPresentationSource`。现有组合校验器拒绝缺失和乱序；本批只增加验收，不改变该依赖声明。纯模块仍只使用分发接口与表现状态。 |
| 快照依赖 | 当前标准模块需要 GameplayClock、GameplayMatch、GameplayRespawn；模块接入说明须列明所订阅操作码及对应宿主注册表。正式宿主的 battle / shared 完整性仍由第 12 节规则校验，Feature 端口声明不会自动安装解码路由。 |
| 绑定失败 | 时钟订阅完成后工厂失败、模块部分 Bind 失败均沿同一清理路径撤销作用域；模块释放异常记录并隔离，不掩盖原绑定错误。宿主允许继续 Tick 才能重试，不绕过阶段故障策略。 |
| 重复挂载 | 同一 Feature、来源和状态的 OnAttach / Tick 不重复创建模块；更换任一对象均先退订旧目标，即使来源共用同一 dispatcher。OnDetach 后 Tick 不安装订阅，重新 OnAttach 可创建新模块。 |
| 模块自身所有权 | 标准 `TeamDeathmatchProjectionModule` 的重复 Bind 撤销旧令牌，部分失败撤销已取得令牌，Dispose 可重复；纯模块直接绑定测试与宿主作用域测试分别验收，不能只靠宿主兜底。 |

源码入口：[模块注册表](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/App/Flow/Composition/GameplayPresentationModuleRegistry.cs)、[玩法投影 Feature](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/Gameplay/BattleGameplayPresentationFeature.cs)、[正式依赖声明](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/App/Flow/Composition/MobaBattleFeatureRegistration.cs)、[接入用例](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Test/UnitTest/BattleGameplayPresentationTests.cs)。独立接入验收表维护在包内 `Documentation~/Usage.md`。

本批未修改共享世界、快照协议、FrameSync 的输入帧/检查点/重演和 StateSync 的权威基线导入/输入确认合同。已完成的表现写入不回滚，模块工厂与 Bind / Dispose 内递归挂载不获得事务保证；跨线程派发仍不在合同内。

### 13.2 验证与后续方向

Unity `2022.3.62f1` 沿用现有 `C:/Workspace/gitProject/Unity-Instance2` 工程，`-batchmode -nographics -runTests -testPlatform EditMode`，最终定向 **193/193**。报告 `local/Logs/unity-manual/20261221-projection-modules/third.xml`，同目录保留完整日志及中间失败。

| 范围 | 本批结果与覆盖 |
| --- | --- |
| 玩法模块接入 | `BattleGameplayPresentationTests` **49/49**，比前批增加 19 项：正式三类模块缺失时不执行工厂、正式依赖声明与顺序/端口校验、工厂抛错/空结果、逐个缺少时钟/比分/重生路由后的清理重试、重复挂载、切换来源/状态、卸载后重挂，以及纯模块自身的重复 Bind 和部分失败清理。前批模块 Dispose 抛错隔离及来源换代用例继续通过。 |
| 宿主与实体 | `SessionSimulationLifecycleTests` 47/47、`MultiplayerEntitySnapshotAcceptanceTests` 46/46、`BattleSyncVirtualRouteTests` 11/11；保留必需注册表、Stage 内换代和后继路由、实体唯一消费及绑定释放验收。 |
| HUD 与 Cue | 来源策略 8/8、MatchClock 10/10、RespawnClock 1/1、Cue 对账 8/8。 |
| StateSync 真实链 | `CommittedPresentation_*` 8/8；Annie E 重连重建与到期撤下 1/1。 |
| FrameSync 真实链 | `Pump_RealLogicSession_*` 3/3；Jhin W 预测回滚 Cue 消费 1/1。 |

首轮 187/191，4 项新增依赖用例的夹具不满足标准 Prepare 的固定前置约束，尚未进入目标校验。夹具改为直接使用正式 `gameplay_presentation` 契约与现有组合校验器，断言未放宽；随后补入两项纯模块直接绑定用例。第二轮因其他并行修改中的 `SpawnAreaBatchArgs` 触发生成器 `AKSG2101`，连带缺少生成成员，编译停止、没有执行测试。未改写该链，观察到 CodeGen DLL 更新后重启导入，最终 193/193。

本批运行改动均在 View 模块注册及挂载入口，共享 Snapshot 包和共享世界未修改，未重复执行前批 .NET Snapshot 与 Console gate；前批通过记录仍仅归属第 12 节。目标包结构严格检查、暂存产物检查及本批文件定向 `git diff --check` 的最终日志位于 `local/Logs/dotnet/20261221-projection-modules/`。本批没有新增工具、测试工程或 gate。

下一批优先沿现有本地可控会话补完整的换局/恢复/重复安装验收，核对旧投影停止消费、新状态和新模块接管，以及阶段宿主故障策略；再评估是否需要双进程联机范围。依赖自动推断、统一新模块描述引擎和性能优化仍没有本批授权或证据，不据此新增抽象。没有双 Unity 联机、PlayMode、Player/AOT、画面或性能基准证据；历史全量 View Runtime 与扩展英雄失败仍未由本批覆盖。

## 14. 会话级投影交接与退出验收（2026-12-21）

### 14.1 状态、绑定与阶段所有权

本批沿既有流程装配补验收，不增加会话协议、恢复状态或模块描述引擎。修复 `BattleOutcomeFeature` 的目标重绑：即使来源及 dispatcher 相同，更换 `BattleOutcomeState` 也必须先撤销旧订阅，否则回调仍捕获旧对象。与玩法投影 Feature 一样，同一目标的重复 OnAttach / Tick 保持现有绑定；更换目标重新订阅，卸载后停止消费。

```mermaid
flowchart TD
    L[Lobby] --> E[EnterBattle 重置玩法与结算状态<br/>设置新局身份]
    E --> P[Prepare 安装投影消费者]
    P --> M[InMatch 保留同一模块]
    M --> R[同局路由退役<br/>旧回调立即失效]
    R --> B[下一次 Tick 释放旧模块并绑定新路由<br/>保留同局已接收状态]
    B --> M
    M --> X[返回请求 / 会话失败 / 权威结束]
    X --> D[逆序卸载投影消费者]
    D --> W[等待会话异步释放<br/>阻止新 EnterBattle]
    W --> T{退出原因}
    T -->|权威结束| S[End 读取保留的权威结果]
    T -->|返回或会话失败| L
    S -->|返回请求| L
    P -->|绑定失败| F[流程锁定并清理]
    B -->|默认 FaultFlow Tick 失败| F
    F --> N[后续 Tick 不自动重试<br/>不接受新 EnterBattle]
```

| 边界 | 当前合同与验收 |
| --- | --- |
| 跨阶段保留 | 标准 Prepare → InMatch 沿 Battle 生命周期保留 Context、会话、结算及玩法投影；受控流程用例断言模块只创建一次。该保留不等于通用安装入口按 Feature ID 去重；任意重复调用 `AttachBattleFeatures` 不在幂等承诺内。 |
| 同局换路由与换局 | 路由 Dispose 后、消费者下一次 Tick 前，旧回调也不再写状态。新路由创建新模块，同局状态保留；返回后新 EnterBattle 复用流程持有的状态对象，但重置时钟、比分、结算游标和身份。旧 dispatcher 及旧会话失败事件不能影响新局。 |
| 绑定失败 | 在 Prepare 的 OnAttach 或 InMatch 换路由后的 Tick 中制造部分 Bind 失败，模块均释放一次、订阅撤销，流程锁定并卸载会话。第 13 节模块级清理后可重试的前提仍是宿主允许继续调用；标准流程不会自动重试。 |
| 异步退出 | 投影消费者先释放，随后等待会话 DetachAsync。等待期间保留流程退出状态并拒绝新 EnterBattle；完成后才回 Lobby。正常权威结束保留结果供 End 读取；SessionFailed 返回 Lobby 且不装配结算。 |
| 卸载失败 | 既有 `FeatureScheduler.ClearFeaturesAsync` 在逆序卸载失败处停止，保留尚未释放的依赖；直接重试可从失败项继续。本批修正旧用例的“失败后继续卸载依赖”预期，未改变调度器策略，也不把可重试解释为故障流程自动恢复。 |
| StateSync 恢复到消费者 | 实际 `AuthoritativeStateRecoveryRuntime` 与正式路由、`ViewEventAdapterLifecycle`、`BattleHudSnapshotController` 组合。先成功提交一份完整基线，断线后撤销旧路由，重连重绑当前消费者；缺基线的增量及世界导入失败均不发布 Cue / Shield，完整导入成功后只经当前路由投递一次。同 sink 与更换 sink 各验一项，重复 Refresh / Bind 不重复消费。 |

源码入口：[目标重绑](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/Gameplay/BattleOutcomeFeature.cs)、[开局状态重置](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/App/Flow/MobaFlowDomainCore.cs)、[完整流程用例](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Test/UnitTest/MobaFlowFaultLatchTests.cs)、[恢复与消费者组合](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Test/UnitTest/Battle/Networking/Replication/AuthoritativeStateRecoveryRuntimeTests.cs)、[清理失败契约](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Test/UnitTest/BattleFlowCleanupTests.cs)。

### 14.2 运行证据与覆盖边界

Unity `2022.3.62f1`，现有 `C:/Workspace/gitProject/Unity-Instance2`，`-batchmode -nographics -runTests -testPlatform EditMode`，定向 **74/74**：Gameplay 50、FlowFaultLatch 12、FlowCleanup 2、CommittedPresentation 10。报告 `local/Logs/unity-manual/20261221-projection-flow/sixth.xml`。

扩大回归最终 **210/210**，报告 `local/Logs/unity-manual/20261221-projection-flow/final.xml`，同目录保留各轮日志及结果。

| 范围 | 本批结果与证据 |
| --- | --- |
| 流程与模块 | FlowFaultLatch 12/12、FlowCleanup 2/2、Gameplay 50/50；其中新增完整流程 7 项、结算目标更换 1 项。完整流程的两种模式使用本地可控会话，下段另列实际覆盖边界。 |
| 宿主与实体 | SessionSimulationLifecycle 47/47、MultiplayerEntitySnapshotAcceptance 46/46、BattleSyncVirtualRoute 11/11。 |
| HUD 与 Cue | 来源策略 8/8、MatchClock 10/10、RespawnClock 1/1、Cue 对账 8/8。 |
| StateSync | CommittedPresentation 10/10，其中新增恢复到 View / HUD 组合 2 项；沿用实际世界 Annie E 重连重建与到期撤下 1/1，和 Tracking 世界端口的组合证据分别记录。 |
| FrameSync | 实际 LogicSession 的 Pump 3/3、Jhin W 预测回滚 Cue 消费 1/1。该链共享的表现订阅合同未改变，不以受控流程测试代替真实推进与回归。 |

前四轮停在编译，前三轮为新增测试的引用，第四轮为并行修改中的编辑器 `ObjectEvents` 引用；该文件随后更新，未由本批修改。第五轮实际执行 **61/74**：受控比分快照误填运行阶段的结束原因、StateSync 快照缺少当前玩家/技能基线、旧流程夹具漏注册副本 Feature，以及旧清理用例预期与已实现的依赖保留策略不符。修正夹具和陈旧预期后 74/74，未放宽正式解码、准入或失败处理。

完整流程夹具实际经过 GameFlowDomain、阶段安装器、Context、Outcome、Gameplay Feature 和正式快照路由；就绪信号、会话销毁闸门及权威快照由本地控制，View、HUD、场景和结算 UI 使用替身。Lockstep / SnapshotAuthority 两项证明相同消费合同在两种流程策略下成立，**不等于两条真实模拟或联网恢复均通过**。恢复组合使用实际 StateSync 恢复与复制运行时，但世界恢复端口为可控 Tracking 实现；它证明提交门禁到 View Adapter / HUD 的交接，未证明完整世界导入。玩法 Clock / Match 不由该恢复发布点补造，本批恢复用例只验证它实际发布的 Cue / Shield 通道。

本批未改共享世界或任一同步链的时钟、输入、快照协议、检查点和恢复语义。后续优先把实际 HUD 与结算消费者纳入同一换局、重绑和退出组合，复用现有模块接入验收；如需提高联网证据，再单独扩展到本地双进程。尚无双 Unity 联机、PlayMode、Player/AOT、画面或性能基准证据；历史全量 View Runtime 与扩展英雄失败未由本批覆盖。

本批运行时修改仅为 View 结算 Feature 的目标重绑，未重复执行未受影响的共享 Snapshot .NET / Console gate；不把历史通过记录计为本批重跑。目标包结构严格检查、暂存产物检查和定向差异检查的日志位于 `local/Logs/dotnet/20261221-projection-flow/`，没有新增工具、测试工程或 gate。

## 15. 实际 HUD 与结算消费者的流程组合（2026-12-21）

### 15.1 两层绑定与结算交接

本批在第 14 节现有夹具上增加实际消费者模式：保留真实 GameFlowDomain、阶段安装器、投影 Feature 和正式快照路由，用真实 `BattleHudFeature`、`TeamDeathmatchHudModule`、`BattleEndSettlementFeature` 替换该夹具原先的 HUD 和结算替身。记录模块只包装装配/释放计数并提供故障注入，UI 创建、时钟/比分/复活状态订阅均由标准模块执行；未新增运行时注入接口或第二套 UI 实现。

```mermaid
flowchart LR
    R[当前正式快照路由] --> P[玩法投影 Feature]
    P --> S[同局共享表现状态]
    S --> H[标准 HUD 模块<br/>时钟 / 比分 / 复活文本]
    R --> HC[HUD SnapshotController<br/>角色 / 技能 / Cue 等通道]
    HC --> HF[实际 HUD Feature]
    HF --> H
    R --> RR[路由更换]
    RR --> RH[SnapshotController 重绑]
    RR --> RP[投影模块重建<br/>同局状态保留]
    RP --> S
    S --> END[权威结束后保留状态]
    END --> EXIT[卸载 HUD / 投影<br/>等待会话退出]
    EXIT --> E[End 实际结算 Feature<br/>生成独立摘要]
    E --> L[返回大厅<br/>清除摘要与命令端口]
    L --> N[新局重置状态<br/>创建新 HUD 和结算实例]
```

| 验收路径 | 实际消费合同 |
| --- | --- |
| 同局换路由 | 旧 dispatcher 停止更新 UI；路由撤销时 HUD SnapshotController 退订，新路由出现后重绑。玩法 HUD 模块继续订阅同一状态对象，不因路由重建重新创建。实际时钟从 `00:45` 更新到 `00:42`、比分从 `10 : 0` 更新到 `13 : 0`，本地角色复活从“复活 3 秒”到隐藏。分别在 Lockstep / SnapshotAuthority 流程策略下验证。 |
| 返回后新局 | 实际时钟、比分和复活 UI 对象已销毁，最后一个表现会话引用释放并撤下端口；下一局接收快照前不显示旧内容。旧路由和旧 SessionFailed 不能影响新局，收到新快照后显示新时钟与比分。 |
| 权威结束 | 进入 End 前实际 HUD 已卸载，结算 Feature 从保留状态生成 MatchId、比分、胜方、原因和时长摘要。使用结算按钮所持有的实际命令端口返回大厅；OnDetach 清空摘要和端口。再完成一局生成新的结算实例及摘要，已捕获的前局摘要保持不变。 |
| 会话失败 | 实际 HUD 清理，但不创建结算 Feature；随后可以进入新局，旧会话事件不能触发新局结算。 |
| 异步退出 | 在会话 DetachAsync 闸门释放前，HUD UI 和表现会话引用已释放，旧快照不能补出权威结果或结算；会话释放完成后才回大厅并创建下一局消费者。 |
| HUD 目标更换 | 直接向实际 HUD Tick 提供新的表现状态，验证释放旧 UI、创建新模块且重复 Tick 不重复创建；旧状态 Reset 不影响新 UI。此项是目标重绑合同测试，不表述为流程域自然换局。 |
| 扩展模块失败 | 实际 HUD 的 Bind 部分成功后抛错，撤下模块和整套 HUD 资源，标准宿主锁定且不重试。绑定与 Dispose 同时抛错时两者都保留；替换旧模块的 Dispose 抛错时，尚未交接的新模块也必须释放。 |

故障注入复现了 HUD 交接的两处清理缺口，已在 `EnsureGameplayHudModule` 的原有准备/提交边界修复：将旧模块 Dispose 纳入新模块准备失败的清理范围；失败清理也抛错时使用 `AggregateException` 保留原错误与清理错误。新模块仅在旧模块释放成功后交接。没有新增自动重试、跨模块事务或回滚；旧模块已释放的 UI、Bind 内部其他外部写入不恢复，Dispose 内部实际资源清理仍由模块负责。

源码入口：[HUD 交接](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/UI/Battle/BattleHudFeature.cs)、[标准 HUD 模块](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/UI/Battle/Match/TeamDeathmatchHudModule.cs)、[结算消费者](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Presentation/Features/Settlement/BattleEndSettlementFeature.cs)、[流程组合用例](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Test/UnitTest/MobaFlowFaultLatchTests.cs)。包内接入合同补充在 `Documentation~/Usage.md`。

### 15.2 证据范围与后续边界

首轮真实消费者基础 6 项连同旧流程用例 **18/18**，报告 `local/Logs/unity-manual/20261221-projection-consumers/first.xml`；追加失败注入后 **7/9**，两项失败分别证明原绑定异常被清理异常覆盖、新准备模块未释放，报告 `failures.xml`。修复后的首轮复跑因并行编辑器 `TriggerAuthoringDescriptors.cs` 缺少 `argumentGroupPath` 实参停在编译，报告日志 `fixed.log`，未执行测试。

上述编辑器调用随后更新，本批未改该文件；重新导入后定向 **84/84**，报告 `retry.xml`：FlowFaultLatch 21/21、FlowCleanup 2/2、Gameplay 50/50、MatchClock 10/10、RespawnClock 1/1。FlowFaultLatch 本批增加实际消费者 9 项，包括修复前已复现的两项失败；结算用例同时覆盖连续两局的独立摘要。

Unity `2022.3.62f1`、现有 `C:/Workspace/gitProject/Unity-Instance2`，均使用 `-batchmode -nographics -runTests -testPlatform EditMode`。最终扩大回归 **219/219**，报告 `local/Logs/unity-manual/20261221-projection-consumers/final.xml`：除上述 84 项，还包括宿主生命周期 47、实体快照 46、虚拟路由 11、来源策略 8、Cue 对账 8；StateSync CommittedPresentation 10 与实际世界 Annie E 重连重建/到期撤下 1；FrameSync 实际 LogicSession Pump 3 与 Jhin W 回滚 Cue 1。两条实际链分别保留原有回归证据，不以受控会话的两种模式用例替代。

本批覆盖实际 Unity UI 对象与文本消费和结算摘要数据，不执行结算 IMGUI 绘制，不验证画面或输入操作。会话、世界就绪与快照来源仍由本地控制，未启动真实模拟或网络服务。角色/技能载荷沿用空启动名单，未据此扩大全量英雄 HUD、资源或技能按钮正确性的结论。FrameSync 检查点/重演与 StateSync 完整基线/权威导入仍按各自主链分别回归；本批没有改变共享世界、同步模式选择、时钟、协议或恢复语义。

下一批优先收口共享 UI 容器下的释放合同，以及 HUD 自身模块工厂失败、空结果、设置本地角色失败等剩余扩展边界；需要时再沿实际 StateSync 提交链补角色状态到完整 HUD 的组合。现有数据足以继续扩展消费者验收，尚无性能测量支持类型化直达或编解码重构。双 Unity 联机、PlayMode、Player/AOT、画面与性能基准均未由本批覆盖，历史全量及扩展英雄失败仍保留。

本批运行时改动仅在 HUD 模块交接，未重复执行未受影响的共享 Snapshot .NET / Console gate；没有新增工具、测试工程或 gate。目标包结构、暂存产物及定向差异检查的日志位于 `local/Logs/dotnet/20261221-projection-consumers/`。

## 16. 共享 UI 根与 HUD 扩展失败边界（2026-12-21）

### 16.1 资源归属与失败路径

本批沿用第 15 节的实际消费者组合，在现有 `MobaFlowFaultLatchTests` 增加共享 `UIRoot` 模式。测试通过正式 UIRoot 创建 Canvas 和 Main 层，EditMode 未触发 Awake 时显式调用其初始化；不替换 `BattleHudCanvasController` 的查找和借用行为。各控件仍使用既有创建与释放代码，本批没有增加 UI 容器抽象或改变运行时行为，仅补充接口注释、接入合同和验收。

```mermaid
flowchart TD
    C[HUD CanvasController] --> Q{存在 UIRoot.Main}
    Q -->|有| B[借用 Canvas 与 Main 根]
    Q -->|无| O[创建并拥有独立 Canvas]
    B --> F[模块工厂]
    O --> F
    F -->|返回模块| P[Bind → 首次 SetLocalActorId]
    P -->|准备成功| I[宿主持有并按 Tick 更新角色]
    F -->|抛错或空结果| E[沿原安装失败路径清理 HUD]
    P -->|失败| D[释放准备模块并保留原异常]
    D --> E
    I -->|退出或 Tick 故障| E
    E --> R[各消费者撤销自己的 UI 与订阅]
    R --> K{Canvas 归属}
    K -->|借用| S[保留共享根和其他消费者节点]
    K -->|自建| X[释放独立 Canvas]
```

| 验收路径 | 资源合同与实际断言 |
| --- | --- |
| 正常退出及新局 | Lockstep / SnapshotAuthority 各一项：实际 HUD 借用同一 Main 根。退出后玩法 HUD、输入 UI 和失败提示全部销毁；原有旁支及挂载后新增旁支仍保留。下一局不接收旧 dispatcher 的时钟、比分或结束结果，接收新快照后显示新文本；再次退出仍只保留旁支。 |
| 部分 Bind 失败 | 在原有两项独立 Canvas 用例外增加两项共享根用例，分别覆盖 Dispose 成功及抛错；已创建的玩法 UI 全部释放，共享根和旁支保留，原绑定错误及清理错误仍能诊断。 |
| 工厂抛错或空结果 | 独立 Canvas / 共享根各覆盖两种失败。工厂只调用一次，没有返回模块时不调用模块 Bind 或 Dispose；宿主仍撤下此前装好的 HUD 和表现会话引用，独立 Canvas 被销毁，共享根保留。空结果错误包含模块种类和 `team_deathmatch` 标识。 |
| 首次角色绑定失败 | 独立 Canvas / 共享根分别覆盖清理成功及再次抛错。故障发生于标准模块完成 UI 创建及状态订阅之后、交接之前，准备模块释放一次；同时保留角色绑定及清理异常。 |
| 安装后角色更新失败 | 两种根各一项：先让实际 HUD 消费时钟，再于下一次 Tick 的 SetLocalActorId 抛错。标准故障策略卸载已安装消费者及会话，旧快照不能补写权威结束或生成结算，不自动重建模块。 |

模块只拥有自己创建的子节点和订阅，不拥有 Bind 传入的根。不能在 Dispose 中清空根下所有子节点，也不能依赖独立 Canvas 的整树销毁掩盖自身漏清理。工厂返回前分配的资源仍由工厂负责，宿主拿不到的对象不在宿主清理能力内；Bind 部分成功时模块必须保留可供 Dispose 释放的引用。清理失败不提供状态写入回滚或自动恢复，本批未增加这些保证。

源码入口：[模块资源合同](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/App/Flow/Composition/GameplayPresentationModuleRegistry.cs)、[Canvas 归属](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/UI/Battle/Canvas/BattleHudCanvasController.cs)、[实际共享根](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/UI/Framework/UIRoot.cs)、[消费者组合用例](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Test/UnitTest/MobaFlowFaultLatchTests.cs)。

### 16.2 验证记录与后续方向

Unity `2022.3.62f1`、现有 `C:/Workspace/gitProject/Unity-Instance2`，`-batchmode -nographics -runTests -testPlatform EditMode`。首轮 **33/33**，报告 `local/Logs/unity-manual/20261221-projection-shared-ui/first.xml`；包含原有 21 项及新增 12 项。随后增加共享根下部分 Bind 失败两项，并补强旁支存活断言。扩大回归首轮未执行测试，日志 `final.log` 记录并行修改的 `ResetCooldownSchema.cs` 缺少 `ArgumentAliases` 生成定义的编译错误；本批未改该文件或生成器。

生成器发布物随后更新，重新导入后扩大回归 **233/233**，报告 `local/Logs/unity-manual/20261221-projection-shared-ui/retry.xml`：FlowFaultLatch 35/35（本批净增 14 项）、FlowCleanup 2/2、Gameplay 50/50、MatchClock 10/10、RespawnClock 1/1；另包括宿主生命周期 47、实体快照 46、虚拟路由 11、来源策略 8、Cue 对账 8；StateSync CommittedPresentation 10 与实际世界 Annie E 重连重建/到期撤下 1；FrameSync 实际 LogicSession Pump 3 与 Jhin W 回滚 Cue 1。此轮没有发现需要新增修复的 HUD 行为缺口，接口注释没有改变模块签名或执行逻辑。

目标包结构严格检查、暂存产物检查和定向差异检查的日志位于 `local/Logs/dotnet/20261221-projection-shared-ui/`。没有新增工具、测试工程或 gate。

本批验证共享 UI 对象的引用归属、实际销毁和文本消费，使用本地受控会话及快照；未验证双 Unity 联网、PlayMode 延迟销毁、Player/AOT、画面或性能。两种模式的流程用例不替代各自真实模拟和恢复链回归。本批未改共享世界、同步时钟、输入、协议或恢复语义，未重复执行未受影响的共享 Snapshot .NET / Console gate。

下一批优先组合实际 StateSync 权威提交与完整 HUD 的角色消费，补本地角色晚到、切换及恢复后技能/状态重建的验收，并保留 FrameSync 真实输入帧推进的独立回归。先沿现有端口和恢复合同补证据，再决定是否存在必须调整的胶水代码；本批结果不支持直接增加新恢复语义或重构编解码。

## 17. StateSync 权威提交与完整 HUD（2026-12-21）

### 17.1 同一提交截面与有效名单

本批将真实 `AuthoritativeStateRecoveryRuntime`、正式 `ConfirmedViewSnapshotRuntime` 和完整 `BattleHudFeature` 组合验证。世界导入路径使用真实 Entitas 世界、MOBA 服务和 `BattleAuthoritativeWorldRecoveryPort`；HUD 使用实际输入控制器、技能按钮与状态条，不以 SnapshotController 计数替代 UI 消费。玩法比分/时钟模块的会话组合继续由第 15、16 节负责，本夹具未额外装配该模块。

```mermaid
flowchart TD
    A[StateSync 完整权威快照] --> V[校验完整玩家 / 技能与实体关系]
    V --> W[导入或应用世界并提交 Tick]
    W -->|成功| P[提交当前玩家名单和本地主控 Actor]
    W -->|失败| X[不发布本批 HUD 投影]
    P --> S[正式路由发布 SkillState]
    S --> H[HUD 同步身份与名单修订]
    H --> L[从有效名单创建或更新技能模板]
    L --> C[应用冷却 / 可用性 / 技能等级]
    C --> Q[同批活动 Cue 基线重建状态条]
    P -->|Actor 解除绑定| E[清空按钮 / 等级 / 状态]
    R[重连替换正式路由] --> B[原 HUD 重绑订阅]
    B --> A
```

已复现并修复 `BattleHudFeature.ApplyLaunchSpecSkillTemplates` 的条件不一致：方法虽用有效名单构建投影，却先检查启动名单是否为空。空启动名单下，完整权威基线已绑定本地角色且世界 Tick 已提交，HUD 仍无模板。现将判断和映射统一到同次取得的 `BuildEffectivePlayerLoadouts()`；继续复用原身份解析、名单修订和绑定撤销合同，不新增兜底名单或协议。

完整 HUD 也暴露 `BattleHudBuffBarController.Clear` 在 EditMode 调用 `Object.Destroy` 的错误。状态条的角色移除和整体清理统一按 `Application.isPlaying` 选择延迟或同步销毁，只处理自身节点，运行时销毁策略不变。另为工作树中已有编辑器导出测试补齐 `System.Linq` 导入，未改导出逻辑或生成器。

| 用例 | 实际断言与证据边界 |
| --- | --- |
| 角色晚到，两种启动名单 | 空启动名单 / 已有启动名单均先接收完整空基线，再接收角色 7；真实世界 Tick 与准入帧已提交，实际按钮数、技能 ID、名称、等级、8 秒冷却文本及状态倒计时环一致。 |
| 角色与英雄换绑 | 完整基线将同一玩家从角色 7 / 英雄 1001 切到角色 8 / 英雄 3003，按钮模板更新为新技能，显示禁用文本；完整空 Cue 基线撤下旧状态。英雄 ID 仅为配置夹具，无运行时身份分支。 |
| 重连与幂等 | 原 HUD 在旧路由退役后绑定新路由，成功完整恢复重建冷却与状态；重复快照及 Tick 不增加按钮或名单修订。旧 dispatcher 投递空 Cue 基线不能清空新路由已恢复状态。 |
| 明确解除绑定 | 完整空名单清空本地 Actor、技能模板、等级、按钮及状态，不回退启动名单。 |
| 导入 / Tick 提交失败 | 两项用例只替换世界恢复端口做失败注入；Import 失败前先进入重连全量恢复，Commit 失败走正常应用路径。失败保留已提交 HUD，下一份成功完整快照才切换角色、技能与状态；不将替身用例计为真实世界失败补偿验证。 |

源码入口：[HUD 有效名单绑定](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/UI/Battle/BattleHudFeature.cs)、[状态条释放](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/UI/Battle/Buff/BattleHudBuffBarController.cs)、[权威提交组合用例](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Test/UnitTest/Battle/Networking/Replication/AuthoritativeStateRecoveryRuntimeTests.cs)。

### 17.2 验证记录与下一批方向

Unity `2022.3.62f1`、Instance2、`-batchmode -nographics -runTests -testPlatform EditMode`。首次编译修正本批测试的 Tick 访问写法；随后两次运行因工作树生成器与校验 API 暂不一致、已有编辑器测试缺少 LINQ 导入而未执行测试。编译恢复后的 `before-fix-final.xml` **0/4** 复现空启动名单与 EditMode 清理问题；修复后的 `after-fix.xml` **3/4**，剩余失败为测试未先进入 Import 恢复路径，按实际调用链修正后扩大回归。

最终 `local/Logs/unity-manual/20261221-projection-authority-hud/final.xml` **348/348**：原第 16 节组合 233 项、本批完整 HUD 4 项、Buff 消费 40 项及编辑器导出 71 项。StateSync 部分含 CommittedPresentation 14 项和 Annie E 实际世界重连 1 项；FrameSync 独立保留实际 LogicSession Pump 3 项与 Jhin W 回滚 Cue 1 项。测试均使用本仓库生成的本地受控数据，没有外部服务探测或网络数据逆向。

统一入口 `moba-console-smoke` **33/33**，结果在 `local/Logs/test-gates/20261221-projection-authority-hud/20261221-231808-moba-console-smoke/moba-console-smoke/`。结构、暂存产物及差异检查日志在 `local/Logs/dotnet/20261221-projection-authority-hud/`；未新增工具、测试工程或 gate。

本批运行时变更落在共享 HUD 消费与 Unity 节点释放，未改共享世界、双链时钟、输入、快照协议或恢复语义。真实世界与完整 HUD 的组合是 StateSync 证据，FrameSync 真实输入帧回归独立记录。没有双 Unity 联网、PlayMode、Player/AOT、画面或性能验收。

下一批建议优先覆盖多玩家完整基线下的本地主控切换与远端过滤，再验证 HUD 在同一条 StateSync 会话中卸载后重新挂载的持久状态补发。先查明已有基线请求与权威提交缓存各自的消费合同，补齐本地受控用例；若发现需要新的缓存所有权或恢复语义，先提出具体方案。

## 18. 多玩家过滤与 HUD 重挂边界（2026-12-22）

### 18.1 当前流程与本批结果

本批沿用第 17 节真实世界、权威恢复、正式路由和完整 HUD 夹具，新增六项组合用例。没有修改运行时行为；仅将 `RefreshPresentationState()` 注释修正为“请求后续采集”，避免把登记请求误读为已补发。身份切换由本地夹具显式改变宿主提供的主控玩家，随后仍由正式权威提交解析 Actor；不授予联网客户端切换认证玩家的能力。

| 用例 | 验证的消费边界 |
| --- | --- |
| 多玩家四项 | 同英雄 / 不同英雄 × 正序 / 逆序玩家、Actor 和 SkillState。玩家 p1 的冷却为 8 秒且有活动 Buff，p2 禁用且无活动 Buff；同技能 ID 也只按当前 Actor 应用。 |
| 主控往返与缺席 | 同一完整名单不增加 loadout 修订，p1 → p2 → p1 仍重绑模板、等级、冷却和状态；选定无绑定身份时清空按钮与状态，不以远端同技能推断本地角色。p2 阶段收到的 p1 活动 Cue 不得进入本地状态条。 |
| 重挂两项 | HUD 退出后，同一会话分别保持原提交或在无 HUD 时提交另一英雄；新 HUD 立即取得当前有效模板，但等级为空、冷却文本未激活且状态图标为空。普通 Tick 与重复快照都不补发；下一次成功完整权威提交才恢复动态状态。旧消费者保持释放。 |

重挂用例在请求前显式暴露真实导入世界，排除仅因 Context 没有绑定世界产生的假阳性。该最小世界没有 `MobaSnapshotRouter`，请求返回假；生产装配即使存在 Router 且请求返回真，也只代表给 emitter 登记请求。源码中 `BattleSimulationRuntime.TickRemoteDriven` 对 StateSync 直接返回，时钟只由权威提交设置，不能为补 HUD 而调用本地世界 Tick 或采集来伪造服务器状态。

```mermaid
sequenceDiagram
    participant A as StateSync 权威提交
    participant C as 当前玩家名单
    participant R as 正式路由
    participant H as 完整 HUD
    A->>C: 提交玩家与 Actor 绑定
    A->>R: SkillState + 活动 Cue 等投影
    R->>H: 按当前 Actor 消费
    H->>H: 退出并释放订阅与 UI
    A->>C: HUD 缺席期间仍可提交新名单
    H->>C: 新 HUD 读取当前模板
    Note over H,R: 新订阅没有历史回放；动态状态尚未恢复
    H->>R: 重复权威快照不作为补发请求
    A->>R: 下一次成功权威提交
    R->>H: 恢复等级、冷却及活动状态
```

已有 `CommittedCueBaseline` 归权威恢复运行时所有，在要求全量基线、断线和结束代际时清空。其消费者是显式预测表现合成，按提交、候选、Tick 和路由去重；它没有 SkillState，也不按新 HUD 实例区分发布点。因此不能仅因已有这份缓存，就声称 HUD 重挂可以即时恢复，或直接让新订阅重复广播旧数据。

源码入口：[新增组合用例](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Test/UnitTest/Battle/Networking/Replication/AuthoritativeStateRecoveryRuntimeTests.cs)、[HUD 请求与消费](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/UI/Battle/BattleHudFeature.cs)、[权威发布与缓存生命周期](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/StateSync/AuthoritativeStateRecoveryRuntime.cs)、[预测 Cue 合成](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/StateSync/StateSyncPredictionPresentation.cs)、[同步模式推进分工](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/Sim/BattleSimulationRuntime.cs)。

### 18.2 即时补发方案（用户已确认，实施见第 19 节）

问题是新 HUD 在下一份权威提交前呈现不完整，所需的是消费端初始化，不是重新执行世界恢复。建议下一批仅处理**无显式预测的 StateSync HUD**，保持以下范围：

1. 会话内的权威恢复宿主持有最近一次成功提交的 HUD 持久投影截面，包含 SkillState、活动 Cue、ShieldState 和 ActorIndicatorState；不缓存 Damage、一次性事件、输入确认或帧同步检查点。复制必要载荷，附带本会话代际、流与提交 Tick，不由共享世界或 HUD 自己建立权威历史。
2. 新 HUD 完成当前路由订阅后，显式请求一次面向该消费者的只读初始化。请求必须核对当前会话、路由、主控身份及恢复门禁；不得通过全局 dispatcher 广播，让已有 View、玩法模块或 HUD 再消费一次旧截面。按原通道顺序初始化，回调重入退出或换代即停止剩余通道。
3. 请求只返回已成功提交的状态，失败快照不更新缓存。断线、全量恢复门禁、换代及退出立即撤销可补发资格；本地主控变化要重新验证对应绑定，不跨代或跨玩家兜底。FrameSync 保留现有世界基线采集合同。
4. 计时载荷不能从接收时的完整剩余时长重新开始。用同次提交的本地单调时间计算经过时长；冷却、充能/共享/全局冷却及 Cue 剩余/已过时间分别沿现有展示字段处理，已到期状态不复活。实现前逐项列清字段和缺失通道的失败语义，不把持久 Buff 与未知 Tag 生命周期混为一谈。
5. 显式预测的 Cue 合成与权威投影不同，首批明确返回不可即时补发并等待原发布流程，不用权威缓存覆盖预测结果；不改变已有预测资格。验收须覆盖暂停收包时重挂、陈旧计时到期、同路由旁路消费者零重复、失败提交、主控切换、路由重入及断线后拒绝，另跑 FrameSync 真实推进回归。

上述内容新增会话缓存所有权、定向投递与计时初始化合同，原批次先提交方案。2026-12-22 用户回复“确认上述方案可以进行下一批的实现”，明确批准本节范围；本轮实施与验证见第 19 节。第 18.1、18.3 节保留当批现状与证据，不作为本轮行为结论。

### 18.3 验证记录与未覆盖项

Unity `2022.3.62f1`、Instance2、`-batchmode -nographics -runTests -testPlatform EditMode`。首轮完整 HUD 定向 **10/10**，报告 `local/Logs/unity-manual/20261222-projection-multiplayer-hud/first.xml`；本批六项加上第 17 节四项。重挂用例随后增加实际冷却文本未激活的断言，复验 **10/10**，结果见同目录 `verify.xml`。

扩大回归 `final.xml` **311/316**，没有将其计为全通过。除技能模板解析套件外 **303/303**：权威恢复 21（CommittedPresentation 20 与 Annie E 实际世界重连 1）、FrameSync 实际 LogicSession Pump 3 与 Jhin W Cue 1、流程故障 35、流程清理 2、Gameplay 50、生命周期 47、实体快照 46、虚拟路由 11、来源策略 8、Cue 对账 8、时钟 11、Buff 消费 40、输入桥 20。

扩展的 `BattleHudSkillButtonTemplateResolverTests` 为 **8/13**。五项失败分别是 `AnnieLoadout_ResolvesFourConfiguredSkillsAndBasicAttack`、`JhinLoadout_BindsFourSkillSlotsAndBasicAttackWithPresentationMetadata`（期望模板 1、实际 31），`ConfiguredLoadout_ResolvesTemplateDrivenSlotsAndAppendedBasicAttack`（期望 DirectionLine、实际 DashLine），`ControlPlayerChange_RebindsXiaoQiaoSlotsOnNextHudCheck`、`DynamicHud_TargetPointHeroesShowIndicatorAndPublishPreviewAim`（期望 Hidden、实际 SelfCircle）。本批未改这些用例、技能配置或解析器，保留当前断言与配置不一致的缺口，不以新链路通过覆盖它们，也未运行改动前基线来证明这些失败的历史起点。

统一入口 `moba-console-smoke` **33/33**，结果在 `local/Logs/test-gates/20261222-projection-multiplayer-hud/20261222-001100-moba-console-smoke/moba-console-smoke/`。结构、暂存产物与定向差异检查在 `local/Logs/dotnet/20261222-projection-multiplayer-hud/`。本批没有新增工具、测试工程或 gate；未改玩法、世界推进、输入、协议和恢复语义。没有双 Unity 联网、PlayMode、Player/AOT、画面或性能证据，有限预测宿主的 HUD 即时重挂也未验证。

## 19. StateSync HUD 定向初始化（2026-12-22）

用户已确认 §18.2。本批在 MOBA 客户端会话层实现最近成功提交的持久 HUD 截面与消费者初始化，不修改协议、玩法执行、共享世界或预测恢复资格。

### 19.1 所有权与调用路径

`AuthoritativeStateRecoveryRuntime` 在世界应用、Tick、快照准入提交和玩家绑定完成后，创建 `StateSyncCommittedHudState`。截面只保留复制的玩家身份、SkillState、活动 Cue、ShieldState、ActorIndicatorState，以及会话代际、流、世界、Tick 和独立的本地单调提交时间；不借用诊断 `CommittedTiming` 充当展示时钟，不保存伤害、一次性事件、ACK 或检查点。显式预测绑定不创建该截面，后装配预测时也撤下旧截面。

上下文实现可选 `IBattleHudCommittedStateSource`，只持有带所有者令牌的会话请求委托。结束代际按令牌摘除端口，上下文归池无条件清空；旧会话清理不能撤下新会话端口。HUD 完成普通与头顶路由订阅后请求初始化，后续也可显式调用 `RefreshPresentationState()`。投递复用既有协议解码器和 HUD 状态消费者，但直接到该请求者，不经全局 dispatcher。持久 Cue 初始化跳过霸体文字、计数飘字等瞬时副作用。

```mermaid
sequenceDiagram
    participant A as 权威恢复会话
    participant C as 最近成功提交截面
    participant H as 新 HUD
    participant D as 普通快照分发器
    A->>A: 世界 / Tick / 准入提交并更新玩家绑定
    A->>C: 复制持久载荷及单调时间锚点
    A->>D: 原成功提交发布流程
    H->>H: 完成当前路由订阅
    H->>A: 通过可选上下文端口请求定向初始化
    A->>A: 检查恢复门禁 / 身份 / 路由 / 消费者
    A->>C: 独立读取并衰减计时
    loop SkillState → Cue → Shield → Indicator
        A->>A: 检查同一截面与绑定仍有效
        A->>H: 直接交付该通道
    end
```

每个通道前及返回前核对截面引用、会话代际、端口所有者、成功准入 Tick/世界、恢复门禁、路由代际、主控玩家、Actor 和实体版本，以及 HUD 的控制器、绑定修订及有效性。回调释放 HUD、摘除上下文端口、重绑同一 dispatcher、换代、断线、切主控、换实体版本或重入成功提交新截面，都会终止剩余通道。返回假可能已交付部分通道，不承诺回滚 UI；后续正常提交继续原流程。

断线、要求完整基线、结束和换代清空截面；失败快照不更新缓存，同时全量恢复门禁撤销旧截面的可读取资格。主控改变不推断远端身份，必须匹配截面中的玩家绑定及当前 Actor/实体版本。此能力不授予切换认证玩家的权限。

### 19.2 字段和缺失语义

实现前逐项核对的字段处理如下。计时从同次成功提交到请求的单调经过时间计算；非有限、负值或倒退的时间拒绝初始化。

| 通道 / 字段 | 初始化处理 |
| --- | --- |
| SkillState 自身冷却 | 合并原 `CooldownRemainingMs` 与适用的 end-server 差，扣除经过毫秒并截断至零；重建一致的展示时间戳，避免旧时间差复活冷却。总时长不改，CoolingDown 到零转为展示 Available，Disabled 保留 |
| 充能恢复、共享、全局冷却 | 各自扣除经过毫秒并截断至零；不增加 CurrentCharges，不推算玩法可用性 |
| CastingState / CastElapsed / CastTotal / Tier | 保留提交值，不模拟施法推进或完成 |
| Cue | 只接受 ActiveBaseline 中既有语义判为 PersistentState 的条目，复用 `MobaPresentationCueKeys.ResolveLifetime`。正剩余时长扣除经过秒、已过时间相应增加；到期条目剔除。零或负剩余时长沿用活动基线的无计时含义，不按 Buff 倒计时推断 Tag 到期 |
| Cue 结束标记 | 有通道时始终保留 ActiveBaselineEnd，空集也能清除旧状态；事件增量与 TransientEvent 不初始化 |
| ShieldState / ActorIndicatorState | 无时间字段，保持该次成功提交值；沿用原帧号和面板消费，不推断状态自然终结 |
| 缺失通道 | 不合成空集合，不借用前一提交。只初始化本次提供的通道；后续正常提交可继续补齐 |

这是一份最近提交的展示截面，不是可推进的客户端世界。没有后续收包时，无计时 Tag、护盾与指示器保持该提交值；充能数量和施法进度也不会被此入口预测。显式预测仍返回不可初始化，保留既有 Cue 合成路径。FrameSync 继续世界活动基线请求与正常采集，不接入本缓存；两条链的时钟和恢复游标保持分离。

源码：[截面及计时处理](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/StateSync/StateSyncCommittedHudState.cs)、[会话提交与生命周期](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Client/Session/Features/StateSync/AuthoritativeStateRecoveryRuntime.cs)、[可选端口](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Battle/Shared/Context/Contracts/BattleContextContracts.cs)、[HUD 请求及解码](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/UI/Battle/BattleHudFeature.cs)、[定向及真实 HUD 验收](../../../../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Runtime/Game/Test/UnitTest/Battle/Networking/Replication/AuthoritativeStateRecoveryRuntimeTests.cs)。

### 19.3 验证记录与边界

Unity `2022.3.62f1`、Instance2，全部使用 `-batchmode -nographics -runTests -testPlatform EditMode`。本批更新两项真实 HUD 重挂用例，新增 16 项：独立载荷与四通道衰减 2、回调重入失效 8（消费者、路由、代际、断线、主控、实体版本、端口及新提交）、恢复身份/时钟/预测拒绝 1、实际 HUD 衰减与到期 2、缺失通道及事件过滤 1、实际头顶护盾/指示器与无飘字 1、真实 HUD 释放停止 1。失败导入/提交的原两项也增加新 HUD 拒绝读取断言。

中间定向 `fourth.xml` **32/32**。首次扩大 `broad.xml` **335/341**：五项既有模板断言与当前配置不一致，另一个新增头顶测试没有装配 Actor 位置来源；补齐受控位置注册及清理后 `final.xml` **336/341**，仅余原五项。最后补入端口所有者失效检查并扩大到完整权威恢复套件，`verify.xml` **493/498**，无跳过：权威恢复 **193/193**，其中表现投影 **36/36**；FrameSync 实际 LogicSession Pump 三项与 Jhin W 预测回滚 Cue 一项 **4/4**；头顶面板消费 **10/10**。模板套件之外 **485/485**。所有报告在 `local/Logs/unity-manual/20261222-projection-hud-initialize/`。

最终五项失败与 §18.3 同名同断言：Annie/Jhin 模板 1 对实际 31、ConfiguredLoadout 的 DirectionLine 对 DashLine、ControlPlayerChange 与 DynamicHud 的 Hidden 对 SelfCircle。本批保留这些断言和配置，没有将完整回归计为通过。统一入口 `moba-console-smoke` **33/33**，报告 `local/Logs/test-gates/20261222-projection-hud-initialize/20261222-090154-moba-console-smoke/moba-console-smoke/`。结构、暂存产物与差异检查在 `local/Logs/dotnet/20261222-projection-hud-initialize/`。

本批只改 StateSync 会话截面及 HUD 接线，共享世界、玩法、输入、协议和 FrameSync 执行契约不变；FrameSync 以上实际路径单独验证，不由 StateSync 用例代替。未覆盖双 Unity 联网、PlayMode、Player/AOT、画面、分配/性能预算或规模；显式预测只验证此入口拒绝，不新增预测 HUD 即时重挂能力。当前证据为本地可控 E3，未外推生产或发布成熟度。

文档类型：现状审计与演进提案 | 事实基线：历史批次 2026-12-12；第 6–17 节 2026-12-21（第 8 节更新于 2026-12-22），第 18–19 节 2026-12-22 | 证据等级：E0–E3（按项记录）

*文档版本：v1.33 | 最后更新：2026-12-22*
