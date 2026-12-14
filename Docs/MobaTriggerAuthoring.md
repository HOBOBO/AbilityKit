# MOBA 触发器编辑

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

### MOBA 项目事件目录

项目内新增或查找 Trigger 事件，统一看 [`MobaTriggerEventCatalog`](../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Systems/Eventing/MobaTriggerEventCatalog.cs)。事件名仍由生产者所在领域定义，目录引用常量，不重写名称或稳定 ID。

| 类型 | 登记规则 |
| --- | --- |
| 固定事件 | 先确认实际发布点和载荷。沿用前缀绑定的固定事件加入 `PrefixBoundEvents`；需要独立载荷绑定的事件用 `MobaTriggerEvent` 精确声明，例如 `unit.die` 和 `unit.hero.takedown`。不要为了列进目录，把已有前缀绑定改成精确映射。 |
| 动态事件族 | 记录命名方式、生产者和载荷绑定，不枚举运行时实例。例如 Buff 生产者按 EffectId 派生 `buff.apply.<effectId>`、`buff.remove.<effectId>`；召唤物生产者通过 `MobaSummonTriggering.Events` 派生 `summon.{spawn,despawn,die}.owner.<rootOwnerActorId>`。 |
| 兼容项 | 非发布兼容名称不当作正式事件推荐。例如 `area.stay` 只是阶段路由兼容项；保留 `on_buff_added` 既有载荷映射不代表当前 Buff 发布器会发出它。 |
| 包外扩展 | 扩展包在自己的模块内定义名称、生产者及载荷，建议使用独立前缀；由项目装配显式调用 `RegisterExact` / `RegisterPrefix`，或显式启用对应程序集发现。仅在包外加属性不保证进入正式运行时的生成清单。 |

运行时仍从 `MobaTriggerEvent` 声明生成映射，精确优先、最长前缀兜底。匹配到前缀只说明能选择载荷类型，不证明该事件有生产者。`PrefixBoundEvents` 供项目盘点和回归用，不改变编辑器目录资产、配置校验、订阅通道或触发顺序。其他总线的内部通知不纳入此目录。

### 热路径使用与验收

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
- **下一步**：拆测 `give_damage` 的 Schema 解析和参数引用求值，分别定位剩余分配；暂不调整回退语义、溯源或持续行为投影。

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
