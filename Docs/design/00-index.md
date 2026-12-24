# AbilityKit 框架设计文档

工具、操作规范、教程或包内 API 的查找入口见[文档导航](../README.md)；本页只索引设计体系。

新增与整理文档先看[文档体系与维护规范](10-EngineeringQuality/20-DocumentationSystemStandard.md)：包内负责独立接入和使用契约，本目录负责能力边界、跨包协作与架构取舍。收录不表示正文已完成当前版本核校。

> AbilityKit 是一个以“战斗能力表达”为中心的 Unity + .NET 框架。它不只提供技能系统，而是把逻辑世界、依赖注入、Host 运行时、ECS、触发器、战斗模块、网络同步、回放、表现层解耦和 Orleans 服务端串成一套可组合的能力体系。

---

## 1. 文档组织原则

本目录不再强制按已有文件夹结构解释框架，而是按“框架提供什么能力、为什么这样设计、源码如何落地、关键流程如何运行”组织阅读。

每篇设计文档应尽量包含：

| 内容 | 说明 |
|------|------|
| 能力定位 | 这个模块解决什么问题，不解决什么问题 |
| 文档类型 | 这是能力地图、Canonical 设计、接入指南、示例分析、历史审计还是演进计划 |
| 设计方案 | 抽象边界、核心对象、生命周期、扩展点 |
| 源码入口 | 对应 Unity package、.NET project、Server project |
| 运行流程 | Mermaid 流程图或时序图 |
| 使用路径 | Demo、测试、运行入口 |
| 事实状态 | 区分规范约束、当前实现、示例策略、目标设计、已知限制和历史结论 |
| 风险与约束 | 生命周期、线程、确定性、性能、跨端约束 |

---

## 2. 总体能力地图

```mermaid
flowchart TB
    subgraph Build[工程与源码组织]
        Packages[Unity Packages]
        Src[dotnet projects]
        Server[Orleans Server]
    end

    subgraph Runtime[运行时底座]
        Core[Core Foundation]
        DI[World DI]
        World[Logical World]
        Host[Host Runtime]
    end

    subgraph Simulation[逻辑模拟]
        ECS[ECS Adapters]
        FrameSync[Frame Sync]
        Snapshot[Snapshot Pipeline]
        StateSync[State Sync]
        Rollback[Rollback]
        Record[Record Replay]
    end

    subgraph Gameplay[玩法能力]
        Triggering[Triggering]
        Ability[Ability Runtime]
        Attr[Attributes Modifiers]
        Combat[Combat Modules]
        Config[Config CodeGen]
    end

    subgraph Presentation[表现与业务接入]
        View[Presentation Layer]
        Demo[Demo Projects]
        Orleans[Orleans Runtime]
    end

    Packages --> Src
    Packages --> Core
    Core --> DI --> World --> Host
    World --> ECS
    Host --> FrameSync
    FrameSync --> Snapshot
    Snapshot --> StateSync
    StateSync --> Rollback
    FrameSync --> Record
    Triggering --> Ability
    Attr --> Ability
    Combat --> Ability
    Config --> Triggering
    Ability --> ECS
    Snapshot --> View
    Host --> Orleans
    Demo --> Host
    Demo --> Ability
    Server --> Orleans
```

---

## 3. 文档阅读路径

### 3.1 框架使用者路径

1. [内训 PPT 与飞书深入阅读导航](00-PresentationAndFeishuNavigation.md)
2. [序章：为什么需要 AbilityKit](00-Prologue.md)
3. [AbilityKit 能力地图](01-OverviewAndGettingStarted/00-AbilityKitCapabilityMap.md)
4. [AbilityKit 是什么](01-OverviewAndGettingStarted/01-WhatIsAbilityKit.md)
5. [核心概念](01-OverviewAndGettingStarted/02-CoreConcepts.md)
6. [逻辑世界概述](02-LogicalWorldDesign/01-WorldOverview.md)
7. [Host 运行时](03-LogicalWorldHostDesign/01-HostRuntime.md)
8. [技能系统架构](08-GameplayModules/01-SkillSystemArchitecture.md)
9. [触发器系统](08-GameplayModules/02-TriggeringSystem.md)
10. [网络同步能力地图](07-NetworkSynchronization/00-SynchronizationCapabilityMap.md)

### 3.2 框架扩展者路径

1. [服务容器](02-LogicalWorldDesign/05-ServiceContainer.md)
2. [系统设计](02-LogicalWorldDesign/04-SystemDesign.md)
3. [ECS 核心概念](06-ECSArchitecture/01-ECSCoreConcepts.md)
4. [快照分发](04-PresentationLayerDesign/02-SnapshotDispatch.md)
5. [配置系统](05-CommonModules/04-ConfigurationSystem.md)
6. [投射物系统](08-GameplayModules/04-ProjectileSystem.md)
7. [属性系统](08-GameplayModules/05-AttributeSystem.md)

### 3.3 服务端/联机路径

1. [服务端能力地图](12-ServerArchitecture/00-ServerCapabilityMap.md)
2. [Orleans 运行时与部署设计](12-ServerArchitecture/01-OrleansRuntimeAndDeployment.md)
3. [Gateway、Room 与 Battle 主链路设计](12-ServerArchitecture/02-GatewayRoomBattleFlow.md)
4. [Web 后台：Admin Console 技术选型与职责边界](12-ServerArchitecture/03-WebAdminConsoleDesign.md)
5. [网络同步能力地图](07-NetworkSynchronization/00-SynchronizationCapabilityMap.md)
6. [帧同步机制](07-NetworkSynchronization/01-FrameSync.md)
7. [状态同步](07-NetworkSynchronization/02-StateSync.md)
8. [回滚预测](07-NetworkSynchronization/03-RollbackPrediction.md)
9. [预测与表现重整](07-NetworkSynchronization/03.1-PredictionReconciliationDesign.md)
10. [帧同步与状态同步预测回滚方案](07-NetworkSynchronization/03.2-FrameStatePredictionRollback.md)
11. [回放系统](07-NetworkSynchronization/04-ReplaySystem.md)
12. [会话协调](07-NetworkSynchronization/05-SessionCoordination.md)
13. [多人联网 SDK 接入指南](07-NetworkSynchronization/07-MultiplayerSdkIntegrationGuide.md)

---

## 4. 文档目录

### 00 序章

| 文档 | 定位 | 说明 |
|------|------|------|
| [00-序章：为什么需要 AbilityKit](00-Prologue.md) | 背景与边界 | 项目起因、战斗系统补丁化困境、跨项目复用诉求、GAS/EGamePlay/ET/Orleans 技术选型、Unity Package + .NET 双入口、源码证据链与测试验证路线 |
| [PPT 与飞书深入阅读导航](00-PresentationAndFeishuNavigation.md) | 内训导航 | PPT 阶段到设计文档的跳转、MOBA/Shooter 展示契约、图片选择和飞书链接规则 |

### 01 概览与入门

| 文档 | 定位 | 说明 |
|------|------|------|
| [00-AbilityKit 能力地图](01-OverviewAndGettingStarted/00-AbilityKitCapabilityMap.md) | 能力地图 | Foundation、SkillCore、BattleRuntime、SyncRuntime、ServerRuntime 能力边界、能力组合、源码入口和选型速查 |
| [01-AbilityKit 是什么](01-OverviewAndGettingStarted/01-WhatIsAbilityKit.md) | 框架定位 | 通用战斗工具集合定位、按需组合、纯 C# 复用、战斗应用层非统一化边界、适用范围和源码阅读路径 |
| [02-核心概念](01-OverviewAndGettingStarted/02-CoreConcepts.md) | 术语模型 | World、Entity、Component、System/Feature、Frame/Input/Snapshot、Skill/Pipeline/Runtime、Trigger/Effect/Context、Session/Adapter 术语地图 |
| [03-快速开始](01-OverviewAndGettingStarted/03-QuickStart.md) | 入门路径 | §2.1 第 0 步跑示例目录（37 条分级示例，无需配置与服务器）与五个 Starter、golden 基线校验；dotnet 构建、Console Demo CLI、SYNC_MODE、启动阶段、自动测试、测试入口和分阶段阅读路径 |
| [04-项目结构](01-OverviewAndGettingStarted/04-ProjectStructure.md) | 工程结构 | Unity/Packages 共享包权威源码、src Compile Include 与自有应用源码、Server/Orleans 工程、Demo 文档路径、配置生成和目录边界 |
| [05-示例体系 Unity 化：Sample Catalog 进包与 Unity 宿主设计](01-OverviewAndGettingStarted/05-SampleCatalogUnityHosts.md) | 演进计划（**未实施**） | 新增单个包 `com.abilitykit.samples`（`Runtime/` 纯逻辑 + `Editor/` 宿主），把既有 27 文件零依赖契约层与 37 条示例（18 分类）搬进 `Unity/Packages` 并补 Unity 宿主（CLI/Web 之外的第三个宿主）；净新增包数 **+1**；含 7 类移植阻塞实测清单与发布工具链约束（§6.4，不阻塞实施）；附 `world.di` 补 `IWorldTickDriver`+`DefaultWorld` 的独立可选项 |

### 02 逻辑世界设计

| 文档 | 定位 | 说明 |
|------|------|------|
| [01-逻辑世界概述](02-LogicalWorldDesign/01-WorldOverview.md) | 世界生命周期 | 最小 IWorld 契约、ECS/Host 分层、WorldManager 创建/Tick/释放失败矩阵、单线程与 E0-E3 证据边界 |
| [02-实体设计](02-LogicalWorldDesign/02-EntityDesign.md) | 实体模型 | IEntityId、EntityWorld 生命周期、父子/逻辑 child id，以及 Invalid、Has、容量、祖先环和双实现漂移限制 |
| [03-组件设计](02-LogicalWorldDesign/03-ComponentDesign.md) | 组件存储 | ComponentRegistry、object[] 存储、索引/查询/事件；明确 TypeId 仅进程内稳定、struct 装箱和非零分配边界 |
| [04-系统设计](02-LogicalWorldDesign/04-SystemDesign.md) | 可选 Entitas 调度 | Phase/Order/FullName 排序、显式扫描范围、构造/安装失败语义；Priority 与 MOBA order 不属于统一框架排序 |
| [05-服务容器](02-LogicalWorldDesign/05-ServiceContainer.md) | 世界级依赖注入 | 注册、Scope/Seed、模块规划与释放；补 transient 所有权、TryResolve 异常差异、单线程边界和 31 项局部 E3 |

### 03 Host 运行时设计

| 文档 | 定位 | 说明 |
|------|------|------|
| [01-Host 运行时](03-LogicalWorldHostDesign/01-HostRuntime.md) | 轻量 Host 协调 | Create/Destroy/Tick Hook 失败语义、稳定广播 snapshot、连接/Feature 所有权、Builder 顺序与 Host 8 项测试接线 |
| [02-Host 模块系统](03-LogicalWorldHostDesign/02-HostModules.md) | 模块装配 | StablePriorityList Hook、Feature 协作、Builder 与独立 ModuleHost 边界、Install 无回滚/自动 Uninstall 的当前限制 |
| [03-World 管理器](03-LogicalWorldHostDesign/03-WorldManager.md) | 多世界管理 | IWorldFactory、创建/Tick/销毁/DisposeAll 与 Blueprint；初始化失败、ID 不一致、集合修改和释放中断边界 |

### 04 表现层设计与客户端流程入口

> 第 01-03 篇属于表现层设计；第 04 篇因历史编号保留在本目录，但主题是并列的客户端游戏流程运行时，不属于表现层内部。

| 文档 | 定位 | 说明 |
|------|------|------|
| [01-视图事件抽象](04-PresentationLayerDesign/01-ViewEventAbstraction.md) | 项目表现端口设计 | MOBA ViewEvent source mode、adapter 释放令牌、Binder/Feature 所有权、Hybrid 去重责任，以及不下沉统一表现应用层的理由 |
| [02-快照分发](04-PresentationLayerDesign/02-SnapshotDispatch.md) | 通用路由与项目注册 | Dispatcher/Pipeline/Builder、OpCode 类型保护，以及空 Dispose、回调重入、非事务构建、单线程与项目 registry 边界 |
| [03-跨平台实现](04-PresentationLayerDesign/03-CrossPlatform.md) | 跨端适配原则 | Unity、Console、ET、Server/Headless 的差异化宿主；Shooter GameObject/DOTS 只证明后端切换，不代表 Headless 或跨平台完整验证 |
| [04-客户端游戏流程运行时架构](04-PresentationLayerDesign/04-ClientGameFlowAndPhaseArchitecture.md) | 客户端顶层生命周期 | Root/Battle HFSM、Feature/Scope 与静态 SessionHost 替换、subsystem reset、失败后空态和唯一 owner 边界 |

### 05 通用模块

| 文档 | 定位 | 说明 |
|------|------|------|
| [01-事件系统](05-CommonModules/01-EventSystem.md) | 事件分发 | 稳定 ID、快照与 `once` 重入、监听异常隔离、全局池归还边界；独立接入见 [Core 同步事件契约](../../Unity/Packages/com.abilitykit.core/Documentation~/Eventing.md) |
| [02-对象池](05-CommonModules/02-ObjectPool.md) | 对象复用 | 归还路由与代次限制、锁外回调、批量清理提交边界、作用域关闭与旧池引用；独立接入见 [Core 包池化契约](../../Unity/Packages/com.abilitykit.core/Documentation~/Pooling.md) |
| [03-定时器框架](05-CommonModules/03-TimerFramework.md) | 时间调度 | 宿主时间源、可选 Host 装配、到期补触发、回调重入与失败移除；独立接入见 [Timer 使用指南](../../Unity/Packages/com.abilitykit.timer/Documentation~/Usage.md) |
| [04-配置系统](05-CommonModules/04-ConfigurationSystem.md) | 配置链路 | ConfigDatabase 的准备、写入与通知边界、表引用和版本语义；独立接入见 [Ability 包使用指南](../../Unity/Packages/com.abilitykit.ability/Documentation~/ConfigDatabase.md) |
| [05-Flow 流程引擎](05-CommonModules/05-FlowEngine.md) | 流程编排 | 通用流程树而非 Battle Flow；Runner/Session/Pool、Context、组合节点、唤醒/pump、HFSM 边界；2026-08-17 扩至 236 项契约测试并修复 8 个缺陷（provider 池固化/重入/ParallelAll 遗忘失败等） |
| [06-HFSM 分层状态机](05-CommonModules/06-HFSMStateMachine.md) | 状态机 | 稳定状态机语义与项目状态图分层，转移/exit-time/pending、Shooter/MOBA 消费、Graph 工具和核心契约缺口 |
| [07-MOBA CodeGen 与 Luban 生产链](05-CommonModules/07-CodeGenAndLubanProductionPipeline.md) | 项目生成与发布供应链 | MOBA manifest / Contracts 与包根 DLL 的证据边界，现行 Production → staging → PublicationPlan → 两端与生成代码，发布恢复及局部验证 |
| [08-ActionTimeline 数据协议与播放边界](05-CommonModules/08-ActionTimelineDataAndPlayback.md) | 时间线数据协议 | 分层导出、严格加载与项目执行的交接；DTO 与最小播放器见 [ActionSchema 使用指南](../../Unity/Packages/com.abilitykit.actionschema/Documentation~/README.md) |
| [09-Excel 与 ScriptableObject 编辑器同步](05-CommonModules/09-ExcelScriptableObjectSync.md) | Editor 数据同步 | 三方合并、工作簿保存与 baseline 刷新的边界；日常同步与失败处理见 [Excel Sync 使用指南](../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md) |
| [10-HotReload Entitas 系统热替换](05-CommonModules/10-HotReloadRuntime.md) | Runtime 与宿主边界 | 候选提交、世界实例隔离、服务与静态状态所有权、显式/自动释放；独立接入见 [HotReload 使用指南](../../Unity/Packages/com.abilitykit.hotreload/Documentation~/Usage.md) |
| [11-Dataflow 同步处理链](05-CommonModules/11-DataflowPipeline.md) | 通用执行与领域交接 | 顶层执行快照、部分输出、Processor 所有权、Damage Context 交接；独立接入见 [Dataflow 使用指南](../../Unity/Packages/com.abilitykit.dataflow/Documentation~/Usage.md) |

### 06 ECS 架构

| 文档 | 定位 | 说明 |
|------|------|------|
| [01-ECS 核心概念](06-ECSArchitecture/01-ECSCoreConcepts.md) | 轻量 ECS canonical | EntityWorld/句柄/组件/层级/事件模型，Invalid、实体级 Has、初始容量、child id、装箱、单线程与双镜像限制 |
| [02-Entitas 实现](06-ECSArchitecture/02-EntitasImplementation.md) | 可选 Entitas 适配 | contexts/systems 生命周期、模块与 installer 排序、Reactive 顺序、MOBA generated contexts、初始化失败回收和第三方兼容边界 |
| [03-查询与遍历源码深潜](06-ECSArchitecture/03-QueryAndIteration.md) | 自研查询实现深潜 | T1 候选、index-only snapshot、版本/实时组件读取、同槽重建、Count/Any 成本、分配和非并发边界 |
| [04-Svelto 实现](06-ECSArchitecture/04-SveltoImplementation.md) | 可选 Svelto 适配 | World.DI 整组注册与替换、`entitiesForTesting` 查询入口风险、submission/释放、Shooter 消费与适配层证据缺口 |
| [05-查询与遍历总览](06-ECSArchitecture/05-QueryAndTraversal.md) | 跨实现选型 canonical | 轻量 ECS、Entitas、Svelto 的并列选择，稳定业务排序、结构修改、分配测量、所有权和 E0-E5 对比 |

### 07 网络同步

