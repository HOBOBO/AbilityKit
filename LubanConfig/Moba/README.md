# MOBA Luban 配置管线

> 文档类型：项目操作指南
> 事实基线：2026-11-25 本批复核导出命令、输入/产物归属、参数副作用与发布一致性；各领域规则细节按对应源码和领域规范维护。
> 核校状态：部分核校；本批 Python 187 项测试、只读发布一致性及最小 Runtime 示例通过，未重新执行 Unity authoring 发布、业务 Smoke 或正式 Apply。
>
> 跨包所有权和失败边界见 [CodeGen 与 Luban 生产链](../../Docs/design/05-CommonModules/07-CodeGenAndLubanProductionPipeline.md)；单包 API 见 [ConfigDatabase](../../Unity/Packages/com.abilitykit.ability/Documentation~/ConfigDatabase.md)、[CodeGen](../../Unity/Packages/com.abilitykit.demo.moba.codegen/Documentation~/Usage.md)、[Luban Runtime](../../Unity/Packages/com.abilitykit.thirdparty.luban.runtime/Documentation~/Usage.md)。本文保留为生产操作唯一入口，不另建第二套导表指南。

## 目录约定

`Production/` 保存权威 Excel、Luban 定义和导出规则清单；顶层 `export_pipeline.py` 与 `export_moba_configs.ps1` 是生产入口，其他顶层 Python 模块由导出器调用。`business/` 按业务领域放投影与校验规则，`tests/` 放管线测试，`tools/` 放可重复使用的工作簿维护与影响分析工具。`migrations/` 只归档一次性改表脚本；它们会修改工作簿，不属于日常导出流程。`MiniTemplate/` 是历史模板。

### 在 Unity 查看和编辑生产表

从技能解释器工作台首页的「打开 MOBA 生产配置表」，或 `Tools > AbilityKit > Demos > Moba > 生产配置表` 进入。当前可切换 Buff 状态栏、标签状态表现、技能目标查询和运动组。左侧可按 ID、名称或字段值搜索，多个搜索词用空格分隔；窗口记住本次 Unity 会话中各表最后选中的记录。主键、行数、未映射字段和只读字段不在编辑范围内；新增行和修改结构仍使用 Excel。

[`EditorWorkbookMappings.json`](Production/EditorWorkbookMappings.json) 只登记表的稳定 `output`、中文标题、显示字段和可编辑权限。编辑器通过 `__tables__.xlsx` 的 `output` → `input`、`index` 找到真实文件、工作表和主键；中文文件改名时更新 Luban `input`，不用再同步一份编辑器文件路径。通用表单只编辑授权的标量字段，复合规则由领域编辑页处理。

修改后可展开「查看草稿差异」，对照源值和待写入值；目标查询的形状修改会按规则编号列在同一处。底栏提供「还原草稿」「比较磁盘版本…」和「保存到 Excel」，也可按 `Ctrl/Cmd+S` 保存。切换记录、切表、从技能解释器跳转或重新读取时，可选择「保存并继续」「留在当前行」或「放弃草稿」。

工作簿被其他工具修改后，单行保存进入三方比较，按工作表和主键对照「打开时 / 我的草稿 / 当前磁盘」。不同字段的修改会合并；同一字段改成不同值时逐项选择后再点「确认合并」。确认时再次核对文件，若磁盘又变化，选择「重新比较磁盘」即可用原草稿重试。主键消失、映射变化或目标查询规则无法可靠对齐时拒绝合并。批量开关仍需重新读取并预览整批，不自动合并。草稿和打开时版本都仅保留在窗口中；「当前磁盘」不是 Git 远端版本。

保存直接回写所选工作簿，不创建第二份 SO 生产数据，也不运行导表或热刷新。查看产物影响与正式发布继续使用本页的 Luban 流程。

#### Buff 徽章和标签通道

选中「Buff 状态栏」的一行，顶部对照源表与草稿的徽章，用同一个剩余时间、层数样例看图标、倒计时和实际使用的标签。选中「标签状态表现」的一行，按状态栏、头顶文字、特效查看是否生效、文案的回退来源和特效配置 ID；仅展示配置，不播放特效。关闭标签的「显示」只关闭表现，不移除玩法标签。可确定的配置错误会标在字段旁；已有缺失图标键只提示，不因编辑其他字段被清空。

在「Buff 状态栏」选中一行后，「图标资源」支持选择或拖入 `Resources` 下可独立加载的 Sprite，查看缩略图、定位 Project 资源或清除引用。保存只写相对于 `Resources` 的无扩展名键（如 `ui/battle/buff_speed`）。资源缺失时保留原键并提示；仅修改其他字段不会清空这列。

