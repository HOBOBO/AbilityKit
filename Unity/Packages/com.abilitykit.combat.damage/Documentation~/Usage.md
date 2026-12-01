# Combat Damage 使用指南

> 文档类型：使用指南
> 适用范围：`com.abilitykit.combat.damage` 0.1.0，Runtime 与同源 .NET 10 工程
> 核校状态：部分核校；2026-11-28 复核上下文误配的失败边界，验证范围见第 6 节
> 事实基线：2026-11-27（公共计算契约）；不包含项目实际扣血或完整战斗验收

## 1. 目标与前置条件

将 `DamageRequest` 和本笔 `DamageCalculationContext` 一起传给 `Execute`，用 `DataflowResult<DamageResult>` 判断执行结果。项目负责攻击者与目标的身份、有效性、属性读取与最终应用；默认链只做有限输入检查，不访问实体系统、不改生命。

安装与 Unity 程序集见[包 README](../README.md)，版本和依赖见 [package.json](../package.json)。使用 `AbilityKit.Combat` 命名空间；不能把文件名 DamageData 当作类型名。

## 2. 完整示例：物理减伤计算

本例使用占位 object 身份，测试纯计算，不代表真实目标校验。复用 Context 前 Reset 并重新填数据。预期输出 `damage calculation contracts passed`。

```csharp
using System;
using AbilityKit.Combat;

internal static class Program
{
    private static void Main()
    {
        var pipeline = DamageCalculationPipeline.CreateDefault();
        var request = DamageRequest.Create(new object(), new object(), new object(),
            baseValue: 100, damageType: DamageType.Physical);
        var context = new DamageCalculationContext
        {
            AttackerPhysicalDamage = 20,
            TargetArmor = 100,
            TargetCurrentHealth = 80
        };
        var result = pipeline.Execute(request, context);
        Require(result.IsSuccess && result.ProcessedCount == 8);
        Require(result.Output.FinalDamage == 60 && result.Output.ActualDamage == 60);
        Require(result.Output.Overkill == 0 && context.Result.FinalDamage == 60);

        context.Reset();
        var invalid = request;
        invalid.Target = null;
        var stopped = pipeline.Execute(invalid, context);
        Require(stopped.IsAborted && !stopped.HasError && stopped.ProcessedCount == 1);
        context.Reset();
        Console.WriteLine("damage calculation contracts passed");
    }
    private static void Require(bool value)
    {
        if (!value) throw new InvalidOperationException("Damage example failed.");
    }
}
```

## 3. 默认阶段与输入输出

默认顺序由 [DamageProcessors.cs](../Runtime/Damage/Processor/DamageProcessors.cs) 的 CreateDefault 定义：

| 顺序 | 阶段 | 当前行为 |
| --- | --- | --- |
| 1 | ValidateDamage | Attacker/Target 为空或 BaseValue `<= 0` 则 Abort；DOT 不豁免非正值，该比较也不拒绝 NaN |
| 2 | CalculateCritical | 读取 CritChance、CritRoll、CritMultiplier；命中条件为 chance > 0 且 roll < chance，随机值由宿主注入 |
| 3 | CalculateBaseDamage | Physical 加 AttackerPhysicalDamage，Magic 加 AttackerMagicDamage；按当前请求暴击标记乘倍数 |
| 4 | ApplyDamageBonus | RawDamage 乘百分比加成，再加固定值；BonusDamage 记录累计加成 |
| 5–6 | Armor / MagicResistReduction | 仅精确等于 Physical / Magic 时减伤；有效抗性先按正百分比穿透缩放，再减固定穿透，钳到 0 |
| 7 | CalculateFinalDamage | FinalDamage = Floor(RawDamage)；没有统一非负/有限值钳制 |
| 8 | CalculateOverkill | 按 TargetCurrentHealth 计算溢出和实际值，再处理 TargetShield；边界见第 5 节 |

减伤系数为 `100 / (100 + effectiveResistance)`。PreArmorDamage 在基础伤害阶段更新，此后加成不会同步刷新它；RawDamage 会持续改写到减伤后的值，不始终代表原始伤害。FinalDamage、ActualDamage、ShieldDamage、Overkill 是计算字段，不是已提交事件或实际生命变更。

### 输入绑定

| 数据 | 默认管线从哪里读 |
| --- | --- |
| 来源、攻击者、目标、基础值、伤害类型与标志 | `Execute(request, context)` 的 `request`；`Context.Request` 不参与默认计算，也不会被入口自动赋值。`Context.SetSource(...)` 不会替换 `request.Source`。 |
| 攻击者攻击力、目标护甲/魔抗/当前生命 | 本笔 `DamageCalculationContext` 对应属性；包不会根据 Request 的对象引用自动解析这些数值。`TargetMaxHealth` 不参与默认计算。 |
| 暴击随机值、加成、穿透、护盾 | 通过 `context.SetData(DamageSlots.…, value)` 注入；`CritRoll` 默认 `1`，`CritChance` 默认 `0`，`CritMultiplier` 默认 `1.5`，其他这些数值默认 `0`。槽位按名称和类型区分，不做完整值域校验。 |

