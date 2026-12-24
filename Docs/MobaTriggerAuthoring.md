# MOBA 触发器编辑

## 新增或修改触发规则

先决定**谁调用、何时调用**，再选模块和编辑入口。技能主时间轴上的打点由 Flow／Timeline 编排；Trigger 负责该打点或事件发生后执行的规则，不另建一套时间轴。已有事件和动作能组合完成时只改内容；需要新机制时先走[机制准入](MobaMechanismGovernance.md#规范内实现与待确认机制)。

| 从哪里进入 | 怎么选 | 可对照的生产样例 |
| --- | --- | --- |
| Flow／Timeline 显式触发；投射物、区域或 Buff 阶段按 Effect ID 调用 | 用直接效果，不额外挂同一个事件订阅。引用位置决定 Scope；样例为 `Global + Callable`。 | 维迦 Q 的发射规则 `30040201` 和投射物命中效果 `30040211`。跑[双目标命中](../src/AbilityKit.Demo.Moba.BattleScenario.Runner/Flows/SkillPresentation/veigar/veigar-q-two-targets.battlescenario)，断言正好两次命中和伤害、第三目标不掉血。区域生命周期可对照[古拉加斯 Q 自然到期](../src/AbilityKit.Demo.Moba.BattleScenario.Runner/Flows/SkillPresentation/gragas/gragas-q-natural-expiry.battlescenario)，不加二次施法输入，验证到期结算及范围外不受伤。 |
| 被动、Buff 或 Continuous 在存续期监听已发布事件 | 通过所属对象的 `TriggerIds` 绑定 `OwnerBound + Event`。从[事件目录](#moba-项目事件目录)核对真实发布点、载荷角色和订阅寿命。 | 维迦被动 `30040001` 监听 `damage.apply.after`，获得成长 Buff；Buff 添加阶段再直接调用 `30040021` 播放表现，不另挂表现订阅。[成长场景](../src/AbilityKit.Demo.Moba.BattleScenario.Runner/Flows/SkillPresentation/veigar/veigar-passive-growth.battlescenario)断言伤害和 Buff 各一次，不验 Unity 特效。 |
| 全局玩法监听已有事件，或计数器直接回调 | 不借用所有者订阅。全局监听和可调用规则不是一回事，具体按[作用域契约](#作用域契约)核对。 | 玩法规则 `900001` 监听 `gameplay.time_expired`；不要照搬成 `Callable`。 |

在 [Trigger Authoring Workspace](#发布) 打开生产模块。可按 ID 从[技能规则](../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Configs/MobaTriggerAuthoring/Sources/moba-skills.trigger.json)、[被动规则](../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Configs/MobaTriggerAuthoring/Sources/moba-passives.trigger.json)及 [Buff 规则](../Unity/Packages/com.abilitykit.demo.moba.view.runtime/Configs/MobaTriggerAuthoring/Sources/moba-buffs.trigger.json)追到定义。规则所在模块仅用于组织内容，不能反推调用方式。新增规则时至少记下：**调用方及引用字段 → 规则 ID／Scope／入口 → 读取的载荷和状态 → 正向、反向或边界断言**。优先沿用能覆盖改动的现有场景；缺少断言时补最小场景，不只凭能播或能命中判定成功。

**从调用位置开始新建。** 在技能 Flow 工作台的「主时间轴」或阶段的「Trigger」区域选择「新建调用规则…」，再选择生产模块。工作区会打开规则概览，预设 `Global + Callable`，不需要订阅事件；草稿不会自动绑定到阶段，也不会自动保存或发布。编写并按正常流程发布规则后，点「返回技能 Flow」，在阶段或内联打点的选择器中选取已发布的 `Global` 规则；绑定 ActionEditor 的阶段则在对应源时间轴上填入规则 ID。新增事件规则走不同入口：在工作区选「事件触发」并从项目事件目录选择事件；若从已有事件分组点「+ 规则」，会沿用当前事件和作用域，但不复制条件或动作。

**从被动或 Buff 维护绑定。** 在技能说明点「编辑 Trigger 引用」，或从「MOBA 生产配置表」选择对应表和行。`TriggerIds` 的选择器仅列出已发布、带事件的 `OwnerBound` 规则；确认前可查看项目事件目录中的载荷类型及字段。Buff 的 `OnAddEffects`、`OnRemoveEffects`、`OnIntervalEffects` 填的都是触发器配置 ID：使用「选择已发布的阶段触发器」添加 `Global` 规则，新规则推荐 `Callable`。点「校验并查看触发器」检查 ID 是否有效、是否在同阶段重复、已发布规则是否存在且允许直调；能唯一定位时打开规则编辑源。若该规则也订阅事件，会提示直调传入的是 Buff 阶段上下文，不是订阅载荷。此检查不运行规则，也不证明条件、动作或周期配置可用。选择只向当前行的草稿添加 ID，不自动保存源表、改写规则或发布。

手填被动、Buff、投射物或区域的触发器引用时，工作簿按选择器的同一字段契约提示问题。普通保存和冲突合并仅校验实际要写入的引用字段：列表填不重复的正整数，留空表示无引用；投射物 `OnHitEffectId` 只填一个正整数，填 `0` 表示不绑定。已发布规则须符合字段的入口要求。带事件的 `Global` 仍可用于阶段直调，只提示载荷差异；在已发布规则中找不到的 ID 也可先保存源表，发布时仍须核对规则和入口。未修改的旧值不拦截同一行的其他编辑。

**从投射物或区域维护阶段效果。** 在技能说明点「编辑 Trigger 引用」，定位到 `J-投射物表.xlsx` 的「投射物」或「区域」子表对应行。选择器列出已发布的 `Global` 规则，推荐 `Callable`；提示的是当前字段的直调载荷，而不是规则订阅事件的载荷。维迦 Q 投射物 `32040101` 的 `OnHitEffectId` 是单值，确认会替换草稿中的 ID；生成、到达、退场及区域的五个回调字段是列表，确认会追加并防止重复。命中提供单目标；投射物的其他三个阶段和区域延时不提供单目标。区域进入、穿越、离开和周期按目标派发；古拉加斯 Q 区域 `42050201` 的自然结算走延时字段，不是到期事件。到达不等于命中，生产配置要求 `SuspendAtDestination`。选择器不接入生产表未定义的 `OnHitTriggerIds`、`OnTickTriggerIds`，不自动保存、导出或发布。

**直调实演验收。** `NewProjectileRule_RunsFromCopiedProductionBinding` 用作者化入口建立并编译新规则，保存到生产工作簿的副本，再从保存行读取 ID，覆盖隔离本地战斗中的一条投射物配置。它不执行 Luban 全量导出，也不代表编辑器已支持未发布规则绑定或试跑。以维迦 Q 的真实命中为起点，按规则 ID、根上下文和目标定位：计划完成显示 `Plan / Passed`，计划谓词不匹配显示 `Plan / Skipped`（`predicateMiss`），动作拒绝显示 `Plan / Failed`（`actionRejected`）并附首个拒绝原因。计划通过仍不代替伤害、Buff 或延迟动作的结果断言。这里更新的是阶段直调诊断；谓词不匹配仍按原调用契约返回成功，不改变 Timeline、Flow RulePlan 或所有者订阅的结果契约。

**维护平面表引用字段。** [字段目录](../Unity/Packages/com.abilitykit.demo.moba.editor/Editor/Moba/MobaTableTriggerReferences.cs)在同一处登记发布值读取、诊断入口和工作簿编辑契约，不再分别维护工作簿与诊断的字段清单。无编辑契约的字段仍可出现在发布引用索引中，但不能借此开放工作簿写入，例如投射物的 `OnHitTriggerIds`、`OnTickTriggerIds`。索引到引用不代表已核对载荷；技能 Flow 的嵌套路径仍由 Flow 专用索引处理。

**新增规则 ID 要同步维护调用方；改已有规则的节点或参数不需要重登记。** 工作区「引用」分别列出模块内引用和只读外部调用方。后者与战斗诊断共用发布引用索引：投射物和区域阶段显示按 ID 直调，被动 `TriggerIds` 显示所有者订阅，技能 Flow 区分 `RulePlan` 门禁、`Timeline` 效果直调和 `Window` 回调。直调和门禁从实际调用点确定有效载荷，被动从已发布规则的事件映射确定；未核对的入口或事件显示未知。类型已知不代表全部字段可读，也不代表已验证运行结果。可从工作簿已开放的投射物、区域阶段或被动监听字段查看对应规则，技能门禁沿用 Flow 的「查看规则／编辑规则」。维迦 Q 的 `30040201` 仅在唯一匹配时才导航到 ActionEditor 打点；否则定位发布字段，发布字段不可核对时只显示引用。发布后重新打开「引用」以刷新结果。作者资产仅用于定位；索引不穷举动态或未发布调用方，空结果不能作为安全改号或删除的依据。复用已有事件和动作不需要修改生成清单或追加 C# 订阅。

| 本次改动 | 用哪条发布路线 |
| --- | --- |
| 只改现有 Trigger 规则，引用仍能由当前已发布目录解析 | 在工作区编辑模块就保存并导出 Source；直接编辑生产 Source 就先导入模块。二选一，不从旧副本覆盖新改动。按[触发器发布](#发布)发布并检查 Unity／Console 两端，再重跑同一场景。有实演记录时可用「预检发布并重跑原用例」；「只重跑已发布」不会验证草稿。 |
| 改了 Flow／Timeline 或 Luban 配置，包括在其中新增规则引用 | 从变更的权威源开始，按[技能管线发布](MobaSkillPipeline.md#发布顺序)同步受影响产物。新增跨资源 ID 时，按[分阶段发布](MobaSkillPipeline.md#新-id-或互相引用资产的分阶段发布)处理前置依赖；不能只发布 Trigger，也不能把 `--apply-prerequisites` 当成完整验收。 |
| 只改 `.battlescenario` 断言 | 用当前已发布配置重跑已保存场景，不重新发布配置。若存在尚未发布的业务改动，结果只代表旧配置。 |

**最小验收：**对同一份已保存场景先建立基线，发布后再运行，用输入、正向结果和反向或边界结果对照。Console 使用[现有 Runner 的 `--case` 批次入口](design/09-ImplementationExamples/MOBA/31-MobaBattleScenarioSkillAcceptanceWorkflow.md#批次保留历史并与-admin-共用)，结果放 `local/Logs/`；有表现改动再按该工作流在 Unity 核对消费，不用 Console 断言代替 Unity 验收。配置或发布失败先返回对应源头；若发布无差异但行为仍不符，先查实际引用、Scope、载荷及独立目录覆盖，再查运行时实现。已在跑的对局不作为新发布配置的验收对象。

2026-12-14 核对了样例引用，并用 Console Runner 跑通上述三个技能场景（3/3，使用当时的已发布配置）；未执行重新发布或 Unity 编辑器验证。日志：`local/Logs/moba-scenario-runs/20261214-092714-trigger-authoring-workflow/runner.log`。

### 开发触发器原语

已有原语的组合只改内容。新增原语须先通过机制准入；接入时优先复用现有声明与装配，不为每个节点修改共享执行器。

| 原语 | 已有统一入口 | 仍需分开处理的职责 |
| --- | --- | --- |
| 事件 | `MobaTriggerEvent` 声明供编辑器目录和生成的运行时类型映射消费 | 生产者明确发布时点、实际载荷与订阅通道；阶段直调不由事件映射代替。 |
| 条件函数 | `MobaPlanPredicateFunctions.Predicates` 统一声明函数键和求值委托；运行时按清单注册，函数键生成稳定 ID。显式声明显示名的条目经 `DirectAuthoringPredicates` 投影供编辑器直接注册（含无参及固定槽位条件）。 | 节点类型、正式参数名及函数键复用 `CombatPredicateContracts`；`FunctionConditionCompiler` 复用固定引用槽位和函数选择，复杂值转换或特殊计划节点保留独立编译逻辑，不由函数后缀猜测其参数和语义。 |
| 位置参数条件 | 在同一函数目录声明 `ConstantIdSlot`，经 `FunctionConditionCompiler.RegisterFixed` 投影为编辑器字段描述并复用编译入口；可附带字段校验和「至少填写一项」约束。 | 显式指定函数键、字段顺序、引用选择器和约束；运行时谓词自行判断业务状态。 |
| 行为 | `[PlanActionModule]` 生成运行时清单；支持的参数类型可在 `[GenerateMobaPlanActionSchema]` 同时声明 `AuthoringDisplayName` 和 `AuthoringCategory`，从同一份参数声明生成 Schema 与编辑器目录，不再逐项注册。覆盖数量见[行为迁移余量](#行为迁移余量)。 | 未声明展示信息时仅生成运行时 Schema；布局、可选字段隐藏、配置引用及列表、Payload Field ID 选择器、目标选择组合、黑板输出、数值来源组合、数值引用、存在标识、解析成功标识和枚举选项由声明生成。复杂参数约束可保留附加校验，特殊读取可声明局部强类型读取器。共享相同参数契约的多个动作可声明派生目录。运行时默认值、范围和兼容别名不因生成目录而改变。 |

位置参数接线不绑定某个领域：`has_query_target` 声明一个必填的查询模板引用；`source_target_tag_rules` 声明来源、目标两个可选的标签规则组引用，并要求至少填一个。查询模板和标签规则组字段只提供常量来源，编辑器仍使用对应配置的引用选择器。作者化校验和导出对动态 ID 沿用字段级诊断 `TRG2026`、`TRG2025`；编译仍检查正整数范围。未填的位置沿用零值占位，参数不会因省略或作者数据中的顺序而移位。

**铺量接入回归。** [MobaTriggerAuthoringContractTests](../Unity/Packages/com.abilitykit.demo.moba.editor/Tests/TriggerAuthoring/MobaTriggerAuthoringContractTests.cs) 中的 `NewOwnerRule_CombinesGeneratedEventPredicateAndActionThroughProductionBinding` 是复用现有原语的最小所有者规则示例：在内存草稿中替换正式被动绑定的规则内容，选择 `DamagePipelineEvents.AfterApply`、`owner_matches_payload_source` 和 `set_gameplay_var`，用生成事件载荷的 `damage_value` 作为数值输入、`target_actor_id` 的字段 ID 作为变量作用域参数。通过正常校验、导出和 JSON 加载，在所有者绑定前安装草稿并重建订阅索引，随后由真实伤害管线派发；分别断言匹配来源写入目标作用域变量、不匹配来源不覆盖变量及对应的计划求值结果。该用例不修改正式配置，不直接调用谓词或动作执行器，也不另建事件、条件、行为注册表。

新增同类原语时，事件声明与载荷字段、条件目录条目及求值委托、行为参数声明及执行模块分别是应编写的内容；类型映射、载荷读取注册、固定条件编译、行为参数 Schema 和目录注册复用既有生成或投影入口。新增内容规则则只组合这些原语及其配置绑定。事件生产时点、复杂条件的业务求值与动作副作用仍是显式领域职责，不按减少行数的目标自动生成。

条件函数身份以 `CombatPredicateContracts.Function` 中的完整函数键为准，新增函数只声明键、目录条目与求值逻辑。`MobaPlanPredicateFunctions` 的 11 个逐函数公开 ID 字段已退役；需要查找已注册函数的调用方使用 `new FunctionId(StableStringId.Get(functionKey))`，导出整数 ID 使用同一个 `StableStringId.Get`。这里的键已经包含 `predicate:`，不要使用会额外拼接 `function:` 前缀的 `StableStringIdDsl.Function`，也不要维护另一份 ID 字段或注册表。函数键、哈希算法、计划序列化及正式配置不变。

2026-12-21 核校了上述声明与调用路径；7 项现有 .NET 所有者订阅、来源条件与被动绑定回归全部通过（`local/Logs/dotnet/20261221-112457-moba-trigger-onboarding/trigger-runtime.trx`），Unity EditMode 作者化契约 300/300 通过，包含新增的真实伤害派发整链用例（`local/Logs/unity-manual/20261221-112800-moba-trigger-onboarding/editmode.xml`）。本批未修改运行时机制、生成器或生产配置，未重新发布。

同日完成函数 ID 字段退役，目录回归同时检查不再出现逐函数公开 ID 字段、全部键对应的稳定 ID、确定性委托登记和作者化计划往返。Unity 作者化 300 项及技能 Headless 41 项全部通过（`local/Logs/unity-manual/20261221-114606-moba-predicate-function-ids/editmode.xml`）；.NET 触发器及两种同步模式的所有者绑定专项 167/167 通过（`local/Logs/dotnet/20261221-114415-moba-predicate-ids-retest/trigger-runtime.trx`）。扩大到全部 Veigar 场景时 207/217 通过，剩余 10 项均为施法当帧未进入 Timeline action 的断言；恢复旧 ID 字段的同环境对照得到完全相同的 10 个失败用例及消息（`local/Logs/dotnet/20261221-113900-moba-predicate-function-ids/trigger-runtime.trx`、`local/Logs/dotnet/20261221-114218-moba-predicate-id-baseline/baseline.trx`）。对照后已删除旧字段并重新验证专项，不修改无关施法机制，不以专项通过替代全量回归。

固定函数、无参函数和根据常量选择的函数统一由 `FunctionConditionCompiler` 输出。`ConditionArgument` 负责引用编译，`ConstantConditionArgument` 负责附加的常量校验；编译器负责固定槽位的顺序与函数输出。固定函数先检查可选组约束，再按声明顺序编译槽位，遇到非法常量立即停止；其他函数可沿用先收集字段诊断、再选择函数的顺序。当前 11 个函数中有 7 个可直接作者化（5 个无参、2 个正整数配置引用条件），新增同类条件只需在函数目录声明求值委托、显示名和槽位，不需要另写编辑器注册或编译器。其余 4 个函数由参与者选择条件复用；生命百分比仍是独立比较节点而非函数。

带参数的编辑器条件可用 `ConditionArgument` 复用字段描述、正式名与别名顺序、必填性和参数编译。需要解析数值常量时，用 `ConstantConditionArgument` 一次声明字段、数值约束和失败诊断，自动投影 Constant 来源限制；不再分别维护编辑器来源及编译约束。多个字段共用诊断时可声明组级诊断，常规来源校验和预校验编译均在参数组报告，同组同一诊断只报告一次。正整数引用字段用 `ConstantConditionArgument.PositiveId`：引用是否存在仍由常规验证负责，预校验编译只检查整数范围并保留参数槽位。普通值引用继续使用 `ConditionArgument`，不因某个条件的其他字段必须是常量而限制动态参数。

已注册的条件编译器可同时实现 `ITriggerAuthoringConditionArgumentValidator`，通过 `TriggerAuthoringConditionArgumentContext` 复用参数读取与诊断，无需单独注册校验器。普通规则与模板先完成基础字段（必填、类型、来源及引用）校验，再调用同一领域参数约束；固定函数、选择函数及生命百分比条件均复用导出时的数值范围、选择映射与组合约束。校验阶段不得修改作者化节点或生成计划，校验与编译均不执行运行时谓词。预校验导出仍独立检查编译依赖的约束，不保证跳过基础字段校验后所有诊断完全一致。新增同类条件应直接复用这些参数声明与共享读取流程，而非手写一份编辑器数值校验。

`has_buff` 与 `payload_actor_type` 的参与者选项共用 `CombatPredicateTargetMode`，`health_percent` 的比较方向选项共用 `HealthPercentCompareType`，均由现有枚举选项生成目录提供。`ConstantChoiceMap` 显式声明数值到函数键或比较操作的映射，未匹配时可以拒绝或采用声明的回退值；编辑器选项本身不自动成为编译数值限制。选择函数的条件统一通过 `FunctionConditionCompiler.RegisterSelected` 声明常量选择字段、映射、左右槽位、附加常量字段和选择时机；约束与诊断范围由常量字段自身声明。字段布局仍用同一组 `ConditionArgument` 的描述显式组合，`DescribeInObject` 只投影已声明的嵌套别名并继承来源、选项、必填性和语义，不再另写改名字段描述。常规验证检查草稿中所有实际出现的已描述字段（包括低优先级别名），预校验编译保留正式名优先的读取顺序及已有隐藏别名。新增同类条件不需要独立注册类或手写选择流程。`has_buff` 先编译 Buff ID 和叠层引用，再按零／非零选择函数，保留嵌套别名与字段级诊断；`payload_actor_type` 先按声明顺序校验参与者和实体分类，再编译主类型与可选子类型，保留组级诊断 `TRG2027`。`health_percent` 共用数值映射，保留比较方向诊断和独立的生命值载荷缩放编译。此路径不新增 Source Generator，也不改变运行时谓词或计划格式。

MOBA 节点由项目声明的 `abilitykit.demo.moba` 注册。`has_buff`、`health_percent` 以及上述无参数条件的编辑器描述和 Runtime Plan 编译器只由该扩展提供；编辑、校验和导出须使用带项目的上下文，框架默认目录和导出器不再兜底。声明的扩展找不到、存在重复实现或节点注册失败时，作者化校验与计划导出以 `TRG3004` 阻断，不使用部分注册结果。框架的标准示例和功能展示只使用通用节点，不要求启用 MOBA 扩展。此边界仅针对编辑器作者化，旧 Source JSON 转换入口和运行时计划消费不受影响。

MOBA 条件运行时统一走 Plan：`WorldModulesStage` 注册 `MobaPlanPredicateFunctions`，`has_buff` 根据参与者编译为已登记函数，`health_percent` 编译为当前生命与缩放最大生命的比较。原 `HasBuffPredicate`、`HealthPercentPredicate` 两个 `AutoPredicate` 实现已删除：仓库内没有对应对象构造、解析器注入或自动注册实现，现有 Source JSON 也由 `TriggerPlanJsonParser` 转换为相同的计划节点。旧对象专用健康读取、日志与字段 ID 一并退役；仍被 Plan 使用的 `CombatPredicateRuntime` 参与者解析及实体查找保持原契约。框架 `AutoPredicate` 与 Source JSON 转换器不在本批删除范围，现存旧格式内容及其真实加载入口须另行盘点后决定迁移。

2026-12-21 退役验证：.NET 触发器、名称契约及两种同步模式的所有者绑定专项 174/174 通过，含新增的无 MOBA `AutoPredicate` 派生类约束和 Source JSON 的来源／目标函数与生命比较加载回归（`local/Logs/dotnet/20261221-124105-moba-retire-object-predicates-retest/trigger-runtime.trx`）。Unity 作者化及技能 Headless 341/341 通过，覆盖真实生命百分比条件求值（`local/Logs/unity-manual/20261221-124300-moba-retire-object-predicates/editmode.xml`）。本批未改生产配置、计划格式、参与者解析或同步机制；未进行全量联机或发布回归。

正式 Source 收口盘点已记录于 [加载基线：正式输入与旧 Source 边界](TriggerPlanLoadingBaseline.md#正式输入与旧-source-边界)。默认技能 release / commit 规则已迁入 `moba-skills`；前者使用 `Global + Callable` 的纯条件定义，后者声明提交行为。两个默认生产目录的旧 Source 和对应 Luban 节点已退役；保留通用目录覆盖能力。新增项目条件继续使用作者化项目扩展编译为 Runtime Plan，不扩大框架 Source 转换器的 MOBA 专用分支。

条件接入回归 `MobaTriggerAuthoringContractTests.PlanPredicateCatalog_AllAuthoringNodesRoundTripToDeclaredRuntimeFunctions` 从直接作者化目录和实际配置引用选择器构造样例，另显式覆盖选择函数和缩放比较的分支。统一核对常规与预校验导出一致性、Runtime Plan JSON 加载后的函数 ID、位置参数、比较字段及确定性注册，并要求成功样例覆盖 MOBA 编辑器全部条件类型和全部声明的计划谓词。新增同类直接作者化条件自动纳入该测试；新增复合条件或函数分支需补对应样例。此测试验证接线与参数契约，不代替实际战斗中的谓词求值回归。

新增或迁移简单标量行为时，在 Args 的 `[GenerateMobaPlanActionSchema]` 上声明显示名和分类即可；`MobaTriggerAuthoringExtension.RegisterActions` 统一消费生成目录，不再反射构造参数或逐项注册。第一个非空别名是编辑器展示并导出的正式参数名，迁移时应核对它与旧作者化名称一致；后续别名不作为新的编辑器字段。若同时替换手写 Schema，还要核对原解析默认值、数值精度及校验行为；不要在去重时顺带增加范围限制。该路径仅适用于启用 MOBA 编辑器扩展的项目，不改变通用目录或运行时计划格式。

新增独立可选标量字段时，编辑器复用 `MobaGeneratedPlanActionParameterCatalog` 的实际解析缺省值，按动作、规范字段及参数类型投影到 `TriggerParameterDescriptor.NumericCreationDefault`。创建新字段统一由值编辑器初始化整数、浮点及布尔常量，枚举仍沿用生成的显示选项，不以首个选项替代解析缺省值。配置 ID、间接载荷引用、输出、必填字段、必填备选组、组合及自定义 Reader 不自动推断初始值；继续由相应编辑入口或实际读取契约处理。此初始值仅用于创建字段，不自动插入省略的可选参数，也不改写现有配置或导出时的缺省语义。枚举选项是编辑提示，不等同于运行时允许值的集合。

普通行为字段的既有 `Min`、`Max`、`ValidateEnum` 由生成 Schema 提供同一数值约束方法，`MobaGeneratedPlanActionValidationCatalog` 索引键及数值校验入口。新增同类行为只需声明实际 Schema 约束，不另写编辑器校验器。普通规则／模板在基础字段及存在性校验通过后，对展开的运行时数值常量调用 `RuntimeNumericConstantValidator`；预校验导出对实际输出 Args 中的常量再次检查，错误为 `TRG1216`。沿用运行时别名、索引匹配、范围与枚举转换规则，不把显示选项当作允许值，也不执行表达式、读黑板或填补缺省参数。完整加载期校验仍负责必填性、值种类、领域组合及其他实际解析契约，保留原检查顺序；作者化常量校验并不等同于完整 Schema 校验。

行为若要求可选字段一旦配置就必须是常量，可在 Args 声明 `MobaPlanActionConstantRange`（有限闭区间、可选精确整数）或 `MobaPlanActionNonEmptyString`（非空文本字面值），无需重复配置 `ConstantPolicy` 或手写校验。例如 `add_buff` 的 `duration_ms` 和 `duration_skill_level_parameter`。两类声明默认限制编辑器字段来源为 Constant，并接入普通规则、模板和预校验导出。对于区域动作的 `claim_unit_sub_type_mask` 等原本允许动态数值的字段，范围声明可设 `AllowNumericReferences = true`，仅提前检查已知常量，不执行引用求值；实际读取仍校验求值结果。`RuntimeTextLiteralValidator` 只接收展开后的文本字面值原文；空串和纯空白以 `TRG1216` 报错，不把字符串表 ID、动态引用、模板绑定或缺省参数当作字面值。此校验不改变导出编码。完整加载按输入顺序检查已出现的声明字段，默认在存在性规则之后、领域校验之前；`PresenceAfterAdditionalValidation` 可调整与存在性规则的顺序。声明选项见[代码生成使用指南](../Unity/Packages/com.abilitykit.demo.moba.codegen/Documentation~/Usage.md#动作常量校验入口)。

| 作者化需求 | 接入方式 |
| --- | --- |
| 展示参数与运行时一致 | 声明 `AuthoringDisplayName` 和 `AuthoringCategory`，不要重抄参数表。 |
| 仅展示顺序不同 | 用 `AuthoringDisplayAfter` 和 `AuthoringDisplayFields` 移动指定字段；例如 `advance_gameplay_counter` 将缩放和偏移放在 `hfsm_parameter_id` 后。其他字段相对顺序不变。 |
| 运行时有可选字段，但现有编辑器并未开放 | 在对应构造参数声明 `AuthoringHidden = true`；例如 `set_hfsm_parameter` 只隐藏 `toggle` 和 `alternate_value`，继续显示原来的四项。隐藏只影响编辑器描述，不移除运行时字段；不能隐藏必填字段或有选择器语义的字段，不能对隐藏字段排序。 |
| 配置引用选择器 | 在整数参数声明 `AuthoringSemanticId`，使用 `MobaTriggerAuthoringSemanticIds` 中与引用提供者共用的标识；默认校验常量引用，保留动态数值来源。新增已有类型的引用字段无需修改生成器或编辑器投影。 |
| 正整数列表 | 对 `int[]` 声明 `PositiveIntList, 0, false` 及正式名和别名，生成对公共 `ReadPositiveInts` 的调用；保留索引别名、遍历顺序、重复值、非正值过滤及无有效值时返回 `null` 的契约。编辑器投影为 `IntegerList`，可声明 `AuthoringSemanticId` 复用整数引用提供者。已有列表仅要求参数存在时可声明 `Required` 对应的构造实参为 `true` 并指定 `RequirePresenceOnly = true`；存在并不代表有有效元素，严格列表约束应显式校验。 |
| Payload Field ID 选择器 | 声明 `AuthoringSemanticId = TriggerAuthoringSemanticIds.PayloadFieldId`、`AuthoringValidateConstant = false`；字段选择器不作为配置表引用处理。 |
| 编辑器必填性与运行时不同 | 显式声明 `AuthoringRequired = true`，不把旧的运行时宽松验证改为强制必填。例如 `refund_skill_cost_on_kill.skill_id` 保留编辑器必填的技能引用及运行时零值默认、宽松验证。已有运行时仅校验存在性的字段可同时声明 `RequirePresenceOnly = true, AuthoringRequired = false` 保留原作者化可选性；其他运行时必填字段不得降低作者化约束。 |
| 目标选择组合 | 对 `MobaActionTargetRequest` 构造参数声明 `MobaPlanActionArgKind.TargetRequest, 0, false, "target"`。生成 Schema 默认将显式 `TriggerActionParseContext` 传给公共目标读取器；编辑器在该声明位置展开原有 `WithTargets` 字段组。每个动作最多一个组合，不能隐藏或将组本身标为必填。只有迁移原本不读取本次载荷的 Schema 时才显式声明 `UseTargetParseContext = false`，例如 `heal` 和 `add_shield`。 |
| 黑板输出 | 对 `BlackboardWriteTarget` 声明 `BlackboardIntegerOutput` 或 `BlackboardNumberOutput`；正式名及别名仍由参数声明确定。生成 Schema 读取绑定，必填时默认检查 `BlackboardTarget` 类型；编辑器按输出访问权限限制来源为 Context、LocalBlackboard、GlobalBlackboard。未绑定时维持默认目标，不把输出当作普通输入数值。 |
| 必填但原运行时仅校验存在性 | 对已有宽松契约的必填单字段显式指定 `RequirePresenceOnly = true`，生成 `RequireAny` 而非数值或黑板绑定类型校验；例如 `remove_skill_param_modifiers.source_id`、`sample_skill_parameter.parameter` 和采样／付款动作的 `result`。新动作应优先使用类型明确的必填校验。 |
| 数值来源组合 | 对 `MobaEffectMagnitudeSpec` 声明 `Magnitude, 0, false, "magnitude"`，通过 `MagnitudeFallback` 引用此前声明的浮点参数正式名；无标量回退的独立组合显式声明 `MagnitudeUseZeroFallback = true`，不能同时指定回退字段或 `RequireMagnitudeOrFallback`。运行时复用同一个数值来源读取器；默认校验公式项，只有原运行时未做加载期公式校验的既有契约才使用 `ValidateMagnitudeTerms = false`，不绕过执行期解析。`RequireMagnitudeOrFallback = true` 保留已有“提供数值来源或回退字段”校验。每个动作最多一个数值来源组合。 |
| 数值来源快照捕获 | 对需要冻结并输出公式结果的 `Magnitude` 参数声明非空 `MagnitudeSnapshotCaptureError`；生成器在数值来源读取后调用公共 `RequireSnapshotCapture`。未启用公式时不要求捕获目标；启用时要求 `Snapshot` 且捕获目标的 BoardId、KeyId 均非零。保留指定异常诊断，不把解析阶段约束提前为加载期校验，不自动改变编辑器必填字段或数值求值策略。 |
| 公式与备选标量组互斥 | 在 Args 的 Schema 声明中使用 `MagnitudeAlternativeFields` 引用不同的可选标量正式名，并声明 `MagnitudeConflictError`、`MagnitudeMissingError`。生成器展开全部别名；有公式时禁止备选字段同时存在，无公式时要求备选组至少一项，组内可同时提供多项。可省略 `MagnitudeFallback` 使用固定零回退，不同时启用 `RequireMagnitudeOrFallback`。 |
| 保留数值引用 | 对 `NumericValueRef` 声明 `NumericReference`，生成读取原始引用的代码，而非在构造 Args 时求值；编辑器使用普通数值输入。必填引用使用生成的数值类型校验；可选引用的额外类型约束由附加校验维护。 |
| 可选参数存在标识 | 对布尔构造参数声明 `Presence, 0, false`，唯一别名引用此前声明的单字段参数正式名。生成器复用被引用字段的全部别名作精确存在性判断，不把标识作为独立的编辑器或计划参数，也不把数值零误认为未填写。 |
| 可选数值解析成功标识 | 对布尔构造参数声明 `ResolvedNumberPresence, 0, false`，引用此前声明的可选 `Int` 或 `Float` 字段正式名。生成器对被引用字段只调用一次 `TryReadNumber`，同时取得数值和成功标识，失败使用声明的默认值。数值零和成功的引用回退均算成功；仅有参数名、文本或无法解析的引用不算成功。与精确字段存在性 `Presence` 不等价；标识不进入作者化目录。 |
| 非配置的构造默认值 | 对尾部可选构造参数声明 `ConstructorDefault, 0, false`，不提供任何别名或作者化元数据。生成的构造调用省略该参数，使用构造函数自身默认值；不从计划读取，也不进入编辑器目录。不要用隐藏配置字段替代非配置参数。 |
| 复杂参数约束 | 在 Args 的 `[GenerateMobaPlanActionSchema]` 声明 `AdditionalValidation = true`。跨字段使用 `TryValidateAdditionalArgs`，需保留单字段领域错误与声明式约束的输入顺序时改用 `TryValidateAdditionalArgument`，两者不能混用。基础校验始终先执行；签名和阶段见[生成器使用指南](../Unity/Packages/com.abilitykit.demo.moba.codegen/Documentation~/Usage.md#动作常量校验入口)。使用 `ArgumentAliases.<构造参数名>` 获取完整别名，多字段组可用 `CombineAliases` 合并；依赖、互斥及共现优先使用声明的存在性规则。 |
| 作者化至少一项必填 | 对可选字段声明 `AuthoringRequiredGroup`，配置引用字段可同时声明 `AuthoringSemanticId`，保留引用选择器、常量校验和分组语义；数值来源组合将组标识传给公共 `WithMagnitude`，与回退字段同组。组内允许同时提供多项；此声明不自动收紧运行时校验。严格互斥、范围及条件依赖仍按原有契约显式验证。 |
| 枚举选项 | 在枚举成员声明 `MobaPlanActionOption` 显示名，参数使用 `AuthoringOptionEnum = typeof(...)` 引用。生成的选项数值来自枚举常量，未标注成员不展示；整数存储也可引用枚举选项。既有普通整数输入可用 `AuthoringNumericEnum = true` 保留，不同时声明选项枚举。手写目录可共用生成的选项集合。作者化选项和运行时 `ValidateEnum` 独立，迁移时不可引入额外枚举校验。 |
| 文本参数 | 声明 `String, 0, false`，复用已有字符串读取及字符串表解析；已有必填但仅检查存在性的文本可用 `RequirePresenceOnly = true`，可选非空字面值使用 `MobaPlanActionNonEmptyString`。自定义 JSON 内容仍由领域 Reader 校验。 |
| 保留既有构造入口 | 普通 Args 优先在唯一显式 public 构造函数的参数上声明读取及作者化元数据，不额外维护纯转发工厂。无实例字段、属性、事件且只有隐式构造函数的普通空结构体直接生成无参构造。确有组装、类型转换或上下文补齐需求时，在 `[GenerateMobaPlanActionSchema]` 指定 `FactoryMethod`，指向 Schema 中返回对应 Args 的静态非泛型方法；各入口不重复维护。`PositiveIntList` 支持 `int[]` 和 `IReadOnlyList<int>`，复用同一正整数列表 Reader。 |
| 构造时消费本次载荷 | 既有契约要求在普通参数读取完毕后按本次载荷补齐值时，声明 `FactoryUsesParseContext = true`，工厂最后接收未标注的 `ExecCtx<IWorldResolver>` 和 `in TriggerActionParseContext`。两者不进入配置或编辑器目录；无载荷的调用仍走默认解析上下文。这里只承接原有字段兜底，不在工厂派发事件或执行动作。 |
| 同一解析契约的多个动作 | 在主 Args 上追加 `[MobaPlanActionSchemaVariant(动作名, typeof(派生Schema), 展示名)]`，主 Schema 为非 sealed partial，派生 Schema 为同命名空间的空 public partial 类并直接继承主 Schema。生成器仅生成派生动作身份、实例与目录，沿用主 Schema 的解析、验证、分类、字段顺序和引用策略。通过 `AuthoringRequiredFields`、`AuthoringOptionalFields` 声明相对主目录的单字段必填差异；只允许可见正式字段，拒绝重复、未知、复合组字段和违反严格运行时必填约束的覆盖。仍由各自的 `[PlanActionModule]` 声明执行入口，不使用派生声明添加玩法差异。 |
| 特殊读取 | 在参数声明 `ReaderMethod`，默认绑定 partial Schema 内的静态方法；允许特殊读取的参数类型都可通过 `ReaderType` 直接绑定可访问的共享方法，不再手写 Schema 转发。读取方法接收参数字典、按实际签名可选的 `ExecCtx<IWorldResolver>`、以及显式依赖的前置值，返回该参数的强类型值。纯键存在性判断不必声明执行上下文。`ReaderInputs` 显式引用此前已读取的参数名，生成器校验可访问性、唯一匹配签名与依赖顺序。按原读取顺序声明参数；不能借此改变载荷或数值引用的求值语义。普通参数仍使用内置读取方式。 |
| 复合参数与常量布尔 | `Custom` 必须指定读取器，其本身不作为编辑器字段；需要展示的简单配置项在实际读取方法上标注 `MobaPlanActionAuthoringField`，所有消费者直接复用投影，不再在构造参数重复声明。这类投影是作者化契约，不自动视作独立标量读取契约。`ConstantBool` 使用局部读取器保留原值转换及约束，作者化仅允许 Constant 来源。复杂 JSON、复合约束及诊断仍由所属 Schema 或共享领域读取器处理，不为单一动作增加生成器条件分支。 |
| 常量来源 | `ConstantPolicy = DomainValidated` 声明已有领域读取或附加校验保证的常量来源，普通参数和 `Custom` 投影共用；`ValidateExactAliases` 为可选整数、浮点及字符串参数生成既有完整别名校验（数值必须为常量，文本必须非空），不改变运行时解析。两者均生成 Constant 来源限制；不与语义引用的 `AuthoringValidateConstant` 混用。无特殊约束的动态字段保留原来源。数值范围、JSON 格式及跨字段约束仍由实际领域契约处理，不从作者化类型推断。 |
| 字段组关系 | `MobaPlanActionPresenceRule` 在 Args 类型声明具名可选字段组：`Required` 要求任一字段存在；`RequiredAll` 要求至少声明两个字段，且每个字段都必须命中一个别名；`MutualExclusion` 禁止两组共现；`CoPresence` 要求两组共现或共缺；`Dependency` 要求第一组存在时第二组也存在。除 `RequiredAll` 外，组内任一字段命中即视为组存在（零值仍为存在）。使用规范字段名，生成器展开完整别名（含 Custom Reader 的显式投影），拒绝未知、重复、按所选匹配方式重叠、必填或非具名复合字段。`Match` 默认 `IndexedAliases`（大小写不敏感、允许数字下标），完整别名使用 `ExactAliases`（大小写不敏感、不允许下标），精确键使用 `OrdinalKeys`（大小写敏感、不允许下标）。单字段 `Required` 仅在必填检查与 Reader 别名集合确有差异时用 `RequiredAliases` 明确选择已声明别名子集。基础字段校验后默认先执行存在性规则；需要值错误优先时使用 `PresenceAfterAdditionalValidation = true`，要求存在关系声明，且同时有声明式常量检查或附加领域校验。派生动作继承。`Required` 和 `RequiredAll` 的第三个参数默认为缺失参数显示名，`UseLiteralDiagnostic = true` 时为完整诊断；双组规则的第四个参数直接为失败诊断。生成目录将 `ValidatePresenceKeys` 绑定到描述符，编辑器即时校验使用展开后的参数键，编译使用实际输出键，共享 Schema 的规则实例与关系诊断（TRG1215），不求值动态来源，也不替代完整领域校验。作者化 `RequiredGroup` 的规范字段必填及 UI 选择职责与加载期规则不同，不自动相互推导。 |
| 尚不支持的值表示、参数组合或校验行为 | 保留显式实现，先确认是否要改变契约。`debug_log` 的文本消息经导出转换为运行时字符串表 ID。 |

`end_game.win_team_from_event` 在 MOBA 编辑器中使用布尔字段。积分与建筑结算显式选择 `true`，超时规则省略该字段；省略或 `false` 时仍使用 `win_team_id`，不从事件取胜方。布尔字段仍按普通参数导出为数值 `1/0`，运行时计划格式不变。

`execute_trigger.trigger_id`（保留已有别名 `triggerId`）、`resolve_cast_area.terminal_trigger_id` 和 `consume_buff_qualification.hit_trigger_id` 都是必填数值参数。启动校验接受数值常量和数值引用；缺参、文本（包括解析为文本的字符串表 ID）或其他非数值类型会报 `moba.trigger.plan.action_args_invalid`。此处只检查参数类型，不新增 ID 取值范围限制，也不改变执行时的解析与派发。

`set_gameplay_var.key_id` 和 `start_cooldown.cooldown_ms` 同样使用必填数值校验，保留现有别名。默认技能提交规则的 `cooldown_ms` 读取 `skill.cooldown_ms`；`skill_id` 和 `skill_slot` 仍可由当前技能载荷补齐。`set_gameplay_var.value` 仍可省略并默认为 `0`；`scope_payload_field_id` 指定从载荷读取作用域的字段，不是 Actor ID。

`set_gameplay_var` 的标量参数由 Args 声明生成解析、校验和作者化目录；`scope_payload_field_id` 使用字段 ID 选择器，不开放普通数值输入。`start_cooldown`、`reset_cooldown` 已生成 Schema 和编辑器目录。开始冷却仍在普通参数读取后单独为非正数技能 ID、槽位读取本次载荷；重置冷却仍复用显式载荷目标组、技能身份存在性校验和毫秒／比例互斥。比例保留空值与显式零的区别，以及原有运行时常量、范围和诊断顺序；编辑器仍展示原 Number 字段，不因此收紧可选来源。两个动作的执行业务不变。

生成器在编译期拒绝未知、隐藏或重复的排序字段、缺失锚点、隐藏必填字段、不匹配的选择器语义、未知或重复的数值备选字段和非存在性校验字段的作者化必填性降低。`MobaTriggerAuthoringContractTests` 从运行时模块清单核对生成的标量 Schema 是否显式进入 MOBA 目录，以及可见字段是否使用正式名称、引用语义是否有对应提供者；不靠通用目录兜底蒙混通过。迁移已有动作还应对照旧作者化描述、导出 JSON 和运行时解析结果，区分纯接入调整与配置契约变更。`execute_trigger`、`resolve_cast_area`、`consume_buff_qualification` 已迁入生成目录，触发器配置 ID 仍沿用普通整数描述，不推断新的引用选择器或范围限制。

批量迁移以参数契约等价为准：核对名称、顺序、类型、必填性及编辑器选项，不通过添加别名或改运行时默认值来迁就编辑器。`MobaTriggerAuthoringContractTests.SchemaBackedAction_PreservesAuthoringShapeAndRuntimePlan` 对照迁移前的描述符，验证同一份草稿导出一致，并由运行时加载和生成 Schema 校验。

`query_target_collection` 与 `remove_skill_param_modifiers` 已使用目标组合声明，前者的 `result` 仍是必填整数输出（保留 `collection` 别名），后者的 `source_id` 仍只要求存在（保留 `source` 别名）。两者的作者化目标字段组继续保持原顺序、选择项及引用策略。新增相同组合的动作不需要增加生成器或编辑器分支。

`heal` 和 `add_shield` 已使用数值来源组合声明，保留标量回退、公式参数、组内至少一项、旧目标读取方式及枚举宽松校验。护盾的共享和转移策略仍为仅运行时参数；输出、反击技能等级参数和其余展示字段沿用原顺序。伤害类型、伤害原因、护盾叠加与消耗策略的选项由枚举成员声明生成；伤害行为及其他手写目录继续复用其中的公共枚举选项。新增使用相同组合的动作无需重复编写数值来源字段或读取代码。

`give_damage` 已迁入生成解析和作者化目录：数值引用保留到执行阶段，存在标识复用原参数别名，目标读取继续使用原上下文语义。partial Schema 只保留基础伤害来源、额外引用、缩放、范围和成对参数等跨字段约束，并复用公共校验方法；原校验顺序和消息不变。作者化 `damage_amount` 组仍使用原字段集合，不把其他运行时可接受的来源自动加入该组。仅运行时的目标命中计数字段仍隐藏。`GeneratedDamageAction_PreservesAuthoringShape` 和 `GiveDamageValueRefTests` 分别核对作者化形状与运行时引用契约。

`adjust_damage_number` 已使用公式与备选标量互斥声明，保留固定零回退、原诊断、整数枚举输入和 `damage_modifier` 作者化组。`sample_skill_parameter`、`try_consume_resource` 已声明化，维持可选作者化输出及运行时必填存在性校验。三者不再手写注册或解析。

`modify_resource`、`consume_resource`、`convert_resource_to_heal`、`remove_buff` 和 `remove_shield` 已迁入生成目录。资源修改的最小及最大边界使用解析成功标识；资源消耗的内部失败消息使用构造默认值，原计划不开放该字段；资源类型选项统一消费枚举声明。资源修改、转治疗继续读取本次触发载荷中的目标字段；Buff、护盾移除保持原目标读取方式。护盾身份组沿用至少填写 `shield_id` 或 `instance_id` 的运行时检查及编辑器分组，附加校验使用生成别名，未增加类型或互斥约束。

`add_buff`、`source_buff` 已迁入生成目录。前者使用正整数配置引用列表，仍消费显式触发载荷；时长来源互斥及必填列表别名子集保留在附加校验中（`id`、`ids` 仍可解析但不能单独满足必填检查）。后者声明独立零回退数值来源、三个可选黑板输出及不消费本次载荷的目标组，保持原 `buff_id` 存在性校验，不新增公式加载期约束。两者均由构造参数声明生成解析及编辑器目录，不保留重复的手写注册入口。

`remove_area`、`remove_summon`、`shoot_projectile` 已迁入生成目录。区域移除区分运行时区域身份与区域模板引用，三种身份继续采用至少一项存在的校验及原编辑器分组；召唤物移除保留全部可选参数、整数原因及默认移除全部。投射物发射保留两个配置引用的存在性校验、非零跟踪标志、默认启用瞄准距离和两个可选输出；公式仍先进行加载期项校验，并在实际解析后应用快照捕获约束。三个行为保持原不消费本次载荷的目标读取方式，无需手写编辑器注册，不改变执行模块或生产配置。

`spawn_summon`、`spawn_area` 已迁入生成目录，通过工厂参数声明保留原 Args 构造入口。召唤出生属性继续使用原 JSON 约束及公共公式读取；持续时间互斥、精确字段检查和诊断顺序留在附加校验。区域增长与旋转扫掠由复合字段投影和局部读取器处理，复用此前读取的形状、尺寸及锚定参数；`replace_event_area` 保持仅常量布尔及单位置约束，`inner_radius` 继续仅运行时可读。单区域与批量区域共用显式目标组存在性、可选读取和 claim mask 读取与验证；未提供目标组时保持默认空请求，不扩大目标别名集合或改变字典键比较方式。两个行为不再手写编辑器注册，原展示顺序、引用与输出契约不变。

`spawn_area_batch`、`spawn_area_pattern` 已共用生成的 `SpawnAreaBatchArgs` 参数契约，分别保留动作身份与执行模块。批量目录必填 `area_id`、`pattern_count`、`pattern_apothem`、`pattern_edge_width`；布局目录将 `pattern_kind` 提升为必填，将 `pattern_edge_width` 降为可选，其余字段一致。两个运行时仍仅校验认领掩码及区域配置 ID 存在性，解析期间按原顺序拒绝矩形增长、旋转扫掠，不新增布局参数的加载期约束；默认矩形形状、非端点锚定、目标组和输出保持原语义。删除两份手写编辑器目录及手写 Schema 身份切换，不变更布局执行器、生命周期或生产配置。

`remove_projectile`、`cancel_skill` 已迁入生成目录。前者使用零参数工厂生成空目录，不从配置取目标，仍由执行模块从触发载荷取投射物。后者保留 `Auto`、`remove_all=true`、现有参数别名和目标组；枚举展示选项不收紧运行时取值，目标解析不消费本次解析载荷。两者不再保留独立编辑器注册。

`add_skill_param_modifier` 已迁入生成目录。`parameter_id`、`value`、`source_id` 依原顺序只校验存在性，目标组继续消费本次解析载荷，`priority` 默认 `10`。编辑器的四个操作选项引用框架枚举值，不改变运行时枚举读取；操作、来源和值是否合法仍由执行模块判断。

`start_auxiliary_skill` 已迁入生成目录。`skill_id` 仍是必填技能引用；运行时加载只检查精确键名是否存在，保留原缺参诊断。整数读取和动作目录由声明生成，施法者解析、正数 ID 检查和无槽位辅助施法继续由既有执行模块及施法协调器负责。

`adjust_damage_from_gameplay_counter` 和 `consume_gameplay_counter` 已迁入生成目录。`key_id`、`scope_payload_field_id`、`threshold` 仍只检查字段是否存在，并保留两种动作各自的合并诊断。数值仍先按单精度读取再存入 `double`，枚举在编辑器保持整数输入。计数器作用域求值、消费、伤害修饰和后续触发仍由原执行模块负责。

`damage_structure_from_minion` 的 Schema 与 MOBA 编辑器目录由同一声明生成。`RequireEmptyArguments = true` 显式要求空参数列表，完整加载拒绝额外参数且保留 null 错误文本；普通规则、模板和预校验导出通过生成的存在性校验以 TRG1215 拒绝额外输出键。未声明此策略的零参数动作不改变既有校验行为，直接调用 `ParseArgs` 的行为也不变。生产规则 `900005` 继续导出为同一零参数动作，伤害输入仍来自事件载荷。

`play_presentation` 复用生成的标量读取、校验和作者化目录。`template_id` 保留别名、仅检查存在和原诊断文本；`stop` 仍按非零读取，`scale` 默认 `1`，`target_mode` 仍展示为整数。工厂仅组装原参数对象，不开放 `request_key`，也不改动表现执行。生产规则 `30040021`、`30020404` 分别覆盖目标与投射物发射姿态的导出。

`join_shared_shield`、`leave_shared_shield`、`transfer_shield`、`remove_shared_shield` 仅生成运行时 Schema，不新增作者化目录项。池／实例标识仍按原别名检查存在；目标读取不使用当前动作的载荷解析上下文，转移策略不新增枚举校验。权重、上限与比例使用构造参数上的 `Float` 声明与 `Fixed64` 类型：全部实参读取后再转换，不再维护转发工厂。护盾事务保持在既有服务与执行模块。

目录回归对清单中的每个动作检查运行时 handler 和 Schema，再按展示名与分类的声明核对是否应进入生成目录；声明进入目录的动作继续核对首选字段名及必填性。不用动作名或参数类型推断目录归属。

#### 行为生成覆盖与保留边界

以 MOBA `[PlanActionModule]` 动作为口径，58 个行为中 50 个同时生成 Schema 与 MOBA 编辑器目录；5 个仅生成运行时 Schema（`debug_log` 使用框架目录，四个共享护盾相关动作不新增目录项）；剩余 3 个仍手写运行时 Schema。不计内部目标读取器 `target_query`，也不把生成动作中必要的业务校验算作待迁移项；事件和条件另计。

优先迁移同时维护两处、能复用现有参数声明的动作。`dash`、`jump`、`pull` 的五项连续运动参数仍共用 `MobaMotionContinuousSchemaReader` 和首选字段名。三个动作直接使用公开构造参数声明生成运行时 Schema 和 MOBA 编辑器目录，连续运动交给原读取器，`jump` 的落地列表沿用正整数解析，公开构造函数仍接收 `IReadOnlyList<int>`。落地列表在编辑器中仍显示于连续运动字段前，不改变运行时读取顺序。通用框架默认目录不依赖 MOBA。

`dash` 的 `collision_selection` 常量 0／1 限制由 `MobaPlanActionConstantRange` 声明；`pull` 的目标组不读取当前动作的载荷解析上下文，来源和缩放常量仍由附加校验检查，动态缩放值在解析后由原构造器校验。三个运动动作的编辑器字段顺序、运行时缺省值和动作执行均不变，MOBA 编辑器不再手写这三个动作的目录项。`reset_cooldown` 同样直接声明构造参数，保留可缺省比例的 Custom Reader 和现有数值来源约束。

`RuntimeActions_UseGeneratedModulesAndExposeSchemasToEditor` 逐项核对 Schema 中明确声明的作者化开放、生成目录和项目编辑器注册，不维护另一份动作名单。运动动作另走编辑器字段、导出和运行时解析的回归，防止依赖手写目录才能使用。

`add_num_var`、`set_num_var` 和 `set_var` 共用严格的 `target` 读取和参数形状校验，先检查目标，再检查值，保留各动作的原有诊断和异常。前两者共用数值解析并保留 `double` 精度；`set_var` 保留独立的多类型解析，黑板值引用由计划执行层物化后再交给 Schema。三者都保留薄 Schema，不套用生成器的默认值读取，不改框架编辑器入口或值表示。

这 3 个 Schema 是有意保留的实现，不是待清理的兼容层。当前生成器的黑板写入目标读取失败时会返回默认值；`Float` 参数即使投影到 `double`，也会先按 `float` 读取；而 `set_var` 还需要保留数值、布尔和字符串三种值。如果改用 `Custom` 后仍需手写整套严格读取和校验，就没有减少维护成本。后续有多个动作确实需要同一严格参数契约时，再考虑将其提炼为生成器的通用能力。

**核对规则读取的载荷字段。** 在规则工作区点「引用」，查看当前草稿的条件、动作和分支中显式选用的 Payload 字段。当前覆盖投射物命中、生成、到达、周期、退场，区域延时结束、进入、穿越、离开、周期，伤害事件的被动订阅，以及技能 `RulePlan`、`Timeline` 和 `Window`。核对既看数值访问器，也看字段在该阶段是否可用：`projectile_exit_reason` 只在投射物退场直调中可读；`area_residence_ms` 和 `area_residence_ratio` 依赖停留采样，不能从上述区域阶段直调读取，也不能把区域离开当成施法区域结算。不可读时显示节点和参数路径；事件映射不明、混用未核对入口或字段依赖运行配置时显示未知。即使已索引入口支持读取，也不证明所有动态调用或实际取值有效。重新打开「引用」可刷新；这项检查不参与发布，不展开外部节点组或子规则，也不分析表达式和隐式读取。

`Timeline` 效果经过 `EffectContextWrapper`，数值访问器解包后读取 `SkillPipelineContext`；`Window` 的开启、周期、关闭回调则直接使用 `SkillPipelineContext`，不是独立的窗口事件载荷。只有 `Channel` 窗口且 `ChannelIntervalMs > 0` 时才核对 `TickTriggerIds` 的载荷；其他窗口的残留周期引用以及非对应阶段类型的字段只保留定位，不判为可用调用入口。窗口中断不等同于执行关闭回调。

#### 载荷字段 ID 的来源

字段 ID 是供运行时访问器使用的键。以 `scope_payload_field_id` 为例，计划保存 `target_actor_id` 的字段 ID；执行动作时，再用该 ID 从本次载荷取出目标 Actor ID。现有 Payload 值来源导出 `PayloadField` 读取引用，不能用它替代字段 ID 常量。

| 入口 | 字段依据与当前缺口 |
| --- | --- |
| 事件订阅 | 从规则选中的事件以及 `MobaTriggerEvent` 声明获取载荷类型；编辑器用事件目录，运行时用生成的事件映射。目录展示字段不等于运行时保证可读；开放字段 ID 前，须核对正式路径和对应整数字段读取契约。 |
| 阶段直调 | 以调用方规则引用所在的配置字段、阶段及它实际传入的载荷为准，不读被调用规则的 `EventName`。例如 Buff `32010404.OnRemoveEffects` 调用 `Global + Callable` 规则 `30010420`，由 `BuffStageEffectExecutor` 传入 `BuffTriggerContext`；`target_actor_id` 对应已发布常量 `247416154`。 |
| 未绑定、动态调用或多入口 | `BattleTriggerAnalysisIndex` 能定位部分已发布配置引用，但不证明已枚举所有调用方；配置选规则时展示的阶段提示也不是可机器校验的字段契约。不能用命中的第一条引用或订阅事件来猜直调载荷。 |

**当前选择器：**通用编辑器按参数语义展示字段并沿用 `payload:` 字段 ID 生成规则；MOBA 注册已核对的玩法生命周期整数项、`damage.apply.after` 的目标 Actor，以及 Buff 移除直调的目标 Actor。要修改 Buff 移除规则中使用字段 ID 的动作参数，先从工作簿 `OnRemoveEffects` 下「校验并查看触发器」打开规则，再选「按移除载荷编辑参数」，核对对话框列出的调用入口完整后继续。已发布索引用于拒绝未绑定或含其他已知入口的规则，不能代替作者核对动态调用；普通工作区打开 `Callable` 时不借用事件目录。

多个已声明入口只提供共同支持且同义的字段；未绑定、来源不全或无公共字段时保留原值，不清空或自动重映射。选中的 `target_actor_id` 仍导出为 `Const(247416154)`；不改变运行时动作、载荷、计划格式、派发或发布流程。

### 先规范逻辑层，再改善发布体验

下一批先以示例的真实战斗路径为准，明确规则怎么装配、事件怎么派发、领域怎么调用。发布继续使用现有入口；等调用约定稳定后，再用这些约定补规则引用和验收场景导航。性能细查不作为本阶段前置条件。

| 顺序 | 当前源码落点与首批核对内容 |
| --- | --- |
| 1. 构建与装配 | `PlanTriggeringStage` 初始化动作、执行启动校验、注册非玩法的全局事件计划；玩法注册和所有者安装另有各自入口。先核对同一生效记录如何取得计划和执行根、由谁注册并持有句柄，明确新规则应复用哪条装配路径。既有目录规则覆盖聚合的语义不变。 |
| 2. 派发 | 区分向 EventBus 发布事实与按 ID 调用阶段效果。所有者事件通过 Runner 和所有者门禁，不能改成全局订阅；领域在同一阶段同时有事件通知和直接效果时，核查用途、派发次数与次序，不因名称相近直接去重。 |
| 3. 调用 | 投射物／区域／Buff 阶段的直调走 `MobaTriggerExecutionGateway`；Timeline 的 `ExecuteWithResult` 与 Flow RulePlan 的 `ExecuteRulePlan` 有不同的调用结果契约。先锁定未命中、执行失败与中断分别如何反馈给上层，再收敛可证明等价的取计划、作用域检查或上下文准备；不要用一个 `bool` 抹平差异，也不加新的兼容入口。 |

首批用维迦 Q 命中→被动成长→Buff 阶段表现串起显式直调和所有者订阅，再用古拉加斯 Q 自然到期覆盖区域阶段。复用现有场景和定向测试，核对**构建用的是哪条生效记录、谁持有订阅、同一事件执行几次、跳过或失败如何返回**。先固定现有行为；任何改变时序、所有权或结果含义的方案先走机制准入。若后续修改共享世界执行链，分别验证帧同步与状态同步；发布和编辑器体验排在这之后。

#### 维迦样例的代码调用链

| 环节 | 现有实现与扩展落点 |
| --- | --- |
| 发射与命中 | `SkillTimelinePhase` 对打点调用 `ExecuteWithResult`；仅 `Failed` 且该打点设了 `AbortOnFailure` 才因效果结果中止 Timeline。模拟投射物命中时先由 `MobaProjectileStageTriggerExecutor` 发布命中事实，再由 `MobaStageTriggerService` 传递带目标和原施法来源的 `ProjectileHitArgs`，先直调 `OnHitEffectId`，再直调 `OnHitTriggerIds`。两者都是按 ID 执行，不等同于命中事件订阅；同一个规则不要重复填入两个引用。 |
| 结算与被动 | `DamagePipelineService` 提交伤害后发布 `damage.apply.after`，载荷是带攻击者和受击者的 `DamageResult`。被动 `TriggerIds` 由 `MobaPassiveSkillLifecycleService` 写入 `OngoingTriggerPlans`，再由 reconcile 安装或释放。`MobaTriggerPlanSubscriptionService` 通过框架 `RegisterPlan` 与 `ITriggerPlanDecorator<IWorldResolver>` 安装类型化执行器，按 ownerKey 持有句柄；先经过门禁和来源解析，再用所有者黑板求值；执行时再次检查门禁，动作成功后才完成所有者门禁。伤害参与者不是订阅所有者，规则条件需要显式区分两者。 |
| Buff 阶段与表现 | `BuffLifecycleNotifier` 在新增 Buff 时先发出应用通知等观察输出，再按 `OnAddEffects` 直调。`BuffStageEffectExecutor` 准备阶段上下文、冻结来源并传递 `BuffTriggerContext`；由 `PlayPresentationPlanActionModule` 产生表现请求，不调用 Unity 实例。阶段直调不向 Buff 或投射物返回 Timeline 的中止结果。阶段上下文、来源快照、载荷谱系共用 `MobaBuffTriggering.Stages` 的执行类型映射，添加沿用 `BuffApply`，周期和移除保留各自类型。 |

**新增玩法事件规则：** 将有事件的 `Global` 规则引用到当前玩法的 `TriggerIds`。普通全局事件和玩法事件共用[事件计划装配](design/08-GameplayModules/02-TriggeringSystem.md#64-moba-计划绑定与释放)：有执行根时，只执行同一条生效记录的根；没有根才使用扁平计划。不需要为了通过玩法校验在树外重复声明动作。有时限的玩法仍需在 `gameplay.time_expired` 的有效动作中声明 `end_game`；树内需要调度时使用已有的显式调度节点，而不是给动作叶子挂扁平调度。切换玩法仍由玩法服务退订旧规则；不影响 `OwnerBound` 门禁或阶段直调。

**新增被动监听规则：** 以 `30040001` 为例，作者化选择 `OwnerBound + Event` 并从被动 `TriggerIds` 引用；不在技能或伤害模块另写订阅。条件先区分事件来源和订阅所有者，再组合伤害值、来源类型和目标资格；条件未命中不执行动作，也不完成所有者门禁。移除被动后由计划收敛按 `ownerKey` 解绑；普通角色和召唤物清退时共用 `MobaTriggerPlanSubscriptionService.StopActorBindings`，不改两条清退路径的调用时序。退订清理该所有者的句柄、求值记录和订阅持有的黑板引用，不影响同一规则的其他所有者。

**订阅代码规范：** 普通计划和所有者绑定计划均由正式宿主服务通过 `RegisterPlan` 装配、持有并释放句柄。无消费者的 `TriggerScope` 转发层已移除，不增设替代包装。框架 `AK1006` 将可静态确认的普通计划手写注册视为编译错误，包括相邻语句创建后仅注册一次的局部执行器；阶段直调仍是独立入口，不应改成事件订阅。低层 `Register` 保留给自定义触发器等正式扩展用途。

**同一个 Buff 既监听事件也直调阶段：** 小乔落星 Buff `10020301` 从 `TriggerIds` 安装 `10020312`（`OwnerBound + Event`，`damage.attack.before_calc`），从 `OnIntervalEffects` 直调 `10020311`（`Global + Callable`）。两条规则虽同在技能模块，只有前者注册到事件 Runner。原生产配置忽略重复施加；使用 `AddStack` 或 `RefreshDuration` 的 Buff 在刷新既有活跃实例时复用已有订阅和所有者黑板，不随层数增加监听。移除实例时解绑监听并停止以后周期的直调。`OnAddEffects` 不是「只首次安装」：叠层策略实际应用到已有实例时也会直调；忽略重复施加不等于取消 apply/refresh 事实通知。新增规则应先选入口，再分开核对订阅数量和阶段执行次数。

2026-11-24 已批准的数值扩展：`magnitude_terms` 是有序 JSON 数组字符串，与旧 Base/Secondary 来源字段互斥。每项声明 `type`（0 Fixed、2 Attribute、6 SkillLevelParameter、7 HeroLevelSkillParameter）、`value` / `attribute` / `parameter`、可选 `coefficient`、属性项的 `coefficient_parameter` 及 `source_role`。例如 `[{"type":6,"parameter":"damage"},{"type":2,"attribute":4,"coefficient_parameter":"physicalAttackRatio","source_role":1},{"type":2,"attribute":5,"coefficient_parameter":"magicAttackRatio","source_role":1}]`。各项先按声明顺序求和，所得单一数值再进入已有生命项、倍率和一次标准伤害事务。技能参数读取原 Cast 的冻结表；属性按既有实时语义求值。整体冻结可沿用 `magnitude_evaluation=1` 与 `magnitude_capture`，不增加逐项持久状态；旧公式配置继续有效。

`spawn_summon` 可配置 `birth_attributes` JSON 数组字符串，每项为 `{"attribute":2,"magnitude_terms":[{"type":6,"parameter":"summonHealth"}]}`；同一属性不得重复。动作在创建前求得全部值，召唤领域按“模板 → 继承 → 显式覆盖 → 资源初始化”应用；Trigger 不直接写 Actor。`duration_skill_level_parameter` 从原 Cast 读取毫秒值，与固定 `duration_ms` 互斥。没有新字段时保持旧召唤路径。恢复读取既有实例属性、资源及寿命，不重新执行出生覆盖或历史召唤动作。

`payload_actor_type(participant, main_type, unit_sub_type?)` 从事件参与者读取既有角色分类（0 为目标，1 为来源）；角色或组件缺失时失败，不要求参与者仍存活或可选择。建筑同样属于 Unit 子类型，内容必须显式允许战斗子类型，不能假定 MainType Unit 已排除防御塔。

没有原始 Cast 时，同步正式效果可在自身 EffectExecutionScope 临时黑板中显式读写 `skill_runtime:effect.*`。每个效果身份独立持有黑板，作用域结束即丢弃，不合成 Cast、目标或子对象的持久黑板。原 Cast 效果保留既有黑板及回滚契约。普通未过滤的 Self 动作直接解析施法者身份，包括进入死亡时的生命周期 Buff；模板或过滤查询继续采用战斗搜索过滤，伤害与控制消费方仍各自检查合法性。

`spawn_area.forward_yaw_deg` 是可选的纯形状偏航角（默认 0，正值将 +Z 转向 +X）。瞄准相对位置偏移保留原基准；解析后的 Forward 沿既有 Area 快照路径保存。

`sample_skill_parameter(skill_id, parameter, result)` 读取施法者当前已学习等级及指定生产等级参数；未学习技能返回零，不改变原 Cast 参数快照。`try_consume_resource(resource_type, amount, death_cast_skill_id, result)` 原子支付独立周期消耗，返回数值 1/0，不因原 Cast 已预留激活消耗而跳过支付。所有者死亡时，仅有 `death_cast_skill_id` 对应的有效死亡施法权限才允许本次免费步进，否则返回 0。调用方先按结果分支，再应用效果。间隔调度及清理由既有 Buff/Continuous 管理，包括其回滚时钟。数值输出必须写入已声明的可写目标。

## 相对瞄准的区域放置与投射物地形层

`spawn_area` 区分世界偏移（`offset_x/y/z`）和瞄准相对偏移。`direction_offset` 沿归一化平面前向移动；`lateral_offset`（默认 0）沿右向 `(forward.Z, 0, -forward.X)` 移动。`position_mode=2` 以已提交瞄准位置为中心。偏移仅影响创建几何，组认领、布防、Enter 交付及生命周期保留既有契约。

生产投射物表的 `CollisionLayerMask` 为 0 时使用既有默认 `UnitMask | WorldMask`，非零时显式选择碰撞层。直接 Shoot 与发射器发射均在构造 SpawnParams 前解析，结果沿既有投射物快照及恢复路径传递。单位子类型和队伍过滤独立于地形层选择。批准及首批内容映射记录于 `plans/JinxLiveGameplayRepairAcceptance.md`（2026-11-11）。

## Ownership

- `Unity/Packages/com.abilitykit.demo.moba.view.runtime/Configs/MobaTriggerAuthoring/Packages/` 包含技能、Buff、被动和玩法四个生产触发器编辑模块。
- `Unity/Packages/com.abilitykit.demo.moba.view.runtime/Configs/MobaTriggerAuthoring/Sources/` 包含可编辑源快照，应通过工作区保持各 Source 同步。
- 相关技能流程展示位于 `Unity/Packages/com.abilitykit.demo.moba.view.runtime/Configs/MobaSkillFlowAuthoring/`。
- `Unity/Packages/com.abilitykit.demo.moba.view.runtime/Resources/ability/ability_trigger_plans.json` 和 `src/AbilityKit.Demo.Moba.Console/Configs/luban/ability/ability_trigger_plans.json` 是生成的运行时产物。
- 历史 `J-资源节点表.xlsx` 的 `Ability节点` 表、旧 Source 聚合及清单已退出生产源及发布目录；`Resources/ability/triggers/` 历史分片也已退役。验收草稿及覆盖率直接读取正式技能、Flow 与生效 Runtime Plan，不从历史资源重建生产规则。两个缺失配置行的旧教程引用（Buff 100001、查询 101）在一次性迁移中映射到既有示例 Buff 1、范围查询 1。
- 空被动条目 10060000 因墨子被动表引用而保留为仅调试标记。

## 事件名与运行时绑定

**全局玩法样例 `900005`。** 在 `moba-gameplay.trigger.json` 配置 `Global + Event`，从目录选 `minion.base_damage`，不填条件，添加零参数动作 `damage_structure_from_minion`。动作的编辑器目录与运行时 Schema 共用声明，不单独注册字段。导出以 `TriggerId`、全局作用域和同一稳定事件 ID 为准；运行时由玩法配置的 `TriggerIds` 选择规则，`MobaGameplayTriggerBindingService` 校验后通过公共注册入口绑定并持有句柄，不另加启动时订阅。

兵线到达终点由 `MobaMinionWaveService` 发布载荷，动作模块转交 `MobaStructureService` 选目标并结算。生产者复用 `MobaBoundTriggerEvent.PublishTypedThenObjectIfSubscribed`；该规则目前由 `ResolveGlobalSubscription` 明确选择 `object` 通道，保持先发类型化事件、再按需发同载荷的顺序。验收一条兵线事件对下一目标只扣一次血；新规则复用已有事件时只改作者化内容与所属玩法的引用，不复制生产者或双发逻辑。

- 配置、编辑器和诊断保留可读名称；C# 固定事件复用所属领域的名称定义和类型化绑定，不在战斗发布点写裸事件名。事件 ID 延用 `StableStringId.Get("event:" + name)`；已发布名称不是可随意重命名的显示文案。
- 伤害、投射物、区域、施法与治疗的固定发布入口复用稳定 ID；伤害扩展阶段在阶段表首次验核时绑定。Buff 的 `buff.apply.<effectId>` 和 `buff.remove.<effectId>` 随 `BuffMO` 构造预绑定，保留原配置顺序和重复项，配置替换后用新实例的绑定。
- 区域服务的停留通知 `AreaStayEvent` 由 MOBA 转为 `area.tick`，该名称是执行 `OnIntervalTriggerIds` 的唯一阶段入口。旧 `area.stay` 已从 MOBA 阶段路由移除；框架的同名常量不属于 MOBA 发布契约。施法的字符串发布入口继续支持扩展事件；内建生命周期和普攻发射通过已绑定事件进入相同派发路径。
- 新增事实默认使用 `MobaBoundTriggerEvent.PublishTyped`，只发布生产者的类型化通道（投射物、玩法及英雄击杀参与事实沿用该入口）。已有的区域、Buff、施法、`health.change.committed`、实体生命周期、`unit.die`、召唤物生命周期和治疗后置使用 `PublishTypedThenObjectIfSubscribed`：先发类型化事件，再检查同 ID 的 `object` 订阅。治疗前置使用同名重载分别传入请求和事务，确保两通道的载荷不混淆；伤害管线仍使用先检查 object 订阅、跳过空类型载荷的 `PublishNonNullTypedThenObjectIfInitiallySubscribed`。这些入口只收敛已有发布语义，不推断或改变事件通道。`AKSG3007` 拒绝业务调用点直接用绑定的 Key 进行普通底层发布（包括可静态确认的单次局部 Key）；订阅、配置解析等仍可读取 Key。
- 清理 `object` 通道不能只查全局规则。`unit.spawn`、`unit.despawn` 和 `unit.die` 的全局规则仍走该通道；技能 `AwaitEvent` 初次订阅与回滚重绑也都按配置的事件名订阅 `object`，不受全局通道表限制，包含 `unit.respawn` 和召唤物的所有者事件。迁移时需先明确这些消费者的新通道与顺序，再移除旧发布。
- `AwaitEvent` 首次订阅与回滚重绑共用同一入口，以配置名计算稳定 ID，不区分固定目录项与动态名称。固定名称在 C# 中复用生产者的常量，动态名称沿用生产者的命名方式。配置等待前应确认生产者会发布 `object` 载荷；目录中有事件不等于可等待，例如投射物命中仅发布类型化通知。`unit.respawn` 和召唤物所有者事件的回归覆盖首次订阅和回滚重绑：纯类型化发布不会唤醒等待，双发时类型化回调完成后才过滤、捕获，后续 Pipeline 阶段仍由更新推进。治疗前置的两种载荷不能当作同一契约。
- Flow 工作台在 `AwaitEvent.EventId` 下显示「可等待」「仅类型化发布」或「发布通道未知」。提示读取生产者在 `MobaTriggerEvent` 或 `MobaTriggerPrefixMember` 上明确标注的 `Publication`，不根据订阅目录、全局规则通道或任意前缀后缀推断。它不改写名称、阻断保存或改变运行时；动态扩展和未核实声明仍可填入。P2 展示的 `damage.apply.after` 与 P1 展示的 `skill.cast.interrupt` 均已核实支持 `object` 通道；原 P1 的 `skill.charge.interrupted` 没有生产者，已从示例配置移除。新增或迁移发布通道时，先核对生产端和载荷字段，再更新标注，并验证由事件命中推进，而非仅验证超时后可以继续。
- 2026-12-15 用户确认只补齐 `SummonEventPayload` 的五个既有整数字段：`summon_actor_id`、`summon_id`、`owner_actor_id`、`root_owner_actor_id`、`reason`。世界装配注册一个类型化访问器，`AwaitEvent` 通过原有对象载荷适配读取相同字段和值。过滤未命中不写黑板，必填捕获仍按既有规则处理。派发顺序、全局规则校验和 `object` 通道退役均不在本批范围。
- 投射物的生成、周期、命中、退场统一引用框架 `ProjectileTriggering.Events`。事件订阅读取各自的物理通知载荷；阶段直调按配置传入 `ProjectileEventArgs` 或 `ProjectileHitArgs`，同名不等于同载荷。到达仅通过 `OnArrivalTriggerIds` 直调，`projectile.arrival` 是阶段标识，不进入发布绑定或编辑器订阅目录。
- 事件发布不代替阶段直调。调用方先判断领域资格并准备上下文，计划再判断谓词、执行动作。以区域为例：先发布事实，再显式直调阶段，最后清理本次事件上下文。不要通过订阅同一事实来补跑已直调的那条规则，也不要把条件未命中当成动作失败。

### MOBA 项目事件目录

项目内查询 Trigger 事件统一使用 [`MobaTriggerEventCatalog`](../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Systems/Eventing/MobaTriggerEventCatalog.cs) 的生成目录。声明分布在实际生产者领域和尚未迁移的中心目录；事件名仍由生产者所在领域定义，不重写名称或稳定 ID。新增精确事件优先在领域 `static partial class` 声明 `MobaTriggerEvent`，需要固定发布绑定时以 `BindingMember = nameof(既有事件常量)` 指定生成的 `领域类型.Bound.成员名`。属性的第一个参数决定事件身份，允许直接引用框架或嵌套事件常量，无需转发常量、手写绑定或重复声明载荷。同一宿主内不同事件不得共用生成字段名，生成器与 Analyzer 拒绝冲突声明和残缺清单。伤害、治疗已采用此流程，投射物四个阶段、单位死亡与英雄击杀、小兵基地伤害和建筑两个事件共九条精确映射也已迁至生产领域。仅由阶段注册装配的伤害中间事件仍只生成映射；单位生命周期前缀、Buff/Effect 动态前缀及目录外小兵内部通知维持原契约。

| 类型 | 登记规则 |
| --- | --- |
| 固定事件 | 先确认实际发布点和载荷。沿用前缀映射且需要类型化发布绑定时，在同一领域静态 partial 类声明 `MobaTriggerPrefixMember(事件常量, nameof(事件常量))`，继承前缀载荷并生成 Bound 字段及固定名称确认，不重复登记 `KnownEvents`。仅需确认名称的仍用 `KnownEvents` 或 `KnownGlobalObjectEvents`；需要独立载荷绑定时使用精确声明，例如 `unit.die` 和 `unit.hero.takedown`。不要为了让编辑器识别事件而新增精确映射。 |
| 动态事件族 | 记录命名方式、生产者和载荷绑定，不枚举运行时实例。例如 Buff 生产者按 EffectId 派生 `buff.apply.<effectId>`、`buff.remove.<effectId>`；召唤物生产者通过 `MobaSummonTriggering.Events` 派生 `summon.{spawn,despawn,die}.owner.<rootOwnerActorId>`。 |
| 包外扩展 | 扩展包在自己的模块内定义名称、生产者及载荷，建议使用独立前缀；由项目装配显式调用 `RegisterExact` / `RegisterPrefix`，或显式启用对应程序集发现。仅在包外加属性不保证进入正式运行时的生成清单。 |

运行时仍从 `MobaTriggerEvent` 声明生成映射，精确优先、最长前缀兜底。匹配到前缀只说明能选择载荷类型，不证明该事件有生产者。`KnownEvents`、`KnownGlobalObjectEvents` 和 `MobaTriggerPrefixMember` 共同生成固定名称确认契约；编辑器在载荷类型一致时据此开放字段 ID 与配置派生字段选项，不再维护手写名单。前缀成员与精确绑定共用生成和 Analyzer 校验；禁止同一事件重复登记、名称或生成字段冲突，以及其他映射遮蔽生成成员的实际载荷。技能、区域、Gameplay 生命周期、表现、单位生命周期和召唤物共 29 个固定成员已迁移；Unit Spawn/Despawn 在成员声明中显式标注 `GlobalObjectChannel = true`，保留原有 object 全局订阅。Buff 三个精确绑定与动态前缀映射也已迁至生产者领域，按 EffectId 和根所有者派生的动态绑定继续由运行时构造。此流程不改变编辑器目录资产、运行时配置校验、订阅通道或触发顺序。其他总线的内部通知不纳入此目录。

**全局订阅通道与实际载荷分别声明。** 普通全局规则与玩法规则共用 `MobaGlobalEventPlanRegistration`。默认订阅类型通道；`unit.spawn`、`unit.despawn`、`unit.die`、生命提交、治疗前后和兵线基地伤害由 `ResolveGlobalSubscription` 显式选择 `object`，并说明实际载荷是否不同。不能从结构体、前缀或生产者是否双发推断：`unit.respawn` 也双发，但全局规则仍选类型通道。`heal.apply.before` 的 Owner 规则读 `MobaHealRequest` 的已登记字段；全局规则收到 `MobaHealTransaction`，当前无已登记字段，选择器不再提示请求字段，编辑器与运行时完整性校验也不会将它们判为可读。事件目录的类型通道描述保持原样。新增事件默认无需补通道名单；涉及既有 `object` 通道时，与实际生产者核对载荷、顺序、单次命中与解绑。

**固定绑定不可手写。** MOBA 逻辑运行时需要为正式目录中的固定事件创建发布绑定时，使用生成的领域 `Bound` 字段。没有生成声明而手写正确载荷的静态绑定报 `AKSG3008`，已有生成绑定时重复构造报 `AKSG3006`。仅做订阅映射的事件不必生成字段；动态名称和目录外小兵内部通知不纳入此约束。

**中心目录保留项。** `effect.apply`、`effect.tick`、`effect.remove` 仍由框架 `EffectContainer` 使用 `EffectTriggering.Events` 发布 `EffectEventArgs`，MOBA 只保留订阅映射，不复制绑定。无发布者的 `on_buff_added` 与唯一订阅它的禁用规则 101 已一并从生产 Source、模块资产和事件目录退役；同号 Buff 配置及现有 Buff 派发不变。

MOBA 项目扩展直接投影 `MobaGeneratedEventMappingManifest` 已登记的精确与前缀映射，不再独立扫描运行时程序集的事件属性。事件目录与事件字段 ID 选择器共用仅含生成映射的 registry；运行时及编辑器均要求正式生成映射与全局通道契约，缺失时直接失败，不使用开发期反射回退或动态发现结果代替。包外事件不会仅凭同名属性或说明文字自动加入项目目录；需要显式接入项目的作者化扩展或目录资产，同时完成运行时映射登记。运行时主动开启的动态发现策略和通用事件目录资产的手动扫描入口不变。

项目扩展通过 `RegisterSubscriptionEvent` 声明由生成映射确定的订阅载荷。项目目录仍可补充显示名、分类、外部派发标记和同类型的人工字段描述（支持完整类型名和短类型名），但不能用其他类型覆盖订阅载荷。合并时按照精确优先、最长前缀匹配核对，包括资产在生成前缀下新增的精确条目；类型不一致时使用订阅声明的载荷描述并标明差异，不改写资产。未登记订阅契约的普通扩展和资产保留原目录行为。

`projectile.hit`、`projectile.spawn`、`projectile.tick`、`projectile.exit` 的默认目录与生产资产只保留作者化显示信息，不再声明 `ProjectileHitArgs` / `ProjectileEventArgs` 或其直调字段，也不保留未登记的 `projectile.` 前缀。载荷类型和字段描述由项目扩展的订阅映射补全。未填写载荷类型且没有字段的作者化补充不是冲突项；合并后的目录保留其显示信息，不回写生成字段。直调入口仍按真实调用方核对，Callable 的普通 Payload 字段、表达式字段和字段 ID 选择均不从遗留事件名取得；已核对的直调字段 ID 仍按调用方契约提供。回归同时检查生成映射、原始资产和项目合并目录。当前收紧的是类型归属，不代表反射投影或同类型人工字段描述已经证明运行时访问器支持。

新建项目、事件目录的「加载 MOBA 作者化补充」以及 `SyncEventCatalogBatch` 共用 `CreateMobaEventOverrides`。同步入口重建项目绑定的默认作者化目录，不生成模块、源文件或运行时计划；自定义目录不能当作默认目录重建。初始迁移通过项目合并目录解析条件载荷，生产导出与校验使用相同的项目验证上下文，不再使用独立的静态默认事件目录。

#### 完整数值载荷访问器的声明式接入

`GameplayLifecyclePayloadAccessor`、`MobaMinionBaseDamagePayloadAccessor`、`MobaStructurePayloadAccessor` 使用 `GeneratePayloadAccessor` 声明数值字段路径、真实载荷成员与转换方式，不再同时维护 `GeneratePayloadFieldIds`、手写读取分支和默认目录字段表。完整访问器按一个载荷类型声明；同一 payload 不允许多份完整声明，访问器需为可通过无参构造器创建的 partial 类。MOBA Generator 使用共享 Contract 生成强类型接口、稳定字段 ID、`SupportsField`、`SupportsIntField`、整数与双精度读取以及只读 `DeclaredPayloadFields`。Manifest 仅在声明所属程序集生成；Analyzer 校验不兼容的成员、冲突声明、不合法字段 ID 选项及不可构造的访问器。`WorldModulesStage` 统一调用 `MobaGeneratedPayloadAccessorManifest.Register`，按载荷类型生成并安装两个数值访问器登记；不再为完整声明手写中心注册项。事件映射和生产者仍需按实际发布入口接入，不由数值访问器声明推断。

生成元数据的数值类型和整数读取能力分开描述：`DoubleOnly` 只生成 double 读取，不自动将浮点值取整。生命周期的 `frame_index`、`win_team_id`、`team_id` 可按 int 或 double 读取，另外三个数值字段只能按 double 读取，`reason` 不属于数值字段。`FieldIdLabel` 显式声明允许用于整数载荷字段 ID 选择的字段；选择器还要求已知精确事件或有生产者依据的固定前缀事件，不因任意前缀匹配开放字段 ID。

项目扩展从 `MobaGeneratedPayloadAccessorManifest` 获得完整字段描述，并以 `RegisterSubscriptionEvent` 的完整字段契约注册。对于已声明完整契约的订阅载荷，项目资产只补充作者化显示信息，同类型的过期字段也不能覆盖生成字段；资产本身不会在合并时被改写。尚未迁移完整声明的类型仍沿用原目录规则，不能把反射成员或旧字段表视为已证明可读。生命周期的默认目录及其五个精确事件已改为仅提供作者化信息。

本批覆盖 3 种独立载荷、20 个数值字段。其中小兵的 `wave_id` 使用显式 `NarrowInt64`，int 和 double 路径都保留原有 Int64 到 Int32 截断，禁止 double 路径绕过转换；建筑 `damage`、`remaining_hp` 使用 `DoubleOnly`。生命周期、小兵、建筑的作者化目录只保留显示信息，小兵旧 `team_id` 属性、生命周期 `reason` 等未声明成员不加入字段选项；只有显式 `FieldIdLabel` 的整数可读字段进入字段 ID 选择器。已索引入口的静态载荷读取核对优先使用 Manifest 的同一 `SupportsField` 委托，不添加按新载荷类型分支；旧共享访问器的直接阶段和配置依赖检查仍保留。静态核对只证明字段支持，不承诺实战值或覆盖动态入口。

后续优先梳理 `MobaBattlePayloadAccessor` 的逐载荷声明、`SkillPipelineContextPayloadAccessor` 的动态技能参数和阶段相关采样；能够完整表达的固定字段优先生成，配置依赖、上下文转换和阶段有效性不应被静态字段表替代。涉及共享 battle 字段的 `IsKnownFieldId` 仍按原有适用范围判断，不因新增完整声明将任意载荷字段扩大为技能直调可读字段。

首批验收（2026-12-18）：`moba-codegen` 门禁通过（85 个生成器契约测试、5 个分析器配置测试及归属检查）；Unity 定向回归 9/9 通过；`SyncEventCatalogBatch` 同步 65 条目录项，`CheckRuntimeBatch` 确认 Unity、Console 计划与生产模块一致。

注册收敛及小兵、建筑迁移验收（2026-12-18）：`moba-codegen` 门禁通过（85+5 项及归属检查）；Console 定向回归 39/39 通过，包含真实世界注册、20 个字段的类型化及装箱读取、波次 ID 越界截断和基地伤害结算；Unity 定向回归 24/24 通过，包含作者化目录和读取核对；正式目录同步 65 条，`CheckRuntimeBatch` 通过。未重新发布计划，也未重跑归档全量迁移。

治疗、生命变化及单位事件继续沿用完整访问器声明：`MobaHealRequestPayloadAccessor`（7 个字段）、`MobaHealthChangeResultPayloadAccessor`（12 个）、`MobaUnitDiePayloadAccessor`（8 个）、`MobaUnitEventPayloadAccessor`（1 个）。累计覆盖 7 种载荷、48 个数值字段。治疗请求、生命变化数量和死亡伤害仍只允许 double 读取；`allow_dead_target` 的数值读取仍为 0/1，作者化类型仍为 Boolean。`overheal_value` 的原有计算收敛到生命变化结果的派生属性，不为非治疗结果推导溢出治疗量；单位死亡中的目标/攻击者等字段别名保持原路径和 ID。单位普通事件仅声明原本支持的 `unit_actor_id`，不把 `team`、`main_type`、`unit_sub_type`、`owner_player_id` 或 `killer_actor_id` 等旧目录字段误认成可读载荷。删除对应共享访问器的字段组、手写读取、中心注册及默认目录字段表，`IsKnownFieldId` 保持原有集合语义，未扩大整数载荷字段 ID 选择许可。

共享访问器仍有 7 类待整理：`AttackInfo`、`AttackCalcInfo`、`DamageResult`、`SummonEventPayload`、`AreaEventArgs`、`ProjectileEventArgs`、`ProjectileHitArgs`。优先核对静态字段的实际读取类型、嵌套成员访问和 int/double 路径；召唤物原本仅注册整数访问器，不能直接迁移为默认同时注册整数及双精度的完整访问器。区域/投射物的阶段有效性及配置驱动技能参数仍独立核对，避免为追求声明覆盖率无条件开放字段。

治疗与单位迁移验收（2026-12-18）：Console 定向回归 69/69 通过，覆盖真实世界注册、类型化和装箱读取、布尔转换、治疗溢出边界、字段别名及原可读范围；Unity 109 项通过 106 项，其中本批新增的 12 项目录与读取核对全部通过。扩大到旧共享兼容测试后发现三项非本批读取链问题：`ContextSourceResolver_ConflictingFormalProvidersFailFast` 的异常文案断言、`ContinuousContextLifecycleBinder_DoesNotEndBorrowedParentContext` 的反射构造器匹配、`ProjectileLinkService_LauncherRecordConsumesRetainWithoutLosingSource` 的缺少技能运行时服务依赖。暂不修改这些独立用例或生命周期机制。正式目录同步 65 条，`CheckRuntimeBatch` 确认 Unity、Console 计划与生产模块一致；未重新发布计划，未修改 Generator/Analyzer，也未进行两种网络同步模式全量回归。日志位于 `local/Logs/dotnet/20261218-123448-moba-battle-payload/` 与 `local/Logs/unity-manual/20261218-123553-moba-battle-payload/`。

攻击请求及伤害结果迁移：`MobaAttackInfoPayloadAccessor`（12 个字段）与 `MobaDamageResultPayloadAccessor`（10 个字段）接入完整声明，累计 9 种载荷、70 个字段。`GeneratePayloadAccessor` 的 `SourceMember` 支持以点号分隔的实例成员路径，例如 `nameof(AttackInfo.BaseDamage) + "." + nameof(CombatNumberValue.Value)`；Generator 与 Analyzer 共同解析继承成员及每一级可读且可访问的实例字段/属性，校验终值转换类型，不接受任意表达式。生成读取按路径逐级求值，中间引用为空返回 false，每级只读取一次；保留原有整数/双精度能力，不直接改读定点内部值。伤害结果的 `target_actor_id` 通过 `FieldIdLabel` 保留唯一已许可的订阅字段 ID 选项；Buff 移除直调契约仍独立提供。运行时装箱及技能上下文现有路由使用同一生成访问器，替换旧分支，不改变 legacy 字段 ID 归一化范围。攻击请求的生命值采样及伤害结果的护盾吸收字段由真实访问器补全作者化目录，不改变生产者采样。

待确认的计算阶段差异：`AttackCalcInfo` 的静态支持表声明 14 个字段，但读取会委托 `AttackInfo`，因此还可直接读取未声明的 `target_hp`、`target_max_hp`。生产者在攻击创建/计算前派发之前采样，计算阶段并不重新采样；此外现有 `final_damage` 读取 `Attack.FinalDamage.Value`，实际结算阶段另有 `calc.FinalDamage`。本轮只将委托目标替换为生成访问器，保持这两项行为不变，回归明确锁定差异。建议后续按既定 14 字段建立完整声明，拒绝两个未声明的计算阶段生命值字段，并继续保持 `final_damage` 的现有读取来源；如果需要改为计算阶段最终伤害或开放攻击前生命值快照，则先确认明确的字段语义和阶段契约。涉及该决策的迁移待批准。共享访问器还剩计算阶段、召唤物、区域、投射物生命周期和命中五类，能够保持既定契约的独立迁移可继续。

攻击与伤害结果迁移验收（2026-12-18）：`moba-codegen` 门禁通过（93 个生成器契约测试、5 个分析器配置测试及归属检查）；新增用例执行生成的嵌套访问器并验证继承、空引用、单次求值和非法路径诊断。Console 定向回归 38/38 通过，Unity 定向回归 43/43 通过；正式目录同步 65 条，`CheckRuntimeBatch` 确认 Unity、Console 计划与生产模块一致，仓库结构检查通过。未重新发布计划，也未重跑前批独立失败用例或两种网络同步模式全量回归。日志位于 `local/Logs/test-gates/20261218-125825-moba-codegen/`、`local/Logs/dotnet/20261218-125921-moba-attack-payload/` 与 `local/Logs/unity-manual/20261218-125943-moba-attack-payload/`。

计算阶段差异已确认并实施：`MobaAttackCalcInfoPayloadAccessor` 复用完整声明及嵌套路径生成能力，明确声明 14 个字段，累计覆盖 10 种载荷、84 个数值字段。前 10 个字段读取 `Attack` 的成员，后 4 个字段读取计算阶段的 `RawDamage`、`MitigatedDamage`、`ShieldAbsorb`、`HpDamage`。`final_damage` 仍读取 `Attack.FinalDamage.Value`，不改读计算阶段内部的 `FinalDamage`；`Attack` 为空时仅依赖该引用的字段不可读。计算阶段的 `target_hp`、`target_max_hp` 在强类型、装箱和技能上下文读取中均拒绝，攻击请求及伤害结果中的同名字段保持可读。删除原计算阶段手写读取、支持表、中心注册和默认目录字段表，六个精确事件（`damage.calc.begin`、`damage.calc.after_base`、`damage.calc.after_mitigate`、`damage.calc.after_shield`、`damage.calc.final`、`damage.apply.before`）统一从完整生成契约取得字段，不改变事件派发及伤害执行流程。

计算阶段迁移验收（2026-12-18）：`moba-codegen` 门禁通过（93 个生成器契约测试、5 个分析器配置测试及归属检查）；Console 定向回归 38/38 通过，Unity 定向回归 60/60 通过，覆盖完整字段元数据、类型化及装箱读取、空引用、原攻击请求成员来源、六个事件的作者化目录以及启动时字段校验。正式目录同步 65 条，`CheckRuntimeBatch` 确认 Unity、Console 计划与生产模块一致，仓库结构检查通过。未重新发布计划，未修改 Generator/Analyzer，未进行两种网络同步模式全量回归。Console 首次构建遇到并行测试锁定默认输出 DLL，隔离构建输出后通过；未终止其他测试。日志位于 `local/Logs/test-gates/20261218-135310-moba-codegen/`、`local/Logs/dotnet/20261218-135816-moba-calculation-payload-r2/` 与 `local/Logs/unity-manual/20261218-135455-moba-calculation-payload/`。

召唤物迁移：`MobaSummonEventPayloadAccessor` 声明五个整数成员 `summon_actor_id`、`summon_id`、`owner_actor_id`、`root_owner_actor_id`、`reason`，累计覆盖 11 种载荷、89 个数值字段。原来仅注册整数访问器，但 `PayloadAccessorRegistry.TryGetDouble` 已支持整数回退，因此直接复用完整声明，不引入召唤物专用生成模式。保持生产者的原始整数（包括不同的直接所有者与根所有者），不推导身份或原因，不扩大 `IsKnownFieldId` 的技能上下文支持集合，也不新增整数载荷字段 ID 选择许可。`summon.` 前缀以及 `summon.spawn`、`summon.despawn`、`summon.die` 三个精确条目只保留作者化信息；所有者动态事件仍按既有前缀映射取得完整字段契约。删除旧手写读取、支持表、中心注册和默认目录字段表，不改变派发及恢复流程。

召唤物迁移验收（2026-12-18）：`moba-codegen` 门禁通过（93 个生成器契约测试、5 个分析器配置测试及归属检查），Console 定向回归 65/65 通过，包含完整声明、两种同步模式下真实所有者事件的等待与捕获、延迟召唤重演；Unity 定向回归 76/76 通过，包含召唤物前缀、固定事件及动态所有者事件的字段核对、字段 ID 选择和启动校验。正式目录同步 65 条，`CheckRuntimeBatch` 确认 Unity、Console 计划与生产模块一致。未重新发布计划、未修改 Generator/Analyzer，未执行两种同步模式的全量回归。日志位于 `local/Logs/test-gates/20261218-141111-moba-codegen/`、`local/Logs/dotnet/20261218-141440-moba-summon-payload-r2/` 与 `local/Logs/unity-manual/20261218-141208-moba-summon-payload/`。

待确认的对象边界差异：`SummonEventPayload` 虽不声明 `target_actor_id`，其 `TargetActorId` 属性仍可被 `SkillPipelineContextObjectPayloadAccessor.TryGetBattleReflection` 读取。注册表装箱 double 入口在具体访问器返回 false 后会尝试其他访问器，因此实际读取成功，与具体载荷的 int/double 读取及启动校验不同。Console 回归记录了该既有差异。本批不增加别名，也不为召唤物特判移除回退。建议下一批先盘点所有完整声明载荷的对象通道及 legacy ID 消费，确认后让完整生成契约统一接管这些类型的对象分派（区分已知类型但字段不可读与未知类型），只在没有完整契约且有真实消费者依据的类型上保留现有回退，逐步消除手写类型分支和反射读取。不直接修改框架注册表的全局回退语义。

对象分派收敛：`MobaGeneratedPayloadAccessorManifest` 从同一完整声明生成字段元数据、支持判定及按精确运行时类型索引的整数、双精度读取委托。`TryReadInt` / `TryReadDouble` 区分类型已接管（`handled`）与本次字段读取成功；完整声明类型拒绝未声明字段、非对应数值类型及无效成员路径，不进入原对象反射回退。`SkillPipelineContextObjectPayloadAccessor` 删除三个攻击载荷的手写读取实例与分支；11 种完整载荷、89 个字段自动接入对象通道，不修改框架注册表的通用回退契约。保留 Effect 包装、技能上下文、区域及投射物阶段的既定路由，保持对象注册项原支持集合；旧战斗字段 ID 归一化仅保留原三个攻击载荷范围，避免扩展别名。未迁移载荷的反射回退暂未删除，已确认 Buff 移除直调仍依赖其中的 `target_actor_id` 读取。

对象分派验收（2026-12-18）：`moba-codegen` 门禁通过（93 个生成器契约测试、5 个分析器配置测试及归属检查），包含执行生成委托、精确类型、未登记派生类型、空引用、嵌套成员单次读取及字段拒绝测试。Console 扩大回归 119 项通过 109 项，全部 10 项失败的用例名及错误与前一日基线 `local/Logs/dotnet/20261217-230724-moba-owner-bound-baseline/veigar-baseline.trx` 完全一致（Veigar Q/W 施法未在请求帧进入 Timeline 动作）；完整声明对象通道、召唤物两种同步模式事件等待与捕获及伤害相关定向用例均通过，不修改独立施法问题。Unity 定向回归 78/78 通过（含 Buff 移除与 Effect 包装读取），`CheckRuntimeBatch` 确认 Unity、Console 计划与生产模块一致。未重新同步目录或发布计划（目录字段未变），未执行两种同步模式全量回归。日志位于 `local/Logs/test-gates/20261218-142345-moba-codegen/`、`local/Logs/dotnet/20261218-142444-moba-generated-object-payload/` 与 `local/Logs/unity-manual/20261218-142444-moba-generated-object-payload/`。

战斗字段旧 ID 退役（2026-12-18）：进一步扫描 Console 配置与 Unity MOBA Resources 共 1048 份 JSON（包括计划、源配置及常量参数），未发现 `attacker_actor_id`、`target_actor_id`、`damage_value`、`reason_kind`、`reason_param`、`source_actor_id` 六个旧 `field:` ID 的整数值；核查 MOBA 源码、作者化资产和导出器，旧转换的直接使用仅为对象桥接及回归断言。对象通道删除这六个 ID 的归一化，只按正式 `payload:` ID 查询，支持判定及 int/double 读取一致拒绝旧编号，不保留攻击类型特判。技能点分字段（如 `skill.id`、`caster.actor_id`）仍有独立访问器和动作消费者，本批不混同退役。

Buff 阶段迁移：`MobaBuffStagePayloadAccessor` 将 `BuffTriggerContext.TargetActorId` 纳入完整生成契约，累计 12 种载荷、90 个数值字段。仅保留原反射有效的 `target_actor_id` 整数与 double 读取，不开放 `source_actor_id` 或额外 Buff 成员。工作簿 Buff Remove 字段 ID 选项与事件字段选项复用生成元数据的筛选方法；仅在原有 Remove 调用方约束下开放选择，不将 Add/Interval 或 Buff 订阅入口纳入该选择许可。引用索引从表声明识别三种 Buff 阶段 Global 直调，统一使用该载荷类型进行读取诊断；`BuffMO.TriggerIds` 不据此推断为直调。没有新增玩法机制、变更事件发布或调整正式配置。

本批验收（2026-12-18）：`moba-codegen` 门禁通过（93 个生成器契约测试、5 个分析器配置测试及归属检查）；Console 定向 72/72，覆盖实际世界的生成注册表、装箱访问、旧战斗 ID 拒绝、Buff 阶段和双同步模式的召唤事件；另执行正式 Buff Remove 消费者的到期及重新进入测试 5/5。Unity EditMode 初次 81/82，旧断言仍把 Buff 阶段标记为未知，调整为按明确契约检查不可读字段后复验 82/82；`CheckRuntimeBatch` 确认 Console 与 Unity 计划和生产模块一致。未执行两种同步模式全量回归。日志见 `local/Logs/test-gates/20261218-144421-moba-codegen/`、`local/Logs/dotnet/20261218-144442-moba-buff-payload/`、`local/Logs/unity-manual/20261218-144608-moba-buff-payload/` 及 `local/Logs/unity-manual/20261218-144855-moba-buff-payload-recheck/`。

反射清理下一批：除下述三个共享数值载荷外，`BuffEventArgs`、`MobaMotionHitArgs`、`MobaMotionLandingArgs` 等真实订阅或直调载荷也拥有反射可匹配的目标成员。这只证明成员形状匹配，不代表已有规则读取。先核对实际规则调用、数值字段及装箱读取语义，再判断是否需要声明式迁移；不要为删除反射补出不存在的字段。尚未完全接管的载荷暂保留原反射回退，不修改框架的通用注册表语义。

条件式访问器迁移（2026-12-18）：完整声明增加可选 `AvailableWhen` 布尔实例成员路径，复用源成员路径的可访问性、继承和中间引用判空检查。生成的 int/double 读取在访问值前验证条件；条件路径缺失、不可访问、静态成员、方法或非布尔成员由分析器拒绝，不接受任意表达式或反射。条件为假时仍保留静态类型支持判定，但实例读取返回 false，不把默认值作为有效采样。区域的三个原有字段迁移为 `MobaAreaPayloadAccessor`：穿越方向始终可读，停留时间和比例仅在 `HasResidenceSample` 为真时可按 double 读取。删除区域的手写读取、支持表、中心注册和对象分支，累计 13 种载荷、93 个数值字段。

作者化入口边界：生产者中仅 `ResolveCastAreaPlanActionModule` 构建包含有效停留采样的直调载荷，普通区域订阅不具备该采样。通用 `AuthoringDirectOnly` 元数据限制事件目录、字段 ID 选择和已核对订阅入口诊断，不改变运行时类型支持或有效性判断。区域事件目录由生成契约只投影穿越方向，删除原手写 `AreaFields`；现有区域名称、派发通道、直接调用诊断及采样条件保持不变。使用 `TriggerAuthoringMobaMigration.SyncEventCatalogBatch` 更新事件目录，不重新发布玩法计划。

本批验收（2026-12-18）：最终 `moba-codegen` 门禁通过（100 个生成器契约测试、5 个分析器配置测试及归属检查）；区域读取迁移后扩大 Console 回归 252/252（含区域／投射物／位移组合及恢复、真实采样伤害和双同步模式召唤事件）；补齐作者化入口元数据后 Console 定向复验 58/58，Unity EditMode 93/93，`CheckRuntimeBatch` 确认 Console 与 Unity 计划和生产模块一致。未执行两种同步模式全量回归。日志见 `local/Logs/test-gates/20261218-151202-moba-codegen/`、`local/Logs/dotnet/20261218-150721-moba-conditional-payload/`、`local/Logs/dotnet/20261218-151524-moba-conditional-payload-recheck/`、`local/Logs/unity-manual/20261218-150759-moba-conditional-payload/` 与 `local/Logs/unity-manual/20261218-151843-moba-conditional-payload-recheck/`。

反射消费者盘点：三份现行计划中没有 `buff.`、`on_buff_added` 或 `motion.` 事件订阅读取的正式记录；按 Dash 的 `hit_trigger_plan_id`、Jump 的 `landing_trigger_ids` 汇总 8 个引用目标。6 个目标没有原反射字段显式引用或相应 ID 常量，另两个同时具有 `damage.apply.after` 事件名称且引用伤害/原因字段，并非运动载荷可读成员。尚未证明 `BuffEventArgs`、`MobaMotionHitArgs`、`MobaMotionLandingArgs` 有数值反射消费者；对象身份解析和动作的隐式载荷使用是不同契约。本批不为这些类型增加生成字段或改变双重引用的既有行为，后续继续沿实际执行引用和间接读取核对，确认可以退役后直接移除回退。

投射物数值访问器迁移（2026-12-18）：`ProjectileEventArgs` 通过 `AvailableWhen = nameof(HasExitReason)` 声明退场原因，只在 `projectile.exit` 可读；`ProjectileHitArgs` 的 11 个固定字段统一由生成器读取。`DoubleOnly` 允许 Int32 源成员，技能等级仍只可按 double 读取，不扩大整数读取范围。新增类级 `GeneratePayloadAccessorOptions`：`ObjectOnly` 只进入生成的元数据及对象通道，不安装具体类型注册项；`DynamicDoubleFields` 要求提供 `SupportsDynamicDoubleField` 和 `TryReadDynamicDouble` 两个签名固定的 partial 方法，缺少实现时编译失败。生成器统一完成固定字段优先、配置依赖字段支持判定、动态 double 读取及失败值复位；动态字段不进入静态元数据，不参与整数读取。项目代码只保留实际配置参数的支持集合及实例参数读取，不改变原有配置注册生命周期和参数快照生成过程。

删除 `MobaBattlePayloadAccessor` 手写类型及其支持表、世界注册、对象分支和编辑器类型特判，累计 15 种载荷、105 个固定数值字段。投射物直调与框架订阅事件仍是不同的读取契约，不扩大订阅目录字段。退场载荷保留原对象通道注册边界，命中载荷由生成的完整契约接管。核对 Unity 与 Console 三份正式计划对应的命中引用（两份 Luban 各 32 个，旧位置 9 个）；`damage_value`、`reason_kind`、`reason_param` 等同名动作参数不等于载荷读取，`30020212` 中 `target_actor_id` 来自 `skill_runtime.effect.current_target` 变量。没有发现这批命中规则通过反射读取五个残留战斗字段的正式引用；对生成命中载荷统一拒绝未声明字段，包括继承的目标 Actor 成员，不影响领域目标解析接口。后续继续核对尚未接管的对象、包装层及间接字段引用，把通用反射回退替换为明确契约，不通过添加无消费证据的字段维持旧兼容。

本批验收（2026-12-18）：`moba-codegen` 门禁通过（101 个生成器契约测试、5 个分析器配置测试及归属检查），Console 定向回归 79/79，覆盖真实世界注册、固定字段的两种数值读取、装箱访问、动态参数注册和实例读取、固定字段优先、退场有效性及对象通道边界、双模式召唤事件；投射物碰撞、区域及位移组合回归 196/196；Unity EditMode 94/94。`CheckRuntimeBatch` 确认 Console 与 Unity 计划和生产模块一致，结构检查通过。未执行两种同步模式全量回归。日志见 `local/Logs/test-gates/20261218-153114-moba-codegen/`、`local/Logs/dotnet/20261218-153221-moba-projectile-payload/`、`local/Logs/dotnet/20261218-154120-moba-projectile-composition/` 及 `local/Logs/unity-manual/20261218-153457-moba-projectile-payload/`。

对象数值读取反射退役（2026-12-18）：对三份正式计划按五个残留字段的稳定 ID 核对显式 `PayloadField`、`ConstValue` 形式的间接字段 ID，并检查表达式文本及子规则调用。Unity 与 Console Luban 各 294 条规则中各有 26 条包含这些 ID（21 条 `damage.apply.after`、1 条 `damage.attack.before_calc`、2 条 `unit.die`、2 条无事件直接调用），旧位置的 98 条规则中有 6 条，均为 `damage.apply.after`。伤害／计算／死亡订阅使用已生成的载荷契约；无事件的 `30010420` 由 `Buff.OnRemoveEffects` 调用，读取已声明的 `BuffTriggerContext` 目标字段；`30030003` 由两个技能 Cast Start 和三个伤害事件的累加计数动作转调，沿用原始调用载荷，分别走显式技能访问器和完整伤害访问器。未发现必须依赖 `BuffEventArgs`、运动命中／落地载荷或未知管线上下文同名 CLR 成员的读取消费者。

删除 `SkillPipelineContextObjectPayloadAccessor.TryGetBattleReflection` 的两个重载及反射引用；解包 `EffectContextWrapper` 后仅路由显式技能读者或生成 Manifest。已知但不可读字段和未知载荷均返回 false、输出默认值，不尝试寻找同名成员，不新增补偿字段。保持 15 种生成载荷、105 个固定字段及配置参数读取契约；不修改框架注册表、玩法派发、身份解析或同步恢复。回归覆盖实际 Buff 订阅与阶段直调差异、运动载荷领域目标身份仍可解析、未知对象及包装上下文的五个同名 getter 均不被执行。

本批验收（2026-12-18）：Console 定向回归 111/111，实际生产规则消费者及 Buff／位移组合回归 21/21，Unity EditMode 93/93，仓库结构检查通过。保留双模式召唤事件回归，未执行两种同步模式全量回归。未修改生成器或正式发布配置。日志见 `local/Logs/dotnet/20261218-160323-moba-payload-no-reflection/`、`local/Logs/dotnet/20261218-160704-moba-payload-production-consumers/` 与 `local/Logs/unity-manual/20261218-160610-moba-payload-no-reflection/`。

作者化字段契约收紧：`MobaTriggerEventCatalog` 统一查询生成访问器、显式技能字段和正式订阅载荷类型。`MobaTriggerAuthoringExtension` 将生成字段（排除直调专用字段）作为权威目录；正式订阅类型没有数值读者时提供空字段列表而非反射 CLR 成员。字段 ID 选项仍限于明确发布的固定事件。项目事件资产只维护名称、分类、匹配模式等作者化元数据，不重复存储 Skill、Buff、Presentation 字段表；框架通用扫描器保留其他项目的默认行为。无数值字段不代表事件不可订阅，也不影响独立的领域对象和目标身份解析。运行时校验优先使用具体注册的支持谓词，已知无数值契约且未登记支持时拒绝显式 `PayloadField`，未知扩展类型不因缺少正式目录而被拒绝。

显式读者复用：`GeneratePayloadFieldIds` 同时生成支持谓词对应的只读字段路径列表，新增生成成员冲突校验。`SkillCastContext` 从同一声明提供 5 个真实固定字段，保留当前及旧字段 ID 读取、等级下限、动态技能参数及整数舍入语义；世界安装时使用当前世界解析器预先支持配置参数查询，typed 与 object 读取共享 Cast 访问器。配置动态字段不混入静态目录，编辑器审查标为配置依赖。完整生成访问器覆盖仍为 15 种载荷、105 个固定字段，另有 Cast 的 5 个显式固定字段。

本批核对（2026-12-18）：逐条检查 Unity、Console 正式载入目录与旧 Console 目录的 294／294／98 条计划，未发现依赖被移除的订阅字段的读取。本批不修改正式玩法计划、事件绑定或同步执行链。下一批继续迁移技能 Pipeline / Cast 的手写数值读取：评估通用生成固定字段读者与实例级配置动态读取的组合，保留真实消费契约，避免为技能类型增加专用生成器分支；进一步统一配置参数支持和间接字段 ID 校验。

本批验收（2026-12-18）：MOBA codegen gate 通过（生成器／分析器契约 101/101、分析器配置 5/5），新增路径声明生成用例 1/1，Console 定向回归 82/82，Unity EditMode 107/107；正式目录同步 65 项，`CheckRuntimeBatch` 通过，仓库结构检查通过。保留双模式召唤事件用例，未运行双模式全量回归。日志位于 `local/Logs/test-gates/20261218-172829-moba-codegen/`、`local/Logs/dotnet/20261218-173658-moba-payload-path-generator/`、`local/Logs/dotnet/20261218-172917-moba-payload-catalog/` 和 `local/Logs/unity-manual/20261218-173210-moba-payload-catalog/`。

实例级数值访问器（2026-12-18）：`GeneratePayloadAccessor` 支持 `SourceIsReader`，可声明签名已核对的 `bool(in TPayload, out int/double)` 业务读取方法，字段 ID、可用性检查、数值转换、支持判定和目录元数据仍由生成器统一生成。`InstanceDynamicNumericFields` 支持实例级动态字段判定与 double 原值／int 舍入读取，生成实例注册方法；不要求无参构造，不生成有状态全局访问器，不能与 `ObjectOnly` 或静态 `DynamicDoubleFields` 混用。静态 Manifest 仅保存这类访问器的固定字段契约，实际读取必须由已装配实例承担。

`SkillPipelineContext`（13 个固定字段）和 `SkillCastContext`（5 个固定字段）均使用上述通用能力，删除原来的逐字段 ID 比较和手写类型支持分支。保留固定字段现有及旧 ID、技能等级下限、施放配置快照、资源预留投影、冷却时序；固定字段匹配优先，不以动态字段覆盖既有字段。两个访问器复用 `SkillParameterPayloadReader`，按实际配置库及其 Version 更新参数名索引，读取仍以本次技能和等级表为准。世界注册和对象包装复用同一访问器实例。现有完整生成契约增加至 17 种载荷、123 个固定字段（其中两种为实例绑定读者），不扩展玩法字段或改变正式计划。

下一批：核对项目内已无实际调用方的仅 ID 生成声明及旧生成入口的退役条件；继续收敛对象包装访问器的类型分支与间接字段 ID 校验，确保新增实例读者不需要在编辑器目录或对象通道重复登记。

本批验收（2026-12-18）：MOBA codegen gate 通过（生成器／分析器契约 105/105、分析器配置 5/5），Console 定向回归 184/184，生产规则消费者 21/21，Unity EditMode 99/99；`CheckRuntimeBatch`、仓库结构及本批代码差异检查通过。覆盖双模式召唤订阅及状态同步组合消费者，未执行双模式全量回归。日志见 `local/Logs/test-gates/20261218-192124-moba-codegen/`、`local/Logs/dotnet/20261218-192525-moba-skill-payload/`、`local/Logs/dotnet/20261218-192724-moba-skill-payload-consumers/`、`local/Logs/unity-manual/20261218-192557-moba-skill-payload/`。

完整声明收口（2026-12-18）：已核对 `GeneratePayloadFieldIds` 没有正式消费者，删除该 Attribute、专属生成及分析逻辑、专属测试，不再提供仅生成字段 ID 的第二入口。`GeneratePayloadAccessor` 是固定字段唯一生成声明；仍被规则使用的 `LegacyFieldId` 和 `IncludeLegacyId` 保留，不改任何已发布字段 ID。目前仍覆盖 17 种载荷、123 个固定字段。

对象访问器收口：`MobaObjectPayloadAccessor` 替代技能专用命名的对象访问器，显式解包 `EffectContextWrapper` 后优先调用同一世界注册表的确切运行时类型访问器；仅无确切访问器时使用生成 Manifest（包括仅对象路径的阶段载荷）。`PayloadAccessorRegistry.TryGetExactInt/Double` 不进入 object 回退或候选遍历，区分访问器不存在与字段读取失败，避免循环分派及失败后换读者。新增实例访问器只需使用生成注册入口安装到当前世界，无需在公共对象读者增加分支。object 是运输边界而不是确定的载荷类型，不再提供技能和战斗字段的混合集合支持谓词；校验仍以正式事件声明的具体载荷为准。已有通用 boxed 分派及 double 到 int 回退行为不变。

下一批间接字段 ID 校验：动作常量里的 `scope_payload_field_id`、`target_payload_field_id` 并非 `NumericValueRef.PayloadField`。同名作用域参数也不承诺同一种读取：`advance_gameplay_counter` 读 double，伤害计数器和 `set_gameplay_var` 显式作用域读 int，目标解析器另有既定缺省目标语义。现有 `PayloadFieldId` 作者化语义及生成参数目录不足以表达读取种类，非泛型 `IActionSchema` 只暴露参数结构校验。下一批应从参数声明生成可供运行时查询的间接载荷引用契约，复用别名和 int/double 支持判定，区分可选零值、不可静态确定的表达式和直调未知载荷；不以参数名称或动作名称穷举校验，不仅凭编辑器的 `FieldIdLabel` 判定合法性。

本批验收（2026-12-18）：MOBA codegen gate 通过（删除已退役入口的 1 项专属用例后，生成器／分析器契约 104/104、分析器配置 5/5），Console 定向回归 185/185，生产规则消费者 21/21，Unity EditMode 101/101，`CheckRuntimeBatch`、仓库结构及本批代码差异检查通过。新增实例隔离、包装分派、未知对象和明确拒读回归；未改变正式计划，也未执行双模式全量回归。日志见 `local/Logs/test-gates/20261218-220821-moba-codegen/`、`local/Logs/dotnet/20261218-220953-moba-payload-cleanup/`、`local/Logs/dotnet/20261218-221539-moba-payload-consumers/`、`local/Logs/unity-manual/20261218-221217-moba-payload-cleanup/`。

间接字段引用（2026-12-18）：在 `MobaPlanActionArg` 的整数字段 ID 参数上声明 `PayloadFieldReadKind`，区别实际调用 int 或 double 的载荷读取器；允许零值缺省时声明 `PayloadFieldAllowsZero`，仅特定载荷执行分支读取时声明 `PayloadFieldReadOn`。生成器从同一声明生成动作身份、别名、读取种类和缺省策略的运行时目录、作者化 `PayloadFieldId` 语义；复用派生 Schema 的契约。禁止另设动作名／参数名白名单。目标组合的别名归 `MobaActionTargetSchemaReader`，在 `TargetRequest` 实际消费本次解析载荷时生成相同的引用契约及嵌套／扁平编辑描述；目标读者实际调用 double 再舍入，不等同于整数访问器。不改变 `UseTargetParseContext = false` 的既有读取行为。

运行时 `MobaTriggerPlanIntegrityValidator` 在实际执行叶上校验明确常量 ID，复用 Schema 的别名匹配及舍入，优先查询当前世界访问器支持（整数另有 `TryIsIntFieldSupported`），其次查询生成的静态读取支持。区分 double-only 字段与整数支持，未装配实例动态字段时不把未知判为拒绝；直调无确定载荷、未知扩展和动态表达式不猜测。消费计数器在技能初始化分支只要求非零标识，在伤害结果分支才读取该字段，使用载荷限制声明保持既定行为。编辑器保留可手填的字段 ID 与经过确认的字段选择器；显示标签不是完整有效字段集合，未给出选项不等于字段不可读。

本批验收（2026-12-18）：MOBA codegen gate 通过（生成器／分析器契约 107/107、分析器配置 5/5），Console 定向回归 197/197（含 12 项间接字段引用用例），生产规则消费者 21/21，Unity EditMode 127/127，`CheckRuntimeBatch`、仓库结构及本批代码差异检查通过。Unity 首轮两个作者化描述断言未区分是否消费载荷的语义，调整测试保留布局与读取语义的独立核对，复测全通过。正式执行计划不变，未执行双模式全量回归。日志见 `local/Logs/test-gates/20261218-224739-moba-codegen/`、`local/Logs/dotnet/20261218-224800-moba-indirect-payload-final/`、`local/Logs/dotnet/20261218-225121-moba-indirect-consumers/`、`local/Logs/unity-manual/20261218-225319-moba-indirect-payload-final/`。

调用方载荷审查（2026-12-18）：`ReviewPayloadReads` 同时消费普通载荷引用和生成的间接字段引用契约，按配置索引中的实际入口分别核对。编译与间接引用审查共用 `TriggerAuthoringArgumentPathResolver.EnumerateRuntimeActionArguments` 的参数排序、对象展开和列表展开；按真实别名匹配顺序选取间接 ID。明确常量使用与运行时相同的舍入及零值策略，动态 ID 或存在重复展开歧义的草稿保留未知；针对特定载荷分支的 `ReadOn` 不套用于其他已确认分支。间接 ID 解析出的字段也受原有投射物退场、区域停留采样、订阅作者化阶段限制，不因 CLR 载荷类型相同就认为各阶段都可读取。

`MobaTriggerEventCatalog.TryGetNumericReadSupport` 统一编辑器静态审查与运行时间接引用校验的三态结果：已知支持、已知不支持、未知。移除编辑器原有静态支持谓词入口及按技能参数名前缀判断动态字段的分支。未装配动态访问器时，即使字段名可见，静态目录无法确认的 ID 仍应标记未知，而不是认定不支持。运行时普通数值引用的既有阻断策略不变。框架 `PayloadAccessorRegistry` 分别保存整数及双精度支持谓词，数值查询包含整数回退，与登记顺序无关；已安装读者未声明支持谓词时不能依据另一读者的否定结果拒绝，替换读者时清除旧谓词。实际读取分派不变。

本批验收（2026-12-18）：Console 定向回归 198/198，生产规则消费者 21/21，Unity EditMode 182/182（包含作者化 Runtime Exporter、间接字段多入口及数值支持登记顺序回归），`CheckRuntimeBatch` 与仓库结构检查通过。正式执行计划不变，未执行双模式全量回归。日志见 `local/Logs/dotnet/20261218-231135-moba-payload-review/`、`local/Logs/dotnet/20261218-231427-moba-review-consumers/`、`local/Logs/unity-manual/20261218-231210-moba-payload-review/`。

配置驱动动态字段（2026-12-18）：在动态访问器的 `GeneratePayloadAccessorOptions` 中配对声明 `DynamicFieldPrefix` 和 `DynamicFieldNamesProvider`。提供者使用可访问的静态 `IEnumerable<string> EnumerateNames(MobaConfigDatabase)` 枚举字段后缀，生成器校验声明、读取种类及字段 ID 目录，生成配置查询契约。技能施法、技能流水线及投射物命中三种访问器复用同一技能等级表参数枚举，字段前缀与实际登记、快照构造共用常量。新增配置驱动读者时不需要在编辑器维护载荷类型或参数前缀名单。

外部调用方审查复用本次发布配置，每种载荷在本次审查中仅构建一次动态字段 ID 集合；普通读取与间接引用均可核对该集合。存在配置且声明了完整名称来源时可确认配置目录是否支持；未提供配置或未声明名称来源时保持未知，不把任意 ID 当作有效字段。目录内存在不保证具体技能、等级或投射物实例具有值。静态 Manifest 的投射物支持查询不再受进程累计动态登记影响；实际运行时登记、读值及数值类型不变。投射物的全局登记仍有真实运行时消费者，本批不擅自改变其生命周期。

`BattleTriggerAnalysisIndex` 将已核对入口的诊断名称、载荷类型及阶段字段限制合并为一份描述，编辑器复用该描述而不再另写直调阶段判断。订阅继续依实际事件映射解析载荷；未知入口保持未知，不宣称入口索引已由运行时自动生成。

本批验收（2026-12-18）：MOBA codegen gate 通过（生成器／分析器 110/110、分析器配置 5/5），Console 定向回归 199/199，生产规则消费者 21/21，Unity EditMode 191/191，`CheckRuntimeBatch`、仓库结构及代码差异检查通过。覆盖配置隔离、动态字段整数／数值区别、别名优先级、动态间接 ID、重复展开及既有阶段限制。正式执行计划不变，未执行双模式全量回归。日志见 `local/Logs/test-gates/20261218-232744-moba-codegen/`、`local/Logs/dotnet/20261218-233100-moba-dynamic-fields/`、`local/Logs/dotnet/20261218-233312-moba-dynamic-consumers/`、`local/Logs/unity-manual/20261218-233129-moba-dynamic-fields/`。

动态字段作者化（2026-12-19）：生成的 `MobaDynamicPayloadFieldCatalog` 同时投影路径、ID 和读取种类，原配置 ID 集合复用该投影。技能参数为 `Double`（支持整数舍入），投射物命中参数为 `DoubleOnly`。普通值路径、表达式候选与作者化校验使用同一编辑目录的字段查询；静态事件定义仍不保存配置驱动参数。项目目录按现有重建入口刷新，首次查询已确认的动态事件时读取发布配置，按载荷类型复用本次目录快照；读取失败不提供动态选项，不影响静态字段，也不拿历史进程登记补齐。未知事件后缀及没有确认直调契约的规则不扩展动态选项。

间接字段 ID 选择复用固定及配置字段描述，但必须显式有 `FieldIdLabel`，不能把全部可读数值当作可选的作用域或实体 ID。现有技能等级参数没有该许可，不自动加入 ID 选择器。动作描述从生成的间接引用契约取得读取类型及 `ReadOn`，目标组内外别名使用同一契约；每个已确认入口分别按消费者读取类型和载荷限制过滤，再求路径与语义交集，保留原值。未知入口、没有公共字段或未确认的直调仍不猜测。该批不改变实际读取策略、已有规则及阶段要求。

投射物累计登记盘点：正式世界在 `WorldModulesStage` 注册访问器时登记，`MobaGameplayTriggerRuntimeValidator` 与 `MobaTriggerPlanIntegrityValidator` 启动校验时也登记；另外 StateSync Console 测试及 Unity Headless 预测测试各有手写装配入口。实际 `ProjectileHitArgs.TryGetSkillParameter` 从载荷快照取值，与进程累计集合分离。累计集合影响 `MobaGameplayTriggerValidator` 的全局字段存在性校验及 `MobaProjectileHitPayloadAccessor.SupportsField`／世界 registry 的 double 支持查询；完整性校验无 registry 时也不会凭全局集合得到静态 Manifest 的配置支持结果。故不能直接删掉登记或仅删静态入口。

本批验收（2026-12-19）：MOBA codegen gate 通过（110/110、分析器配置 5/5），Console 定向 199/199、生产消费者 21/21、Unity EditMode 193/193，`CheckRuntimeBatch`、仓库结构及代码差异检查通过。新增覆盖实际发布配置的值引用／表达式候选／作者化校验一致性、静态目录隔离、未知入口、间接引用多入口类型约束。正式执行计划不变，未执行双模式全量回归。日志见 `local/Logs/test-gates/20261218-235309-moba-codegen/`、`local/Logs/dotnet/20261218-235458-moba-field-options/`、`local/Logs/unity-manual/20261218-235458-moba-field-options/`。

动态字段世界隔离（2026-12-19）：生成 Manifest 在世界注册时，针对配置驱动的动态 double 访问器使用生成目录构造独立支持谓词，`MobaConfiguredPayloadFieldIndex` 按配置实例及 `Version` 重新索引，技能参数实例读者复用同一索引实现。静态 `SupportsField` 只判断声明字段；动态字段需要配置上下文，不再由进程级累计集合决定。Manifest 未传配置解析器时不登记完整 double 支持谓词，静态契约仍可识别固定字段及禁止整数读取；传入解析器但当前尚未解析出配置时，世界谓词只确认固定字段，配置就绪后自动按实例刷新。实际命中载荷仍读取发射时取得的参数快照，字段从新配置删除也不抹去已有快照数值。

启动完整性校验和 Gameplay 校验共同消费 `MobaPayloadReadSupport`，单次校验按具体事件载荷复用当前配置字段集合；显式配置的生成契约优先于其他 registry 的动态支持结果，未提供配置且无世界支持时保留未知状态，不误报动态 double 字段缺失。普通数值与间接字段 ID 复用读取能力查询，并保留各自读类型。Gameplay Bind 校验也传入当前配置，不再按跨载荷的全局名单判断。正式世界与两个 StateSync 候选诊断装配均不再手写登记，删除累计集合、旧全局存在性接口及静态动态支持 hook，而不改变派发、快照、恢复和实际读取流程。上文早期批次的累计登记描述仅为迁移历史。

本批验收（2026-12-19）：MOBA codegen gate 通过（110/110、分析器配置 5/5），Console 定向 229/229、校验入口新增回归 3/3、生产消费者 21/21；Gragas 帧检查点恢复与发布技能预测重演合计 9/9，StateSync 正式输入批次、候选恢复及跳过两项启动校验的对照回归 18/18。Unity EditMode 扩展至 214 项，211 项通过，3 项上下文装配测试失败：`ContextSourceResolver_ConflictingFormalProvidersFailFast` 的预期冲突诊断不符，`ContinuousContextLifecycleBinder_DoesNotEndBorrowedParentContext` 反射构造不匹配，`ProjectileLinkService_LauncherRecordConsumesRetainWithoutLosingSource` 缺少 Cast runtime service。这三项需单独核对测试装配与现行上下文契约，本批未变更相关生命周期实现。`CheckRuntimeBatch` 确认两端执行计划一致。未执行双模式全量或 Unity Headless 候选预测回归；不宣称 Unity 门禁全绿。日志见 `local/Logs/test-gates/20261219-004322-moba-codegen/`、`local/Logs/dotnet/20261219-004445-moba-world-field-support/`、`local/Logs/unity-manual/20261219-004446-moba-world-field-support/`。

校验上下文收敛（2026-12-19）：`MobaPayloadReadSupport.TryGetSupport` 成为编辑器 `ReviewPayloadReads`、完整性校验和 Gameplay 校验的共同数值支持查询；返回 false 表示未知，返回 true 时通过 supported 区分支持与不支持。`IsUnsupported` 只包装该查询。每次校验复用按载荷类型缓存的当前配置 ID 集合，下一次校验重新取配置，不沿用旧结果。删除编辑器独立缓存及 `MobaTriggerEventCatalog.TryGetNumericReadSupport` 旧入口。入口确认、阶段限制和诊断严重性仍由各自调用方负责，不新增 registry 契约。回归覆盖配置重载移除字段、无配置未知及显式配置隔离。

上下文装配回归：冲突测试断言现行 `MobaCanonicalProvenance` 的具体冲突字段与值；Continuous binder 直接使用当前无参构造，保留借用父上下文不被结束的断言；Projectile link 使用 `WorldTestInjector` 注入必需 Cast 服务，保留 retain 消费后仍可读来源的断言。不修改生产生命周期代码或放宽依赖要求。

本批验收（2026-12-19）：Console 定向 232/232，生产消费者及双同步定向 48/48（21 项消费者、9 项帧检查点及预测重演、18 项 StateSync 候选恢复）。Unity 扩大至五个完整 fixture 共 401 项，首次 396/401；修正测试注入后 `MobaTriggerPlanPayloadCompatibilityTests` 37/37，上一批三项失败均解除。扩展范围仍有四项作者化契约测试待核对：`ExternalReferenceQuery_DoesNotInferPayloadFromAnUnverifiedEntryOrEvent` 使用已确认的 Buff 移除入口作为未知入口；`GeneratedBuffActions_PreserveListReferencesAndGroupOrder`、`GeneratedCooldownActions_PreserveAuthoringFieldsAndIdentityGroup`、`GeneratedSkillParamModifier_PreservesAuthoringShape` 的旧签名预期与当前字段 ID 语义标记不一致。本批不修改这些预期，不宣称完整 EditMode 门禁通过。日志见 `local/Logs/dotnet/20261219-010233-moba-read-support/` 和 `local/Logs/unity-manual/20261219-010314-moba-read-support/`。

`CheckRuntimeBatch`、严格仓库结构检查及本批代码差异检查通过；未修改正式配置或执行计划，未执行双模式全量回归。

平面配置引用收敛（2026-12-19）：运行时 `MobaTableTriggerReferenceCatalog` 统一被动、Buff、Continuous、玩法、投射物、区域六张表的 19 个引用字段，采用类型化读取描述，集中维护列名、诊断路径、作用域、单值／列表及已确认入口。`MobaBattleConfigReferenceValidator` 按行消费共同目录，保留原缺失、重复、作用域诊断和可选单值语义；`MobaTableTriggerReferences` 只保留作者化标签、工作簿可编辑许可和阶段提示，scope 与替换方式从共同字段取得。`BattleTriggerAnalysisIndex` 复用 `MobaTriggerEntryKind` 和共同载荷类型查询，阶段显示及可用性提示仍归编辑器。投射物命中单值先于命中列表的索引顺序与真实调用及原运行时校验顺序一致。Buff 订阅、Continuous、Gameplay 等未核确认载荷的入口仍为 Unknown；已知 scope 不代表已知载荷。不修改派发、配置或恢复语义，也不新增 Callable 字段启动阻断规则。

作者化契约回归：上一批四项失败已对齐已确认的 Buff 移除入口和生成目标字段语义。保留参数布局、类型、别名及组比较，并对实际具有间接读取契约的 AddBuff、ResetCooldown、AddSkillParamModifier 分别断言字段 ID 标记和 Number 读取类型，不给 RemoveBuff 或 GiveDamage 补猜测的字段许可。新增平面配置综合回归，覆盖全部 19 个引用字段的错误 scope、重复列表项诊断、单值路径及非正可选单值忽略语义。

本批验收：配置契约定向 35/35；Console 扩展回归 281/281（含生产消费者、帧检查点和 StateSync 候选恢复）；Unity 五个完整 fixture 401/401；`CheckRuntimeBatch`、严格仓库结构及代码差异检查通过。正式执行计划未改变，未执行双模式全量回归。日志见 `local/Logs/dotnet/20261219-081119-moba-reference-catalog/`、`local/Logs/unity-manual/20261219-081249-moba-reference-catalog/`。

技能 Flow 引用收敛（2026-12-19）：`MobaSkillFlowTriggerReferences` 集中读取 RulePlan 列表、Timeline 打点和 Window Open/Tick/Close 列表，复用 `MobaTriggerEntryKind`，并为编辑器索引和启动校验提供同源的字段路径。Sequence、Parallel、Race 使用 `Children`，Repeat 使用显式子阶段；启动仍按有效结构校验并保留展开上限，编辑器仍显示非活动分支的残留 ID，但不为其推断载荷。禁用的 Window Tick 只标未知入口，不跳过启动引用校验。Timeline 的施法请求不是效果派发，误填的正 ID 可在索引中定位但标未知，启动仍在事件路径上报请求格式错误；普通效果保留原索引、时序诊断、正 ID 要求和 Global 作用域。不改执行、恢复、正式配置或发布物。

本批验收：配置契约 36/36；Console 按上一批清单加新增用例 282/282（含生产消费者、帧检查点与预测重演、StateSync 候选恢复）；Unity 五个 fixture 402/402，`CheckRuntimeBatch` 通过。按类扩大 Console 范围时记录到四项额外失败：三项计时 Buff 诊断文案断言、一项 Annie E 的 Timeline 施法请求未进入执行帧；不在上一批筛选内，未在本批修复，也不作全量通过结论。日志见 `local/Logs/dotnet/20261219-093124-moba-flow-trigger-references/`、`local/Logs/unity-manual/20261219-093125-moba-flow-trigger-references/`。

Flow 工作台引用收敛（2026-12-19）：复合预览和阶段索引共用 Timeline 打点读取，保留预览的时间排序、同毫秒配置顺序以及施法请求不查 Trigger 的契约。定向校验用已定位阶段上的类型化字段解析 Trigger 跳转，不再把整个 Flow 转成 JSON 后按路径查找；只有精确的引用字段路径才返回 ID，不把事件级错误当成 Trigger 引用错误。发布差异的 RulePlan／Window 引用摘要复用同一字段目录，仍保留非活动字段用于对比。序列化属性编辑、源资产与发布行的完整比较、发布协议及阶段执行不变。本批没有新增生成器：引用已集中，剩余差异是展示、编辑和比较策略，而不是字段声明。

本批验收：Console 定向 282/282（含生产消费者、FrameSync 预测重演和 StateSync 候选恢复）；Unity EditMode 535 项中通过 530 项（含新增 12 项）、失败 4 项，因无图形设备跳过 1 项。4 项失败的用例名和错误消息均与 `local/Logs/unity-manual/20261215-071306-moba-direct-plan-diagnostics/results.xml` 一致，涉及源绑定显示、HFSM 转换观测和已发布打点数量，本批未修改其契约。`CheckRuntimeBatch`、严格仓库结构和差异检查通过。结果见 `local/Logs/dotnet/20261219-171640-moba-flow-workbench-references/`、`local/Logs/unity-manual/20261219-171640-moba-flow-workbench-references/`。

主时间轴与 HFSM 请求摘要收敛（2026-12-19）：`MobaSkillFlowTimelineBinding.ReadPoints` 在共同类型化引用读取之上集中维护展示排序，主时间轴、HFSM 摘要及复合预览均复用，保留同毫秒配置顺序。`EffectTriggerId` 只为普通正 ID 效果提供规则导航，施法请求即使误填正效果 ID，也不查询或打开该 Trigger；保留原配置供启动校验及差异诊断。主时间轴保留非正效果 ID 的诊断显示，轻量预览仍只展示正 ID 效果和施法请求。删除原工作台独立请求扫描，保留 `SerializedProperty` 编辑、源绑定比较与真实执行不变。

本批验收：Unity EditMode 七个 fixture 共 536 项，531 项通过（含新增读取契约用例），4 项失败的名称和消息与上一批一致，1 项无图形设备跳过。`CheckRuntimeBatch` 通过，严格仓库结构及差异检查通过。本批仅编辑器改动，未重复运行 Console 和双同步执行链。日志见 `local/Logs/unity-manual/20261219-192601-moba-timeline-hfsm-read/`。

类型化规则动作摘要收敛（2026-12-19）：Flow 投射物模板和 Battle Scenario 的 HFSM 请求规则筛选复用启动校验的 `MobaEffectiveTriggerActions.Enumerate`。删除模板独立递归和采样侧直接动作／单层 Sequence 判断；有执行根时不查扁平 Actions，分支及包装节点均由共同遍历处理。模板仍按动作 ID 去重并优先展示包含发射动作的规则；实演摘要仍只筛选已观测 Trigger ID，含请求的规则不等于请求动作已执行或状态已切换。不调整计划装配、执行和发布，不新增生成器或并行遍历器。模板摘要与采样筛选的回归覆盖分支、Repeat、Succeed／Fail、扁平动作排除及未观测规则排除。

本批验收：Unity EditMode 上一批七个 fixture 加三个模板／HFSM 筛选定向用例，共 539 项，534 项通过，4 项失败的名称和消息与上一批一致，1 项无图形设备跳过。三个定向用例全部通过，`CheckRuntimeBatch` 通过。完整技能预览 fixture 因包含大量演出和回滚场景耗时较长，扩展回归已停止，未取得完整结果；本批仅修改编辑器摘要，未重复运行 Console 和双同步执行链。定向结果见 `local/Logs/unity-manual/20261219-202121-moba-effective-action-targeted/`，未完成运行记录见 `local/Logs/unity-manual/20261219-201422-moba-effective-action-read/`。

发布内容索引的类型化收敛（2026-12-19）：`MobaExplainPublishedContent` 在固定发布镜像的同一次刷新内捕获聚合和目录规则文本，原始行仍供名称、原文件导航与显示使用，生效计划使用 `MobaTriggerPlanLoader` 的既有加载契约，按同一批目录枚举顺序读取覆盖项。未变化的刷新复用索引，测试 `Load` 也走该链路；规则来源损坏或计划解析失败时清空类型化结果并报告问题，不根据原始动作补推。`ContainsHfsmRequest`、主时间轴、ActionEditor 检查器及投射物模板已统一读取此索引和 `MobaEffectiveTriggerActions`，移除原先的扁平 JSON 动作识别及模板独立加载。保留请求施法动作与效果引用的原有区分，HFSM 标签只表示规则包含请求动作。本批不改运行时加载策略、技能执行及发布物。

本批验收：Unity EditMode 定向范围 541 项，536 项通过，4 项失败与上一批名称及消息一致，1 项无图形设备跳过。新增两项索引测试验证覆盖与引用展开、坏目录规则导致结果失效、正式运行时计划 ID 及动作叶 ID／路径一致、未变化刷新复用；更新的编译／命名动作和时间轴测试通过。CheckRuntimeBatch、严格仓库结构及差异检查通过。日志见 `local/Logs/unity-manual/20261219-204915-moba-trigger-snapshot-verify/`；仅编辑器改动，未重跑 Console 和双同步执行链。

对象关系及动作参数类型化收敛（2026-12-19）：对象关系复用 MobaEffectiveTriggerActions，删除 JSON 后代动作扫描；玩法关系从生效计划的 Action／Sequence／If 读取动作与分支，未支持结构仍显示未展开诊断。对象 ID、数值常量、参数别名和生成半径共用 ActionCallPlan.Args 的静态读取，拒绝动态、歧义、非有限或带实际变换的常量，不自行求值。投射物最远距离分支说明改读条件指令的只读单节点查询，不修改条件求值。机制摘要保留仅解释无显式执行树、无计划条件的简单规则的保守边界，排除非即时动作；已解释动作改用生效动作路径关联玩法图，不再依赖 JSON 对象实例身份。原始 JSON 保留配置导航、简单规则结构筛选及非动作表读取。

本批验收：Unity EditMode 562 项，557 项通过，4 项历史失败的名称与消息未变化，1 项无图形设备跳过。含框架执行节点 17 项及谓词 2 项回归，新增偏移和截断半径用例通过。CheckRuntimeBatch 通过，日志见 local/Logs/unity-manual/20261219-211741-moba-typed-explain-actions/。框架新增仅供静态说明的单节点值查询，不改变共享执行、状态或恢复链；本批未另行重跑 Console 与双同步专项。严格仓库结构及差异检查通过。

复合预览类型化收敛（2026-12-19）：复用同批次 MobaExplainPublishedContent 及生效计划，删除 ActionsOf、JSON 动作 ID／参数解包及旧查询委托入口。MobaStaticPlanReader 统一说明层常量、ID、别名歧义读取，并按计划谓词、调度、执行门控、节点进入条件和动作调度／执行策略判断是否属于直接动作／Sequence 的即时结构。静态叶枚举只用于发现可能位移，不作为已执行顺序。复杂树、未知关键参数、同一点多个水平位移保留逻辑打点和需实演说明；不合成分支轨迹。Dash 使用速度×时间或固定瞄准点距离，Blink 使用距离，Jump 检查高度和时长，Pull 按速度×时间近似；取消非闪现动作无配置时的虚构默认时长。预览仍不求值世界、碰撞、目标和运动仲裁，不代表战斗轨迹。框架仅增加节点进入条件存在标记，不改变执行。

本批验收：Unity EditMode 569 项，564 项通过、4 项历史失败（名称及消息未变化）、1 项无图形设备跳过。新增 7 个用例覆盖生效树优先、Sequence 与复杂节点、调度及带变换／动态参数，全部通过；命名规则和编译规则别名走真实加载入口。CheckRuntimeBatch、严格仓库结构及差异检查通过。日志见 `local/Logs/unity-manual/20261219-213913-moba-typed-motion-preview/`。本批仅静态诊断读取，未另行重跑 Console 和双同步执行链。

参数契约生成收敛（2026-12-19）：MobaPlanActionSchemaGenerator 从实际 Schema 参数声明生成 MobaGeneratedPlanActionParameterCatalog，覆盖普通整数、浮点、布尔、枚举和正整数列表的规范名、别名、参数种类及标量缺省值，包括非作者化 Schema 和共享解析器变体。缺省值与现有生成解析器对齐；列表不提供标量缺省值，自定义 Reader 和组合参数不伪装成普通标量。MobaStaticPlanReader 按动作 ID 和规范字段读取，复用运行时别名匹配（含索引后缀），保持对多匹配键、动态引用和非有限／带变换常量的保守拒绝；未知字段不回退零值。对象关系仅保留项目展示角色和规范字段，位移预览和玩法关系删除重复标量别名及缺省值。组合目标的查询 ID 与自身标记复用 MobaActionTargetSchemaReader 的别名声明，没有改变运行时解析规则。配置常量说明仍不是运行时求值结果。

本批验收：moba-codegen 完整 gate 通过，生成器契约 110 项、分析器配置语义 5 项全部通过；重新构建并导入生成器 DLL。Unity EditMode 573 项，568 项通过、4 项历史失败名称及消息未变化、1 项无图形设备跳过；新增 4 项验证索引别名、动态与歧义拒绝及声明缺省值。CheckRuntimeBatch 通过；日志见 `local/Logs/test-gates/20261219-215559-moba-codegen/` 和 `local/Logs/unity-manual/20261219-215657-moba-generated-static-parameters/`。本批未改共享玩法执行和恢复契约，未另行重跑 Console 或双同步专项。

列表引用和验收绑定收敛（2026-12-19）：MobaStaticPlanReader 按生成参数种类区分整数与正整数列表引用，列表使用运行时别名匹配、字典枚举顺序和 Math.Round 的整数转换；保留重复配置项，跳过非正结果，不猜测动态、带变换或越界项，未知项保留实际字段名。对象关系按同一动作的对象 ID 去重，分别定位多个模板、回调来源和缺失引用，不将重复列表项当成多个独立执行步骤。玩法关系的回调导航锚点加入来源表、对象及字段身份，机制摘要不再只取首个 Buff 推断整体持续时间。验收步骤删除单 Binding 字段，统一使用 Bindings 集合，按全部已知对象读取用例预期和分组诊断证据，保留跨步骤歧义及未观察到不判失败的边界；不把对象生命周期解释为规则执行证明。生产运行时列表解析未改变。

本批验收：Unity EditMode 575 项，570 项通过、4 项历史失败、1 项无图形设备跳过；新增两项通过，涵盖真实运行时 AddBuff Schema 列表解析对照、索引别名、顺序、取整、重复及混合未知项，以及多个对象共用回调的来源导航、去重、独立绑定与用例断言集。首次回归的空回调测试夹具被既有说明层裁剪，补为可展示动作后复测通过。CheckRuntimeBatch 通过。最终日志见 `local/Logs/unity-manual/20261219-221617-moba-static-list-references-retest/`。本批仅编辑器静态说明及验收证据读取，未改生成器或共享世界执行链，未另行运行生成器 gate、Console 及双同步专项。

组合参数声明收敛（2026-12-19）：Target 与 Magnitude 使用 MobaPlanActionCompositeField 持有规范名、运行时别名、参数种类及可选配置引用语义。Target 的 14 个作者化字段共用同一声明展开嵌套和顶层参数，搜索查询语义随字段声明，间接载荷语义仍由生成的动作引用目录确定；说明层读取相同字段声明。可选目标检测依然保留原精确字典键集合，不把索引别名或所有解析别名当成显式请求。Magnitude 主次来源使用同一字段模板及曲线索引范围（各 32 项），作者化沿用原字段顺序、可选枚举项、金额备选组和黑板输出约束，删除重复的名称、类型与选项映射。Terms 分支仍执行原字段组合限制，基础系数参数未额外暴露为独立作者化字段；Magnitude 精确别名匹配、曲线连续读取、回退及实际求值不变。本批不调整生成器的组合占位或任何生产配置字段。

本批验收：Unity EditMode 578 项，573 项通过、4 项历史失败（名称与失败消息均与上批一致）、1 项无图形设备跳过。新增三项回归全部通过，核对生成目录所有可作者化 Target 动作的嵌套／平铺字段、类型、选项和语义一致性，以及可选目标检测与索引别名的区别、Magnitude 曲线字段投影、别名与断点读取及索引后缀拒绝。CheckRuntimeBatch 返回 0 并正常退出；严格结构及对应文件 diff 检查通过。日志见 `local/Logs/unity-manual/20261219-224041-moba-composite-parameter-contracts/`。本批在共享读取器内仅调整字段声明与读取参数来源，未改变执行、恢复、配置或生成器实现，未单独运行 Console 与双同步专项。

组合枚举选项与编译链收敛（2026-12-19）：组合字段的 OptionEnum 复用普通生成参数的 GeneratedActionParameter / GeneratedOptions 投影。Target 四种枚举、Magnitude 的来源角色、求值策略、组合方式及等级来源直接标注真实枚举成员；依赖 Modifiers 包的 MagnitudeSourceType、DecayType 通过通用 MobaPlanActionExternalOptions 声明有序成员名与显示名，由生成器读取引用程序集的枚举常量，不在 MOBA 中复制枚举、不反向依赖 MOBA、不手写数值。普通参数的 AuthoringOptionEnum 校验与组合参数共用生成选项目录；依赖枚举重复声明、无效成员、重复值、空标签及不完整成员／标签对均拒绝。保持既有显示顺序、选项集合和运行时许可范围。未列出的 Pipeline、HeroLevelSkillParameter、CustomCurve 不额外进入编辑器选项。编译链复核确认既有 TriggerAuthoringArgumentPathResolver 已统一对象展开；保持嵌套 query_template_id 展为 target_query_template_id、顶层 query_template_id 保留规范名，同名展开冲突由 TRG2081 拒绝，不把不同运行时别名擅自改成冲突。搜索模板引用沿用同一语义提供者及资产定位；Magnitude 沿用已有金额备选组，不改变编译或运行时求值机制。

本批验收：moba-codegen gate 通过（115 项生成器测试、5 项 Analyzer 配置测试、包归属检查）；已同步正式生成器 DLL。Unity EditMode 582 项，577 项通过、4 项历史失败（名称与消息均与上批一致）、1 项无图形设备跳过；新增四项通过，覆盖组合枚举原值与顺序、Target 嵌套／平铺真实导出、引用定位与重复展开、Magnitude 金额备选组缺项诊断及次项曲线的导出／加载／解析。CheckRuntimeBatch 返回 0 并正常退出。日志见 `local/Logs/test-gates/20261219-230850-moba-codegen/moba-codegen/` 和 `local/Logs/unity-manual/20261219-231110-moba-composite-option-compiler/`。本批仅声明、生成选项和既有编译链验收，未改生产配置、玩法执行或同步恢复契约，未单独运行 Console 与双同步专项。

共享 Custom Reader 与作者化归属收敛（2026-12-19）：盘点九个 Custom 参数，连续运动的 Dash、Jump、Pull 拥有同一组读取契约，改为直接绑定 MobaMotionContinuousSchemaReader.Read，三份共十五个重复字段声明收敛为共享方法上的五个，移除三个转发方法。ResetCooldown 的可选比例、SpawnArea 的矩形扩张／旋转组及 SpawnSummon 的出生属性同样迁移为方法级投影；SpawnArea 与 SpawnAreaBatch 的目标存在性属于内部派生值，不额外投影作者化字段。十二个字段标记全部归实际读取方法所有，不保留旧参数级声明。生成器校验共享读取器的可访问性、返回类型、签名、前置依赖以及投影冲突，再按原参数位置生成直接调用与编辑器字段；静态标量参数目录仍不包含 Custom，避免将可选组、精确匹配、JSON 解析等特殊契约误作普通标量读取。框架默认 WithTargets／WithContinuous 属于独立框架消费者，不反向依赖 MOBA；旧迁移入口涉及历史配置字段转换和旧 ID 映射，不与生产读取器直接合并，不新增兼容。

本批验收：moba-codegen gate 通过（122 项生成器测试、5 项 Analyzer 配置测试、包归属检查），正式生成器 DLL 已同步。新增七项生成器用例覆盖双消费者直调、投影顺序、静态目录隔离，以及不可访问方法、错误类型、非法 ReaderType、前置依赖和重复投影的拒绝。Unity EditMode 首轮 582 项，576 项通过、4 项历史失败、1 项反射契约测试仍读取旧参数级标记导致失败、1 项无图形设备跳过；已将该反射契约测试同步迁移到实际绑定的方法，针对性复跑 1 项通过。三个连续运动导出用例均通过，并覆盖别名、索引列表、非正值过滤、重复项保留和缺省值。CheckRuntimeBatch 返回 0。日志见 `local/Logs/test-gates/20261219-233231-moba-codegen/moba-codegen/` 与 `local/Logs/unity-manual/20261219-233353-moba-shared-custom-reader/`（含 `contract-recheck.xml`）。本批只改变声明归属和生成调用路径，未修改生产配置、原读取方法逻辑、玩法执行或同步恢复契约，未单独运行 Console 与双同步专项。

共享领域读取与存在性契约收敛（2026-12-20）：将 ReaderType 推广到所有既有支持 ReaderMethod 的参数类型，生成器按实际签名选择是否传入执行上下文，允许仅依赖字典及前置参数的静态方法，拒绝多签名匹配的歧义。SpawnArea、SpawnAreaBatch／Pattern 直接绑定共享目标存在性、可选目标及区域筛选掩码读取，不再保留五个转发方法或单个动作 Schema 对另一动作 Schema 的读取依赖。MobaAreaSchemaReader 持有矩形增长／旋转字段组、读取、作者化投影和掩码校验，单区域与批量区域的不同支持范围共用同一组完整键；不把单区域特有机制开放给批量区域。HasAnyNamedKey 复用于可选目标、区域字段组与冷却比例互斥检测，保持 Dictionary 原比较器及完整键匹配，与 IsAlias 的大小写不敏感／列表下标识别相区分。出生属性 JSON 的规范字段名在投影、读取与校验间共用。连续运动组已共用规范名、别名数组与基础正整数列表 Reader，本批不再增加一层平行的组合字段元数据；其静态说明仍只承诺作者化投影，不把特殊 Reader 误当成普通标量。

本批验收：moba-codegen gate 通过（126 项生成器测试、5 项 Analyzer 配置测试及包归属检查），正式生成器 DLL 已同步。新增四项生成器用例覆盖共享标量 Reader、无上下文 Reader、错误上下文类型及签名歧义；Unity EditMode 586 项，581 项通过、4 项历史失败（名称及消息均与既有基线一致）、1 项跳过。新增四项区域用例通过，覆盖三种实际 Schema 的可选目标、掩码，以及单区域与批量区域的字段组支持限制、原字典比较器、下标与零值存在性；全动作作者化反射契约测试通过。CheckRuntimeBatch 返回 0。日志见 `local/Logs/test-gates/20261220-075556-moba-codegen/moba-codegen/` 和 `local/Logs/unity-manual/20261220-075726-moba-shared-area-reader/`。本批仅收敛读取与声明路径，不改变生产配置、数值求值顺序、玩法执行或同步恢复契约，未单独运行 Console 与双同步专项。

常量来源与校验声明收敛（2026-12-20）：盘点特殊读取字段后确认冷却比例、召唤出生属性等已由运行时校验限制常量，但原作者化投影未限制输入来源；增加统一 ConstantPolicy，生成器在正常参数与方法级 Custom 投影中生成同一个 ConstantOnly 属性，编辑器不再按 ConstantBool 专门分支构造来源。DomainValidated 保留原领域校验责任，投影不得请求生成独立标量校验；普通参数若未绑定 Reader 也未声明附加校验，不得冒充已验证常量。ValidateExactAliases 复用 ValidateOptionalString／ValidateOptionalConstantNumber 对完整别名的原匹配规则，由参数声明直接生成加载期校验，将 GiveDamage 的十一项单字段常量校验从附加校验迁出。保留具体范围、互斥、依赖、缺省及上下文求值；基础单字段校验先于附加校验执行，多字段同时非法时首条错误的顺序可能变化。ResetCooldown 的比例、SpawnSummon 的出生属性及等级时长引用、AddBuff 的时长来源与 GiveDamage 其余已有常量边界采用 DomainValidated，不把区间、JSON 校验或复合字段误作普通标量。普通动态数值、区域字段组和连续运动输入不收紧。静态说明仍使用实际读取契约，不将自定义投影新增到静态标量目录。

本批验收：moba-codegen gate 通过（131 项生成器测试、5 项 Analyzer 配置测试及包归属检查），正式生成器 DLL 已同步；新增五项策略生成回归，既有 Custom 投影用例增强来源投影断言。.NET MobaEffectMagnitudeSchemaReaderTests 定向 66 项通过。Unity EditMode 588 项，583 项通过、4 项历史失败（名称及消息与上批一致）、1 项跳过；新增两项覆盖跨动作来源投影、动态字段不受限、错误来源导出拒绝、实际常量导出／加载／解析及原完整别名校验。CheckRuntimeBatch 返回 0。日志见 `local/Logs/test-gates/20261220-083417-moba-codegen/moba-codegen/`、`local/Logs/dotnet/20261220-083653-moba-constant-policy/` 和 `local/Logs/unity-manual/20261220-083558-moba-constant-policy/`。本批恢复已有常量约束的作者化一致性并迁移单字段校验，不修改生产配置、共享玩法执行或同步恢复契约；未运行完整 Console smoke 和双同步专项。

字段组存在性规则声明化（2026-12-20）：`MobaPlanActionPresenceRule` 共用参数及方法级 Custom 投影，不新增为具体动作服务的生成器分支。GiveDamage 五条互斥、共现及前置依赖以及 ResetCooldown 的技能身份必选组和时长来源互斥（共七条）直接生成既有校验 Helper 调用，移除对应附加校验；静态展开字段组别名数组，不在这几条校验中临时合并字段。ResetCooldown 保留缺少技能身份优先于时长冲突的诊断顺序，Reader 继续使用字典原比较器检测完整键。单字段校验与声明规则先于附加领域校验，多处同时非法时 GiveDamage 首条诊断可能变化。AddBuff 的完整别名匹配及输入遍历顺序、SpawnSummon 的精确大小写键、GiveDamage 的数值范围与复合伤害量来源组合均不迁入该规则，避免扩大匹配语义。此批未增加关系目录的编辑器投影：`TriggerAuthoringRuntimeExporter.Build` 仍使用作者化描述进行通用校验，运行时通过 `MobaTriggerPlanIntegrityValidator` 和 `MobaGameplayTriggerValidator` 调用生成 Schema；不把运行时校验通过视作编辑器已做相同关系检查。

本批验收：moba-codegen gate 通过（142 项生成器测试、5 项 Analyzer 配置测试及包归属检查），正式生成器 DLL 已同步。新增十一项生成器回归及已有 Custom／Variant 用例的关系断言；.NET MobaEffectMagnitudeSchemaReaderTests 与 MobaTriggerPlanLoadingBaselineTests 共 127 项通过，新增四项覆盖零值存在性、大小写及数字下标、组内任一项、缺失与冲突诊断。Unity EditMode 589 项，584 项通过、4 项历史失败（名称及消息均与上批一致）、1 项跳过；新增作者化导出、JSON 加载、Schema 解析和运行时完整性拒绝缺项的用例通过。CheckRuntimeBatch 返回 0。日志见 `local/Logs/test-gates/20261220-091303-moba-codegen/moba-codegen/`、`local/Logs/dotnet/20261220-091342-moba-field-relations/` 与 `local/Logs/unity-manual/20261220-091509-moba-field-relations/`。本批仅迁移加载期校验，不修改生产配置、共享玩法执行或同步恢复契约，未运行完整 Console smoke 和双同步专项。

字段组关系作者化接线（2026-12-20）：生成 Schema 内静态规则数据改为 `MobaPlanActionPresenceConstraint` 数组，加载期参数 Span 与作者化键集合共用匹配、关系判定及首条诊断，删除被替代的三个存在性 Helper。`MobaGeneratedPlanActionPresenceCatalog` 仅索引实际 Schema 实例的 `ValidatePresenceKeys`，派生动作绑定自身实例并继承规则；没有关系的动作不附加校验。MOBA 编辑器注册描述符时连接该委托，不维护动作名单和字段组副本。框架 `TriggerTypeDescriptor.RuntimeArgumentPresenceValidator` 不引用 MOBA 类型，`TriggerAuthoringValidator` 使用 `EnumerateRuntimeActionArguments` 展开常量对象与整数列表、识别未知但保留的完整运行时键；`CompileAction` 对实际生成的 Args 键再次校验，覆盖 `BuildPrevalidated` 及编译额外过滤的参数。空对象／空列表不产生键，零值与合法动态值均为存在；参数来源、类型、形状与引用的错误仍由原校验汇报。原 `RequiredGroup` 保留规范字段与界面选择职责，例如冷却身份缺失时作者化必选组和运行时关系可同时提供诊断。本批未引入运行时求值、完整 Schema 调用或动作专用编辑逻辑。

本批验收：moba-codegen gate 通过（142 项生成器测试、5 项 Analyzer 配置测试及包归属检查），正式生成器 DLL 已同步。增强规则实例唯一性、目录映射、Custom 投影与 Variant 共用断言。.NET 参数契约与加载基线 127 项通过，增强键校验与完整 Schema 对有效基础字段的大小写、下标、零值、缺项及冲突诊断一致性断言。Unity EditMode 591 项，586 项通过、4 项历史失败（名称及消息与上批一致）、1 项跳过；两项新增及一项增强用例通过，覆盖实际作者化即时／常规／预校验导出拒绝、合法动态来源、Custom 比例、嵌套对象和整数列表展开、空列表及运行时完整性。CheckRuntimeBatch 返回 0。日志见 `local/Logs/test-gates/20261220-094446-moba-codegen/moba-codegen/`、`local/Logs/dotnet/20261220-094832-moba-presence-parity/` 和 `local/Logs/unity-manual/20261220-094659-moba-presence-authoring/`。本批仅统一参数存在性校验和作者化接线，不修改生产配置、共享玩法执行或同步恢复契约，未运行完整 Console smoke 和双同步专项。

完整键关系及校验顺序声明化（2026-12-20）：AddBuff 与 SpawnSummon 共四条时长互斥、身份必填关系迁入 `MobaPlanActionPresenceRule`，不再在附加方法中手写存在性标志、冲突分支或 `RequireAny`。两个动作分别使用 `ExactAliases`、`OrdinalKeys` 检查时长来源，身份必填仍使用原 IndexedAliases 语义。AddBuff 显式选择 `buff_ids`、`buffids`、`buffid`、`buff_id`，Reader 的 `id`／`ids` 解析不因此成为加载期必填的可接受别名。生成器根据匹配方式检查字段组重叠及别名子集，不改变 Reader 字典比较器和其他参数解析。两动作均先遍历原始输入检查时长领域值、非空字符串或出生属性 JSON，再执行互斥、身份必填；编辑器复用已有字段组关系委托，不新增动作专用分支。纯键校验报告的是关系错误，不保证与同时包含非法领域值的完整加载校验首条错误相同。

本批验收：moba-codegen gate 通过（159 项生成器测试、5 项 Analyzer 配置测试及包归属检查），正式生成器 DLL 已同步；新增匹配方式、重叠、必填别名子集和附加校验顺序的编译期回归。.NET 参数契约与加载基线 148 项通过，覆盖完整键大小写、数字下标、零值、必填别名范围、输入顺序及关系目录与完整加载校验。Unity EditMode 593 项，588 项通过、4 项历史失败（名称及消息与上批一致）、1 项跳过；两项新增作者化即时／常规／预校验导出用例通过。CheckRuntimeBatch 返回 0，仓库结构及暂存产物检查通过。日志见 `local/Logs/test-gates/20261220-100922-moba-codegen/moba-codegen/`、`local/Logs/dotnet/20261220-101035-moba-presence-match/` 和 `local/Logs/unity-manual/20261220-101111-moba-presence-match/`。本批不修改生产配置、共享玩法执行或同步恢复契约，未运行完整 Console smoke 和双同步专项。

必填字段组声明化（2026-12-20）：RemoveArea、RemoveShield 使用 `Required` 表达任一身份字段必填，不强制互斥；GameplayCounterDamage、ConsumeGameplayCounter 使用 `RequiredAll` 表达身份及阈值全部必填。生成器将 `RequiredAll` 展开为共享同一缺项诊断的逐字段检查，不增加运行时关系执行分支。四个动作移除只做存在性判断的附加方法，保留生成锚点、原匹配范围和原诊断。SpawnArea、SpawnAreaBatch 使用后置 `Required` 检查 `area_id`，保留区域值校验优先级；派生的 `spawn_area_pattern` 复用规则并报告自己的动作名。描述符无需新增专用逻辑；三条链（编辑器即时检查、实际输出键检查、运行时加载）复用关系契约。

本批验收：moba-codegen gate 通过（164 项生成器测试、5 项 Analyzer 配置测试及包归属检查），正式生成器 DLL 已同步；.NET 参数契约与加载基线 157 项通过。Unity EditMode 600 项，595 项通过、4 项历史失败（名称及消息与上批一致）、1 项跳过；7 项新增用例均通过，覆盖缺项的即时诊断及预校验导出拒绝。CheckRuntimeBatch 返回 0，仓库结构及暂存产物检查通过。日志见 `local/Logs/test-gates/20261220-204154-moba-codegen/moba-codegen/`、`local/Logs/dotnet/20261220-204242-moba-required-presence/` 和 `local/Logs/unity-manual/20261220-204353-moba-required-presence/`。本批不修改生产配置、共享玩法执行或同步恢复契约，未运行完整 Console smoke 和双同步专项。

精确必填迁移与伤害来源复核（2026-12-20）：StartAuxiliarySkill 以 `Required`、`OrdinalKeys` 和原诊断 `skill_id is required.` 声明必填，移除只做键检查的附加方法。仅正式键 `skill_id` 命中，大小写变体及数字下标不命中；零值仍算存在，Reader 的取值与默认值不变。编辑器即时检查及预校验导出沿用生成目录。

GiveDamage 的最后一条来源必选保留在附加校验，不直接改为逐个字段 `Required` 或互斥的 `MagnitudeAlternativeFields`。`HasMagnitudeArgs` 按共享定义中登记的规范字段判断，不区分大小写。固定伤害可与公式共存并作为 Reader 回退值，数值引用和技能等级参数则在附加校验的不同阶段与公式冲突。缺血比例的常量系数／技能参数也可单独满足来源必选，虽然不在原缺项消息里。

本批验收：.NET 参数契约与加载基线 178 项通过。Unity EditMode 601 项，596 项通过（含辅助技能新增用例）、4 项历史失败（名称及消息与上批一致）、1 项跳过。CheckRuntimeBatch 返回 0，仓库结构及暂存产物检查通过。日志见 `local/Logs/dotnet/20261220-205240-moba-auxiliary-presence/` 和 `local/Logs/unity-manual/20261220-205319-moba-auxiliary-presence/`。本批不修改生成器实现、生产配置、共享玩法执行或同步恢复契约，未运行完整 Console smoke 和双同步专项。

GiveDamage 生产源、导出与 Reader 核对（2026-12-20）：四份生产 Source 共有 95 个动作节点，94 个启用。按触发器 ID 和动作参数键集合（保留重复实例）比较，94 个启用实例与 Unity／Console 发布聚合逐项一致；两份产物内容相同，独立 `rules/` 未发现该动作覆盖。29 个实例带公式字段，其中 2 个使用 `magnitude_terms`，27 个使用旧式具名公式字段；10 种实际使用的 `magnitude_` 键均在作者化描述符中声明，未发现依靠未登记前缀通过的生产实例。3 个旧式公式实例仍带 `damage_value = 0`，主项为技能等级参数，实际不读取该固定值；另有 `damage_value` 与 `damage_value_ref` 共存的实例。不能把“生产未依赖未知键”误读成“不同来源一律互斥”。

三层职责不同：编辑器的 `damage_amount` 要求显式来源（例如固定值、攻击比例、主项值／参数或项列表），仅 `magnitude_type` 不算填入伤害量；加载和 Reader 则将已登记的公式元数据也视为公式输入。未知键（如 `magnitude_value_1`）不再启用公式，并在发布或加载时被拒绝。启用公式时执行层不走非公式的攻击比例分支；`magnitude_terms` 走独立项列表，不从 `damage_value` 回退，并有自身的混用限制。

本批验收：7 个新增 Unity EditMode 用例全部通过，覆盖作者化、序列化、加载校验和 Reader；项列表用例按实际发布契约，通过字符串表解析 JSON。定向组合总计 608 项，603 项通过、4 项历史失败（名称及消息与上批一致）、1 项跳过。`CheckRuntimeBatch` 返回 0，仓库结构检查通过。日志见 `local/Logs/unity-manual/20261220-212021-moba-give-damage-source-audit/` 和 `local/Logs/unity-manual/20261220-212631-moba-give-damage-source-audit-retest/`。本批仅修改测试及文档，未修改生产配置、发布物、玩法执行或同步恢复契约。

迁移结论：本轮不改 `GiveDamage` 的混合校验，也不新增通用前缀规则。剩余来源必选与两个公式冲突依赖复合键，且诊断与范围校验交错；现有 `Required` 或 `MagnitudeAlternativeFields` 不能等价表达。下一批先复用 Reader 的字段描述盘点其他 `Magnitude` 消费方、条件及测试夹具，区分受支持的完整别名、元数据和未知键；如拟在作者化与加载侧共同拒绝未知公式键，应先列出受影响配置和回归矩阵，确认收紧契约后再实施，不直接改变共享 Reader。

#### 共享 Magnitude 消费方盘点（2026-12-20）

除 `give_damage` 外，五个生成 Schema 的生产 Source 共 86 个动作节点，85 个启用，其中 14 个带顶层公式。按触发器 ID、动作类型和参数键集合比较（保留重复节点），85 个启用节点与 Unity／Console 发布聚合一致；独立 `rules/` 只有消耗资源、启动冷却和数值比较，不覆盖公式动作。未发现生产条件或 MOBA 条件接入代码消费这套 `Magnitude` 字段，不把既有数值比较条件并入此 Schema。

| 消费方 | 启用节点／带公式 | 接入差异 |
| --- | ---: | --- |
| `heal` | 6／1 | `amount` 是旧式公式主项回退值；加载侧接受固定值或已登记的公式字段，作者化仍要求量值组。生产公式是属性来源，主项 `magnitude_value` 不参与该类型求值。 |
| `add_shield` | 10／5 | 同样复用生成的固定值或公式必选，回退值为 `shield_value`。生产公式均为技能参数主项加属性次项；次项系数参数按技能等级读取。 |
| `adjust_damage_number` | 11／5 | 生成校验将公式与 `value`、重复目标衰减、缺血比例系数设为互斥；生产公式是固定主项加属性次项。 |
| `shoot_projectile` | 47／1 | 公式可选、零回退。启用公式时解析阶段另要求 `Snapshot` 和捕获目标；生产实例为属性快照。 |
| `source_buff` | 11／2 | 公式可选、零回退；加载侧复用项列表校验，只有认领分支在认领前求值。两个生产公式用当前英雄等级曲线、属性次项和独立的 `magnitude_result` 输出。 |

`spawn_summon` 不使用顶层 `Magnitude` 参数；2 个启用节点中 1 个通过 `birth_attributes` 的常量 JSON 配置 3 个出生属性，字符串表解引用后与 Source 一致。该消费者先校验属性条目及属性去重，再复用 `ReadTerms`，不继承顶层回退、前缀启用或捕获契约。P0 Showcase 另覆盖属性快照伤害、时间衰减护盾、上下文治疗；现有 Trigger Authoring JSON 夹具不带此类公式，边界主要由代码用例覆盖。

字段分类以 Reader 的 `SourceFields` 和 `WithMagnitude` 投影为准：

- **规范字段名**：具名公式仅支持描述符登记的拼写，匹配不区分大小写。曲线主／次项使用 `magnitude_curve_0`～`magnitude_curve_31` 和 `magnitude_secondary_curve_0`～`magnitude_secondary_curve_31`，从 0 连续读取，遇缺项停止；不接受越界、前导零或无下标分隔符的旧拼写。
- **按来源生效的字段**：`_type` 选择来源；`_attribute`、`_duration`、`_decay`、`_context_key`、`_parameter`、曲线和系数不能当作任意来源的通用量值。旧式主项的 `magnitude_coefficient_parameter` 虽有模板成员，但未被投影或读取；只有次项的 `magnitude_secondary_coefficient_parameter` 进入求值，且要求属性次项。未发现生产依赖旧别名或未登记键。
- **公式元数据与动作输出**：`magnitude_level_source`、`magnitude_combine`、`magnitude_source_role`、`magnitude_evaluation` 和 `magnitude_capture` 控制求值，不代替作者化量值。`source_buff.magnitude_result` 是独立的动作输出，不是 `magnitude_capture` 的别名，也不启用公式。只配置该输出时，认领成功写 `0`；配置合法项列表时写求值结果；刷新和认领失败均不写量值。
- **项列表是独立契约**：其他 `magnitude_` 键必须是规范拼写的 `magnitude_evaluation`、`magnitude_capture`，或动作自身已声明的非公式参数。旧公式别名、大小写变体和未知键仍不允许混用。普通固定值参数不作为项的回退。项内 JSON 独立校验，仅允许 `type`、`value`、`attribute`、`coefficient`、`source_role`、`parameter`、`coefficient_parameter`，来源限 `Fixed`、`Attribute`、`SkillLevelParameter`、`HeroLevelSkillParameter`，不复用顶层别名。

**外部配置迁移**：仍使用旧拼写的项目，应按[字段映射](../plans/MobaTriggerMagnitudeContractDecision.2026-12-20.md#2-三项独立决策)修改手写源，再走正式发布。旧键与规范键同存时先确认保留哪一值，不自动合并。动作输出仍归各动作 Schema，出生属性仍归召唤物 Schema；不迁移列表项内字段或动作的普通固定值别名。

本批新增 6 项 .NET 回归，覆盖 `source_buff` 输出单独启用与项列表冲突、治疗项列表的元数据拼写、曲线别名／连续区间；公式契约与等级求值定向回归共 133 项通过。日志见 `local/Logs/dotnet/20261220-213831-moba-magnitude-consumer-audit/`。仅修改文档和测试，未重发配置、修改生成器或运行时；本批未重跑 Unity 全量和双同步专项。

**字段描述已统一**：`MobaEffectMagnitudeSchemaReader.Fields` 按原展示顺序提供顶层字段的规范名、类型和角色。编辑器直接投影规范名与量值组，不再维护第二份字段清单；生成 Schema 走共享 Reader，项列表允许同用的公式字段由角色导出，依然只匹配原有的规范拼写。顶层只登记次项系数参数，嵌套项仍按自己的 JSON 契约读取 `coefficient_parameter`。

本批 .NET 定向回归 133 项通过；Unity EditMode 组合 608 项，603 项通过、4 项既有失败（名称和消息与对照一致）、1 项跳过，字段投影回归通过。`CheckRuntimeBatch` 返回 0，未改生产配置、生成器模板或发布物；未重跑双同步专项。日志见 `local/Logs/dotnet/20261220-220156-moba-magnitude-field-contract-retest/` 和 `local/Logs/unity-manual/20261220-220314-moba-magnitude-field-contract/`。后续若收紧前缀或移除别名，先按上述矩阵明确配置迁移与新诊断，再确认实施范围。

[Magnitude 契约收紧决策](../plans/MobaTriggerMagnitudeContractDecision.2026-12-20.md)记录三项变更。A：声明顶层 `Magnitude` 的动作，发布和加载时拒绝未登记的 `magnitude_` 键；分别报 `TRG1215` 和 `moba.trigger.plan.action_args_invalid`。B：加载校验与运行时从同一字段集合判定公式启用，动作自身参数不参与项列表冲突。C：顶层公式旧拼写从共享字段定义退役，发布与加载沿用 A 的诊断，不保留运行时双读。作者化量值组和正规配置的求值规则不变。

普通全局规则与玩法规则默认订阅生产者的类型通道；已有 object 通道与不同载荷在 `MobaTriggerEvent` 声明中通过 `GlobalObjectChannel`、`GlobalPayloadType` 或 `KnownGlobalObjectEvents` 显式标注，需要生成固定前缀绑定时使用 `MobaTriggerPrefixMember` 的 `GlobalObjectChannel`，不再重复登记通道名单。事件映射生成器派生 `ResolveGlobalSubscription` 所需的通道投影，不按载荷是结构体还是类推断，也不改变 OwnerBound 通道。新增事件用真实发布入口验证命中次数和解绑，不为兼容全局规则新增双发。有 `ExecutionRoot` 的规则按树叶校验动作参数、载荷引用和区域有效时序，不再校验该规则中不会执行的扁平动作。

### 热路径使用与验收

下文保留性能排查和已落地变更的记录。当前优先规范[触发规则的新增和验收](#新增或修改触发规则)，暂不继续追逐分配细节。

- 先按下文的作用域契约选择入口：显式调用的效果不要再挂成所有者订阅；事件订阅要核对生产者、实际载荷和订阅生命周期。不要用扩大订阅范围、共享临时黑板或跳过条件求值的方式减少配置工作。
- 固定事件沿用生产者的稳定 ID 和类型化绑定；动态事件族有明确配置生命周期时，在装配时绑定，如 `BuffMO` 的 EffectId 事件。不要在命中、区域 Tick 等高频路径重新拼接已知名称，也不要把所有扩展事件强行改成固定事件。优化前后必须保持载荷、派发次数、优先级和同优先级顺序不变。
- 区分微基准与实战。2026-12-13 的 `runtime-performance-measurement` 中，Windows x64 / .NET Release、立即派发、单订阅、复用控制的合成场景里：固定名查表与预绑定的中位数约为 418 和 345 ns/次，均为 40 B/次；动态名拼接查表与预绑定约为 414 和 343 ns/次、112 和 40 B/次。仅说明该场景的绑定开销，不作为整局帧耗时收益或性能阈值。样本及配置见 `local/Logs/dotnet/20261213-092030-moba-trigger-rebaseline/gates/`。

#### LiveSim 实战基线（2026-12-13）

固定种子 `12345`，使用正式场景及本地锁步逻辑世界（Windows x64 / .NET Release）。每场预热 3 次、关闭战斗诊断和 profiler 测 7 次，另开诊断复跑 2 次。表中 p95 是各轮 p95 的中位数；按相邻帧回调间隔计量，包含间隔内的场景输入，不等于纯世界或纯 Trigger 耗时。分配只统计执行线程。

| 场景 | 模拟步 | 间隔 p95（ms / KiB） | 订阅派发 / 评估 / 执行 | 直接执行 / 正式动作 |
| --- | ---: | ---: | ---: | ---: |
| 维迦 Q 双目标命中 | 109 | 1.10 / 42.5 | 5 / 55 / 11 | 15 / 32 |
| 卡尔萨斯 E 周期 Buff | 199 | 0.88 / 153.1 | 30 / 316 / 28 | 38 / 123 |
| 金克丝击杀与助攻刷新被动 | 375 | 0.20 / 40.5 | 21 / 100 / 23 | 29 / 53 |
| 古拉加斯 Q 区域到期 | 247 | 0.76 / 43.9 | 3 / 29 / 7 | 32 / 54 |

- 各场的 9 次业务断言均通过，场景指纹一致；两轮诊断的正式动作序列也一致（按帧、源、目标、Trigger、动作及结束原因比对）。指纹本身不证明同帧动作顺序。初次使用默认 profiler 丢失大量 span，不用于归因；诊断重采后无 span 或指标操作丢失。证据：`local/Logs/dotnet/20261213-131740-moba-trigger-battle-profile/verified-summary.log`。
- 四场第二轮诊断里，订阅执行的累计包裹耗时均高于条件评估。`give_damage` 在前三场都是最重的已命名动作，区域到期场景另见 `resolve_cast_area`；span 有嵌套、各轮绝对值有波动，只用于选择复测对象。卡尔萨斯 E 的周期来自 Buff，不是 `area.tick`；古拉加斯覆盖区域生命周期与到期结算，不覆盖周期区域订阅。也未覆盖高密度订阅、Unity 或状态同步。

#### 命中与区域结算复测（2026-12-13）

沿用种子 `12345` 和相同 LiveSim 场景，维迦 Q 命中帧为 38、41，古拉加斯 Q 自然到期帧为 181。诊断构建只替换本地源码副本，不改正式运行时；每场预热 3 次，取 5 次诊断采样的中位数，span 和指标操作均无丢失。事务内的订阅按同线程、同帧、实际包含的 `moba.trigger.dispatch` 区间取并集，再从该笔事务扣除，不做跨帧总量相减。

| 场景 / 帧 | `give_damage` 总耗时（µs） | 目标解析（µs） | 逐目标事务外（µs） | 伤害事务（不含嵌套派发，µs） | 嵌套派发（µs） |
| --- | ---: | ---: | ---: | ---: | ---: |
| 维迦 Q / 38 | 1,311 | 56 | 97 | 179 | 784 |
| 维迦 Q / 41 | 1,189 | 41 | 76 | 134 | 681 |
| 古拉加斯 Q / 181 | 1,032 | 87 | 137 | 186 | 386 |

逐目标事务外包含数值求值和请求构造；总耗时还包含动作入口、上下文和列表处理。各列独立取中位数，不能相加还原总耗时。嵌套派发包含生产订阅的条件与动作，不等于派发器自身耗时。古拉加斯的 `resolve_cast_area` 中位数为 1,687 µs，其中定位、认领和参数准备 14 µs，撤下区域 4 µs，终结 Trigger 包裹耗时 1,632 µs（已包含 `give_damage`）。首个命中帧波动明显；诊断仅用于定位，不作为无诊断的性能预算。

扇出对照在同一类型化 `AfterApply` 事件上增加 0／32／256 个只返回 `false` 的订阅，注册与清理不计入测量。每档预热 3 次，关闭战斗诊断和 profiler 交错测 13 次，另各做 2 次动作顺序核对。维迦两次事件的新增评估是 0／64／512 次，古拉加斯一次事件是 0／32／256 次。每场 50 次记录运行均通过业务断言、指纹不变，11 次诊断或顺序核对的正式动作序列一致（32／54 条）。

- 256 档相对 0 档的执行线程分配在三个命中／结算帧的 13 组配对中均上升，中位增量分别约 **10.2／8.0／11.9 KiB**。这衡量整段帧间隔，不是每条订阅的精确分配量。32 档有波动；两档耗时均未呈现稳定、随扇出上升的趋势。拒绝型探针不代表生产谓词、动作或可按所有者提前过滤的候选分布，不能据此引入所有者索引。
- 区域认领/撤下和目标解析暂不改。本轮未覆盖 `area.tick`、Unity 或帧同步／状态同步各自的完整会话与恢复链。证据：`local/Logs/dotnet/20261213-140144-moba-trigger-hot-frames/verified-summary.log`。

#### `AfterApply` 动作与分配归因（2026-12-13）

同场景、同种子复测，只统计类型化 `damage.apply.after` 派发及其子区间。动作耗时在 0 档单独开诊断取 5 次中位数；分配对照关闭战斗诊断和 profiler，每档预热 3 次后交错测 5 次。两种构建均为本地探针，候选组仅替换 DI 程序集。

| 场景 / 帧 | 生产评估 / 执行 | 执行的生产动作及诊断中位数 |
| --- | ---: | --- |
| 维迦 Q / 38 | 20 / 2 | `30040001`：`add_buff` 356 µs（包含阶段 `30040021` 的 `play_presentation` 48 µs）；`10010002`：`modify_resource` 124 µs |
| 维迦 Q / 41 | 20 / 2 | `30040001`：`add_buff` 363 µs（包含阶段 `30040021` 的 `play_presentation` 46 µs）；`10010002`：`modify_resource` 123 µs |
| 古拉加斯 Q / 181 | 17 / 1 | `10010002`：`modify_resource` 137 µs |

- **扇出分配由两个测点解释**：只拒绝的探针谓词不分配；每次评估后的追踪回调都分配 **32 B**，不是条件失败通知独有，评估通过也一样。新增 256 条订阅在每次派发增加 **8 KiB** 追踪分配；当注册快照首次物化时另外增加 **2 KiB**，同一注册集的第二次派发复用快照。拒绝通知偶有分配，但未随订阅数稳定增长。
- **本地对照定位到作用域 DI**：战斗诊断关闭时，`RecordTrigger` 仍先解析诊断服务再检查采样。作用域 DI 将捕获工厂传给缓存入口；候选改为传递已有描述符，仅在缓存缺失时执行工厂，保留循环检测、初始化及所有权处理。评估追踪的 **32 B → 0 B** 在两个场景的所有档均复现；快照分配不变。正常订阅量时，单看该追踪点每次事件只减少 544–640 B，不据此宣称整帧提速。
- 两个构建共 80 次记录运行通过业务断言，生产订阅评估结果、执行顺序和指纹一致；20 次诊断采集的正式动作序列也与前轮一致，无 span 或指标操作丢失。候选 DI 契约测试 62/62 通过。正式运行时、触发器与生产配置未改；候选尚未验证 Unity 或两条同步链真实会话及恢复。证据：`local/Logs/dotnet/20261213-161357-moba-after-apply/verified-summary.log`。

#### 作用域 DI 去分配落地（2026-12-13）

- `World.DI` 的作用域缓存现在直接接收注册描述符：命中不创建捕获工厂，未命中仍由当前作用域创建实例，按原所有权初始化、缓存和释放。外部实例仍不由作用域管理，初始化失败不入缓存，循环检测顺序不变。不增加 MOBA 旁路缓存，不修改触发规则、协议、时钟、恢复语义或生产配置。
- 新增缓存命中和外部所有权回归；旧实现的 256 次缓存命中共分配 24,576 B，修复后为 0 B，World DI 门禁 64/64。将正式 DI 程序集换入上轮探针，两场合计 8 次记录运行的场景指纹与上轮一致，1,764 次 `AfterApply` 评估追踪样本均为 0 B。单独的 DI 微用例与实战追踪测点口径不同，不用两者换算整帧收益。
- 帧同步定向 7/7（含本机 TCP 权威帧推送后的预测回滚，以及重连哈希纠正与重演）；双模式契约 4/4，共享 MOBA 回滚门禁步骤 728/728。状态同步候选世界套件未全绿：首轮 153/167，有 6 项执行截面字节对比失败未复现；复跑与仅替换为旧 DI 的全量对照均为 159/167，逐用例结果和 8 项失败的断言消息一致。不将该套件标为通过，未跑 Unity 或独立状态同步客户端／服务器联机。日志：`local/Logs/dotnet/20261213-224746-moba-scoped-di/state-sync-comparison.log`。
- 状态同步基线失败单独追踪，不为通过回归改动触发器条件或恢复规则。

#### `add_buff` 安装与阶段效果拆测（2026-12-13）

维迦 Q 双目标场景（种子 `12345`）的生产订阅 `30040001` 只有一个 `add_buff`，对施法者自身应用 `30040000`。第 38 帧新建，第 41 帧已有实例从 1 层叠到 2 层；两次 `OnAddEffects` 都同步直接执行全局可调用 Trigger `30040021` 的 `play_presentation`。它不是 `AfterApply` 的并列动作，也不是 `buff.apply` 或按效果发布的事件订阅。

以下为本地源码副本插桩、关闭战斗诊断和 profiler 的 13 次采样中位数，单元格为「耗时 µs / 执行线程分配 B」。排他时间按同线程、同帧、同父区间的子区间并集扣除；各行独立取中位数，且子项不可重复相加。

| 测点 | 38 帧：新建 | 41 帧：叠层 |
| --- | ---: | ---: |
| `AddBuffPlanActionModule.Execute` 总量（不含外层动作包装） | 307 / 16,672 | 222 / 10,232 |
| `ApplyBuffImmediate` 之外：动作准备、清理与来源构造 | 20 / 1,304 | 11 / 176 |
| `ApplyBuffImmediate` 内、应用流程之外：命令提交与结果处理 | 7 / 296 | 5 / 48 |
| Buff 应用流程，不含应用通知器 | 145 / 7,368 | 111 / 3,048 |
| 其中：持续运行时绑定／更新 | 75 / 3,904 | 79 / 2,312 |
| 应用通知器总量 | 129 / 7,704 | 112 / 6,960 |
| 其中：`buff.apply` 事件发布 | 4 / 128 | 3 / 128 |
| 其中：按效果事件发布 | 2 / 128 | 2 / 128 |
| 其中：阶段效果 | 120 / 7,448 | 105 / 6,704 |
| 阶段效果中：`ExecuteDirectTrigger` | 114 / 7,168 | 93 / 6,424 |

无插桩与插桩两组各跑 13 次关闭诊断的对照、7 次开启诊断的顺序核对，均通过业务断言，指纹与上一轮一致。14 份诊断保持 32 条动作的完整顺序，profiler 无 span 或指标操作丢失；两处事件发布区间未观测到嵌套 `moba.trigger.dispatch`，不外推到有订阅的其他 Buff。关闭诊断不等于无插桩，表中数据用于归因，不作为上线预算或提速结论。未运行 Unity 和两条同步链的会话／恢复回归。证据：`local/Logs/dotnet/20261213-231558-moba-add-buff/verified-summary.log`。

#### 直接触发与持续运行时绑定拆测（2026-12-13）

沿用维迦 Q 双目标场景，拆 `30040021` 的 `ExecuteDirectTrigger`；以金克丝 W 第 61 帧应用减速 Buff `30020211` 为对照。前者 Buff 配有阶段效果，后者有属性 Modifier、但 `OnAddEffects` 为空。两者配置不同，比较用于区分执行路径，不将耗时差当作某个开关的净收益。以下为本地插桩、关闭战斗诊断和 profiler 的 13 次采样中位数（µs / B），同线程、同帧、父区间内扣除非重叠子区间；各行独立取中位数。

| 维迦阶段直接触发测点 | 38 帧：新建 | 41 帧：叠层 |
| --- | ---: | ---: |
| `ExecuteDirectTrigger` 总量 | 80 / 7,168 | 79 / 6,424 |
| 网关自身（不含效果服务） | 3.3 / 232 | 2.4 / 0 |
| 效果服务入口（不含 `ExecuteTriggerPlan`） | 1.3 / 0 | 0.9 / 0 |
| 战斗执行上下文构造 | 15.5 / 1,352 | 18.1 / 1,216 |
| 预算进入 | 4.9 / 112 | 3.8 / 112 |
| 效果会话开启（含溯源作用域创建） | 5.5 / 1,200 | 9.1 / 1,144 |
| 计划执行总量 | 45.6 / 4,072 | 37.8 / 3,752 |
| 其中：计划执行上下文工厂 | 1.6 / 584 | 3.0 / 584 |
| 其中：`play_presentation` 动作实现（不含外层动作包装） | 16.6 / 608 | 11.6 / 288 |
| 其中：扣除上下文工厂和动作实现的剩余计划执行 | 26.7 / 2,880 | 24.1 / 2,880 |

- 请求适配与网关不是优先项。剩余计划执行在两帧的 26 个样本中均为 **2,880 B**，此区间仍包含执行控制、计划运行与动作包装等，不能归到单个对象；战斗执行上下文构造和会话开启也各超过 1 KiB，不等同于动作业务分配。
- 无阶段效果的金克丝 W 走 `TryActivate`，阶段入口 **0 B** 且没有嵌套直接触发，持续绑定仍分配 **4,040 B**（其中管理器激活 **3,696 B**）。维迦首次绑定 **3,904 B**（激活 **3,560 B**）；叠层绑定 **2,312 B**，来自重新投影 **2,168 B** 与标签要求刷新 **144 B**。因此持续绑定不应与阶段触发合并归因，也不能从另一条首次激活路径推断叠层刷新成本。
- 两个场景在无插桩／插桩两组各记录 20 次，共 **80 次**通过场景断言；各场景指纹不变，28 份诊断保持各自 **32／23** 条动作的顺序，无 span 或指标操作丢失。数据仅用于本地归因；未改正式运行时或配置，未跑 Unity、双同步链会话或恢复回归。证据：`local/Logs/dotnet/20261213-232515-moba-direct-trigger/verified-summary.log`。
#### 直接执行根的临时计划分配（2026-12-13）

关闭战斗诊断和 profiler 后复测维迦第 38／41 帧的 Buff 阶段。两帧原有的 **2,880 B**（不含计划执行上下文工厂和表现动作实现）按同线程、同帧、父区间内非重叠测点拆分如下；各项均为基线的执行线程分配中位数。

| 测点 | 分配 B／次 |
| --- | ---: |
| `ExecutionControl` 构造与重置 | 48 |
| 临时 `PlannedTrigger` 构造（含其动作执行器） | 720 |
| 计划谓词求值 | 0 |
| 动作绑定 | 40 |
| 具名参数求值与包装 | 744 |
| 动作模块入口的强类型参数解析 | 328 |
| 动作溯源进入／退出 | 704 / 88 |
| 其余计划和动作包装（未进一步归因） | 208 |

维迦 Buff 阶段和古拉加斯 Q 第 181 帧的自然到期处理，两条生产直接触发都实际进入 `ExecutionRoot`，没有走 `PlannedTrigger.Execute` 的扁平列表。现有入口为评估谓词先创建 `PlannedTrigger`，随后执行根不使用它的动作执行器。本地候选仅在有执行根时直接调用同一谓词求值器，保留原 `ExecutionControl`、短路、动作顺序和返回结果；扁平路径仍按原方式创建和使用实例。没有池、跨次缓存或旁路。

- 两组各对每场景记录 13 次关闭诊断的分配采样、7 次诊断校验。三处直接触发的构造测点均从 **720 B 降到 0 B**（每组各 39 次命中测量）；维迦剩余计划执行中位数从 **2,880 B 降到 2,160 B**。不以古拉加斯整笔区域结算的中位差估算候选收益，其中还包含伤害和下游订阅。
- **80 次**记录运行均通过场景断言，指纹一致；28 份诊断保持 **32／54** 条动作顺序，profiler 无丢失。只验证了本地源码副本，未改正式运行时或配置；未覆盖扁平分支、谓词未命中／中断、Unity 或同步会话／恢复回归。证据：`local/Logs/dotnet/20261213-233353-moba-plan-allocation/verified-summary.log`。

#### 执行根去分配落地（2026-12-13）

正式 MOBA 计划运行器在有执行根时通过 `PlannedTrigger.EvaluatePredicate` 调用原谓词求值器，不再构造临时执行器。扁平计划仍由实例持有动作绑定与调度所有者；预算、溯源、执行控制、动作顺序和生产配置均不变。未新增兼容入口或跨次缓存。

- 新增的谓词命中／未命中、短路、动作拒绝和扁平延迟调度测试，在旧实现和正式实现均为 **7/7**。`core-stability` 的 Triggering 与动作调度步骤分别通过 **205/205**、**71/71**。
- 正式程序集复跑两场景各 3 次，指纹及 **32／54** 条动作顺序与基线一致，profiler 无丢失。此处验证行为等价；**720 B/次** 是前述本地候选的分配测点，不外推为整帧收益。
- 帧同步 **7/7**（含本机 TCP 权威帧、预测回滚及重连重演），另有古拉加斯 Q 定向预测回放 **10/10**、双模式契约 **4/4**。状态同步的正式世界用例在改动前后均为 **159/167**，167 项结果和 8 个失败断言逐项一致；套件未全绿，既有失败单独追踪。未跑 Unity 或独立状态同步客户端／服务端联机。证据：`local/Logs/dotnet/20261213-234026-moba-plan-root/`。

#### 具名参数求值与动作入口解析（2026-12-14）

本轮采样的基线没有两次 Schema 解析。`ResolveNamedArgs` 创建一份求值后的字典，保留黑板写入目标，按本次事件求值读取引用；当时的 `ActionSchemaRegistry.GetParsedArgs` 只原样返回字典，`NamedArgsDict` 只包装同一个引用。真正的强类型解析只在动作入口 `NamedArgsPlanActionModuleBase.ParseActionArgs` 调用 Schema 时发生。

关闭战斗诊断和 profiler，每组每场景取 13 次采样的执行线程分配中位数（B／次）。求值剩余项按同线程、同帧父区间扣除字典构造、注册表透传和字典包装的非重叠子区间；Schema 之外的入口分配在两个场景中均为 0 B。

| 测点 | 维迦 `play_presentation`（第 38／41 帧，各自相同） | 古拉加斯 `give_damage`（第 181 帧自然到期） |
| --- | ---: | ---: |
| 求值与包装总计 | 744 | 3,816 |
| 其中：字典构造 | 720 | 2,288 |
| 其中：注册表透传／字典包装 | 0 / 24 | 0 / 24 |
| 其中：求值剩余项（未进一步归因） | 0 | 1,504 |
| 入口 Schema（基线 → 本地候选） | 328 → 0 | 3,264 → 3,264 |

- 候选只把 `PlayPresentationSchema.ParseArgs` 的 9 组固定别名数组移到私有静态字段，不改查询顺序、默认值或参数字典的所有权，不共享求值结果。两帧各 13 次均省 **328 B／次**；求值与包装不变。这是局部测点的分配差，不代表整帧收益或耗时改善。古拉加斯入口 Schema 在两组的样本范围均为 **3,048–4,200 B**，尚未定位其中各项的开销。
- 两组共 **72 次**记录运行通过场景断言且指纹一致；20 份诊断保持各自 **32／54** 条动作顺序，profiler 无丢失。只验证本地源码副本，未修改正式运行时或配置，未跑 Unity、双同步链会话或恢复回归。证据：`local/Logs/dotnet/20261214-002127-moba-named-args/verified-summary.log`。

#### 表现 Schema 固定别名复用落地（2026-12-14）

正式 `PlayPresentationSchema` 复用 9 组私有静态别名数组，必填验证使用同一组模板别名。解析仍取字典遍历中第一个匹配项；首个匹配项不能解析时使用原默认值，不向后寻找其他别名。参数所有权、共享解析链和生产配置不变。上文的 **328 B/次** 来自本地候选，正式程序集未重测分配。

- 新增 Schema 回归 **7/7**，覆盖已支持的别名、大小写、冲突顺序、首个匹配项无法解析、默认值及必填验证。正式实现的真实技能场景 **15/15**，`moba-console-smoke` **33/33**。
- 维迦运行时套件改前改后均为 **40/50**，同一批 10 项施法请求帧断言失败；两组对照只替换 Schema 源文件，57 项定向用例的结果和失败消息逐项一致。未修复既有失败，未跑 Unity 或双同步链会话／恢复回归。证据：`local/Logs/dotnet/20261214-002838-moba-presentation-schema/`。

#### 具名参数透传退役（2026-12-14）

直接包装求值后的字典，移除 `GetParsedArgs` 的两个重载及不可达的类型转换分支。空参数、黑板读写区分、强类型解析入口和配置均不变；本项是职责清理，不计作分配优化。迁移方式见[触发器正式入口清单](../Unity/Packages/com.abilitykit.triggering/Documentation~/FormalApiBoundary.md#旧具名参数透传已移除)。

- 当前发布清单将 Triggering 列为首发候选；仓库源码仅有解析器一个生产调用点，包外样例与消费探针未引用。受检 415 个仓库跟踪二进制和 Unity 脚本程序集仅 Triggering 自身命中方法名；不排除仓库外 Git 源码安装、私有制品或动态拼接反射名。
- Triggering **206/206**、扁平调度 **71/71**、MOBA 定向 **29/29**、Console 冒烟 **33/33**。本地帧同步 **7/7**、双模式契约 **4/4**；状态同步 **159/167**，与前轮逐项对照，结果和 8 项失败消息一致。未跑 Unity 或正式发布消费验证。证据：`local/Logs/dotnet/20261214-070946-triggering-named-args-retirement/`。

#### 伤害动作的求值与解析分配（2026-12-14）

用透传退役后的当前源码做本地插桩，复测古拉加斯 Q 自然到期第 181 帧的单次 `give_damage`，不含伤害执行和下游事件。关闭战斗诊断和 profiler，13 次采样的执行线程分配如下；父子测点按同线程同帧对齐，排他项扣除非重叠子区间。

| 测点 | 分配 B／次 | 归因 |
| --- | ---: | --- |
| 具名参数求值与包装 | 3,816 | 字典构造 2,288；包装 24；两次 `Expr` 共 1,504 |
| 常量及字典写入 | 0 | 9 个 `Const`；数值结果转常量、写入字典均未额外分配；本次未进入黑板值读取 |
| 入口 Schema | 4,200 | 13 次均为此值，处在前轮 3,048–4,200 B 的区间上沿；不解释为前轮到本轮的回归 |
| 其中：目标读取 | 936 | 未进一步归因 |
| 其中：伤害量读取 | 1,840 | `ReadSource` 合计 1,656；其余 184；没有进入 terms 或曲线解析 |
| 其中：伤害 Schema 直接枚举转换 | 264 | 不包含目标或伤害量读取内部的转换 |
| 其中：伤害 Schema 其余 | 1,160 | 扣除上述三个子区间；未进一步归因 |

- `ReadSource` 在热路径拼接字段名并传递 `params` 别名数组；其测点也包含实际读取和转换，不能把 1,656 B 全算成可省分配。`Expr` 路径使用编译缓存，调用点仍创建捕获事件参数和执行上下文的变量解析委托；1,504 B 是整个 `Expr` 分支的分配，不等于委托开销，也不能据此断言发生了重复编译。
- **18 次**运行均通过场景断言且指纹一致；5 份诊断的 **54 条**动作顺序一致，profiler 无丢失。只验证 .NET 本地源码副本，未改正式运行时或配置，未跑 Unity 或同步会话／恢复回归。证据：`local/Logs/dotnet/20261214-091859-moba-give-damage/verified-summary.log`。
- **留档，暂缓**：候选是对照 `ReadSource` 的固定字段名与别名复用，再独立拆测表达式的缓存查询、闭包／委托和变量解析。保留原求值时机、字典所有权、溯源与持续行为投影。本项不作为作者化流程的完成条件。

## 运行时规则叠加

生产先加载必需聚合文件，再应用目录规则。相同 Trigger ID 的规则整体替换聚合记录，验证针对最终有效记录执行；这不允许聚合发布输入内出现重复 ID。宿主行为及验证见[加载基线](TriggerPlanLoadingBaseline.md)。

## 作用域契约

触发器 `scope` 属于引用契约，应按消费位置验证，不能根据其存放在技能、被动、Buff 或玩法模块中推断：

| 引用位置 | 要求的作用域 |
|---|---|
| 主动技能 Flow RulePlan、Timeline 效果；投射物及区域事件；玩法事件；Buff 添加、移除及间隔效果；Continuous 间隔事件 | `Global` |
| `PassiveSkill.TriggerIds`、`Buff.TriggerIds`、`Continuous.TriggerIds` | `OwnerBound` |
| `advance_gameplay_counter.trigger_id`、`consume_gameplay_counter.trigger_id` | `Global`、`Callable` |

引用作用域错误时，运行时战斗配置校验器阻断会话启动。发布后运行运行时校验、`CheckRuntimeBatch` 及相关技能验收或冒烟测试，确认 Unity 和 Console 计划与生产模块一致。Console 运行时产物为 `src/AbilityKit.Demo.Moba.Console/Configs/luban/ability/ability_trigger_plans.json`。

计数器回调通过效果服务直接执行，不能指向所有者事件订阅，也不能加入 `PassiveSkill.TriggerIds`；已发布计数器回调契约测试同时检查作用域和可调用入口。载荷角色字段必须匹配订阅事件：施法事件使用 `caster.actor_id`，伤害事件使用各自攻击者及目标字段。

全局技能效果不能使用所有者本地黑板。临时目标查询及有界 `for_each` 应使用可写 Context 值 `skill_runtime:effect.target_collection` 和 `skill_runtime:effect.current_target`。它们使用效果运行时数据作用域，避免不同所有者共享模块变量。

共享停留采样应在消费前显式配置 `set_num_var`：将 Payload `area_residence_ratio` 写入可写 Context `skill_runtime:cast.residence_ratio`。伤害表达式从原 Cast 读取 `skill_runtime.cast.residence_ratio`。Context 写目标必须注册为可写值来源；仅注册字段不会自动采样。输入由原 Cast 黑板拥有，并纳入既有回滚快照。

数值属性 Modifier 可显式选用 `skill_runtime:cast.<key>`、`skill_runtime:target.<key>` 或 `skill_runtime:child.<key>` 作为 ContextFloat 键，并采用 OnApplySnapshot 求值。投影器首次应用时读取确切原 Cast 句柄及实际目标或 Continuous 子对象身份，再将结果冻结到 Continuous 既有 Modifier 捕获中。输入缺失或来源身份无效时拒绝应用。Cast 结束后，后续投影及暂停恢复仍使用捕获值。普通刷新保留首次捕获，重写黑板不会刷新活动 Modifier。无前缀 ContextFloat 键保留既有属性上下文含义。此契约不增加 Buff 参数存储，也不向持久 Modifier 开放 Effect 作用域。

只关心是否存在匹配目标时，使用条件 `has_query_target`，提供必需的正整数常量 `query_template_id`。查询模板负责来源、中心、过滤、半径、排序及数量。谓词在当前效果执行作用域内通过既有确定性目标解析器运行；无匹配或缺少执行上下文时返回 false，在 `finally` 释放池化列表，不写黑板、不分配集合句柄。编辑阶段拒绝无效模板 ID；模板缺失属于运行时配置错误。它同时支持触发器条件和 `conditional` 动作条件，见[已批准的查询作用域设计](design/09-ImplementationExamples/MOBA/43-MobaExplicitTriggerQueryScopeProposal.md)。

`give_damage` 接受一种基础伤害来源：固定 `damage_value`、`damage_value_skill_level_parameter`、`source_attack_ratio` 或 `magnitude_*` 公式。可选 `damage_value_ref` 从当前触发器载荷解析额外数值，可与固定、等级或攻击比例基础值组合；不能与已定义完整基础公式的 `magnitude_*` 组合。`damage_value_ref_skill_level_parameter` 将载荷值乘以技能等级系数。`target_missing_hp_ratio_coefficient` 或 `target_missing_hp_ratio_skill_level_parameter` 按目标追加 `target_max_health * current_missing_health_ratio * coefficient`，可选最小及最大限制仅作用于该追加值。比例和最大生命在每个目标的伤害请求前读取，因此主命中及后续区域目标使用各自当前生命。`damage_scale` 或 `damage_scale_skill_level_parameter` 缩放合成结果，再应用可选 `damage_min`/`damage_max`。`NumericValueRef` 的缩放、偏移、限制、必需及回退策略作用于载荷值。只有引用事件实际公开的字段才有效；字段缺失时，允许回退则使用显式回退，否则解析失败并拒绝动作。

已批准的可选 `target_missing_hp_damage_scale_coefficient` 和 `target_missing_hp_damage_scale_max_bonus` 是成对的有限非负常量（省略即禁用）。全部加法项及固定 `damage_scale` 之后，乘以 `1 + min(maxBonus, coefficient * clamp(1 - hp/maxHp, 0, 1))`，再应用最终 `damage_min/max`。命中时读取各目标当前生命，不新增状态，也不在发射时采样。

`add_buff` 接受互斥的可选 `duration_ms`（非负整数）或 `duration_skill_level_parameter`（非空名称）。后者要求有效原 Cast，并读取其冻结等级参数，不读取目标或所有者当前技能等级，也不在 Buff 存储 Modifier 参数。采样时长传给既有 Buff 时长覆盖入口；零保留使用配置时长的约定。Cast 参数缺失或无效时拒绝动作。既有 Buff 计时、刷新、控制免疫及快照仍为权威。


`adjust_damage_number` 也接受既有可选 `magnitude_*` 公式输入，与 `value` 及其别名、重复目标衰减和缺失生命输入互斥。求值使用当前战斗执行上下文及公式来源角色；`Target` 在每次命中时读取当前受伤者属性，不将属性冻结进 Buff，也不新增快照字段。省略公式输入时保留既有固定、衰减和缺失生命行为。批准范围及真实伤害验证见 [W 减伤数值公式](../plans/GragasDamageReductionMagnitudeDecision.2026-11-12.md)。

`give_damage` 还接受 `[0, 1]` 常量 `projectile_impact_kill_bonus`（默认 `0`）。正值要求针对本次命中目标的即时 `projectile.hit` 动作、存活投射物及匹配的发射上下文。伤害管线前，按 `1 + bonus * prior confirmed impact kills` 缩放合成请求。仅该伤害操作已提交的存活到死亡 HP 转换计数，每次接受的命中最多一次；当前命中不享受自身击杀奖励。外部或延迟死亡不计数，弹跳选择不变。计数及最后击杀命中由活动投射物关联持有，并由帧回滚 Provider 恢复，不属于状态同步表现字段。

## 来源 Buff 认领与原 Cast 护盾组

[已批准的拉克丝方案](../plans/LuxImplementationReadiness.2026-11-13.md) 增加 `source_buff`。其 `buff_id` 及普通目标请求选择由当前施法者拥有的目标 Buff。默认通过普通 Buff 应用策略刷新；`claim=true` 选择唯一明确的来源实例，在移除回调前按精确运行时身份和修订移除。过期或重复认领失败。`result`、`eligible_result` 是可选数值黑板输出。必须满足敌方、搜索和伤害资格，包括护盾吸收全部 HP 伤害时。Buff 运行时身份沿用既有生命周期恢复格式。

可选 `magnitude_*` 公式在认领移除回调前采样，成功时写入 `magnitude_result`。`magnitude_level_source=1` 选择当前来源英雄等级；默认 0 保留当前技能等级行为。等级曲线使用配对的等级和值点。临时认领结果属于当前同步 Effect 作用域，不是持久目标映射。

护盾叠加策略 `MergeSameShieldAndCast`（4）匹配护盾 ID、来源角色及非零原始 `RootContextId`。再次应用时增加剩余护盾并刷新到期时间；不同施法或施法者仍为独立层。既有护盾恢复携带此分组键。

`shoot_projectile.use_aim_distance` 默认 true。false 时保留提交方向，使用编辑的完整去程距离，适用于指针目标较近时也不能缩短路径的定向飞弹。

## 投射物、区域与位移组合验收

固定发射点的炮口等一次性特效，用投射物表 `OnSpawnTriggerIds` 调用即时 `play_presentation`（`target_mode=8`，`ProjectileLaunchPose`）。该模式只接受实际 `projectile.spawn` 载荷：以生成时的位置和方向放置，不附着角色或弹体；同帧命中或退出不取消已经发出的特效。资源时长决定回收，不用 `stop`，也不替代飞行特效的 `VfxId` / `OnSpawnVfxId`。发射方向通过既有 Cue 类型参数传输，不新建协议字段。金克丝 R 的普通与贴脸用例可在 Battle Scenario 单独预览。

投射物到达触发器可将查询伤害、Motion 和 Area 创建编排为同级动作。到达时创建的区域不自动成为伤害或位移权威，必须检查其编辑效果。已发布酒桶 R 到达使用直接查询伤害及径向 Pull，区域仅为后续表现对象；此组合无需英雄身份分支。

当前模拟在 Execute 执行 Motion，随后在 PostExecute 执行 ProjectileSync 和 AreaSync。因此，到达时新增 Motion 来源会在到达帧结算伤害，位置直到下一 Motion 步进才变化。测试需同时断言此边界、最终位移及仅结算一次。

共享区域组认领中，敌方和配置的 UnitSubType 资格先于原 Cast、组、目标认领。拒绝的接触不能消耗后续合法接触资格；成功认领在重复物理 Enter/Cross 中保留，后续资格变化不撤销它。恢复前后应通过实际 Motion 驱动穿越、Buff 状态和数值投影验证，不能只用传送或直接调用认领 API。

恢复证据需区分同帧快照往返、从命令前检查点重演同一移动命令，以及回退已活动 Motion 来源。已批准首批由联合生命周期 v4 保存同一存活 Motion Continuous 所有的 FixedDelta 来源精确原始时间及冻结值，并静默恢复。其他来源、已销毁实例、外部 Pipeline 来源及跨名单恢复仍不支持。完整酒桶 R 重演仍暴露恢复 SkillLoadout 通知后的被动间隔对账问题，这是独立待定契约，不证明 Motion 状态恢复失败。见 `local/docs/Moba受管位移精确恢复验收.2026-11-17.md`、`local/docs/Moba投射物区域位移组合验收.2026-11-17.md` 及[被动重绑定方案](../plans/MobaPassiveContinuousRollbackRebindDecision.2026-11-17.md)。

## 发布

`spawn_area` 的线性矩形外扩：设 `shape_kind=2`、最终 `width`/`length`，并同时提供 `initial_width`、`initial_length`、`rectangle_growth_frames`。可令其中一轴不变；不与区域穿越触发器或 `spawn_area_batch` 合用。

要让矩形从脚下或指定落点只向前延伸，设 `anchor_at_origin=true`（`spawn_area` 默认值）。生成位置加上配置偏移后是矩形的**底边中点**，而不是几何中心；长度沿地面上的形状朝向增长，宽度仍向左右展开。朝向由瞄准方向和 `forward_yaw_deg` 决定。若要固定同一落点，不启用跟随。完全在底边后的碰撞体不会被外扩覆盖，跨过底边的碰撞体仍按普通重叠检测处理。传 `anchor_at_origin=false` 则以生成点为中心，向前后同时增长。

要像挥棍一样绕端点转动，用固定尺寸的 `spawn_area` 矩形（`shape_kind=2`、`anchor_at_origin=true`、显式正值 `width` / `length`），再设 `rotation_yaw_deg` 和 `rotation_frames`。例如相对瞄准方向从 `-60°` 挥到 `+60°`：`forward_yaw_deg=-60`、`rotation_yaw_deg=120`、`rotation_frames=6`。要走完整一挥，区域存续至少覆盖启用等待、一次初始检测和六步旋转；存续更长时会停在终止姿态。帧间掠过的目标走区域 `Enter`，同一角色每个区域只接受一次。不能同时使用矩形外扩、区域穿越触发器或 `spawn_area_batch`。

`spawn_area`、`spawn_area_batch` 及其别名 `spawn_area_pattern` 接受可选 `claim_unit_sub_type_mask`。第 n-1 位选择正数 `UnitSubType` n，仅允许已定义子类型。零保留旧版仅英雄组认领。该值冻结于每个区域，并随生命周期检查点恢复，旧载荷默认零。Enter/Cross 中，敌方和子类型资格先于既有共享原 Cast、组、目标认领，不新建认领表。`claim_targets_within_group` 为 false 时此参数无效，见已批准的[区域资格方案](../plans/MobaAreaGroupQualificationDecision.2026-11-14.md)。

1. 在 **Window > AbilityKit > Trigger Authoring Workspace** 编辑并保存生产模块。若编辑维护中的 `Sources/*.trigger.json`，先运行 `AbilityKit.Ability.Editor.Utilities.TriggerAuthoringMobaMigration.ImportProductionSourcesBatch`，将四份生产源导入模块；若直接编辑模块，发布前从工作区导出其 Source。
2. 运行 **Tools > AbilityKit > 示例 > MOBA > 发布触发器执行计划**，或 Unity 批处理方法 `AbilityKit.Ability.Editor.Utilities.TriggerAuthoringMobaMigration.PublishRuntimeBatch`。导入或校验失败时停止，不得将先前运行时产物当作本次结果。
3. 运行 `AbilityKit.Ability.Editor.Utilities.TriggerAuthoringMobaMigration.CheckRuntimeBatch`，检查未发布模块变化及 Unity/Console 一致性。
4. 检查每次批处理日志，确认目标方法实际执行，Unity 以 `Exiting batchmode successfully` 和返回码 0 退出。项目占用、校验错误或方法异常均判失败，即使命令启动器返回或产物时间戳改变。
5. 运行 `python LubanConfig/Moba/export_pipeline.py --check-published`，再运行六英雄 .NET 冒烟、运行时校验和 Unity EditMode 验收。确认两份运行时文件匹配生产模块，启动校验无阻断 `invalid_trigger_scope` 错误。

初始迁移的 `GenerateBatch`、对应菜单及旧分片转换实现已退役，不再提供从历史 JSON 覆盖四个生产模块的入口。正式回归校验当前生产模块编译及两端发布一致性；历史分片不再是可重建生产配置的维护源。通用 Runtime Plan 加载与项目条件注册保留，框架不再转换历史 MOBA 专用条件节点。

从 MOBA 战斗预览的「实演排查」选择规则诊断，再点「编辑当前规则」，生产规则顶部会显示「MOBA 发布与验证」。在这里可保存并导出当前模块（不会强制覆盖冲突的 Source）、检查当前规则以及同批其他规则是否与 Unity 和 Console 的执行计划一致。预检比较的是编译后的规则内容；模块未保存、生产 Source 未同步或相关规则被独立目录覆盖时，会阻断本入口的发布重跑。

「预检发布并重跑原用例」复用四个生产模块的全量发布，不是单条规则发布。确认后重新核对变更范围，写入并校验两份执行计划，再重跑同一已保存用例；已一致时不重写产物。失败则停在编辑器，不自动重跑旧版。「只重跑已发布」不会保存或发布作者改动。这两项都不刷新已经运行的对局，也不替代完整发布门禁。

运行时仅加载一次编辑器聚合文件。Unity 另加载 `ability/rules`，Console 另加载 `luban/ability/rules`；旧 `ability/triggers` 已从两端资源目录删除。验收草稿跟随正式加载 profile，不作为新增触发器的独立维护入口。

动作的静态追踪候选使用 [MOBA CodeGen 动作静态追踪候选契约](../Unity/Packages/com.abilitykit.demo.moba.codegen/Documentation~/Usage.md#动作静态追踪候选) 声明，验收草稿不再维护独立的动作到追踪类型映射。新增动作是否需要声明取决于其真实执行追踪契约，而不是作者化语义 ID；静态候选不替代真实场景验收。

Explain 对象引用和规则选择器共用 [静态对象引用与动作说明](../Unity/Packages/com.abilitykit.demo.moba.codegen/Documentation~/Usage.md#静态对象引用与动作说明) 契约。复用现有引用语义时，无需再添加动作／字段映射；对象关系只解释配置，追踪候选额外要求所声明的关联值可确定。动作变体须显式声明共享追踪契约，不能仅凭共用参数类型推断执行分类。

玩法关系与总览共用同一份节点：声明作者化显示名称的动作默认获得通用配置卡片，不必另行维护总览动作白名单。对象、伤害、运动等必要领域说明在关系节点构建时补充；总览只投影这些节点的短说明和唯一节点 ID，不重复读取 Trigger 或按规则 ID 反查卡片。仅顶层 RulePlan／Timeline 的无谓词、无额外执行门控、瞬时计划及无进入条件的即时动作／Sequence 进入简明步骤；回调沿受支持的配置边界展开，保留命中、进入等触发前提。其他配置仍在关系树查看，不推断固定执行顺序。总览最多展示五个关键步骤，优先明确的领域说明，并保留选中节点的原有相对顺序。此投影不代表条件求值或实战执行证明，也不是新增动作的必接扩展点。

规则入口说明以生效 Record 的 EventName、EventId 与 Plan.HasPredicate 为准，区分计划级条件与执行树内部条件，不将事件字段视作实际订阅证明。旧原始行只作引用诊断及来源定位。区域生成半径说明随静态对象引用一同读取，复用生成参数目录和字段别名；已有 AreaSpawn 领域分类的动作只需声明规范半径参数即可复用说明，未知值提示查看源规则，未声明该能力或非创建引用不显示生成半径来源。无额外领域事实的动作沿用生成的作者化名称，不新增仅用于改标题的分派分支。

声明目标或量值组合参数组的动作共用玩法卡片的选敌、查询模板、范围与公式说明，不需逐动作登记。静态查询引用复用目标 Reader 的别名，公式存在性复用量值 Reader 的字段契约；不求值公式、不推断最终目标。创建类对象的回调说明统一登记字段、阅读文案及已有追踪分类，依赖和玩法图共用枚举；同字段重复 ID 合并，不同字段来源分别保留。新增动作复用已有对象语义与组合参数组时，不需同时修改两处说明遍历。

动作参数的间接载荷引用由生成引用目录统一投影。普通字段、平铺组合字段及嵌套字段均经 `GeneratedActionParameter` 按动作 ID 和实际导出参数名匹配引用契约，自动设置字段 ID 语义、读取类型和限定载荷类型；嵌套名复用 Runtime Exporter 的拼接规则。未声明引用的目标字段保持普通参数，不因字段名相同便提供载荷 ID 选择器；语义声称是间接引用却缺少实际契约、或命中多个契约时拒绝构建描述器。新增间接引用沿用 Schema 的 `PayloadFieldReadKind` 等声明或已支持的目标 Reader 契约，不另写编辑器参数分支。全目录回归同时核对每个字段与每条引用的对应关系，保留已有典型动作的独立语义断言。
# 已批准的 CastFrame 捕获

`spawn_area` 支持可选 `capture_cast_frame`（默认 false），已获 `plans/LuxCastPresentationFrameDecision.2026-11-13.md` 批准。要求无显式目标请求的单一位置及存活原 Cast 句柄。它在该 Cast 回滚黑板中仅记录一次解析后、偏移前的原点及形状偏航前的归一化水平方向，不旋转角色，不改变区域几何或伤害时序。正式 CharacterAction v3 表现投影将此可选空间基准传给显式配置的 CastFrame 模板。