| 文档 | 定位 | 说明 |
|------|------|------|
| [Network SDK 组装、生命周期与 Transport 边界](../../Unity/Packages/com.abilitykit.network.sdk/README.md) | 包内 canonical | Builder factory 互斥与 owned connection、transport 延迟创建、Tick/Dispose、dispatcher、池化 payload、失败矩阵及 TCP/InMemory/LiteNet/WebSocket 证据分层 |
| [00-网络同步能力地图](07-NetworkSynchronization/00-SynchronizationCapabilityMap.md) | 能力地图 | 模板、Room Profile 与客户端 controller 分层；核心十包消费路径、两条同步链独立恢复语义、局部验证与后续适配范围 |
| [01-帧同步机制](07-NetworkSynchronization/01-FrameSync.md) | Canonical 设计 | 输入帧、Host/Relay、Q32.32 FrameTime 与 rollback provider；MOBA `BattleWorldWithFrameSync`、默认 smoke 路线及“帧时钟确定不等于全战斗确定”的边界 |
| [02-状态同步](07-NetworkSynchronization/02-StateSync.md) | Canonical 设计 | 元信息/实体状态双轨、快照缓存与路由生命周期、hash/diff、PredictionCoordinator 重演顺序及 store 清理缺口 |
| [03-回滚预测](07-NetworkSynchronization/03-RollbackPrediction.md) | Canonical 设计 | Provider 稳定顺序、池化捕获/恢复、非事务 Import、三层预测实现、FrameTime 恢复与 E0-E5 证据 |
| [03.1-预测与表现重整](07-NetworkSynchronization/03.1-PredictionReconciliationDesign.md) | Canonical 设计 | 逻辑校正到 View/插值/Cue 的项目桥接契约，区分底座实现、接入要求、目标设计与验收证据 |
| [03.2-帧同步与状态同步预测回滚方案](07-NetworkSynchronization/03.2-FrameStatePredictionRollback.md) | 实施设计与现状审计 | 帧末状态恢复与权威基线覆盖的区别、预测资格、MOBA Entitas/Context 真实边界、StateSync 局部重演和验收顺序 |
| [MOBA 状态同步客户端逻辑世界与预测和解](09-ImplementationExamples/MOBA/52-MobaStateSyncClientWorldReconciliation.md) | 实施设计与现状审阅 | 权威导入、候选主循环、会话生命周期、预测与结算分流、多次权威交付回放及逐 Tick 验收；区分已实现与待确认 |
| [04-回放系统](07-NetworkSynchronization/04-ReplaySystem.md) | Canonical 设计 | Record/FrameRecord/akrec 三层职责、v4 writer/v1-v4 reader、RecordIdHash、Smoke artifact 与 CI 分层 |
| [05-会话协调](07-NetworkSynchronization/05-SessionCoordination.md) | Canonical 设计 | 阶段化 commit、Profile/Room 能力绑定、双连接唯一订阅、断线离线保留和跨 Grain/store 非事务边界；第 4 节回链 Coordinator 现行使用契约 |
| [06-FrameRecord 编码与 Smoke 证据链](07-NetworkSynchronization/06-FrameRecordCodecAndSmokeEvidence.md) | Canonical 设计 | codec 身份、StateHash schema、v1-v4 兼容、RecordIdHash、Smoke 回读与 E3/E4/E5 分层 |
| [07-多人联网 SDK 接入指南](07-NetworkSynchronization/07-MultiplayerSdkIntegrationGuide.md) | 接入指南 | 协议与身份来源、Room/Battle 双连接与订阅 owner、代际鉴权、输入/下行方式、双同步链恢复、失败清理及 E0–E5 验证边界 |
| [08-多人联网模块演进计划](07-NetworkSynchronization/08-NetworkOptimizationPlan.md) | 演进计划 | 当前架构裁决、同步能力/可靠事件 P0、预测清理/确定性/非 TCP P1、测试矩阵与压缩历史摘要 |
| [11-协议目录与流量可观测性](07-NetworkSynchronization/11-ProtocolCatalogAndTrafficObservability.md) | Canonical 设计 | 目录与 Wire Schema 分工、编辑器/编译器交接、生成物与运行时诊断；第 2.1 节回链 Protocol Editor 使用入口和冻结迁移 |

### 08 玩法模块

