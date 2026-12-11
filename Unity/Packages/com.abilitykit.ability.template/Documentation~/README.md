# 平面战斗模板使用指南

> 文档类型：使用指南  
> 适用范围：`0.1.0-preview.1`；核校状态：部分核校（.NET 10；Unity 2022.3.62f1 Windows x64 IL2CPP 隔离场景，未覆盖发布安装）  
> 事实基线：2026-12-08

## 最短接入

Unity 工程需要先提供 [模板依赖](../package.json) 及其传递依赖。隔离工程使用本地 AbilityKit 包，并显式提供 Svelto 所用的 Unity Burst、Collections 等依赖。依赖解析成功后，在 Package Manager 的 **AbilityKit Ability Template → Samples** 选择一个样例并导入，在空场景中创建 GameObject 并添加对应组件。不需要 MOBA 工程、角色资源、表现组件或网络服务。

- **Squad Encounter Quickstart**：添加 `SquadEncounterQuickstartBehaviour` 后进入 Play Mode。[纯 C# 用例](../Samples~/SquadEncounterQuickstart/SquadEncounterQuickstart.cs)从三种单位定义生成四个角色，执行三步；查看 Console 中 `SquadEncounter` 的逐步伤害、治疗和最终状态。默认守卫在第 3 步死亡，两名同配置侦察员分别剩余 0 和 1 点资源。守卫的护甲可作为内容参数修改，不必改战斗运行时。
- **Area Buff Quickstart**：添加 `AreaBuffQuickstartBehaviour` 后进入 Play Mode，组件同步运行八个逻辑步，在 Console 输出八行 `AbilityTemplateQuickstart`。

[共享用例](../Samples~/AreaBuffQuickstart/AreaBuffQuickstart.cs)是纯 C#，可将该文件编入引用模板程序集的 .NET 宿主，从同一程序集调用 `AreaBuffQuickstart.Run`，传入 `Console.WriteLine` 或自己的日志输出。第 1 步目标走入弹道并被命中，扣 15 HP 并生成区域；第 2 步走出区域，第 3 步走回并被区域脉冲减防。移动提交前直击因超出射程被拒绝，下一步则可受理。第 4 步直击扣 21 HP 后目标自疗 10 HP；第 5 步资源不足拒绝再次自疗；第 6 步弹体仍扣 21 HP；第 8 步到期撤销减防，再由直击扣 15 HP 并击杀。任一步结果异常时示例抛出异常，并释放所创建的世界。

下例不依赖任何 Demo。项目可从现有内容入口读取配置，转换成 `ProjectileSkill` 值列表；本预览不自带文件格式或编辑器。

```csharp
using System;
using AbilityKit.Ability.Template;

var definition = new BattleWorldDefinition(ticksPerSecond: 10, projectileSkills: new[]
{
    new ProjectileSkill(id: 7, speed: 80, lifetimeTicks: 5, cooldownTicks: 3, damage: 25)
});
using var world = definition.CreateWorld();
var caster = world.SpawnActor(1, new BattlePoint(0, 0), 0.5f, 100, new[] { 7 });
var target = world.SpawnActor(2, new BattlePoint(4, 0), 0.5f, 100, Array.Empty<int>());
if (world.TryCast(caster, 7, new BattlePoint(1, 0)) != CastResult.Accepted)
    throw new InvalidOperationException("Cast rejected.");

world.Step();
var hit = world.GetHit(0);
Console.WriteLine($"{hit.TargetId == target}: {hit.Damage} damage, {hit.RemainingHealth} HP");
// True: 25 damage, 75 HP
```

## 装配与所有权

- `BattleWorldDefinition` 是可复用的战斗内容入口。项目在加载配置时创建它，预先校验技能主键和区域引用；输入序列只枚举和复制一次。按房间或对局调用 `CreateWorld()`，每次得到独立的实体、属性、冷却、待提交攻击和效果状态。仅使用一种技能时无需为另一种传空数组。
- 宿主负责选择定义、配置本场目标筛选、创建初始单位、提交指令以及释放世界。`BattleEffectCatalog` 引用的扩展必须无状态；不要把本场业务状态保存在可复用定义的扩展对象中。
- 原有 `BattleWorld` 构造重载仍可使用。单次接入可沿用构造重载，多场复用优先用定义。公开入口不会暴露 Svelto 组件或内部服务。

### 单位定义与生成

项目读取内容后，把碰撞半径、`BattleActorVitals` 和初始技能 ID 装入 `BattleActorDefinition`，再传给 `BattleWorldDefinition` 的 `actorDefinitions` 参数。单位定义 ID 必须是正整数，在单位目录内唯一，与技能 ID 和运行时角色 ID 是不同的主键空间。建局前拒绝重复单位、无效数值和错误的技能引用；单位无技能时可省略技能列表。配置传入后不会被调用方修改原集合所影响。

```csharp
var definition = new BattleWorldDefinition(ticksPerSecond: 10, directHitSkills: new[]
{
    new DirectHitSkill(id: 8, range: 4, cooldownTicks: 2, damage: 12, resourceCost: 1)
}, actorDefinitions: new[]
{
    new BattleActorDefinition(id: 1, radius: 0.5f,
        vitals: new BattleActorVitals(maxHealth: 20, initialHealth: 20, castResource: 2, armor: 3),
        skillIds: new[] { 8 })
});

using var world = definition.CreateWorld();
var lead = world.SpawnActor(actorDefinitionId: 1, team: 1, position: new BattlePoint(0, 0));
var rival = world.SpawnActor(actorDefinitionId: 1, team: 2, position: new BattlePoint(2, 0));
```

阵营和位置由宿主在每次生成时提供；未知定义或非有限坐标会拒绝本次生成，不分配角色 ID。相同定义可生成任意多个实例，每次从配置的生命、资源和护甲开始，分别持有移动指令和冷却。已有逐字段 `SpawnActor` 保留，用于临时或动态装配，并走相同的实体创建流程。

## 状态与顺序

- 宿主在单一线程调用世界。`Step()` 恰好推进一步，调度实际时间由宿主负责。角色 ID 仅在当前世界有效；死亡角色保留可查询状态，直到宿主显式移除。
- 世界持有各角色已装备技能的副本。接受施法立即记录冷却，并捕获起点、方向、来源和弹体数值。瞄准点表示方向，不是距离上限。弹体不跟随来源移动，来源死亡或移除后仍可结算。
- 点弹体沿每步线段探测圆形角色，默认排除自己、同阵营和已死亡角色；取沿线第一个接触，等距用较小角色 ID。所有探测使用本次伤害提交前的状态；随后按发射顺序提交。若同一步中的较早命中已杀死目标，后续弹体仍被消耗，不改选目标，不发伤害结果。
- `HitCount` / `GetHit()` 只表示最近完成的一步；需要保留时复制结果值。失败的步不会承诺状态回滚，宿主应释放该世界。

## 固定步移动

用 `new BattleActorVitals(maxHealth: 100, initialHealth: 100, castResource: 0, armor: 0, moveSpeed: 6)` 创建可移动单位。速度单位为世界距离每秒，必须为有限非负值；旧构造与未配置移动速度的单位保持静止。

- `TryMoveActor(actorId, destination)` 设置直线目的地，不立即修改位置；下一次 `Step()` 推进 `moveSpeed / ticksPerSecond`，到达时贴合目的地并自动停止。重复提交相同目的地不会重置行程；更换目的地从最近提交的位置重新出发。
- 目的地必须为有限坐标，单位须存活且具有正速度。拒绝不替换原指令。对可移动单位提交其当前位置会停止移动；也可用 `TryStopActor` 取消活动指令。取消、死亡和移除都会清除活动指令。
- 固定步先撤销到期 Buff，再移动角色，然后探测弹体、提交伤害和治疗，最后处理区域脉冲。位置只写入角色组件；`TryGetActor`、弹体和区域从该组件获取位置。直击和直疗在受理时按当时已提交的位置判定射程，不因后续移动重新检查；弹体在受理时捕获发射起点，探测使用当步移动后的位置，不对目标的移动轨迹做扫掠。
- 移动阶段仅遍历活动指令。跨网格单元或进出溢出集合时使空间索引失效，后续符合索引条件的查询按需重建；同格移动及仍属于溢出集合的移动复用候选结构，几何判定始终使用当前坐标。创建和移除仍会使索引失效。不提供寻路、单位阻挡、避障、位移表现或加减速。

## 直击技能

创建 `BattleWorldDefinition` 时传入 `directHitSkills: new[] { new DirectHitSkill(id: 8, range: 4, cooldownTicks: 2, damage: 25) }`，并让施法者装备技能 `8`。如果只使用直击，可省略 `projectileSkills`。两类技能之间不允许主键重复。

- `TryCastDirectHit(casterId, 8, targetId)` 按显式角色 ID 选目标，距离以两个中心为准，包含射程边界；不经过弹道、不受其他单位遮挡。默认拒绝自己、同阵营、死亡或不存在的目标；可以安装 `IBattleTargetFilter` 替换默认阵营筛选。
- 只有受理才开始冷却。直击不立即扣血，也不生成弹体或区域；下一步在弹体结算后按受理顺序提交。若目标已死亡或移除，不改选目标，不返还冷却；已受理直击不因来源死亡或移除而取消。两种命中统一通过 `HitCount` / `GetHit()` 读取，以 `SkillId` 区分。
- 直击目标筛选发生在受理时，提交时只检查目标是否仍存在且存活。筛选回调不得重入世界；受理期间回调异常会传播，不入队或消耗冷却。

## 命中生成区域与周期 Buff

在最短接入样例中，使用以下内容替换世界创建代码，角色创建和施法保持不变。半径检测以角色中心为准，命中在第 1 步产生区域，第 3 步首次施加状态 `12`，第 5 步最后一次脉冲后移除区域。若没有其他区域刷新，第 8 步移除目标上的状态。

```csharp
var effects = new BattleEffectCatalog(new[]
{
    new BattleAreaDefinition(id: 9, radius: 1, lifetimeTicks: 4, pulseIntervalTicks: 2,
        buffId: 12, buffDurationTicks: 3)
});
using var world = new BattleWorld(ticksPerSecond: 10, skills: new[]
{
    new ProjectileSkill(id: 7, speed: 80, lifetimeTicks: 5, cooldownTicks: 3, damage: 25, onHitAreaId: 9)
}, targetFilter: null, effects: effects);
```

- 配置了区域的弹体只有成功提交伤害后才在接触点生成区域，致死命中也适用；未命中和同帧过杀不生成区域。区域按创建顺序推进，首次脉冲在完整间隔后；如果末步恰好是脉冲步，先执行再销毁。区域采样发生在当步伤害和治疗提交之后。
- 未声明 `BattleBuffDefinition` 的标记仍只记录状态。用 `TryGetBuff(targetId, buffId, sourceId, out expiresAtTick)` 查询；同一目标、Buff 键、来源的重复施加不叠层，只延长到期，不同来源独立。目标死亡或移除即清理；来源移除不取消已生成区域或目标上的状态。
- 区域默认沿用世界的阵营筛选。项目可向 `BattleEffectCatalog` 按正整数键显式传入外部程序集的 `IBattleAreaPulseEffect`，由区域的 `pulseEffectId` 引用。此入口仅允许用只读脉冲信息调整当前标记的时长或返回零跳过，不能直接写世界，也不是通用效果脚本接口；异常和负时长使世界失败。缺少区域或效果引用时在创建阶段报错。

## 护甲与伤害

- `SpawnActor(..., armor: 10)` 为单位设置基础护甲。旧重载等价于基础护甲为零。`TryGetActorArmor` 只读取活单位的有效护甲；死亡单位仍能通过 `TryGetActor` 读到零生命快照。
- `BattleEffectCatalog` 的 `buffs` 参数可配置 `new BattleBuffDefinition(12, armorDelta: -6)`：它给引用 Buff 键 `12` 的所有区域绑定同一护甲修正。不同来源各保留自己的修正并独立到期；同源刷新只续时，不添加第二份修正。
- 每步先撤销到期 Buff，按弹体伤害、直击伤害、治疗的顺序提交，最后推进区域脉冲。脉冲新施加的修正不会追溯影响当步已经结算的伤害。当前护甲为 `max(0, 基础护甲 + 生效修正)`；弹体和直击共用伤害提交逻辑，在命中时读取当前护甲，实际扣血为 `clamp(基础伤害 - floor(有效护甲), 1, 剩余生命)`。护甲求值沿用属性包的单精度数值。该公式是模板默认规则，不等同于 MOBA 的伤害公式。
- 模板复用 `Attributes` 与 `Modifiers`，注册表与项目默认表隔离；角色属性实例按世界持有，零基础护甲且不受属性修正的单位无需创建属性实例。当前仅公开护甲接入，不开放任意属性或公式注册。

## 施法资源与治疗

把 `new DirectHealSkill(id: 11, range: 4, cooldownTicks: 2, healing: 10, resourceCost: 3)` 放入 `BattleWorldDefinition` 的 `directHealSkills` 目录。创建角色时通过 `new BattleActorVitals(maxHealth: 72, initialHealth: 62, castResource: 5)` 指定初始数值，并在技能列表装备 `11`，之后使用 `TryCastDirectHeal(casterId, 11, targetId)` 请求治疗。旧 `SpawnActor` 重载仍可用，传入的生命同时作为当前值与上限，初始资源为零。

- 弹体、直击和治疗共用角色的单一资源余额；未指定消耗的技能免费。只有通过全部校验并成功排入战斗的施法才扣资源、开始冷却；`InsufficientResource` 不改变余额和冷却。已受理的技能落空、目标移除或没有产生实际效果均不退款。宿主可用 `TryGetActorCastResource` 读取活体余额。
- 直疗允许治疗自身和同阵营活体，射程按中心距计算并包含边界。攻击筛选策略 `IBattleTargetFilter` 不参与治疗目标校验。请求受理时可选满血目标，以便在目标同一步受伤后补血；受理后不重选目标，也不因来源离场而取消。
- 治疗在当步伤害后按受理顺序提交，只恢复缺失生命、不能复活。宿主从 `HealCount` / `GetHeal()` 读取当步实际治疗，满血或已死亡的目标不会产生正治疗结果。`GetHit()` 的剩余生命仍是该次伤害刚提交时的值；要读取整步结束的生命，使用 `TryGetActor()`。

## 扩展与约束

- 项目可在另一个程序集实现 `IBattleTargetFilter`，在创建世界时显式替换阵营过滤，不传 Svelto 或可变组件引用。过滤仅接收通过几何或直击距离检查的活体候选，不能改动或重入世界，且不应依赖候选遍历顺序。未安装扩展不走逐候选接口回调。
- 弹体和区域共用单线程空间候选索引，只用于缩小范围，不替代接触、阵营或效果规则。少量单位、集中分布或过宽查询可回退完整扫描；超大或坐标越界的单位不会被丢弃。筛选策略不得依赖候选遍历顺序。
- 尚未交付通用属性配表、多种资源或自动回能、护盾、通用效果注册、Jobs/Burst、持久化、帧同步或状态同步。当前的步内稳定顺序不等于跨平台确定性。

## 源码导航

`Runtime/` 按职责分目录，保留一个纯 C# 运行时程序集。模块之间通过显式调用提交状态，不通过公共事件或可随意替换的步骤链交换状态；新增行为应先确定状态所有者和提交阶段。

| 目录 | 职责与入口 |
| --- | --- |
| `World/` | [定义](../Runtime/World/BattleWorldDefinition.cs)负责加载校验和复用；[世界](../Runtime/World/BattleWorld.cs)负责装配、固定步顺序和角色生命周期。 |
| `Actors/` | [单位定义](../Runtime/Actors/BattleActorDefinition.cs)、角色组件、只读状态及本场属性实例。属性求值仍复用 `Attributes`，当前生命值由 ECS 角色组件持有。 |
| `Movement/` | [活动移动指令与固定步推进](../Runtime/Movement/BattleMovement.cs)；实际坐标写回角色组件。 |
| `Skills/` | 技能定义及[施法受理](../Runtime/Skills/BattleCasting.cs)：装备、目标校验、冷却、施法资源与待执行直击。伤害和治疗阶段不补扣资源。 |
| `Projectiles/` | [弹体状态与推进](../Runtime/Projectiles/BattleProjectiles.cs)、接触探测及命中落点；不拥有伤害公式。 |
| `Damage/` | [伤害提交](../Runtime/Damage/BattleDamage.cs)：读当前护甲、写生命值、记录命中，致死时交还世界做统一清理。 |
| `Healing/` | [治疗提交](../Runtime/Healing/BattleHealing.cs)：检查目标仍存活、按生命上限恢复并记录有效治疗。 |
| `Effects/` | 区域定义、脉冲、Buff 实例与到期撤销；在固定步边界处理，不从外部改写战斗状态。 |
| `Targeting/` | 坐标、空间候选索引与目标筛选契约；不写角色状态。 |

## 验证范围

2026-12-08，小队 PvE 样例在 .NET 10 测试和隔离的 Unity 2022.3.62f1 Windows x64 IL2CPP Player 中运行，默认配置的六条战斗结果逐行一致。Unity 通过 Package Manager 导入样例后构建运行；.NET 另外验证替换单位护甲配置、建局前拒绝错误引用，以及同一单位定义的实例和对局隔离。

2026-12-08，.NET 10 控制台与隔离的 Unity 2022.3.62f1 工程通过 `BattleWorldDefinition` 运行同一份移动、施法扣费、减防、伤害与治疗示例，含位置的八步输出逐行一致。Unity 通过 Package Manager 实际导入样例，使用 Windows x64 IL2CPP Player（非 Development、Medium stripping）运行。.NET 测试另外覆盖跨网格移动后索引查询与完整扫描的结果一致性。验收使用预置的本地依赖，不代表只从发布源安装即可解析所有包，也不覆盖大规模移动性能、Unity Jobs/Burst 模拟执行或其他 Player 平台。