同类字符串列可在 `EditorWorkbookMappings.json` 声明 `"presentation": "resourcesSprite"`，用 `editable` 决定是否能替换，而不需要新增行类或 SO。仅当该字段的运行时契约使用 Sprite 的 `Resources` 键时才启用；选择后用相同加载方式验证能读回该对象，保存时重新检查变更的键。

#### 批量开关

「批量开关」目前只支持 Buff 倒计时、标签表现可见性。先保存或还原单行草稿，再逐条勾选并选择「预览开启」或「预览关闭」。搜索不会自动勾选，筛选隐藏的已勾选行仍在批量范围内，会显示数量并列在确认清单中。「整批保存到 Excel」只写入不同值；有阻断行或工作簿被外部修改时整批不写。可在预览里跳回问题行，修正后重新勾选和预览。

#### 技能目标查询

在技能解释器选中「目标查询」引用，点击「编辑目标查询 / 范围预览」按 ID 跳到源表；也可以在生产配置表切换到「技能目标查询」。可改名称、最多选中数量及现有形状的中心、朝向、尺寸与偏移；候选来源、显式目标策略、规则类型与顺序、排序和选取方式目前只读，改变这些结构请用 Excel。

「同场景对照」用现有目标查询引擎分别运行源表和未保存草稿。两张 XZ 图共用比例尺、瞄准角度、距离和显式目标；可以直接比较选中顺序。点选样例单位，可查看它是没进入候选、被哪条规则排除、符合规则但未入选，还是已选中以及名次。字段格式错误会定位到数量或具体规则参数；样例没有选中对象不等于配置错误。样例不读取真实战斗，不模拟战斗上下文的存活、免选或调用方数量覆盖；投射物命中点使用瞄准点代入。保存只修改源工作簿，不发布，解释器继续显示已发布结果。

目标查询和运动组的「已知使用方与发布状态」复用现有只读发布预检。保存到 Excel 后可从这里运行预检，查看磁盘上的 Excel 与 Unity 发布 JSON 是否一致，以及已声明的技能、召唤动作模板、压制组或已发布 Trigger 动作引用。运动动作未指定显式组或参数无法静态确认时单独列出，不归给任何具体组。证据缺失、输入发生变化或窗口仍显示旧快照时不判断影响。预检不读取未保存草稿；发布 JSON 一致也不代表运行中实例已刷新。

#### 移动配置与轨迹对照

在生产配置表选择「移动配置 · 运动组」，或从技能解释器的冲刺、跳跃和强制位移动作进入「编辑运动组 / 轨迹预览」。静态运动组按 ID 定位；动态组打开表列表供检查。可编辑名称、默认优先级、组合方式及压制组列表；主键和程序键只读。压制组按名称和 ID 勾选，无需手输 ID，不能选当前组；已有无效引用会保留原值供修复。运动组是共享配置，修改会影响所有引用它的动作。技能实际的距离、时长和方向仍由 Trigger 定义，可从同一动作跳转查看。

「配置压制关系」分别列出当前组压制谁、谁配置了压制当前组，并区分默认方式启用、已配置但默认方式不启用和未配置三种状态。可在关系旁点「试跑」，也可直接切换只跑当前组、同组并行或指定组并行。预览用实际运动管线，在无场景的 XZ 平面对比源表和草稿轨迹，逐帧查看推进、暂停或结束。关系只说明组配置，不代表实战一定发生压制；样例参数不会写表，不模拟场景碰撞、寻路、跳跃高度或实战触发条件。保存不触发发布或热刷新。

从仓库根目录运行只读核对，先显式创建本次日志目录：

```powershell
$run = Join-Path (Get-Location) ('local/Logs/moba-config/' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force $run | Out-Null
python -X utf8 -B -m unittest discover -s LubanConfig/Moba -p 'test_*.py' *> (Join-Path $run 'python-tests.log')
if ($LASTEXITCODE -ne 0) { throw 'Python tests failed; see python-tests.log' }
python -X utf8 -B LubanConfig/Moba/export_pipeline.py --check-published *> (Join-Path $run 'published-check.log')
if ($LASTEXITCODE -ne 0) { throw 'Published artifacts differ or generation failed; see published-check.log' }
```

`--check-published` 仍会重新导表并清理/写入本地 staging，只有正式产物不写入。原生默认 staging 与其中的引用/发布报告固定在 `local/luban-export`，没有命令行自定义 STAGE 参数；本批为隔离报告，在忽略的临时调用器内只将 STAGE 指到 `local/Logs/` 的本次目录，其余执行原管线。这个核校方式不成为第二个正式入口，也未改生产工具默认路径。

