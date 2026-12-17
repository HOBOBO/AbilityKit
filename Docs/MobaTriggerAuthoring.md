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

**从投射物或区域维护阶段效果。** 在技能说明点「编辑 Trigger 引用」，定位到 `J-投射物表.xlsx` 的「投射物」或「区域」子表对应行。选择器列出已发布的 `Global` 规则，推荐 `Callable`；提示的是当前字段的直调载荷，而不是规则订阅事件的载荷。维迦 Q 投射物 `32040101` 的 `OnHitEffectId` 是单值，确认会替换草稿中的 ID；生成、到达、退场及区域的五个回调字段是列表，确认会追加并防止重复。命中提供单目标；投射物的其他三个阶段和区域延时不提供单目标。区域进入、穿越、离开和周期按目标派发；古拉加斯 Q 区域 `42050201` 的自然结算走延时字段，不是到期事件。到达不等于命中，生产配置要求 `SuspendAtDestination`。选择器不接入生产表未定义的 `OnHitTriggerIds`、`OnTickTriggerIds`，不自动保存、导出或发布。

**直调实演验收。** `NewProjectileRule_RunsFromCopiedProductionBinding` 用作者化入口建立并编译新规则，保存到生产工作簿的副本，再从保存行读取 ID，覆盖隔离本地战斗中的一条投射物配置。它不执行 Luban 全量导出，也不代表编辑器已支持未发布规则绑定或试跑。以维迦 Q 的真实命中为起点，按规则 ID、根上下文和目标定位：计划完成显示 `Plan / Passed`，计划谓词不匹配显示 `Plan / Skipped`（`predicateMiss`），动作拒绝显示 `Plan / Failed`（`actionRejected`）并附首个拒绝原因。计划通过仍不代替伤害、Buff 或延迟动作的结果断言。这里更新的是阶段直调诊断；谓词不匹配仍按原调用契约返回成功，不改变 Timeline、Flow RulePlan 或所有者订阅的结果契约。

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
| 无参数条件 | `MobaPlanPredicateFunctions.ParameterlessPredicates` 每项声明一个 `predicate:<节点类型>` 键、显示名和求值委托；编辑器注册与计划函数注册共用该声明 | 需要参数选择、值转换或特殊计划节点的条件保留专用编译逻辑；已有运行时键引用 `CombatPredicateContracts`。 |
| 位置参数条件 | `PositionalConditionCompiler` 从同一份声明生成编辑器字段描述，并按声明顺序编译一到两个参数位；声明可附带字段校验和「至少填写一项」约束。 | 显式指定函数键、字段顺序、引用选择器和约束；运行时谓词自行判断业务状态。 |
| 行为 | `[PlanActionModule]` 生成运行时清单；标量动作可在 `[GenerateMobaPlanActionSchema]` 同时声明 `AuthoringDisplayName` 和 `AuthoringCategory`，从同一份 Args 生成 Schema 与编辑器目录，不再逐项注册。试点为 `blink`、`add_gameplay_var`、`schedule_hero_respawn`。 | 未声明展示信息时仅生成运行时 Schema；特殊字段布局或引用选择器继续显式描述。运行时默认值、范围和兼容别名不因生成目录而改变。 |

位置参数接线不绑定某个领域：`has_query_target` 声明一个必填的查询模板引用；`source_target_tag_rules` 声明来源、目标两个可选的标签规则组引用，并要求至少填一个。查询模板和标签规则组字段只提供常量来源，编辑器仍使用对应配置的引用选择器。作者化校验和导出对动态 ID 沿用字段级诊断 `TRG2026`、`TRG2025`；编译仍检查正整数范围。未填的位置沿用零值占位，参数不会因省略或作者数据中的顺序而移位。

带参数的编辑器条件可用 `ConditionArgument` 复用字段描述、正式名与别名顺序、必填性、参数编译和数值常量读取。单字段失败可在该字段报告；多个字段共用诊断时，由编译器在参数组报告。`has_buff` 保留嵌套别名和来源／目标函数选择；`health_percent` 保留比较方向校验和生命值载荷缩放比较；`payload_actor_type` 保留参与者选择、实体枚举约束和组级诊断 `TRG2027`。编辑器选项只用于展示，不自动成为编译限制；需要额外校验或特殊计划节点时，由专用编译器显式处理。这条路径不新增 Source Generator，也不改变运行时谓词或计划格式。