| 文档 | 定位 | 说明 |
|------|------|------|
| [00-玩法能力地图](08-GameplayModules/00-GameplayCapabilityMap.md) | 玩法地图 | Triggering、Ability、Combat、Record 的能力总览，以及稳定原语、项目应用层和示例策略的下沉判定 |
| [01-技能系统架构](08-GameplayModules/01-SkillSystemArchitecture.md) | MOBA 应用层参考 | Pipeline/Trigger/Effect/Combat 原语与 MOBA 施法编排边界；阶段对象复用、cleanup 异常处理、Shutdown 非中断语义及分层证据 |
| [02-触发器系统](08-GameplayModules/02-TriggeringSystem.md) | 触发器架构 | 分发、作用域与可选扁平动作调度的交接；接入见 [Triggering 包用法](../../Unity/Packages/com.abilitykit.triggering/Documentation~/Overview.md#七分发与作用域)和 [ActionScheduling 包用法](../../Unity/Packages/com.abilitykit.triggering.actionscheduling/README.md) |
| [03-触发器编辑器生产链设计](08-GameplayModules/03-TriggerEditorAuthoringDesign.md) | 编辑器生产链 | 已确认 Authoring/Source/Runtime 三层模型、Source JSON 双向反写与冲突检测、Local/Global/Payload/Context 值引用、模板引用展开，以及不兼容 Legacy JSON 的新链路 |
| [03-Buff 系统](08-GameplayModules/03-BuffSystem.md) | MOBA 应用层参考 | 公共 Effect/Continuous/Trigger/Attribute/Tag 原语与 MOBA Buff 编排；候选构建补偿、提交后不回滚和逐项恢复边界 |
| [04-投射物系统](08-GameplayModules/04-ProjectileSystem.md) | 投射物运行时 | 命中回调与部分写入、通知交接、正常移除与静默清理、服务级快照和局部截面的边界 |
| [05-属性系统](08-GameplayModules/05-AttributeSystem.md) | 属性与修饰器 | 运行时 ID 与项目稳定键、修饰器组合和缓存失效、静默投影与权威状态归属 |
| [06-伤害计算](08-GameplayModules/06-DamageCalculation.md) | 伤害管线 | 通用 Damage 的输入绑定、阶段中断与结果读取；计算输出不等于项目结算，MOBA Fixed64 证据单列 |
| [07-Targeting 系统](08-GameplayModules/07-TargetingSystem.md) | 目标查询 | 查询目录装配、排序与融合 Top-K、去重代表、租约和项目索引/目标有效性责任 |
| [08-Pipeline 与 Ability Runtime](08-GameplayModules/08-PipelineAndAbilityRuntime.md) | 通用执行与宿主边界 | 阶段顺序、Registry 归属、回调失败与清理；接入见 [Pipeline 包使用指南](../../Unity/Packages/com.abilitykit.pipeline/Documentation~/Usage.md)，本轮 .NET 44 项通过 |
| [09-EntityManager 与 SkillLibrary 索引基础设施](08-GameplayModules/09-EntityAndSkillIndexing.md) | 战斗索引 | 显式/派生回填、部分提交、键等价与旧 bucket；2026-11-27 Entity suite `3/3` 仅 DTO，两份指南示例和限制探针另计 |
| [10-Motion Pipeline 与约束求解](08-GameplayModules/10-MotionPipeline.md) | 移动组合内核 | 来源归属、事件提交点、碰撞覆盖与局部恢复；2026-11-27 直属 .NET `72/72`，Unity、MOBA 与双同步链未复跑 |
| [11-Continuous 框架接口设计](08-GameplayModules/11-ContinuousFrameworkDesign.md) | 持续对象与宿主边界 | 注册补偿、终止与注销、批量清理及项目资源归属；独立接入见 [Continuous 使用指南](../../Unity/Packages/com.abilitykit.continuous/Documentation~/Usage.md) |
| [12-GameplayTags 层级语义与工程边界](08-GameplayModules/12-GameplayTagsHierarchyAndEngineeringBoundaries.md) | 跨包设计 | 标签目录、Ability Owner 状态与项目边界；接入见 [GameplayTags 使用指南](../../Unity/Packages/com.abilitykit.gameplaytags/Documentation~/Usage.md)和 [Ability 标签服务契约](../../Unity/Packages/com.abilitykit.ability/Documentation~/GameplayTagService.md) |

### 09 示例与验收

| 文档 | 定位 | 说明 |
|------|------|------|
| [01-Console Demo 解析](09-ImplementationExamples/01-ConsoleDemoAnalysis.md) | 纯 .NET 示例与验收 | HostRuntime 创建世界，BattleFlow/FeatureHost 组织项目生命周期，输入经 HostNetworkInputSink 和正式 SubmitFrameInput request/response 进入世界，并由测试复用 bootstrapper |
| [Tiny 战斗 Starter 接入基线](09-ImplementationExamples/TinyStarterImplementation.md) | 最小联机示例分析 | 独立规则、客户端与服务端装配分工，State、Frame、Hybrid 的权威与恢复边界，以及可选 Turn |
| [02-ET Demo 解析](09-ImplementationExamples/02-ET%20Demo%20Analysis.md) | ET 接入参考 | ET Scene/Component 生命周期、MOBA driver、WorldFactory、输入与 FrameSnapshotData 表现适配；当前是 E0-E2 接入样例，未发现独立 E3-E5 |
| [03-MOBA Demo 解析](09-ImplementationExamples/03-MOBA%20Demo%20Analysis.md) | 项目级组合总览 | Blueprint/Bootstrap、Entitas、玩法应用层、通用 SnapshotPipeline 加项目 registry、预测回滚和多宿主复用；示例策略不等于框架默认应用层 |
| [03.1-MOBA 专题总览](09-ImplementationExamples/MOBA/00-Overview.md) | MOBA 导航 | MOBA 示例拆分阅读入口 |
| [03.2-MOBA 世界启动与运行时装配](09-ImplementationExamples/MOBA/01-WorldAndBootstrap.md) | 世界装配 | World/Blueprint/Bootstrap/HostRuntime 装配、Strict validation 启动事务、预测模块和 Session teardown 项目边界 |
| [03.3-MOBA 输入、技能、配置与实体索引](09-ImplementationExamples/MOBA/02-InputSkillConfigEntity.md) | 输入与配置 | 输入批次、命令 Handler、技能准备、配置门面、Actor 身份和 Summon 失败补偿的分域所有权 |
| [03.4-MOBA Buff、Projectile 与 Damage 管线](09-ImplementationExamples/MOBA/03-BuffProjectileDamage.md) | 战斗管线 | Buff 恢复 retain、Projectile/Summon exactly-once 清理、Skill child capability 与 Damage 计算/落地分层 |
| [03.5-MOBA 快照、表现层与预测回滚](09-ImplementationExamples/MOBA/04-SnapshotPresentationPrediction.md) | 同步表现 | generated manifest/reflection fallback、成功后 frame guard、buffer 同帧 drain、Router/Dispatcher/Pipeline 与项目 Session 所有权 |
| [MOBA 示例分层审查与优化方向](09-ImplementationExamples/MOBA/53-MobaRuntimePresentationBoundaries.md) | 跨包审计与演进提案 | [第 8 节：战斗世界到画面的实现审阅](09-ImplementationExamples/MOBA/53-MobaRuntimePresentationBoundaries.md#8-表现层投影实现图解2026-12-21源码核校)：双链来源、Actor 字段归属、模型与动画、VFX、HUD、结算和恢复核对。第 9–19 节记录历次实现与验证边界 |
| [03.6-MOBA 技能执行深潜](09-ImplementationExamples/MOBA/05-SkillExecutionDeepDive.md) | 技能执行 | 权威输入、cast policy/runner、正常结束与 ForceTerminate/Clear、child capability 和 root trace exactly-once |
| [03.7-MOBA 配置、实体索引与生成深潜](09-ImplementationExamples/MOBA/06-ConfigEntitySpawnDeepDive.md) | 生成链路 | 配置 strict/reload、Actor 非事务外部副作用、Summon spawn transaction、多维索引与 Pre/PostExecute 调和 |
| [03.8-MOBA Buff 命令执行与生命周期收敛深潜](09-ImplementationExamples/MOBA/07-BuffLifecycleDeepDive.md) | Buff 执行深潜 | Immediate 队列、预算/重入、生命周期结束、事务性 parent retain 恢复及尚未重建的行为绑定 |
| [03.9-MOBA Projectile 与 Damage 深潜](09-ImplementationExamples/MOBA/08-ProjectileDamageDeepDive.md) | Projectile 深潜 | Shoot/Launch、双身份/source、Unlink/Clear retain 兜底释放、Trigger/Effect、Damage/HP/事件快照 |
| [03.10-MOBA Trace、Context 与 Effect 执行深潜](09-ImplementationExamples/MOBA/09-TraceContextEffectDeepDive.md) | Trace 与上下文 | canonical provenance 字段归一、Effect 节点推进、Action 成对生命周期、跨帧 ownership、结构校验与采样诊断 |
| [03.11-MOBA Trigger、Validation 与 Presentation Cue 深潜](09-ImplementationExamples/MOBA/10-TriggerValidationPresentationDeepDive.md) | Trigger 与表现 | Trigger gateway、owner-bound gate、BootstrapStrict 配置阻断、StageTrigger、runtime validation 和 PresentationCue |
| [03.12-MOBA PlanActions DSL 与 Continuous Runtime 深潜](09-ImplementationExamples/MOBA/11-PlanActionsAndContinuousRuntimeDeepDive.md) | DSL 与持续运行时 | ActionSchema/module、GiveDamage 属性来源、SpawnArea 事务、ContinuousRuntimeView 与 context boundary |
| [03.13-MOBA DI 与 System/Service 协作深潜](09-ImplementationExamples/MOBA/12-DIAndSystemServiceCollaborationDeepDive.md) | DI 协作 | 公共 World DI/System 原语与 MOBA namespace scan、service graph、system order 的项目所有权边界及失败证据 |
| [03.14-MOBA 持续行为能力组合设计](09-ImplementationExamples/MOBA/13-ContinuousCapabilityCompositionDesign.md) | 持续行为组合 | stack/periodic/cue/tag/modifier 组合，Buff/Projectile/Summon parent retain、恢复回滚与清理边界 |
| [03.15-MOBA 英雄技能正式实现设计](09-ImplementationExamples/MOBA/14-HeroSkillFormalDesign.md) | 英雄技能设计 | 六英雄配置组合、package 权威资源、墨子强化近战、妲己形状碰撞、嬴政 Area 严格校验与应用层边界 |
| [03.16-MOBA 联机会话与协议契约](09-ImplementationExamples/MOBA/15-OnlineSessionAndProtocolContract.md) | 联机会话 | `moba`/`battle` 身份正规化、唯一 FrameSync 模板、staged commit、断线宽限、完整 Room push、full recovery/可靠 ACK 与项目级 teardown |
| [03.17-MOBA 领域连续运行时与临时实体生命周期](09-ImplementationExamples/MOBA/16-DomainContinuousRuntimeAndTemporaryEntityLifecycle.md) | 领域运行时 | Motion source/motion.hit 与 Summon owner、trace、retain、post-spawn transaction、Clear 兜底清理 |
| [03.18-MOBA 主动、被动、Buff、Projectile 与 AOE 触发效果设计](09-ImplementationExamples/MOBA/17-ActivePassiveBuffProjectileAoeTriggerEffects.md) | 触发效果链路 | direct/owner-bound、canonical provenance、领域 retain/事务、Damage 属性来源和 exactly-once 关闭 |
| [03.19-MOBA 技能 Flow 与 Pipeline 配置设计](09-ImplementationExamples/MOBA/18-SkillFlowPipelineConfigDesign.md) | 技能 Flow 配置 | 26 个 Skill/Flow、Phase 使用矩阵、package 权威配置、Strict validation 和通用 Pipeline/MOBA schema 边界 |
| [03.20-MOBA Runtime 战斗逻辑层深潜](09-ImplementationExamples/MOBA/19-MobaRuntimeLogicLayerDeepDive.md) | 战斗逻辑层设计 | 输入输出、System/Service、DI 生命周期、测试分层，以及 runtime 作为项目应用组合而非框架默认层 |
| `local/Docs/AbilityKit战斗逻辑层设计草稿.md` | 实战指南（与 19 号互补） | 框架能力组合全景图、6 种扩展模式（0 代码到 50 行代码）、11 个实战反模式 + 修复路径、7 步上手流程 + 接入里程碑 |
| [03.22-Console Demo Bootstrap 与 FeatureHost 装配链路深潜](09-ImplementationExamples/MOBA/20-ConsoleDemoBootstrapAndFeatureDeepDive.md) | Console Demo 装配 | Bootstrap/FeatureHost、共享双连接 StateSync、真实墙钟网络 Tick、自动输入、两套 replay 与现存 attach/view/Hybrid 债务 |
| [03.23-MOBA 技能能力缺口矩阵](09-ImplementationExamples/MOBA/21-SkillCapabilityGapMatrix.md) | 能力评估 | 六条机制轴 × 61 条技能形态的判定表；经三轮回源码重验：B 类 10 条是"能力+构建+编辑器+往返+单测全齐、仅生产内容为零"的流程问题，C 类初扫 8 条重验后真正保留 4 条——短板在契约层(回滚/重连)，不在机制层；含"召唤物不进快照"的裁定(销毁预测+重执行，前提是 ActorIdAllocator 需进回滚) |
| [03.24-MOBA 英雄技能制作成熟度评估](09-ImplementationExamples/MOBA/23-MobaSkillAuthoringMaturityAssessment.md) | 流程成熟度与文档治理 | 截至 2026-10-30 的阶段性评估；区分机制存在、作者化发布、生产内容与英雄端到端证据，并给出按权威来源分层维护需求文档的规则 |
| [03.25-MOBA 特效表现模板管理优化方向](09-ImplementationExamples/MOBA/26-MobaVfxPresentationTemplateManagement.md) | 特效配置体系 | 缩放来源、挂载/跟随、偏移空间、父缩放和渲染排序的职责拆分，以及分批演进与验收契约 |
| [03.26-MOBA 英雄技能接入基线](09-ImplementationExamples/MOBA/27-MobaHeroSkillIntegrationBaseline.md) | 通用英雄接入基线 | HFSM、Modifier 参数、短期 SkillPipeline、Trigger、逻辑/表现双通道 Action、ActionEditor、模型动作、特效模板、Payload 契约、发布顺序与 P0-P5 验收；含烬映射与新英雄登记模板 |
| [03.27-MOBA Jhin hero skill contract](09-ImplementationExamples/MOBA/28-JhinHeroSkillContract.md) | Jhin-specific contract | Jhin skill IDs, HFSM parameters 10/11/12, attack/reload/R boundaries, short Q/W/E pipelines, dual-channel actions, model/VFX/Payload rules and acceptance order |
| [03.28-MOBA 后续英雄瞄准与指示器基线评估](09-ImplementationExamples/MOBA/29-MobaUpcomingHeroAimIndicatorReadiness.md) | 七英雄需求矩阵与点击基础准入 | Jinx、Veigar、Gragas、Karthus、Lux、Jhin、Annie 的目标交互形态初筛；现有 HUD/模板能力、缺口和“需求矩阵→代表闭环→按证据扩配置”的推荐顺序 |
| [03.29-MOBA 后续英雄技能瞄准与指示器需求矩阵](09-ImplementationExamples/MOBA/30-MobaHeroAimInteractionMatrix.md) | 逐技能输入/瞄准契约草案 | 七名资源英雄的被动及 Q/W/E/R 按钮、输入生命周期、预览几何、执行几何、特殊边界和待版本核准项；用于代表闭环与配置字段评审 |
| [七英雄一比一机制对照](../../plans/MobaSevenHeroOneToOneMechanicComparison.md) | 版本化机制与实现差距对照 | Riot Data Dragon 16.22.1 官方参数、每英雄逐技能差距、仓库能力证据和验收边界 |
| [七英雄复刻进度账](../../plans/MobaSevenHeroReplicationProgress.md) | 实施状态台账 | Jinx、Veigar、Gragas、Karthus、Lux、Jhin、Annie 的设计/实现证据、当前阶段和完成定义 |
| [七英雄当前模块支撑度审计](../../plans/MobaSevenHeroImplementationCapabilityAudit.md) | 模块能力与缺口 | HUD 指示器/输入、护盾、召唤物及 Area/Projectile/回滚链路的代码证据、七英雄映射和准入门槛 |
| [七英雄底层能力实施路线图](../../plans/MobaSevenHeroFoundationImplementationRoadmap.md) | 底层建设顺序 | 从输入/几何、事件归因、持续机制、护盾、召唤物回滚与行为、表现到代表切片和英雄内容的依赖顺序及验收门槛 |
| [03.30-MOBA Battle Scenario 技能闭环验收流程](09-ImplementationExamples/MOBA/31-MobaBattleScenarioSkillAcceptanceWorkflow.md) | 场景驱动验收与回放协作 | Battle Scenario 权威断言、Unity HUD/表现闭环、录像索引、回放验证、烬 E/W 首批模板及金克丝推进顺序 |
| [03.31-MOBA Battle Scenario 编辑器工作区方向](../../plans/BattleScenarioEditorWorkspaceDirection.md) | 平台边界与落地路线 | 通用平台/项目扩展职责、作者资产→TestScenario→artifact 契约链、环境作者体验、状态驱动输入扩展、Editor/Web 分阶段交付与验收门槛 |
| [03.32-MOBA 七英雄一比一复刻进度账](../../plans/MobaSevenHeroReplicationProgress.md) | 七英雄统一实施状态 | 汇总 Jhin、Jinx、Veigar、Gragas、Karthus、Lux、Annie 的文档、实现证据、下一阶段和统一完成定义 |
| [维迦技能实现方案](../../plans/VeigarSkillImplementationPlan.md) | 英雄机制设计 | 被动成长、Q 穿透、W 延迟区域、E 环形边界、R 锁定弹体及验收 |
| [古拉加斯技能实现方案](../../plans/GragasSkillImplementationPlan.md) | 英雄机制设计 | 被动恢复、Q 可重施酒桶、W 强化普攻、E 冲刺碰撞、R 击退及验收 |
| [卡尔萨斯技能实现方案](../../plans/KarthusSkillImplementationPlan.md) | 英雄机制设计 | 死亡施法状态、Q 孤立判定、W 墙体、E Toggle 光环、R 全图引导及验收 |
| [拉克丝技能实现方案](../../plans/LuxSkillImplementationPlan.md) | 英雄机制设计 | 被动标记、Q 穿透控制、W 往返护盾、E 可重施区域、R 方向激光及验收 |
| [安妮技能实现方案](../../plans/AnnieSkillImplementationPlan.md) | 英雄机制设计 | 被动控制、Q/W 命中、E 护盾反伤、R 提伯斯召唤/持续行为及验收 |
| [03.33-MOBA Summon behavior activation foundation](09-ImplementationExamples/MOBA/38-MobaSummonBehaviorActivationFoundation.md) | Summon and Brain lifecycle | Creation-frame behavior binding, ordered first BrainTick, nested root-owner policy, deferred capacity replacement, rollback/presentation boundaries, and focused smoke evidence |
| [03.34-MOBA Shield absorb payload and rollback foundation](09-ImplementationExamples/MOBA/39-MobaShieldAbsorbPayloadRollbackFoundation.md) | Shield damage lifecycle | Committed absorb amount through DamageResult, AfterApply payload access, and shield rollback replay evidence |
| [03.35-MOBA Brain normal-attack candidate foundation](09-ImplementationExamples/MOBA/40-MobaBrainNormalAttackCandidateFoundation.md) | Summon Brain skill selection | Optional SkillType filter for ready-skill selection, enabling behavior trees to isolate configured normal attacks without changing default candidate selection |
| [03.36-MOBA 英雄特例收敛方案](09-ImplementationExamples/MOBA/41-MobaHeroSpecialCaseConvergenceProposal.md) | 通用机制治理 | Cast、Counter、HFSM 和 Brain 的英雄专属分支收敛范围与确认边界 |
| [03.37-MOBA 英雄特例收敛结果](09-ImplementationExamples/MOBA/42-MobaHeroSpecialCaseConvergenceResults.md) | 实施与验收 | 已批准方案的迁移结果及当次遗留阻断 |
| [03.38-MOBA 显式效果目标存在查询](09-ImplementationExamples/MOBA/43-MobaExplicitTriggerQueryScopeProposal.md) | Trigger Scope 与无状态查询 | 通用查询谓词、孙尚香 Global/Callable 迁移、正式发布及专项验收；旧 Authoring 样例失败单独记录 |
| [03.39-MOBA 性能分析与汇总规范](09-ImplementationExamples/MOBA/54-MobaPerformanceAnalysis.md) | 性能分析 | Console 分阶段计时与分配、复跑矩阵、丢样校验、热点台账和跨轮对照 |
| [04-Shooter Demo 与 Orleans Smoke](09-ImplementationExamples/04-Shooter%20Demo%20与%20Orleans%20Smoke.md) | 网络闭环与分层证据 | 说明服务端缺省 `state-sync-authority`；Starter 场景另有显式配置。区分本地模拟玩家、真实 Room 成员与分层验收证据 |
| [04.1-Shooter 专题总览](09-ImplementationExamples/Shooter/00-Overview.md) | Shooter 导航 | 项目级综合参考入口，区分模板/Profile/controller、可复用机制与 Shooter 应用编排；默认两名 Room 成员 ready，证据按 E0-E5 阅读 |
| [04.2-Shooter Runtime、Svelto 装配与恢复边界](09-ImplementationExamples/Shooter/01-RuntimeSveltoSimulation.md) | Shooter 运行时 | Blueprint/WorldModule、窄 RuntimePort、float Tick、结构提交、容量与 packed 恢复，以及 runtime 不拥有客户端表现/网络生命周期 |
| [04.3-Shooter Snapshot、Hash 与同步模型](09-ImplementationExamples/Shooter/02-SnapshotHashSync.md) | Shooter 同步 | packed/pure-state/hash、会话协商、full/delta 投影删除、缺失 Player 组件恢复与完整世界 hash 边界 |
| [04.4-Shooter Gateway、Orleans 与 Smoke 验收](09-ImplementationExamples/Shooter/03-GatewayOrleansSmoke.md) | Shooter 服务端 | staged loading 即时 commit、2 人全员 ready、严格输入、默认 StateSync/BattleWorld、模板发送节奏与 Smoke E3-E5 分层 |
| [04.5-Shooter 客户端同步策略](09-ImplementationExamples/Shooter/04-ClientSyncStrategies.md) | 客户端同步 | `NetworkSyncSessionBuilder` 协商、profile/controller 映射、预测/插值/Hybrid、可靠事件 checkpoint 与统一恢复协调 |
| [04.6-Shooter 服务端适配与 Smoke 证据深潜](09-ImplementationExamples/Shooter/05-ServerFlowAndSmokeDeepDive.md) | 服务端流程 | 默认 StateSync packed/30 帧 full、2 人开战、稳定身份、Room commit/离线清理、严格输入、AOI 24/30 与单双进程证据 |
| [04.7-Shooter 纯状态预算与兴趣范围深潜](09-ImplementationExamples/Shooter/06-PureStateBudgetAndInterest.md) | 状态预算 | Baseline/Active 双预算、AOI 稳定前缀与轮转窗口、Enter/Stay/Leave、observer state、量化和重同步边界 |
| [04.8-Shooter Smoke 验证用例深潜](09-ImplementationExamples/Shooter/07-SmokeValidationCases.md) | Smoke 验证 | staged loading、单/多进程拓扑、packed/恢复/终局断言与 runner/script/CI 分层；默认单进程仅一账号，双本地玩家不能证明两名 Room 成员 |
| [04.9-Shooter 网络模块深潜](09-ImplementationExamples/Shooter/08-NetworkModulesDeepDive.md) | 网络模块 | Room/battle 双连接、唯一 push 消费、墙钟 Tick、checkpoint flush、主线程 Drain 和释放所有权 |
| [04.10-Shooter Svelto 性能模式深潜](09-ImplementationExamples/Shooter/09-SveltoPerformanceModeDeepDive.md) | 性能模式 | struct/batch 优化、实际分配边界、ScenarioRunner、预算诊断及 performance smoke/full gate 分层 |
| [04.11-Shooter 表现会话与视图管线深潜](09-ImplementationExamples/Shooter/10-PresentationSessionAndViewDeepDive.md) | 表现会话 | SnapshotStream pooled ownership、full/delta Projection、GameObject/DOTS Binder，以及静态/PlayMode/remote 三条宿主路线的释放差异 |
| [04.12-Shooter 插值、混合预测与诊断深潜](09-ImplementationExamples/Shooter/11-InterpolationAndPredictionDeepDive.md) | 插值与预测 | profile/controller 映射、本地主控 pose 重演、远端插值、Hybrid 路由、float 时间线与恢复诊断 |
| [04.13-Shooter 逻辑层流程与单机/多人模式](09-ImplementationExamples/Shooter/12-LogicLayerFlowSingleAndMultiplayer.md) | 逻辑层流程 | 单机/客户端预测/服务端权威共享 runtime，三类停止 owner、双连接、表现与恢复组合及 remote teardown 缺口 |
| [04.14-Shooter 战斗玩法内核深潜](09-ImplementationExamples/Shooter/13-BattleGameplayKernelDeepDive.md) | 战斗内核 | 显式 step order、float 玩法、空间索引分配边界、Bot 统一输入及局部 replay/hash 证据 |
| [04.15-Shooter 多进程故障矩阵与收敛证据](09-ImplementationExamples/Shooter/14-MultiprocessFaultMatrixAndConvergenceEvidence.md) | 故障矩阵 | 历史 E4 artifact、五类双连接故障、45 秒恢复与 1 分钟 Room 宽限关系、收敛/进程清理及 gate 触发矩阵 |
| [04.16-Shooter 千单位状态同步与渲染优化](09-ImplementationExamples/Shooter/15-ThousandEntitySynchronizationAndRenderingOptimization.md) | 千单位性能 | AOI 变化抑制、零分配 codec/Mapper/Projection、GPU stable slot 与局部上传、端到端指标、2K allocation/headless 门禁和证据边界 |

### 10 工程质量与测试

| 文档 | 定位 | 说明 |
|------|------|------|
| [01-正式测试流程、单元测试与冒烟测试](10-EngineeringQuality/01-TestingWorkflow.md) | 测试设计 canonical | 测试分层、验收证据与配置/runner/编排三层；日常命令和接入见[测试门禁与批量回归规范](../AbilityKit测试门禁与批量回归规范.md) |
| [02-AI 训练数据契约与 JSONL 校验](10-EngineeringQuality/02-AiTrainingDataContract.md) | AI 数据契约 | run/episode/step JSONL、Reader 的跨行/数组/有限值校验边界、Python dataset/BC/metadata 与局部 E3 |
| [03-MOBA 与 Shooter 示例工业化流程](10-EngineeringQuality/03-MobaShooterIndustrializationFlow.md) | 示例工业化 | 高接入度参考应用层、MOBA 默认 FrameSync/双连接/恢复/ACK、Shooter 默认 StateSync 与两人 Smoke 风险，以及 gate catalog/workflow 实际接线差异 |
| [04-公司级采用与模块治理规范](10-EngineeringQuality/04-CompanyAdoptionAndModuleGovernance.md) | 采用治理 | 资产/成熟度/证据分层、实际命令与 artifact 准入记录、候选发布工具边界及应用编排不上移规则 |
| [05-跨模块性能与热路径治理](10-EngineeringQuality/05-CrossModulePerformanceAndHotPathGovernance.md) | 性能治理 | workload、测量、基线、预算，Runtime measurement-only 与 Shooter ThresholdFailure 阻断分离及环境字段边界 |
| [06-Beta 稳定化与发布检查清单](10-EngineeringQuality/06-BetaStabilizationAndReleaseChecklist.md) | 发布门禁 | `tools/publish` cohort/audit/candidate/local-tag 能力；批次以当前 manifest 为准；旧 reset 风险及发布证据缺口 |
| [07-Analysis Artifact 与运行证据](10-EngineeringQuality/07-AnalysisArtifactAndRuntimeEvidence.md) | 分析产物契约 | `abilitykit-analysis.v1`、section 投影、严格 codec 与宽松 Gateway 展示消费者、样例漂移和统一 validator 缺口 |
| [08-AI 模型产物运行时策略](10-EngineeringQuality/08-AiModelArtifactRuntimePolicy.md) | 模型发布策略 | dataset/model/metadata、来源校验边界、每次推理数组分配、动作安全、跨语言 fixture 与 AI E5 缺口 |
| [09-帧同步与状态同步审计记录（2026-08-03）](10-EngineeringQuality/09-FrameSyncStateSyncAuditRecord-20260803.md) | 历史审计 | 保留 2026-08-03 阶段审计与 2026-08-16 复核：multiprocess 已拆 host/client 场景进程但双客户端仍同进程，gate 描述与 workflow 接线落后；当前契约仍以同步、测试与发布 canonical 为准 |
| [Ability Explain 快速接入](../../Unity/Packages/com.abilitykit.ability.explain/README.md) | Editor 可解释化入口 | 最小接入、八类扩展、Forest/Diff/Relation/Details 和已知实现边界 |
| [Ability Explain 设计](../../Unity/Packages/com.abilitykit.ability.explain/Document/AbilityExplainDesign.md) | 包内 canonical | Registry 仲裁、Presenter 生命周期、Discovery、Diff/Relation 真实语义、失败矩阵与 E0-E1 证据 |
| [Ability Explain Mock Sample](../../Unity/Packages/com.abilitykit.ability.explain/Samples~/MockIntegration/MockIntegration.md) | Editor Sample | 六类主扩展、Timeline Details 演示、操作入口和非生产边界 |
| Ability TestKit（历史） | 已移除的包内设计 | 旧文档与工具已随包移除（`7bc752a23`），不再作为当前测试入口 |
| [Analyzer 设计](../../Unity/Packages/com.abilitykit.analyzer/Document/Analyzer静态约束分析模块开发设计文档.md) | 包内 canonical | Runtime、Unity Build Checker、Roslyn 三运行面，配置 fail-open、构建阻断和 DLL 同步责任 |
| [BaseEditor 设计](../../Unity/Packages/com.abilitykit.base.editor/Document/BaseEditor基础编辑器工具模块开发设计文档.md) | 包内 canonical | 可插拔窗口、Builder 断链、Pool Monitor、Action 预览和 legacy GameplayTag 所有权 |
| [ActionEditorImpl 设计](../../Unity/Packages/com.abilitykit.actioneditor.impl/Document/ActionEditorImpl动作编辑器运行实现模块开发设计文档.md) | 包内 canonical | Authoring 类型、logic 导出、DTO、基础播放器与 MOBA 执行链分工 |

> 帧同步与状态同步的阶段性材料已归档为 [09-FrameSyncStateSyncAuditRecord-20260803.md](10-EngineeringQuality/09-FrameSyncStateSyncAuditRecord-20260803.md)。它只保留历史审计和复核记录，不替代稳定的 FrameSync、Session、FrameRecord、Smoke 或 Analysis Artifact canonical。

### 11 文档工程计划

| 文档 | 定位 | 说明 |
|------|------|------|
| [文档体系与维护规范](10-EngineeringQuality/20-DocumentationSystemStandard.md) | 文档制度 canonical | 设计与使用文档分工、模板、核校状态、维护责任、迁移与验收 |
| [01-文档治理路线图](11-DocumentationCompletionPlan.md) | 实施路线与历史记录 | 文档覆盖范围、源码验证重点、专题优先级；本轮按先规范入口、再逐包核校推进 |
| [首轮结构盘点与批次清单](../../plans/2026-11-24-DocumentationSystemInventory.md) | 日期化结构盘点 | 已跟踪文档与包入口、文档目录并存、后续逐包核校范围；不作为内容正确性的证明 |
| [02-飞书离线导出与同步指南](FeishuOfflineExportGuide.md) | 文档发布工具 | `Docs/design` 发布输入、Preview 本地产物、Board `630/630` 离线审计、增量阻断/替代页、权限和恢复；远端能力只按日期化探针声明 |

### 12 服务端架构

| 文档 | 定位 | 说明 |
|------|------|------|
| [00-服务端能力地图](12-ServerArchitecture/00-ServerCapabilityMap.md) | 服务端地图 | `battle`/`moba` 身份边界、MOBA FrameSync 与 Shooter StateSync 默认、断线保留、遗弃清理和 E0-E5 责任分层 |
| [01-Orleans 运行时与部署设计](12-ServerArchitecture/01-OrleansRuntimeAndDeployment.md) | 运行时部署 | Host/Gateway 装配、角色/profile、内存 store fallback、activation 清理 timer，以及 placement/外部存储/跨资源事务尚未闭环 |
| [02-Gateway、Room 与 Battle 主链路设计](12-ServerArchitecture/02-GatewayRoomBattleFlow.md) | 主链路设计 | staged commit、RoomType 正规化、离线 owner 迁移、1 分钟遗弃回收、Battle/FrameSync Destroy 与部分失败边界 |
| [03-Web 后台：Admin Console 技术选型与职责边界](12-ServerArchitecture/03-WebAdminConsoleDesign.md) | 开发验收控制面 | Vite/Vue 聚合门面、HTTP catalog 与 Grain 身份分层、Shooter StateSync 默认、兼容直启；当前无管理员鉴权、真实排流或浏览器 E2E |

### 13 FrameworkCore

| 文档 | 定位 | 说明 |
|------|------|------|
| [01-碰撞系统设计](13-FrameworkCore/01-CollisionSystemDesign.md) | 碰撞查询基础设施 | 能力探测、遍历与等距取舍、Grid 过滤前截断、碰撞体更新与释放归属；Dynamic Tree 未接入 |
| [Behavior 行为执行模块](../../Unity/Packages/com.abilitykit.behavior/Document/Behavior行为执行模块开发设计文档.md) | 包内使用指南 | 帧级输出、唯一驱动、Manager 与直接 Phase 清理；2026-11-27 隔离生命周期 `3/3` |
| [02-行为树集成设计](13-FrameworkCore/02-BehaviorTreeIntegrationDesign.md) | 跨模块集成（已归档） | BTCore 时代集成决策记录；现行行为树架构见 07，BTCore 已随 P4 退役删除 |
| [03-Trace 生命周期与导出协议](13-FrameworkCore/03-TraceLifecycleAndExportProtocol.md) | 可观测生命周期 | 通用弱约束树、scope/retain/release、MOBA runtime ownership、领域结构校验、导出协议与寄宿式 E3 证据 |
| [04-Context 流程实体、快照与 Trace 桥接](13-FrameworkCore/04-ContextFlowSnapshotAndTraceBridge.md) | 上下文传递 | 通用 Context/Flow/Snapshot 与 MOBA combat context 分层、canonical provenance 桥接、identity/ownership 边界 |
| [05-确定性网格导航](13-FrameworkCore/05-DeterministicGridNavigation.md) | 整数网格导航内核 | 网格与工作区归属、夹取和投影、弹堆预算、路径简化与移动执行边界 |
| [06-Shooter RVO 与 Jobs 加速](13-FrameworkCore/06-ShooterRvoAndJobsAcceleration.md) | Shooter 项目避障 | Managed RVO 语义基线、Jobs 仅邻居收集、同步回退、Native 生命周期、速度同步、Runtime E3/E5 与 Jobs/性能证据缺口 |
| [07-行为树包设计](13-FrameworkCore/07-BehaviorTreePackageDesign.md) | 自研行为树包 | 运行栈、快照和调试观察边界；2026-11-27 Runtime 单步 `171/171`，Unity 未运行；[包内观察指南](../../Unity/Packages/com.abilitykit.behaviortree/Documentation~/BehaviorTree-P3-Observation.md) |
| [08-HFSM 确定性内核与渐进迁移](13-FrameworkCore/08-HfsmDeterministicRuntimeEvolution.md) | HFSM canonical 演进 | 自研 Definition/Runtime、定点 Tick、层级语义、快照协议、UnityHFSM 兼容边界与分阶段迁移路线 |
| [09-编辑器平台收敛与统一入口设计](13-FrameworkCore/09-EditorPlatformConvergence.md) | 编辑器工具规范 + 演进计划 | Editor Platform 边界、Hub 入口盘点、正式／项目／诊断／临时工具准入、写入安全与兼容迁移 |
| [10-通用计算加速后端与 Unity Jobs 扩展框架](13-FrameworkCore/10-ComputeAccelerationBackends.md) | 跨运行时计算加速 | 纯 C# kernel/显式后端链、Unity 原生缓冲与 Job DAG、Burst AOT 边界、校验回退、motion/dataflow 迁移方式和性能准入 |

---

## 5. 源码入口索引

| 能力域 | Unity 源码入口 | .NET 构建入口 | 服务端入口 |
|--------|----------------|---------------|------------|
| Core | `Unity/Packages/com.abilitykit.core/Runtime` | `src/AbilityKit.Core` | - |
| World DI | `Unity/Packages/com.abilitykit.world.di/Runtime` | `src/AbilityKit.World.DI` | - |
| Host | `Unity/Packages/com.abilitykit.host/Runtime` | `src/AbilityKit.Host` | - |
| Host Extension | `Unity/Packages/com.abilitykit.host.extension/Runtime` | `src/AbilityKit.Host.Extension` | 客户端帧包适配与输入 single-flight 队列；不拥有 Room 或 battle 连接生命周期 |
| Coordinator | `Unity/Packages/com.abilitykit.coordinator/Runtime` | package-linked build entry | 当前仅配置、契约、DTO 与 codec；旧 SessionCoordinator、Local/Remote/Hybrid adapter 和 remote transport 实现不在当前 Package |
| Network Room | `Unity/Packages/com.abilitykit.network.room/Runtime` | package-linked build entry | `RoomGatewaySessionFlow` 提供阶段化控制面；`MultiplayerRoomSession` 已用于 Host/Console 线性流程；Room 能力 binding 对接同步 session，但两者都不拥有玩法算法 |
| Shooter Client Network | `Unity/Packages/com.abilitykit.demo.shooter.view.runtime/Runtime/Client` | `src/AbilityKit.Demo.Shooter.Runtime.Tests` | E2 双连接业务链：Room 控制连接与独立 battle transport；push 经 receive-thread enqueue 后由主线程 Drain，E3 契约测试与 E4/E5 另行分层 |
| FrameSync | `Unity/Packages/com.abilitykit.world.framesync/Runtime` | `src/AbilityKit.World.FrameSync` | `Server/Orleans/src/AbilityKit.Orleans.Contracts/FrameSync` |
| Snapshot | `Unity/Packages/com.abilitykit.world.snapshot/Runtime` | `src/AbilityKit.World.Snapshot` | `Server/Orleans/src/AbilityKit.Orleans.Contracts/Battle` |
| StateSync | `Unity/Packages/com.abilitykit.world.statesync/Runtime` | `src/AbilityKit.World.StateSync` | Gateway state sync handlers |
| Triggering | `Unity/Packages/com.abilitykit.triggering/Runtime` | `src/AbilityKit.Triggering` | - |
| Pipeline | `Unity/Packages/com.abilitykit.pipeline/Runtime` | package-linked build entry | Demo skill runner composes phases |
| Dataflow | `Unity/Packages/com.abilitykit.dataflow/Runtime` | `src/AbilityKit.Dataflow`、`src/AbilityKit.Dataflow.Tests` | DamageCalculationPipeline 与同源 Samples 为 E1；D4 重跑 Dataflow `20/20`、Damage `5/5` 及两篇完整示例，仅 Runtime 局部 E3，Damage 限制另列，不外推 Unity/Smoke/E5 |
| Ability | `Unity/Packages/com.abilitykit.ability/Runtime` | `src/AbilityKit.Ability` | Demo battle host loads runtime assemblies |
| Behavior | `Unity/Packages/com.abilitykit.behavior/Runtime` | `src/AbilityKit.Behavior` | Manager 反向注册序 Tick、当前项自终止同步清理、`Dispose` 关停；跨项回调重入与异常收尾不受隔离。跨包边界见 [Continuous 与 Behavior](08-GameplayModules/11-ContinuousFrameworkDesign.md#72-与-behavior-包的协作) |
| GameplayTags | `Unity/Packages/com.abilitykit.gameplaytags/Runtime` | `src/AbilityKit.GameplayTags`、`src/AbilityKit.GameplayTags.Tests` | 2026-11-27 Core 单步 231 项、Ability 服务聚焦 2 项通过；未复验既有 MOBA 消费证据或 Unity 装配 |
| HotReload | `Unity/Packages/com.abilitykit.hotreload/Runtime` | `src/AbilityKit.HotReload`、`src/AbilityKit.HotReload.Tests` | MOBA Editor 加载 HotUpdate DLL；Runtime 专项契约测试 `13/13` |
| Targeting | `Unity/Packages/com.abilitykit.combat.targeting/Runtime` | `src/AbilityKit.Combat.Targeting`、`src/AbilityKit.Combat.Targeting.Tests` | [包指南](../../Unity/Packages/com.abilitykit.combat.targeting/Documentation~/Usage.md)维护装配、排序与租约；2026-11-27 .NET 79 项通过，仅局部 E3，未复跑示例、Unity 或项目效果链 |
| Entity / Skill Indexing | `Unity/Packages/com.abilitykit.combat.entitymanager/Runtime`、`Unity/Packages/com.abilitykit.combat.skilllibrary/Runtime` | `src/AbilityKit.Combat.EntityManager`、`src/AbilityKit.Combat.SkillLibrary` | EntityManager 由 MOBA/Samples 消费；SkillLibrary 有包内与 Samples 示例，暂无专属 suite/正式业务接入；[索引设计](08-GameplayModules/09-EntityAndSkillIndexing.md)记录本批验证 |
| Motion | `Unity/Packages/com.abilitykit.combat.motion/Runtime` | `src/AbilityKit.Combat.Motion` | MOBA motion component, init system and PlanActions |
| Flow | `Unity/Packages/com.abilitykit.flow/Runtime` | `src/AbilityKit.Flow` | Samples.Logic、Unity package samples 与 Starter host |
| Svelto ECS | `Unity/Packages/com.abilitykit.world.svelto/Runtime`、`Unity/Packages/com.abilitykit.demo.shooter.runtime/Runtime/Worlds/Svelto` | `src/AbilityKit.World.Svelto`、`src/AbilityKit.Demo.Shooter.Runtime.Tests` | Shooter entity layout、structural batch、snapshot/hash 与恢复测试 |
| Client Game Flow Runtime | `Unity/Packages/com.abilitykit.game.view.runtime/Runtime/Flow` 与 MOBA App Flow | `src/AbilityKit.Game.View.Runtime.Tests` | Client phase feature binding、HFSM adapter、异步协调与 battle scope tests |
| HFSM | `Unity/Packages/com.abilitykit.hfsm/Runtime` | `src/AbilityKit.HFSM.Core`、`Unity/AbilityKit.HFSM.Tests.csproj` | Shooter Bot AI、MOBA View Flow 与 Unity Action/Graph tests |
| MOBA CodeGen / Luban | `Unity/Packages/com.abilitykit.demo.moba.codegen`、MOBA Runtime `LubanBinaryGen` | `Unity/Packages/com.abilitykit.demo.moba.codegen/DotNet~/AbilityKit.Demo.Moba.CodeGen`、`LubanConfig/Moba/export_pipeline.py` | 项目专用 manifest 与生产表分别生成；Luban 发布 JSON、二进制和代码到 Unity 与 Console |
| Ability Explain | `Unity/Packages/com.abilitykit.ability.explain/Editor`、`Samples~/MockIntegration` | Unity Editor-only; no standalone .NET mirror | E0-E1；Mock Sample 可交互，未确认生产消费者、专项测试或门禁 |
| Ability TestKit | `Unity/Packages/com.abilitykit.ability.testkit/Editor/UnitTest` | Unity Editor test helper; no standalone .NET mirror | Moba TriggerRunnerSmokeTests 提供 E3 局部消费者，不是完整集成环境 |
| Analyzer | `Unity/Packages/com.abilitykit.analyzer/Runtime`、`Editor`、`DotNet~`、根目录插件 DLL | `src/AbilityKit.Demo.Moba.Core` 通过 AdditionalFiles 消费 | Unity 构建前置阻断与 Roslyn 诊断并存；配置 fail-open、跨平台日志和 DLL 同步仍待治理 |
| BaseEditor | `Unity/Packages/com.abilitykit.base.editor/Editor` | Unity Editor-only; no standalone .NET mirror | PlugableWindow 与 Pool Monitor 可用；Builder、Action Preview 和 legacy GameplayTag 仍有实现/所有权缺口 |
| ActionTimeline | `Unity/Packages/com.abilitykit.actioneditor.impl/Runtime`、third-party ActionEditor exporter、`com.abilitykit.actionschema/Runtime`、MOBA timeline runtime | `src/AbilityKit.ActionSchema` | ActionEditorImpl 负责 authoring；导出、DTO、基础 Player 和 MOBA Handler 分属相邻包，执行覆盖为局部 E2 |
| Excel / ScriptableObject Sync | `Unity/Packages/com.abilitykit.excel-sync/Editor` | Unity Editor-only; no standalone .NET mirror | Editor authoring tool, not a server/runtime loader |
| Combat | `Unity/Packages/com.abilitykit.combat.*` | `src/AbilityKit.Combat.*` | Demo battle logic host |
| Record | `Unity/Packages/com.abilitykit.record/Runtime` | `src/AbilityKit.Record` | Smoke/replay tools |
| Network SDK | `Unity/Packages/com.abilitykit.network.sdk/Runtime` | `src/AbilityKit.Network.Sdk.Tests` | Room/Battle/Moba/Shooter 有 E2 消费者，SDK 生命周期与请求契约有 E3 测试；生产入口主要使用 TCP |
| Network Transports | `Unity/Packages/com.abilitykit.network.runtime/Runtime/Network/Runtime/Transports`、`Unity/Packages/com.abilitykit.network.transport.*/Runtime` | `src/AbilityKit.Network.Transport.*` | TCP 是 E2/E4 主链；InMemory/LiteNet/WebSocket 为 E0 实现 + E3 局部回环，不代表生产默认、真实弱网或完整跨平台验证 |
| Orleans Contracts | - | - | `Server/Orleans/src/AbilityKit.Orleans.Contracts` |
| Orleans Gateway | - | - | `Server/Orleans/src/AbilityKit.Orleans.Gateway` |
| Orleans Grains | - | - | `Server/Orleans/src/AbilityKit.Orleans.Grains` |
| Orleans Hosting | - | - | `Server/Orleans/src/AbilityKit.Orleans.Hosting` |
| Orleans Admin Console | - | - | `Server/AdminConsole` |
| Orleans Smoke | - | - | `Server/Orleans/src/AbilityKit.Orleans.ShooterSmoke` |

---

## 6. 文档版本记录

| 日期 | 版本 | 内容范围 |
|------|------|----------|
| 2026-06-20 | 1.0 | 建立设计文档框架 |
| 2026-06-21 | 1.1 | 按功能模块组织目录结构 |
| 2026-06-23 | 2.0 | 形成能力中心文档体系，纳入源码入口和总览流程图 |
| 2026-06-23 | 2.1 | 工程质量与测试流程专题：单元测试、契约测试、DemoHarness、冒烟测试和稳定性收益 |
| 2026-06-23 | 2.2 | 序章专题：项目起因、技术选型和 Package 化方向 |
| 2026-07-03 | 2.3 | 快速开始、项目结构和 ECS 查询遍历源码深潜 |
| 2026-07-03 | 2.4 | 通用模块专题：事件系统、对象池、定时器框架、源码 API、生命周期、配置链路、状态机和 Mermaid 流程图 |
| 2026-07-03 | 2.5 | 文档治理：源码阅读路径、设计意图检查清单、流程图修复规范和验收标准 |
| 2026-07-03 | 2.6 | 逻辑世界与服务容器：World DI、世界生命周期、作用域播种、销毁顺序和逻辑世界目录流程图 |
| 2026-07-03 | 2.7 | 逻辑世界实体、组件、系统：EntityWorld、IEntityId、ComponentRegistry、组件索引、WorldSystemBase、阶段排序和自动安装流程 |
| 2026-07-03 | 2.8 | Host 运行时、Host 模块系统和 World 管理器：HostRuntime、Hook、Features、WorldHostBuilder、FrameSync/Time/AutoStart 模块与多世界生命周期 |
| 2026-07-03 | 2.9 | 表现层设计：IBattleViewEventSink、FrameSnapshotDispatcher、SnapshotPipeline、ViewEventAdapterLifecycle、BattleViewFeature、BattleViewBinder、Console 与 ET 接入流程 |
| 2026-07-03 | 2.10 | 帧同步机制：FrameIndex、PlayerInputCommand、IWorldInputSink、FrameSyncDriverModule、FramePacket、FramePacketNetAdapter、ServerFrameTimeModule、RemoteFrameAggregator 与 Orleans BattleFrameSyncGrain |
| 2026-07-03 | 2.11 | Console Demo：Program CLI、ConsoleBattleBootstrapper、BattleFlow/InMatchPhase、FeatureHost、ConsoleInputFeature、IWorldInputSink、SyncAdapter、ConsoleBattleView、自动测试与回放流程 |
| 2026-07-03 | 2.12 | ECS 核心概念：EntityWorld、IECWorld、IEntity、IEntityId、ComponentRegistry、EntityQuery、组件索引、父子层级、WorldEventBus 与 Entitas System 边界 |
| 2026-07-03 | 2.13 | 核心概念：World、Entity、Component、System/Feature、Frame/Input/Snapshot、Skill/Pipeline/Runtime、Trigger/Effect/Context、Session/Adapter 的源码边界 |
| 2026-07-03 | 2.14 | AbilityKit 框架定位：通用战斗工具集合、按需组合、纯 C# 逻辑复用、能力分层、工程目录、适用边界和行业方案差异 |
| 2026-07-03 | 2.15 | MOBA 持续行为能力组合：stack、periodic、cue、tag、modifier 与领域 runtime 的组合边界 |
| 2026-07-03 | 2.16 | 入门文档体系：能力地图组合、快速开始 Console CLI、启动阶段、项目结构源码引用关系、Demo/Server 目录边界和选型路径 |
| 2026-07-04 | 2.17 | 网络同步体系：同步能力地图、Record/FrameRecord/Console akrec 回放格式、SessionCoordinator、RemoteSyncAdapter、Gateway Flow、Room/Battle Grain、ExistingWorld 接入和端侧帧包适配 |
| 2026-07-04 | 2.18 | 示例体系：ET 宿主接入、MOBA 运行时装配、Shooter Unity/Gateway/Orleans/Smoke 端到端验收链路 |
| 2026-07-04 | 2.19 | 序章、测试流程与文档治理：源码证据链、测试项目清单、Shooter 验收矩阵、Smoke 结果字段和专题边界 |
| 2026-07-04 | 2.20 | Core 基础设施：StableStringIdRegistry、EventDispatcher snapshot 语义、PoolRegistry/PoolConfigCenter 配置仲裁、PoolConfigModule 与对象池预热裁剪细节 |
| 2026-07-04 | 2.21 | World DI、ECS System 与 MOBA Service 协作：WorldActivator 构造函数注入、WorldInject 成员注入、AutoSystemInstaller 构造约束与 Service + ECS System 组合开发模式 |
| 2026-07-04 | 2.22 | Pipeline、技能释放与 Triggering 主链路：AbilityPipelinePhaseRuntime、MOBA SkillTimelinePhase、SkillRulePlanPhase、MobaTriggerPlanExecutor 与 TriggerRunner 边界 |
| 2026-07-04 | 2.23 | CodeGen、Luban 与配置链路：ConfigDatabase 原子重载、Luban JSON/导出链路、Console cfg.Tables 加载、AutoPlanActionGenerator 注册边界与 TriggerPlan ActionSchema 启动门禁 |
| 2026-07-04 | 2.24 | MOBA 四英雄技能正式实现：廉颇、小乔、赵云、墨子的技能/被动需求映射、TriggerPlan、Buff、Projectile、Counter 与通用 predicate |
| 2026-07-04 | 2.25 | 服务端架构专题：Orleans 服务端运行面、能力地图、运行时部署、Gateway/Room/Battle 主链路与源码锚点 |
| 2026-07-04 | 2.26 | Web 后台专题：Admin Console 技术选型、页面职责、状态/API 边界、Gateway 静态托管和 /api/admin 运维诊断门面 |
| 2026-07-05 | 2.27 | 通用运行时补漏：Flow 流程引擎、HFSM 分层状态机、事件唤醒、阶段贡献、exit-time 转移、Unity Graph Asset 与导出链路 |
| 2026-07-05 | 2.28 | MOBA 联机会话与协议契约：Gateway room、EnterGame、BattleSessionFeature、RuntimePort、远程驱动世界与确认权威世界 |
| 2026-07-06 | 2.29 | MOBA 领域连续运行时与临时实体生命周期：Motion source、motion.hit、Summon owner/root-owner、容量策略、trace、despawn 与 gameplay trigger 绑定 |
| 2026-07-06 | 2.30 | Shooter 战斗玩法内核：一帧管线、敌人波次、projectile 命中、空间索引、Bot AI 与胜负状态 |
| 2026-07-06 | 2.31 | MOBA/Shooter 示例工业化流程：单元测试、Console/Orleans smoke、DSL/配置环境测试、trace/replay artifact 与 CI 分层门禁 |
| 2026-07-06 | 2.32 | 客户端游戏流程运行时架构：顶层 Root/Battle HFSM、状态 Feature Binding、异步 Flow/Task、Battle Scope、Feature Host 与内部 Module 分层 |
| 2026-07-06 | 2.33 | MOBA 主动、被动、Buff、Projectile 与 AOE 触发效果设计：触发源分类、direct/owner-bound 执行、StageTrigger、PlanAction 副作用和 source context 继承 |
| 2026-07-06 | 2.34 | MOBA 技能 Flow 与 Pipeline 配置设计：skills.json、skill_flows.json、Phase Type、Timeline、RulePlan、Sequence、WaitUntil、Pipeline 持续标签模板与废弃 Checks 治理 |
| 2026-07-14 | 2.35 | 全量薄文档审计与首批源码化补全：Buff 生命周期、Projectile/Damage、纯状态预算/AOI、Shooter Smoke；修正兴趣范围、命中转译、伤害职责、投影恢复与清理语义，并补录 AI 训练数据契约索引 |
| 2026-07-14 | 2.36 | 第二批源码化补全：重写 MOBA Buff/Projectile/Damage 总览与技能执行深潜，补齐输入阶段、准备、runner、冷却、trace/runtime 和结构化失败；重写 Shooter 客户端同步策略，修正 profile 控制器复用、packed Pipeline、pure-state baseline、插值与恢复边界 |
| 2026-07-14 | 2.37 | 第三批源码化补全：重写 MOBA 世界装配、配置实体生成与快照表现预测，补齐 Blueprint/容器/Bootstrap Flow、配置加载约束、生成与索引非事务边界、Emitter/Router、同名 Dispatcher、双路解码 Pipeline 与预测回滚职责 |
| 2026-07-14 | 2.38 | PPT 技术主张 canonical 补全：新增 Targeting、Pipeline/Ability Runtime、公司采用治理和跨模块性能治理；补充 Local/Remote/Hybrid adapter 成熟度与未完成边界 |
| 2026-07-14 | 2.39 | 第四批源码化补全：重写 Shooter 服务端适配与 Smoke 深潜，澄清 Battle runtime 和可选 FrameSync 路线，补齐玩家槽位/worldId、Room 启动非事务与 late join 补偿、packed/pure-state observer baseline、单双进程恢复、玩法终局、replay 与 cleanup 失败边界 |
| 2026-07-14 | 2.40 | 第五批源码化补全：拆分 Shooter 运行时装配与玩法内核职责，修正完整 Tick 管线和 Twin 五次穿透，补齐 Blueprint/WorldModule、结构提交、实体容量静默截断、packed full/delta 非事务恢复、终局返回值与 checkpoint 确定性证据 |
| 2026-07-15 | 2.41 | 第六批源码化补全：新增 CodeGen/Luban 生产链路专题，区分 Roslyn 与 runtime CodeGen，明确候选 JSON、package 权威源和 Console 副本，记录生成器构建阻断、注册调用缺口、Luban 失败传播和 CI 门禁现状 |
| 2026-07-15 | 2.42 | 第七批源码化补全：新增 EntityManager/SkillLibrary 索引基础设施与 Motion Pipeline 专题，修正自动索引、事务一致性、比较器传播、默认 suppression、结束重叠、事件时序、source 快照和池化所有权边界 |
| 2026-07-15 | 2.43 | 第八批源码化补全：新增 ActionTimeline 数据协议与 Excel-ScriptableObject 编辑器同步专题，区分 Triggering Schema、Luban 发布和 Editor authoring，补齐 clip identity/reset、三方冲突、baseline、批处理及测试成熟度边界 |
| 2026-07-15 | 2.44 | 第九批既有 canonical 周期复核：更新 Flow 同步执行、池化所有权、控制节点终态、资源/HFSM/线程边界；更新 Svelto DB 来源、DI 替换边界、Shooter 结构批处理、稳定 hash 与集成证据，并建立持续复核批次 |
| 2026-07-15 | 2.45 | 第十批既有 canonical 周期复核：更新 Entitas contexts/Systems/DI 生命周期、组合失败与释放缺口、自动安装和 Reactive 所有权、MOBA 生产接入；修正跨 ECS 查询的候选索引、低分配、实时状态、结构修改与确定性边界 |
| 2026-07-15 | 2.46 | 第十一批既有 canonical 周期复核：修正 Timer 参数、异常、分配、非正 period、周期 duration 与完成回调边界；补齐 HFSM 转移优先级、pending 覆盖、初始化失败、生产接入、Graph builder 缺口和测试成熟度 |
| 2026-07-15 | 2.47 | 第十二批既有 canonical 周期复核：纠正 Event 退订/Global API、snapshot/once 重入、异常与字符串释放缺陷；补齐 ObjectPool 锁内回调、失败非事务、manager 线程边界、旧 release handle、PooledObject 重复归还、配置固化及成熟度证据 |
| 2026-07-22 | 2.48 | 第十三批新增 canonical：MOBA Runtime 战斗逻辑层（职责边界、输入输出、System/Service 分工、DI、单元测试）、Console Demo Bootstrap 与 FeatureHost 链路深潜、Continuous 框架接口设计（IContinuous 五种运行时模型）；新增 03.20/03.21 专题 |
| 2026-07-22 | 2.49 | 第十四批新增 canonical：Continuous 框架接口设计（11-ContinuousFrameworkDesign.md）移入 08-GameplayModules 目录，完善 IContinuous/Manager/Policy/Binder 体系；新增 08.11 专题 |
| 2026-08-02 | 2.50 | P0-P1 canonical 专题补全：新增 Trace 生命周期、Analysis Artifact、FrameRecord/Smoke 证据、AI 模型产物、Context 快照桥接、确定性网格导航、Shooter RVO/Jobs 与 GameplayTags 工程边界；补齐 FrameworkCore 章节索引 |
| 2026-08-09 | 2.51 | 117 篇设计文档与源码能力面审计：建立 E0-E5 证据等级和 P0-P2 优化矩阵，补录多人 SDK 指南及 Dataflow、HotReload、Threading、Network SDK/transport 源码入口，记录工程质量重复编号治理决策 |
| 2026-08-09 | 2.52 | HotReload 包内 canonical 重写：补齐 MOBA Editor DLL 装载、Entry 发现、Apply/Swap 生命周期、overlay/static 所有权、非事务失败矩阵、线程与世界隔离风险、E1 证据状态和测试演进门槛 |
| 2026-08-09 | 2.53 | Dataflow 包内 canonical 重写：修正兼容类型回灌，补齐 Damage 异形 Context 协议、slot 字符串键、Abort/Failure 部分输出、Clone/Processor 并发所有权、E1 Samples 采用和专项测试缺口 |
| 2026-08-09 | 2.54 | Network SDK package canonical 重写：补齐 Builder/Client 所有权、延迟 transport、Tick/Dispose、dispatcher 与缓冲区边界；修正 InMemory/LiteNet/WebSocket 的测试、平台、服务端和生产采用证据 |
| 2026-08-09 | 2.55 | Batch D 文档基线：重写 Behavior、GameplayTags 包内设计与快速接入，补齐 Threading 限制和证据边界，完善 BehaviorTree/GameplayTags 跨模块 canonical 导航、源码入口与成熟度说明；实现、专项测试、性能预算和发布门禁缺口仍保留 |
| 2026-08-09 | 2.56 | Batch E1 Editor 可解释化与质量工具链文档基线：重写 Ability Explain README/Design/Mock Sample，以及 Ability TestKit、Analyzer、BaseEditor、ActionEditorImpl 包内 canonical；补齐静态注册、生命周期、失败矩阵、跨包消费者、测试入口和 E0-E5 边界，保留工程质量重复编号治理为后续 Batch E2 |
| 2026-08-09 | 2.57 | Batch E2 源码化复核与编号治理：将阶段性帧同步/状态同步计划归档为带日期审计记录；修订 FrameSync、Session、FrameRecord、测试流程、MOBA/Shooter 工业化、Beta 发布和 Analysis Artifact 七篇 canonical，并同步历史入口与 E0-E5/Smoke/CI 证据边界；未改源码、测试、脚本、CI 或 artifact |
| 2026-08-09 | 2.58 | Batch E3 StateSync/Prediction/Replay/Shooter 客户端源码化复核：修正元信息/实体状态双轨、hash/diff 与通用 replay/Reset 边界、FrameRecord v4 writer/v1-v4 reader、本地有限校正、Hybrid packed 双路、full snapshot/reconnect/reliable event 和 CI gate 分层；共修订 6 篇主体 canonical、总索引与治理路线图，仅修改 Markdown |
| 2026-08-09 | 2.59 | Batch E4 会话协调与 Shooter 双连接网络链复核：修正 coordinator 当前仅保留契约/配置/DTO、阶段化 Room flow、业务自有 adapter/data plane、独立 battle transport、输入与 push 线程边界，以及多进程 E3 契约/E4 artifact/E5 CI 触发分层；共修订 5 篇主体 canonical、总索引与治理路线图，仅修改 Markdown |
| 2026-08-15 | 2.60 | 设计文档正式化基线：补充文档类型、状态语言、单篇最小结构与元信息规则；明确战斗工具集不提供统一应用层的设计理由，建立框架原语、项目应用编排和 MOBA 示例策略的归属及能力下沉判定 |
| 2026-08-15 | 2.61 | 玩法模块正式化：修订 12 篇专题，逐篇区分公共契约、项目应用策略和 MOBA 参考；补 E0-E5 证据与已知限制，修正 Pipeline/EntityManager/Motion 测试现状及 Continuous 独立包和 DefaultContinuousManager 事实 |
| 2026-08-15 | 2.62 | 通用模块正式化：修订 CommonModules 全部 9 篇，统一框架机制/宿主接入/项目策略边界；修正 Event/ObjectPool/Flow/Config 测试与实现漂移，按现存 MOBA CodeGen 重写生成和 Luban 生产链，并补齐 ActionTimeline/Excel Sync 证据声明 |
| 2026-08-15 | 2.63 | 表现层与顶层示例正式化：修订 8 篇主体文档，明确通用路由、宿主生命周期、项目表现/同步策略和 Demo 验收的责任边界；校正 Console 正式网络输入链、MOBA SnapshotPipeline、Shooter E3/E4/E5 证据及 ET 成熟度声明 |
| 2026-08-15 | 2.64 | Orleans 服务端与 Shooter Smoke 正式化：修订 8 篇主体文档，校正 staged loading 即时 commit、持久化幂等/回滚、MOBA BattleWorldWithFrameSync、严格 Shooter 输入、模板优先 payload 与失败 world 清理；明确 WebSocket、内存存储 fallback、placement、Admin 安全/运维和 E0-E5 证据边界 |
| 2026-08-15 | 2.65 | 工程质量专题正式化：修订 `10-EngineeringQuality` 全部 9 篇，建立 gate 配置/执行/编排三层模型，校正未接线与失效 gate、StateSync 默认 smoke、informational/threshold 性能语义、AI/Analysis E3-E5 边界和 package 发布工具缺口；历史同步审计复核至 2026-08-15 |
| 2026-08-16 | 2.66 | 逻辑世界、基础 ECS、World DI 与 Host 生命周期正式化：修订 8 篇主体文档，补齐 World/Adapter/Host 分层、实体与组件已知限制、Entitas 可选边界、容器 transient/异常语义、Host/Module 所有权和 WorldManager 失败矩阵；记录 ECS/Entitas E2、World DI 31/31、Host 8/8 及 workflow 实际接线范围 |
| 2026-08-16 | 2.67 | Trace/Context 最新设计同步：修订 FrameworkCore Trace、Context 与 MOBA 深潜及导航，补 canonical provenance 字段状态/冲突策略、Effect/Action 真实生命周期、跨帧 retain/release、结构校验、Action 热路径指标和局部 E3 验证基线 |
| 2026-08-16 | 2.68 | ECS 适配与空间模拟基础设施正式化：修订 5 篇 ECS/查询与 3 篇碰撞/导航/RVO 文档；修正 ECS 句柄/容量、Entitas/Svelto 生命周期、查询 snapshot、Grid 截断/负坐标 key、导航半径/分配和 Jobs 加速边界，并记录 Collision 13/13、Navigation 5/5、Runtime RVO 12/12 及 workflow 实际接线 |
| 2026-08-16 | 2.69 | 网络同步体系正式化：修订 `07-NetworkSynchronization` 全部 10 篇，补同步 Profile/远端能力声明/可靠事件主干，修正 Gateway facade 消费、PredictionCoordinator 重演、Q32.32 FrameTime、快照路由和回滚事务边界；本轮 6 个聚焦工程共 192 项通过，E3/E4/E5 保持分层 |
| 2026-08-16 | 2.70 | Shooter 项目示例深潜正式化：修订剩余 11 篇 runtime/snapshot/client/AOI/network/performance/presentation/prediction/flow/gameplay/multiprocess 文档；修正 AOI 轮转、会话协商、可靠事件 checkpoint、双连接/表现所有权、float 与分配边界及 gate 触发矩阵，本轮五个聚焦工程共 515 项 E3 通过，历史 E4 日期保持不变 |
| 2026-08-16 | 2.71 | MOBA 应用组合前半闭环正式化：修订 World/Input/Buff/Projectile/Damage/Snapshot/Skill/Spawn/Trigger/Continuous 10 篇深潜；同步 retain/ForceTerminate/Clear/事务清理和 PlanAction 严格语义，记录主工程 279/305 的 SpawnArea 启动阻断、三个独立 .NET 工程 161/161 与 Unity ownership artifact 9/9 |
| 2026-08-16 | 2.72 | MOBA 应用组合后半闭环正式化：修订 DI/Continuous/六英雄/联机会话/临时实体/触发链/SkillFlow/Runtime/Console 9 篇；校正 package 权威资源、墨子第四击、Room 完整 push 与即时 commit、Session teardown、Summon 事务和共享双连接 StateSync，保持 279/305 与独立 161/161 证据分层 |
| 2026-08-16 | 2.73 | 跨域导航与 FrameworkCore 旧基线正式化：修订能力地图、QuickStart、项目结构、玩法地图、Continuous、MOBA 总览/Trace、Behavior/Trace/Context 共 10 篇；校正六英雄、Console 279/305、Behavior 反向注册序与 Q32.32 计时、Continuous 注册补偿及 Context 5/5，历史 Unity artifact 与当次测试继续分层 |
| 2026-08-16 | 2.74 | 顶层定位与核心玩法旧基线正式化：修订序章、演示导航、框架定位、核心概念及 Skill/Triggering/Buff/Projectile/Attribute/Damage 共 10 篇；补齐应用层不下沉判定、提交与恢复边界、AttributeId 稳定范围和通用 float/MOBA Fixed64 双伤害链，本轮 7 个聚焦工程共 37/37，MOBA 279/305 与历史 Unity 9/9 继续分层 |
| 2026-08-16 | 2.75 | 玩法基础设施、同步历史与文档发布工具复核：修订 Targeting、Pipeline/Ability、Entity/Skill 索引、Motion、GameplayTags、同步历史审计和飞书指南 7 篇正文，加总索引与路线图共 9 篇；修正固定步长、事件清理、索引测试强度、标签序列化、多进程拓扑和远端证据边界，本轮 6 个聚焦工程共 87/87，Mermaid/Board `630/630`，Unity 未重跑且 MOBA 主工程保持 279/305 分层 |
| 2026-08-16 | 2.76 | 工程质量与发布证据复核：修订 Testing、AI 数据/模型、MOBA/Shooter 工业化、采用、性能、Beta、Analysis 8 篇正文，加总索引与路线图共 10 篇；校正 28 gate/15 实际调用、MOBA multiprocess 恢复语义、JSONL/模型校验边界、Runtime/Shooter 性能差异及 8 包 candidate 发布工具，本轮 Python 6/6、AI C# 7/7、Diagnostics 3/3、Benchmark 24/24，gate 静态检查 166/168 并保留两个 CodeGen 缺失路径，Unity/MOBA Smoke 未重跑 |
| 2026-08-16 | 2.77 | 服务端 Room 生命周期与同步默认复核：修订 ServerArchitecture 4 篇、Session、MOBA 联机、Shooter 服务端/多进程共 8 篇正文，加总索引与路线图共 10 篇；校正 `battle`/`moba` 身份、MOBA 唯一 FrameSync、Shooter 默认 StateSync/2 人/30 帧 full、断线非 Leave 和 1 分钟遗弃清理，本轮 Gateway 162/162、Grains 232/232、Shooter Harness 33/33、`vue-tsc --noEmit` 通过，Mermaid/Board `631/631`、链接/围栏 0，真实 Smoke/浏览器未运行 |
| 2026-08-16 | 2.78 | 同步能力与 MOBA/Shooter Smoke 证据复核：修订同步地图、FrameSync、多人接入、测试流程、Shooter 顶层/总览/Gateway/Smoke 和示例工业化共 9 篇正文，加总索引与路线图共 11 篇；拆分 template/Profile/controller，确认 MOBA 默认 FrameSync 且 `moba-smoke` 有 workflow、Shooter 默认 StateSync/2 人/30 帧 full，并记录默认单进程仅一账号、双本地玩家不能替代 Room 成员的 E4 风险；本轮 Network SDK `96/96`、Network Room `36/36`，Mermaid/Board、链接/围栏与限定 diff 检查通过，真实 MOBA/Shooter Smoke、浏览器和 Unity 未运行 |
| 2026-08-16 | 2.79 | 客户端同步与恢复证据闭环：修订 StateSync、Rollback/Reconciliation、Replay/FrameRecord、Session 与 Shooter 客户端/多进程共 10 篇正文，加总索引和路线图共 12 篇；补同帧多命令重演 P0、StateSlots 浅复制、压缩标志断层、FrameRecord v1-v4 实现与 v3/v4 测试边界，记录 recovery coordinator/router/runtime 的 Shooter/MOBA 采用矩阵、Shooter 默认与 `Unspecified` 分离、handle teardown 缺口及 E4 artifact/E5 workflow 分层；StateSync `12/12`、FrameSync `18/18`、Network SDK `96/96`、Record `23/23`、Shooter 聚焦 `22/22` 通过，Shooter 全量 `481/490` 并保留 9 项旧预期漂移，真实 Smoke/Unity 未运行且不新增 E4 |
| 2026-08-16 | 2.80 | 表现投影与客户端宿主生命周期复核：修订表现层 4 篇、Shooter 4 篇与 MOBA Snapshot 共 9 篇正文，加总索引和路线图共 11 篇；补 Snapshot routing 空 Dispose/回调重入/非事务构建、adapter/Binder ownership、GameObject/DOTS/Headless 证据边界、静态宿主失败后空态、Shooter full/delta 投影与三条宿主 teardown 差异，并纠正 MOBA emitter 成功后门禁、buffer 同帧 drain 和 generated manifest 优先级；Snapshot `7/7`、Shooter projection/runner `66/66`，历史 `489/489` 与当前 `481/490` 分层，真实 Smoke、浏览器和 Unity 未运行且不新增 E4 |
| 2026-08-16 | 2.81 | 通用运行时生命周期与重入边界复核：修订 Event、ObjectPool、Timer、Flow、HFSM、HostRuntime、HostModules、WorldManager 与 ServiceContainer 共 9 篇正文，加总索引和路线图共 11 篇；补单监听者 once 重入、池回调部分提交、scheduler 延迟清理、Flow Stop/Dispose、HFSM 结构恢复、Hook live-list、模块非事务装配、World 返回 ID 入表及 DI 初始化失败所有权，并确认 null 事件 ID 不接管载荷；Core `79/79`、Flow `2/2`、Host `8/8`、World DI `31/31`，HFSM Core 与 Timer 构建通过，Timer 保留 52 个既有警告；Unity 未运行，不新增 E4 |
| 2026-08-16 | 2.82 | 可组合战斗执行基础设施的生命周期与确定性复核：修订玩法能力地图、Targeting、Pipeline/Ability、Entity/Skill 索引、Motion、Continuous、GameplayTags 与 Behavior Tree 共 8 篇正文，加总索引和路线图共 10 篇；补 Builder 值复制与池所有权、阶段/索引/运动/序列化的部分提交矩阵、live view 与重入边界、标签代际缺口、Continuous 清理语义，以及 Behavior Manager 与直接 Phase 的不同终止责任；Targeting `67/67`、Pipeline `3/3`、Ability `4/4`、EntityManager `3/3`、Motion `8/8`、Continuous `2/2`、GameplayTags `2/2`、BTCore `3/3`、Behavior lifecycle `2/2`，SkillLibrary 构建 0 错误；Unity 未运行，不新增 E4 |
| 2026-08-17 | 2.83 | 配置创作到运行时发布链复核：修订 ConfigDatabase、MOBA 输入/配置/实体、配置实体生成、MOBA SkillFlow、Triggering、MOBA CodeGen/Luban、ActionTimeline 与 Excel Sync 共 8 篇正文；补全量/增量提交与表身份、双 ConfigReloadBus/同步通知异常、SkillFlow 缓存失效与 Timeline Q32.32/顺序、TriggerPlan 派生索引与注册 handle、CodeGen 失效 gate、Luban 退出码/staging、Excel baseline/批处理非事务和 E0-E5 证据边界；未运行 Unity、浏览器或真实 Smoke，不新增 E4 |
| 2026-08-17 | 2.84 | 示例宿主与统一装配边界复核：修订 Console、ET、MOBA、Shooter 顶层示例，MOBA 总览、World/Bootstrap、Console 深潜与示例工业化共 8 篇正文；补公共 launch/Profile/Catalog/Bootstrap 与 package-owned scene/root 分层、Local/Multiplayer 双 intent、Starter 加载失败、Root/会话/World teardown、Editor 迁移生成器、拓扑与 headless 证据边界；Console/ET 保持独立组合根，当前未提交 Composition 只记 E0，本批未运行 Unity、浏览器或真实 Smoke，不新增 E4 |
| 2026-08-17 | 2.85 | StateSync 预测历史与快照所有权修复：通用 Coordinator 支持同帧命令批次并按原 Frame 重演，保留空输入帧；store Record/Get 隔离、引用槽位显式克隆、覆盖失败事务化，Reset/Dispose 清理完整时间线；删除分裂式旧预测接口并补齐帧级预测事件，StateSync `20/20` 通过，不外推为 Host/表现/跨端 E4 |
| 2026-08-17 | 2.86 | HotReload 运行时所有权与失败收敛：Apply 按候选 Install/Initialize、旧版本 Uninstall/TearDown、最终提交分阶段执行；world 状态改为实例弱键，补显式与 world TearDown 自动释放、跨 world 单飞与重入拒绝门禁；删除无效 Static Attribute 与未消费 proxy helper，新增 HotReload 专项测试 `13/13`，Editor/Unity/程序集卸载仍保持 E1/未验证边界 |
| 2026-08-17 | 2.87 | Dataflow 与 Damage 运行时语义收敛：修复末阶段 Abort、保留中止/失败部分输出与失败阶段身份，执行期采用 Processor 快照，批量追加与 Builder 改为原子校验/结构快照；Context 使用 `(name,type)` 槽位键并统一 Clear/Reset，Composite 恢复兼容回灌；移除越界通用领域槽位与 Damage Processor 共享 `_result`，新增 Dataflow `20/20`、Damage `5/5` 契约测试；仅证明 Runtime 局部 E3，Unity/Smoke/性能与集合并发仍未验证 |
| 2026-08-19 | 2.88 | Shooter 千单位性能专题：记录 AOI 未变化抑制与周期刷新、插值/输入背压、codec/Mapper/Projection 稳态零分配、GPU stable slot/局部上传、端到端指标、2K allocation gate、历史 AOI 扇出结果和真实双客户端 GPU E4 缺口 |
| 2026-09-07 | 2.89 | 编辑器平台收敛与统一入口设计：新增 `13-FrameworkCore/09-EditorPlatformConvergence.md`，按源码核校 Editor Platform 的采纳地图（BT/HFSM/Ability 部分接入、Pipeline/BattleFlow/Protocol/Trace 未接）、七个关注点共享/域内边界、重复实现证据、Hub 统一入口与五阶段收敛顺序；纠正包内 canonical 把 Pipeline 误列为 Platform 消费者；仅改 Markdown |
| 2026-09-07 | 2.90 | 编辑器平台收敛收尾：判定运行时调试骨架不下沉（四 debugger 机制/快照各异、无稳定契约，按能力下沉五条否决），更新 `09-EditorPlatformConvergence.md` §三/§6.2（v1.2）；同步落地删除 pipeline 死代码 `EditorPipelineTraceRecorder`（未使用单例，保留 `EditorPipelineRunTrace`） |
| 2026-09-14 | 2.92 | 示例工程阶段 3.3 落地与两个搬迁遗留缺陷修复：新增 `com.abilitykit.samples/Editor/SampleLearningRenderer.cs`（学习契约 / 自查点 / 源码走读三段 IMGUI 呈现）；修复 ①`SampleLearningContract` 未建模 `audience`/`prerequisites`/`outcomes`/`pitfalls` 导致 37/37 数据被静默丢弃（实测由 0/37 → 37/37）②`codeWalkthrough.sourceFile` 39 个唯一路径中 30 个因搬迁失效（88 处引用），致 Web 宿主代码块静默为空（实测 98/98 步恢复可解析）；同步 `05-SampleCatalogUnityHosts.md` 增 §十实施状态（v2.4）；`tools/unity-host-probe` 补 7 处 Unity 类型桩 | 新增 `01-OverviewAndGettingStarted/05-SampleCatalogUnityHosts.md`（演进计划，未实施；同日 v1.0→v2.0 重写并改名）：调研确认示例体系已是"契约/内容/宿主"三层且已有 CLI+Web 两个宿主，Unity 宿主缺失（`SampleHostKind` 六种形态无 Unity，`ISampleEnvironment` 全仓零消费者）；结论改为把 `Samples.Abstractions`（27 文件 1715 行、零依赖）与 `Samples.Logic`（162 文件 22607 行、37 条示例）搬进 `Unity/Packages` 并补 Unity 宿主，**作废** v1.0 的 `com.abilitykit.demo.minimal` 新包方案（会造第四套并行体系）；实测 7 类移植阻塞（STJ 5 处 / nullable 162 文件 0 指令 / 隐式 using ~13 / File 4 处 / Console 8 处 / 死 xunit 引用 / 24 包闭包）；保留 `world.di` 补 `IWorldTickDriver`+`DefaultWorld` 为独立可选项（附录 A）；仅改 Markdown |
| 2026-09-10 | 2.92 | `05-SampleCatalogUnityHosts.md` v2.1：包名前缀决策落定为 `com.abilitykit.samples.*`（非 `demo.samples.*`，理由是这些包是示例体系本身而非具体示例）；核实该命名跳出 `neverReleased.prefixes` 豁免区，被 `tools/publish/audit-versions.js` 的 `isFramework()` 判为框架包，故新增 §6.4 记录三条硬约束（须 cohort 0.1.0 / 24 个依赖须逐一按被引包声明版本 0.1.0 / 不得带 BOM）；并记录实际发布须等 23 个未发布依赖先上 OpenUPM 的张力（该张力**只影响发布，不阻塞实施**——24 个依赖包在仓库内全部已存在）；仅改 Markdown |
| 2026-09-10 | 2.93 | `05-SampleCatalogUnityHosts.md` v2.2：收敛为**只新增一个包 `com.abilitykit.samples`**（契约层与内容层合并，不拆两个包）。依据：已核实 `Samples.Abstractions.csproj` 的全部消费者仅 `src/AbilityKit.Samples` 与 `Samples.Logic` 两个，无任何框架包依赖，为假想消费者多维护一个包不划算；包结构定为 `Runtime/`（纯逻辑，`noEngineReferences:true`）+ `Editor/`（Unity 宿主）双 asmdef；.NET 侧两个工程保持不动、只改 `<Compile Include>` 指向同一包的不同子树；净新增包数 +1；仅改 Markdown |
| 2026-09-10 | 2.94 | `05-SampleCatalogUnityHosts.md` v2.3：Unity 宿主渲染口径定案——**先文本后画布**（阶段 3 拆为 3.1 结构化文本 / 3.2 语义图，3.1 做完即达成核心目标），且**用最基础 IMGUI 绘制、不复刻 Web 宿主的 canvas 渲染**（`GUI.Box` / `EditorGUI.DrawRect` / `Handles.DrawAAPolyLine` / `GUI.Label`，预估 150–250 行；明确不做 camera/材质级渲染、缓动动画、自适应布局）。补充佐证：契约层 `SampleVisualModel` / `SampleVisualFrame` 的 XML 注释原文即声明为"host-neutral … consumed by reusable render templates / learning hosts"，宿主中立渲染本就是设计意图；仅改 Markdown |
| 2026-09-10 | 2.95 | **落地设计文档的阶段 0**（首批实施，非仅 Markdown）：① 新增 `tools/check_sample_baseline.ps1` 与 `tools/samples/sample-baseline.txt`（37 条示例输出 + manifest 校验，75KB，无 BOM），脚本支持 `-Update` 刷新、逐章节差异归因、`<OUTPUT_DIR>` 与已知墙钟依赖的 `<unstable>` 掩码；② 接入 `foundation-units` 门禁（新增 `Build sample catalog host` 与 `Sample catalog golden baseline` 两步，实测 17.9s + 4.7s）；③ `03-QuickStart.md` v3.1 补可见性缺口——新增 §2.1「第 0 步：跑示例目录」（此前该文档 `grep` Starter 与 `AbilityKit.Samples` 均零命中），§3.1 入口清单与 §4.5 证据补示例目录条目。过程中**发现框架缺陷**：`world.statesync` 的 `StateManager.CaptureState` 给 `WorldStateSnapshot.Timestamp` 打墙钟，而 `StateHashComputer.Compute` 把 Timestamp 计入哈希、`ComputeBinaryDiff` 又是位置敏感的字节差异，导致捕获态哈希与增量差异均依赖墙钟（实测 20 次运行中 `IncrementalDiffBytes` 18×56、1×61）；基线以掩码+警告方式记录该症状，缺陷本身待修 |
| 2026-09-10 | 2.96 | 落地设计文档**阶段 2 的已完成部分**（原地清理移植阻塞，顺序从"先搬包"调整为"先清阻塞"——核实 Unity Editor 正在运行，先搬包会让运行中的 Editor 立刻编译必然报错的新包）：① 删 `Samples.Logic.csproj` 死 xunit 引用；② 两个 csproj 设 `ImplicitUsings=disable` 使 .NET 构建成为 Unity 编译环境的忠实代理，按编译错误补齐 10 处 using（8 文件 `System.Collections.Generic` + 2 文件 `System.Linq`）；③ **额外**发现并修复注释乱码——189 个文件里 47 个含 UTF-8 被按 GBK 解读的乱码（框架包 5263 文件仅 4 个，问题集中在待迁移示例），新增 `tools/fix_sample_mojibake.ps1` 还原 123 行。**该脚本的安全规则经一次真实事故定型**：初版允许改任意行且只校验往返无损，把字符串字面量 `硬直帧` 改成 `Ӳֱ֡`（GBK 双字节恰也是合法 UTF-8），**由 golden 基线抓到**；修正为"只改注释行 + 还原结果必须含中日韩字符"，并修正 BOM 判定（初版 `File.ReadAllText` 会吞 BOM 导致静默剥离 21 个文件的 BOM，已全部还原、现 21/21 一致）。验证：构建 0 错误 + 基线逐字节不变 |
| 2026-09-10 | 2.97 | 跑通验证中发现并处置 `com.abilitykit.protocol` 两个**既有**缺陷（与本批改动无依赖路径，`Protocol.Tests` 只引用 `AbilityKit.Protocol`；已证明非本批引入）：①**已修** `ProtocolCatalogAdvertisementDecodeOptions.Default => new T()` 在 struct 上绑定隐式无参构造（全零），不调用全默认参数构造函数，导致解码界限为 0、拒绝一切非空载荷——用 .NET 10 单文件实测确认该 C# 语义，修法为默认值提 `const` + 显式传参，测试 3 失败→1 失败；全仓扫同类模式仅此一处受影响（另两处是 class）；②**未修，需拍板** advertisement 往返丢字段（`ResponseId`/`CaptureSampleRate`/`SensitiveFields` 不在映射内），重建远端目录通不过校验致自协商误判不兼容，修复需扩展二进制编码并 bump `FormatVersion`（线格式变更）。门禁其余 9 步全绿；该包 170 测试现 169 通过 |
| 2026-09-10 | 2.98 | 一次性修干净上条的 Protocol 缺陷②并恢复全绿：advertisement 线格式 v1→v2——message 类型补 `ResponseId`/`CaptureSampleRate`/`SensitiveFields` 三字段与映射，编码追加（字符串 + 8 字节 double + uint16 计数 + 字符串表），`FormatVersion` 拆为 `CurrentFormatVersion=2`/`MinimumSupportedFormatVersion=1`（`Encode` 只写 v2，解码接受 v1~v2 且 v1 新字段取默认值），`ProtocolCatalogAdvertisementDecodeOptions` 加 `MaximumSensitiveFieldsPerMessage`（默认 64，加在参数表末尾源兼容），double 读取拒绝 NaN/Infinity。**补 1 个用例** `CatalogAdvertisementCodec_DecodesVersion1PayloadWithDefaultedFields` 手写 v1 字节布局——`Encode` 只产 v2，不复用编码器才能覆盖 v1 分支。结果：`AbilityKit.Protocol.Tests` **171/171**、`foundation-units` 门禁 **10 步全绿（99.0s）**。验证边界：仅 .NET 侧编译测试（Unity Editor 运行中不可起 batchmode），所用 API 与同文件既有用法一致、未引入新语言特性 |
| 2026-09-10 | 2.99 | 示例迁移阻塞清理收尾（阶段 2 主体完成）：**#1** STJ→Newtonsoft——审计发现 5 个 STJ 文件中两个是死代码（`ConfigHelper.cs` 172 行全仓零调用整文件删除；`PipelinePhaseRegistry` 4 个 JSON 方法 86 行零调用删除），其余 3 处转换，内容层 STJ 归零；**#4** File→IResourceProvider——发现 `IResourceProvider` 有两份重复定义（Abstractions 版零实现零消费者、Logic 版才是实现者用的），收敛为一份置于 Abstractions 并补 `TryLoadText`，`FileSystemResourceProvider` 移入宿主工程，`ResourceProviders` 默认改宿主无关的 `NullResourceProvider`（抛 `FileNotFoundException` 保住 `SampleConfig` 回退语义），宿主 `Main` 起始处安装实现，`SampleManifest`/HFSM 示例 I/O 改走提供器（路径拼接保留故日志路径不变），内容层文件 I/O 归零；**#2** 逐文件 `#nullable enable`（186 文件，首行+空行）；**#5 性质修正**——8 个 Console 文件全在 `Ability/` 子树（27 文件 2308 行）这个自包含孤岛（不在 manifest／无 Attribute 标注／外部零引用／内部 Tests.RunAll 从未调用），且 `Console.WriteLine` 在 Unity 可编译故非阻塞；仓库 `SamplesLogicRefactorPlan.md` 规定旧示例须归四类之一而该子树未归类，故未擅自删除亦未改造，待拍板。**验证**：构建 0 错误、golden 基线逐字节不变、BOM 21/21 一致、`foundation-units` 门禁 10 步全绿（79.1s） |
| 2026-09-10 | 3.00 | **阶段 1 完成：`com.abilitykit.samples` 单包建立**。源码权威归位 `Unity/Packages/`：`Runtime/`（186 文件，`Abstractions` 26 / `Ability` 27 / `Infrastructure` 36 / `Samples` 93 / 5 根文件 + manifest）、`Document/`、`README.md`、`package.json`、`Runtime/AbilityKit.Samples.asmdef`；`package.json` 为 cohort 0.1.0 + 24 个 AbilityKit 依赖全部 0.1.0 + `com.unity.nuget.newtonsoft-json 3.2.1`，无 BOM；asmdef 声明 `noEngineReferences:true` + 26 装配引用；两个 .NET csproj 改为投影工程（`Abstractions` 子树不重复包含，避免同批类型进两个装配），工程名/sln/`Samples.Test` 引用均未动。**装配引用推导改用可靠规则**：从 csproj 的 `<Compile Include=.../Packages/<pkg>/<sub>/**>` 反推覆盖该子树的**全部祖先 asmdef**——"包里第一个 asmdef"的启发式会错选子装配（triggering.abstractions）、兄弟变体（hfsm 的 Core vs Unity）或 Editor 装配；并处理两个边界（asmdef 位于包根目录时前缀剥离失效；csproj 可能写反斜杠 + `*.cs`）。**`Ability/` 归类裁定为 Legacy（仅保留参考）**，已登记进 `SamplesLogicRefactorPlan.md` §6.1/§6.3（该文档随源码移入包内）。**验证**：构建 0 错误、**golden 基线逐字节不变**、`audit-versions.js` 报 clean、门禁 10 步全绿（84.3s）；文档与工具中的陈旧 `src/AbilityKit.Samples.*` 路径已同步。**未验证项**：包内 .meta 待运行中的 Unity 导入时生成（无法 batchmode 代劳），Unity 侧编译未实测 |
| 2026-09-11 | 3.01 | **阶段 3.1 完成：Unity 宿主 `Editor/`**（5 文件 / 741 行）。`SamplePackageResourceProvider`（按文件名在包内查 TextAsset——示例拼的是宿主形状路径，Unity 下无意义；找不到返回 false 而不抛，示例走各自回退）、`SampleHostEnvironment`（即时 `ISampleEnvironment`，与 Console 宿主同语义故输出一致）、`SampleCatalogWindow`（左目录树+搜索 / 右指南+运行+结构化输出+next 链，输出用最基础 IMGUI 逐条渲染）、`SamplesEditorModule`+本地化（`[InitializeOnLoad]` + `context.Panels.Register` 挂薄 Hub 面板）。**两处按既有约定取舍**：Hub 面板只做入口不内嵌整目录（面板经 `onGUIHandler` 重绘，内嵌会让 Hub 每次重绘解析 manifest）；**不注册菜单贡献**（窗口自带 `[MenuItem("Window/AbilityKit/...")]`，Hub 的 `EditorMenuItemDiscovery.WindowRoot` 会扫到它，再注册同路径贡献会在 Hub 列表重复）。**验证**：`SampleHostEnvironment` 对真实契约独立编译 0 错误 0 警告；`Editor/*.cs` 全量编译后错误仅 CS0246/CS0234 共 44 处且**全部是 Unity/平台类型缺失**，无语法错误、无一处指向示例包或自有类型；本地化键 3/3 对齐。**未验证**：Unity 真实编译（`EditorGUILayout`/`EditorStyles`/`GUI`/`AssetDatabase` 成员名与重载无法离线校验，是唯一剩余风险面） |
| 2026-09-11 | 3.02 | **Unity 编译抓出并修复我引入的兼容性缺陷**：`ProtocolCatalogAdvertisement` 用了 `BinaryPrimitives.WriteDoubleLittleEndian`/`ReadDoubleLittleEndian`——**.NET 5+ 才加入，Unity 的 netstandard2.1 没有**（CS0117）。`dotnet build` 以 net10.0 为目标所以全绿，掩盖了这条仓库既有规则。改为 `WriteInt64LittleEndian(buffer, BitConverter.DoubleToInt64Bits(v))` / `BitConverter.Int64BitsToDouble(ReadInt64LittleEndian(span))`——**字节完全相同**，Protocol 171/171 仍全绿、golden 基线不变。**根因是系统性缺口**：仓库没有任何 netstandard 目标的工程，`.NET 构建全绿 ≠ Unity 能编译`，而这条规则此前只存在于记忆里、文档中无记录 → 已补进 `CLAUDE.md` 的「已知工程坑」（含等价写法与同类需避开的 API 清单）。同时补强 golden 基线：首次实跑暴露基线**自身约 3% 偶发误报**（`sync/state-diff-apply` 有两行携带同一不稳定字节数，初版只掩码了一行），比对逻辑改为**两段式**——不一致时再捕获一次，第二次 match 判 UNSTABLE 退 0、两次彼此一致判确定性回归退 1、两次彼此也不一致退 1；实测两路径退出码正确且真实变异仍被精确报出。门禁 10 步全绿 |
| 2026-09-11 | 3.03 | Unity 编译报出**第二个**搬迁暴露的 Unity 专属缺陷：`SampleManifestValidator.cs` 用了 `init` 访问器（9 处）+ `SampleRegistry.cs`（3 处），而 netstandard2.1 没有 `System.Runtime.CompilerServices.IsExternalInit` → CS0518。该文件此前只在 .NET-only 工程里，从未被 Unity 编译过，搬迁把它暴露出来。修法照仓库既有模式：新增 `Runtime/IsExternalInitPolyfill.cs`（与 scenario/environment/battleflow 版**逐字节一致**，含 `#if !NET5_0_OR_GREATER` 守卫使 net10.0 镜像跳过、无 CS0436）。**并补做一轮离线预检**（因每次 Unity 往返编译都要用户代劳）：① **单装配探针**——把整个 `Runtime/**` 当一个装配编译（Unity 的形态），24 个框架引用下 **0 错误**，证明 Abstractions 与 Logic 两个子树间无重名类型（.NET 拆成两装配时不会报 CS0101，正是盲区）；② .NET 5+ API 黑名单扫描、`Environment`/`Console` 命名空间段、`UnityEngine` 引用（`noEngineReferences` 应禁止）、`record`/file-scoped namespace —— 全部为空。`CLAUDE.md` 的「已知工程坑」相应扩展为三条：BCL 差异、`init` 需 polyfill、包内源码按单装配校验 |
| 2026-09-11 | 3.04 | Unity 编译报出第三、四个搬迁专属缺陷，均已修：**① CS0656 `Microsoft.CSharp.RuntimeBinder.CSharpArgumentInfo`** —— `SampleConfig.cs` 三处 `provider as dynamic` 需要 `Microsoft.CSharp` 引用，而 `noEngineReferences: true` 的装配不会自动获得它。**没有选择加装配引用，而是删掉 `dynamic` 本身**：provider 本就是强类型的 `JsonConfigProvider`，`as dynamic` 纯属多余，删掉既省一条引用、也去掉 AOT 不友好的运行时绑定调用；基线逐字节不变证明行为未变。**② CS0012 缺 `AbilityKit.Deterministic`** —— 暴露了装配引用推导方法的真实缺口：我取的是 csproj **直接** `ProjectReference`，这对 .NET 够用（引用传递）但**对 Unity 不够**（asmdef 必须点名每一个类型被用到的装配）。改为取**传递闭包**：26 → **29 个装配 / 27 个包**（package.json 共 28 条依赖），新增 `Deterministic`、`Network.Runtime`、`Timer`；闭包含包自身 `AbilityKit.Samples`，已排除（asmdef 不能自引用、package.json 不能自依赖）。`CLAUDE.md` 再补两条（asmdef 引用取闭包、`dynamic` 与 `Microsoft.CSharp`）。验证：构建 0 错误、基线逐字节不变、`audit-versions.js` clean、门禁 10 步全绿（149.4s） |
| 2026-09-11 | 3.05 | Unity 编译报出第五个错误，**这次是本次会话新写的 Editor 代码**：`SamplePackageResourceProvider.cs` 用了 `TextAsset` 却只 `using UnityEditor;`（`TextAsset` 属 `UnityEngine`）→ CS0246。**离线检查法抓不到这类错误**：不提供 Unity 程序集时所有 Unity 类型都报 CS0234/CS0246，分不清"整个 Unity 不可用"与"漏了一个 using"。为此新增 `tools/check_unity_usings.js`——按 Unity 类型名清单核对命名空间是否导入。**工具本身按"现有仓库能在 Unity 编译 → 正确的检查器必须对它报零"这条标准收敛**：初版扫 Runtime 得 498 处、扫 Editor 得 316 处，全是误报，逐一消除（收窄到 Editor 范围、剔除 `Editor`/`Time`/`Transform` 等与仓库自有类型/命名空间重名的通用词、剥离注释与字符串字面量、排除 `TriggerValueType.Vector3` 这类成员访问、跳过文件内声明的同名成员如 `public string Color;`）。终态：全仓 **581 个 Editor 文件报零**，且反向验证有效（故意移除 `using UnityEngine;` 立刻报出文件与类型）。已挂进 `CLAUDE.md` 作为动手前的自查入口 |
| 2026-09-11 | 3.06 | **Unity 编译通过（用户实测确认）**——`Runtime` 186 文件 + `Editor` 5 文件全部编译通过，同时验证了此前无法离线校验的那一面（`EditorGUILayout`/`EditorStyles`/`GUI`/`AssetDatabase` 的成员名与重载）。`.meta` 已由 Unity 导入生成：192 个 `.cs.meta` + 52 个目录 meta + asmdef/manifest/README meta，**244 个 GUID 全部唯一**；`packages-lock.json` 已登记新包（这些文件尚未提交）。文档证据等级据此同步：编译 **E1（已实测）**，**运行时行为仍未验证**——编译通过 ≠ 打开窗口能列出 37 条示例并跑出正确输出，这是阶段 3.1 的验收缺口。另：Unity 工程已启用 **CoplayDev/unity-mcp**（`com.coplaydev.unity-mcp` 已在 manifest 与 PackageCache），但 **Claude Code 侧尚未注册服务器**（`claude mcp list` 为空），需在 Unity 的 MCP 窗口用 Auto-Setup 选择 Claude Code 完成注册，并重启会话使工具加载 |
| 2026-09-11 | 3.07 | **阶段 3.2 完成：语义图 IMGUI 渲染**。新增 `Editor/SampleVisualRenderer.cs`（~330 行）。**按实测数据修正设计口径**：`visualFrames` 覆盖 37/37、`nodes/edges/metrics` 仅 15/37，故改为**帧序列为主线、节点图为增量**（设计文档 §3.2 原假定节点图是主目标）；另核实 `laneLabels`/`highlightMetric`/`outputHints` 三个键在 C# 类型里不存在（Web 宿主直读 JSON 才用到）。**刻意不用 `Handles`**：连线用正交折线（`EditorGUI.DrawRect`）、箭头用递减宽度矩形拼——少一个无法离线验证的 API 面。布局纯拓扑分层（最长路径），不按 `node.kind`（29 处为空）。**本轮真正重要的产出是补上一个会静默漏报的验证工具**：写渲染器时误用 `string[].Count`（数组无 `Count` → CS0019），而原有离线探针**没报**——根因是不提供 Unity 程序集时编译器放弃周围绑定，可解析类型上的缺陷被吞。新建 `tools/unity-host-probe/`（最小 Unity 类型桩让绑定走完），**反向验证通过**（塞回 bug 精确报出 3 处 CS0019）。边界：桩不校验 Unity API 形状，不完整时报响亮误报（本次补 4 处）。验证：两个离线检查器 clean、构建 0 错误、Protocol 171/171、基线不变、`audit-versions` clean、门禁 10 步全绿（66.4s）。**阶段 3.1/3.2 的运行时行为仍待 Unity 侧实测** |
| 2026-11-21 | 3.08 | 对齐正式测试设计、门禁执行指南与工具入口；区分本地配置校验与 CI，标记已移除的 Ability TestKit 链接为历史 |
| 2026-11-22 | 3.09 | 补文档分流入口、规范共享链接和本地证据路径，不改设计契约 |
| 2026-11-22 | 3.10 | 规范随包使用说明与仓库设计分工，更新 Attributes / World DI 消费入口，保留旧文档路径；不改运行时契约 |
| 2026-11-22 | 3.11 | 分流 World ECS、Record、Projectile 和 SkillLibrary 的[包内使用入口](../../Unity/Packages/README.md)与仓库设计；旧路径保留，不改架构契约或证据基线 |
| 2026-11-22 | 3.12 | 分流 MOBA Runtime / View 包内指南与仓库设计；[上下文专题](09-ImplementationExamples/MOBA/09-TraceContextEffectDeepDive.md)归集跨包说明及测试入口，保留旧路径，不改机制 |
| 2026-11-24 | 3.13 | 增加框架包结构优化盘点入口，按当前候选与代码归属分批，不改运行时或发布批次 |
| 2026-11-24 | 3.14 | [MOBA 快照与表现](09-ImplementationExamples/MOBA/04-SnapshotPresentationPrediction.md#18-头顶当前状态与多资源面板2026-11-24)补充头顶多资源面板、正式配置、完整基线与两条同步链的本地验证边界 |
| 2026-11-24 | 3.15 | MOBA 快照与表现第 19 节补充固定量非 HP 自动回复、七英雄回蓝、世界帧顺序、既有状态恢复归属及状态同步显示与逻辑资源导入的边界 |
| 2026-11-24 | 3.16 | 框架包结构优化盘点补充稳定与扩展的推进顺序、直接依赖修复、World DI 依赖裁剪及 Pipeline 包外扩展契约的本地验证边界 |
| 2026-11-24 | 3.17 | 建立文档体系与维护规范，统一设计与包使用文档的职责、模板和核校状态；整理门户与包索引，登记首轮结构盘点和逐包核校批次，不提升历史正文证据等级 |
| 2026-11-24 | 3.18 | 框架包设计优化实施：Pipeline 资源与登记归属、配置表包外原位替换、预测窗口／投射物查询／行为树调试／HFSM 编译及踢出解码职责提取，补充本地回归、两条同步消费路径及未覆盖环境 |
| 2026-11-25 | 3.19 | 完成 [D1 基础包文档核校](../../plans/2026-11-24-DocumentationSystemInventory.md#7-d1-基础包核校记录2026-11-2425)：重建 Core、Deterministic、World DI 消费入口与完整示例，修正数值和所有权说明，Core 维护原文归仓库记录；更新服务容器局部 E3，注明独立安装与 Unity 未重跑 |
| 2026-11-25 | 3.20 | 核对编辑器 Hub 与菜单入口，补充工具分类、写入保护、兼容性与渐进迁移规范；不改 Unity 菜单、资产或批处理 |
| 2026-11-25 | 3.21 | Hub 正式导航改为显式准入，行为树与 HFSM 工作台首批接入；反射发现改为按需只读清单，保留现有 Unity 菜单与批处理 |
| 2026-11-25 | 3.21 | 完成 D2 技能与流程包文档入口及限定契约核校：Continuous、Triggering、Pipeline、Attributes、Flow、HFSM；记录 .NET 选定测试和 Unity/业务链路未覆盖边界 |
| 2026-11-25 | 3.22 | 完成 D3 核心十包文档入口及限定契约核校：World ECS、Host/Extensions、FrameSync/StateSync、Snapshot、Network Fragments、Record、Protocol、Network Runtime；补独立使用入口与完整示例，修正旧 Host/协议/Record 接入误导，记录协议既有断言失败及后续 SDK/适配范围 |
| 2026-11-25 | 3.23 | 核对编辑器写入入口与消费者，退役旧占位生成器，移除项目发布快捷键，记录保留与待核项；不改资产或发布语义 |
| 2026-11-25 | 3.23 | [框架包优化盘点](10-EngineeringQuality/19-FrameworkPackageOptimizationAudit.md)补充预测驱动逐世界状态与推进阶段拆分、可选时钟对齐能力、状态账本及 518 项本地回归；保留失败提交、重演与双模式边界，不外推 Unity 或发布验收 |
| 2026-11-25 | 3.24 | 退役 MOBA 动画角色与飞艇占位生成器，归档未跟踪脚本和 `.meta`，保留并校验现有资产 |
| 2026-11-25 | 3.25 | 复核 Demo、诊断及迁移工具的菜单与消费者，明确导航可见性、运行启停和写入授权的分工，给出 Gizmos 与项目工作台收敛顺序 |
| 2026-11-25 | 3.26 | 落地 MOBA 战斗调试「场景叠加」面板，迁移七个开关和两个操作，退役对应旧菜单，保留个人设置和绘制契约 |
| 2026-11-25 | 3.27 | 合并 Shooter 验收矩阵的窗口入口，退役独立菜单，保留批处理方法名和矩阵结果契约 |
| 2026-11-25 | 3.28 | 将 MOBA Flow Pump 与帧同步测试归入战斗调试的预览和同步诊断入口，退役独立菜单，不改执行链 |
| 2026-11-25 | 3.29 | 将 MOBA P1/P2 同步归入示例维护，交互先预检写入范围再确认，保留原批处理契约 |
| 2026-11-25 | 3.30 | 将状态机的校验和发布集中到 MOBA 状态机工作台，退役重复菜单，保留批处理契约 |
| 2026-11-25 | 3.30 | 完成 [D3 网络接入与 ECS 适配十四包文档核校](../../plans/2026-11-24-DocumentationSystemInventory.md#10-d3-网络接入与ecs-适配核校记录2026-11-25)：统一包内使用入口，补 SDK/Room/Battle/Host、可选传输及 ECS 生命周期边界；记录 307/308 选定测试、九个本地示例、既有 decoder 缺口及未覆盖部署范围 |
| 2026-11-25 | 3.31 | [框架包优化盘点](10-EngineeringQuality/19-FrameworkPackageOptimizationAudit.md)记录 ProjectileWorld 单弹推进与碰撞职责拆分、97 项 Release 回归及受 Diagnostics 工作区编译问题阻断的 core-stability Debug 单步；保留池化、事件与回滚契约 |
| 2026-11-25 | 3.31 | 将 MOBA 生产 Skill Flow 的校验与预检发布归入资产 Inspector，退役重复菜单，隔离校验报告 |
| 2026-11-25 | 3.32 | 完成 [D3 支撑三包与多人接入指南核校](../../plans/2026-11-24-DocumentationSystemInventory.md#11-d3-支撑契约与多人接入指南核校记录2026-11-25)：补 Room Protocol、Battle Runtime、GameFramework 使用入口与所有权，修正指南的同步模式/调用方式绑定；记录 233/234 测试、3/3 本地示例及未覆盖部署 |
| 2026-11-25 | 3.33 | 将 MOBA 动画漂移检查归入角色动画同步窗口，交互确认完整 Luban 发布范围，保留批处理契约 |
| 2026-11-25 | 3.34 | 将 MOBA 地图工具统一至项目 Map 子菜单，分别确认 Prefab、兵线与建筑写入，保留原批处理 |
| 2026-11-25 | 3.35 | 完成 [D3 协议工具与会话协调核校](../../plans/2026-11-24-DocumentationSystemInventory.md#12-d3-协议工具与会话协调契约核校记录2026-11-25)：补 Protocol Editor/Coordinator 包内入口，区分窗口读写、旧轨迁移与配置/DTO 契约；279/280 测试通过、完整示例成功、workspace 零诊断，兼容基线与独立消费缺口保留 |
| 2026-11-25 | 3.36 | 将示例场景打开和播放与 MOBA、Shooter 装配生成分开；保留原批处理并为交互生成增加范围确认 |
| 2026-11-25 | 3.37 | 退役 MOBA 特效的两个无效导出菜单，保留只读模板检查，生产发布继续走 Luban |
| 2026-11-25 | 3.38 | 完成 [D4 上下文、数据流与战斗查询核校](../../plans/2026-11-24-DocumentationSystemInventory.md#13-d4-上下文数据流与战斗查询核校记录2026-11-25)：补 Context/Dataflow/Damage/Targeting 使用入口，核对身份、阶段、结果与租约；132/132 局部测试和四个完整示例通过，记录 Damage 已复现限制，Unity、独立安装与完整业务未验收 |
| 2026-11-25 | 3.39 | 退役 Annie、Jinx、Veigar 的 13 个专属发布和检查菜单，保留历史批处理及资源派生调用 |
| 2026-11-25 | 3.40 | HUD Prefab 生成增加覆盖确认，Lux 表现审计保留隔离批处理并要求显式空输出目录 |
| 2026-11-25 | 3.41 | 退役无消费者的 Jinx R 导入包装，保留清单输入；动画时序审计按运行目录保存输出 |
| 2026-11-25 | 3.42 | 历史英雄资源检查统一显式报告目录，保留三条迁移兼容路径 |
| 2026-11-25 | 3.43 | 历史英雄迁移改为显式报告输入，资源检查取消固定路径回退 |
| 2026-11-25 | 3.44 | 完成 [D4 战斗索引、碰撞与投射物核校](../../plans/2026-11-24-DocumentationSystemInventory.md#14-d4-战斗索引碰撞与投射物核校记录2026-11-25)：四包独立入口与完整指南，三个既有设计专题更新；116/116 测试、4/4 完整示例及本地限制探针，记录非事务索引、过滤/容量、通知和服务恢复边界；未改运行时 |
| 2026-11-25 | 3.45 | 编辑器工具治理第十六批：归档无已知消费者的 MOBA 历史只读探针，保留迁移依赖与正式发布入口 |
| 2026-11-25 | 3.46 | 完成 D4 Excel Sync 包入口与使用指南，核正成功导出后的 baseline 刷新、部分提交和 Remote/Local 对齐风险；隔离 Unity 11 项局部检查通过，既有 gate 未重跑；保留旧包文档为历史 |
| 2026-11-25 | 3.47 | 完成 [D4 ConfigDatabase / CodeGen / Luban 核校](../../plans/2026-11-24-DocumentationSystemInventory.md#18-d4-配置数据库codegen-与-luban-核校记录2026-11-25)：三包使用入口、双事件通道、输入/身份与现行 Production/PublicationPlan 交接；17/19/187 项局部测试、两个完整示例、所有权 SingleStep 和只读发布一致性通过，未覆盖完整 gate / Unity / 正式发布 |
| 2026-11-25 | 3.48 | 新增 MOBA 状态同步客户端世界审阅稿：分开描述真实快照导入、移动砂箱、离线施法候选与待确认战斗追平方案；未改运行时 |
| 2026-11-25 | 3.49 | 完善 MOBA 状态同步预测和解审阅稿：补入门实例、会话状态机、恢复伪代码、投影取数及本地验收顺序；未改运行时 |
| 2026-11-27 | 3.50 | D5 Tiny 示例分层：三包独立使用入口、装配教程与示例职责；纯规则样例通过，仓库统一门禁在 Room 协议预检失败，未验证 Unity 或联机 |
| 2026-11-27 | 3.51 | D5 Shooter 本地验收：补 Editor 和 View Runtime 随包入口，区分目录矩阵、Unity 批处理和真实 Gateway 验收；只更新专题导航，不刷新历史正文基线 |
| 2026-11-27 | 3.52 | D5 Shooter 正式 Unity 路径：核对 Starter 实际配置、Loading、战斗交接和基线应用；区分服务端缺省与场景配置，不新增联机验收结论 |
| 2026-11-27 | 3.53 | D5 Orleans 本地启动与健康检查：统一仓库操作入口，核对端口配置优先级、停止范围及 Gateway 健康证据，不新增运行验收结论 |
| 2026-11-27 | 3.54 | D5 Orleans Admin：核对 Vite 开发代理、Gateway 托管与端口配置、业务会话校验及部署边界；仅补静态证据 |
| 2026-11-27 | 3.55 | D5 Gateway → Room → Battle：核校正式加载、兼容直启、房间提交、失败回 Lobby 与双宿主初始化顺序；Shooter 复用权威专题 |
| 2026-11-27 | 3.56 | D5 中途加入与断线重连：核校 Room 成员、Gateway 连接、遗弃清理与两类同步恢复入口；仅补静态证据 |
| 2026-11-27 | 3.57 | D5 退出、关闭与遗弃回收：核对 TCP/HTTP 离场、房主逻辑关房、按提交标识回收宿主及逐资源验收 |
| 2026-11-27 | 3.58 | D5 战斗终局与客户端退场：区分权威结算、结果投递、会话退出与服务端释放，分列 Shooter Smoke 证据 |
| 2026-11-27 | 3.59 | D5 Shooter / MOBA 包内离场与恢复：核校现有按钮、失败路径、StateSync 全量应用与 SettledFrame 追帧判据 |
| 2026-11-29 | 3.60 | 编辑器菜单收敛：统一 MOBA 示例目录大小写，行为树直达菜单归入 AbilityKit Framework，保留原 Hub 和资产上下文 |
| 2026-11-27 | 3.60 | D5 Shooter / MOBA 观战边界：区分只读订阅、参战会话和现有界面，标明 API 与 Smoke 的覆盖范围 |
| 2026-11-27 | 3.61 | D5 Shooter / MOBA 加载取消与重开：校正代次递增时机，补齐房主入口、成员反馈与过期上报判据 |
| 2026-11-27 | 3.62 | D5 Shooter / MOBA 大厅开战前置：拆分按钮条件、玩法准备与 Room 准入，核对阵容变更和房主迁移 |
| 2026-11-27 | 3.63 | Timer：核校到期、取消、回调重入和 Host 装配；统一包用法入口并保留旧文档跳转 |
| 2026-11-27 | 3.64 | 对象池：核校归还路由、锁外回调、批量清理与关闭顺序，补 Core 包晚到归还说明 |
| 2026-11-27 | 3.65 | 事件系统：核校快照与 `once`、全局池归还边界和异常传播，补 Core 包共享载荷示例 |
| 2026-11-27 | 3.66 | 配置数据库：核校全量换表、增量成对更新、旧版本下的部分写入和提交后通知失败 |
| 2026-11-27 | 3.67 | HotReload：拆分仓库设计与包用法，核校候选清理、世界实例绑定和释放后旧代理 |
| 2026-11-27 | 3.68 | MOBA 状态同步：核校三套演示的验收边界、真实宿主接线缺口和后续优化顺序 |
| 2026-11-28 | 3.69 | MOBA 状态同步：区分 04A／04B 首次和解与收招确认，记录击杀返还凭证门禁证据及待确认的本地恢复范围 |
| 2026-11-28 | 3.70 | MOBA 状态同步：接入收招名单的单法力凭证恢复、04A／04B 最终确认与逐 Tick 回放 |
| 2026-11-29 | 3.71 | AbilityKit 自有工具菜单中文命名：框架、示例、工具中心及各领域操作，保留稳定标识和既有执行契约 |
| 2026-12-02 | 3.72 | 帧同步与状态同步预测回滚 §3.5 局部核校 D13：预测新增 Launcher 共用出生证明、领域关系校验与有限静默撤下，保留同步模式及验收边界 |
| 2026-12-02 | 3.73 | 帧同步与状态同步预测回滚 §3.6：活动 Trigger Scheduler 定时/周期测试组合、真实 TCP 三方逐帧进度与实际回调验收，保持 T1 同历史恢复边界 |
| 2026-12-02 | 3.74 | 帧同步与状态同步预测回滚 §4.2：MOBA D6 完整玩家/技能权威基线、正式 HFSM 导入和 HUD 提交边界，区分两链及本地验收范围 |
| 2026-12-03 | 3.75 | 状态同步完整基线补齐槽位 SkillId 一致性和可靠事件恢复窗口去重边界，成功提交基线后允许新缺口恢复 |
| 2026-12-03 | 3.76 | 补充 StateSync 独立候选底层世界所有权、权威提交与共享执行边界，沿已有移动证明及 GM 配方接通可选联网移动验收，区分本地技能样例和网络恢复截面 |
| 2026-12-03 | 3.77 | 统一编辑器完整玩家/技能基线捕获和有效槽位，核实真实 TCP 的标准碰撞依赖拒绝；明确下一批碰撞截面提案待确认，未把 GM 或本地技能通过算作联网预测通过 |
| 2026-12-04 | 3.78 | 补充状态同步有限 Pipeline/计时 Buff 的 v3 组合恢复、唯一领域所有者及全体预检边界，保持帧同步检查点恢复独立 |
| 2026-12-04 | 3.79 | 状态同步候选恢复观测：补齐创建/释放计时和失败阶段，分列 N4 输入合同与双 Unity 验收的后续决策 |
| 2026-12-04 | 3.80 | N4-B 同 Tick 有界输入账本、一次世界推进和本地有限移动组合；记录单条上行拆 Tick 反例及待确认的最小批次/v4 协议提案，保持联网门禁 |
| 2026-12-07 | 3.81 | §03.2/4.12 区分通用预测兼容入口与 MOBA 联网候选，记录槽位复制隔离修复；核正预测失败不清空未终结输入的边界，并导航 N5 宿主整合提案 |
| 2026-12-07 | 3.82 | §03.2/4.13 收敛 N5-A 显式宿主绑定、异常清理、代际重入与推进准入；Unity 恢复入口和本地双 TCP 有限矩阵分列验收，不扩大为正常 HUD、正式时钟或公共预测插件 API |
| 2026-12-07 | 3.83 | §03.2/4.14 补充 StateSync 成功权威提交的单调时间观测，区分宿主入口、服务器原始 ticks 与相邻提交节奏；正式时钟及输入唯一消费规则归 B1 待确认方案，不作为双 Unity/HUD 联机证据 |
| 2026-12-07 | 3.84 | §03.2/4.15 记录已批准的 StateSync 独立预测时钟、统一输入屏障和显式网络 HUD 接点；单列 Unity 广回归 177 项、最新路由定向 12 项及真实 TCP 7 项，记录采样修复、冷装配暂停与未完成双 Unity 验收，不扩大帧同步或公共 API |
| 2026-12-12 | 3.85 | 新增 MOBA 示例分层审计与演进提案，记录客户端会话与 Unity 表现的职责耦合、两条同步链的迁移顺序与验收边界；不改机制 |
| 2026-12-17 | 3.86 | §03.2/4.15 记录D3-A可选Trigger解析值模板、独立复制及共用逻辑预算；单列合同和加载对照、双Unity核心预测失败及FrameSync真实TCP两项通过，不外推活动Trigger或生产性能 |
| 2026-12-17 | 3.87 | §03.2/4.15 补D3-B0实际输入消费预算与同快照恢复耗时关联，Unity138项及.NET时钟10项通过；双Unity预测仍失败，D3-B1有限手势采样/封存分离明确列为待确认提案，共享FrameSync契约未改 |
| 2026-12-17 | 3.88 | §03.2/4.15 落实已批准D3-B1有限手势采样/封存、直接权威排序与背压退役，修复v5信封内移动覆盖检查；完整宿主150/151后输入组21/21、恢复.NET11/11，原参数双Unity主控仍因LeadLimit未获确认前预测，未改共享FrameSync契约 |
| 2026-12-17 | 3.89 | §03.2/4.15 增补D3-B2配置热解码热点测量及待确认的StateSync私有解析值模板方案；本轮未新增缓存实现或两链联机验收，持续双Unity预测仍未通过 |
| 2026-12-21 | 3.90 | MOBA 示例分层审计 §8 对照源码绘制表现投影实现：区分快照分发与 Actor 直接投影，说明字段覆盖、Cue 完整基线合成、发布顺序及路由代际边界；仅更新文档，未新增运行验收 |
| 2026-12-21 | 3.91 | MOBA 示例分层审计 §9 接入玩法投影与结算的统一绑定保护，复用 ISnapshotDispatcher 隔离纯模块；记录接口迁移、Unity 无头 59/59、.NET 定向 3/3 及扩跑 3 项失败 |
| 2026-12-21 | 3.92 | MOBA 表现投影 §10 完成直接绑定失败清理/重试、类型化回调内安全退订和 Actor 批次换代中止；Unity 无头定向 110/110、共享快照 .NET 15/15、Console 冒烟 33/33，保留两链与非事务边界 |
| 2026-12-21 | 3.93 | MOBA 表现投影 §11 统一正式会话、确认帧与虚拟宿主的 raw / 命令订阅作用域，Actor 生命周期只由 Battle 注册表消费；Instance2 无头定向 154/154、Console 33/33，更新图解并记录 Stage 内部换代边界 |
| 2026-12-21 | 3.94 | MOBA 表现投影 §12 补齐 Pipeline 解码与 Stage 之间的换代/释放中止、重入安全增删阶段、正式宿主必需注册表校验；Instance2 无头定向 174/174、共享快照契约 22/22、Console FullGate 33/33，更新接入契约及流程图 |
| 2026-12-21 | 3.95 | MOBA 表现投影 §13 完善模块依赖、工厂失败与部分绑定清理、重复挂载接入验收；修复更换状态后沿用旧订阅的缺口，统一空工厂结果诊断；Instance2 无头定向 193/193，其中 Gameplay 49/49，补接入验收表及流程图 |
| 2026-12-21 | 3.96 | MOBA 表现投影 §14 补充完整流程的换局、路由替换、异步退出、故障锁定和 StateSync 恢复到 View/HUD 的组合验收；修复结算目标重绑，Instance2 无头回归 210/210，区分受控流程与真实同步链证据，补会话生命周期图及包内合同 |
| 2026-12-21 | 3.97 | MOBA 表现投影 §15 组合实际 HUD Feature、标准玩法 HUD 模块及结算 Feature，补路由重绑、换局、异步退出和故障注入验收；修复 HUD 准备模块交接失败的释放与异常保留，Instance2 无头回归 219/219，明确 UI 文本/对象及摘要的证据边界 |
| 2026-12-21 | 3.98 | MOBA 表现投影 §16 补共享 UI 根、旁支保留和独立 Canvas 释放验收，覆盖工厂抛错/空结果、部分 Bind、首次及 Tick 角色绑定失败；补充资源归属合同，新增 14 项，Instance2 无头回归 233/233，未改变运行时行为 |
| 2026-12-21 | 3.99 | MOBA 表现投影 §17 连通 StateSync 实际世界提交与完整 HUD，修复空启动名单阻断技能模板及 EditMode 状态条清理；新增 4 项，Instance2 无头回归 348/348，Console Smoke 33/33，保留 FrameSync 实际输入帧独立回归 |
| 2026-12-22 | 4.00 | MOBA 表现投影 §18 新增多玩家过滤与 HUD 重挂六项；定向 10/10，扩大 311/316（五项技能模板断言与当前配置不一致），Console Smoke 33/33。记录重挂等待下一次权威提交的限制及待确认的定向即时补发方案，未改运行时行为 |
| 2026-12-22 | 4.01 | 按用户确认实施 MOBA 表现投影 §19：无预测 StateSync 会话持有成功提交的持久 HUD 截面，经可选端口定向初始化、衰减计时并校验消费者与端口所有者；FrameSync 保留世界采集。完整恢复 193/193、投影 36/36、两链回归合计 493/498（五项既有模板断言失败），Console Smoke 33/33；证据边界见 §19.3 |
| 2026-12-22 | 4.02 | 新增 MOBA 性能分析与汇总规范，明确局内装配与运行窗口、采集数据边界、复跑和热点复验流程；不设性能阻断门槛。 |
| 2026-12-22 | 4.02 | MOBA 战斗世界到画面审阅：更新 §8 实现图、阶段装配、字段和载荷归属、重挂边界及对照清单；仅核校文档，不改运行时或新增运行验收 |
| 2026-12-22 | 4.03 | MOBA 性能规范 §4.1 补充构建、配置工厂与运行时的父子计量和四轮本地复验，区分耗时与分配热点。 |
| 2026-12-22 | 4.04 | MOBA 性能规范 §4.2 补充 Trigger 解析与索引、配置表反序列化与发布、逐系统正式窗口排名及覆盖边界。 |
| 2026-12-23 | 4.05 | MOBA 性能规范 §4.3 补充配置行与运行子阶段、多负载基线差异、同构建复跑及噪声边界。 |
| 2026-12-23 | 4.06 | MOBA 性能规范 §4.4 补充角色与重评调用序列核对、跨轮离散度、路径复用和修饰器转换分段。 |
| 2026-12-23 | 4.07 | MOBA 性能规范 §4.5 补充隔离 Release、移动与压力场景、双队人数选择及稳定差异排名。 |
| 2026-12-23 | 4.08 | MOBA 性能规范 §4.6 增加跨阵容趋势、修饰器装配探针变更和分配预算草案。 |
| 2026-12-23 | 4.09 | MOBA 性能规范 §4.7 补充技能推进、实体与持续效果、触发版本分段、同构建噪声及预算提示。 |
| 2026-12-23 | 4.10 | MOBA 性能规范 §4.8 补充技能收尾、持续效果回写、重复注册与版本排序的归因边界。 |
| 2026-12-23 | 4.11 | MOBA 性能规范 §4.9 补充分发与持续效果分段、版本直写对照和跨批次趋势台账。 |
| 2026-12-23 | 4.12 | MOBA 性能规范 §4.10 补充订阅回调、间隔执行、运动结束分段与趋势摘要。 |
| 2026-12-23 | 4.13 | MOBA 性能规范 §4.11 补充逐轮样本审计、独占成本边界和热点复评条件。 |
| 2026-12-23 | 4.14 | MOBA 性能规范 §4.12 核对技能、Trigger、上下文、持续效果与 HFSM 的兼容职责和探针保留条件。 |
| 2026-12-23 | 4.15 | MOBA 性能规范 §4.13 区分上下文数据袋、修饰查询与周期计时的正式消费者、迁移顺序和退役条件。 |
| 2026-12-23 | 4.16 | MOBA 性能规范 §4.14 补充瞄准输入、修饰解释与非基类周期余量的兼容测试边界。 |
| 2026-12-23 | 4.17 | MOBA 性能规范 §4.15 记录诊断采样器的独立解释依赖、缺失服务与空结果的验证边界。 |
| 2026-12-23 | 4.18 | MOBA 性能规范 §4.16 核对上下文数据袋八个键的写入、读取优先级和缺值语义。 |
| 2026-12-23 | 4.19 | MOBA 性能规范 §4.17 补充 Console 探针关闭、基础及明细三档的外层 Tick 计量和复跑边界。 |
| 2026-12-23 | 4.20 | MOBA 性能规范 §4.18 补充战斗诊断四档的独立对照、实际写入量和归因限制。 |
| 2026-12-23 | 4.21 | MOBA 性能规范 §4.19 记录两档阵容、四种快照间隔的逐帧验证和平均分配与峰值的区别。 |
| 2026-12-23 | 4.22 | MOBA 性能规范 §4.20 补充峰值帧与脚本输入、事件写入及状态采样的关联和归因边界。 |

---

## 框架包工程稳定化

- [框架包工程规范](10-EngineeringQuality/10-FrameworkPackageEngineeringStandards.md)：统一中文多行注释、源码目录、公开契约、临时代码审查及发布准备要求。
- [框架包结构优化盘点](10-EngineeringQuality/19-FrameworkPackageOptimizationAudit.md)：首发候选缺口、其余包的优化工作线与逐批验收项。
- [Core 包稳定化与发布推进记录](10-EngineeringQuality/11-CorePackageStabilization.md)：首个试点的事实清单、分阶段验收、已执行结果与剩余发布缺口。
- [Core 职责归属与补强审计](10-EngineeringQuality/16-CoreResponsibilityAudit.md)：基于生产使用方区分稳定基础、兼容面与待评审能力，并列出发版前工单。
- [Pipeline 职责与公开契约盘点](10-EngineeringQuality/17-PipelineContractAudit.md)：对照生产调用、运行契约与测试，拆分首批行为基线、源码规范化和候选验收。
- [业务状态与执行职责规范](10-EngineeringQuality/12-BusinessStateAndExecutionBoundaries.md)：状态、推进、所有者及可选同步适配边界，完整状态与局部快照区分，Motion 实例核对及声明式检查分批路线。

本文档作为设计文档索引维护，目录、源码入口和专题关系应随源码结构与能力边界同步演进。