`tools/annotate_workbooks.py` 会维护工作簿注释，不属于只读预检；影响分析工具先看 `tools/modifier_impact_report.py --help`，按实际输出参数把运行报告放在 `local/Logs/`。不要把写入型维护工具与测试一起无差别执行。

技能按钮旁的本地角色 Buff 状态由 `Production/Datas/J-状态效果栏表.xlsx` 配置。`IconResource` 填 Unity `Resources` 下的 Sprite 路径（不含扩展名）；留空时沿用 `ShortName`/`Name` 文字样式。`ShowCountdown` 在图标样式下显示剩余时长环，在文字样式下显示秒数。显示依赖 Buff 生命周期 Cue，因此 Buff 行应绑定已有的表现模板；只需 HUD 时可用 `Buff HUD status (no world VFX)` 模板，无需接入 3D 特效。技能按钮的冷却和禁用不影响这条状态栏。

## 导出规则扩展

生产入口是 `export_pipeline.py`；`export_moba_configs.ps1` 仅转发到该入口，不再读取 `MiniTemplate` 或写入旧的 `.generated` 目录。`Production/export_rules.json` 按顺序登记业务模块，通用调度器 `pipeline_rules.py` 只负责加载、分阶段执行和检查生成代码冲突。业务规则位于 `business/`，按角色、技能、Buff、投射物、召唤物、表现、场景、标签和修饰器拆分。

新增或替换业务规则时，在 `business/` 增加一个提供 `Rule` 类的模块，并在 `export_rules.json` 登记其导入名；需要先执行的规则写在该项的 `after` 列表。可实现 `normalize(table, row)`、`project(context)`、`transform(context)`、`validate(context)`、`generate(context)`、`references()` 和 `nested_relations()`。`project` 负责兼容运行时 DTO 的业务投影，`transform` 负责编译衍生表；`generate` 返回 `{C#文件名: 源码}`；`references` 返回 `(字段到目标表的映射, 必填字段集合)`，列表内关系用 `nested_relations` 返回 `ReferenceSpec`。生成文件和引用字段都只能有一个业务所有者，生成代码不能覆盖 Luban 原生代码。字段结构仍由 `Production/Defines` 和 Excel 管理。

导出会先核对注册表与 Luban JSON、`.bytes` 的表全集，再执行投影、标签规则编译、ABI 与跨来源引用校验。`local/luban-export/reference-report.json` 列出正向引用和按目标 ID 汇总的使用方；`publication-report.json` 记录 Excel/定义/规则清单及全部预期产物的 SHA-256 和本次差异。`tag-usage-report.json` 提供授予源、规则、门禁及 `tagImpact` 反向影响；`--impact-tag State.Stunned` 可按标签查看。标签运行时使用的 7 张标签表及 Buff、持续流程、技能二进制汇成 `luban/moba/tag_bundle_manifest.json`，Unity 与 Console 各发布一份，运行时逐表验证 SHA-256。`--check-published` 与 `--apply` 使用同一份发布清单；发布前检查 Unity/Console 的 Flow、Trigger 发布副本及状态机源与副本，逐文件写入失败时恢复已变更文件。Pipeline 和 Trigger 的 Unity 源资产仍需用各自的编辑器 `Check` 验证，Python 只校验已发布副本。

新规则应补独立测试，并运行上述测试与发布一致性检查。一次性迁移脚本和 `MiniTemplate` 不参与生产导出。

修饰器参数目录与跨领域扩展契约见 [MobaModifierAuthoring](../../Docs/MobaModifierAuthoring.md)。`J-效果表.xlsx` 的 `修饰参数` 子表是参数 ID、类型、操作和触发器可写权限的唯一编辑源；运行时键由导表生成。

状态机图已迁至 `moba.view.runtime/Configs/MobaStateMachineAuthoring/`，旧 `effect_plans` 已退出生产管线。角色 HFSM 和投射物状态机通过 **MOBA 状态机编辑器** 发布；触发器条件与动作通过 Trigger Authoring 发布。Excel 继续维护 Buff、持续流程、投射物等参数表；技能伤害由 Trigger Authoring 的动作参数配置。编辑与校验命令见 [MobaStateMachineAuthoring](../../Docs/MobaStateMachineAuthoring.md)。

`Production/Datas/*.xlsx` 是 MOBA 数值、资源和 ID 映射表的主数据源，包括模型、技能按钮表现、特效资源及特效表现模板。技能编排由 `SkillFlowCO.asset` 和 ActionEditor 创作；触发器效果由 Trigger Authoring 模块创作；角色 HFSM 与投射物状态机由 MOBA 状态机编辑器创作。各自使用专用导出器发布，详见 [MobaSkillPipeline](../../Docs/MobaSkillPipeline.md)、[MobaTriggerAuthoring](../../Docs/MobaTriggerAuthoring.md) 和 [MobaStateMachineAuthoring](../../Docs/MobaStateMachineAuthoring.md)。Unity package 下的 `Resources/moba`、`Resources/vfx`、`Resources/ability`、`Resources/luban`，以及 Console 配置都由对应导出管线发布，不应直接编辑。

