# 5.2 对象池：Pools、PoolScope、ObjectPool 与配置化复用

> 本文从源码解释 AbilityKit Core 对象池。它不是简单的 `Rent/Return` 包装，而是一套包含全局门面、命名作用域、类型+Key 分池、弱表反向归还、生命周期钩子、配置仲裁和调试统计的复用体系。
>
> 文档类型：Canonical 设计 · 2026-11-27 部分核校：归还路径、锁与回调、批量清理、作用域关闭；其他配置与生产消费者证据未重验。独立接入见 [Core 包池化契约](../../../Unity/Packages/com.abilitykit.core/Documentation~/Pooling.md)。

---

## 1. 能力定位

对象池解决的是高频短生命周期对象反复分配导致的 GC 抖动问题。

在 AbilityKit 中，它主要用于：

- 事件参数、临时列表、快照列表等短生命周期运行时对象。
- 投射物、Buff、伤害事件、表现事件等频繁创建和归还的对象。
- 需要按战斗、场景、UI、功能域拆分生命周期的缓存对象。
- 编辑器或诊断工具读取对象池统计，定位池容量和泄漏风险。

它不适合：

- 生命周期很长、数量很少的对象。
- 状态清理成本高于重新创建成本的对象。
- 持有外部资源且销毁语义复杂的对象，除非明确实现 `onDestroy` 或 `IPoolable.OnPoolDestroy()`。

责任边界如下：

| 层级 | 应负责 | 不应由该层统一规定 |
|------|--------|--------------------|
| Core 框架 | 单池复用、容量、生命周期钩子、scope、反向归还与配置仲裁 | 哪些业务对象必须池化、战斗结束失效规则、跨线程租约协议 |
| Host / World 接入 | scope 的创建/销毁时机、主线程约束、诊断采样 | 猜测业务对象是否仍被外部引用 |
| 项目应用层 | 选择池化对象、状态清理、容量参数、租约所有权和性能基准 | 把对象池当通用对象仓库或生命周期替代品 |
| 示例 | 展示事件、流程节点和战斗对象的典型复用 | 规定所有游戏相同的 pool key、scope 名和容量 |

源码入口：

| 源码 | 作用 |
|------|------|
| `Unity/Packages/com.abilitykit.core/Runtime/Pooling/Core/Pools.cs` | 全局静态门面，默认使用 `PoolRegistry.Global` |
| `Unity/Packages/com.abilitykit.core/Runtime/Pooling/Core/PoolRegistry.cs` | 管理全局 scope、命名 scope、配置 provider 和调试快照 |
| `Unity/Packages/com.abilitykit.core/Runtime/Pooling/Core/PoolScope.cs` | 一个作用域内的一组池，负责生命周期和配置解析 |
| `Unity/Packages/com.abilitykit.core/Runtime/Pooling/Core/PoolManager.cs` | 按 `(Type, PoolKey)` 保存池，并用 `ConditionalWeakTable` 记录对象归还句柄 |
| `Unity/Packages/com.abilitykit.core/Runtime/Pooling/Core/ObjectPool.cs` | 单个类型对象池，负责 Get/Release/Prewarm/Trim/Clear/Stats |
| `Unity/Packages/com.abilitykit.core/Runtime/Pooling/Core/PooledObject.cs` | `IDisposable` 归还句柄，用于 `using` 风格自动归还 |
| `Unity/Packages/com.abilitykit.core/Runtime/Pooling/Core/IPoolable.cs` | 对象池生命周期钩子 |
| `Unity/Packages/com.abilitykit.core/Runtime/Pooling/Config/PoolConfigCenter.cs` | 配置提供者仲裁、优先级、诊断报告 |
| `Unity/Packages/com.abilitykit.core/Runtime/Pooling/Config/PoolConfigModule.cs` | 字典式配置模块和 `PoolConfigBuilder` 构建器 |
| `Unity/Packages/com.abilitykit.core/Runtime/Pooling/Config/PoolItemConfig.cs` | 单个池的 enabled、capacity、prewarm、trim、neverTrim 配置 |
| `Unity/Packages/com.abilitykit.core/Runtime/Pooling/Config/PoolConfigRequest.cs` | 配置查询键：scopeName + elementType + PoolKey |
| `src/AbilityKit.Core/AbilityKit.Core.csproj` | `.NET` 工程直接编译 package 的非 Unity Runtime 源码，可验证对象池在纯 `.NET` 目标中的编译闭合 |
| `src/AbilityKit.Core.Tests/ObjectPoolTests.cs` | Core xUnit 契约测试，覆盖生命周期与复用、重复归还、引用身份和溢出销毁 |