这是 `DamageRequest -> DamageResult` 异形 Dataflow：每阶段都收到原 Request；`DamageProcessor` 从 `Context.Result` 取累计结果，重绑 `Result.Request`，并在 `OnAfterProcess` 写回。传入普通 `DataflowContext` 或 `null` 时，默认管线在第一个阶段的入口校验失败：`HasError == true`、`ProcessedCount == 0`、`FailedProcessorIndex == 0`，错误参数为 `context`，没有可用于结算的输出。已中断的 Context 仍由 Dataflow 在进入阶段前短路。

## 4. 生命周期、失败与扩展

- 每笔执行使用新 Context，或在上笔执行结束后先 `Reset()` / `Clear()` 再注入本笔数据。入口不会自动清除槽位、`Source`、Abort、Request/Result 或领域数值；直接复用可能读取旧输入或保留旧结果字段，例如本笔不再溢出时的 `Overkill`。
- Request / Result 是 struct，但 Source/Attacker/Target 是引用，复制不隔离其对象。不要跨延迟边界持有已失效的业务对象；本包不管理或释放这些引用。
- 自定义 `DamageCalculationPipeline` 可用 `AddProcessor` 组装。派生自 `DamageProcessor` 的阶段会在执行钩子前校验 Context；自行实现接口或覆盖 `Process` 时，须自行维持上下文和累计结果的契约。只返回阶段结果但不写回 `Context.Result`，不会让后续 `DamageProcessor` 读到该结果。内置管线可在配置固定、每笔独立 Context 的条件下共享；自定义 Processor 自行保证可重入，不在运行时并发修改列表。

### 结果读取

| 返回状态 | 含义与处理 |
| --- | --- |
| `IsSuccess` | 已运行完所配置的阶段。入口绑定正确时，从 `Output` 读**本次计算值**；不要只读 `Context.Result`，也不要把 `ActualDamage` 当作已扣生命。 |
| `IsAborted` | Context 入口已 Abort 时不运行阶段，`ProcessedCount == 0`、`Output` 为 `default`；默认验证阶段主动 Abort 并正常返回时计 `1`，`Output.Request` 保留本次请求。中断输出仅供诊断。 |
| `HasError` | 阶段抛错时读 `Error`、`FailedProcessorIndex`（从 0 开始）和可用的 `FailedProcessorName`。`ProcessedCount` 与 `Output` 只反映此前正常返回的阶段，无一完成时为 `0` 和 `default`。即使该阶段先 Abort 再抛错，仍是失败。 |

中断或异常都不回滚 `Context` 已有的写入或自定义处理器副作用，`Context.Result` 可能与 `Output` 不同。不要用非成功输出进行结算，也不要在未检查副作用、未重置 Context 的情况下原地重试。项目须用自身状态校验和结算规则应用结果。

## 5. 当前限制与迁移注意

以下是当前实现事实，不是推荐的项目结算规则；本轮只修文档，不调整机制：

1. **暴击标记不会可靠跨阶段保留。** CalculateCritical 会在结果 Request 中加 Critical，但每个 DamageProcessor.GetCurrentResult 都重新用原 input 覆盖 result.Request，下一阶段会丢掉新加标记。因此只设置 CritChance/CritRoll 不足以让默认链的最终伤害暴击。若输入已带 Critical，后续标记会保留，但仍受该阶段计算倍数影响；调用者不能据此推断完整暴击机制。
2. **Mixed 不会拆成两段。** 虽然 DamageType 带 Flags，攻击力、护甲和魔抗阶段使用精确枚举相等判断；Mixed 不吃物理/魔法攻击力加成，也不走对应抗性减免。True 跳过抗性，但仍经过其余默认阶段。
3. **Flags 多数只携带元数据。** 默认链未消费 PenetrateArmor、PenetrateMagicResist、IgnoreDamageReduction、IgnoreShield、Lifesteal、SpellVamp、AreaOfEffect、Reflected、Unavoidable 来执行对应行为；穿透由槽位提供。不要把枚举存在当机制已实现。
4. **护盾与生命上限并非完整提交语义。** TargetCurrentHealth > 0 时先算 Overkill / 生命钳制，再按 FinalDamage 减 TargetShield，可能覆盖先前钳制。例如 Final=100、HP=50、Shield=10，结果 ActualDamage=90、Overkill=50；生命 <= 0 时跳过护盾分支，ActualDamage=FinalDamage。不要把 ActualDamage 无条件当作真实扣血或死亡依据。
5. **输入与确定性限制。** 未统一拒绝 NaN/Infinity，也未限制穿透、加成、暴击概率的全部值域；最终可出现负值。float 与 Floor 不构成跨端帧同步确定性承诺。本包不提供真实命中、免疫、护盾消耗、吸血、死亡或补偿事务。

若项目需要这些规则，应在其结算契约和机制审批范围内定义；不要在文档核校中默默改变默认行为。旧开发说明中的类型概称和“同形约束”不作为接入依据。

## 6. 验证范围与关联文档

2026-11-27 核对 [Request/Result](../Runtime/Damage/Data/DamageData.cs)、[Context](../Runtime/Damage/Data/DamageCalculationContext.cs)与[默认阶段](../Runtime/Damage/Processor/DamageProcessors.cs)。2026-11-28 的同源 `.NET` 用例覆盖普通或缺失 Context 的失败诊断，以及直接调用派生处理器时在钩子前拒绝误配。脏 Context 字段残留和自定义阶段的部分写入仍按源码核对，不承诺事务回滚。

没有运行 Unity、独立安装、完整结算、跨平台确定性或性能验收；局部测试通过不代表第 5 节限制已修复。返回[包内导航](README.md)。