`J-标签状态表现表.xlsx` 中的 `TagHudPresentations` 是标签表现的唯一生产源。`ChannelMask` 使用 `1=HudStatus`、`2=HeadText`、`4=Vfx`；一个 Tag 可同时开启多个通道。它以游戏性状态事实 Tag 为键，不为单个英雄重复配置；启用 VFX 通道时必须填写已发布的 `VfxId`。

`Unity/Packages/com.abilitykit.demo.moba.view.runtime/Configs/Moba/Excel/` 中的旧 Excel 副本不参与当前 Luban 导表；正式主源仍是本目录下的 `Production/Datas/`。Unity `Assets` 下没有 Luban 生产表副本。

## 强类型字段

### 头顶血条与多资源面板

`Production/Datas/J-头顶指示器表.xlsx` 是唯一配置源：`indicator_definitions` 定义只读来源与有限转换，`overhead_layouts` 定义连续条、分段格和数字的行布局，`actor_overhead_bindings` 将内容绑定到布局。七英雄均有生命/蓝量/护盾；烬额外显示普攻或 R 弹药，安妮显示被动四格，维迦显示成长层数。后三类计数默认仅本地角色可见。护盾继续读取独立 ShieldState，不在工作簿创建第二份护盾状态。

后续适配英雄时，先复用 Resource、ActorCounter、有效 HFSM 参数、BuffStack/BuffPresent 来源，声明明确的上限、缺失策略和整数映射，再配置布局与内容绑定。缺失资源不能视为满值；数字可以不显示上限。分段必须有显式整数映射，共槽两行必须以同一 Buff 的相反存在条件互斥。发布器校验资源、Buff、正式 Trigger Counter 和绑定角色的 HFSM 参数，不支持任意脚本或英雄身份分支。超出现有来源/转换的机制仍需先按 MOBA 治理规范确认。

发布沿用 `export_pipeline.py --apply`，随后执行 `--check-published`；不要直接改 Unity/Console 的 JSON、bytes 或生成 C#。对应测试在 `tests/test_overhead.py`、`SevenHeroAlignmentRuntimeTests.Overhead.cs` 和 Unity `MobaOverheadHudTests`。

