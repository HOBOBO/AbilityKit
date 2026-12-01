# 11.1 文档治理路线图：源码覆盖、设计意图与流程图规范

> 文档类型：演进计划与历史治理记录
> 本轮整理基线：2026-11-24，仅核对文档结构与入口；下文历史批次保留各自日期、范围和证据含义。
>
> 文档制度、设计与使用文档分工、写作模板及验收规则统一见[文档体系与维护规范](10-EngineeringQuality/20-DocumentationSystemStandard.md)。本文维护实施顺序、覆盖矩阵和历史记录，不表示全仓正文已完成当前版本核校。本轮执行范围见[第 10 节](#10-文档体系分层整理2026-11-24)。

---

## 1. 总目标

`Docs/design` 不只追求“有文档”，而是要求每篇设计文档都能回答读者最关心的五个问题：

| 问题 | 文档必须给出的答案 |
|------|--------------------|
| 这个模块解决什么问题 | 描述业务痛点、工程痛点和框架边界 |
| 为什么这样设计 | 说明核心抽象、生命周期、依赖方向和取舍 |
| 源码从哪里进入 | 列出 Unity package、.NET project、Demo、测试或 Server 入口 |
| 运行时怎么流动 | 至少提供结构图、时序图、状态图或数据流图之一 |
| 理解如何被验证 | 给出源码阅读路径、运行命令、测试入口或调试观察点 |

---

## 2. 文档完成标准

每个模块完成时，至少满足以下标准：

| 标准 | 要求 |
|------|------|
| 源码驱动 | 以真实类、接口、方法和目录为依据，不保留过期伪 API |
| 设计意图 | 解释模块要解决的问题、为什么拆这些对象、为什么保持这些约束 |
| 生命周期 | 说明创建、注册、运行、销毁、回收、取消或清理流程 |
| 流程图 | 至少提供覆盖结构、关键运行流程和生命周期的图；简单模块可用表格替代低价值图 |
| 源码路径 | 标明核心源码、相关 Demo、验证测试或运行命令 |
| 可执行入口 | 至少提供最小接入示例、模式决策表、验证命令或可复制模板之一，并写清所有权与失败路径 |
| 风险边界 | 写清线程、确定性、GC、跨端、回滚、热更新或服务端边界 |
| 证据状态 | 区分源码事实、示例验证、测试覆盖、场景基线、批准预算和强制门禁 |
| 索引接入 | 更新 `00-index.md` 的文档定位、说明和版本记录 |
| 讲解接入 | 能从 `00-PresentationAndFeishuNavigation.md` 路由到高频主题；PPT 只引用飞书页面 URL，不依赖本地路径 |

### 2.1 文档类型与权威边界

类型、读者与权威正文的分工统一见[文档体系规范第 2–3 节](10-EngineeringQuality/20-DocumentationSystemStandard.md#2-按读者与契约所有权分工)。包内局部设计可以随包维护；仓库设计解释跨包关系，不复制第二份使用契约。

### 2.2 设计陈述的状态语言

正文区分规范约束、当前实现、示例策略、目标设计、已知限制与历史结论。类型和核校状态分别记录，具体要求见[文档体系规范第 3 节](10-EngineeringQuality/20-DocumentationSystemStandard.md#3-文档类型核校状态与事实语言)。历史验收仅对原日期、版本和环境有效。

### 2.3 单篇文档的最小结构

设计、包 README、使用指南与教程分别采用[文档体系规范第 4 节的模板](10-EngineeringQuality/20-DocumentationSystemStandard.md#4-最小结构与模板)，按复杂度裁剪。不得编造 owner、版本或证据，也不以模板齐全代替事实核校。

### 2.4 战斗工具集文档的特殊边界

战斗领域的价值来自多变性，文档不能因为多个示例具有相似代码形状，就默认存在一个应被抽取的通用应用层。正式设计应把内容分为三类：

| 复用性质 | 推荐归属 | 文档应说明的内容 |
|----------|----------|------------------|
| 行为语义稳定，可被不同玩法共同遵守 | Framework package | 稳定契约、生命周期、扩展点和失败语义 |
| 结构相似，但控制流和策略必然由项目修改 | Starter、Recipe 或示例源码 | 可复制的组织方式、替换点、项目接管后的所有权 |
| 依赖英雄、阵营、资源、结算、配置或表现规则 | 项目应用层 | 示例为何这样选择，以及其他项目不应照搬的部分 |

网络传输、序列化、连接和请求生命周期通常具有较强的协议稳定性，可以提供较完整的默认运行时；技能提交、Buff 调和、死亡复活、资源消耗、临时实体和战斗结算则经常是项目策略。后者只有在语义稳定、依赖可反转，并至少被第二类非同构玩法验证后，才适合晋升为框架能力。文档不得把“缺少统一 MOBA 应用层包”记录为天然缺口，也不得以减少接入代码为理由制造无法裁剪的公共编排器。

---

## 3. 总体治理顺序与覆盖矩阵

```mermaid
flowchart TD
    A[概览与源码地图] --> B[Core 与 World DI]
    B --> C[World 与 Host]
    C --> D[ECS 与系统调度]
    D --> E[同步、快照、回放]
    E --> F[Triggering、Pipeline、Ability]
    F --> G[Combat 领域模块]
    G --> H[配置、代码生成、Luban]
    H --> I[表现层与 Demo]
    I --> J[Orleans 服务端]
    J --> K[工程质量、测试、验收]

    A -. 基础覆盖 .-> E
    E -. 同步覆盖 .-> I
    I -. 示例覆盖 .-> K
    K -. 验收覆盖 .-> A
```

这组治理顺序遵循依赖方向：底座文档定义术语和生命周期，运行时文档解释装配与 Tick，玩法文档解释可组合能力，示例与服务端文档验证跨端落地。新文档可以引用前置概念，避免每篇都重复解释基础设施。

### 3.1 当前审计口径

以下为此前治理批次的历史基线：当时对 `Docs/design` 的 118 篇 Markdown 做结构盘点，并反向核对 `Unity/Packages`、`src`、`Server/Orleans`、测试工程和实际调用。该数量不代表当前文档规模，本轮盘点见第 10 节。篇幅、标题数量和 Mermaid 数量只用于发现候选，不直接决定文档质量；最终结论以源码契约、生产采用、生命周期、失败路径和验证证据为准。

缺口统一分为六类，避免把“未出现 package 名称”误判为“没有设计”：

| 缺口类型 | 判定方式 | 处置原则 |
|----------|----------|----------|
| canonical 缺失 | 能力有源码和采用入口，但 `Docs/design` 没有稳定专题 | 新建或并入最接近的能力地图 |
| 导航缺失 | package 内已有较完整设计，但总索引和阅读路径不可达 | 保留权威正文，补 canonical 导航和证据摘要 |
| 证据缺失 | 文档有设计说明，但没有测试、Smoke、生产调用或成熟度声明 | 补证据状态，不把“实现存在”写成“生产成熟” |
| 事实漂移 | 文档中的类型、流程、默认实现或失败语义与源码不一致 | 优先修正文档；若源码本身有缺陷，明确记录而不虚构能力 |
| 主题重叠 | 稳定设计、阶段计划和复盘材料描述同一主题 | 稳定契约留 canonical，阶段材料归档或降级为历史记录 |
| 索引治理 | 漏收录、重复编号、源码入口缺项或说明过期 | 限定修改索引，避免借机重排无关文档 |

### 3.2 证据成熟度

每个能力域按下列层级声明当前事实。高层级必须包含低层级的可追溯入口，但不能用单元测试替代生产采用，也不能用 Demo 运行替代发布门禁。

| 等级 | 可声明事实 | 不可外推的结论 |
|------|------------|----------------|
| E0 源码 | 类型和实现存在，可定位构建入口 | 已被采用、已稳定 |
| E1 示例 | Samples、Editor 或 Demo 有真实调用 | 生产默认、跨端可用 |
| E2 生产接入 | 业务运行时或服务端主链路采用 | 已覆盖失败和回归 |
| E3 自动测试 | 单元、契约或本地回环测试可执行 | 已通过真实部署和弱网验证 |
| E4 场景验收 | Smoke、Acceptance 或可复现 artifact 覆盖链路 | 已建立预算或发布阻断 |
| E5 发布门禁 | 基线、预算、CI 阻断和回滚责任明确 | 不代表未来版本无需复核 |

文档治理按覆盖范围记录，不以对话阶段或临时任务状态作为长期索引：

| 覆盖域 | 代表文档 | 源码验证重点 |
|------|------------|--------------|
| 入门与结构 | `01-OverviewAndGettingStarted/00-AbilityKitCapabilityMap.md`、`03-QuickStart.md`、`04-ProjectStructure.md` | Unity package、`src` 工程、Server/Orleans、Console Demo、构建与测试入口 |
| 网络同步 | `07-NetworkSynchronization` 全部 10 篇 | 同步 Profile 与远端能力、帧/状态同步、Q32.32 FrameTime、预测/回滚/表现重整、FrameRecord/Smoke/CI、线性 facade 与阶段化 Flow、可靠事件 checkpoint/baseline、双连接所有权和 transport 边界 |
| 玩法运行时 | `08-GameplayModules/06-DamageCalculation.md`、`07-TargetingSystem.md`、`08-PipelineAndAbilityRuntime.md` | Dataflow 与 Damage 的异形输入输出、Targeting 稳定排序、Pipeline run 隔离、Ability/MOBA 特化边界 |
| 独立基础设施 | package 内 Dataflow、HotReload、Network SDK、Threading 设计文档；前三者已作为包内 canonical 接入总索引 | package 文档与源码一致性、外部消费者、世界状态所有权、并发/确定性、测试成熟度 |
| Editor 可解释化与质量工具 | package 内 Ability Explain、Ability TestKit、Analyzer、BaseEditor、ActionEditorImpl canonical 与 Ability Explain Mock Sample | 静态注册和窗口生命周期、测试 Harness 所有权、Unity/Roslyn 诊断分工、Builder/legacy 边界、authoring-to-runtime 支持矩阵与 E0-E5 证据 |
| 配置与数据工具 | `05-CommonModules/04-ConfigurationSystem.md`、`07-CodeGenAndLubanProductionPipeline.md`、`08-ActionTimelineDataAndPlayback.md`、`09-ExcelScriptableObjectSync.md` | 运行时配置、生成发布、时间线协议和 Editor 双向同步的职责隔离、失败传播与验证门禁 |
| 示例体系 | `09-ImplementationExamples/02-ET Demo Analysis.md`、`03-MOBA Demo Analysis.md`、`04-Shooter Demo 与 Orleans Smoke.md` | ET Scene/Component/System、MOBA Blueprint/Bootstrap、Shooter Svelto runtime、Orleans smoke |
| 质量、采用与性能 | `10-EngineeringQuality/01-TestingWorkflow.md`、`04-CompanyAdoptionAndModuleGovernance.md`、`05-CrossModulePerformanceAndHotPathGovernance.md`、本文 | 测试门禁、成熟度证据、owner/rollback、benchmark artifact、预算与门禁晋升、阶段计划归档 |
| 内训与发布 | `00-PresentationAndFeishuNavigation.md`、`FeishuOfflineExportGuide.md` | PPT 阶段路由、示例展示定位、图片选择、飞书 URL 映射与点击验收 |

```mermaid
flowchart LR
    Foundation[入门结构] --> Sync[同步回放会话]
    Sync --> Examples[示例总览]
    Examples --> Quality[质量与测试]
    Quality --> Check[格式与图表检查]
    Check --> DeepDive[专题深潜]
```

---

## 4. 模块批次计划

以下 Batch 0-12 是按依赖域组织的长期覆盖基线，不表示当前仍需从 Batch 0 顺序重做。当前增量工作以第 5 节的 P0-P2 审计矩阵为准；完成后回填对应能力域、索引和版本记录。

### 4.1 Batch 0：流程图健康检查与文档规范

| 项目 | 内容 |
|------|------|
| 目标 | 修复明显显示异常的流程图和旧 ASCII 图，建立统一写法 |
| 源码目录 | 不读源码，优先扫描 `Docs/design` |
| 目标文档 | `00-index.md`、本文、已有旧文档中的 Mermaid 和 ASCII 图 |
| 必画图 | 文档补全总路线图、流程图修复流程图、文档验收流程图 |
| 重点问题 | Mermaid 是否含未转义泛型、裸反斜杠换行、过宽节点、ASCII 箱线图 |
| 验收方式 | `git diff --check`，抽样阅读 Mermaid 语法，确认链接入口存在 |

```mermaid
flowchart LR
    Scan[扫描 Markdown] --> Risk[标记风险图]
    Risk --> Fix[修复 Mermaid 或替换 ASCII]
    Fix --> Review[人工阅读语法]
    Review --> Check[格式检查]
```

### 4.2 Batch 1：概览、项目结构与源码入口

| 项目 | 内容 |
|------|------|
| 目标 | 说明 AbilityKit 是什么、源码在哪里、怎么运行、源码入口在哪里 |
| 源码目录 | `Unity/Packages`、`src`、`Server/Orleans`、`LubanConfig` |
| 目标文档 | `01-OverviewAndGettingStarted`、`00-Prologue.md`、`00-index.md` |
| 必画图 | 仓库结构图、包依赖图、Demo 启动路径图、源码路径图 |
| 设计意图 | 为什么源码集中在 Unity package，为什么保留 .NET project，为什么 Demo 和 Server 分层 |
| 验收方式 | 文档能支撑 build、Console Demo、至少一个测试入口的独立验证 |

### 4.3 Batch 2：Core 与通用基础设施

| 项目 | 内容 |
|------|------|
| 目标 | 覆盖事件、对象池、日志、标识、数值、配置基础能力 |
| 源码目录 | `Unity/Packages/com.abilitykit.core/Runtime` |
| 目标文档 | `05-CommonModules/01-EventSystem.md`、`02-ObjectPool.md`、`04-ConfigurationSystem.md`、Core 数值专题 |
| 必画图 | 事件派发时序图、对象池生命周期图、配置 provider 仲裁图、标识映射图 |
| 设计意图 | 降低 GC、统一事件解耦、稳定字符串 ID、支持配置覆盖和调试统计 |
| 验收方式 | 文档中的 API 与源码签名一致，移除 `Rent/Return`、`ITimerHandle` 等过期伪接口 |

### 4.4 Batch 3：World DI 与逻辑世界

| 项目 | 内容 |
|------|------|
| 目标 | 解释世界级依赖注入、世界生命周期、服务作用域和系统协作 |
| 源码目录 | `Unity/Packages/com.abilitykit.world.di/Runtime`、`Unity/Packages/com.abilitykit.world.ecs/Runtime` |
| 目标文档 | `02-LogicalWorldDesign/01-WorldOverview.md` 到 `05-ServiceContainer.md` |
| 必画图 | World 创建流程、Container/Scope 解析链路、System Tick 顺序、服务生命周期状态图 |
| 设计意图 | 为什么按 World 隔离服务，为什么需要 Scoped，如何避免跨战斗污染 |
| 验收方式 | 能从文档追到 `WorldContainer`、`WorldScope`、`WorldClock` 和系统注册入口 |

### 4.5 Batch 4：Host 运行时与扩展模块

| 项目 | 内容 |
|------|------|
| 目标 | 解释 HostRuntime 如何管理多世界、连接、广播、Tick 和扩展模块 |
| 源码目录 | `Unity/Packages/com.abilitykit.host/Runtime`、`Unity/Packages/com.abilitykit.host.extension/Runtime` |
| 目标文档 | `03-LogicalWorldHostDesign/01-HostRuntime.md` 到 `03-WorldManager.md` |
| 必画图 | HostRuntime Tick 时序图、World 创建销毁图、连接广播图、Blueprint/Module 装配图 |
| 设计意图 | 为什么 Host 不直接承载具体玩法，为什么通过 Hook/Feature/Module 扩展 |
| 验收方式 | 文档能解释 Demo 和 Orleans 如何复用同一 Host 抽象 |

### 4.6 Batch 5：ECS 适配与查询模型

| 项目 | 内容 |
|------|------|
| 目标 | 解释 AbilityKit 自有 ECS、Entitas、Svelto 三种模型的定位和取舍 |
| 源码目录 | `Unity/Packages/com.abilitykit.world.ecs/Runtime`、`com.abilitykit.world.entitas`、`com.abilitykit.world.svelto` |
| 目标文档 | `06-ECSArchitecture` 全目录 |
| 必画图 | EntityWorld 存储结构图、QueryImpl 流程图、Entitas 生命周期图、Svelto 提交流程图 |
| 设计意图 | 为什么保留多 ECS 适配，何时用轻量世界，何时接 Entitas 或 Svelto |
| 验收方式 | 文档能支撑查询模型选择，并解释 snapshot 遍历和版本校验 |

### 4.7 Batch 6：同步、快照、回滚与回放

| 项目 | 内容 |
|------|------|
| 目标 | 把多人同步链路拆成输入帧、快照、状态同步、预测回滚、录制回放 |
| 源码目录 | `com.abilitykit.world.framesync`、`com.abilitykit.world.snapshot`、`com.abilitykit.world.statesync`、`com.abilitykit.record`、`com.abilitykit.protocol` |
| 目标文档 | `07-NetworkSynchronization` 全目录 |
| 必画图 | 输入帧聚合图、快照封包图、预测回滚状态图、回放轨道图、重连恢复图 |
| 设计意图 | 为什么把输入、状态、表现分开，如何兼顾确定性、弱网、重连和验收 |
| 验收方式 | 能追踪一次客户端输入从采集到服务端推进再到表现层应用的完整链路 |

### 4.8 Batch 7：Triggering、Pipeline 与 Ability 核心玩法

| 项目 | 内容 |
|------|------|
| 目标 | 解释事件触发、条件判断、动作计划、技能阶段和运行上下文 |
| 源码目录 | `com.abilitykit.triggering`、`com.abilitykit.pipeline`、`com.abilitykit.ability`、`src/AbilityKit.Triggering` |
| 目标文档 | `08-GameplayModules/00-GameplayCapabilityMap.md` 到 `03-BuffSystem.md`、`08-PipelineAndAbilityRuntime.md` |
| 当前状态 | canonical Pipeline/Ability 深潜已建立；后续按测试、API 和示例变化持续校验 |
| 必画图 | TriggerPlan 执行图、条件表达式图、Pipeline 阶段图、Buff 生命周期图 |
| 设计意图 | 为什么用数据化 Plan，为什么用阶段管线，如何支持热更新、回放和测试 |
| 验收方式 | 文档能解释一个技能输入如何变成触发计划、效果执行和表现提示，并区分通用 Pipeline、Ability 服务与 MOBA runner |

### 4.9 Batch 8：Combat 领域模块

| 项目 | 内容 |
|------|------|
| 目标 | 覆盖目标搜索、投射物、伤害、实体索引、技能库、移动等战斗领域模块 |
| 源码目录 | `com.abilitykit.combat.*` |
| 目标文档 | `08-GameplayModules/04-ProjectileSystem.md` 到 `10-MotionPipeline.md` |
| 当前状态 | 12 篇玩法专题已正式化；Batch S 再复核 Targeting、Pipeline/Ability、Entity/Skill 索引、Motion 与 GameplayTags，校正融合路径、事件/清理、非事务索引、固定步长和目录协议边界；6 个聚焦工程当次共 `87/87`，Unity Editor 未重跑 |
| 必画图 | Targeting 管线图、Projectile 命中图、Damage Pipeline 图、实体索引更新图、移动来源合成图 |
| 设计意图 | 为什么把领域能力拆小包，如何组合成 MOBA/Shooter 不同战斗模型 |
| 验收方式 | 能通过文档追踪一次命中：搜索目标、生成投射物、命中判定、伤害结算、快照输出 |

### 4.10 Batch 9：配置、代码生成与数据链路

| 项目 | 内容 |
|------|------|
| 目标 | 区分运行时配置、CodeGen/Luban 生产链、ActionTimeline 协议与 Excel-ScriptableObject 编辑器同步 |
| 源码目录 | `Unity/Packages/com.abilitykit.ability`、`com.abilitykit.demo.moba.codegen`、`com.abilitykit.actionschema`、`com.abilitykit.excel-sync`、`LubanConfig`、Demo Configs |
| 目标文档 | `05-CommonModules/04-ConfigurationSystem.md`、`07-CodeGenAndLubanProductionPipeline.md`、`08-ActionTimelineDataAndPlayback.md`、`09-ExcelScriptableObjectSync.md` |
| 当前状态 | 四条 canonical 保留各自范围；2026-11-25 的 D4 增量核校见批次记录第 16–18 节：补 Timeline/Excel/Config 包内使用分工，更新 Config 双事件通道、输入与身份，以及现行 CodeGen/Luban 发布链；局部 E3 和只读一致性有当次证据，完整 gate / Unity / 发布未覆盖 |
| 必画图 | 配置生成/加载图、时间线导出播放图、Excel 导入和三方冲突图 |
| 设计意图 | 避免把同名 Schema 或 Editor 工具误认为运行时配置能力，明确各数据资产的权威源、提交边界和失败传播 |
| 验收方式 | 能分别追踪运行时配置发布、logic JSON 导出播放和 Excel 双向同步，并定位每条链的测试与成熟度缺口 |

### 4.11 Batch 10：表现层、Demo 与工程示例

| 项目 | 内容 |
|------|------|
| 目标 | 解释逻辑表现分离、ViewEvent、Snapshot Dispatch、Console/MOBA/Shooter/ET Demo |
| 源码目录 | `com.abilitykit.demo.*`、`src/AbilityKit.Demo.*`、`Docs/design/09-ImplementationExamples` |
| 目标文档 | `04-PresentationLayerDesign`、`09-ImplementationExamples` |
| 当前状态 | 表现层 4 篇与顶层示例 4 篇已于 2026-08-15 正式化：公共路由、客户端宿主、项目表现/同步策略和示例验收分层；Console、ET、MOBA、Shooter 的现行源码入口与 E0-E5 证据边界已校正 |
| 必画图 | ViewEvent 转译图、Snapshot 分发图、Demo 启动图、跨平台适配图 |
| 设计意图 | 为什么表现层只消费事件和快照，如何支持 Unity、Console、ET、Server smoke 共用逻辑 |
| 验收方式 | 文档能解释同一个逻辑结果如何在不同端表现，并指出各端适配代码入口 |

### 4.12 Batch 11：Orleans 服务端与 Smoke 验收

| 项目 | 内容 |
|------|------|
| 目标 | 解释 Gateway、RoomGrain、BattleHost、FrameSyncGrain、Shooter Smoke 验收 |
| 源码目录 | `Server/Orleans/src`、`Server/Orleans/tools` |
| 目标文档 | Shooter/Orleans 示例文档、`12-ServerArchitecture` 服务端架构专题 |
| 当前状态 | 2026-08-15 已正式化 8 篇主体：修正 staged loading 最后上报即时 commit 与 Tick 补偿、MOBA 默认双运行路线、Room 持久化幂等/回滚、Shooter 严格输入与 payload 模板优先级；补齐 WebSocket、storage fallback、placement、Admin 安全/运维和 E0-E5 证据边界 |
| 必画图 | 网关请求图、房间生命周期图、战斗宿主推进图、Smoke 验收图 |
| 设计意图 | 为什么服务端只通过协议和 Host 组合接入，如何保证可测和可恢复 |
| 验收方式 | 能根据文档跑 smoke 或理解 smoke 输出中的帧、hash、reconnect、late join 结果 |

### 4.13 Batch 12：工程质量、测试与发布验收

| 项目 | 内容 |
|------|------|
| 目标 | 统一测试、采用治理、性能证据、DemoHarness、Unity 自动化、Smoke 和文档检查 |
| 源码目录 | `src/*Tests`、`Server/Orleans/src/*Tests`、`tools`、`.github` |
| 目标文档 | `10-EngineeringQuality/01-TestingWorkflow.md`、`04-CompanyAdoptionAndModuleGovernance.md`、`05-CrossModulePerformanceAndHotPathGovernance.md`，文档检查和发布验收专题 |
| 当前状态 | 2026-08-15 已正式化 `10-EngineeringQuality` 全部 9 篇：统一 E0-E5、配置/runner/workflow 三层 gate 口径，校正 AI/Analysis、性能、Beta 发布和历史审计边界；通用性能预算、AI/Analysis 和 package 发布 E5 仍未落地 |
| 必画图 | 测试金字塔图、CI 验收图、成熟度状态图、性能门禁晋升图、文档检查图 |
| 设计意图 | 为什么把纯逻辑测试、场景证据、成熟度、预算和发布阻断分层，如何降低回归与采用风险 |
| 验收方式 | 文档列出每类变更应运行的门禁、采用证据和性能声明边界 |

### 4.14 持续复核批次：既有 canonical 与最新源码对齐

| 项目 | 内容 |
|------|------|
| 目标 | 周期性选择 1 到 2 篇既有 canonical，按最新源码、生产调用和测试证据修正契约漂移，而不是只做措辞润色 |
| 本轮源码目录 | `com.abilitykit.core/Runtime/Event`、`Runtime/Generic/StableStringIdRegistry.cs`、`Runtime/Pooling`、Ability Triggering 生产适配与 Foundation 样例 |
| 本轮目标文档 | `05-CommonModules/01-EventSystem.md`、`05-CommonModules/02-ObjectPool.md` |
| 当前状态 | 2026-08-15 已再次对齐源码：字符串 Publish 只释放一次；Event 有优先级/once/异常/释放 E3；ObjectPool 的 collection check 在所有构建生效，并有生命周期、引用身份、重复归还和 overflow E3 |
| 剩余缺口 | Event 仍缺 once 递归、snapshot 内退订、null 字符串所有权与线程边界；ObjectPool 仍缺回调异常、manager/scope/config、旧 release handle、PooledObject 副本与并发专项测试 |
| 验收方式 | Core 与引用样例工程构建、可用测试入口、Markdown/Mermaid/链接/fence 检查与限定路径 diff 审阅 |

持续复核不覆盖原有专题批次的历史状态。候选优先级由源码变更频率、生产调用深度、文档最后更新时间和独立测试缺口共同决定；发现状态传播、所有权、确定性或失败边界漂移时，应优先更新现有 canonical，不重复创建同主题文档。

Batch 12 的工程质量文档应覆盖测试流程与发布验收。可拆分的专题边界如下：

| 专题 | 内容边界 | 源码与脚本入口 |
|------|----------|----------------|
| 文档检查与发布验收 | Markdown fence、Mermaid 风险、索引定位、链接扫描、版本记录规范 | `Docs/design`、`.github`、现有验证脚本 |
| CI 分层 Job 设计 | fast/unit、matrix、smoke、nightly、artifact retention 的 job 拆分 | `.github/workflows`、`tools`、`Server/Orleans/tools` |

---

## 5. 当前优化矩阵与优先级

优先级由事实错误风险、生命周期/所有权风险、生产调用深度和读者阻塞程度共同决定。P0 修复会直接误导接入或掩盖失败边界的内容；P1 补 canonical、关键设计和证据；P2 处理实验性能力、历史材料和长期治理。

| 优先级 | 能力或文档 | 当前证据与发现 | 处置 | 单篇验收重点 |
|--------|------------|----------------|------|--------------|
| P1 | 战斗工具集定位与应用层边界 | Batch F/Q/R/S/Z 已覆盖顶层定位、能力地图、MOBA 导航和 12 篇玩法专题；Batch Z 进一步按源码闭合 Targeting Builder 租约、Pipeline 失败清理、索引部分提交、Motion 外部副作用、Continuous Clear、GameplayTags 目录代际与 Behavior 重入边界，统一 Battle Application 仍不作为默认目标 | 文档正式化基线已完成；下一步把已记录的失败矩阵转成契约测试，并补 GameplayTags 原子目录、Motion 外部碰撞/回滚与跨原语关闭协议的集成验证 | 不把示例类型写成框架公共 DTO，不因代码形状相似而假设通用应用层；能力下沉必须说明语义、依赖、所有权和第二类非同构玩法验证 |
| P1 | CommonModules 与配置生产链 | 9 篇 canonical 已正式化：Event/ObjectPool/Flow 旧测试事实已纠正，Timer/HFSM 明确宿主与项目责任，ConfigDatabase 修正为 factory-first，CodeGen 按现存 MOBA 专用包重写，ActionTimeline/Excel Sync 保留 Editor/最小协议边界 | 文档基线已完成；2026-11-25 D4 已核对现行 CodeGen 路径、退出码/staging/恢复并完成限定契约验证；后续保留完整 gate、交付 DLL 对应关系、Unity/独立安装与业务验收 | 不把 MOBA manifest、Luban 表目录或 handler/phase 下沉为框架默认；实现、消费者、契约测试、运行验收和持续门禁分级声明 |
| P1 | 表现层与顶层示例 | Batch H/X 已复核表现 canonical 与项目深潜：通用 Snapshot routing 的空 Dispose、回调重入、非事务 Build，MOBA adapter/Binder ownership 与 emitter 门禁，Shooter full/delta 投影和静态/PlayMode/remote 宿主差异已按源码记录 | 优先补 dispatcher decoder/异常/同 order/回调退订/部分构建测试、MOBA Router manifest/空构建/buffer drain 测试，并闭环 Shooter remote client session/presentation teardown；ET 独立 E3 与新 Unity artifact 另行推进 | 不把 MOBA/Shooter 策略外推为框架应用套件，不把 GameObject/DOTS 切换写成跨平台完成，不把 `IDisposable` 类型存在写成整图自动回收；E0-E5 按对象和宿主声明 |
| P1 | Orleans 服务端与 Shooter Smoke | Batch U/V 已复核服务端、Session、MOBA 联机及 Shooter 服务端/Smoke：规范身份为 `battle`、MOBA 唯一 FrameSync，Shooter 默认 StateSync/2 人/30 帧 full；默认单进程 runner 仅登录一个账号，双本地模拟玩家不能替代第二名 Room 成员 | 下一步实现外部 store 与 placement、Admin 鉴权和真实运维执行器；为跨 Grain/store 遗弃清理补 attempt/死信/人工补偿；修复或显式配置 Shooter 单进程 Smoke 的两人开战前置，并以新 artifact 更新 E4 | 不把路径/catalog 身份当持久化身份，不把 timer 重试写成事务，不把断线写成 Leave，不把模板/Profile/controller 合并，不把 E3 harness 或本地 payload 写成 E4/E5 |
| P0 | Network SDK 与 transport | package canonical 与接入指南已修正并进入总索引；SDK 有 E2 消费者和 E3 契约测试，TCP 是 E2/E4 主链，InMemory/LiteNet/WebSocket 仅有 E0 实现与 E3 局部回环 | 文档基线已完成；下一步补 WebSocket Gateway 启动注册、LiteNet 服务端、transport 专项矩阵、真实弱网/跨平台与 E5 门禁 | Builder/Client 所有权、延迟 transport、Tick/Dispose、dispatcher/payload、TCP 默认、扩展 transport 的服务端与采用边界 |
| P1 | HotReload | Batch AD 已完成 Runtime P0 收敛：候选 Install/Initialize 失败不提交，生命周期异常可观测；world 按实例弱键隔离，支持显式/自动释放；overlay 每版本隔离，static callback 按 id 管理；专项测试 `13/13` | 下一步补稳定阶段结果 DTO、Entry 补偿/重建策略、overlay 实例释放协议、world safe-point 调度与 Unity/程序集卸载场景验证 | 不把候选提交隔离写成任意业务副作用事务，不把全局单飞门禁写成 Tick 并发安全，不把 Runtime E3 外推为 Editor/联机/发布 E4 |
| P1 | Dataflow | Batch AE 已收敛末阶段 Abort、部分输出/失败阶段身份、执行快照、批量原子校验、Builder 结构快照、typed slot、Clear/Reset、Composite 回灌与 Damage `_result` 数据竞争；Dataflow `20/20`、Damage `5/5` | 下一步补 Unity package/场景验证、null output 与 Damage 普通 Context 误用，明确列表冻结/并发修改策略，并建立 trace、性能预算和持续门禁 | 不把执行快照写成集合线程安全，不把 Processor 浅共享写成深克隆，不把 Runtime 局部 E3 外推为 Unity/生产 E4/E5 |
| P1 | Behavior 与 GameplayTags | Batch Z 已复核 Manager 反向 live-list 重入、创建/释放回调异常、Paused 批量关闭和直接 Pipeline Phase 所有权；GameplayTags 的越界正 Id、Reset 静默别名、JSON parent 字段不对称、byte 计数尾数据及四类反序列化部分提交已按源码记录；BTCore `3/3`、Behavior lifecycle `2/2`、GameplayTags `2/2` 均只覆盖局部契约 | 固化 Behavior 重入与 Shutdown；优先修复 GameplayTags JSON 往返和网络容量格式，补 Query/Requirements、引用计数、目录 merge/replace、事件与序列化专项测试，再建立性能和 E5 门禁 | 包、.NET 镜像、Demo/生产调用、生命周期/所有权、契约测试和成熟度声明一致 |
| P1 | 同步 Profile、能力协商、可靠事件与会话恢复 | Batch M/V/W 已正式化同步专题；Batch AC 进一步关闭 `PredictionCoordinator` 同帧重演、时间线残留和可变引用浅复制，公共接口收敛为单命令/帧批次处理、服务器快照和 Reset | 补服务端声明到客户端 controller 的版本兼容 E2E；闭环 checkpoint store/flush/circuit/baseline/reconnect 所有权，建立完整战斗确定性矩阵与非 TCP E2E | 不把能力协商或恢复 runtime 写成统一业务算法，不从模板名猜客户端算法，不把 facade 强推给复杂房间状态机，不把帧时钟定点化外推为全战斗逐位确定，不把 E3 当 E4/E5 |
| P1 | Shooter 项目级战斗应用组合 | Batch N/V/W 已正式化并复核 Shooter：runtime、快照、同步、双连接、表现、玩法和多进程证据已闭环；产品默认 AuthoritativeInterpolation 与 registry `Unspecified` 兼容分支已分离，默认要求两名 Room 成员全员 ready | 补 battle handle recovery runtime 的显式 teardown/reset、容量静默截断诊断、observer state 主动逐出、表现/SessionHost 生命周期与跨平台确定性矩阵；先关闭默认单进程 Smoke 一账号与两人 Room 前置不一致，再以新 artifact 更新 E4 | 不把 Shooter facade/controller/Room flow/full-state handler/玩法 step order 下沉为框架统一应用层，不把本地模拟玩家写成 Room 成员，不把 workflow 入口写成当次 E4，不把局部 E3 写成多进程 E4 |
| P1 | MOBA 项目应用组合与运行时所有权 | Batch O/P 已正式化 19 篇深潜：World/Input/Skill/Config/Entity/Buff/Projectile/Damage/Snapshot/Trigger/Continuous、DI、六英雄、Room/Session、Motion/Summon、SkillFlow、Runtime 和 Console 的项目边界、retain/transaction/teardown 与 Strict validation 已按当前工作区校正 | 修复 trigger `10060201` 的 SpawnArea duration/delay 配置阻断；补 Buff 行为绑定恢复、Actor 外部副作用事务、Projectile 端到端退出、Feature attach transaction、Console 唯一 view tick、PlanAction/Phase 全矩阵与真实 World/Unity/Smoke 回归 | 不把 MOBA Blueprint/facade/DSL/system order/英雄 schema 当框架默认，不恢复 Assets/package 双资源根，不把 ownership fixture 当完整玩法 E3，不把独立工程通过合并成主 World 通过，不绕过 BootstrapStrict 配置错误 |
| P1 | 工程质量目录治理 | Batch T/V 已复核工程质量与示例工业化；MOBA Program 和脚本默认均为 `frame-sync-authority`，`moba-smoke` 有真实 workflow job，`moba-multiprocess` 只有 gate catalog 声明；Shooter Smoke 继续按 runner、artifact 与 job 分层 | CodeGen 历史失效路径已非现状，见 D4 第 18 节；另核实实际 CI 接线与 artifact，再决定 multiprocess 的 E5 预算及 workflow；关闭 Shooter 单进程默认开战前置；补 AI canonical fixture、Analysis validator、通用性能 budget 和 package 发布/撤回 workflow | 不把 `ciPolicy`、默认参数、宽松展示消费、measurement、candidate dry-run 或局部 E3 外推为 E5；不把 host/client 进程隔离写成双客户端进程 |
| P1 | 逻辑世界、基础 ECS、World DI 与 Host 生命周期 | 8 篇 canonical 已按 2026-08-16 源码正式化：最小 IWorld、多 ECS 适配、容器、Host/Module 所有权和 WorldManager 失败矩阵已分层；ECS/Entitas 仅 E2，World DI 31 项局部 E3 未接 E5，Host 8 项由 core-stability 编排 | Batch K 文档基线已完成；下一步修复 Invalid/Has/容量/child id 一致性，补 WorldManager 与 Host 生命周期矩阵、模块安装事务和统一关闭所有权测试 | 不把可选 Entitas、MOBA order 或 Shooter 模块组合写成框架统一应用层；不把构建、相邻集成测试或局部 workflow 外推为全部生命周期契约 |
| P1 | ECS 适配、查询与空间模拟基础设施 | Batch L 已正式化 8 篇 canonical：基础 ECS/Entitas/Svelto 与查询分工、Collision/Grid Navigation/Shooter RVO 的实现、消费者和证据边界已闭环；Collision 13/13 具 core-stability 接线，Navigation 5/5 为局部 E3，Runtime RVO 12/12 由 shooter-fast/regression 编排，Jobs Editor 测试未运行且未接 gate | 修复 ECS Invalid/Has/容量/层级一致性、Entitas/Svelto 失败释放；优先关闭 Grid 静默漏检/负坐标 key/层掩码冲突，再补导航半径与失败协议、Jobs 释放/诊断和真实性能预算 | 不把三种 ECS 写成透明后端，不把池化/Native/Strict float 写成零分配或跨平台逐位确定，不把项目消费者、未运行测试资产或局部 E5 外推为公共能力成熟度 |
| P2 | Threading | 包内 canonical 已增量补齐并纳入总索引；确认 `ThreadWorker` 空闲轮询、shutdown 可能遗留 pending task、优先级同毫秒不保证 FIFO，Fiber 的完成与等待语义存在实现风险；当前为 E0 独立/实验性基础设施 | 文档基线已完成；生产采用前修复唤醒、缩容、shutdown 与 Fiber 契约，补稳定消费者、并发/压力测试、性能预算和发布门禁 | 线程所有权、唤醒模型、队列语义、任务丢弃、Fiber 定义、Unity 主线程边界 |
| P2 | 包内设计与 canonical 关系 | Dataflow、HotReload、Network SDK、Threading、Behavior、GameplayTags、Ability Explain、Ability TestKit、Analyzer、BaseEditor 与 ActionEditorImpl 已建立 package canonical 或快速入口导航，并与跨模块专题分工 | Batch E1 导航基线已完成；后续按源码变化修正既有 canonical，只有跨域决策稳定后才新建专题 | 单一权威源、相对链接、更新责任、消费者证据和版本策略 |
| P2 | 其余 118 篇周期复核 | 词法扫描会误判简称、表格、CLI 和 schema 丰富文档 | 按源码变更、调用深度和证据缺口轮换复核，不按行数批量扩写 | 每轮 1-2 个能力域，限定 diff，保留审计记录 |

```mermaid
flowchart LR
    Audit[源码与证据审计] --> P0[P0 事实与高风险边界]
    P0 --> P1[P1 canonical 与可追溯性]
    P1 --> P2[P2 实验能力与历史治理]
    P2 --> Verify[链接 图表 格式与限定 diff]
    Verify --> Review[进入下一轮周期复核]
```

### 5.1 分批执行计划

| 批次 | 范围 | 预期产物 | 完成条件 |
|------|------|----------|----------|
| A | Network SDK、transport、总索引 | 已重写 SDK package canonical，修正三个扩展 transport README，并在现有多人指南上增量补齐服务端、平台与证据边界 | 文档基线已完成；Builder/Client 生命周期可追溯，链接可达，实现、局部测试、生产采用和服务端配套已分层 |
| B | HotReload | 已重写运行流程、生命周期、失败矩阵和源码阅读路径，并以包内 canonical 接入索引；后续转实现与测试治理 | 所有状态变化和异常吞掉位置可追溯；未实现回滚明确标缺口 |
| C | Dataflow | 已修正回灌语义，补齐 Damage/Samples、所有权、失败矩阵和 E1 成熟度，并以包内 canonical 接入总索引 | 文档基线已完成；异形管线与当前 `Execute` 一致，测试工程与专项覆盖范围已分层说明 |
| D | Threading、Behavior、GameplayTags、包内文档导航 | 文档基线已完成：8 篇包内/跨模块/索引/路线图文档已补生命周期、所有权、失败边界、消费者、源码入口与 E0-E5 证据分层 | package 与跨模块 canonical 导航可达；成熟度结论有源码/调用/测试入口支撑，且未把实现、专项测试、性能预算或发布门禁缺口描述为已完成 |
| E1 | Ability Explain、Ability TestKit、Analyzer、BaseEditor、ActionEditorImpl | 文档基线已完成：7 篇包内 README/Design/Sample 与索引、路线图共 9 篇文档完成源码、消费者、测试和跨包执行链比对 | canonical 导航和源码入口可达；静态生命周期、失败边界、局部 E2/E3 与未完成实现/门禁分层明确，不修改或回滚用户源码 |
| E2 | 工程质量、同步证据与历史材料 | 已完成 8 篇主体 Markdown 加总索引和路线图的事实复核：FrameSync Host/Relay 与 CatchUp 接线、Session 原子阶段、FrameRecord v4、MOBA/Shooter Smoke 拓扑与 CI policy、StateSyncPush 归属、Beta 当前风险、Analysis Artifact/FrameRecord/Smoke/CI 证据分层；阶段计划已改名为日期化历史审计并纳入索引 | Batch E2 已完成；Markdown-only 限定 diff、历史材料与稳定契约分离，最终执行链接、fence、Mermaid、源码入口、旧引用和 Git 格式校验 |
| E3 | StateSync、预测回滚、Replay 与 Shooter 客户端同步 | 已完成 6 篇主体 canonical 加总索引和路线图共 8 篇 Markdown 的源码、消费者、测试、Smoke/artifact 与 CI gate 复核；补齐双轨状态、hash/diff/压缩边界、三层预测、FrameRecord 版本兼容、本地校正、Hybrid 路由、full snapshot/reconnect/reliable event 与 E0-E5 证据 | Batch E3 文档修订完成；仅修改 Markdown，不恢复 `StateSlots.ComputeHash()`，不改源码、测试、脚本、CI 或 artifact；通用 replay/Reset、hash/diff 协议和占位压缩策略仍作为实现治理缺口保留 |
| E4 | 会话协调、同步 Adapter 边界与 Shooter 双连接网络链 | 已完成网络同步能力地图、会话协调、Shooter 网络模块、单机/多人逻辑流程、多进程故障矩阵 5 篇主体 canonical，加总索引和路线图共 7 篇 Markdown；修正 coordinator 实现面删除、Console Demo 自有 adapter、阶段化 Room flow、Room 控制连接与独立 battle transport、输入队列和 push 主线程应用，并分离 E3/E4/E5 证据 | Batch E4 文档修订完成；仅修改 Markdown，不触碰受保护的多人 SDK 指南，不改源码、测试、脚本、CI、日志、artifact 或二进制；旧实现路径和聚合 Room API 已清理，双连接身份/线程/所有权与真实 Smoke 日期边界明确 |
| F | 玩法模块与应用层边界 | 已完成 `08-GameplayModules` 的 12 篇主体专题，加总索引和路线图共 14 篇 Markdown；补齐公共契约/项目策略/MOBA 参考三层归属、E0-E5 证据和已知限制，修正 Continuous 包归属与三类测试事实 | Batch F 文档修订完成；Buff/技能应用层未被误提为框架默认，Continuous 默认管理器职责与 MOBA runtime 分层，E4/E5 未覆盖范围保留 |
| G | CommonModules 与配置生产链 | 已完成 `05-CommonModules` 全部 9 篇主体，加总索引和路线图共 11 篇 Markdown；统一机制/宿主/项目/示例分层，纠正 Event/ObjectPool/Flow/Config 事实，并重写 MOBA CodeGen/Luban 供应链 | Batch G 文档修订完成；不存在的通用 CodeGen 路径不再被写成能力，生成清单和应用行为保持项目所有，E0-E5 与未覆盖范围可追溯 |
| H | 表现层与顶层示例 | 已完成 `04-PresentationLayerDesign` 4 篇与 Console/ET/MOBA/Shooter 顶层 4 篇，加总索引和路线图共 10 篇 Markdown；补齐框架/宿主/项目/示例责任、生命周期、源码入口、E0-E5 和已知限制 | Batch H 文档修订完成；Console 输入走正式 Host request/response，MOBA 使用通用 SnapshotPipeline 加项目 registry，Shooter runner 能力与 E4 artifact/E5 gate 分离，ET 未被误写为具备独立 E3-E5 |
| I | Orleans 服务端与 Shooter Smoke | 已完成 `12-ServerArchitecture` 4 篇与 Shooter Overview/Gateway/Server/Smoke 4 篇，加总索引和路线图共 10 篇 Markdown；复核 Host/Gateway/Room/Battle/Adapter/Admin/Smoke 源码并修正关键事实漂移 | Batch I 文档修订完成；正式 TCP 与兼容直启分离，正常 commit 与 Tick 补偿分离，MOBA 双运行路线、Room commit、严格输入、模板 payload、world 清理、storage/placement/Admin/E0-E5 边界可追溯 |
| J | 工程质量、AI/Analysis 证据与发布治理 | 已完成 `10-EngineeringQuality` 全部 9 篇，加总索引和路线图共 11 篇 Markdown；复核 28 项 gate 配置、workflow 手写 job、Smoke 模板、性能 runner、AI 工具链、Analysis DTO/样例和 package 脚本 | Batch J 文档修订完成；配置意图、实际执行和最近运行证据分离，Runtime informational 与 Shooter 阈值阻断分离，AI/Analysis 最高局部 E3、Beta 无统一 E5、历史审计不替代 canonical |
| K | 逻辑世界、基础 ECS、World DI 与 Host 生命周期 | 已完成 `02-LogicalWorldDesign` 5 篇与 `03-LogicalWorldHostDesign` 3 篇，加总索引和路线图共 10 篇 Markdown；复核 World/ECS/Entitas/DI/Host 源码、消费者、测试工程与 gate 接线 | Batch K 文档修订完成；当前实现、规范目标和示例策略分离，生命周期/所有权/失败矩阵与 E0-E5 边界可追溯，未修改源码、测试、workflow 或 artifact |
| L | ECS 适配、查询与空间模拟基础设施 | 已完成 `06-ECSArchitecture` 5 篇与 FrameworkCore 的 Collision/Grid Navigation/Shooter RVO 3 篇，加总索引和路线图共 10 篇 Markdown；复核 ECS/Entitas/Svelto、查询、碰撞、寻路、RVO/Jobs 源码、消费者、测试和 workflow 接线 | Batch L 文档修订完成；当前实现/规范目标/示例策略与 E0-E5 分层可追溯，6.3 实现深潜和 6.5 选型总览职责分离，未修改源码、测试、workflow 或 artifact |
| M | 同步 Profile、能力协商、可靠事件与会话恢复 | 已完成 `07-NetworkSynchronization` 全部 10 篇，加总索引和路线图共 12 篇 Markdown；复核同步/快照/回滚/记录、Network SDK/Room、Room 服务端声明、Shooter/MOBA/Console 消费者和 workflow 接线 | Batch M 文档修订完成；当前实现/规范目标/项目策略、E0-E5、facade/Flow、checkpoint/baseline 与确定性范围可追溯；本轮 192 项聚焦 E3 通过，未修改源码、测试、workflow 或 artifact |
| N | Shooter runtime、同步、表现、玩法与多进程证据闭环 | 已完成 Shooter 剩余 11 篇深潜，加总索引和路线图共 13 篇 Markdown；复核 runtime/view/protocol/Orleans Smoke、测试工程和 workflow，统一项目示例定位、事实基线与 v3.0 | Batch N 文档修订完成；AOI 当前轮转、session descriptor、reliable checkpoint、双连接/pooled ownership、float/分配与 E3-E5 边界可追溯；本轮 515 项聚焦 E3 通过，未运行 multiprocess 或 Unity PlayMode，未修改源码、测试、workflow 或 artifact |
| O | MOBA 应用组合前半闭环与所有权 | 已完成 MOBA `01-08`、`10-11` 共 10 篇深潜，加总索引和路线图共 12 篇 Markdown；复核当前 dirty runtime/view 源码、四个 .NET 工程、Unity ownership artifact 与 gate 接线 | Batch O 文档修订完成；Buff/Projectile/Summon/Skill runtime ownership、Strict validation、GiveDamage/SpawnArea DSL 和框架/项目边界可追溯；主工程 279/305 并明确记录 26 项同源配置阻断，独立 .NET 161/161、ownership artifact 9/9，未修改源码/配置/测试/workflow |
| P | MOBA 应用组合后半闭环 | 已完成 MOBA `12-20` 共 9 篇深潜，加总索引和路线图共 11 篇 Markdown；复核 DI/Continuous、六英雄资源、Room/Session、Motion/Summon、触发链、SkillFlow、Runtime 与 Console 当前源码 | Batch P 文档修订完成；package 权威资源、墨子强化近战、完整 Room push/即时 commit、transport/teardown generation、Summon post-spawn transaction、共享双连接 StateSync 与应用层边界可追溯；保持主工程 279/305、独立 .NET 161/161 和 Unity ownership 9/9 分层，不修改源码/配置/测试/workflow |
| Q | 跨域导航、Continuous 与 FrameworkCore 旧基线复核 | 已完成能力地图、QuickStart、项目结构、玩法地图、Continuous、MOBA 总览/Trace、Behavior/Trace/Context 共 10 篇正文，加总索引和路线图共 12 篇 Markdown；复核公共包、MOBA 应用组合、Console 配置、独立测试工程和 Unity 历史 artifact | Batch Q 文档修订完成；六英雄、Console 279/305 与 Strict 配置阻断、Behavior 反向注册序/Q32.32/重入缺口、Continuous 注册补偿、Context 5/5 及 Trace/Unity 历史证据边界可追溯；本轮 Continuous 2/2、Context 5/5、BTCore 3/3、Behavior lifecycle 2/2，未重跑 Unity，不修改源码/配置/测试/workflow/artifact |
| R | 顶层定位与核心玩法旧基线复核 | 已完成序章、演示导航、框架定位、核心概念及 Skill/Triggering/Buff/Projectile/Attribute/Damage 共 10 篇正文，加总索引和路线图共 12 篇 Markdown；复核 Pipeline、Ability、Triggering、Attributes、Modifiers、Projectile、Damage 与 MOBA 应用源码 | Batch R 文档修订完成；阶段复用和 Shutdown、Observer 异常、Buff 提交后不回滚、Projectile 局部 rollback、AttributeId 注册表范围、通用 float 与 MOBA Fixed64 双伤害链均可追溯；本轮 7 个工程共 37/37，MOBA 主工程保持 279/305，Unity 9/9 仅引用 2026-08-15 artifact，未重跑 Unity，不修改源码/配置/测试/workflow/artifact |
| S | 玩法基础设施、同步历史与飞书发布复核 | 已完成 Targeting、Pipeline/Ability、Entity/Skill 索引、Motion、GameplayTags、同步历史审计和飞书指南 7 篇正文，加总索引与路线图共 9 篇 Markdown；逐项复核 Runtime、MOBA 消费者、测试、runner/gate/workflow 与发布脚本 | Batch S 文档修订完成；6 个 .NET 工程共 `87/87`，保留 warning；Unity 未重跑，MOBA 主工程保持 `279/305` 分层；Mermaid 和 Board 均 `630/630`，未修改源码、配置、测试或 workflow，飞书远端能力不外推为 E5 |
| T | 工程质量、AI/Analysis、性能与 package 发布复核 | 已完成 `10-EngineeringQuality/01-08` 共 8 篇 canonical，加总索引与路线图共 10 篇 Markdown；复核 gate runner/workflow、MOBA multiprocess、AI JSONL/模型执行、Benchmark、Analysis DTO/消费者和 `tools/publish` | Batch T 文档修订完成；Python `6/6`、AI C# `7/7`、Diagnostics `3/3`、Benchmark `24/24`；package JSON/cohort audit/8 包 candidate dry-run 通过；gate validator `166/168`，失败仅为两个 CodeGen 缺失路径；Unity、MOBA Smoke 与真实 benchmark 未重跑，不修改源码、配置、测试或 workflow |
| U | 服务端 Room 生命周期、同步默认与控制面复核 | 已完成 `12-ServerArchitecture/00-03`、Session、MOBA 联机、Shooter 服务端/多进程共 8 篇正文，加总索引与路线图共 10 篇 Markdown；复核 Room/Gateway/Battle/FrameSync、玩法 catalog、Smoke 脚本、Admin store 和新增契约测试 | Batch U 文档修订完成；`battle`/`moba` 身份、MOBA 唯一 FrameSync、Shooter 默认 StateSync/2 人/30 帧 full、断线非 Leave、owner 转移和 1 分钟遗弃清理可追溯；Gateway `162/162`、Grains `232/232`、Shooter Harness `33/33`、`vue-tsc --noEmit` 通过，Mermaid/Board `631/631`、链接/围栏 0；真实 Smoke、浏览器、Unity 未运行，不修改源码、配置、测试、workflow 或 artifact |
| V | 同步能力、MOBA/Shooter 默认路线与 Smoke 证据复核 | 已完成同步地图、FrameSync、多人 SDK 指南、测试流程、Shooter 顶层/总览/Gateway/Smoke 与示例工业化共 9 篇正文，加总索引与路线图共 11 篇 Markdown；复核 template catalog、Room capability resolver、客户端 controller、Room flow、Smoke runner/脚本、gate catalog 与 workflow | Batch V 文档修订完成；template/Profile/controller 三层、MOBA 默认 FrameSync 与 `moba-smoke` workflow、Shooter 默认 StateSync/2 人/30 帧 full 可追溯；记录默认单进程一账号无法由双本地玩家证明两名 Room 成员的 E4 风险；Network SDK `96/96`、Network Room `36/36` 与 Markdown 验收通过，真实 MOBA/Shooter Smoke、浏览器、Unity 未运行，不修改源码、配置、测试、workflow 或 artifact |
| W | 客户端同步、恢复 runtime 与记录证据闭环 | 已完成 StateSync、Rollback/Reconciliation、Replay/FrameRecord、Session 与 Shooter client/network/interpolation/multiprocess 共 10 篇正文，加总索引和路线图共 12 篇 Markdown；复核通用预测/状态槽位/快照消息、recovery coordinator/router/runtime、Shooter/MOBA 消费者、FrameRecord codec/tests/writer 与 workflow/artifact | Batch W 文档修订完成；同帧多命令 P0、浅复制、压缩标志断层、v1-v4 实现/v3-v4 E3、Manual/Automatic 采用矩阵、Shooter 默认/Unspecified、handle teardown 和 E4/E5 分层可追溯；StateSync `12/12`、FrameSync `18/18`、Network SDK `96/96`、Record `23/23`、Shooter 聚焦 `22/22` 通过，Shooter 全量 `481/490` 保留 9 项旧预期漂移；仅修改 Markdown，真实 Smoke、浏览器和 Unity 未运行，不新增 E4 |
| X | 表现投影与客户端宿主生命周期 | 已完成 `04-PresentationLayerDesign` 4 篇、Shooter runtime/snapshot/presentation/flow 4 篇与 MOBA Snapshot 共 9 篇正文，加总索引和路线图共 11 篇 Markdown；复核通用 routing、MOBA emitter/adapter、Shooter projection/binder/context/session/static host/remote launcher 当前源码 | Batch X 文档修订完成；dispatcher/pipeline 空或局部 Dispose、回调重入、Builder 部分装配、adapter/Binder owner、Shooter full/delta/Player 恢复、三条宿主 teardown 和 MOBA 成功后门禁/buffer drain 可追溯；Snapshot `7/7`、Shooter projection/runner `66/66`，历史 `489/489` 与 Batch W `481/490` 分层，真实 Smoke、浏览器和 Unity 未运行，不新增 E4 |
| Y | 通用运行时生命周期与重入边界 | 已完成 Common Event/ObjectPool/Timer/Flow/HFSM 5 篇与 HostRuntime/HostModules/WorldManager/ServiceContainer 4 篇正文，加总索引和路线图共 11 篇 Markdown；复核单池/调度/流程/状态机/Host/DI 的状态写入点、回调重入和异常后所有权 | Batch Y 文档修订完成；确认 null 事件 ID 不接管载荷并纠正 World 返回 ID 入表事实，补 once 单监听者重入、池与 DI 半完成对象、Timer 取消引用、Flow/HFSM 退出恢复、Hook live-list、模块装配/卸载失败域；Core `79/79`、Flow `2/2`、Host `8/8`、World DI `31/31`，HFSM Core 0 警告、Timer 0 错误/52 个既有警告；Unity 未运行，不修改源码、测试、配置、workflow 或 artifact，不新增 E4 |
| Z | 可组合战斗执行基础设施的生命周期与确定性 | 已完成玩法能力地图及 Targeting、Pipeline/Ability、Entity/Skill 索引、Motion、Continuous、GameplayTags、Behavior Tree 共 8 篇正文，加总索引和路线图共 10 篇 Markdown；复核池化 Builder、阶段列表、注册表、索引 bucket、运动 source、continuous runtime、标签句柄与行为 runtime 的提交点、所有权、live view、回调重入和清理责任 | Batch Z 文档修订完成；补 Targeting 值复制失权、Pipeline 清理泄漏窗口、索引部分回填与 stale bucket、Motion 回调失败、Continuous Clear 不终止、GameplayTags 代际别名和 Behavior 反向遍历重入/直接 Phase 清理边界；9 组聚焦测试共 `94/94`，SkillLibrary 构建 0 错误；Unity、浏览器和真实 Smoke 未运行，仅修改 Markdown，不修改源码、测试、配置、workflow 或 artifact，不新增 E4 |
| AA | 配置创作到运行时发布链 | 已完成 `05-CommonModules/04/07/08/09`、`08-GameplayModules/02` 与 MOBA `02/06/18` 共 8 篇正文，加总索引和路线图共 10 篇 Markdown；复核 ConfigDatabase/MobaConfigDatabase、Luban 导出与 Console 同步脚本、MOBA CodeGen/Analyzer、TriggerPlan JSON、ActionTimeline、Excel Sync、输入/生成门面和 SkillFlow builder/validator | Batch AA 文档修订完成；补全量与增量 reload 的提交/身份/通知异常、双 ConfigReloadBus 与 strict 参数漂移、SkillFlow 缓存不随 Version 失效、Timeline Q32.32/数组顺序/Clip identity、TriggerPlan `_recordsByTriggerId` 装载缺口与 RegisterAll handle 所有权、CodeGen gate 缺失路径及 validator 提前中止、Luban 原生退出码/staging、Excel baseline 元数据/批量非事务；Triggering `10/10` 等既有局部证据保持原等级，未运行 Unity、浏览器、真实 Smoke 或有效 `moba-codegen` E5，不新增 E4 |
| AB | 示例宿主与统一装配边界 | 已完成 Console、ET、MOBA、Shooter 顶层 4 篇，MOBA Overview/World/Console 深潜 3 篇与示例工业化 1 篇共 8 篇正文，加总索引和路线图共 10 篇 Markdown；复核 Unity Starter、launch intent、Profile/Catalog、Gameplay Bootstrap、package scene/root、Composition Builder、Build topology、Local headless、Console Bootstrapper 与 ET Driver 当前源码 | Batch AB 文档修订完成；公共选择协议与游戏专用 Root/入口分层，MOBA 单 Root 与 Shooter 双 Root 差异、双 intent 清理、无 generation 单槽、异步 scene load 未观测、Bootstrap/Root/Session/World teardown 责任、Console CLI 仅 Stop、ET Driver 清引用未显式销毁 World/Host 均可追溯；当前 Composition 属未提交工作区 E0，本批仅做静态文档/结构验证，未运行 Unity、浏览器、真实 Smoke，不新增 E4 |
| AC | StateSync 预测历史与快照所有权修复 | `PredictionCoordinator` 增加同帧 `ProcessInputs`，输入历史按原 Frame 批量重演并保留空输入帧；snapshot store 的 Record/Get 均返回隔离副本，引用槽位通过 `IStateSlotValueCloner` 显式复制；Reset/Dispose 清理完整时间线，旧 `RecordInput/AdvancePrediction/ExecuteRollback` 接口删除，补齐 `OnPredictionApplied` 帧级通知 | StateSync `20/20` 通过；覆盖同帧两命令、帧级通知、空输入帧、store Clear、读写隔离、未知引用失败和 OverwriteFrom 事务性。仅证明通用状态槽位协调器局部 E3，不替代 Host/业务 Provider、表现重整、跨端确定性或真实 Smoke |
| AD | HotReload 运行时所有权与失败收敛 | `HotReloadRuntime` 改为 staged candidate、实例弱键 WorldState、全局单飞与重入拒绝门禁；新增 `ReleaseWorld` 并由 proxy 在 world TearDown 自动触发；每版本独立 overlay，static registry 按 id 替换/移除并聚合失败；删除无扫描器的 `HotReloadStaticAttribute` 和 proxy 未消费 helper | 新增 `AbilityKit.HotReload.Tests` 并纳入解决方案，`13/13` 通过；覆盖成功替换、Install/Initialize/Uninstall/TearDown/reset 失败、相同 WorldId 隔离、显式/自动释放与聚合失败、overlay 移除、重复 static id 和重入。仅证明 Runtime 局部 E3；Entitas 包版本回退警告、Unity Editor 装载、Tick safe-point、程序集卸载和真实 Smoke 未解决 |
| AE | Dataflow 与 Damage 执行语义收敛 | Pipeline 修复末阶段 Abort，Abort/Failure 保留最后完成输出并记录失败阶段，执行使用 Processor 快照；批量追加先校验后提交，Builder 返回结构快照；Context 按 `(name,type)` 保存槽位且 Clear 动态派发 Reset；Composite 兼容回灌并复制数组；删除无消费者的通用领域槽位，Damage Processor 改用调用局部结果 | 新增 `AbilityKit.Dataflow.Tests` 并纳入解决方案，Dataflow `20/20`、Damage `5/5` 通过；覆盖同形/异形、Abort/Failure、执行快照、Builder/Clone/Composite、typed slot/Clear、Damage 八阶段/中止/并发隔离。删除 `DataflowSlots.Damage/Heal/Common` 是破坏性源码迁移；仅证明 Runtime 局部 E3，未运行 Unity、真实 Smoke 或性能门禁，Pipeline 列表与有状态 Processor 仍无并发安全承诺 |

历史 P4-P9 候选已并入上述持续复核机制：Core、Pipeline/Ability、配置工具链、Orleans 和发布治理均保留 canonical，后续按源码变化和证据缺口进入 P1 或 P2，不再使用只反映旧批次顺序的固定优先级。

---

## 6. 每篇设计文档模板

模板统一维护在[文档体系规范第 4.3 节](10-EngineeringQuality/20-DocumentationSystemStandard.md#43-仓库设计文档)。包使用文档采用相应使用指南模板，避免把设计文档的背景、实现分析和历史验收全部放进接入路径。

---

## 7. 流程图修复规范

`Docs/design` 中有两类高风险图：旧 ASCII 箱线图，以及 Mermaid 节点标签中包含裸泛型、反斜杠换行或过长文字的图。流程图按以下规则处理。

| 风险 | 处理方式 |
|------|----------|
| ASCII 箱线图过宽或错位 | 优先改成 Mermaid `flowchart`、`sequenceDiagram`、`stateDiagram-v2` 或表格 |
| 节点标签包含泛型尖括号 | 用文字替代泛型，或写成 `EventKey of Args`，避免裸 `<T>` |
| 节点标签包含反斜杠换行 | 改成短标签，详细解释放到图下正文 |
| 单个节点文字太长 | 拆成多个节点，或把说明移到表格 |
| Mermaid 方向不清 | 结构图用 `TB`，数据流和调用链用 `LR`，状态流转用 `stateDiagram-v2` |
| 时序涉及多个参与者 | 使用 `sequenceDiagram`，参与者命名保持短句 |

```mermaid
flowchart TD
    A[发现异常图] --> B{图的类型}
    B -->|ASCII 箱线图| C[改为 Mermaid 或表格]
    B -->|Mermaid 语法风险| D[缩短标签并移除特殊字符]
    B -->|过宽说明| E[拆节点或移到正文]
    C --> F[检查 Markdown 格式]
    D --> F
    E --> F
```

---

## 8. 设计意图检查清单

文档治理前先对源码提出这些问题：

| 维度 | 需要回答的问题 |
|------|----------------|
| 边界 | 这个模块负责什么，不负责什么 |
| 抽象 | 核心接口为什么是这个粒度，是否隐藏了可替换实现 |
| 生命周期 | 谁创建，谁持有，谁 Tick，谁 Dispose 或 Release |
| 数据流 | 数据从哪里进入，经过哪些对象，最终产生什么输出 |
| 扩展点 | 业务项目可以在哪里接入，哪些点不建议扩展 |
| 确定性 | 是否影响帧同步、回放、预测、回滚或 hash |
| 性能 | 是否涉及对象池、索引、snapshot、批处理或 GC 约束 |
| 跨端 | 是否同时服务 Unity、Console、ET、Server 或纯 .NET 测试 |
| 调试 | 出问题时看哪个日志、测试、快照、trace 或 smoke 输出 |

---

## 9. 执行节奏

文档治理按固定节奏推进：

```mermaid
sequenceDiagram
    participant Reader as 源码阅读
    participant Notes as 设计笔记
    participant Docs as 设计文档
    participant Diagrams as 流程图
    participant Check as 检查验收

    Reader->>Notes: 记录真实类、接口、流程和约束
    Notes->>Docs: 更新能力定位、源码入口和设计意图
    Docs->>Diagrams: 补结构图、时序图和状态图
    Diagrams->>Check: 检查 Mermaid 风险和 Markdown 格式
    Check-->>Reader: 进入目标模块
```

单次治理聚焦 1 到 2 个能力域，控制文档变更范围，避免源码依据变弱。治理结束时更新 `00-index.md` 的文档定位和版本记录。涉及已有未提交修改时，只做不冲突的索引接入；无法确认正文所有权时，不覆盖正文。

验收顺序固定为：

```mermaid
flowchart LR
    Diff[查看文档 diff] --> Fence[检查 Markdown fence]
    Fence --> Mermaid[检查 Mermaid 高风险写法]
    Mermaid --> Index[确认 00-index 定位]
    Index --> Version[追加版本记录]
    Version --> Whitespace[运行 git diff --check]
```

这条验收线本身也要保持源码驱动：如果某个文档新增了测试命令、smoke 字段或类名，必须能在真实工程、测试或脚本中找到对应入口。


## 10. 文档体系分层整理（2026-11-24）

本轮按“先完善全仓规范与入口，再逐包核校”推进。[首轮结构盘点与批次清单](../../plans/2026-11-24-DocumentationSystemInventory.md)记录包入口、正文目录、原有检查问题和后续范围。以下状态仅指本轮，不重写此前批次的历史结论。

| 批次 | 范围 | 状态与退出条件 |
| --- | --- | --- |
| D0 规范与入口 | 文档制度、模板、门户、包索引、设计索引和结构盘点 | 本轮交付；检查新增链接、原有问题基线与变更范围；正文未逐篇核校 |
| D1 基础包 | Core、Deterministic、World DI | 2026-11-24–25 完成入口与关键契约核校、完整示例及包外链接归位；历史专题未全部复核，独立安装未重跑，见批次记录第 7 节 |
| D2 技能与流程 | Continuous、Triggering、Pipeline、Attributes、Flow、HFSM | 2026-11-25 完成包入口和限定使用契约核校；六包选定 .NET 步骤通过；Unity 样例、播放器、完整组合与业务恢复链未覆盖，详见批次记录第 8 节 |
| D3 世界、同步与网络 | World/ECS、Host、FrameSync、StateSync、Snapshot、Record、Protocol、Network、SDK 与适配器 | 2026-11-25 核心十包见批次记录第 9 节；网络接入与 ECS 适配十四包见第 10 节。两批选定 .NET E3 和完整本地示例分别记录；SDK catalog diagnostic 存在既有 decoder 覆盖失败。支撑三包与旧多人指南在第 11 节完成限定核校，测试 233/234、完整示例 3/3。第 12 节补齐 Protocol Editor/Coordinator 入口及限定契约：279/280 测试通过，兼容基线一致性一项失败；完整本地示例通过，workspace 投影零诊断。Unity、独立安装、真实部署和端到端组合仍未验收，D3 留存缺口，不宣称整域完成 |
| D4 战斗与工具 | Combat、Context、Dataflow、编辑器与配置工具 | 2026-11-25 已核校上下文与战斗查询、战斗索引与碰撞、运动与导航、时间线、Excel 和 ConfigDatabase / CodeGen / Luban（批次记录第 13–18 节）。配置批次通过 17/19/187 项局部测试、两个示例、所有权 SingleStep 与只读发布一致性；Excel 隔离 Unity 的 11 项仍保持原范围。完整 gate、Unity GUI、独立安装与完整业务/正式发布仍有缺口，不标整域完成 |
| D5 示例与领域材料 | Tiny、MOBA、Shooter、Orleans、教程、顶层历史材料 | 2026-11-27 完成 [Tiny 三包的入口与限定使用契约核校](../../plans/2026-11-24-DocumentationSystemInventory.md#19-d5-tiny-接入与示例文档2026-11-27)，纯规则样例通过；[独立消费工程的自有大厅](../../plans/2026-11-24-DocumentationSystemInventory.md#20-d5-tiny-独立消费工程2026-11-27) 补验 Unity PlayMode，完整门禁仍待复验。已核校 [Shooter 本地验收入口](../../plans/2026-11-24-DocumentationSystemInventory.md#21-d5-shooter-本地验收入口2026-11-27)，本地验收契约测试通过，未验 Editor 或联机；其余领域材料按主题继续 |

每批先选择一个能力域，核对源码和消费者，再决定原地修复、合并或迁移。未列出的包仍在盘点范围，实际先后按依赖、使用风险与维护归属调整。第三方文档不套用自有运行时契约模板。

Shooter 后续已完成[正式 Unity 接入链的源码与配置核校](../../plans/2026-11-24-DocumentationSystemInventory.md#22-d5-shooter-正式-unity-接入2026-11-27)，覆盖 Starter → Room → Loading → 初始基线的文档口径，不代表真实联机已验收。

Orleans 已完成[本地启动与健康检查的限定核校](../../plans/2026-11-24-DocumentationSystemInventory.md#23-d5-orleans-本地启动与健康检查2026-11-27)：操作留在服务端 README，设计页只复核启动顺序与健康语义；未验证真实服务、角色 placement 或业务可用性。[Admin 后台](../../plans/2026-11-24-DocumentationSystemInventory.md#24-d5-orleans-admin-后台2026-11-27)进一步分开开发代理与静态托管、业务会话与管理员授权、进程内意图与真实运维动作；未运行服务或浏览器。

[Gateway → Room → Battle 开战链路](../../plans/2026-11-24-DocumentationSystemInventory.md#25-d5-gateway--room--battle-开战链路2026-11-27)已按源码区分兼容直启、正式 Loading、服务端提交和客户端初始基线，记录当前 Tick 不保证自动补偿。[中途加入与断线重连](../../plans/2026-11-24-DocumentationSystemInventory.md#26-d5-中途加入与断线重连2026-11-27)已核对成员、连接和 StateSync/FrameSync 恢复入口。[退出、关闭与遗弃回收](../../plans/2026-11-24-DocumentationSystemInventory.md#27-d5-退出关闭与遗弃回收2026-11-27)补清 Room、映射、目录、存储与战斗宿主的释放责任。[战斗终局与客户端退场](../../plans/2026-11-24-DocumentationSystemInventory.md#28-d5-战斗终局与客户端退场2026-11-27)进一步区分权威结算、投递与应用、客户端 teardown 及服务端释放。

[Shooter / MOBA 包内离场与恢复](../../plans/2026-11-24-DocumentationSystemInventory.md#29-d5-shooter--moba-包内离场与恢复2026-11-27)按实际按钮补齐离房、返回、断线与恢复排错；恢复成功分别以 Shooter 全量应用和 MOBA SettledFrame 权威帧追齐为准。[观战入口与身份](../../plans/2026-11-24-DocumentationSystemInventory.md#30-d5-shooter--moba-观战入口与身份2026-11-27)区分只读订阅、晚加入与重连，并记录两套正式大厅均无独立观战入口。[加载取消与重开](../../plans/2026-11-24-DocumentationSystemInventory.md#31-d5-shooter--moba-加载取消与重开2026-11-27)校正代次在重开时递增的规则，补齐两套大厅的房主操作与成员反馈。

[大厅开战前置](../../plans/2026-11-24-DocumentationSystemInventory.md#32-d5-shooter--moba-大厅开战前置2026-11-27)对齐 `Start Match`、玩法准备、Room 拒绝与房主迁移。以上不新增运行验收。加载资源清单作为 D5 待核项保留，不默认接续为下一批。

### 10.1 后续优先级：设计正文与包内使用文档

后续按能力域成对核校：`Docs/design/` 保留架构、跨包边界、设计取舍和证据；`Unity/Packages/<package>/Documentation~/` 保留独立接入、使用步骤、生命周期和排错。先处理会误导调用的过期结论、相互冲突的契约和缺失的使用入口，再统一导航、格式与历史材料。具体归属仍按[文档体系与维护规范](10-EngineeringQuality/20-DocumentationSystemStandard.md)；不因整理目录或导航而刷新未核校的事实。

本轮先复核 [Pipeline 清理与所有权](08-GameplayModules/08-PipelineAndAbilityRuntime.md#7-清理与所有权)和[包使用契约](../../Unity/Packages/com.abilitykit.pipeline/Documentation~/Usage.md#运行与阶段状态)，校正启动补偿、注册表注销和终态回调的旧口径。后续优先继续核对基础框架的设计与使用文档；示例和服务端专题只在有助于说明真实消费者或澄清契约时纳入同批。局部事实核校不替代历史测试或全域验收。

逐包验收记录必须包含：目标文档、适用源码与环境、旧 → 新入口（如有）、已核 API 与流程、实际验证、未覆盖项及后续缺口。不能只写“文档已完成”，也不因文件改名或套模板提升证据等级。

2026-11-27 接续核对 [Flow 设计页](05-CommonModules/05-FlowEngine.md#52-池化与所有权)和[包使用契约](../../Unity/Packages/com.abilitykit.flow/Documentation~/Usage.md#释放与归池)：原路径不变；按 Runner、Session、Host、Context 与池实现修正异常归还旧口径，区分重入拒绝、完成通知与单次运行句柄失效。该批只核对源码和既有断言，未执行跨线程或独立 Unity 场景。

2026-11-27 完成 [HFSM 宿主时钟与退出](05-CommonModules/06-HFSMStateMachine.md#111-宿主时钟与退出契约)、[Flow 的 HFSM 适配](05-CommonModules/05-FlowEngine.md#91-hfsm-适配边界)及 [HFSM](../../Unity/Packages/com.abilitykit.hfsm/Documentation~/Usage.md#装配与推进) / [Flow](../../Unity/Packages/com.abilitykit.flow/Documentation~/Usage.md#兼容-hfsm-事件适配) 包用法的局部核校，原入口不迁移。以 `StateMachineRuntime`、兼容 `StateMachine`、`TransitionAfter` 与 `StateMachineFlowRunner` 为源码依据，区分同帧执行、时钟所有权、强制停止和异常后残留。当前工作区 .NET 单步验证：`core-stability` 的 HFSM 契约 56 项、`foundation-units` 的 Flow 契约 286 项均通过；适配器退出抛错仅由源码确认，未跑完整 gate、Unity 或项目宿主集成。

2026-11-27 完成 [Timer 设计](05-CommonModules/03-TimerFramework.md)与[包内使用指南](../../Unity/Packages/com.abilitykit.timer/Documentation~/Usage.md)的局部核校：以 `SystemTimer`、`DefaultScheduler`、三种任务和 `TimerSchedulerModule` 为准，区分真实计时、宿主推进、总时长截止、取消延后移除和异常立即移除。旧 `Document/` 在盘点记录中仍有链接，原文件改为包内跳转，历史正文可在 `22703ec37` 查阅；空的 `Documentation/` 无已跟踪正文或 GUID 消费者，移除孤立目录元数据。新用法只在 `Documentation~/Usage.md` 维护，包 README 和设计索引均指向该入口。`.NET` 单步验证：Timer 62 项、Host 扩展工程 65 项通过；未跑完整门禁、Unity 或发布安装。

2026-11-27 完成 [对象池设计](05-CommonModules/02-ObjectPool.md)和 [Core 包池化契约](../../Unity/Packages/com.abilitykit.core/Documentation~/Pooling.md)的局部核校，原入口保留。按 `ObjectPool`、`ObjectPool.BulkCleanup`、`PooledObject`、`PoolManager`、`PoolScope` 与 `PoolRegistry` 修正锁内回调及遇错即停的旧描述，区分原池、当前键和实例弱表三种归还路由，补作用域关闭与晚到归还策略。`.NET` 的 `core-stability` → `Core tests and Public API compatibility` 单步 538 项通过；未跑完整门禁、并发关闭、Unity 或真实项目验收。

2026-11-27 完成 [事件系统设计](05-CommonModules/01-EventSystem.md)与 [Core 包事件契约](../../Unity/Packages/com.abilitykit.core/Documentation~/Eventing.md)的局部核校，原入口保留。按 `EventDispatcher`、`Channel<TArgs>` 和 `Pools.TryRelease` 校正局部池误归还，区分普通快照与 `once` 消费、监听异常隔离与全局池收尾异常。`.NET` 的 Core 单步 538 项通过，其中事件相关测试 26 项；局部池查找范围与实际全局池归还异常按源码确认，未重跑 Triggering、Unity 或完整门禁。

2026-11-27 完成 [配置系统设计](05-CommonModules/04-ConfigurationSystem.md#10-热重载与版本模型)和 [Ability 包 ConfigDatabase 使用指南](../../Unity/Packages/com.abilitykit.ability/Documentation~/ConfigDatabase.md#4-重载身份与失败契约)的局部核校，原入口保留。对照 `CommitFullReload`、`PreparedIncrementalTableUpdate` 和 `ConfigReloadBus` 区分全量换表、增量成对写入与提交后通知；说明版本不变仍可能部分写入。`.NET` 聚焦复跑 17 项通过；自定义写入失败与订阅异常仅源码确认，未跑 Unity、项目表发布链或完整门禁。

2026-11-27 完成 [HotReload 设计](05-CommonModules/10-HotReloadRuntime.md)与[包内使用指南](../../Unity/Packages/com.abilitykit.hotreload/Documentation~/Usage.md)的拆分与核校。旧 `Document/` 在盘点记录中仍有引用，原文件保留为包内跳转，历史正文及项目装载说明可在 `22703ec37` 查阅。索引和包 README 指向新入口。基于 `HotReloadRuntime`、`HotfixSystemProxy`、overlay、静态注册表及世界释放代码，核对候选失败、旧系统可能部分拆除、实例绑定和显式释放后代理保留。`core-stability` 的 Runtime 单步 13 项通过；未重跑完整门禁、Unity Editor 装载、程序集卸载或联机。

2026-11-27 完成 [Dataflow 设计](05-CommonModules/11-DataflowPipeline.md)与[包内使用指南](../../Unity/Packages/com.abilitykit.dataflow/Documentation~/Usage.md)的拆分与局部核校。跨包状态交接归设计页；原 `Document/` 路径与 `.meta` 保留，正文改为包内跳转，历史内容可在 `22703ec37` 查阅。`core-stability` 的 `Dataflow pipeline tests` 单步 21 项通过；嵌套调用、组合失败、先中断再抛错及 Damage Context 误配按源码核对。历史 Damage 5 项与 Samples 证据不计入本次结果，未跑完整门禁、Unity 或生产场景。

2026-11-27 完成 [GameplayTags 工程设计](08-GameplayModules/12-GameplayTagsHierarchyAndEngineeringBoundaries.md)、[包内使用指南](../../Unity/Packages/com.abilitykit.gameplaytags/Documentation~/Usage.md)和 [Ability 标签服务契约](../../Unity/Packages/com.abilitykit.ability/Documentation~/GameplayTagService.md)的局部核校。修正空容器 Exclude、目录锁范围和 ClearOwner 旧口径，区分来源计数、模板清除与可变借用。旧设计与 `.meta` 原路径保留，正文改为兼容跳转。`foundation-units` GameplayTags 单步 231 项、Ability 来源与清理聚焦 2 项通过；未复跑 Unity、完整门禁或网络格式验收。

2026-11-27 完成 [Targeting 设计](08-GameplayModules/07-TargetingSystem.md)、[包内使用指南](../../Unity/Packages/com.abilitykit.combat.targeting/Documentation~/Usage.md)与手册、示例和导航的局部核校，原路径不变。区分目录装配失败与零命中、默认排序与 Selector 输出、首个合格同键代表与最高分，以及池化引用跨代失效。当前工作区 `.NET` Targeting 79 项通过；目录工厂锁外调用、映射不补选和跨代旧引用风险按源码核对。未复跑历史 D4 示例、Unity、项目选敌链或性能基准。

2026-11-27 完成 [Continuous 设计](08-GameplayModules/11-ContinuousFrameworkDesign.md)和[包内使用指南](../../Unity/Packages/com.abilitykit.continuous/Documentation~/Usage.md)的局部核校，原入口不迁移。区分注册 Binder 补偿与公开通知失败、激活拒绝后保留登记、终止与注销，以及 `Clear` 部分完成后宿主的资源清理责任。`core-stability` 的 `Continuous package tests` 单步 3 项通过；注册、事件异常和批量清理的其余边界按源码核对，未重验完整门禁、Unity、业务关闭或项目恢复。

2026-11-27 完成 [Pipeline 设计](08-GameplayModules/08-PipelineAndAbilityRuntime.md)和[包内使用指南](../../Unity/Packages/com.abilitykit.pipeline/Documentation~/Usage.md)的局部核校，原路径不变。明确阶段列表与扩展点的所有权、启动回调后捕获 Registry、取消和中断顺序，以及终态不等于清理完成。`core-stability` 的 `Pipeline runtime tests` 单步 44 项通过；扩展点排序与终态回调失败按源码核对，未重跑 Ability、Unity、样例或项目技能闭环。

2026-11-27 完成 [Triggering 设计](08-GameplayModules/02-TriggeringSystem.md)与[包内分发和作用域契约](../../Unity/Packages/com.abilitykit.triggering/Documentation~/Overview.md#七分发与作用域)的局部核校，原路径不变。纠正实时列表旧口径，区分快照顺序、注销失效、Runner 通知隔离与动作 Enter/Exit 清理。`core-stability` 的 `Triggering tests` 单步 192 项通过；Enter/Exit 双失败按源码核对，未复跑 Unity、调度单步或业务触发链。

2026-11-27 完成 [Attributes 设计](08-GameplayModules/05-AttributeSystem.md)与[包内使用指南](../../Unity/Packages/com.abilitykit.attributes/Documentation~/Usage.md)的局部核校，原路径不变。区分运行时 ID 与稳定键、修饰器排序与外层公式、计算器缓存与属性槽位缓存、静默求值与权威状态恢复。`core-stability` 的 Attributes 和 Modifiers 两个单步分别通过 13、108 项；注册表隔离、订阅异常和外层动态输入失效按源码确认，未重跑完整门禁、Unity 或项目恢复链，不调整数值规则。

2026-11-27 完成 [Damage 设计](08-GameplayModules/06-DamageCalculation.md)与[包内使用指南](../../Unity/Packages/com.abilitykit.combat.damage/Documentation~/Usage.md)的局部核校，原路径不变。区分 Request、领域 Context 与 typed slot，明确误配 Context 也可能报告成功、非成功输出仅供诊断、计算与实际结算分属不同层。手工 Damage suite 5 项和 `core-stability` 的 Dataflow 单步 21 项通过；Context 误配、脏 Context 残留和部分写入按源码确认。未重跑 D4 示例、完整门禁、Unity 或业务结算，不调整伤害规则。

2026-11-27 完成 [Projectile 设计](08-GameplayModules/04-ProjectileSystem.md)与[包内使用指南](../../Unity/Packages/com.abilitykit.combat.projectile/Documentation~/Usage.md)的局部核校，原路径不变。区分命中回调部分写入、通知交接、玩法移除与静默清理、全量服务快照与 `LocalFlightCut`。`core-stability` 的 Projectile 单步 98 项通过；回调异常和服务部分导入的补偿边界按源码核对，未复跑旧示例、Unity、项目结算或双同步链，不调整命中规则。

2026-11-27 完成 [碰撞系统设计](13-FrameworkCore/01-CollisionSystemDesign.md)与[包内使用指南](../../Unity/Packages/com.abilitykit.combat.collision.abstractions/Documentation~/Usage.md)的局部核校，原路径不变。区分缺少可选端口和未命中、遍历顺序和显式排序、Grid 过滤前截断和输出容量，以及碰撞体释放与服务 Dispose。`core-stability` 的 Collision 单步 26 项通过；能力探测、顺序、容量和生命周期按源码核对。未复跑历史示例、Unity、项目消费者或压力预算，不调整项目碰撞规则。

2026-11-27 完成 [网格导航设计](13-FrameworkCore/05-DeterministicGridNavigation.md)与[包内使用指南](../../Unity/Packages/com.abilitykit.combat.navigation/Documentation~/Usage.md)的局部核校，原路径不变。纠正序号回绕旧口径，区分换图与旧引用、目标投影与寻路成功、弹堆预算与总耗时、路径与移动执行。直属 `.NET` suite 13 项通过；装配、投影和简化边界按源码确认，未重跑历史示例、Unity、项目烘焙或移动恢复，不调整项目移动规则。

2026-11-27 完成 [Motion Pipeline 设计](08-GameplayModules/10-MotionPipeline.md)与[包内使用指南](../../Unity/Packages/com.abilitykit.combat.motion/Document/Usage.md)的局部核校，保留 `Document/` 路径。区分完成通知、静默解绑与归池，纠正穿透仍做终点检查及 Provider 失败不一定停用碰撞的口径，明确局部值、引用次序与完整成员名单的恢复边界。直属 `.NET 10 Debug` suite `72/72`；求解降级与名单校验边界按源码核对，未复跑指南示例、Unity、MOBA 或双同步链，不调整移动规则。

2026-11-27 完成 [EntityManager 与 SkillLibrary 索引设计](08-GameplayModules/09-EntityAndSkillIndexing.md)及 [EntityManager](../../Unity/Packages/com.abilitykit.combat.entitymanager/Documentation~/Usage.md)、[SkillLibrary](../../Unity/Packages/com.abilitykit.combat.skilllibrary/Documentation~/Usage.md)使用指南的局部核校，原路径不变。明确晚加索引回填、部分写入、原地修改、别名键删除、查询引用失效与宿主重建责任。直属 .NET 10 Debug EntityManager suite `3/3` 仅 DTO；两个指南示例和索引限制探针通过，SkillLibrary 无专属 suite。未执行 Unity、实际业务集成或热重载验收，未改实现。

2026-11-27 完成 [BehaviorTree 包设计](13-FrameworkCore/07-BehaviorTreePackageDesign.md)与[包内观察指南](../../Unity/Packages/com.abilitykit.behaviortree/Documentation~/BehaviorTree-P3-Observation.md)的局部核校。纠正退役 API、拓扑构建时点、节点随机流、快照预检和尽力回退的口径；区分调试登记与执行启停、单步采样与逻辑推进、离线记录与运行态快照。`core-stability` Runtime 单步 `171/171`；Editor 按源码核对，未运行 Unity、示例、真实业务链或完整门禁。

2026-11-27 完成 [Behavior 行为执行包文档](../../Unity/Packages/com.abilitykit.behavior/Document/Behavior行为执行模块开发设计文档.md)及 [Continuous 协作边界](08-GameplayModules/11-ContinuousFrameworkDesign.md#72-与-behavior-包的协作)的局部核校，保留旧路径。区分本 Tick 输出与缓冲残留、反向注册序推进与同步清理、直接 Phase 解绑与资源释放，以及先发 Behavior 回调再发 Continuous 结束通知。Behavior 隔离生命周期 `3/3`，Continuous 门禁单步 `3/3`；原 MOBA 测试工程编译阻断，跨包联动和异常收尾按源码核对，未执行 Unity 或项目恢复链。

2026-11-27 完成 [Triggering 的可选动作调度交接](08-GameplayModules/02-TriggeringSystem.md#53-可选扁平动作调度的交接)与 [ActionScheduling 包使用指南](../../Unity/Packages/com.abilitykit.triggering.actionscheduling/README.md)的局部核校，保留原入口。区分规则注册、派发时预检与登记、登记上下文与推进上下文、分槽替换与停机清理。Windows / .NET 10 Debug 的 `core-stability` 两个单步分别通过：`Triggering action scheduling tests` 71/71、`Triggering tests` 192/192。未运行 Unity、项目链或完整门禁，未改执行规则。

2026-11-27 完成 [ActionTimeline 数据协议与播放边界](05-CommonModules/08-ActionTimelineDataAndPlayback.md)与 [ActionSchema 包使用指南](../../Unity/Packages/com.abilitykit.actionschema/Documentation~/README.md)的局部核校，原路径不变。区分先校验再分层、DTO 内容校验与严格加载、项目 Clip 准入与公共 `TriggerLog` 播放，明确非原子双写、重置与 sink 失败后的部分进度。Windows / .NET 10 Debug 指南示例与 7 项本地探针通过，未复跑 Unity、MOBA 消费链或完整门禁，未改实现。

2026-11-27 完成 [ActionEditorImpl 包内导出链路](../../Unity/Packages/com.abilitykit.actioneditor.impl/Document/ActionEditorImpl动作编辑器运行实现模块开发设计文档.md#四导出链路)与 [ActionTimeline 编辑器导出契约](05-CommonModules/08-ActionTimelineDataAndPlayback.md#4-编辑器导出契约)局部核校，保留原路径。区分编辑源保存、普通导出、单选/目录批量刷新、清单绑定及 Flow 全量发布；补列分层校验、双写、阶段映射和发布出错后的磁盘状态。按源码核对，未执行 Unity 菜单、清单批处理或正式发布，未改实现。

2026-11-27 完成 [Excel Sync 使用指南](../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#失败后的检查与重跑)与 [Excel / ScriptableObject 同步设计](05-CommonModules/09-ExcelScriptableObjectSync.md)的局部核校。明确整表构造和赋值、按列位置读取 Base、Excel 保存后刷新基线，以及批量结果不代表写入是否发生。增加失败后重跑检查，未改同步规则；仅按源码核对，未重跑 Unity、历史探针或 Buff gate。

2026-11-27 完成 [Data Browser 操作指南](../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#data-browser-操作)与 [编辑及同步交接](05-CommonModules/09-ExcelScriptableObjectSync.md#31-data-browser-的编辑与同步交接)的局部核校。明确目标切换后的参数和选中键、行比较与实际合并、SO 编辑与保存、同步按钮调用与失败检查。仅按源码核对，未运行 Unity GUI、批量编辑或 Buff gate，未改实现。

2026-11-28 完成 [Excel Sync 首次接入](../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#首次接入)与 [生成和批处理设计](05-CommonModules/09-ExcelScriptableObjectSync.md#7-生成与批处理)的局部核校。区分 Row/Table/Raw 写入、编译与类型可见、Table Asset 创建与模板引用持久化，补齐一键入口的失败范围和分步重跑检查。仅按源码核对，未执行 Unity 生成、绑定或 Buff gate，未改生成规则。

2026-11-28 完成 [Excel Sync 工作簿初始化指南](../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#从-so-初始化带类型工作簿)与 [带类型表头设计](05-CommonModules/09-ExcelScriptableObjectSync.md#73-工作簿初始化与带类型表头)的局部核校。区分类型行与值 codec、先保存后回读、已有工作簿三方导出与项目发布；按实际 options 纠正文档中的项目布局，并明确项目迁移入口的跳过范围。未改实现，仅按源码核对，未跑 Unity、headless 或生产发布。

2026-11-28 完成 [Excel Sync 字段绑定与 Codec](../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#字段绑定与自定义-codec)和 [值转换与比较设计](05-CommonModules/09-ExcelScriptableObjectSync.md#41-值转换与比较不共享同一语义)局部核校。区分列映射、注册优先级、读写分隔符、宽松解码与文本比较；Windows / .NET 10 Debug 的 6 项局部探针通过。三方合并按源码核对，未运行 Unity、EPPlus 合并或 Buff gate，未改实现。

2026-11-28 完成 [Excel Sync 自定义后端接入](../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#接入自定义后端)与 [Backend 边界](05-CommonModules/09-ExcelScriptableObjectSync.md#8-backend-与并发边界)局部核校。区分导入、Bootstrap、EPPlus 固定三方合并和保存后基线重读，明确 reader 的列位置兼容要求和回读失败后的重跑前检查。仅按源码核对，未运行自定义后端往返、Unity 或 Buff gate，未改实现。

2026-11-28 完成 [Excel Sync 逐资产使用指南](../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#逐资产导入与导出)与 [逐资产读写设计](05-CommonModules/09-ExcelScriptableObjectSync.md#51-逐资产读写的身份与提交边界)局部核校。区分目录搜索与主键路径、导入同键更新与导出同键保留、剩余资产或工作簿旧行，以及失败时的持久化状态。仅按源码核对，未运行 Unity 逐资产读写或异常注入，未改实现。

2026-11-28 完成 [Excel Sync 校验入口与排查](../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#校验入口与排查)与 [类型、表头与生成预检的边界](05-CommonModules/09-ExcelScriptableObjectSync.md#42-类型表头与生成预检的边界)局部核校。补齐模板、Data Browser 与底层接口的生效差异，纠正数组类型兼容说明，记录归一化预检通过但实际主键定位失败及 Raw 只生成匹配列的边界。仅按源码核对，未运行 Unity、工作簿探针或 Raw 生成，未改实现。

2026-11-28 完成 [Excel Sync 旧版入口与切换检查](../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#旧版入口与切换检查)及 [旧版入口的兼容边界](05-CommonModules/09-ExcelScriptableObjectSync.md#74-旧版入口的兼容边界)局部核校，并更新包内索引。区分旧模板目录、本机根目录、类型校验与编译续跑，说明旧入口仍保留但新配置应使用模板管理器；仅按源码核对，未运行 Unity 或切换旧资产，未迁移文件或移除入口。

2026-11-28 完成 [Excel Sync 建表向导使用说明](../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#从-excel-试用建表向导)及 [建表向导的生成与导入边界](05-CommonModules/09-ExcelScriptableObjectSync.md#75-建表向导的生成与导入边界)局部核校，并更新包内索引。明确类型推导、手动编译交接、按短名选择类型、建表先于导入；普通导入建立基线，向导不创建项目模板。仅按源码核对，未运行 Unity 向导或编译生成文件，未改实现。

2026-11-28 完成 [Excel Sync 扫描 Excel 与项目默认项](../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#扫描-excel-与项目默认项)及 [模板扫描与默认项的生效时点](05-CommonModules/09-ExcelScriptableObjectSync.md#76-模板扫描与默认项的生效时点)局部核校。明确递归扫描和工作簿级去重、读取失败告警、扫描时复制与执行时回退的差异，并列出扫描后需人工确认的参数。仅按源码核对，未运行 Unity 扫描，未改实现。

2026-11-28 完成 [模板选择与批量操作范围](../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#模板选择与批量操作范围)及 [批量操作的目标范围与配置写入](05-CommonModules/09-ExcelScriptableObjectSync.md#77-批量操作的目标范围与配置写入)局部核校。明确隐藏选中项仍可执行、禁用不阻止所选操作、全局菜单使用单例及启用范围，并区分配置保存和基线数据重建。仅按源码核对，未运行 Unity 菜单或验证重开后的配置，未改实现。

2026-11-28 完成 [类型命名、输出与绑定](../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#类型命名输出与绑定)与 [类型、文件与基线的定位规则](05-CommonModules/09-ExcelScriptableObjectSync.md#78-类型文件与基线的定位规则)局部核校。区分同名类型与同路径文件、绑定资产与生成配置及基线查找，明确各入口是否跳过已有绑定。仅按源码核对，未运行 Unity 同名生成、资产移动或重绑，未改实现。

2026-11-28 完成 [Excel Sync 最小试用](../../Unity/Packages/com.abilitykit.excel-sync/Documentation~/Usage.md#最小试用与预期结果)与[测试与验证](05-CommonModules/09-ExcelScriptableObjectSync.md#9-测试与验证)的文档收口。首次生成、同步、冲突和源表切换各自列出观察点；区分历史 MOBA 记录、隔离探针、门禁声明与待人工验证项。仅核对文档、历史记录和测试入口，未运行 Unity 或门禁，不提升证据等级。

2026-11-28 完成 [配置系统多源选择](05-CommonModules/04-ConfigurationSystem.md#64-多源选择策略)与 [ConfigDatabase 宿主交接](../../Unity/Packages/com.abilitykit.ability/Documentation~/ConfigDatabase.md#从发布产物到宿主启动)局部核校。明确注册表与组表声明、Console / Unity 默认 Luban Profile、分组回退条件，以及加载失败与业务校验阻断的区别。仅按源码核对，未运行宿主、发布或门禁，未改实现。

2026-11-28 完成 [配置验证与启动阻断](05-CommonModules/04-ConfigurationSystem.md#8-配置验证与启动阻断)及 [Console TriggerPlan 装配](05-CommonModules/04-ConfigurationSystem.md#91-console-端)局部核校。补齐默认必需校验器、合约失败与报告阻断、历史报告消费；纠正 Console 先读必需聚合包、再用规则覆盖的加载图，区分单文件容错与最终建库失败。仅按源码和测试入口核对，未运行宿主或测试，未改通用 ConfigDatabase 使用契约。

2026-11-28 完成 [ET 逻辑层](05-CommonModules/04-ConfigurationSystem.md#92-et-逻辑层)、[测试与工具](05-CommonModules/04-ConfigurationSystem.md#93-测试与工具)和[包内 DTO 数组使用契约](../../Unity/Packages/com.abilitykit.ability/Documentation~/ConfigDatabase.md#用-dto-数组构建测试或工具配置)局部核校。纠正 ET 默认名单走 Luban groups 的调用图，区分房间名单、临时库与 World 启动；明确夹具允许缺表时会用空表替换，而不是保留旧行或绕过业务校验。仅按源码和已有断言核对，未运行宿主或测试，未改实现。

2026-11-29 完成[新增业务表](05-CommonModules/04-ConfigurationSystem.md#111-新增一张业务配置表)、[新增平台加载方式](05-CommonModules/04-ConfigurationSystem.md#113-新增平台加载方式)与[包内自定义配置来源](../../Unity/Packages/com.abilitykit.ability/Documentation~/ConfigDatabase.md#接入自定义配置来源)的静态核校。区分发布清单和运行时声明、特性组名和生产分组、宿主装配和包级来源适配；未修改实现、生成物或配置，未运行导出、宿主或测试。

2026-11-29 完成[行为配置与 Schema](05-CommonModules/04-ConfigurationSystem.md#7-triggerplan-与-actionschema)、[新增配置驱动 Action](05-CommonModules/04-ConfigurationSystem.md#112-新增配置驱动-action)及 [Triggering 包内接入](../../Unity/Packages/com.abilitykit.triggering/Documentation~/Overview.md#配置驱动-action)局部核校。明确执行槽、静态 Schema、编辑器描述符与生成清单的边界；纠正普通 Schema 的具名解析回落说明。仅核对源码和测试入口，未运行生成器、宿主或测试，未改实现。

2026-11-29 完成[触发器系统的 JSON 计划加载与注册](08-GameplayModules/02-TriggeringSystem.md#6-json-计划加载与注册)局部核校，并在[包内正式入口](../../Unity/Packages/com.abilitykit.triggering/Documentation~/FormalApiBoundary.md#首发稳定入口)补清换库不重绑。移除过时的 `RegisterAll` 和通知异常说明，区分普通全局事件、玩法事件、OwnerBound 和按 ID 执行的绑定与释放。仅查源码和测试入口，未运行宿主、测试或热重载，未改实现。

2026-11-29 完成 [MOBA 玩法中的规则计划协作](08-GameplayModules/02-TriggeringSystem.md#7-moba-玩法中的规则计划协作)局部核校。区分领域条件、计划 Predicate、动作拒绝、执行根结果与异常，补齐正式 Effect 会话路由、集合借用与释放、逐项技能提交补偿；仅核对源码和测试入口，未运行宿主或测试，未改实现或包级契约。

2026-11-29 完成[持续触发计划调和](08-GameplayModules/02-TriggeringSystem.md#8-持续触发计划调和)局部核校。区分被动技能的 Actor 期望组件、调和服务的提交缓存、Continuous Binder 的生命周期绑定及订阅服务持有的句柄和黑板租约。补清暂停只关门禁、结束才清理，以及相同期望不自动重试。仅核对源码和测试断言，未运行宿主或测试，未改实现或包级契约。

2026-11-29 完成 [Continuous 帧驱动](08-GameplayModules/11-ContinuousFrameworkDesign.md#64-mobacontinuousticksystem帧驱动)与 [Triggering 协作](08-GameplayModules/11-ContinuousFrameworkDesign.md#71-与-triggering-包的协作)局部核校。区分 World 步长、`OwnerBound` 事件订阅和按 ID 执行的间隔计划；补齐过程复用、到期停止与请求被拒绝时的语义，保留旧适配器的兼容定位。仅核对源码和既有断言，未运行宿主、测试或恢复链，未改实现或包级契约。

2026-11-29 完成 [Periodic 周期模型](08-GameplayModules/11-ContinuousFrameworkDesign.md#53-periodic周期模型)及 [Buff/Projectile/Motion 协作](08-GameplayModules/11-ContinuousFrameworkDesign.md#73-与-buffprojectilemotion-的协作)局部核校。纠正周期到点后“重置余额”的旧说明，区分单持续体补跑上限与上下文缺失跳过；替换不存在的投射物持续体类型，分清 Buff 容器、Motion source、发射过程、弹体与 Actor 的推进和清理。仅核对源码和既有断言，未运行宿主或测试，未改实现或包级契约。

2026-11-29 完成 [Stack 堆叠模型](08-GameplayModules/11-ContinuousFrameworkDesign.md#52-stack堆叠模型)、[Cue 表现模型](08-GameplayModules/11-ContinuousFrameworkDesign.md#54-cue表现提示模型)及 [Buff Apply 与提交](08-GameplayModules/03-BuffSystem.md#6-apply-生命周期主线)局部核校。区分策略算出的剩余时间与当前持续体采用的时长，纠正 Replace 先清理旧实例的旧说明，明确各阶段 Cue 发出方与上报条件。仅查源码和既有单元断言，未运行宿主、测试或客户端播放，未改实现或包级契约。

2026-11-29 完成 [Tag 标签模型](08-GameplayModules/11-ContinuousFrameworkDesign.md#55-tag标签规则模型)、[Modifier 修饰器模型](08-GameplayModules/11-ContinuousFrameworkDesign.md#56-modifier修饰器模型)及 [Buff 的来源与标签摘要](08-GameplayModules/03-BuffSystem.md#8-持续行为标签与属性技能参数修饰)局部核校。区分准入、标签调和和本帧执行门禁；补齐显式投影层数、按来源撤销、动态重投影与失败补偿，纠正 Buff 上下文 ID 等于投影来源 ID 的旧说明。仅查源码和既有断言，未运行宿主或测试，未改实现或包级契约。

2026-11-29 完成 [MOBA 管理器](08-GameplayModules/11-ContinuousFrameworkDesign.md#61-mobacontinuousmanager业务层管理器)、[运行时基类](08-GameplayModules/11-ContinuousFrameworkDesign.md#62-mobacontinuousruntimebase运行时基类)和 [Buff 运行时](08-GameplayModules/11-ContinuousFrameworkDesign.md#63-buffcontinuousruntimebuff-的运行时)局部核校。用实际服务装配、状态转换、定点时钟和 Buff 回写责任替代简化类图；明确实例钩子、管理器通知和服务释放的边界，并更新源码入口路径。仅查源码和既有断言，未运行宿主、测试或恢复链，未改实现或包级契约。

2026-11-30 完成 [Continuous 公共配置与状态](08-GameplayModules/11-ContinuousFrameworkDesign.md#32-icontinuousconfig配置接口)、[管理器接口与策略](08-GameplayModules/11-ContinuousFrameworkDesign.md#41-管理器接口)和[包内使用契约](../../Unity/Packages/com.abilitykit.continuous/Documentation~/Usage.md#生命周期与所有者)局部核校。明确终态、注销和资源释放的区别，补齐可选配置的消费者、显式标签策略及具体管理器 API 边界；仅静态核对，不改源码或运行行为，不复跑测试。

2026-11-30 完成 [Continuous 约束与扩展点](08-GameplayModules/11-ContinuousFrameworkDesign.md#8-设计约束与扩展点)及[包内策略/Binder 装配](../../Unity/Packages/com.abilitykit.continuous/Documentation~/Usage.md#可选策略接口)局部核校。区分默认管理器的显式安装、MOBA 私有投影注册表与固定间隔处理装配，补齐增删策略和 Binder 不补发通知、也不撤销已有副作用的边界。仅按源码与既有测试入口核对，未改实现，未运行宿主、测试或包外消费验证。

2026-11-30 完成 [MOBA 固定间隔与 Pipeline-backed 的边界](09-ImplementationExamples/MOBA/11-PlanActionsAndContinuousRuntimeDeepDive.md#固定间隔与-pipeline-backed-的边界)及 [Pipeline 停止契约](../../Unity/Packages/com.abilitykit.pipeline/Documentation~/Usage.md#停止-run)局部核校。默认发射序列走 Projectile 帧调度，施法由 Runner 直接推进；通用包装器未找到仓库 C# 构造调用方，不列为正式宿主现行入口。补齐外壳提前结束后 `Cancel()` 仍需 Run 推进的收尾边界。仅静态核对，未运行宿主、测试或恢复链，未改实现。

下一批建议核对 [MOBA Continuous 查询与视图](09-ImplementationExamples/MOBA/11-PlanActionsAndContinuousRuntimeDeepDive.md#8-mobacontinuousruntimequeryservice把持续运行时变成可查询视图)，区分管理器活跃列表、生命周期原因留存、标签规则解释和只读字段的实际来源。