---

## 2. 总体结构

```mermaid
flowchart TB
    Caller["调用方"] --> Pools["Pools 静态门面"]
    Pools --> Registry["PoolRegistry"]
    Registry --> Global["Global PoolScope"]
    Registry --> Named["Named PoolScope\\nBattle/UI/Scene"]

    Global --> ManagerA["PoolManager"]
    Named --> ManagerB["PoolManager"]

    ManagerA --> PoolA["ObjectPool<T>\\nType + PoolKey"]
    ManagerB --> PoolB["ObjectPool<T>\\nType + PoolKey"]

    PoolA --> Stack["Stack<T> inactive"]
    PoolA --> Stats["PoolStats"]
    PoolA --> Hooks["IPoolable + lifecycle delegates"]

    Registry --> Config["PoolConfigCenter"]
    Config --> Providers["IPoolConfigProvider list"]
```

这个结构把三类问题分开：

| 层级 | 负责内容 |
|------|----------|
| `Pools` | 给调用方提供最短入口，默认走全局池 |
| `PoolRegistry` | 管理 scope 和配置 provider |
| `PoolScope` | 决定对象池生命周期边界，解析配置并创建池 |
| `PoolManager` | 管理 `(Type, PoolKey)` 到具体池的映射，支持按对象实例反向归还 |
| `ObjectPool<T>` | 单池 Get/Release/Trim/Prewarm/Clear 和统计 |

---

## 3. 最短使用路径

源码中的真实 API 使用 `Get`/`Release`，不是传统示例里的 `Rent`/`Return`。

```csharp
var evt = Pools.Get(
    createFunc: () => new DamageEvent(),
    onRelease: e => e.Reset(),
    defaultCapacity: 32,
    maxSize: 256);

evt.AttackerId = attackerId;
evt.TargetId = targetId;
evt.Value = damage;

Pools.Release(evt);
```

也可以先拿到池对象：

```csharp
var pool = Pools.GetPool(
    createFunc: () => new DamageEvent(),
    onRelease: e => e.Reset(),
    defaultCapacity: 32,
    maxSize: 256);

var evt = pool.Get();
try
{
    evt.Value = 100;
}
finally
{
    pool.Release(evt);
}
```

如果希望作用域结束时归还，可以使用 `PooledObject<T>`：

```csharp
using var rented = Pools.GetPooled(() => new DamageEvent(), onRelease: e => e.Reset());
var evt = rented.Value;
evt.Value = damage;
```

