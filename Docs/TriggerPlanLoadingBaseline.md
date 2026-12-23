# Triggering 加载行为基线

本页记录现行加载行为和已确认的决策。生产作者化、Scope 和发布流程仍以 [MOBA Trigger Authoring](MobaTriggerAuthoring.md) 为准。

## 已确认：正式环境允许目录规则覆盖聚合

2026-11-21 用户确认「正式环境允许覆盖聚合」。保留既有行为：运行时先加载必需的聚合文件，再用目录规则覆盖聚合中的同 ID Trigger 记录，后续校验以生效记录为准。该决定不改变聚合发布编译拒绝重复 ID 的规则，也未确认是否要求显式声明覆盖。

两端使用现有 `TriggerPlanDirectoryLoader.LoadDirectory` 与 `TriggerPlanJsonDatabase.MergeFrom(..., replaceExisting: true)`，不再由 Console 自行解释计划格式。覆盖替换整条记录，不逐字段合并；规则未提供执行根时，旧执行根不会残留。资源路径、枚举和失败策略仍由宿主决定；本轮没有新增加载 API、配置字段或诊断格式。

## 当前行为

| 输入 | 当前结果 |
| --- | --- |
| 必需聚合文件缺失或为空 | `TriggerPlanJsonDatabase.Load` 抛错；两端都不以目录规则替代聚合。 |
| 目录不存在、宿主不支持枚举、目录存在但无匹配文件 | MOBA 默认工厂得到空结果，保留聚合。`ThrowOnFileParseError` 只检查已枚举文件，不能区分这三种情况；Console 缺目录也会返回空集合。 |
| 已枚举文件缺失或 JSON 无效 | 框架记录带来源的错误（调用方提供诊断列表时）。MOBA 默认工厂抛错；Console 使用宽松选项，跳过失败文件并继续合并有效规则。 |
| 同 ID 同时出现在聚合与规则中 | 两端宿主均以 `replaceExisting: true` 合并，规则覆盖聚合；有效记录才进入后续校验。测试用未注册事件验证覆盖后的记录可产生阻断诊断。 |
| 同 ID 出现在多个目录文件中 | 目录库 `Records` 仍包含重复行，按 ID 查询指向最后枚举的记录。合库只消费每个 ID 的生效记录；`replaceExisting` 不改变源库内部的取值。不能把平台目录枚举顺序视为跨宿主优先级契约。 |
| 目标库已有重复 ID | 实际执行跨库合并后，目标库每个 ID 只保留一条生效记录，遍历、按 ID 查询和执行根一致。保留 ID 首次出现的位置，不把旧行保留在合并结果中。 |
| 多个发布源定义相同 Trigger ID | `TriggerPlanAggregateCompiler` 拒绝重复 ID，错误同时指向两个来源；这不同于运行时覆盖。 |

## 宿主职责