MOBA 节点由项目声明的 `abilitykit.demo.moba` 注册。`has_buff`、`health_percent` 以及上述无参数条件的编辑器描述和 Runtime Plan 编译器只由该扩展提供；编辑、校验和导出须使用带项目的上下文，框架默认目录和导出器不再兜底。声明的扩展找不到、存在重复实现或节点注册失败时，作者化校验与计划导出以 `TRG3004` 阻断，不使用部分注册结果。框架的标准示例和功能展示只使用通用节点，不要求启用 MOBA 扩展。此边界仅针对编辑器作者化，旧 Source JSON 转换入口和运行时计划消费不受影响。

迁移已有简单标量行为时，在 `MobaTriggerAuthoringExtension.RegisterActions` 传入生成 Schema、显示名和分类即可，不再抄写参数表。第一个非空别名是编辑器展示并导出的正式参数名，迁移时应核对它与旧作者化名称一致；后续别名不作为新的编辑器字段。若同时替换手写 Schema，还要核对原解析默认值、数值精度及校验行为；不要在去重时顺带增加范围限制。该路径仅适用于启用 MOBA 编辑器扩展的项目，不改变通用目录或运行时计划格式。

| 作者化需求 | 接入方式 |
| --- | --- |
| 展示参数与运行时一致 | 使用 `ActionFromSchema`，不要重抄参数表。 |
| 仅展示顺序不同 | 用 `displayAfter` 和 `displayFields` 移动指定字段；例如 `advance_gameplay_counter` 将缩放和偏移放在 `hfsm_parameter_id` 后。其他字段相对顺序不变。 |
| 运行时有可选字段，但现有编辑器并未开放 | 用 `hiddenOptionalFields` 写明正式字段名；例如 `set_hfsm_parameter` 只隐藏 `toggle` 和 `alternate_value`，继续显示原来的四项。隐藏只影响编辑器描述，不移除运行时字段；不能隐藏必填字段，不能对隐藏字段排序。 |
| 值表示、复合参数或校验行为不同 | 保留显式实现，先确认是否要改变契约。`debug_log` 的文本消息经导出转换为运行时字符串表 ID；仅检查存在性的手写校验不能直接替换成生成器的必填数值校验。 |

`end_game.win_team_from_event` 在 MOBA 编辑器中使用布尔字段。积分与建筑结算显式选择 `true`，超时规则省略该字段；省略或 `false` 时仍使用 `win_team_id`，不从事件取胜方。布尔字段仍按普通参数导出为数值 `1/0`，运行时计划格式不变。

`execute_trigger.trigger_id`（保留已有别名 `triggerId`）、`resolve_cast_area.terminal_trigger_id` 和 `consume_buff_qualification.hit_trigger_id` 都是必填数值参数。启动校验接受数值常量和数值引用；缺参、文本（包括解析为文本的字符串表 ID）或其他非数值类型会报 `moba.trigger.plan.action_args_invalid`。此处只检查参数类型，不新增 ID 取值范围限制，也不改变执行时的解析与派发。

`set_gameplay_var.key_id` 和 `start_cooldown.cooldown_ms` 同样使用必填数值校验，保留现有别名。默认技能提交规则的 `cooldown_ms` 读取 `skill.cooldown_ms`；`skill_id` 和 `skill_slot` 仍可由当前技能载荷补齐。`set_gameplay_var.value` 仍可省略并默认为 `0`；`scope_payload_field_id` 指定从载荷读取作用域的字段，不是 Actor ID。

`set_gameplay_var` 的标量参数由 Args 声明生成解析和校验，编辑器通过 `ActionFromSchema` 展示参数；`scope_payload_field_id` 使用字段 ID 选择器，不开放普通数值输入。`start_cooldown` 继续手写解析，以显式处理技能身份的载荷兜底。

目录构建会拒绝未知或重复的展示字段。`MobaTriggerAuthoringContractTests` 从运行时模块清单核对生成的标量 Schema 是否显式进入 MOBA 目录，以及可见字段是否使用正式名称；不靠通用目录兜底蒙混通过。迁移已有动作还应对照旧作者化描述、导出 JSON 和运行时解析结果，区分纯接入调整与配置契约变更。