正式面板结构由 Unity 菜单 `AbilityKit/MOBA/Build Overhead HUD Prefab` 生成，批处理唯一入口为 `AbilityKit.Demo.Moba.Editor.MobaOverheadPrefabBuilder.Build`。该包内工具消费运行时强类型槽位，写入 `com.abilitykit.demo.moba.view.runtime/Resources/ui/battle/hud_overhead.prefab`；只在槽位结构变化时重建，普通数值/布局配置无需重建。批处理日志与测试结果显式输出到 `local/Logs/`。架构和当前验证范围见[头顶当前状态与多资源面板](../../Docs/design/09-ImplementationExamples/MOBA/04-SnapshotPresentationPrediction.md#18-头顶当前状态与多资源面板2026-11-24)。

`J-效果表.xlsx` 的 `修饰器定义` 子 sheet 是 Buff、持续流程修饰器引用的主源。Buff/持续流程通过有序 `ModifierIds` 引用修饰器，并通过 `TagIds` 引用 `J-标签表.xlsx` 中的标签字典。标签规则组、逐行规则节点、持续模板以及结果 flag 映射统一由 `J-标签表.xlsx` 管理，导出二进制、JSON 和结果枚举；详见 [MobaTagAuthoring](../../Docs/MobaTagAuthoring.md)。持续模板 ID 保留，日常只编辑工作簿。

无战斗消费路径的普通 `标签模板`、`演示物品` 和 `旧属性模板` 已退出生产导表；`Ability节点` 中由 Trigger Authoring 接管的旧触发器分文件行也已清除。非触发器 Ability 文档仍由 `Ability节点` 发布。

`效果`、`旧Buff`、`持续效果` 子 sheet 已因无战斗消费路径退出生产导表。旧 `effects` 的伤害数值不会影响技能；伤害动作参数在 Trigger Authoring 中维护。

角色的 `SkillIds`、`PassiveSkillIds` 只在 `J-角色表.xlsx` 的 `角色` 子 sheet 编辑。属性模板只保存数值和普通攻击 ID；导出器从角色表补齐旧 DTO 需要的 `ActiveSkills`、`PassiveSkills`。修饰器定义允许多个 Buff 共用同一个 ID，修改共用定义会影响所有引用它的 Buff。标签定义的 `Namespace` 为 `GameplayState`（`State.*` 和 `Debuff.*`）或 `SkillSelection`（按需配置的 AI 选技分类）；技能表的 `Tags` 默认留空，有筛选需求时才引用 `SkillSelection`。召唤物和玩法表的旧 `Tags` 列也必须留空。标签的 ID 分段、点分层级、预置目录及退休 ID 见 [MobaTagAuthoring](../../Docs/MobaTagAuthoring.md)。`migrations/refine_config_ownership.py`、`migrations/normalize_tag_definitions.py` 和 `migrations/plan_tag_catalog.py` 记录一次性整理，日常改表无需运行。

`J-角色表.xlsx` 的 `属性类型` 子 sheet 按属性逐行定义 `Id/Key/Name/ValueKind/DefaultValue`，ID 与 `BattleAttributeType` 的 1–23 号对应。`ValueKind` 使用 `Flat` 或 `Percent` 枚举；它表示属性值的类型，尚未改变运行时修饰器叠加和公式计算。原表中“战士/法师”两行是横向属性预设，不是属性类型定义；英雄的具体数值继续由 `属性模板` 子 sheet 编辑。属性类型表同时发布到 Luban 与旧 `moba/attr_types.json` 加载路径。新增属性时先扩展运行时枚举和属性定义，再扩展模板与计算规则。`migrations/migrate_attribute_types.py` 是一次性迁移脚本，日常无需运行。

`属性模板` 同时定义 1 级基础值和各属性每级成长值（`*Growth`）。英雄出生属性使用 `基础值 + 每级成长值 × (Level - 1)`，等级来自进入战斗的 `MobaPlayerLoadout.Level`；HP、Mana 的当前值和最大值使用同一等级计算结果初始化。成长字段为 0 时保持旧行为，适合逐英雄渐进填数。百分比属性的 Growth 单位沿用对应属性的现有配置单位。当前成长是出生时计算，不包含对局中的升级事件。

### 固定量资源自动回复

`J-资源自动回复表.xlsx` 的「回复规则」子表发布 `resource_regeneration_rules`：`ResourceType` 显式绑定非 HP 资源，`FlatPerSecondAttribute` 引用每秒固定点数属性；每个资源只能有一条规则。首批唯一规则为 Mana(2) → `MANA_REGEN_PER_SECOND`(24)。回复量仍配置在 `J-角色表.xlsx` 的属性模板，字段为 float `ManaRegenPerSecond` / `ManaRegenPerSecondGrowth`，出生等级按基础值加成长计算。公开资料的每 5 秒回复量应先除以 5，保留小数；旧 `PerSecondManaR` / `PerSecondBloodR` 回复率字段不承担这项固定量语义。

世界 Execute 阶段在技能决策前执行一次 `min(Max, Current + max(0, EffectiveRate) × DeltaTime)`；动态 Max 读取实时有效属性，无 MaxAttribute 时只使用明确固定上限。死亡、未进入对局、世界暂停或缺资源时不回复，也不补时；移动、施法和引导照常回复。回复通过唯一 ResourceContainer 写入并刷新属性上下文，不走治疗事件。生命回复、百分比回复与脱战延迟不在本批。

后续 Energy/Rage 可由同一表绑定已有正式 Flat/Point 属性，无需按英雄增加执行分支；新速率属性仍须完整配置属性定义、模板/来源与初始化。没有规则不会自动回复，也不会创建资源。发布门禁拒绝 HP/None、未知或重复资源、当前值/上限作为速率、非固定点数属性以及非有限/负基础值或成长。使用现有 `export_pipeline.py --apply` 发布，再以 `--check-published` 核对两端产物。

技能等级表的 `ParamNames` 和各等级 `Params` 按同一列序配对。技能 Trigger Action 的数值引用可使用 `payload:skill.param.<名称>`（例如 `payload:skill.param.damage`）；运行时按本次技能等级读取参数，未定义的名称或该行缺少对应值时解析失败，不会静默回退到其他等级。参数名跨技能复用时应保持同一数值语义。

导出时会检查角色、技能、等级、Buff、持续流程、投射物、区域、召唤、特效、运动组、战斗开局与 Pipeline/Trigger Authoring 产物的 ID 引用。`emitters.TemplateId` 引用特效表现模板。


`Production/Defines/strong_types.xml` 定义了战斗配置的 Luban bean 和 enum。技能等级、Buff/持续流程修饰器、组件操作、目标查询、地图和战斗开局的嵌套对象已在生产表中展开；技能类型、技能按钮瞄准、投射物命中策略和标签行为门禁等有限整数列也使用 enum。`complex_columns.json` 只登记仍按 JSON 文本解析的历史图结构与触发器迁移字段。枚举在 Excel 中填写名称，Luban 输出原有数值；标签行为门禁直接使用 Luban 生成的 `MobaTagBehaviorGate`，工作簿不再重复维护枚举名称。

bean 的 `*字段名` 是列表：第一、二行的字段名与类型横跨成员列并合并，第三行填写成员名，一项占一行，同一主表记录的 ID 只在第一行填写。例如技能等级的 `CooldownMs`、`Cost`、`Params` 各有独立列。目标查询规则与评分器的可选成员留空即可，导出时不会生成该键。地图向量采用 `X,Y,Z` 的 Luban `MapVector3` 值。地图碰撞形状、投射物响应及战斗开局模式在 Excel 中用 enum 名称填写；发布边界会转换回现有 JSON 字符串。地图 `ObjectType` 是可扩展分类，仍使用字符串。

伤害与击退共用的目标查询可以在 `Rules.Kind` 配置 `RequireCombatHealth`，在排序及数量限制前排除投射物等不承载战斗血量的对象。它不改变阵营、存活、无敌或控制免疫规则；应有血量的单位或召唤物缺少必要组件时仍会报错。

`migrations/migrate_strong_types.py` 记录这次一次性迁移步骤，日常改表无需运行。调整 bean/enum 定义时，先用 `python LubanConfig/Moba/export_pipeline.py --check-baseline` 对照运行时 JSON，再发布并检查二进制加载；不要编辑生成的 C# 或发布副本。

## 日常流程

### 发布前审阅（只读）

在 Unity 打开「Tools → AbilityKit → 示例 → MOBA → 预检内容发布…」，或执行 `python -X utf8 LubanConfig/Moba/export_pipeline.py --preview-publication`。报告和独立暂存目录位于 `local/Logs/moba-publication-preview/`。报告以当前磁盘产物为基线，列出 JSON 字段差异、Unity/Console 待变更产物、引用能定位到的英雄/技能及建议门禁。代码和二进制只显示文件及哈希。预检也检查已发布的 Flow、Trigger 和状态机副本，不预览尚未发布的编辑器草稿；预检通过不代表门禁已运行，不会写正式产物，也不替代下文的发布顺序。

### Projectile hit subtype filter

`J-投射物表.xlsx` 的「投射物」子表可选字段 `HitUnitSubType` 控制投射物对单位子类型的命中筛选。缺省值 `0` 表示不限制，正数按 `UnitSubType` 精确匹配；未匹配单位由既有碰撞响应返回 `Ignore` 并继续飞行，未注册为单位的静态世界碰撞仍然 `Block`。该字段属于投射物配置与其运行时快照，不在英雄代码或 Trigger 中做身份判断。日常调整直接修改已有生产表字段，不复跑历史加列脚本；Riot 未给出配置数值时，可先用可编辑占位值。

1. 编辑 `Production/Datas/` 中对应的 `J-`、`M-` 或 `T-` 工作簿及其中文子 sheet。前两行是 Luban 字段名和类型，数据从第四行开始；不要改动字段名、类型和 `__tables__.xlsx` 中的英文输出名。
2. 先发布 ActionEditor、Pipeline、Trigger Authoring；状态机有改动时先发布状态机。运行各编辑器的 `Check`，其中触发器使用 `TriggerAuthoringMobaMigration.CheckRuntimeBatch`。
3. 运行 `python LubanConfig/Moba/export_pipeline.py` 验证表、ID、跨表引用和 Ability JSON 节点，并审阅 `local/luban-export/` 下的引用与发布报告。
4. 运行 `python LubanConfig/Moba/export_pipeline.py --apply` 发布 JSON、`.bytes` 和 C# 类型到 Unity 与 Console。
5. 运行 `python LubanConfig/Moba/export_pipeline.py --check-published` 检查发布结果。
6. 运行相关 .NET 配置/冒烟测试；正式发布前再运行已有完整内容与 Unity gate。下面是局部过滤复验，不代替完整 gate。

```powershell
# 沿用上文已创建的 $run；失败后先检查日志，不继续下一步发布。
dotnet test src/AbilityKit.Demo.Moba.Tests/AbilityKit.Demo.Moba.Tests.csproj --filter 'FullyQualifiedName~BattleScenarioRealSkillTests.Luban_six_heroes_spawn_and_cast_first_skill|FullyQualifiedName~MobaLubanConfigPipelineTests' --logger 'trx;LogFileName=moba-config.trx' --results-directory (Join-Path $run 'test-results') *> (Join-Path $run 'dotnet-config.log')
if ($LASTEXITCODE -ne 0) { throw 'MOBA config tests failed; see dotnet-config.log' }
powershell -ExecutionPolicy Bypass -File tools/run-unity-editmode-tests.ps1 -TestAssembly AbilityKit.Game.UnitTests -TestFilter MobaProductionConfigReferenceValidationTests -ResultsPath (Join-Path $run 'unity-config.xml') *> (Join-Path $run 'unity-runner.log')
if ($LASTEXITCODE -ne 0) { throw 'Unity config tests failed; see unity-runner.log' }
```

Unity 包装脚本的 Editor 日志仍固定为 `local/Logs/unity-editmode-run.log`，运行后应随本次结果保留，不并行调用同一固定日志入口；上例显式指定了结果 XML 和 runner 输出。本批未运行上面的 MOBA/Unity 命令，不能把它们的存在记为通过。

`--check-baseline` 只用于一次性迁移验收。它逐项比较 Excel 重建的非触发器资源与原始 JSON。`ability_trigger_plans.json` 由 Trigger Authoring 发布，Luban 不再覆盖它。当前检出未发现 `.github/workflows`，本批只确认 gate 配置和实际本地结果，不沿用旧文对 `moba-luban-config` PR/push job 的持续执行声明；其他 CI 接线需以对应配置与 artifact 另验。

### 发布模式与失败责任

无参数验证不会写正式产物，也不执行 `--check-published` / `--apply` 才进入的全部编辑器副本检查。`--check-published` 会重新生成并校验现有发布，**不会帮助修复差异**。`--apply` 验证后写入两端资源与生成代码；`--apply-prerequisites` 即使不带 `--apply` 也会写入前置表和代码，并跳过部分完整跨来源检查，只适用于解决编辑器作者化依赖顺序，不能作为完整发布验收。

PowerShell 包装器的 `-Apply` 与 `-CheckPublished` 互斥；Python 本身未为所有组合建互斥组，不应依赖不明组合的执行顺序。两者遇到原生失败会阻断；PublicationPlan 检查目标范围和重复 owner，并在写入异常时尝试恢复已变更文件。恢复可能失败，且多个目标文件并非同时可见；没有并发运行锁，也不自动清除计划外的历史产物。停在首个失败处查日志，不通过直接改 Resources/Console 或再次 Apply 掩盖原因。

## 表与加载

`Production/luban.conf` 指定 `dataDir: "Datas"`，并通过 `Datas/__tables__.xlsx` 登记生产表；这里是当前唯一生效的 Luban Excel 目录。登记表按逻辑和表现职责分组到下列工作簿，表定义中的 `input` 使用 `子sheet名@工作簿名.xlsx`。中文工作簿名和子 sheet 名只用于编辑定位，英文表名、字段名以及导出的 JSON、`.bytes` 和 C# 类型保持不变。

业务工作簿采用「大写字母-中文表名.xlsx」，沿用 `J-`（战斗业务）、`M-`（模型与动作）、`T-`（特效）的现有分组。改名时同步更新 `__tables__.xlsx` 中的 `input` 与直接读取工作簿的编辑器、导出脚本；Luban 的 `__tables__.xlsx`、`__beans__.xlsx`、`__enums__.xlsx` 注册文件不采用业务命名。

技能等级参数由 `Production/Datas/J-技能等级参数表.xlsx` 逐行维护：`Id` 是行 ID，`SkillId` 和 `Level` 定位技能等级，`ParamIndex` 从 0 连续编号，`ParamName` 在同一技能内固定对应参数序号，`Value` 是该等级的数值。导出前会检查行 ID、复合键、参数序号、命名和等级完整性，并将数据写入临时 `authoring-input` 下 `J-技能表.xlsx` 的旧嵌套 `技能等级` sheet，再按原 Luban DTO 契约生成资源。生产工作簿中的嵌套 sheet 仅保留技能等级元数据（如冷却和消耗）以及导出兼容结构，不再作为技能参数值的编辑入口；无参数技能可不在明细表中出现。

| 工作簿 | 内容 |
|---|---|
| `J-角色表.xlsx` | 角色、属性、AI、逻辑状态机 |
| `M-模型表.xlsx` | 模型资源、角色动画动作 |
| `M-模型动作表.xlsx` | 模型内稳定动作名、Animator State、素材帧数和帧率；行 ID 为 `ModelId × 100 + 01–99` |
| `J-技能表.xlsx` | 主动/被动技能、等级、目标查询 |
| `J-技能等级参数表.xlsx` | 按技能等级配置的参数明细 |
| `J-英雄等级技能成长参数表.xlsx` | 按英雄等级配置的技能成长参数 |
| `J-技能表现表.xlsx` | 技能按钮和瞄准表现；主动技能的特效时序仍由 ActionEditor 编辑 |
| `T-特效表.xlsx` | 特效资源路径与时长、特效表现模板中的挂点、跟随、偏移、缩放和颜色 |
| `J-效果表.xlsx` | Buff、持续流程、运动、组件、修饰器定义 |
| `J-状态效果栏表.xlsx` | 本地角色状态效果栏模板 |
| `J-标签表.xlsx` | 标签定义、规则组/节点、持续模板、结果标志与映射 |
| `J-投射物表.xlsx` | 投射发射器、投射物、区域、发射器 |
| `J-召唤物表.xlsx` | 召唤物、召唤属性继承、召唤动作模板 |
| `J-战斗场景表.xlsx` | 地图、开局、玩法 |
| `J-资源节点表.xlsx` | 仍需发布的非触发器 Ability 文档节点 |
| `J-头顶指示器表.xlsx` | 头顶指示器定义、布局、Actor 内容绑定 |
| `J-资源自动回复表.xlsx` | 非 HP 资源到固定量回复属性的显式规则 |

新增表时，在对应工作簿新增子 sheet，并在 `__tables__.xlsx` 登记其 `input`；字段名和输出名仍按现有运行时契约命名。`repartition_workbooks.py` 记录了本次分组迁移，日常编辑无需运行。未登记的旧 `skill_flows.xlsx` 已移到 `Production/Archive/`，仅供迁移留档。

`J-战斗场景表.xlsx` 的「副本」子表是战斗副本的权威定义：把玩法、战斗流程 Profile、场景装配、玩法处理器、胜负规则和所需 Feature 端口组收成单条配置，新增副本不需要改 C# 代码。地图属于玩法资源，由「玩法」子表的 `MapId` 绑定并引用 `battle_maps`；副本通过 `GameplayId` 间接选择地图。导表器检查这些表引用，启动阶段还会验证 create-world 请求的 `MapId` 与 Gameplay 绑定一致。`FlowProfileId` 引用的 `battle_flow_profiles.json` 归 Flow 编辑流程管有，不在 Excel 层校验，改由运行时的副本入场校验负责。规则见 `business/gameplays.py` 和 `business/dungeons.py`，设计背景见 `Docs/MobaViewRuntime副本机制与扩展优先级.md`。

`T-特效表.xlsx` 的 `特效资源` 子 sheet 是 `vfx` 的主源，发布时生成两端的 Luban JSON、`.bytes` 和 Unity 使用的 `Resources/vfx/vfx.json`。`特效表现模板` 子 sheet 保存复用特效的挂点、跟随与外观参数；其 `AssetId` 引用特效资源 ID。特效配置随上文的 MOBA 生产管线发布；旧 `VfxTable.asset` 不是生产发布输入，旧 Unity 特效导出菜单已退役。发布后可用 `Tools/AbilityKit/Demos/Moba/Vfx/Inspect Published Templates` 只读检查，不通过该窗口回写或发布。

`MobaLubanConfigGroups.Create(loader, new[] { "characters" })` 可以只将 `characters` 切换到二进制，其余表默认读取同次导出的 Luban JSON；完整生产加载让其他运行时表（包括持续标签模板）走 Luban `.bytes`，`skill_flows` 固定读取 Pipeline 发布的 `moba/skill_flows.json`。显式传入 `useLubanJsonForRemaining: false` 才使用旧 JSON 路径，该路径保留迁移基线，不能作为当前 Excel 修改后的生产数据来源。标签规则和结果映射从二进制编译，标签变化后重算缓存结果位；不会为普通标记标签生成代码枚举。脑配置优先读取二进制，在没有二进制的自定义资源环境下保留 JSON 兼容。

其余 9 份 MOBA JSON 已各自升为 Luban 表。对象根、数组根和迁移时添加的 `RowId` 由 `table_roots.json` 记录，发布时还原原始 JSON 形状，保持现有消费者可用。这些表同时生成 Luban JSON、`.bytes` 和 C# 类型。

`J-资源节点表.xlsx` 的 `Ability节点` 子 sheet 仍保存 96 份迁移时的 Ability JSON 节点，其中 87 份旧 `ability/triggers` 文件只作历史基线；Luban 不再发布它们。其余 Ability 文档仍按 `Path` 和 RFC 6901 `Pointer` 重建。运行时触发器从 Trigger Authoring 项目发布的 `ability/ability_trigger_plans.json` 加载，Unity 和 Console 均不加载旧分文件目录。

`resource_documents.xlsx` 已归档到 `local/moba-config-migration/`，不参与导出。通用 SO/JSON 导出命令不再是发布入口；英雄向导只创建草稿 SO。Console 正式入口读取 `Configs/luban`，其中 Flow 从 Pipeline 发布的 `Configs/moba/skill_flows.json` 读取。