`PooledObject<T>` 是 `readonly struct`，`Dispose()` 直接调用创建它的 `ObjectPool<T>.Release(Value)`。它没有已归还标记、租借代次，也不会清空 `Value`。使用单一局部 `using`，不要复制后分别释放或混用手动归还；参见[第 8 节](#8-poolmanager-的反向归还)。

---

## 4. Get 流程

`ObjectPool<T>` 用 `_syncRoot` 保护空闲栈、计数和引用标记。工厂及生命周期回调在池锁外同步执行；锁保护单池状态，不串行化业务回调。

```mermaid
flowchart TB
    Start["锁内记获取尝试"] --> Has{有空闲对象?}
    Has -->|是| Pop["锁内弹栈、记命中并标记转换"]
    Has -->|否| Miss["锁内记未命中"]
    Miss --> Create["锁外调用工厂；失败或空值则抛出"]
    Create --> Created["锁内记创建并标记转换"]
    Pop --> Get["锁外依次调用 OnPoolGet / onGet"]
    Created --> Get
    Get -->|成功| Return["解除转换并返回"]
    Get -->|失败| Destroy["销毁对象，传播原异常或聚合清理异常"]
```

获取回调失败时，池不会把半初始化对象压回空闲栈，也不会交付给调用方。销毁失败会和获取异常一起传播，已记录的尝试、创建和销毁统计不会回滚。

---

## 5. Release 流程

归还路径会先清理对象状态，再决定入栈还是销毁。

```mermaid
flowchart TB
    Start["拒绝空值；锁内检查并标记转换"] --> Release["锁外依次调用 OnPoolRelease / onRelease"]
    Release -->|失败| Retry["撤销转换标记，归还责任仍在调用方"]
    Release -->|成功| Full{空闲加预留已达上限?}
    Full -->|是| Destroy["锁内提交溢出计数，锁外销毁"]
    Full -->|否| Push["锁内入栈并解除转换"]
```

区分两个失败阶段：归还清理抛错时，不入栈、不销毁，调用方仍负责对象；溢出销毁抛错时，销毁已提交，不应重试归还。`OnPoolDestroy()` 与选项 `onDestroy` 都会获得执行机会；两者均抛错时会聚合。销毁计数表示池已提交移除或销毁，不证明外部资源都已释放。

---

## 6. IPoolable 生命周期

`IPoolable` 是对象自己感知池生命周期的方式：

```csharp
public interface IPoolable
{
    void OnPoolGet();
    void OnPoolRelease();
    void OnPoolDestroy();
}
```

它和委托生命周期共同生效：

```mermaid
sequenceDiagram
    participant Pool as ObjectPool<T>
    participant Obj as T/IPoolable
    participant Delegate as lifecycle delegates

    Pool->>Obj: OnPoolGet()
    Pool->>Delegate: onGet(obj)
    Note over Obj,Delegate: 调用方使用对象
    Pool->>Obj: OnPoolRelease()
    Pool->>Delegate: onRelease(obj)
    alt 池满、Clear(destroy) 或 Trim 销毁
        Pool->>Obj: OnPoolDestroy()
        Pool->>Delegate: onDestroy(obj)
    end
```

`Prewarm` 在锁内预留空闲槽位，在锁外调用工厂及归还回调，再提交空闲对象。显式预热失败会释放未完成预留、销毁当前初始化失败对象，并保留之前成功入栈的对象；构造预热失败还会清理此前已经入栈的批次。

推荐分工：

| 位置 | 推荐职责 |
|------|----------|
| `OnPoolGet()` | 重置运行态标记、重新启用对象 |
| `onGet` | 注入外部上下文或统计埋点 |
| `OnPoolRelease()` | 清空引用、重置字段、防止旧状态污染下次使用 |
| `onRelease` | 模块级清理、列表 Clear、解绑外部关系 |
| `OnPoolDestroy()` / `onDestroy` | 释放非托管资源、断开最终引用 |

---

## 7. Scope 与 PoolKey

`PoolScope` 用来表达“这一组池一起创建、一起清理”。例如：

```csharp
var battleScope = Pools.GetOrCreateScope("Battle:1001");
var projectile = battleScope.Get(
    key: new PoolKey("Projectile.Fast"),
    createFunc: () => new ProjectileEntity(),
    defaultCapacity: 128,
    maxSize: 512);

battleScope.Release(new PoolKey("Projectile.Fast"), projectile);
```

作用域设计：

```mermaid
flowchart LR
    Registry["PoolRegistry"] --> Global["Global scope\\ndestroyOnDispose=false"]
    Registry --> Battle["Battle scope\\ndestroyOnDispose=true"]
    Registry --> UI["UI scope\\ndestroyOnDispose=true"]

    Battle --> ProjectileFast["(ProjectileEntity + Fast key)"]
    Battle --> ProjectileSlow["(ProjectileEntity + Slow key)"]
    UI --> FloatingText["(FloatingText + Default key)"]
```

同一个类型可以通过不同 `PoolKey` 拆成多个池。适合以下情况：

- 同一类型对象有不同容量和清理策略。
- 同一类型对象用于不同玩法域，不希望互相争抢池容量。
- 需要按配置区分默认容量、最大容量、裁剪策略。

---

## 8. PoolManager 的反向归还

`PoolManager` 有一个关键细节：`ConditionalWeakTable<object, ReleaseHandle>`。

当池被 `RegisterForObjectRelease` 注册后，`PoolManager` 会向池追加一个 `onGet`：

```mermaid
sequenceDiagram
    participant Scope as PoolScope
    participant Manager as PoolManager
    participant Pool as ObjectPool<T>
    participant Table as ConditionalWeakTable
    participant Obj as rented object

    Scope->>Manager: RegisterForObjectRelease(pool)
    Manager->>Pool: AppendOnGet(obj => update release handle)
    Pool->>Obj: Get()
    Pool->>Table: obj -> handle(pool.Release)
    Scope->>Manager: TryRelease(object obj)
    Manager->>Table: lookup obj
    Table-->>Manager: ReleaseHandle
    Manager->>Pool: Release((T)obj)
```

这就是 `Pools.TryRelease(object)` 能工作的基础。事件系统发布后自动释放事件参数时，会调用 `Pools.TryRelease(boxed)`。只要对象是从已注册池里取出的，弱表里通常能找到对应池的归还句柄。

三种入口的路由不同，不能混作归还权证明：

| 入口 | 目标池 | 注销或关闭后的边界 |
| --- | --- | --- |
| 原池 `Release(T)` / `PooledObject<T>.Dispose()` | 调用者持有或句柄捕获的具体池 | 注销不撤销原池引用。句柄不会查新池，也不记录是否已归还。 |
| `scope.Release<T>(key, item)` | 当前 `(T, key)` 映射 | 注销后找不到池；同键重建后会命中新池，不应把旧租约交给它。 |
| `scope.TryRelease(object)` | 本管理器最近一次获取时登记的池 | 删除映射不删除弱表条目，仍开着的 scope 可能路由到旧池；scope 已释放时，包装入口先抛 `ObjectDisposedException`。 |

弱表登记不随归还消耗，不证明实例仍借出。引用检查只覆盖当前空闲及转换成员；同一实例被再次借出后，旧副本也可能通过检查并错误归还他人正在使用的对象。项目必须自己守住单次归还和关闭边界。

---

## 9. 配置中心

`PoolScope.GetPool` 不只是直接使用传入容量，它会构造 `PoolConfigRequest` 并查询 `PoolConfigCenter`。

```mermaid
flowchart TB
    Start["PoolScope.GetPool<T>"] --> Request["PoolConfigRequest\\nscopeName + typeof(T) + PoolKey"]
    Request --> Center["PoolConfigCenter.GetConfigOrDefault"]
    Center --> Providers["遍历 IPoolConfigProvider"]
    Providers --> Match{TryGetConfig 命中且 IsSpecified?}
    Match -->|否| Fallback["使用 fallback/default config"]
    Match -->|是| Winner["按 priority/registrationOrder 选 winner"]
    Winner --> Enabled{config.Enabled?}
    Fallback --> Enabled
    Enabled -->|否| Throw["Pool is disabled by config"]
    Enabled -->|是| Options["PoolOptions.FromConfig"]
    Options --> Manager["PoolManager.GetOrCreate"]
```

仲裁规则：

| 规则 | 说明 |
|------|------|
| 优先级更高者胜出 | `PoolConfigProviderInfo.Priority` 数值越大越优先 |
| 优先级相同时后注册者胜出 | `RegistrationOrder` 更大者覆盖旧 provider |
| 同一 provider 实例重复注册 | 不新增记录；返回的 registration 仍可尝试注销该实例 |
| 可输出冲突报告 | `TryGetConfigReport` 会返回所有候选和最终 winner，并为候选集合分配 List |
| 可输出快照 | `TryGetConfigSnapshot` 返回最终配置和来源 provider |

这套配置链让框架可以在不改调用点的情况下，按包、模块、场景或调试工具统一调整池容量。

`PoolConfigModule` 是内置的字典式 provider。`PoolRegistry.RegisterConfigModule` 会创建 `PoolConfigBuilder`，让外部模块用强类型方式声明配置：

```csharp
PoolRegistry.RegisterConfigModule(
    builder => builder
        .Add<DamageEvent>(defaultCapacity: 64, maxSize: 256, prewarmCount: 64)
        .Add<ProjectileEvent>("Battle", "FastProjectile", defaultCapacity: 128, maxSize: 512),
    defaultScopeName: "Global",
    moduleName: "CombatRuntime",
    source: "com.abilitykit.combat",
    priority: 100);
```

配置请求的键是 `PoolConfigRequest(scopeName, typeof(T), key)`。`scopeName` 为空时会归一化为 `Global`，`PoolKey` 为空时会归一化为 `PoolKey.Default`，因此同一个类型在不同 scope 或不同 key 下可以拿到不同配置。

`PoolOptions.FromConfig` 还有一个容易忽略的细节：它会把 `ObjectPoolOptions.DefaultCapacity` 设置为 `Math.Max(config.DefaultCapacity, config.PrewarmCount)`。因为 `ObjectPool<T>` 构造函数会执行 `Prewarm(options.DefaultCapacity)`，所以配置里的 `prewarmCount` 实际通过扩大初始容量影响预热数量。`PoolItemConfig` 中 `prewarmCount < 0` 时会回落到 `defaultCapacity`。

配置只在同一 scope 中首次创建 `(Type, PoolKey)` 池时决定 options。后续 `GetPool` 即使传入不同委托、容量或命中新 provider，`PoolManager.GetOrCreate` 仍返回已有池，新的 options 不会热更新现有实例。配置 provider 查询在 `PoolConfigCenter` 的全局锁内执行，provider 异常会向调用方传播；provider 回调中重入配置中心或修改 provider 集合会增加锁内语义复杂度，不应把 provider 当作任意业务回调。

---

## 10. Prewarm、Trim 与 Clear

对象池提供三类容量操作：

| API | 行为 |
|-----|------|
| `Prewarm(int count)` | 预创建对象并放入 inactive stack，直到达到指定数量或 `maxSize` |
| `Trim()` / `Trim(policy)` | 按裁剪策略移除一部分 inactive 对象 |
| `ForceTrim(policy)` | 强制按传入策略裁剪，即使池本身配置为 never trim 也会尝试 |
| `Clear(bool destroy)` | 清空 inactive 对象；`destroy=true` 时执行销毁钩子 |

典型流程：

```mermaid
flowchart TB
    SceneLoad["战斗/场景加载"] --> Prewarm["Prewarm 常用对象"]
    Running["运行中"] --> GetRelease["Get/Release 高频复用"]
    Pressure["内存压力或场景切换"] --> Trim["TrimAll / ForceTrimAll"]
    End["战斗/场景结束"] --> Dispose["PoolScope.Dispose"]
    Dispose --> Clear{destroyOnDispose?}
    Clear -->|true| Destroy["ClearAll destroy=true"]
    Clear -->|false| Drop["ClearAll destroy=false"]
```

`PoolRegistry.DestroyScope(name, destroy)` 会移除命名 scope 并调用 `scope.Dispose(destroy)`。Dispose 后的 `PoolScope` API 会抛 `ObjectDisposedException`。全局 scope 不会被移除，销毁全局 scope 时只会清空其中的池；registry 级 `ClearAll` 也只是清空各 scope 的池，不会移除命名 scope。

裁剪策略由 `PoolTrimPolicy.ResolveTargetInactiveCount(defaultCapacity)` 决定：未指定策略时保留 `defaultCapacity`，`KeepNone` 会裁到 0，`KeepAll` 和 `KeepDefaultCapacity` 在当前实现中都会至少保留 `defaultCapacity` 且没有上限。`ObjectPool<T>.Trim()` 会尊重 `NeverTrim`，`ForceTrim(policy)` 则绕过 `NeverTrim` 判断，按传入策略强制裁剪 inactive 对象。

---

## 11. 统计与调试

`ObjectPool<T>.Stats` 包含创建、获取、释放、命中、未命中、溢出销毁、裁剪、清理等计数。编辑器下还可以读取 `PoolDebugSnapshot`。

```mermaid
flowchart LR
    ObjectPool["ObjectPool<T>"] --> Stats["PoolStats"]
    PoolManager --> Snapshot["PoolDebugSnapshot"]
    PoolScope --> ScopeSnapshots["GetDebugSnapshots"]
    PoolRegistry --> AllSnapshots["GetDebugSnapshots scopeName"]
```

这些数据能回答：

- 池是否频繁 miss，说明默认容量太小或预热不足。
- 是否频繁 overflow destroy，说明最大容量太小或归还节奏异常。
- active 峰值是否明显高于预期，说明对象生命周期可能泄漏。
- trim/clear 是否发生在错误时机，导致后续重新创建。

---

## 12. 与事件系统的关系

事件系统有两处依赖池化：

```mermaid
flowchart TB
    EventDispatcher --> SnapshotPool["Channel<TArgs> snapshot List pool"]
    EventDispatcher --> AutoRelease["Publish autoReleaseArgs"]
    SnapshotPool --> ObjectPoolList["ObjectPool<List<Listener<TArgs>>>"]
    AutoRelease --> PoolsTryRelease["Pools.TryRelease(object)"]
    PoolsTryRelease --> PoolManager["ConditionalWeakTable release handle"]
```

这意味着：

- 多监听者事件派发时，临时 snapshot 列表不会每次分配新列表。
- 池化事件参数可以在发布后自动归还。
- 监听者如果需要跨帧保存事件内容，必须复制字段，不能长期持有池化事件对象引用。

---

## 13. 线程、重入与失败边界

| 边界 | 当前事实 |
|------|----------|
| 单池并发 | 栈、统计、容量预留和引用标记受 `_syncRoot` 保护；用户工厂与生命周期回调在池锁外执行，可能并发 |
| 管理层并发 | `PoolManager` 锁保护池登记，延迟构造及批量回调在管理器锁外执行；`PoolScope` 的使用与释放须由宿主协调，不承诺关闭屏障 |
| 回调重入 | 可以操作其他对象，但会改变之后可见的栈和统计；启用引用检查时，同一对象在获取、归还或销毁转换中不能再次归还 |
| 异常传播 | create、get/release/destroy、config provider 异常通常直接传播；对象位置与统计不会事务回滚 |
| 重复归还检查 | `CollectionCheck=true` 时所有构建都会按引用身份检查空闲和转换集合；不识别历史租约代次、归还者或对象来源 |

默认工程策略应是按世界或主线程串行操作管理层，把回调写成短小、可重复且不抛异常的状态重置逻辑。需要跨线程租借时，应在外层建立明确的调度和所有权协议，并单独验证 manager 与 scope 生命周期，而不能只依据 `ObjectPool<T>` 内部存在锁。

### 13.1 批量清理的提交边界

| 范围 | 先提交什么 | 遇错如何推进 |
| --- | --- | --- |
| 单池 `Clear(true)` / `Trim` / `ForceTrim` | 锁内摘除整批选定的空闲对象，标记转换并更新计数；锁外按摘除顺序销毁 | 尝试该批全部对象。销毁回调中新归还的其他对象不属于本批，不强制回收借出对象 |
| `PoolManager.ClearAll` / `TrimAll` / `ForceTrimAll` | 锁内取池登记快照；只有 `ClearAll` 会同时移除映射 | 锁外尝试该批全部登记，再传播异常；回调中新登记的池不被纳入本批 |
| `PoolRegistry.ClearAll` | 快照命名作用域（可排除 `Global`），不注销或关闭它们 | 跳过已释放的作用域；某个作用域清理失败不会阻止尝试其他作用域 |

每层完成遍历后传播唯一异常或聚合多个异常，不撤销已提交的移除；销毁异常不是“没有清理”的信号。`Clear(false)` 只丢弃空闲引用，不调用销毁回调。

### 13.2 作用域关闭不是池失效

`PoolScope.Dispose()` 先标记关闭，再按构造选项清理；即使清理失败，`IsDisposed` 仍为真，第二次 `Dispose()` 不重做清理。已有 `ObjectPool<T>` 引用仍能直接 Get/Release，已借出对象不会被收回。重建同名作用域或同键池不会转移旧归还责任。

宿主应先停止新借出并协调活动使用方，再通过原路径归还，最后释放作用域并丢弃旧引用。若旧池仍有晚到归还，不能假设它已被关闭，也不能交给新池；需由宿主为旧池和资源定义收尾策略。独立接入和排错见 [Core 包的关闭顺序](../../../Unity/Packages/com.abilitykit.core/Documentation~/Pooling.md#关闭顺序与晚到归还)。

---

## 14. 边界判断

### 14.1 以为 `Pools.Release(obj)` 可以归还任何对象

`PoolScope.Release(object)` 查本 scope 的弱表；没有记录时抛异常，`TryRelease(object)` 返回 `false`。`Try` 只表示查找失败可用布尔值处理，目标池校验或回调异常仍传播。泛型版本按当前键路由，不检查对象是否来自目标池。

### 14.2 只清字段，不清引用

池化对象最容易出现旧引用污染。`OnPoolRelease()` 或 `onRelease` 应清掉集合、引用、回调和外部句柄。

### 14.3 所有对象都池化

池化有复杂度成本。低频、长生命周期、状态复杂的对象直接创建更清晰。

### 14.4 忽略作用域

全局池适合跨场景复用的底层对象。战斗、UI、场景可采用隔离 scope 管理空闲对象；宿主仍需先结束对象使用并收回租约，释放作用域不能代替业务退出。

### 14.5 配了 prewarmCount 却以为它独立于 defaultCapacity

当前配置转换会把 `DefaultCapacity` 提升到 `Max(DefaultCapacity, PrewarmCount)`，而构造池时会按 `DefaultCapacity` 预热。因此 `prewarmCount` 的效果是提高初始预热数量，同时也影响未指定裁剪策略时的保留基线。

### 14.6 把 `PooledObject<T>` 当作可复制的幂等句柄

每个副本都可对同一 `Value` 调用 `Release`。引用检查只能拒绝仍空闲或正在转换的对象，不能防止旧副本在对象再次借出后误还；关闭检查时还可能重复入栈。使用单一局部 `using`，不要把副本当独立租约。

### 14.7 认为移除池会让旧对象无法归还

manager 映射被移除不撤销旧池引用或弱表登记；释放 scope 则会关闭 scope 包装入口。按[第 8 节的路由表](#8-poolmanager-的反向归还)判断旧租约应由谁收尾，不要用同键查找代替原池归还。

---

## 15. 生产证据与测试成熟度

| 证据 | 当前结论 |
|------|----------|
| `.NET` 编译 | `dotnet build src/AbilityKit.Core/AbilityKit.Core.csproj -c Release` 可验证 package 非 Unity Runtime 源码和对象池依赖在 `net10.0` 下编译闭合；不验证生命周期、并发或 Unity Player 条件编译行为 |
| Flow、Pipeline、FrameSync rollback | 多个运行时直接用 Core 池复用流程节点、阶段执行器和回滚临时对象，证明池是共享生产基础设施 |
| Combat 与 Demo | Targeting、Projectile、Motion、MOBA runtime、Shooter view 等存在直接池化调用，覆盖全局池、显式 `ObjectPool<T>` 和生命周期委托 |
| `FoundationStarter.cs` | 提供 Core 对象池的可执行最小样例 |
| `PoolConfigSample.cs` | 覆盖配置 module、override provider、snapshot/report 和命名 scope，可作为配置链样例证据 |
| `ObjectPoolTests.cs` | 2026-08-16 聚焦执行 4/4 通过；直接覆盖 get/release 生命周期和复用、所有构建中的重复归还拒绝、引用身份比较及 max-size 溢出销毁；属于 E3 Core 契约证据 |

2026-11-27 重跑 `core-stability` → `Core tests and Public API compatibility` 单步，Core 工程共 538 项通过。池化断言覆盖归还失败后重试、单池和跨池清理遇错继续、回调中新归还不纳入批次，以及 `PoolScope.Dispose` 抛错仍关闭包装入口且不补清；不把 538 项全视为池化用例。并发关闭、跨线程业务所有权、Unity/IL2CPP 与真实项目收尾未验。

---

## 16. 源码阅读路径

1. `Pools.cs`：全局门面的 API 视图。
2. `PoolScope.cs`：scope、config 和 `PoolKey`。
3. `ObjectPool.cs`：`Get()`、`Release()`、`Prewarm()`、`Trim()` 的池对象生命周期。
4. `PoolManager.cs`：对象实例如何通过 `TryRelease(object)` 反向归还。
5. `PoolConfigCenter.cs` 与 `PoolConfigModule.cs`：配置 provider 的优先级、注册顺序、强类型配置构建和诊断报告。

---

## 17. 和其他文档的关系

- [事件系统](./01-EventSystem.md)：事件参数自动释放和 snapshot 列表池化都依赖本模块。
- [定时器框架](./03-TimerFramework.md)：调度器当前使用任务对象和内部数组列表，未来若需要高频任务复用，可接入本池化体系。
- [配置系统](./04-ConfigurationSystem.md)：池化配置 provider 是运行时配置思想在 Core 层的一个轻量版本。
- [投射物系统](../08-GameplayModules/04-ProjectileSystem.md)：投射物是最典型的短生命周期高频对象，适合按战斗 scope 管理。

---

文档类型：Canonical 设计 | 事实基线：2026-11-27 局部核校，范围见篇首 | 证据等级：E0 源码、E3 本轮 .NET 局部契约；历史 E2 见第 15 节，未新增 E4/E5

*文档版本：v3.3 | 最后更新：2026-11-27*