批量迁移以参数契约等价为准：核对名称、顺序、类型、必填性及编辑器选项，不通过添加别名或改运行时默认值来迁就编辑器。`MobaTriggerAuthoringContractTests.SchemaBackedAction_PreservesAuthoringShapeAndRuntimePlan` 对照迁移前的描述符，验证同一份草稿导出一致，并由运行时加载和生成 Schema 校验。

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
| 结算与被动 | `DamagePipelineService` 提交伤害后发布 `damage.apply.after`，载荷是带攻击者和受击者的 `DamageResult`。被动 `TriggerIds` 由 `MobaPassiveSkillLifecycleService` 写入 `OngoingTriggerPlans`，再由 reconcile 安装或释放。`MobaTriggerPlanSubscriptionService` 按 ownerKey 持有句柄，先经过门禁和来源解析，再用所有者黑板求值；执行时再次检查门禁，动作成功后才完成所有者门禁。伤害参与者不是订阅所有者，规则条件需要显式区分两者。 |
| Buff 阶段与表现 | `BuffLifecycleNotifier` 在新增 Buff 时先发出应用通知等观察输出，再按 `OnAddEffects` 直调。`BuffStageEffectExecutor` 准备阶段上下文、冻结来源并传递 `BuffTriggerContext`；由 `PlayPresentationPlanActionModule` 产生表现请求，不调用 Unity 实例。阶段直调不向 Buff 或投射物返回 Timeline 的中止结果。阶段上下文、来源快照、载荷谱系共用 `MobaBuffTriggering.Stages` 的执行类型映射，添加沿用 `BuffApply`，周期和移除保留各自类型。 |

