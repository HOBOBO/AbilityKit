# 6.4 Svelto 实现

> 本文说明 AbilityKit 如何通过 `SveltoWorldModule` 与 `SveltoWorldContext` 将 Svelto ECS 接入 World.DI，并为 Shooter 等高性能示例提供实体数据库、工厂、函数和提交调度器。

> **文档类型：Canonical 设计**
> **事实基线：2026-08-16**
> **适用范围：`com.abilitykit.world.svelto` 可选适配；Shooter 的 group、descriptor、快照和 RVO 仍属于项目应用层。**

---

## 目录

- [6.4 Svelto 实现](#64-svelto-实现)
  - [目录](#目录)
  - [1. 能力定位](#1-能力定位)
  - [2. 源码入口](#2-源码入口)
  - [3. 上下文组成](#3-上下文组成)
  - [4. 模块注册流程](#4-模块注册流程)
  - [5. 运行与释放](#5-运行与释放)
    - [5.1 实体提交](#51-实体提交)
    - [5.2 释放顺序](#52-释放顺序)
  - [6. Shooter 生产接入](#6-shooter-生产接入)
    - [6.1 实体布局与所有权](#61-实体布局与所有权)
    - [6.2 结构变更批处理](#62-结构变更批处理)
    - [6.3 查询、快照与状态哈希](#63-查询快照与状态哈希)
  - [7. 设计约束与扩展点](#7-设计约束与扩展点)
  - [8. 验证证据与成熟度](#8-验证证据与成熟度)
  - [9. 关联文档](#9-关联文档)

---

## 1. 能力定位

AbilityKit 的 Svelto 接入层不是重新封装完整 ECS，而是把 Svelto 的核心运行对象注册进世界级 DI，让玩法 Runtime 可以按需解析：

| 对象 | 作用 |
|------|------|
| `SveltoWorldContext` | 持有一个 Svelto 世界上下文 |
| `EnginesRoot` | Svelto engine 生命周期根对象 |
| `EntitiesSubmissionScheduler` | 结构变更提交调度器 |
| `EntitiesDB` | 查询实体和组件的只读/运行时数据库 |
| `IEntityFactory` | 创建实体 |
| `IEntityFunctions` | 删除、移动、修改实体 |

这种设计适合 Shooter 等需要高性能结构化模拟的示例：AbilityKit 保持 Host、网络、快照、玩法服务统一，而局部模拟可以使用 Svelto 的 group、engine、component 体系。

它不把 Svelto 重新抽象成与轻量 ECS 或 Entitas 同构的统一查询 API。项目选择 Svelto 后，需要直接承担其 group、submission、engine 和版本升级语义；AbilityKit 只提供 World.DI 组合与生命周期入口。

---

## 2. 源码入口

| 类型 | 源码 | 说明 |
|------|------|------|
| `SveltoWorldModule` | [SveltoWorldModule.cs](../../../Unity/Packages/com.abilitykit.world.svelto/Runtime/Svelto/SveltoWorldModule.cs) | 向 World.DI 注册 Svelto 核心对象 |
| `SveltoWorldContext` | [SveltoWorldContext.cs](../../../Unity/Packages/com.abilitykit.world.svelto/Runtime/Svelto/SveltoWorldContext.cs) | 创建并持有 Svelto 上下文 |
| `ISveltoWorldContext` | [ISveltoWorldContext.cs](../../../Unity/Packages/com.abilitykit.world.svelto/Runtime/Svelto/ISveltoWorldContext.cs) | 上下文接口 |
| `ShooterEntityManager` | [ShooterEntityManager.cs](../../../Unity/Packages/com.abilitykit.demo.shooter.runtime/Runtime/Application/Services/EntityManager/ShooterEntityManager.cs) | Shooter 实体 ID、容量和结构提交所有者 |
| `ShooterSveltoEntityLayout` | [ShooterSveltoEntityLayout.cs](../../../Unity/Packages/com.abilitykit.demo.shooter.runtime/Runtime/Infrastructure/Ecs/Svelto/ShooterSveltoEntityLayout.cs) | player、projectile、gameplay target 的 descriptor/group 布局 |
| `ShooterStateHasher` | [ShooterStateHasher.cs](../../../Unity/Packages/com.abilitykit.demo.shooter.runtime/Runtime/Application/Synchronization/ShooterStateHasher.cs) | 查询 DB、稳定排序、量化并生成状态 hash |
| Svelto thirdparty | [Runtime](../../../Unity/Packages/com.abilitykit.thirdparty.svelto/Runtime) | Svelto ECS 源码与扩展 |

---

## 3. 上下文组成

`SveltoWorldContext` 构造时会创建完整的 Svelto 基础对象：

```mermaid
flowchart TB
    New[SveltoWorldContext] --> Scheduler[EntitiesSubmissionScheduler]
    Scheduler --> Root[EnginesRoot]
    Root --> Factory[GenerateEntityFactory]
    Root --> Functions[GenerateEntityFunctions]
    Root --> DB[entitiesForTesting / EntitiesDB]
    Context[SveltoWorldContext] --> Root
    Context --> Scheduler
    Context --> Factory
    Context --> Functions
    Context --> DB
```

`EntitiesDB` 的实际来源是把 `EnginesRoot` 转为 `IUnitTestingInterface` 后读取 `entitiesForTesting`。该上游成员虽带 testing 命名，但当前 AbilityKit 适配层通过 `ISveltoWorldContext.EntitiesDB` 将其作为正式查询入口公开，Shooter 运行时和状态哈希也依赖这一入口。升级 Svelto 版本时，应把该内部接口兼容性列为显式迁移风险。

字段语义：

| 字段 | 语义 |
|------|------|
| `EnginesRoot` | 添加 engine、管理 engine 生命周期 |
| `Scheduler` | 提交实体结构变化；未提交前实体创建/删除不会完全反映到查询侧 |
| `EntitiesDB` | 查询组件数组、group、entity collection |
| `EntityFactory` | 构建实体，通常配合 descriptor 和 `EGID` |
| `EntityFunctions` | 删除、swap group、操作实体生命周期 |

---

## 4. 模块注册流程

`SveltoWorldModule.Configure` 使用 `TryRegister` 注册单例对象。注册顺序体现了对象依赖：

1. 先注册 `SveltoWorldContext`。
2. 再把 `ISveltoWorldContext` 映射到同一个 context。
3. 从 context 暴露 `EnginesRoot`。
4. 从 context 暴露 `EntitiesSubmissionScheduler`。
5. 从 context 暴露 `EntitiesDB`。
6. 从 context 暴露 `IEntityFactory`。
7. 从 context 暴露 `IEntityFunctions`。

```mermaid
sequenceDiagram
    participant Module as SveltoWorldModule
    participant Builder as WorldContainerBuilder
    participant Scope as WorldScope
    participant Context as SveltoWorldContext

    Module->>Builder: TryRegister<SveltoWorldContext>(Singleton)
    Module->>Builder: TryRegister<ISveltoWorldContext>
    Module->>Builder: TryRegister<EnginesRoot>
    Module->>Builder: TryRegister<EntitiesSubmissionScheduler>
    Module->>Builder: TryRegister<EntitiesDB>
    Module->>Builder: TryRegister<IEntityFactory>
    Module->>Builder: TryRegister<IEntityFunctions>
    Scope->>Context: Resolve when first requested
```

`TryRegister` 只保证“不覆盖同一服务键”，不保证替换其中一个注册就能替换整组对象。例如只预注册 `ISveltoWorldContext` 时，模块仍可能创建默认 `SveltoWorldContext`，并让 `EnginesRoot`、Scheduler、DB、Factory 和 Functions 继续从具体 context 解析。需要整体替换默认世界时，应在模块装配顺序中覆盖具体 context 及所有依赖映射，或提供一个统一的替代模块；不能把单个接口预注册视为整套 Svelto context 的替换开关。

---

## 5. 运行与释放

### 5.1 实体提交

`SveltoWorldContext.SubmitEntities` 只是薄封装：

```csharp
Scheduler.SubmitEntities();
```

在 Svelto 中，创建/删除/移动实体通常先进入待提交队列，再由 scheduler 统一提交。AbilityKit 将 scheduler 暴露到 DI 后，系统或 runtime 可以明确控制提交点。普通组件字段的 mapped query 原地写回不是结构变更，Shooter 不会为每次字段更新调用提交；把两种写入混为一谈会引入多余同步点。

```mermaid
flowchart LR
    Runtime[Simulation Runtime] --> Factory[IEntityFactory BuildEntity]
    Runtime --> Functions[IEntityFunctions]
    Factory --> Pending[Pending structural changes]
    Functions --> Pending
    Pending --> Submit[SubmitEntities]
    Submit --> DB[EntitiesDB visible state]
    DB --> Query[Systems / Snapshot builders]
```

### 5.2 释放顺序

`Dispose` 阶段：

1. 防止重复释放。
2. `EnginesRoot.Dispose()`。
3. `Scheduler.Dispose()`。

`ThrowIfDisposed` 保证释放后不能再提交实体。

当前释放顺序是 `EnginesRoot.Dispose()` 后 `Scheduler.Dispose()`，中间没有逐步异常隔离；若 root 释放抛错，scheduler 的释放可能被跳过。该顺序是源码事实，不应外推为异常路径已完整闭合。

---

## 6. Shooter 生产接入

### 6.1 实体布局与所有权

Shooter 没有把 Svelto 对象直接散落给所有玩法服务。`ShooterSveltoEntityLayout` 固定 descriptor/group，`ShooterEntityManager` 再维护 player、projectile、enemy 的 ID 集合和容量约束，成为创建、删除和按 ID 查询的业务所有者。

```mermaid
flowchart TB
    Runtime[Shooter runtime] --> Manager[ShooterEntityManager]
    Manager --> Layout[Shooter descriptors and groups]
    Manager --> Factory[IEntityFactory]
    Manager --> Functions[IEntityFunctions]
    Manager --> Ids[Player projectile enemy ID sets]
    Factory --> Pending[Pending structural changes]
    Functions --> Pending
    Manager --> DB[EntitiesDB mapped queries]
```

这些 ID 集合是 Shooter 的业务索引，不是 Svelto DB 的替代品。结构操作需要同时维护 Svelto 实体与集合；容量达到上限时，调用方还要遵守 Shooter 自己的拒绝或截断语义，不能只根据 DB 是否可创建来判断成功。

### 6.2 结构变更批处理

`ShooterEntityManager` 使用 `_structuralChangeDepth` 和 `_hasPendingStructuralChanges` 合并嵌套结构操作：

1. `BeginStructuralChanges` 增加深度。
2. 批处理中创建或删除只标记 pending。
3. `EndStructuralChanges` 减少深度；最外层结束时统一 `SubmitEntities`。
4. 非批处理路径的结构操作直接提交。

```mermaid
stateDiagram-v2
    [*] --> Immediate
    Immediate --> Batched: BeginStructuralChanges
    Batched --> Batched: nested begin or structural mutation
    Batched --> Batched: nested end
    Batched --> Immediate: outermost end and submit
    Immediate --> Immediate: mutation and immediate submit
```

该 API 不是严格配对验证器：深度已经为 0 时调用 `EndStructuralChanges` 仍会走直接提交，不会抛出未配对错误。因此调用方仍需用 `try/finally` 保证批处理边界，测试也不应依赖错误配对自动失败。

### 6.3 查询、快照与状态哈希

Shooter 的 snapshot/hash 直接从 `EntitiesDB` 读取组件，但不会把 collection 原始遍历顺序当作确定性保证。`ShooterStateHasher` 为 player、projectile、enemy 构造稳定顺序，再将浮点值量化后进入 FNV 风格 hash。

```mermaid
flowchart LR
    DB[EntitiesDB collections] --> Order[ShooterSnapshotOrderBuffer]
    Order --> Stable[Stable entity order]
    Stable --> Quantize[Quantize floating values]
    Quantize --> Hash[State hash]
    Stable --> Snapshot[Packed or pure-state snapshot]
```

因此，新增 group、改变实体布局或修改 snapshot 字段时，需要同时复核排序键、量化规则、hash 字段和恢复测试。Svelto collection 在一次运行中的可遍历性，不等于跨运行、跨端或回滚重演的稳定顺序契约。

---

## 7. 设计约束与扩展点

| 维度 | 约束或扩展边界 |
|------|----------------|
| 世界所有权 | `SveltoWorldContext` 是世界级单例，不应跨世界共享 |
| 结构写入 | 创建、删除、移动实体后需要提交；普通组件 mapped write 不需要结构提交 |
| 查询职责 | `EntitiesDB` 用于查询，不替代 Factory/Functions 做结构变化 |
| 注册替换 | 替换完整 context 时必须处理具体类型和全部派生服务映射 |
| 布局 | descriptor/group 由玩法层定义，和 AbilityKit world/entity 不一一映射 |
| Engine | 模拟逻辑可通过 `EnginesRoot.AddEngine` 注册，并服从 root 生命周期 |
| Snapshot | 从 DB 读取时必须建立显式稳定顺序和量化规则 |
| 性能 | 批量结构变化应合并提交，并避免热路径分配和跨 group 随机访问 |

### 7.1 Ability Template 的采用边界

`com.abilitykit.ability.template` 是可独立装配的平面技能战斗模板，是该适配层的消费者，不是核心包的替代，也不依赖 MOBA Demo。项目接入和平台验证范围由[包使用指南](../../../Unity/Packages/com.abilitykit.ability.template/Documentation~/README.md)维护。2026-12-08 局部核校：.NET 独立消费测试和隔离的 Windows x64 IL2CPP Player 均覆盖投射物命中、区域、Buff 到期和包外效果。

后续沿三条边界扩展：

1. **默认玩法**：模板拥有默认装配、内容校验和行为验收。角色和弹体由 Svelto 保存，区域和 Buff 由同一世界的效果阶段持有，不做镜像。现有包外入口只解析一次脉冲如何应用指定状态；不暴露可变世界，也不把它称为通用效果注册。未知区域或效果在装配时拒绝。
2. **计算适配**：弹体与区域共用二维网格，只索引角色中心和 Svelto 稠密位置，不持有第二份角色状态。角色创建/移除时失效，下次需要时重建；现版本没有位置写入入口，未来接入移动须同时设计索引更新。弹体扩大查询包围盒覆盖普通碰撞半径，大体积或越界角色另行保留；范围过大或候选密度过高时直接全扫，不截断。全扫对照覆盖命中、生命、Buff 和扩展效果顺序。
3. **宿主与验证**：模板不持有传输、Unity 对象或同步时钟。先验证同一配置在 .NET 无头与 Unity IL2CPP 的独立消费，以及换配置、外部程序集扩展两种路径。后续若接入同步，状态同步导入与帧同步输入重演分别验收，不改写共享玩法，也不互用恢复语义。

2026-12-08 本机合成探针（2,048 单位、预热 200 步、每轮采样 500 步），不是发布基线：

- Windows/.NET 10 静态完整 `Step()`：128 个未命中弹体 P95 从全扫约 0.93–1.18 ms 降至 0.06–0.09 ms；128 个稀疏周期区域从约 1.33–1.57 ms 降至 0.08–0.10 ms。单位高度聚集时回退全扫，未见稳定收益。
- Windows x64 IL2CPP Player：128 个静态稀疏周期区域的完整 `Step()` P95 为 0.067 ms、P99 为 0.089 ms。此处只测索引模式，不用于推导 Player 提速比。
- Windows/.NET 10 移动探针：通过测试夹具更新 Svelto 位置后显式失效，下一次查询重建索引；移动单位进入并离开区域时，24 步 Buff 状态与全扫一致。每步 2,046 单位跨格、128 个稀疏脉冲时，位置写入加 `Step()` 的 P95 为索引约 0.072–0.074 ms、全扫约 1.31–1.41 ms。8 个区域时两轮差异较大，不据此设生产阈值。没有生产移动 API，未测真实移动或 Player 内的移动更新。

当前建议保留单线程索引与全扫回退，不引入 Jobs/Burst。先接入正式移动时序，用代表关卡在目标 Player 复验低查询量和密集负载，再决定是否需要增量索引或并行计算。

---

## 8. 验证证据与成熟度

| 证据 | 入口 | 覆盖范围 |
|------|------|----------|
| .NET 编译 | `dotnet build src/AbilityKit.World.Svelto/AbilityKit.World.Svelto.csproj -c Release` | package-linked 适配层、World.DI 和 thirdparty Svelto 依赖 |
| World 模块测试 | `src/AbilityKit.Demo.Shooter.Runtime.Tests/Worlds/ShooterWorldModuleTests.cs` | Shooter world 模块装配和 Svelto 服务解析 |
| Gameplay scenario 测试 | `src/AbilityKit.Demo.Shooter.Runtime.Tests/Gameplay/ShooterSveltoGameplayScenarioRunnerTests.cs` | Svelto 场景运行和玩法结果 |
| Snapshot/hash/恢复测试 | `src/AbilityKit.Demo.Shooter.Runtime.Tests` 下 snapshot、reconciliation、rollback 与 protocol 测试 | 稳定排序、状态 hash、恢复和确定性集成证据 |

当前基础 `com.abilitykit.world.svelto` 适配层未发现独立单元测试工程；现有强证据主要来自 Shooter 集成测试，不能等同于所有模块注册替换、释放后访问和 Svelto 升级兼容性都已被隔离验证。后续应为 `TryRegister` 组合、`EntitiesDB` 上游接口来源、重复 Dispose/提交和结构批处理配对增加聚焦契约测试。

本次 `AbilityKit.World.Svelto` Release 构建为 0 警告、0 错误。证据分层如下：

| 等级 | 当前证据 | 结论与限制 |
|------|----------|------------|
| E0 | context/module 与第三方接口源码 | 可确认 `entitiesForTesting` 来源、注册键和释放顺序 |
| E1 | Shooter group、entity manager、snapshot/hash 消费 | 证明项目采用，不代表公共适配层契约 |
| E2 | Svelto .NET Release 构建通过，0 警告、0 错误 | 证明当前依赖组合可编译 |
| E3 | Shooter 有相邻集成测试；适配层无独立专项测试 | 不能外推替换注册、异常释放或升级兼容性 |
| E4 | 无适配层独立 artifact | 不声明大规模运行和长期资源稳定性 |
| E5 | 未发现 Svelto 适配专项 gate | 消费者 gate 不自动保护第三方内部接口 |

规范目标是为整组 Svelto 服务提供单一可替换注册入口，并把 `EntitiesDB` 的上游依赖封装在有版本契约的 adapter 后；在实现前，只覆盖 `ISveltoWorldContext` 不能被描述为替换了完整 Svelto world。

---

## 9. 关联文档

- [ECS 核心概念](./01-ECSCoreConcepts.md) - ECS 抽象基础
- [Entitas 实现](./02-EntitasImplementation.md) - Entitas 版世界生命周期
- [查询与遍历](./05-QueryAndTraversal.md) - 多 ECS 查询策略对比
- [Shooter Runtime、Svelto 装配与恢复边界](../09-ImplementationExamples/Shooter/01-RuntimeSveltoSimulation.md) - Shooter 运行时装配与结构提交
- [Shooter Snapshot、Hash 与同步模型](../09-ImplementationExamples/Shooter/02-SnapshotHashSync.md) - 确定性排序、hash 和同步消费

---

*文档版本：v3.0 | 最后更新：2026-08-16*
