# 8.5 属性系统

> 文档类型：Canonical 设计（Attributes/Modifiers 跨模块边界）
> 事实基线：2026-11-27（第 3–6、8 节的公共包契约）；MOBA 示例保留 2026-08-16 基线
> 文档版本：v3.2
> 核校状态：部分核校；当前批次覆盖 ID、求值顺序、失效、静默与恢复归属，不重验 MOBA 集成。
>
> 基于 `AbilityKit.Attributes` + `AbilityKit.Modifiers` 的真实实现，说明属性、修改器、公式、约束与 MOBA 集成方式。
> 独立安装、API 用法与静默求值契约见 [Attributes 包入口](../../../Unity/Packages/com.abilitykit.attributes/README.md)及[使用说明](../../../Unity/Packages/com.abilitykit.attributes/Documentation~/Usage.md)。

---

## 目录

- [8.5 属性系统](#85-属性系统)
  - [目录](#目录)
  - [1. 系统定位](#1-系统定位)
    - [1.1 职责归属与领域封装](#11-职责归属与领域封装)
  - [2. 源码模型总览](#2-源码模型总览)
  - [3. 属性注册与定义](#3-属性注册与定义)
    - [3.1 `AttributeRegistry`：名称、定义、依赖图](#31-attributeregistry名称定义依赖图)
    - [3.2 `AttributeDef`：属性元信息](#32-attributedef属性元信息)
    - [3.3 冻结与循环依赖检测](#33-冻结与循环依赖检测)
  - [4. 属性运行时容器](#4-属性运行时容器)
    - [4.1 `AttributeContext`：对象运行上下文](#41-attributecontext对象运行上下文)
    - [4.2 `AttributeGroup`：按组组织属性实例](#42-attributegroup按组组织属性实例)
    - [4.3 `AttributeInstance`：单属性的最终计算单元](#43-attributeinstance单属性的最终计算单元)
  - [5. 修改器引擎](#5-修改器引擎)
    - [5.1 `ModifierData`：一个可生效的修改器实例](#51-modifierdata一个可生效的修改器实例)
    - [5.2 `MagnitudeSource`：统一数值来源](#52-magnitudesource统一数值来源)
    - [5.3 `ModifierCalculator`：缓存 + 计算核心](#53-modifiercalculator缓存--计算核心)
    - [5.4 计算核心与操作组合](#54-计算核心与操作组合)
  - [6. 公式与约束](#6-公式与约束)
    - [6.1 默认公式](#61-默认公式)
    - [6.2 表达式公式](#62-表达式公式)
    - [6.3 约束](#63-约束)
  - [7. MOBA 集成方式](#7-moba-集成方式)
    - [7.1 `AttributeGroupComponent`](#71-attributegroupcomponent)
    - [7.2 `MobaAttributeIds`](#72-mobaattributeids)
    - [7.3 `MobaAttrs`](#73-mobaattrs)
    - [7.4 配置与校验](#74-配置与校验)
  - [8. 典型运行流程](#8-典型运行流程)
    - [8.1 修改基础值](#81-修改基础值)
    - [8.2 添加修改器](#82-添加修改器)
    - [8.3 依赖属性传播](#83-依赖属性传播)
    - [8.4 时间衰减修改器](#84-时间衰减修改器)
    - [8.5 静默求值与状态归属](#85-静默求值与状态归属)
  - [9. 扩展边界](#9-扩展边界)
    - [9.1 适合扩展的点](#91-适合扩展的点)
    - [9.2 需要谨慎的点](#92-需要谨慎的点)
  - [10. 证据与关联文档](#10-证据与关联文档)
    - [10.1 证据状态与已知限制](#101-证据状态与已知限制)

---

## 1. 系统定位

属性系统不是“某个角色身上的几个数值字段”，而是一套可组合的数值计算框架：

- `Attributes` 负责属性定义、分组、实例化、依赖传播和最终值缓存。
- `Modifiers` 负责通用修改器建模、数值来源、组合计算、缓存和来源追踪。
- MOBA 业务层在此之上再包一层 `MobaAttrs`、`MobaAttributeIds`、`AttributeGroupComponent`，把战斗配置、组件数据与属性引擎连接起来。

系统的核心目标是：

1. 让属性定义可配置、可扩展。
2. 让修改器支持来源、优先级、时间衰减、属性引用和管道组合。
3. 让显式声明的属性依赖按需失效并重算，不在每次写入时全量刷新。
4. 让战斗层只处理业务语义，不直接操作底层计算细节。

### 1.1 职责归属与领域封装

| 层级 | 稳定职责 | 不应下沉的内容 |
|------|----------|----------------|
| Attributes/Modifiers 框架 | 属性定义、依赖失效、公式/约束、Modifier 组合、来源句柄和缓存语义 | HP、攻击、防御等目录含义，角色组件布局，网络字段和游戏平衡公式 |
| 项目应用层 | 稳定属性目录、默认值、单位/精度、公式选择、领域门面、生命周期与同步恢复 | 应对目录版本、Modifier 来源和权威写入口负责 |
| MOBA 示例 | `MobaAttributeIds`、`MobaAttrs`、`AttributeGroupComponent` 和配置校验 | 只是 MOBA 领域词汇与 ECS 接线，不构成公共属性协议 |

框架负责可组合数值引擎，项目负责“这些数值在本游戏中代表什么”。公共包不应因多个项目都有攻击力或生命值，就固定其 ID、公式、上下限和同步策略。

---

## 2. 源码模型总览

```mermaid
flowchart LR
    Registry["AttributeRegistry"] --> Def["AttributeDef"]
    Registry --> Formula["IAttributeFormula"]
    Registry --> Constraint["IAttributeConstraint"]
    Registry --> Dependents["依赖图"]

    Context["AttributeContext"] --> Group["AttributeGroup"]
    Group --> Instance["AttributeInstance"]
    Instance --> Calc["ModifierCalculator"]
    Instance --> Formula
    Instance --> Constraint

    Mod["ModifierData"] --> Calc
    Mod --> Mag["MagnitudeSource"]
    Mag --> Pipeline["MagnitudePipelineData"]

    Demo["MobaAttrs / MobaAttributeIds"] --> Context
    Demo --> GroupComp["AttributeGroupComponent"]
```

从源码看，属性系统主要由以下文件组成：

| 角色 | 类型 | 源码 |
| --- | --- | --- |
| 注册表 | `AttributeRegistry` | [`AttributeRegistry.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Core/AttributeRegistry.cs#L17) |
| 定义 | `AttributeDef` | [`AttributeDef.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Core/AttributeDef.cs#L16) |
| 上下文 | `AttributeContext` | [`AttributeContext.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Core/AttributeContext.cs#L16) |
| 分组 | `AttributeGroup` | [`AttributeGroup.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Core/AttributeGroup.cs#L15) |
| 单属性实例 | `AttributeInstance` | [`AttributeInstance.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Core/AttributeInstance.cs#L16) |
| 默认公式 | `DefaultAttributeFormula` | [`DefaultAttributeFormula.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Formula/DefaultAttributeFormula.cs#L14) |
| 表达式公式 | `AttributeExpressionFormula` | [`AttributeExpressionFormula.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Formula/AttributeExpressionFormula.cs#L30) |
| 区间约束 | `RangeAttributeConstraint` | [`RangeAttributeConstraint.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Constraint/RangeAttributeConstraint.cs#L7) |
| 修改器数据 | `ModifierData` | [`ModifierData.cs`](../../../Unity/Packages/com.abilitykit.modifiers/Runtime/Core/Data/ModifierData.cs#L32) |
| 修改器计算器 | `ModifierCalculator` | [`ModifierCalculator.cs`](../../../Unity/Packages/com.abilitykit.modifiers/Runtime/Core/Engine/ModifierCalculator.cs#L25) |
| 数值来源 | `MagnitudeSource` | [`MagnitudeSource.cs`](../../../Unity/Packages/com.abilitykit.modifiers/Runtime/Core/Source/MagnitudeSource.cs#L486) |
| MOBA 属性映射 | `MobaAttributeIds` | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Domain/Attributes/MobaAttributeIds.cs` |
| MOBA 属性便捷访问 | `MobaAttrs` | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Domain/Attributes/MobaAttrs.cs` |
| 运行时组件 | `AttributeGroupComponent` | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Domain/Components/AttributeSystemComponents.cs` |

---

## 3. 属性注册与定义

### 3.1 `AttributeRegistry`：名称、定义、依赖图

`AttributeRegistry` 是属性系统的入口注册表，核心职责有三个：

1. 根据名称和注册顺序分配进程内 `AttributeId`。
2. 保存 `AttributeDef`，提供公式、约束、默认值、分组信息。
3. 构建依赖图，在依赖属性变化时标记下游属性失效。

关键行为见 [`AttributeRegistry.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Core/AttributeRegistry.cs#L17)：

- `Register(AttributeDef def)`：注册定义。
- `Request(string name)`：已有名称直接返回；未冻结时可创建缺失属性，冻结后缺失会抛错。仅查找用 `TryGet`。
- `Freeze()`：成功构建依赖图后禁止注册。冻结前同名 `Register` 沿用 ID、替换定义；冻结不把 `AttributeDef` 的公开字段变成不可变数据，应用启动完成后不应再原地修改定义。
- `GetDependents(AttributeId id)`：查询哪些属性依赖当前属性。
- `GetFormula(AttributeId id)`：获取属性公式，默认回退到 [`DefaultAttributeFormula`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Formula/DefaultAttributeFormula.cs#L14)。
- `GetConstraint(AttributeId id)`：获取约束。
- `GetDefaultBaseValue(AttributeId id)`：获取默认基础值。
- `GetGroup(AttributeId id)`：获取属性组。

### 3.2 `AttributeDef`：属性元信息

`AttributeDef` 负责描述单个属性的元数据，见 [`AttributeDef.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Core/AttributeDef.cs#L16)：

- `Name`：属性名称。
- `Group`：所属组。
- `DefaultBaseValue`：默认基础值。
- `Formula`：最终值公式。
- `Constraint`：约束。
- `DependsOn`：显式依赖。

`GetDependencies()` 会同时合并：

- `DependsOn` 数组中的直接依赖。
- 如果 `Formula` 实现了 `IAttributeDependencyProvider`，则将公式依赖也纳入依赖图。

这意味着依赖不是只靠配置表显式填写，也可以由表达式公式推导出来。

### 3.3 冻结与循环依赖检测

`Freeze()` 会调用 [`AttributeRegistry.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Core/AttributeRegistry.cs#L77) 中的依赖图构建逻辑：

- 清空旧的 dependents 表。
- 收集每个属性的依赖。
- 检测自引用。
- 使用 DFS 检测循环依赖。
- 反向生成 dependents 表。

这一步把“属性间引用”从运行时猜测变成了显式的图结构。

`AttributeId` 的整数值来自 `_nodes.Count`，相等性、哈希与排序只看整数，不携带注册表身份。`IsValid` 只检查非零，不能用来核验目录成员。网络、存档和配置使用项目稳定键，在采用方的目录中解析；原始 ID 和按该整数构造的属性目标 `ModifierKey` 不是独立的协议键。

具体的 `AttributeRegistry` 只有私有构造的 `DefaultRegistry`。项目可实现 `IAttributeRegistry` 并在创建对象属性前注入，但 `AttributeId.Group` 和无名称时的 `AttributeId.Name` 仍走默认表；内置 `AttributeExpressionFormula` 也在解析属性名时查询默认表。隔离目录要从所属注册表取得元信息，并为依赖自定义目录的表达式提供自己的公式和依赖解析，不能只替换 `Context.Registry` 就假定完全隔离。

---

## 4. 属性运行时容器

### 4.1 `AttributeContext`：对象运行上下文

`AttributeContext` 是把属性、时间、外部数据和修改器上下文统一起来的运行时对象，见 [`AttributeContext.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Core/AttributeContext.cs#L16)：

- 实现了 `IModifierContext`，可直接喂给 `Modifiers` 引擎。
- 内部维护多个 `AttributeGroup`。
- 保存 `Level`、`CurrentTime`、`DeltaTime`、`ElapsedTime`。
- 允许通过字符串数据槽塞入业务数据。

目录可被多个对象共享，属性实例、组、上下文输入和事件却属于各自的 `AttributeContext`；框架不强制一世界一个 Context，也不代替实体生命周期管理。通过 Context 自己创建的组会接入其通知和依赖失效链。

### 4.2 `AttributeGroup`：按组组织属性实例

`AttributeGroup` 是属性实例的分组容器，见 [`AttributeGroup.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Core/AttributeGroup.cs#L15)：

- `_attrs`：按 `AttributeId` 索引的字典。
- `_byId`：数组缓存，加速按整数 ID 访问。
- `_slots`：存储基础值、缓存值、脏标记。

关键方法：

- `GetOrCreate(AttributeId id)`：按需创建实例。
- `GetValue(AttributeId id)`：读取最终值。
- `SetBase(AttributeId id, float baseValue)`：设置基础值。
- `AddModifier(...)` / `RemoveModifier(...)` / `ClearModifiers(...)`：管理修改器。
- `MarkDirty(AttributeId id)`：标记依赖脏。

### 4.3 `AttributeInstance`：单属性的最终计算单元

`AttributeInstance` 负责一个属性的完整生命周期，见 [`AttributeInstance.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Core/AttributeInstance.cs#L16)：

- 保存基础值和缓存值的槽位引用。
- 保存修改器槽位。
- 持有一个 `ModifierCalculator`。
- 持有一个映射到修改器目标的 `ModifierKey`。

读取 `Value` 时，如果槽位脏，就会触发 `Recompute()`：

1. 收集活跃修改器。
2. 调用 `ModifierCalculator.Calculate(...)`。
3. 从 `AttributeRegistry` 取公式。
4. 执行公式求值。
5. 应用约束。
6. 写回缓存并清除 dirty；新旧值差的绝对值大于 `0.00001f` 才走变化处理。正常求值发布 `Changed`，静默求值不发布通知但仍标脏依赖属性。

---

## 5. 修改器引擎

### 5.1 `ModifierData`：一个可生效的修改器实例

`ModifierData` 是修改器系统的核心数据结构，见 [`ModifierData.cs`](../../../Unity/Packages/com.abilitykit.modifiers/Runtime/Core/Data/ModifierData.cs#L32)：

- `Key`：目标键。
- `Op`：操作类型。
- `Priority`：优先级。
- `SourceId`：来源 ID。
- `SourceNameIndex`：来源名称索引。
- `Magnitude`：数值来源。
- `Metadata`：调试元数据。
- `CustomData`：自定义数据槽。

工厂方法覆盖了常见场景：

- `Add(...)`
- `Mul(...)`
- `Override(...)`
- `PercentAdd(...)`
- `AddWithTimeDecay(...)`
- `PercentAddWithTimeDecay(...)`
- `CreateWithPipeline(...)`

在 Attributes 接入中，传给 `AddModifier(id, data)` 的 `id` 决定实例，计算器消费实例中已收集的修饰器，不再按 `data.Key` 路由。实例句柄负责精确移除，`SourceId` 负责上下文内按来源清理，二者都不是项目权威身份。

### 5.2 `MagnitudeSource`：统一数值来源

`MagnitudeSource` 定义了修改器数值如何被计算，见 [`MagnitudeSource.cs`](../../../Unity/Packages/com.abilitykit.modifiers/Runtime/Core/Source/MagnitudeSource.cs#L486)：

支持类型：

- `Fixed`
- `Scalable`
- `Attribute`
- `TimeDecay`
- `Pipeline`
- `ContextFloat`

对应能力包括：

- 固定值。
- 等级曲线。
- 属性引用。
- 时间衰减。
- 修饰器管道。
- 读取上下文中的命名浮点值。

因此一个修改器的“数值”本身也可以继续计算。

### 5.3 `ModifierCalculator`：缓存 + 计算核心

`ModifierCalculator` 是高层入口，见 [`ModifierCalculator.cs`](../../../Unity/Packages/com.abilitykit.modifiers/Runtime/Core/Engine/ModifierCalculator.cs#L25)：

- 提供多种 `Calculate(...)` 重载。
- 支持可选结果缓存；只有全部为 `Fixed` 的修饰器能命中该缓存，动态来源不复用这层结果。
- 支持来源追踪。
- 支持完整上下文 `IModifierContext`。

内部流程是：

1. 先尝试缓存命中。
2. 命中则直接返回 `ModifierResult`。
3. 否则调用 `ModifierComputeCore.Compute(...)`。
4. 计算完成后回写缓存。

### 5.4 计算核心与操作组合

`ModifierCacheAndCore.cs` 中把缓存和计算核心拆开：

- `ModifierCache` 负责判断是否可复用结果。
- `ModifierComputeCore` 负责纯计算。

`ModifierComputeCore` 通过 [`OperatorComposer.Compose(...)`](../../../Unity/Packages/com.abilitykit.modifiers/Runtime/Core/Engine/OperatorComposer.cs) 完成组合。组合前按操作器优先级升序、`ModifierData.Priority` 降序、`SourceId` 升序排列；这些键全部相同时保持输入顺序。属性实例按槽位提取活跃输入，删除后重加可能复用空槽，所以最后一层排序不是跨增删的插入顺序。

默认内置操作按 `Override`、`Add`、`PercentAdd`、`Mul` 排列。首个终止操作使默认组合停止；否则结果为 `(BaseValue + AddSum) * PercentProduct * MulProduct`，其中 `PercentProduct` 逐项乘 `1 + value`。这是 `ModifierResult.FinalValue`，仍要经过外层公式与约束。显式启用来源记录时，计算核心可在组合后再次求取各项幅度以生成追踪记录；这不是 Attributes 的无记录读取路径，不能用来推断默认终止后的求值次数。

从设计上看，这个层次是“属性系统复用修改器引擎”的关键原因：属性本身不需要知道怎么组合加法、乘法、覆盖、百分比和时变来源。

---

## 6. 公式与约束

### 6.1 默认公式

`DefaultAttributeFormula` 见 [`DefaultAttributeFormula.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Formula/DefaultAttributeFormula.cs#L14)：

- 直接返回 `modifierResult.FinalValue`。
- 如果结果为 `NaN` 或 `Infinity`，回退到 `0`。

这是最轻量的属性模式，适合大多数战斗基础属性。

### 6.2 表达式公式

`AttributeExpressionFormula` 见 [`AttributeExpressionFormula.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Formula/AttributeExpressionFormula.cs#L30)：

支持：

- 内置变量：`base`、`add`（`AddSum`）、`mul`（`MulProduct - 1`）、`override`、`hasOverride`。不会自动套用 `ModifierResult.FinalValue`，也没有对应 `PercentProduct` 的内置变量。
- 属性引用变量
- 基本运算：`+ - * /`
- 函数：`abs`、`min`、`max`、`clamp`

它会：

1. 解析表达式为逆波兰式指令序列。
2. 记录依赖属性。
3. 在求值时直接从 `AttributeContext` 读取依赖值。

这让公式层可以表达派生属性，例如：

- 攻击力基于力量和等级。
- 暴击伤害受多个属性共同影响。
- 速度、冷却、范围等参数可以形成公式链。

### 6.3 约束

`RangeAttributeConstraint` 见 [`RangeAttributeConstraint.cs`](../../../Unity/Packages/com.abilitykit.attributes/Runtime/Attributes/Constraint/RangeAttributeConstraint.cs#L7)：

- 非法值直接回退为 `0`。
- 否则按 `[min, max]` 裁剪。

约束发生在公式之后，属于最后一道防线，适合：

- 血量下限。
- 移速上限。
- 比例型属性限幅。

---

## 7. MOBA 集成方式

MOBA 层不是重新实现属性系统，而是提供映射和便捷访问。

### 7.1 `AttributeGroupComponent`

`AttributeGroupComponent` 是实体上的属性挂载点，见 `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Domain/Components/AttributeSystemComponents.cs`：

- `Group`：具体 `AttributeGroup`。
- `Ctx`：对应 `AttributeContext`。

也就是说，MOBA 实体直接持有一套属性上下文，而不是只存几个裸字段。

### 7.2 `MobaAttributeIds`

`MobaAttributeIds` 把战斗枚举映射到 `AttributeId`，从而把业务语义与底层注册表解耦。

### 7.3 `MobaAttrs`

`MobaAttrs` 提供属性访问封装，例如：

- `MaxHp`
- `Attack`
- `MoveSpeed`
- `Get(...)`
- `SetBase(...)`
- `AddModifier(...)`
- `RemoveModifier(...)`

这层的意义是：战斗逻辑不直接碰注册表和修改器细节，而只操作语义化入口。

### 7.4 配置与校验

属性模板和相关配置由 MOBA 配置层驱动，例如：

- `BattleAttributeTemplateMO`
- `MobaConfigDatabase`
- `MobaConfigPaths`
- `MobaBattleConfigReferenceValidator`

这说明属性系统既支持运行时修改，也支持从配置文件生成和校验。

---

## 8. 典型运行流程

```mermaid
sequenceDiagram
    participant Game as 业务层
    participant Ctx as AttributeContext
    participant Group as AttributeGroup
    participant Inst as AttributeInstance
    participant Calc as ModifierCalculator
    participant Reg as AttributeRegistry

    Game->>Ctx: GetValue(id)
    Ctx->>Group: GetGroupFor(AttributeId)
    Group->>Inst: GetOrCreate(AttributeId)
    alt dirty
        Inst->>Calc: Calculate(activeModifiers, base, context)
        Calc-->>Inst: ModifierResult
        Inst->>Reg: GetFormula / GetConstraint
        Reg-->>Inst: formula / constraint
        Inst->>Inst: 求值、约束、更新缓存
    end
    Inst-->>Game: 返回缓存值
```

### 8.1 修改基础值

当调用 `SetBase(...)` 时：

- `AttributeGroup` 更新槽位基础值。
- 槽位被标记为 dirty。
- 下次访问最终值时才真正重算。

### 8.2 添加修改器

当调用 `AddModifier(...)` 时：

- 修改器进入 `AttributeInstance` 的槽位池。
- 修改器句柄返回给调用方。
- 对应属性标记 dirty。

### 8.3 依赖属性传播

写入只标脏当前属性。上游属性重算并检测到最终值有变化后，才沿注册表反向依赖图标脏已经实例化的直接下游；不会递归刷新整条链。显式 `DependsOn` 与公式声明用于建图，运行时的 `MagnitudeSource.Attribute` 或管道引用不自动登记为图边。先读取仍干净的下游，可能读到旧缓存，即使上游已被写脏。

正常模式由 Group 转发到 Context，Context 先调用外部 `AttributeChanged` 订阅者，再标脏依赖。订阅内立即读取下游可能读到旧缓存；订阅抛错会阻断后续失效，但已写入的上游缓存不会回退。不能把变化通知视作事务提交后的全图一致性信号。

### 8.4 时间衰减修改器

`TimeDecay` 在幅度求值时读取 `IModifierContext.ElapsedTime`，但时钟和等级属性是普通 setter，不触发属性槽位失效。计算器不复用动态幅度结果，不代表外层干净属性每次读取都会调用计算器。`SetFloat` / `SetInt` 在值变化时对直接匹配数据键的 `ContextFloat` 标脏，不覆盖管道嵌套或自定义读取。宿主必须明确动态输入何时更新、如何让受影响的属性重新求值。

### 8.5 静默求值与状态归属

[`GetValueSilently` 使用契约](../../../Unity/Packages/com.abilitykit.attributes/Documentation~/Usage.md#静默实时求值)复用同一计算链：同 Context 的同步嵌套读取静默，变化仍会使直接下游失效，不补发通知，也不撤销已经更新的缓存。它不强制重算干净槽位，不抑制跨 Context 或公式内部的业务副作用。

恢复编排属于项目宿主：依据其权威状态契约恢复基值、仍有效的修饰器及必要输入，再按依赖顺序投影属性。不要用派生缓存替代权威基值，用实例句柄代替效果身份，或把一次静默读取当成同步链路已恢复。哪些字段需序列化、来源如何重建和通知如何衔接由宿主决定，不是 Attributes 的协议。

---

## 9. 扩展边界

### 9.1 适合扩展的点

- 新属性：通过 `AttributeDef` 注册。
- 新公式：实现 `IAttributeFormula`。
- 新约束：实现 `IAttributeConstraint`。
- 新修改器操作：实现 `IModifierOperator` 并注册到 `ModifierOperatorRegistry`。
- 新数值来源：扩展 `MagnitudeSourceType` 与相关计算逻辑。
- 新业务封装：在 MOBA 层增加语义化门面，而不是绕开底层引擎。

### 9.2 需要谨慎的点

- 不要让属性层直接依赖具体战斗业务。
- 不要在公式里引入不可控循环依赖。
- 不要绕过 `AttributeRegistry` 直接伪造 `AttributeId`。
- 不要在高频路径里频繁创建临时对象。

---

## 10. 证据与关联文档

### 10.1 证据状态与已知限制

- **E0 实现**：属性注册、实例、依赖图、公式、约束与 Modifier 计算均有源码实现。
- **E1 示例**：MOBA 属性目录、组件封装和配置映射提供领域接入参考。
- **E2 集成**：伤害、Buff/Continuous Modifier 和角色状态读取真实消费属性引擎。
- **E3 契约（2026-11-27，`.NET 10`）**：`core-stability` 的 `Attributes correctness and allocation tests` 单步 13 项通过，覆盖静默嵌套、异常退出、上下文隔离与选定稳态分配；`Modifiers tests` 单步 108 项通过，包含默认组合、幅度和 calculator 缓存。ID 隔离边界、订阅异常对失效的影响、时钟写入后的属性缓存和恢复归属为源码核对，不算专项覆盖；未重验完整门禁、Unity、项目恢复链或联网。
- **E4/E5**：尚无跨项目属性目录、全公式矩阵、配置迁移、长局稳定性和发布预算的统一场景/门禁证据。

采用方仍需补属性目录冻结、循环依赖失败策略、跨版本 ID 映射、时变 Modifier 的重算预算，以及快照恢复后缓存和来源句柄的一致性测试。

- [伤害计算](06-DamageCalculation.md) - 基于属性结果的伤害公式与减伤链路
- [技能系统架构](01-SkillSystemArchitecture.md) - 技能如何读取属性并驱动战斗流程

---

*文档类型：Canonical 设计（Attributes/Modifiers 跨模块边界） | 证据等级：公共包局部 E3*

*文档版本：v3.2 | 最后更新：2026-11-27（公共包契约核校）*