**新增玩法事件规则：** 将有事件的 `Global` 规则引用到当前玩法的 `TriggerIds`。普通全局事件和玩法事件共用[事件计划装配](design/08-GameplayModules/02-TriggeringSystem.md#64-moba-计划绑定与释放)：有执行根时，只执行同一条生效记录的根；没有根才使用扁平计划。不需要为了通过玩法校验在树外重复声明动作。有时限的玩法仍需在 `gameplay.time_expired` 的有效动作中声明 `end_game`；树内需要调度时使用已有的显式调度节点，而不是给动作叶子挂扁平调度。切换玩法仍由玩法服务退订旧规则；不影响 `OwnerBound` 门禁或阶段直调。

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
- `LubanConfig/Moba/Production/Datas/J-资源节点表.xlsx` 的 `Ability节点` 页及 `Resources/ability/triggers/` 保留迁移基线，不再发布或加载生产触发效果。两个缺失配置行的旧教程引用（Buff 100001、查询 101）在一次性迁移中映射到既有示例 Buff 1、范围查询 1。
- 空被动条目 10060000 因墨子被动表引用而保留为仅调试标记。

## 事件名与运行时绑定

- 配置、编辑器和诊断保留可读名称；C# 固定事件复用所属领域的名称定义和类型化绑定，不在战斗发布点写裸事件名。事件 ID 延用 `StableStringId.Get("event:" + name)`；已发布名称不是可随意重命名的显示文案。
- 伤害、投射物、区域、施法与治疗的固定发布入口复用稳定 ID；伤害扩展阶段在阶段表首次验核时绑定。Buff 的 `buff.apply.<effectId>` 和 `buff.remove.<effectId>` 随 `BuffMO` 构造预绑定，保留原配置顺序和重复项，配置替换后用新实例的绑定。
- 区域事件仍保留载荷中的名称，`area.tick` 是正式发布名，`area.stay` 仅沿用阶段路由兼容，不额外发布。施法的字符串发布入口继续支持扩展事件；内建生命周期和普攻发射通过已绑定事件进入相同派发路径。
- 新增事实默认只发布生产者的类型化通道。已有的区域、Buff、施法、`health.change.committed`、实体生命周期、`unit.die` 和召唤物生命周期使用 `MobaBoundTriggerEvent.PublishTypedThenObjectIfSubscribed`：先发类型化事件，再检查同 ID 的 `object` 订阅。不要套用于通道载荷不同的治疗前置阶段、提前检查订阅的伤害管线阶段，或仅发类型化事实的投射物入口。
- 清理 `object` 通道不能只查全局规则。`unit.spawn`、`unit.despawn` 和 `unit.die` 的全局规则仍走该通道；技能 `AwaitEvent` 初次订阅与回滚重绑也都按配置的事件名订阅 `object`，不受全局通道表限制，包含 `unit.respawn` 和召唤物的所有者事件。迁移时需先明确这些消费者的新通道与顺序，再移除旧发布。
- `AwaitEvent` 的迁移边界：对同载荷双发的立即派发，等待在类型化回调结束后才过滤、捕获，后续 Pipeline 阶段仍由更新推进。召唤物所有者事件的定向用例覆盖了首次订阅和回滚重绑：同 ID 的纯类型化发布不会唤醒等待，双发时类型化回调中也看不到本次接收标记。不能直接按目录载荷类型切换订阅；迁移验收需按实际生产者核对通道、过滤／捕获字段和顺序，治疗前置的两种载荷尤其不能当作同一契约。
- 2026-12-15 用户确认只补齐 `SummonEventPayload` 的五个既有整数字段：`summon_actor_id`、`summon_id`、`owner_actor_id`、`root_owner_actor_id`、`reason`。世界装配注册一个类型化访问器，`AwaitEvent` 通过原有对象载荷适配读取相同字段和值。过滤未命中不写黑板，必填捕获仍按既有规则处理。派发顺序、全局规则校验和 `object` 通道退役均不在本批范围。
- 事件发布不代替阶段直调。调用方先判断领域资格并准备上下文，计划再判断谓词、执行动作。以区域为例：先发布事实，再显式直调阶段，最后清理本次事件上下文。不要通过订阅同一事实来补跑已直调的那条规则，也不要把条件未命中当成动作失败。

### MOBA 项目事件目录

项目内新增或查找 Trigger 事件，统一看 [`MobaTriggerEventCatalog`](../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Systems/Eventing/MobaTriggerEventCatalog.cs)。事件名仍由生产者所在领域定义，目录引用常量，不重写名称或稳定 ID。

| 类型 | 登记规则 |
| --- | --- |
| 固定事件 | 先确认实际发布点和载荷。沿用前缀绑定的固定事件加入 `PrefixBoundEvents`；需要独立载荷绑定的事件用 `MobaTriggerEvent` 精确声明，例如 `unit.die` 和 `unit.hero.takedown`。不要为了列进目录，把已有前缀绑定改成精确映射。 |
| 动态事件族 | 记录命名方式、生产者和载荷绑定，不枚举运行时实例。例如 Buff 生产者按 EffectId 派生 `buff.apply.<effectId>`、`buff.remove.<effectId>`；召唤物生产者通过 `MobaSummonTriggering.Events` 派生 `summon.{spawn,despawn,die}.owner.<rootOwnerActorId>`。 |
| 兼容项 | 非发布兼容名称不当作正式事件推荐。例如 `area.stay` 只是阶段路由兼容项；保留 `on_buff_added` 既有载荷映射不代表当前 Buff 发布器会发出它。 |
| 包外扩展 | 扩展包在自己的模块内定义名称、生产者及载荷，建议使用独立前缀；由项目装配显式调用 `RegisterExact` / `RegisterPrefix`，或显式启用对应程序集发现。仅在包外加属性不保证进入正式运行时的生成清单。 |

运行时仍从 `MobaTriggerEvent` 声明生成映射，精确优先、最长前缀兜底。匹配到前缀只说明能选择载荷类型，不证明该事件有生产者。`PrefixBoundEvents` 供项目盘点和回归用，不改变编辑器目录资产、配置校验、订阅通道或触发顺序。其他总线的内部通知不纳入此目录。

普通全局规则与玩法规则默认订阅生产者的类型通道；已有装箱通道在 `MobaTriggerEventCatalog.ResolveGlobalChannelType` 显式声明，不按载荷是结构体还是类推断。新增事件用真实发布入口验证命中次数和解绑，不为兼容全局规则新增双发。有 `ExecutionRoot` 的规则按树叶校验动作参数、载荷引用和区域有效时序，不再校验该规则中不会执行的扁平动作。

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

`GenerateBatch` 仅用于初始迁移，会从归档的拆分 JSON 覆盖四个生产模块，不得用于常规发布。

从 MOBA 战斗预览的「实演排查」选择规则诊断，再点「编辑当前规则」，生产规则顶部会显示「MOBA 发布与验证」。在这里可保存并导出当前模块（不会强制覆盖冲突的 Source）、检查当前规则以及同批其他规则是否与 Unity 和 Console 的执行计划一致。预检比较的是编译后的规则内容；模块未保存、生产 Source 未同步或相关规则被独立目录覆盖时，会阻断本入口的发布重跑。

「预检发布并重跑原用例」复用四个生产模块的全量发布，不是单条规则发布。确认后重新核对变更范围，写入并校验两份执行计划，再重跑同一已保存用例；已一致时不重写产物。失败则停在编辑器，不自动重跑旧版。「只重跑已发布」不会保存或发布作者改动。这两项都不刷新已经运行的对局，也不替代完整发布门禁。

运行时仅加载一次编辑器聚合文件。Unity 另加载 `ability/rules`，Console 另加载 `luban/ability/rules`；归档 `ability/triggers` 不属于任一加载配置。
# 已批准的 CastFrame 捕获

`spawn_area` 支持可选 `capture_cast_frame`（默认 false），已获 `plans/LuxCastPresentationFrameDecision.2026-11-13.md` 批准。要求无显式目标请求的单一位置及存活原 Cast 句柄。它在该 Cast 回滚黑板中仅记录一次解析后、偏移前的原点及形状偏航前的归一化水平方向，不旋转角色，不改变区域几何或伤害时序。正式 CharacterAction v3 表现投影将此可选空间基准传给显式配置的 CastFrame 模板。