- Unity/MOBA 由 `MobaTriggerPlanDatabaseFactory`（`TriggerPlansStage.cs`）按 `MobaTriggerPlanLoadProfile` 选择输入和加载策略；Console 由 `ConsoleConfigModule` 和文本加载适配器提供文件路径与枚举。两端都调用包内加载和合并入口。
- MOBA 的领域检查由启动校验链执行，例如 `MobaTriggerPlanIntegrityValidator` 检查生效记录。框架不在 JSON 加载时隐式运行语义校验；旧自动校验包装器已从包内移除，不改变现有启动校验。
- MOBA 直接规则执行从同一条生效记录读取计划和执行根，不从直接加载的同 ID 旧行继承执行根。
- 包内源码职责见 [计划加载与校验](../Unity/Packages/com.abilitykit.triggering/Documentation~/SourceLayout.md#计划加载与校验)。

## 正式输入与旧 Source 边界

2026-12-21 核对默认生产输入：Unity 使用 `Resources/ability/ability_trigger_plans.json`，Console 使用 `Configs/luban/ability/ability_trigger_plans.json`；各自仍支持加载同级 `rules/**/*.json`。默认技能规则迁移后，两端各有 296 条聚合 Runtime Plan 记录，不再有独立规则文件，聚合内容一致。状态同步本地候选也使用同一默认 profile，不从历史文件补齐缺失的聚合。

| 输入 | 当前维护边界 |
| --- | --- |
| `ability_trigger_plans.json` | 由 Trigger Authoring 导出 Runtime Plan；新增项目条件使用正式项目编译器，不直接修改生成物。 |
| 默认技能规则 `900101011`、`900101012` | 由 `moba-skills.trigger.json` 唯一维护；检查规则只声明条件，提交规则保持资源消耗、冷却行为顺序。两个默认生产目录的旧规则及 Luban 源表节点已退役。 |
| `ability_triggers.json`、旧 Source 聚合与清单 | 七类历史文档已退役，Luban 不再重建；Console 旧 Ability 副本已删除。 |
| Unity `Resources/ability/triggers/` | 已退役并删除全部历史分片；验收草稿和覆盖率检查也不再读取该目录。 |

框架 Source 转换器已移除五个 MOBA 专用条件分支（`health_percent`、`has_buff`、`owner_matches_payload_source`、`owner_matches_payload_target`、`target_is_flying_projectile`）。旧 Source 直接使用这些节点时按既有 unsupported condition 路径报错；正式作者化条件、Runtime Plan 函数注册及 Payload 数值比较不变。`MobaTriggerPlanLoadingBaselineTests` 校验正式聚合形状、默认规则唯一来源、目录规则不引入历史节点、默认宿主及候选重载不消费旧分片，并覆盖正式 Runtime Plan 条件加载和五种旧 Source 条件拒绝。通用 Source 转换、规则覆盖、各宿主失败策略继续保留。

2026-12-21 退役旧 `GenerateBatch`、初始迁移菜单及旧分片到作者化模块的转换实现，生产回归改为校验当前模块编译与 Unity/Console 发布一致性。

本批验收：Triggering .NET 全量 209/209、MOBA .NET 加载及名称契约和默认技能阶段执行定向回归 82/82、Unity EditMode 生产模块发布一致性、资源加载及作者化合同回归 307/307 通过。证据分别见 `local/Logs/dotnet/20261221-160924-moba-retire-source-converters/triggering.trx`、`local/Logs/dotnet/20261221-161344-moba-retire-source-final/moba.trx`、`local/Logs/unity-manual/20261221-161025-moba-retire-source-converters/editmode.xml`。未重写生产聚合、未调整覆盖规则，未重复全量战斗及双同步验证。

### 历史资源生成责任退役

2026-12-21 核对剩余 90 个资源节点均属于七类旧文档：`ability_trigger_plans_source.json`、`ability_trigger_plans_source_example.json`、`trigger_sources/trigger_sources.json`、`triggering_event_map.json`、`ability_triggers.json`、`trigger_manifest.json`、`trigger_source_manifest.json`。移除专属工作簿、表登记、复杂列登记、旧资源重建分支及两端 JSON/bytes 和生成类型，按正式 Luban 流程重新生成 `Tables`。保留已有配置表的资源形状映射。Console 与 ET 正式装配均读取 `Configs/luban/ability`，历史 `Configs/ability` 及两份 Console 分片目录已删除；删除与旧路径绑定的复制例外。新增作者化项目默认预览路径按项目资产名独立分配，不再写往示例历史分片目录。

该批资源清理保留了尚有消费者的 Unity 历史分片；后续验收工具迁移见下一节。保留通用目录规则覆盖和自定义加载入口，不再提供历史副本。

本批验收：Luban Python 191/191，正式 `--apply`、`--check-published` 通过，发布阶段只重新生成一个 `Tables.cs`；新增 .NET 全表装配回归读取两端各 46 个 binary 表并验证完整目录清单，MOBA 定向回归 100/100 通过。ET 独立新包构建、配置校验通过，正式 Ability 目录仅含聚合文件。Unity 10/11 通过，新增独立预览路径、正式聚合编译一致性、真实资源加载和四项旧草稿生成测试均通过；尚未迁移的覆盖率门禁 `TimelineEffectSkills_WithConfiguredTriggers_HaveFormalAcceptanceContracts` 失败（25 个旧分片关联技能仅 6 个不同技能 ID 具有正式契约），本批未改该测试的技能 Flow、旧分片或契约输入，不削弱门禁。证据见 `local/Logs/luban/20261221-162616-retire-ability-documents/`、`local/Logs/dotnet/20261221-162901-retire-ability-documents/moba.trx`、`local/Logs/dotnet/20261221-163204-et-config-retirement/`、`local/Logs/unity-manual/20261221-162949-retire-ability-documents/editmode.xml`。两端 296 条正式聚合文件哈希不变，未重复全量战斗或双同步验证。

### 验收入口迁移与 Unity 历史分片退役

2026-12-21，验收草稿和覆盖率检查共用现行 Luban binary 配置与 SkillPipeline Flow 加载入口，并按默认 Trigger Plan profile 读取生效计划库。草稿通过 `Skill.Id -> CastFlowId -> Flow` 解析实际引用，复用 `MobaSkillFlowTriggerReferences` 访问有效阶段字段，覆盖嵌套阶段、Repeat、直接规则和有效 Window 入口。Timeline 的 EffectId 是全局 Trigger Plan ID；无配置或非法 Scope 均报错，不按历史文件名猜测映射。覆盖率仍针对具有 Timeline 效果的技能，而非扩大到所有直接条件规则；允许不同技能共享同一 Flow，按技能 ID 计算覆盖。

草稿使用 `MobaEffectiveTriggerActions` 枚举生效执行树或扁平动作，动作 ID 来自实际计划，名称来自运行时注册目录，参数只提取可静态确认的整数常量及运行时支持的列表键。不以动态参数的回退值推断固定资源 ID。输出仍为 `draft`，生成来源升级为 `config-draft-generator-v3`；分支、条件、重复、失败和最终效果需要实际场景验证，静态候选断言不等于正式验收通过。

已迁移战斗脚本中的旧资源存在性断言，删除 Unity 历史分片 87 个 JSON、92 个 meta（含目录 meta）。正式聚合与目录覆盖策略保持不变，不修改生产规则或技能 Flow。加载门禁仍覆盖历史路径未被消费者读取的行为；新资源回归独立检查正式聚合与技能配置存在、旧分片目录不存在。历史来源注记仅用于追溯，不是加载路径。

定向复测 Unity EditMode 15 项，14 项通过（含全部 7 项草稿与引用验证、新资源退役回归及正式加载、作者化发布回归），唯一失败是正式覆盖率门禁。当前 89 个实际 Timeline 效果技能中有 6 个具备 `contract`/`golden` 契约，83 个缺失，准确技能 ID 清单见 `local/Logs/unity-manual/20261221-165608-acceptance-runtime-plans-retest/editmode.xml`。不因旧扫描仅找到 25 个 Flow ID 而缩小新门禁，不生成伪正式契约。首轮扩大定向验证另发现既有资源所有权断言因 `Assets/Resources` 目录存在而失败、Mozi 被动场景启动时报角色配置 1 缺失；均未为本次迁移修改其既有约束或场景，未独立复现旧版本基线。首轮证据见 `local/Logs/unity-manual/20261221-165208-acceptance-runtime-plans/editmode.xml`。两端正式聚合保持 296 条且哈希不变；本批不改变共享玩法执行或同步契约，未重复全量战斗及双同步验证。

### 验收场景装配与静态参数复用

2026-12-21，`MobaAcceptanceTestBase` 和 `MobaSkillConfigTestHarness` 使用现有 `MobaConfigLoader.LoadDefault` 加载正式 Luban binary 和 Flow；每个验收世界使用装配阶段加载的同一配置实例。单人和多角色场景统一调用正式 `MobaResolvedHeroLoadoutResolver`，不再用角色 ID 1、技能 ID 数字前缀或六个英雄的普攻映射拼装。显式角色由正式角色表、属性模板和技能槽决定装配；省略角色时只允许请求技能唯一匹配正式槽（含普攻与附加槽），找不到或有多个角色时要求明确选择。显式属性模板与普攻 ID 是配置核对项，不作为覆盖入口；显式角色下的测试目标技能不替换完整正式技能槽。

将原编辑器 `MobaStaticPlanReader` 迁入 MOBA 逻辑层的 PlanActions，共用 `MobaGeneratedPlanActionParameterCatalog` 的规范字段、参数类型、别名和缺省值。编辑器静态说明和验收草稿不再各自解释动作参数。草稿只保留动作到候选 TraceKind 的映射及组合断言规则；列表沿用已核对的运行时匹配和舍入顺序，标量多匹配与动态引用不推断确定 ID。表现动作按正式 `template_id` 和可静态确认的 `stop` 区分播放/停止，不为未知停止标记添加确定候选断言。新增动作仍可自动进入动作候选清单；只有需要额外对象或追踪关系推断时才需补充验收投影，不修改动作执行、Schema 生成器、生产配置或发布格式。

Unity EditMode 定向验证 17/17 通过：包含 8 项草稿回归、正式角色装配与错误拒绝、此前失败的 Mozi 被动用例、3 项场景 setup 动作及 3 项编辑器静态参数/对象关联测试。证据见 `local/Logs/unity-manual/20261221-171512-acceptance-shared-schema/editmode.xml`。83 个正式契约缺口未通过改变验收类别或静态候选推断解决；后续仍须按实际场景补齐。

.NET 加载基线 74/74 通过，包含迁入逻辑层的静态读取器在非 Unity 工程中的编译验证；证据见 `local/Logs/dotnet/20261221-171946-acceptance-shared-schema/moba.trx`。仓库结构及暂存产物检查通过，两端正式聚合哈希不变。本批仅调整验收夹具、静态读取器归属和候选断言生成，未修改实际战斗执行或同步恢复语义，未运行全量战斗及双同步专项。

### 验收草稿追踪声明（2026-12-21）

现有九种动作（增删 Buff、生成区域与召唤物、给予／承受伤害、治疗、发射投射物、播放／停止表现）的静态 TraceKind 投影迁入 Args 上的 `MobaPlanActionTraceCandidate` 声明，复用 Schema 生成目录与 `MobaStaticPlanReader`。主 ID、必需关联 ID、非零选择字段及替代执行类型均由生成器校验；不再由验收草稿按动作 ID 查私有语义表或判断特定动作。投射物结构化 DTO 仍由验收层根据候选组装，不进入逻辑层契约。新增未声明领域追踪的动作仍生成通用动作候选；未知或歧义值不推断确定追踪。具体接入见 [MOBA CodeGen 使用指南](../Unity/Packages/com.abilitykit.demo.moba.codegen/Documentation~/Usage.md#动作静态追踪候选)。本批保持既有候选输出语义及 `draft` 类别，不扩大到未经核对的动作，不自动生成正式契约。

`moba-codegen` 完整门禁通过（175/175 生成器用例、5/5 Analyzer 配置用例以及构建和归属检查）；正式 DLL 已通过构建入口更新。Unity EditMode 草稿、作者化合同和参数读取回归 313/313；.NET 加载、注册与拒绝路径回归 77/77。证据见 `local/Logs/test-gates/20261221-173147-moba-codegen/moba-codegen/gate-summary.json`、`local/Logs/unity-manual/20261221-173304-acceptance-trace-metadata/editmode.xml`、`local/Logs/dotnet/20261221-173330-acceptance-trace-metadata/moba.trx`。两端正式聚合均保持原 SHA256 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未修改实际动作、事件、条件或同步执行；未重复全量战斗及双同步验证。此前 89 个 Timeline 技能中缺少 83 个正式契约的缺口保持不变。

### 编辑器静态关系共用声明（2026-12-21）

删除 Explain 的八项动作／对象／字段对应表；`MobaStaticPlanReader` 联合生成的作者化与参数目录读取语义引用，保留实际配置键、规范字段、已知模板 ID 与未知值。编辑器只维护 Buff、区域、投射物、发射器四种受支持对象域的展示和回调契约。`remove_area` 由既有 `template_id` 语义自动接入引用说明，不把 `runtime_area_id` 误作模板 ID，也不展开创建回调或生成创建追踪。潜在执行分类与完整静态追踪候选分离：投射物发射器动态时仍可追溯投射物模板及潜在回调，但不注册确定发射候选；验收与 Explain 对关联 ID 的约束一致。Explain 的追踪绑定根据规范字段与 ID 匹配生成候选，不再维护动作到 TraceKind 的名单。投射物规则选择器复用生成的动作显示名称和潜在发射分类，仍读生效执行树。

批量区域和布局区域动作均经过 `SpawnAreaBatchPlanActionModule.ExecutePattern`、`SpawnAreaPlanActionModule.SpawnOneArea`，后者创建 `AreaSpawn` 执行上下文。因此补充两个动作的静态领域追踪候选，区域布局变体以 `ShareTraceCandidates = true` 明确共享，默认不继承；没有主声明时编译拒绝。这使验收草稿与编辑器既有区域关系分析对齐，不改变实际区域执行或数量语义。专门的范围、运动、伤害和回调文案仍由领域说明负责，不把引用语义当作机制执行保证。

回归：`moba-codegen` 完整门禁通过（178/178 生成器、5/5 Analyzer 用例及构建和归属检查）；Unity Explain 对象、静态参数、玩法关系、规则选择器、验收草稿及作者化合同 328/328；.NET 加载、注册与拒绝路径 77/77。日志见 `local/Logs/test-gates/20261221-174959-moba-codegen/moba-codegen/gate-summary.json`、`local/Logs/unity-manual/20261221-175111-explain-shared-metadata/editmode.xml`、`local/Logs/dotnet/20261221-175137-explain-shared-metadata/moba.trx`。两端 296 条正式聚合哈希保持不变；本批未修改实际战斗执行和同步契约，未重复全量战斗或双同步验证。83 个正式验收缺口保持不变。

### 玩法总览复用关系节点（2026-12-21）

`MobaExplainMechanismSummary.BuildGameplayOverview` 删除独立 Flow／Trigger／动作与回调遍历，改为投影已构建的玩法关系节点。`MobaExplainGameplayRelations` 统一生成动作卡片、短说明及回调前提；通用动作从作者化目录获取显示名称，未声明名称且没有领域说明的动作不新增卡片。保留对象与领域解释，优先展示五个以内的关键步骤，并按关系树的原有顺序呈现。简明步骤复用 `MobaStaticPlanReader.TryGetImmediateSequence`，仅从顶层 RulePlan／Timeline 及支持的回调路径投影无谓词、无额外执行门控、瞬时且无进入条件的即时动作／Sequence；复杂条件与调度不推断固定顺序。总览和玩法图高亮直接共用节点 ID，同一规则出现在不同时间点时分别定位，无需反查规则 ID 与动作路径。原有源文件与编辑器导航、对象绑定和验收边界保持独立。

Unity EditMode 定向回归 333/333，包含通用资源动作的生成名称、Sequence 投影、重复 Trigger 打点独立定位、延后策略排除，以及既有玩法对象、回调、静态参数、技能模板、验收草稿和作者化合同；日志见 `local/Logs/unity-manual/20261221-180908-explain-shared-summary/editmode.xml`。两端正式聚合 SHA256 仍为 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。本批只调整说明编辑器，未重建生成器或重复 .NET、全量战斗及双同步回归，不变更运行时执行契约和 83 个正式验收缺口。

### 生效规则入口与领域参数说明（2026-12-21）

被动摘要与玩法关系的事件、计划级条件说明统一读取 `TriggerPlanJsonDatabase.Record`：具名事件使用生效名称及 ID，条件存在性使用 `Plan.HasPredicate`，不再从原始 `EventId` 或 `Predicate.Kind` 推断。已有计划解析失败时提示不可读；原始规则行保留缺失诊断及来源导航。无动作但有计划级条件的规则保留条件节点，不虚构结果。玩法关系移除仅负责标题的治疗、计数、闪现及来源 Buff 动作判断，复用作者化名称；区域批量／布局动作也使用生成名称，不另外维护变体名单。

对象引用读取统一附带区域生成半径来源，两处说明消费同一结果。`MobaStaticPlanReader.DeclaresParameter` 区分未声明字段与动态／歧义取值；单区域、批量及布局区域按现有 AreaSpawn 分类与 `radius` 参数声明解释覆盖或模板默认值，不将移除区域等引用动作解释为生成。单区域的专门文案以及伤害、护盾、运动组的领域说明仍保留。本批没有新增 Schema 或玩法机制，也未手工修改生成物。

.NET 加载、注册与拒绝路径及新增声明／入口元数据回归 82/82（`local/Logs/dotnet/20261221-182259-explain-static-contracts/moba.trx`）。Unity 定向回归尝试因工作区中独立修改的 `MobaFlowFaultLatchTests.cs:417` 缺少 `MobaBattleLaunchSpec` 类型解析而在编译阶段结束（`local/Logs/unity-manual/20261221-181902-explain-effective-rule/editmode.log`）；本批新增编辑器回归尚未执行，不将前批 333/333 作为本批通过证据。两端正式聚合 SHA256 保持 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`；未变更实际战斗执行及同步契约，未执行全量战斗和双同步验收，83 个正式契约缺口不变。

### 组合参数与对象回调说明共用入口（2026-12-21）

`MobaStaticPlanReader` 通过生成作者化目录识别 `TargetRequest`、`Magnitude` 参数组；查询模板复用目标 Reader 别名及严格静态常量判断，公式存在性复用量值 Reader 的登记字段契约。玩法关系的公共动作卡片提供选敌引用、缺失／动态值提示、范围配置和量值说明，治疗、护盾等已有组的动作无需另加参数分派。未知或未声明的组不推断能力。保留伤害的阅读标签、护盾时长与各类运动的实际领域默认组，不把配置公式视作结算。未修改生成器、参数解析或执行逻辑。

对象依赖与玩法关系共用 `ReadObjectCallbacks`：字段、事件名称、领域短句及既有追踪分类在同一位置声明；统一标量／列表回调读取，跳过非正 ID，同字段去重，不合并不同字段中的同一规则 ID。依赖来源保留回调字段，玩法节点继续使用源表、对象及字段定位；保留创建类引用与其他引用的边界、递归上限及潜在回调不代表执行的契约。

Unity EditMode 定向回归 352/352（`local/Logs/unity-manual/20261221-183431-explain-shared-callbacks/editmode.xml`），已覆盖上一批阻塞的生效事件、条件、区域变体及本批组合参数和回调来源回归。.NET 加载、注册、拒绝路径及静态组合参数契约 90/90（`local/Logs/dotnet/20261221-183351-explain-composite-parameters/moba.trx`）。未改变正式聚合、玩法机制或同步执行，未重复生成器门禁、全量战斗和双同步验收；83 个正式验收契约缺口不变。

### 间接载荷参数描述统一投影（2026-12-21）

`MobaPlanActionPayloadReferences.TryGetReference` 统一按动作 ID 和字段别名查找生成契约，多契约命中拒绝歧义。`GeneratedActionParameter` 对普通参数、目标组平铺／嵌套成员以及量值组合字段共用此查询；嵌套字段匹配使用导出器的实际参数名拼接规则。移除目标专用的载荷字段识别分支及旧 `HasReference` 查询，保留引用不存在的普通整数布局、读取类型、限定载荷及语义常量校验策略。未修改 Schema 声明、生成器、实际参数读取或动作执行。

新增全生成动作目录回归，核对实际导出字段路径与间接引用双向覆盖、读取类型及限定载荷，保留典型动作的独立断言。Unity EditMode 扩大回归 500/505：作者化契约 303/303（含新增用例）、Runtime Exporter 60/60、验收草稿 11/11；Explain 126/131，5 项失败位于技能时间轴打点及阶段数量、HFSM 切换预览（两个参数用例）和旧发布来源路径断言。未回退工作区复测以确定基线，不在本批调整这些用例及生产技能配置。结果见 `local/Logs/unity-manual/20261221-193137-authoring-descriptors/editmode.xml`。.NET 加载、注册、拒绝路径 90/90（`local/Logs/dotnet/20261221-193233-authoring-descriptors/moba.trx`）。两端正式聚合 SHA256 仍为 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未重新生成发布物，未执行全量战斗／双同步验收；83 个正式验收契约缺口不变。

### 条件的常量来源与参数投影（2026-12-21）

`ConstantConditionArgument` 成为常量来源限制、导出数值约束和诊断的共同声明入口：复用框架 `TriggerParameterDescriptor.WithSourceRestriction` 收紧已有字段，保留配置语义及生成枚举选项。`has_buff` 选择字段、`payload_actor_type` 三个分类字段和 `health_percent` 两个比较参数由原编译常量要求投影编辑器来源；正整数引用也使用同一入口，删除仅供语义引用的诊断构造重载。选择函数只接收已声明的常量选择字段与附加常量字段，诊断不再由注册处重复声明。`DescribeInObject` 按已声明别名投影同一参数描述，保留原布局、正式名与别名优先级。常规来源校验对实际出现的已描述字段生效，组级来源诊断同组去重；预校验编译保持字段／组诊断、无参数默认值、数值回退、读取顺序及谓词槽位。未修改运行时谓词、生成器和正式聚合。

Unity EditMode 扩大回归 433/437：MOBA 作者化契约 311/311（新增 8 项，包含各可见嵌套路径、低优先级字段、分类选择与多字段组诊断）、Runtime Exporter 60/60、Project Validator 41/41、验收草稿 11/11。框架 ExtensionTests 10/14，另有 4 项失败：`OutputParameter_OnlyOffersWritableBlackboards` 的 Context 来源预期、两个项目目录测试的 NUnit Count 属性断言、`RuleOverview_UsesResolvedReferenceNamesAndFallsBackToIds` 的回退文案断言。失败点未涉及本批常量投影，未做回退基线对照，不在本批修改这些独立测试或契约。结果见 `local/Logs/unity-manual/20261221-194723-condition-argument-contract/editmode.xml`。两端正式聚合 SHA256 继续保持 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。本批仅 Editor 实现，未重复 .NET、生成器、全量战斗或双同步验收；83 个正式验收契约缺口不变。

### 条件数值约束与组合校验复用

已注册的条件编译器通过可选接口 `ITriggerAuthoringConditionArgumentValidator` 提供普通编辑及模板参数校验，无需额外注册表。`TriggerAuthoringConditionArgumentContext` 抽出读取参数和报告诊断的共同入口，不提供计划输出能力；常规基础字段校验通过后才调用领域约束，扩展异常报告 `TRG1220` 并阻断导出。MOBA 固定及选择函数共用参数处理顺序、组合约束和常量选择映射，生命百分比共用比较参数解析；预校验编译仍独立防御非法参数。保留现有缺省值、别名优先级、函数槽位、数值回退及比较语义，不添加玩法取值范围，不执行运行时谓词。基础字段错误仍优先报告，不要求与跳过基础验证的编译诊断完全一致。

2026-12-21 Unity EditMode 定向回归 438/438 通过：MOBA 作者化 314/314、Runtime Exporter 64/64、Project Validator 41/41、Template Matrix 8/8、验收草稿 11/11。新增 7 项覆盖合法与非法值、缺必填、扩展异常、编辑校验不调用编译，以及生命百分比比较方向、参与者分类、标签规则组合在普通校验、模板和预校验编译中的一致诊断。证据见 `local/Logs/unity-manual/20261221-200247-condition-value-validation/editmode.xml`。两端正式聚合 SHA256 均保持 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。本批仅修改 Editor 实现及回归，未重复 .NET、生成器、全量战斗或双同步验收；先前 ExtensionTests 的四项失败未复测，83 个正式验收契约缺口不变。

### 行为新建字段缺省值复用

`RegisterActions` 按动作名、规范字段及参数种类复用现有 `MobaGeneratedPlanActionParameterCatalog` 的标量缺省值，不新增生成目录或手写默认值表。框架 `TriggerParameterDescriptor.NumericCreationDefault` 只用于值编辑器初始化新字段，描述符改名或收紧来源时保留元数据；不自动插入可选参数，不改变已有值和导出缺省语义。MOBA 仅将缺省值投影到独立可选标量，排除必填字段、必填备选组、语义引用、输出、组合和自定义 Reader。枚举显示选项继续由原生成目录提供，不根据选项推断运行时数值限制。

2026-12-21 Unity EditMode 定向回归 446/446 通过：MOBA 作者化 318/318、Runtime Exporter 68/68、Project Validator 41/41、Template Matrix 8/8、验收草稿 11/11。新增 8 项覆盖通用新建值、描述符投影、输出和非 Constant 来源边界、全动作目录标量缺省值及枚举选项；实际投影 215 个标量字段，其中 42 个非零初始值。证据见 `local/Logs/unity-manual/20261221-201343-action-creation-defaults/editmode.xml`。两端正式聚合 SHA256 均保持 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。仅 Editor 实现变更，复用既有生成物，未重复生成器、.NET、全量战斗或双同步验收；先前 ExtensionTests 四项失败未复测。

### 行为声明式数值校验复用

生成器将 Schema 已有 `Min`、`Max`、`ValidateEnum` 抽成共享单字段检查方法，完整加载时仍在原参数位置调用。原键校验目录收敛为 `MobaGeneratedPlanActionValidationCatalog`，同时索引键校验及数值常量校验，移除旧目录名称及调用入口，变体使用自身 Schema 实例。框架普通及模板校验对展开的字面常量执行该回调，预校验导出对实际输出 Args 常量再次检查；共用动作编译的标量与字符串 ID 投影，保留别名和整数列表展开。基础字段或键校验错误优先，数值错误报告 `TRG1216`，回调异常报告 `TRG1221`。不从显示选项推断枚举限制，不执行动态引用，不改变加载校验范围及原检查顺序，不自动补值；完整领域组合、自定义 Reader 和执行上下文依赖检查继续由原 Schema 负责。

2026-12-21 验收：完整 `moba-codegen` gate 通过（生成器 180/180、配置语义 5/5、构建及归属检查通过，`local/Logs/test-gates/20261221-202721-moba-codegen/moba-codegen/gate-summary.json`）；.NET Schema、所有者绑定及正式配置加载回归 308/308（`local/Logs/dotnet/20261221-202819-action-numeric-validation/action-schema.trx`）；Unity EditMode 455/455（MOBA 作者化 324、Runtime Exporter 70、Project Validator 41、Template Matrix 8、验收草稿 11、真实 Resources 加载基线 1，`local/Logs/unity-manual/20261221-203029-action-numeric-validation/editmode.xml`）。新增生成器 2 项与 Unity 8 项，验证共享检查、变体、范围、枚举、别名、动态值、常量展开及异常隔离。生成 DLL 由正式构建入口更新。Unity／Console 正式聚合 SHA256 均保持 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未修改共享世界执行、玩法、协议或恢复契约，未重复全量战斗和双同步验收。先前 ExtensionTests 四项失败未复测。

### 行为有限常量范围声明

新增 `MobaPlanActionConstantRange`，在 Args 声明可选数值字段的有限闭区间、精确整数要求、键匹配方式和诊断，支持 Custom Reader 的显式数值投影。生成器将同一约束接入加载期与既有数值常量目录，并投影 ConstantOnly，不新增编辑器专用分支。迁移 `dash.collision_selection` 的精确 0/1 及 `reset_cooldown.reduction_ratio` 的有限 [0,1] 约束，移除两个手写附加校验；保留精确键语义、可选缺省和冷却身份/互斥优先诊断。解除本地 Reader 的生成别名表对 `AdditionalValidation` 的依赖。完整 Schema 仍拒绝常量字段的动态或错误类型来源；作者化普通/模板来源校验和预校验导出的数值常量回调分工不变。剩余 7 个附加校验入口，涉及 Pull 缺省及距离组合、GiveDamage 多值与公式来源组合、AddBuff 时长及文本常量、区域配置与目标请求、召唤属性 JSON Reader 和无参数契约。后续按原语义分类迁移，不将部分常量集合交给完整领域校验。

2026-12-21 验收：`moba-codegen` gate 通过（生成器 190/190、配置语义 5/5、构建和归属通过，`local/Logs/test-gates/20261221-205432-moba-codegen/moba-codegen/gate-summary.json`）；.NET Schema、所有者绑定及正式配置加载回归 317/317（`local/Logs/dotnet/20261221-205607-action-constant-ranges/action-schema.trx`）；Unity EditMode 463/463（MOBA 作者化 332、Runtime Exporter 70、Project Validator 41、Template Matrix 8、验收草稿 11、正式 Resources 加载 1，`local/Logs/unity-manual/20261221-205645-action-constant-ranges/editmode.xml`）。新增 10 项生成器、9 项 .NET、8 项 Unity 用例，覆盖无效声明、别名、缺省、变体、检查顺序、非有限值、精确整数与实际作者化/导出共享诊断。两端正式聚合 SHA256 均保持 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未改变执行机制、正式配置及同步契约，未做全量战斗或双同步验收；先前 ExtensionTests 四项失败未独立复测。

### 行为常量按输入顺序校验

`AddBuff` 将 `duration_ms` 的有限精确整数范围与 `duration_skill_level_parameter` 的非空字面值交给同一生成约束表，移除手写附加入口。加载期按输入顺序检查，保留值错误优先于互斥及缺少 Buff ID 的诊断；完整别名仍忽略大小写、不匹配下标。编辑器投影两字段为常量来源，普通规则、模板和预校验导出复用时长数值约束；不对字符串表 ID 执行文本检查。`Pull` 复用有限值范围判断，保持动态来源、缺省和距离组合契约；`GiveDamage` 复用常量上下界判断，保持完整别名的首个匹配、已声明的字段依赖和领域诊断优先级。手写 `TryValidateAdditionalArgs` 剩余 6 个。

2026-12-21 验收：`moba-codegen` gate 通过（生成器 194/194、配置语义 5/5，`local/Logs/test-gates/20261221-225059-moba-codegen/moba-codegen/gate-summary.json`）；.NET 定向回归 327/327（`local/Logs/dotnet/20261221-225619-ordered-action-constants/action-schema.trx`）；Unity EditMode 466/466（`local/Logs/unity-manual/20261221-225307-ordered-action-constants/editmode.xml`）。两端正式聚合 SHA256 均保持 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未改玩法执行、状态恢复及同步契约；未做全量战斗或双同步验收。

### 文本字面值校验前移

普通规则、模板和预校验导出从展开后的 Action 参数独立收集文本字面值，通过生成目录复用 `MobaPlanActionNonEmptyString` 的键匹配、非空校验和诊断。`add_buff.duration_skill_level_parameter` 的空串或纯空白在作者化阶段报告 `TRG1216`；省略值、动态引用和模板绑定不进入文本投影。导出仅检查成功写入的参数，数值投影、字符串表编码及完整加载的诊断顺序保持不变。

2026-12-21 验收：动作 Schema 生成器定向 154/154（`local/Logs/dotnet/20261221-231950-moba-action-schema-codegen/action-schema-codegen.trx`），.NET Schema 及正式加载定向 306/306（`local/Logs/dotnet/20261221-231053-moba-text-literals/moba-text-literals.trx`），Unity EditMode 471/471（`local/Logs/unity-manual/20261221-231906-moba-text-literals-final/editmode.xml`）。同日 `moba-codegen` 重跑有一项角色注册生成器测试因重复诊断失败，与本批动作校验不同链路，未修改该测试或实现（`local/Logs/test-gates/20261221-231715-moba-codegen/moba-codegen/gate-summary.json`）。两端正式聚合 SHA256 仍为 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未做全量战斗或双同步验收。

### 召唤时长字面值声明化

`spawn_summon.duration_skill_level_parameter` 改用 `MobaPlanActionNonEmptyString`，保留 `OrdinalKeys`（大小写敏感、不接受下标）与原失败诊断。普通规则、模板和预校验导出复用文本原文投影；省略仍合法，合法文本的字符串表编码不变。完整加载按实际输入顺序对每个实参先检查声明式约束，再调用同一 Schema 的逐实参领域校验；`birth_attributes` 仍由原 JSON Reader 校验，时长与出生属性同时非法时仍报告先出现的字段，且先于时长互斥和身份必填。没有改变动作解析、执行或同步契约。

2026-12-22 验收：`moba-codegen` 门禁通过（生成器 204/204、配置语义 5/5，`local/Logs/test-gates/20261222-001215-moba-codegen/moba-codegen/gate-summary.json`）；.NET Schema 及正式加载定向 311/311（`local/Logs/dotnet/20261222-001417-summon-ordered-validation/summon-ordered-validation.trx`）；Unity EditMode 475/475（`local/Logs/unity-manual/20261222-001747-summon-ordered-validation-rerun/editmode.xml`）。两端正式聚合 SHA256 均为 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未做全量战斗或双同步验收。

### 区域动态数值的常量范围声明

`spawn_area`、`spawn_area_batch` 及其 `spawn_area_pattern` 变体共用 `claim_unit_sub_type_mask` 的声明式有限整数范围。新增通用 `AllowNumericReferences` 选项，不再把这类字段误归为 ConstantOnly；生成器拒绝它与常量来源策略叠加。完整加载按原 OrdinalKeys 匹配，拒绝非数值及超出范围的常量，保留非 Const 数值引用；普通规则、模板和预校验导出仅检查已知常量。上下界及失败消息沿用区域定义，实际 Reader 仍负责对最终求值结果检查；零值、缺省、替换区域校验和必填关系的诊断顺序不变。移除 `ValidateClaimMask` 及批量区域的手写附加入口，剩余四个跨字段校验入口和召唤的一个逐实参领域校验入口。

2026-12-22 验收：`moba-codegen` 门禁通过（生成器 208/208、配置语义 5/5，`local/Logs/test-gates/20261222-070755-moba-codegen/moba-codegen/gate-summary.json`）；.NET Schema、区域资格及正式加载定向 322/322（`local/Logs/dotnet/20261222-070851-area-claim-mask/area-claim-mask.trx`）；Unity EditMode 484/484（`local/Logs/unity-manual/20261222-070924-area-claim-mask/editmode.xml`）。两端正式聚合 SHA256 均为 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未改区域执行或同步契约，未做全量战斗或双同步验收。

### 无参数动作校验声明化

`damage_structure_from_minion` 使用 `RequireEmptyArguments = true`，删除手写附加校验，由 Schema 生成器统一产生空参数列表校验与作者化存在性入口。完整加载保持额外参数返回 false、error 为 null；直接解析不变。普通规则、模板及预校验导出对额外输出键报告 TRG1215。未声明此策略的 `remove_projectile` 保持原有宽松校验。生成器拒绝带配置构造参数或同时开启附加校验的声明；不根据动作名称或零参数隐式推导严格策略。生产规则 `900005` 的动作身份、事件、作用域与无参数导出保持不变。

2026-12-22 验收：`moba-codegen` 门禁通过（生成器 212/212、配置语义 5/5，`local/Logs/test-gates/20261222-090522-moba-codegen/moba-codegen/gate-summary.json`）；.NET Schema 与正式加载定向 312/312（`local/Logs/dotnet/20261222-090522-empty-action-args/empty-action-args.trx`）；Unity EditMode 485/485（`local/Logs/unity-manual/20261222-090649-empty-action-args/editmode.xml`）。Unity 与 Console Luban 正式聚合 SHA256 仍为 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。剩余附加校验为 Pull、GiveDamage、SpawnArea 的跨字段领域约束以及 SpawnSummon 的逐实参出生 JSON 约束。本批不改玩法机制，未做全量战斗或双同步验收。

### 直接构造参数声明收尾

剩余四个附加校验按实际职责保留：Pull 的距离缩放关系需要常量与动态值分流，GiveDamage 的数值来源与上下限检查有既定错误优先级，SpawnArea 的布尔替换策略依赖目标请求，SpawnSummon 的出生属性 JSON 需要真实领域解析。现有存在性和常量声明已覆盖可直接共享的部分；不为消灭附加入口引入特定动作生成分支或改变诊断顺序。

Dash、Jump、Pull、ResetCooldown 的纯转发工厂已删除，原读取声明迁至唯一显式 public 构造函数，保留签名、缺省值及领域 Reader。`PositiveIntList` 增加 `IReadOnlyList<int>` 目标类型支持，复用返回 `int[]` 的原标准 Reader，直接调用 Jump 构造函数仍保留调用方列表。当前 `FactoryMethod` 声明由 14 处减至 10 处；继续区分空参数工厂、转换／组装工厂及上下文补齐工厂，不将必要领域构造交给模板推断。

2026-12-22 验收：`moba-codegen` 门禁通过（生成器 215/215、配置语义 5/5，`local/Logs/test-gates/20261222-093048-moba-codegen/moba-codegen/gate-summary.json`）；.NET Schema、运动参数与正式加载定向 325/325（`local/Logs/dotnet/20261222-093139-direct-action-constructors/direct-action-constructors.trx`）。Unity EditMode 尚未执行用例，项目编译被本批未修改的 `StateSyncCommittedHudState.cs:27`（`GatewayStateSyncSnapshot` 缺失）及 `BattleHudFeature.cs:316`（`WorldStateSnapshot` 缺失）阻断，错误为 CS0246（`local/Logs/unity-manual/20261222-093140-direct-action-constructors/editmode.log`）。Unity 与 Console Luban 正式聚合 SHA256 仍为 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未修改同步或玩法执行链，未做全量战斗及双同步验收。

### 空参数动作构造收尾

`damage_structure_from_minion` 和 `remove_projectile` 删除只返回默认值的工厂。没有实例字段、属性、事件且只有隐式构造函数的普通空结构体，复用生成器的直接构造路径。`RequireEmptyArguments` 仍只决定参数校验：前者拒绝额外参数，后者保持原有宽松行为。编辑器注册契约用例验证无显式构造函数时确为无实例成员的普通值类型，其他动作的构造检查不变。

当前 `FactoryMethod` 声明从 10 处减至 8 处：`PlayPresentation`、`SpawnArea`、`SpawnAreaBatch`、`SpawnSummon` 涉及组装或读取顺序适配，`AddSkillParamModifier`、`JoinSharedShield`、`TransferShield` 涉及类型转换，`StartCooldown` 涉及事件载荷补齐。继续先核对可复用 Reader 的转换与依赖顺序，不把领域组装或上下文回退推入生成模板。

2026-12-22 验收：`moba-codegen` 门禁通过（生成器 224/224、配置语义 5/5，`local/Logs/test-gates/20261222-100358-moba-codegen/moba-codegen/gate-summary.json`）；.NET Schema、运动参数及正式加载定向 325/325（`local/Logs/dotnet/20261222-100422-implicit-empty-action-args/implicit-empty-action-args.trx`）；Unity EditMode 485/485（`local/Logs/unity-manual/20261222-101400-implicit-empty-action-args-rerun/editmode.xml`），覆盖上批未完成的作者化与加载回归。Unity 与 Console Luban 正式聚合 SHA256 仍为 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未修改同步或玩法执行链，未做全量战斗及双同步验收。

### 定点标量构造收尾

`join_shared_shield` 和 `transfer_shield` 删除只做定点转换的工厂。配置参数仍声明 `Float`，构造参数接收 `Fixed64`。生成器沿用数值 Reader 的别名、引用、缺省值和单精度读取规则，按原序读完全部字段后再调用 `MobaResourceFixedConvert.ToFixed`，保留非有限值归零和有限溢出异常；配置校验、目标上下文与护盾事务不变。剩余 6 处 `FactoryMethod` 中，`AddSkillParamModifier` 仍有枚举类型适配，`PlayPresentation`、`SpawnArea`、`SpawnAreaBatch`、`SpawnSummon` 有组装或读取顺序约束，`StartCooldown` 有事件载荷补齐。优先核对枚举的编辑器选项与运行时类型能否解耦，组装与上下文逻辑不为减少工厂数量而强行生成。

2026-12-22 验收：`moba-codegen` 门禁通过（生成器 227/227、配置语义 5/5，`local/Logs/test-gates/20261222-103903-moba-codegen/moba-codegen/gate-summary.json`）；.NET 护盾 Schema、运动参数及正式加载等定向回归 335/335（`local/Logs/dotnet/20261222-103923-fixed-action-args/fixed-action-args.trx`）；Unity EditMode 485/485（`local/Logs/unity-manual/20261222-103952-fixed-action-args/editmode.xml`）。Unity 和 Console Luban 正式聚合 SHA256 仍为 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未改玩法执行或同步契约，未做全量战斗或双同步验收。

### 编辑器枚举选项与运行时枚举解耦

`add_skill_param_modifier` 删除只做枚举转换的 `CreateArgs`，读取声明改放到 `AddSkillParamModifierArgs` 的公开构造函数。生成器允许枚举参数引用独立的 `AuthoringOptionEnum`，要求已声明的下拉选项数值由运行时枚举定义（AKSG2101），不要求覆盖全部成员。运行时仍直接读 `ModifierOp`，保留 `operation`/`op`、默认 `Add`、`ValidateEnum = false` 及目标载荷解析；编辑器仍仅展示四个既有选项。剩余 5 处 `FactoryMethod`：`PlayPresentation`、`SpawnArea`、`SpawnAreaBatch`、`SpawnSummon` 的组装或读取顺序适配，以及 `StartCooldown` 的事件载荷补齐。

2026-12-22 验收：`moba-codegen` 门禁通过（生成器 230/230、分析器配置语义 5/5，`local/Logs/test-gates/20261222-105020-moba-codegen/moba-codegen/gate-summary.json`）；.NET Schema、运动及正式加载定向回归 406/406（`local/Logs/dotnet/20261222-105104-separate-action-option-enum/separate-action-option-enum.trx`）；Unity 2022.3.62f1 EditMode 作者化、导出及正式加载定向回归 485/485（`local/Logs/unity-manual/20261222-105210-separate-action-option-enum/editmode.xml`）。Unity 和 Console Luban 正式聚合 SHA256 仍为 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未修改玩法或同步执行契约，未做全量战斗或双同步验收。

### 表现动作的构造重载

`play_presentation` 删除手写组装工厂，生成 Schema 直接调用带读取声明的构造重载。原 `PlayPresentationArgs(int templateId)` 签名保留；解析字段、别名、默认值、`stop` 非零语义与 `RequestKey` 不从配置读取的契约均不变。Args 有多个显式 public 构造函数时，只有一个重载可声明参数读取元数据，生成调用保留参数类型和 `in` 修饰。无声明、多重声明、标注不完整或试图在重载中省略 `ConstructorDefault` 都报告 AKSG2101。Unity 作者化契约测试继续按被选中的重载逐项核对字段。

2026-12-22 验收：`moba-codegen` 门禁通过（生成器 235/235、分析器配置语义 5/5，`local/Logs/test-gates/20261222-110428-moba-codegen/moba-codegen/gate-summary.json`）；.NET Schema、运动及正式加载定向回归 407/407，表现请求执行 13/13（`local/Logs/dotnet/20261222-110513-play-presentation-constructor/`）；Unity EditMode 作者化、导出及正式加载定向回归 485/485（`local/Logs/unity-manual/20261222-111007-play-presentation-constructor-rerun/editmode.xml`）。Unity 和 Console 正式聚合 SHA256 仍为 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未修改玩法执行或同步契约，未做全量战斗或双同步验收。

剩余 4 处 `FactoryMethod`：`SpawnSummon`、`SpawnArea`、`SpawnAreaBatch` 和 `StartCooldown`。优先核对 `SpawnSummon` 能否复用构造重载，并保留出生属性 Reader、读取顺序和诊断。区域动作的字段依赖与冷却动作的事件载荷补齐另行核对，不为减少工厂数量而下沉领域逻辑。

### 召唤动作复用构造重载

`spawn_summon` 复用现有构造重载规则，删除只负责字段组装的 `CreateArgs`，不修改生成器。保留 `SpawnSummonArgs(int summonId)`，包括直接构造的时长参数名为 `null`、配置省略时读取结果为空字符串的区别。出生属性 Reader 和领域校验仍由 `SpawnSummonSchema` 持有，继续按原参数顺序读取，单项诊断仍先于参数存在性诊断；两个黑板输出、编辑器字段及正式配置语义不变。

2026-12-22 验收：.NET 召唤专项 82/82，Schema、运动及正式加载定向回归 408/408（`local/Logs/dotnet/20261222-111727-spawn-summon-constructor/`）；Unity EditMode 作者化、导出及正式加载定向回归 485/485（`local/Logs/unity-manual/20261222-111914-spawn-summon-constructor/editmode.xml`）。Unity 和 Console 正式聚合 SHA256 仍为 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未修改玩法或同步执行契约，未做全量战斗或双同步验收。

剩余 3 处 `FactoryMethod`：`SpawnArea`、`SpawnAreaBatch` 和 `StartCooldown`。两个区域动作的读取顺序与公开构造签名不一致；下一批先以已有异常优先级用例核对等价迁移边界，不将字段依赖或事件载荷补齐硬塞进生成模板。

### 区域动作保留读取顺序适配

`spawn_area` 与 `spawn_area_batch`（含 `spawn_area_pattern` 变体）继续保留 `FactoryMethod`：参数声明固定配置读取顺序，公开构造签名保持现状。单区域的矩形增长、旋转扫掠和目标请求依赖前置值，批量区域先拒绝不支持的增长／扫掠配置，再读取占领掩码。工厂对重排字段改用命名参数映射，不增加生成器分支，也不增加构造重载。回归覆盖单区域的朝向错误优先于矩形增长错误、批量与变体的布局字段、占领掩码和两个黑板输出。

2026-12-22 验收：.NET 区域 Schema 专项 5/5，Schema、运动及正式加载定向回归 408/408（`local/Logs/dotnet/20261222-112748-area-schema-mapping/`）；Unity 编辑器作者化、导出及正式加载定向回归 485/485（`local/Logs/unity-manual/20261222-112954-area-schema-mapping/editmode.xml`）。Unity 和 Console 正式聚合 SHA256 仍为 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未修改玩法或同步执行契约，未做全量战斗或双同步验收。

`FactoryMethod` 仍为 3 处。区域两处用于顺序适配；下一批核对 `StartCooldown` 的显式参数优先级和事件载荷回退，判断哪些逻辑应继续留在动作层。

### 冷却动作保留显式事件载荷回退

`start_cooldown` 保留上下文工厂：生成代码先按既有别名读取配置，工厂再逐项补齐技能 ID 和槽位。配置正数直接使用、不访问对应载荷；缺省、零或负数才通过通用 `ReadCurrentPayloadInt` 读取原事件，无法读取时返回零。不把这条优先级内置到通用参数读取，也不从隐式上下文取值。回归锁定按 ID、槽位的读取顺序、单字段回退、无载荷或无访问器时的默认值，以及冷却时长原有必填校验。`FactoryMethod` 仍为 3 处：两个区域动作保留读取顺序适配，冷却动作保留事件语义。

2026-12-22 验收：.NET 冷却专项 5/5、Schema、运动及正式加载定向回归 412/412（`local/Logs/dotnet/20261222-113710-start-cooldown-payload/`）；Unity EditMode 作者化、导出及正式加载定向回归 485/485（`local/Logs/unity-manual/20261222-114005-start-cooldown-payload/editmode.xml`）。Unity 和 Console 正式聚合 SHA256 仍为 `457064B744EF49417F46DC8168A8871ED8EC5B9C69DA82039DB6C566EE2BB4EA`。未修改玩法执行或同步契约，未做全量战斗或双同步验收。

### 默认技能规则作者化迁移

`MobaSkillFlowWorkbench` 的规则选择和引用存在性检查已改用同一刷新批次的生效 `Record`，原始 JSON 行只用于显示名称与来源，不再重新解释 `Scope` 或以原始行证明计划可用。无效目录规则导致整次计划读取失败时不提供可选 Trigger；仍区分未发布 ID 与目录不可读。

两个现行默认规则都由技能 Flow 按 ID 直调；提交规则执行 `consume_resource`、`start_cooldown`，检查规则只执行资源与冷却比较，没有动作。迁移前普通作者化验证以 `TRG1200` 拒绝缺失行为根，预校验编译以 `TRG2005` 拒绝空动作计划；不能用 `debug_log`、空序列或禁用规则蒙混迁移。

**已确认并实施的通用作者化契约**：允许 `Global + Callable` 规则声明非空有效条件且不声明行为根。条件匹配返回成功、不匹配返回失败，沿用现有 `ExecuteRulePlan` 及 Flow 的 `AbortOnFailure`；不改变事件订阅、阶段效果的谓词未命中语义、运行时协议或动作执行。无条件无行为、事件入口无行为、已有行为树编译为空或配置失效仍应报错。普通验证和模板验证共用纯条件适用范围判定，普通及预校验编译还要求条件编译出完整的布尔后缀表达式，不添加 MOBA ID 或唯一 release 规则特例。

两条规则已通过现有 `moba-skills` 生产模块及编译入口发布。ID、作用域、谓词、载荷字段、动作顺序及 Flow 结果保持等价；Luban `ability_nodes` 删除对应 20 个源表节点，两端默认目录的独立规则文件已删除。编辑器来源导航转向正式模块，引用图及加载回归使用生效聚合记录。保留通用目录覆盖能力，不修改宿主加载契约。

2026-12-21 预检：Unity 两个扩大 suite 首轮 418/424 通过；修正预检草稿的 `cooldown_ms` 参数类型及普通/预校验诊断断言后，提交规则等价编译、检查规则拒绝路径、Flow 选择器和生效快照专项 5/5 通过。扩大 suite 另有四项 Flow/HFSM 预览断言失败，尚未独立复现旧版本基线，不宣称全量通过。证据分别见 `local/Logs/unity-manual/20261221-134500-moba-default-rule-authoring/editmode.xml` 和 `local/Logs/unity-manual/20261221-135149-moba-default-rule-targeted/editmode.xml`。本批未发布或迁移生产资产、未改变玩法及同步契约。

2026-12-21 纯条件作者化实现：新增直接条件、分组引用、非法作用域或入口、空条件、禁用及空行为等普通/预校验编译回归，并补充扩展编译器空输出与模板回归；默认检查规则迁移预检改为比较已发布计划与作者化草稿的谓词节点、参数引用及执行元数据。Unity 批处理因工作区其他网络测试的 `BattleSyncVirtualRouteTests.cs:31` 引用了不存在的 `MobaOpCodes.Snapshot.CharacterAction`（CS0117）而在测试执行前退出。基于本批 Unity 已编译的框架程序集另行直接检查上述前十个纯托管场景，普通编译及预校验结果、两种合法形态的序列化及 Runtime Plan 加载检查 10/10 通过；不等同于 Unity EditMode、模板或真实 MOBA 技能执行验收。证据见 `local/Logs/unity-manual/20261221-140921-condition-only-callable/editmode.log` 和 `managed-direct-probe.log`（同目录）。待 Unity 编译恢复后运行全部新增用例与技能调用回归，再以一次完整发布切换两份默认规则及其 Luban 源责任；未修改旧 Source 或生产聚合，避免半迁移。

2026-12-21 迁移验收：编译恢复后 Unity 预检 147/148 通过，14 项纯条件及默认规则新增专项全部通过，另有旧 Feature Showcase 的 Payload 字段校验失败。正式导入及发布成功，原 294 条 Runtime Plan 记录逐条 JSON 等价，仅新增两条默认规则；Luban `--apply`、`--check-published` 通过。迁移后 Unity 306/306 通过（真实资源加载、规则路径索引、作者化合同和来源导航）。.NET 加载及执行相关扩大回归首轮有测试装配缺项及模型动画基线差异；改用正式 Console 世界装配后，四项技能阶段执行用例全部通过，覆盖资源充足、资源恰好、资源不足和冷却未结束，检查失败不扣费，成功提交扣费并启动冷却。全量双同步及完整战斗未重复验证。证据见 `local/Logs/unity-manual/20261221-151058-default-rule-authoring-preflight/`、`20261221-151527-default-rule-publication/`、`20261221-152457-default-rule-retirement/`（同父目录）、`local/Logs/luban/20261221-152132-retire-default-rule-sources/` 和 `local/Logs/dotnet/20261221-153835-default-rule-formal-world/`。Luban 全量同步同时纠正了已维护模型动画表的发布副本差异，扩大测试中的模型动画数量断言尚未核对，不改动模型动画源表。

## 如何验收

- `dotnet test src/AbilityKit.Triggering.Tests/AbilityKit.Triggering.Tests.csproj -c Release --filter FullyQualifiedName~TriggerPlanLoadingBaselineTests`：校验单文件失败、目录严格/宽松失败、空枚举、重复和覆盖。
- `dotnet test src/AbilityKit.Demo.Moba.Tests/AbilityKit.Demo.Moba.Tests.csproj -c Release --filter FullyQualifiedName~MobaTriggerPlanLoadingBaselineTests --logger "console;verbosity=detailed"`：实际 Console 模块对照默认 MOBA 工厂；后者使用文件系统测试适配器读取 Unity `Resources` 源文件。测试逐 ID 输出候选来源和生效记录摘要（Scope、事件、Phase、Priority、执行根类型、动作 ID），并比较聚合和目录规则的 JSON 内容。来源清单按路径呈现，不代表宿主枚举优先级。
- Unity EditMode：`AbilityKit.Demo.Moba.Diagnostics.Core.Tests` 中的 `MobaTriggerResourceLoadingBaselineTests` 使用真实 `ResourcesTextAssetLoader`，对照 Console 发布目录的聚合、规则内容及生效记录摘要；不等同于 Unity Player 或完整 Battle Session 验收。

2026-12-21 本批定向 .NET 触发器、名称契约及所有者绑定回归 175/175 通过，结果见 `local/Logs/dotnet/20261221-125857-moba-trigger-source-boundary/trigger-runtime.trx`。只调整测试和旧工具入口，未改变运行时、生成配置或玩法，因此未重复执行 Unity 和全量战斗回归。

两组宿主测试不改生产配置，不运行发布流程，也不覆盖完整的技能引用、运行时注册或战斗回归。

## 待确认的加载规则

后续收口前，仍需确认是否要求显式声明允许覆盖的记录、如何区分必需目录和可选目录、两个宿主何时统一拒绝坏规则，以及同层重复 ID 是显式排序还是直接拒绝。未确认前保留当前行为，不改既有 Source 导入、发布和启动链。

优先建议单独确认**同一规则层的重复 ID**：继续允许「规则覆盖聚合」，但让两个规则文件定义同一 ID 成为可定位的冲突，报告 ID 和两个来源，不再依赖宿主枚举顺序。当前两个默认生产目录不再含独立规则文件；尚未审计其他宿主及自定义加载配置。实施时应回归聚合覆盖、非重复输入和 Unity/Console 一致性。此建议不改变目录缺失或坏文件策略，尚未实施。
