# Continuous 框架接口设计：IContinuous、IContinuousManager 与运行时模型

> 文档类型：Canonical 设计（Continuous 公共契约与应用组合边界）
> 事实基线：2026-11-30 局部核校公共接口、配置、状态与策略边界（§3、§4.1–4.3）及设计约束与扩展面（§8）；MOBA 应用组合沿用 2026-11-29 核校范围，默认管理器失败与清理及 Behavior 协作沿用 2026-11-27 核校范围。未重验完整宿主和恢复链。
> 文档版本：v3.11
>
> 本文以独立包 `Unity/Packages/com.abilitykit.continuous/Runtime/` 为事实基线，解释 Continuous 的最小接口、默认管理器、准入与生命周期扩展点，并说明 MOBA 应用层如何在其上组合 stack/periodic/cue/tag/modifier 等领域模型。五种模型是参考应用组合，不是公共包强制提供的统一业务运行时。

---

## 1. 设计目标

Continuous 框架解决的核心问题是：**如何统一管理所有具有"持续时间、可中断/可暂停"特征的游戏对象**。

这类对象在 MOBA 中大量存在：Buff、被动技能、移动增益、光环效果、持续伤害、召唤物等。它们有共同的生命周期外壳，但具体行为差异巨大。Continuous 公共包不实现具体 Buff、技能或运动规则，但已经提供通用管理逻辑：

- **生命周期管理**：注册、激活、暂停、恢复、结束、中断与注销。
- **通用索引**：按 owner 保存持续体，维护注册顺序和活跃集合，提供批量操作与快照查询。
- **横切扩展**：准入策略和生命周期 Binder；注册阶段 Binder 失败时回滚管理器状态并执行补偿通知。
- **配置能力**：最小配置和 tag/mutex/duration/hierarchy/stack 可选接口。

Tick、周期处理、Modifier 投影、表现 Cue、标签驱动暂停/终止和具体 runtime 状态同步不由默认管理器自动完成，仍需领域宿主实现。

### 1.1 职责归属

| 层级 | 稳定职责 | 不承诺的内容 |
|------|----------|--------------|
| Continuous 框架 | 生命周期协议、最小配置、owner 索引、默认管理器、准入策略和 Binder | Buff 叠层、周期伤害、属性投影、表现、领域 Tick 和完整回滚 |
| 项目应用层 | runtime 类型、固定 Tick、配置目录、投影/间隔处理、标签规则、同步和销毁顺序 | 应为领域副作用与失败补偿负责 |
| MOBA 示例 | `MobaContinuousManager` 及 Buff/Motion/Projectile 等 runtime 组合 | 是高接入参考，不是所有项目必须继承的 Battle Application Runtime |

---

## 2. 源码入口

公共表项均相对 `Unity/Packages/com.abilitykit.continuous/`；MOBA 表项均相对 `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/`。

| 类型 | 源码 | 说明 |
|---|---|---|
| 核心接口 | `Runtime/Contracts/IContinuous.cs` | 持续体接口 |
| 配置接口 | `Runtime/Contracts/IContinuousConfig.cs` | 最小配置 + 可选扩展 |
| 管理器接口 | `Runtime/Contracts/IContinuousManager.cs` | 生命周期管理器接口 |
| 核心类型 | `Runtime/Contracts/ContinuousState.cs`、`Runtime/Contracts/ContinuousEndReason.cs` | 状态与结束原因枚举 |
| 策略与钩子 | `Runtime/Policies/ContinuousPolicies.cs` | 准入策略与生命周期钩子 |
| 默认实现 | `Runtime/Management/DefaultContinuousManager.cs` | 管理器默认实现 |
| moba.manager | `Application/Services/Continuous/Runtime/MobaContinuousManager.cs` | MOBA 业务实现 |
| moba.运行时基类 | `Application/Services/Continuous/Runtime/MobaContinuousRuntimeBase.cs` | MOBA 运行时基类 |
| moba.配置基类 | `Application/Services/Continuous/Config/MobaContinuousConfigBase.cs` | MOBA 配置基类 |
| 生命周期钩子 | `Application/Services/Continuous/Triggering/MobaContinuousLifecycleBinder.cs` | 绑定修改器到生命周期 |
| 间隔处理器 | `Application/Services/Continuous/Runtime/MobaContinuousTickProcessor.cs` | 驱动间隔效果 |
| 标签规则 | `Application/Services/Continuous/Tags/MobaContinuousTagRuleService.cs` | 标签驱动的激活/暂停/终止 |
| 修饰器投影 | `Application/Services/Continuous/Modifiers/MobaAttributeContinuousModifierProjector.cs` | 属性修改器 |
| Buff 运行时 | `Application/Buffs/Runtime/BuffContinuousRuntime.cs` | Buff 的 Continuous 实现 |
| 移动运行时 | `Application/Services/Motion/MobaMotionContinuousRuntime.cs` | 移动源的 Continuous 实现 |
| MOBA 帧驱动 | `Application/Systems/Continuous/MobaContinuousTickSystem.cs` | 读取 World 步长，调用 MOBA Manager |
| MOBA Triggering 协作 | `Application/Services/Continuous/Triggering/` | OwnerBound Binder、间隔过程 Service/Runtime/Handler |
| Triggering 兼容能力 | `com.abilitykit.triggering/Runtime/RuntimeServices/Continuous/` | 保留的执行器、注册表与 `IContinuous` 适配器，不是 MOBA 主线 |
| Behavior 集成 | `com.abilitykit.behavior/Runtime/Runtime/BehaviorRuntime.cs` | BehaviorRuntime 实现 IContinuous |

---

## 3. 核心接口设计

### 3.1 IContinuous：最小生命周期接口

```csharp
public interface IContinuous
{
    // 配置（只读）
    IContinuousConfig Config { get; }

    // 状态查询
    ContinuousState State { get; }
    bool IsActive { get; }
    bool IsTerminated { get; }
    bool IsPaused { get; }
    float ElapsedSeconds { get; }

    // 生命周期操作
    void Activate();
    void Pause();
    void Resume();
    void End(ContinuousEndReason reason);
    void Abort(string reason);

    // 事件
    event Action<IContinuous, ContinuousEndReason> OnEnded;
}
```

实现 [`IContinuous`](../../../Unity/Packages/com.abilitykit.continuous/Runtime/Contracts/IContinuous.cs) 是接入前提，不等于已注册或通过准入。实例拥有状态和 `ElapsedSeconds`；接口不定义 `Tick`。终态写入后应发 `OnEnded`，默认管理器据此更新登记，不靠轮询状态发现结束。

### 3.2 IContinuousConfig：配置接口

```csharp
public interface IContinuousConfig
{
    string Id { get; }
    long OwnerId { get; }
    bool CanBeInterrupted { get; }
}
```

可选接口由实际消费者解释。`DefaultContinuousManager` 不因配置实现下列接口而自动启用关联规则：

| 接口 | 数据与消费边界 |
| --- | --- |
| `IDurationConfig` | `DurationSeconds` 以秒计，`null` 表示无限期；宿主或实例自行计时并结束。 |
| `ITagConfig` / `ITagContainer` | 提供 `Tags`、`PauseByTags`、`BlockByTags` 和匹配抽象；匹配语义归容器，暂停和阻止规则归显式策略或领域消费者。 |
| `IMutexConfig` | 提供 `MutexGroup` 和 `Priority`，不自动做同组拒绝或替换。 |
| `IHierarchyConfig` | 提供 `ParentId` 和 `CascadeOnExpire`，不建立父子索引，也不自动级联。 |
| `IStackConfig` | 提供可写的 `Stack` 和只读的 `MaxStack`，不自动合并、加层或封顶。 |

公共包当前没有 `IPeriodicConfig`。周期处理属于 MOBA 应用组合，其接口是 `IMobaContinuousPeriodicConfig`，字段为 `IntervalSeconds` 与 `IntervalEffectIds`，由 `MobaContinuousTickProcessor` 消费。其他项目可以定义不同的周期模型，无需兼容 MOBA 配置 DTO。

### 3.3 ContinuousState 与 ContinuousEndReason

```csharp
public enum ContinuousState
{
    Inactive,   // 未激活，不表示已销毁
    Activating, // 激活中
    Active,     // 运行中
    Paused,     // 已暂停
    Expired,    // 正常结束，不限于时长到期
    Aborted,    // 非正常结束（被中断）
}

public enum ContinuousEndReason
{
    Completed,   // 正常完成
    Interrupted,  // 被中断
    SourceEnded, // 关联来源已结束
    CleanedUp,   // 被清理
}
```

`ContinuousState` 表示实例状态，`ContinuousEndReason` 表示结束或注销通知的原因。枚举不定义完整的状态转换，也不证明实例已注销或外部资源已释放。具体映射由实例实现，例如 [MOBA 运行时基类](#62-mobacontinuousruntimebase运行时基类)。

---

## 4. IContinuousManager：生命周期管理器

### 4.1 管理器接口

```csharp
public interface IContinuousManager
{
    // 注册与注销
    bool Register(IContinuous continuous);
    void Unregister(IContinuous continuous, ContinuousEndReason reason = ContinuousEndReason.CleanedUp);

    // 状态转换
    bool TryActivate(IContinuous continuous);
    bool TryPause(IContinuous continuous);
    bool TryResume(IContinuous continuous);
    bool TryEnd(IContinuous continuous, ContinuousEndReason reason = ContinuousEndReason.Completed);
    bool TryInterrupt(IContinuous continuous, string reason);

    // 批量操作
    void InterruptAll(long ownerId, string reason);
    void PauseAll(long ownerId);
    void ResumeAll(long ownerId);

    // 查询
    IReadOnlyList<IContinuous> GetOwnerContinuous(long ownerId);
    IReadOnlyList<IContinuous> GetOwnerActiveContinuous(long ownerId);

    // 统计
    int ActiveCount { get; }
    int TotalCount { get; }
}
```

[`IContinuousManager`](../../../Unity/Packages/com.abilitykit.continuous/Runtime/Contracts/IContinuousManager.cs) 只定义单实例生命周期操作、按 owner 的查询与批量操作、活动及总数统计。策略/Binder 的增删、公开事件、`LastRejectReason`、全局查询和 `Clear` 属于 `DefaultContinuousManager`，不要求其他实现提供。`TotalCount` 是默认管理器登记条目数，不是仍持有领域资源的对象数。独立使用见[包内使用契约](../../../Unity/Packages/com.abilitykit.continuous/Documentation~/Usage.md#生命周期与所有者)。

### 4.2 准入策略（IContinuousAdmissionPolicy）

```csharp
public interface IContinuousAdmissionPolicy
{
    bool CanRegister(IContinuous continuous, IContinuousManager manager, out string? reason);
    bool CanActivate(IContinuous continuous, IContinuousManager manager, out string? reason);
}

```

默认构造没有附加策略，管理器仍检查基本前置条件。`AllowAllContinuousAdmissionPolicy.Instance` 是可显式选择的基础校验策略；`BlockByOwnerActiveTagsPolicy` 也是显式选配，它检查同一 owner 下其他活跃实例的 `ITagConfig.Tags` 是否匹配构造时传入的阻止标签集合，不读取候选的 `BlockByTags`，也不实现互斥组或持续暂停。

### 4.3 生命周期钩子（IContinuousLifecycleBinder）

```csharp
public interface IContinuousLifecycleBinder
{
    void OnRegistered(IContinuous continuous, IContinuousManager manager);
    void OnActivated(IContinuous continuous, IContinuousManager manager);
    void OnPaused(IContinuous continuous, IContinuousManager manager);
    void OnResumed(IContinuous continuous, IContinuousManager manager);
    void OnEnded(IContinuous continuous, ContinuousEndReason reason, IContinuousManager manager);
    void OnUnregistered(IContinuous continuous, ContinuousEndReason reason, IContinuousManager manager);
}
```

Binder 由装配方提供；`NullContinuousLifecycleBinder.Instance` 仅是可选的空实现。实例钩子和 Binder 通知不是同一层，结束与注销也不保证同时发生。

### 4.4 注册、结束与补偿边界

`DefaultContinuousManager` 维护 registered set、active set、注册顺序和 owner 索引。`TryActivate()` 会在对象尚未注册时先调用 `Register()`；对象通过 `OnEnded` 回调结束后，Manager 先移出 active set，通知 `OnEnded`，并在 `finally` 中执行 `Unregister()`。

注册补偿只覆盖 Binder 的注册通知：Manager 先建立索引和事件订阅，再按 Binder 快照通知；失败时撤销索引和订阅，按逆序补偿已尝试的 Binder（包括抛错项），不发送公开注销事件。公开 `OnRegistered` 位于这段补偿之后，订阅抛错不会撤回登记。宿主不能用“调用抛错”推断“没有注册”，也不能用重复注册补回遗漏的通知。详细调用约束见[包内失败契约](../../../Unity/Packages/com.abilitykit.continuous/Documentation~/Usage.md#失败与补偿)。

`Unregister()` 会先移除 Manager 内部状态，再调用 binder 和公开事件；这些回调抛错时，内部移除不会回滚。项目若在 binder 中操作属性、Trace、Cue 或外部实体，仍需定义幂等收尾和自己的补偿顺序。

### 4.5 查询租约、清理与失败矩阵

Manager 的不同查询返回值不是同一种所有权：`GetOwnerContinuous` 返回内部 owner list 的 `AsReadOnly` 包装，属于随 Manager 写入变化的 live view；`GetOwnerActiveContinuous`、`GetAllContinuous` 和 `GetAllActiveContinuous` 会创建快照列表。live view 不能跨 Manager 写入长期保存，也不能在枚举期间触发同 owner 注册或注销。Config 的 `OwnerId` 还必须在注册期间保持不可变；注销时 Manager 会读取当前 OwnerId，若配置已改值，旧 owner bucket 中的引用可能无法移除。

`Clear(CleanedUp)` 的语义只是逐个 `Unregister`。它不会调用 `End` 或 `Abort`，因此对象自身仍可能保持 Active，且 Manager 已经不再订阅其 `OnEnded`。它适合“外部已经终止对象后的索引清空”，不是统一 Shutdown。需要战局关闭时，应先按快照结束或中断对象，再确认终态，最后清理残留注册。

| 失败点 | Manager 已提交 | 未保证内容 |
|--------|----------------|------------|
| 注册准入拒绝或抛错 | 不新建登记 | 抛错时后续策略不执行，异常向外传播 |
| 激活准入拒绝或抛错 | 不执行激活；`TryActivate` 先前完成的自动注册保留 | 不保证外部策略无副作用 |
| Binder `OnRegistered` 抛错 | Manager 索引会回滚，并逆序尽力补偿已尝试 Binder | Binder 外部副作用不保证撤销；失败 Binder 自身也会收到补偿 |
| 公开 `OnRegistered` 抛错 | 注册、owner 索引与事件订阅已经生效 | 不回滚，也不执行 Binder 补偿 |
| 实例 `Activate/Pause/Resume` 抛错 | 可能已改变实例状态；本次索引更新尚未执行 | 不自动补偿实例操作 |
| 激活后的 Binder / 公开 `OnActivated` 抛错 | active 索引曾更新；尽力结束对象并注销，重新抛出原通知异常 | 不保证实例已终止或外部资源已回收 |
| 暂停或恢复 Binder 抛错 | 实例转换和 active 索引更新已发生 | 不回滚状态，不保证后续 Binder 执行 |
| runtime `End/Abort` 抛错 | 取决于 runtime 自身实现 | Manager 不做补偿 |
| Binder `OnEnded` 抛错 | active set 已移除；finally 仍尝试 Unregister | 后续 ended Binder；Unregister 异常还可能覆盖原异常 |
| Binder/事件 `OnUnregistered` 抛错 | registered、active、owner 和顺序索引已移除 | 后续 Binder/公开事件不保证执行 |
| `Clear` 中一次 Unregister 通知抛错 | 先前项及当前项已解除登记，当前项可能只完成部分通知 | 快照中余下的项不再处理；重试不会重放已移除项的通知 |

批量 `InterruptAll/PauseAll/ResumeAll` 使用 owner 快照，可承受当前项同步注销，但不逐项隔离异常。宿主关闭时应区分三项责任：领域执行器终止实例并处理自有资源，Binder 解除自己安装的投影和订阅，Manager 解除登记。需要尽可能清完时，宿主应停止推进，逐项捕获失败并核对终态、残留索引和外部资源；计数归零不是资源已释放的证据。

---

## 5. 运行时模型

本节五种模型总结 MOBA 当前如何组合公共接口。公共包只识别 `IContinuous`、配置扩展、策略和 Binder，不会自动发现或执行下述投影、周期与 Cue 语义。

### 5.1 五种模型总览

```mermaid
flowchart TB
    subgraph Models["运行时模型"]
        M1["Stack（堆叠）"]
        M2["Periodic（周期）"]
        M3["Cue（表现提示）"]
        M4["Tag（标签规则）"]
        M5["Modifier（修饰器）"]
    end

    subgraph Core["框架核心"]
        I["IContinuous"]
        C["IContinuousConfig"]
        M["IContinuousManager"]
        P["IContinuousAdmissionPolicy"]
        B["IContinuousLifecycleBinder"]
    end

    I --> M
    I --> C
    M --> P
    M --> B
    M1 -.-> I
    M2 -.-> I
    M3 -.-> I
    M4 -.-> I
    M5 -.-> I

    style Core fill:#e1f5fe
    style Models fill:#fff9c4
```

### 5.2 Stack（堆叠模型）

公共 [`IStackConfig`](../../../Unity/Packages/com.abilitykit.continuous/Runtime/Contracts/IContinuousConfig.cs) 只暴露 `Stack` 与 `MaxStack`，不决定两次申请是否合并，也不自动加层、封顶或刷新寿命。MOBA 的 `BuffApplyFlow` 匹配 Buff 实例并编排提交，`BuffStackingPolicyApplier` 决定领域层数和刷新策略；`BuffContinuousBindingService` 把 `BuffRuntime.StackCount` 同步到持续体配置，不由管理器反过来加层。

需要判断达上限是否拒绝、替换失败保留谁、以及申请时长与托管寿命不一致时，以 [Buff Apply 提交边界](03-BuffSystem.md#6-apply-生命周期主线)和[叠层与刷新策略](03-BuffSystem.md#7-叠层与刷新策略)为准。`IStackConfig` 的值不能用作申请已提交或效果已生效的回执。

### 5.3 Periodic（周期模型）

周期由 MOBA 的 [`MobaContinuousTickProcessor`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Runtime/MobaContinuousTickProcessor.cs) 管理，不是公共 Continuous 契约。它读取 `IMobaContinuousPeriodicConfig` 的 `IntervalSeconds` 和 `IntervalEffectIds`，从 `IMobaContinuousIntervalState` 取得间隔余额；余额和对象的剩余寿命不是同一个状态。管理器先调用 runtime 的 `TickManaged`，因此本步已终止的对象不再进入周期派发。

| 条件 | 当前行为 |
| --- | --- |
| 非活动、已暂停或终止、步长非正或非有限、缺少周期配置或间隔状态、效果名单为空 | 不推进间隔。周期值非正或非有限时，将余额归零并禁用派发；周期有效但没有匹配 Handler 时不扣减余额。 |
| MOBA runtime 仍未到点 | 在 `MobaContinuousRuntimeBase` 的 Q32.32 定点余额上减去本步步长，保存正余额，不派发。 |
| 到点且有战斗执行上下文 | 每轮先给余额加回一个周期，再派发对应 Handler；一次调用对**单个持续体**最多补跑 32 轮，不是 32 个效果 ID，也不是全 World 限额。达到上限时保留尚未消化的余额，后续有效推进再处理；派发后对象若暂停或终止，不再补跑下一轮。 |
| 到点但缺少战斗执行上下文 | 不调用 Handler，将余额归一到下一个周期的正余量。错过的轮次被跳过，不留作后来补跑。 |
| 不是 `MobaContinuousRuntimeBase` 的周期实现 | 当前 float 分支只更新或归一化余额，不派发 Handler；只实现间隔状态接口不等于接入了 MOBA 的周期效果。 |

例如初始余额和周期均为 `0.25` 秒，一步推进 `1.10` 秒会派发 4 轮，下一轮还剩约 `0.15` 秒，而不是重置为 `0.25` 秒。这个例子对应 `MobaContinuousLifecycleTests` 的断言；间隔处理器的轮次也不等同于效果实际生效，见 [Triggering 协作](#71-与-triggering-包的协作)。

### 5.4 Cue（表现提示模型）

Cue 由领域流程发出，不是公共 Continuous 的可选配置接口，也不是 `MobaContinuousLifecycleBinder` 的通用回调。MOBA Buff 的正式发出方如下：

| 时机 | 调用方 | 上报阶段 |
| --- | --- | --- |
| 新建或替换提交后 | `BuffLifecycleNotifier.AppliedNew` | `Started` |
| 已有实例的叠层或刷新策略生效后 | `BuffLifecycleNotifier.AppliedExisting` | 层数变化发 `StackChanged`，否则发 `Refreshed`；忽略策略不发 Cue，即使发布了 `ApplyOrRefresh` 事件。 |
| 实际进入 Buff 周期处理 | `BuffContinuousIntervalHandler.OnInterval` | `Ticked`；不是每个 World Tick 都发，也不是阶段效果成功回执。 |
| Buff 从领域列表移除后 | `BuffEndFlow` 经 `BuffLifecycleNotifier.Removed` | `Expired`、`Completed` 或 `Removed`；按结束原因映射。 |

[`MobaBuffPresentationCueReporter`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Buffs/Presentation/MobaBuffPresentationCueReporter.cs) 按 `BuffMO.PresentationTemplateId` 解析模板，用 Buff ID、目标 Actor 和来源上下文构造表现实例键，经 `MobaPresentationCueSnapshotService` 上报。未配置或无法解析模板时跳过 Cue；未装配快照服务也不会上报。Buff 生命周期不以播放成功为准，运行时上报不代表客户端已经播放。模板字段的职责见 [MOBA 表现模板设计](../09-ImplementationExamples/MOBA/26-MobaVfxPresentationTemplateManagement.md#配置职责模型)。

### 5.5 Tag（标签规则模型）

公共 `ITagConfig` 暴露标签配置，默认管理器不解释具体标签。MOBA 走 `IMobaContinuousTagConfig.TagRequirements`，使用 GameplayTags 包的 [`ContinuousTagRequirements`](../../../Unity/Packages/com.abilitykit.gameplaytags/Runtime/GameplayTags/Core/ContinuousTagRequirements.cs)。[`MobaContinuousTagRuleService`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Tags/MobaContinuousTagRuleService.cs) 注册为准入策略和生命周期 Binder；`Explain` 解释单个实例，不遍历所有持续体或改变实例状态。

| 决策点 | 条件与动作 |
| --- | --- |
| 激活准入 | 对待激活对象，依次检查 `ActivationRequired`、移除条件和持续条件。缺激活条件、命中移除条件或不满足持续条件，都不能把候选激活为活跃对象。 |
| 按 owner 调和 | `RemovalRequired` 必须配置且条件成立才请求中断，活跃和暂停实例均可被移除；不满足 `OngoingRequired` 则请求暂停，不等于移除。移除优先于暂停。条件恢复后，只自动恢复由标签规则服务暂停的实例，不接管外部暂停。 |
| 本帧能否执行 | [`MobaEffectiveTagQueryService.CanExecute`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Tags/MobaEffectiveTagQueryService.cs) 对活跃实例检查 `ExecutionBlockedResultMask`。比较时排除当前实例直接授予 owner 的执行门禁贡献，但保留其他实例的贡献，以及有效标签经 Workbook 映射出的结果位。被挡时 Manager 跳过本次推进并调用可选 `OnExecutionBlocked`；不统一转成 `Pause`，具体 runtime 可以中断。 |

活跃实例的 `ApplicationTags` 参与 owner 有效标签聚合，暂停或结束后不再贡献。有授予标签的实例发生生命周期变化时，规则服务使该 owner 的缓存失效并触发调和；已有 Buff 刷新条件时也可显式调用 `RefreshTagRequirements`。这不是每个 Tick 全量查询再修改状态。标签的层级匹配见 [GameplayTags 的匹配方向](12-GameplayTagsHierarchyAndEngineeringBoundaries.md#四层级匹配方向)。

### 5.6 Modifier（修饰器模型）

Modifier 是 MOBA 应用层投影，不是 `DefaultContinuousManager` 的计算功能。[配置装饰接口](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Config/MobaContinuousConfigDecorators.cs)将修饰描述（如 `DefinitionId`、`TargetKind`、`TargetId`、`Magnitude`）与投影身份（`OwnerActorId`、`ModifierSourceId` 等）分开。Manager 装配的投影器覆盖属性、技能参数、状态机参数、技能槽候选和引用候选；定义了目标常量不等于有已注册的投影器。注册表在写入前验证修饰项和目标种类。

| 边界 | 当前实现 |
| --- | --- |
| 层数资格 | 投影器通过 `MobaContinuousModifierStackResolver` 读取显式的正数 `ModifierStack`，否则按 1 层；不直接读 `IStackConfig.Stack`。MOBA 的 `MobaContinuousConfigBase` 显式把 `ModifierStack` 映射为业务 `Stack`，因此采用该基类的 Buff 可以传递实际层数。是否相乘、累加或保持覆盖值，由修饰运算和投影器决定，不统一乘层。 |
| 投影与撤销 | [`MobaContinuousLifecycleBinder`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Triggering/MobaContinuousLifecycleBinder.cs) 按 `(OwnerActorId, ModifierSourceId)` 登记所有权，必要时给 runtime 分配来源 ID。激活或恢复写入，暂停、结束、注销清除该来源；注销再解除所有权并清除 runtime 内的采样捕获。清理可能重复通知，不能清掉占有同一键的另一个实例。 |
| 刷新与动态曲线 | `Reproject` 先清除旧投影，再仅对仍活跃的实例重建。Manager 推进 runtime 后检查 `TimeDecay`；满足时间窗口时，由注册表按目标种类对含时间曲线的投影器执行清除和重应用，而不是每步重投影所有来源。 |
| 失败 | 投影器执行中失败时，注册表尝试清理同一来源并传播错误，清理会遍历其余投影器。显式重投影、曲线重投影或恢复投影失败时，各自入口尝试结束并注销该持续体，错误仍向上抛出；补偿失败不等于回滚成功。 |

标签执行门禁不直接增删 Modifier。若门禁只跳过本帧，不能把它当作 `OnPaused`；当 runtime 真正进入暂停、终态或注销时，才由生命周期 Binder 撤销与该来源绑定的投影。属性求值职责见[修改器引擎](05-AttributeSystem.md#5-修改器引擎)。

---

## 6. moba.runtime 中的实现

### 6.1 MobaContinuousManager：业务层管理器

MOBA Battle World 通过 [`MobaServicesAutoModule`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Systems/Bootstrap/MobaServicesAutoModule.cs) 装配 World 服务。[`MobaContinuousManager`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Runtime/MobaContinuousManager.cs) 继承 `DefaultContinuousManager`，声明 `IContinuousManager` 和具体类型两个 Scoped 服务入口；注册、索引和生命周期通知仍使用基类契约。MOBA 管理器在 `OnInit` 组装领域协作：

| 协作 | 装配与责任 |
| --- | --- |
| 投影 | 注册属性、技能参数、状态机参数、技能槽候选和引用候选投影器，由 `MobaContinuousLifecycleBinder` 随生命周期维护来源。 |
| 上下文诊断 | `MobaContinuousContextLifecycleBinder` 在激活时检查实现了执行上下文接口的持续体；无有效执行来源只记录告警，不替实例创建上下文，也不因此拒绝激活。 |
| 订阅 | `MobaContinuousOwnerBoundTriggerLifecycleBinder` 管理按 owner 绑定的 Triggering 订阅；与间隔按 ID 执行不是同一条链。 |
| 周期 | `MobaContinuousTickProcessor` 使用 `BuffContinuousIntervalHandler` 和 `MobaTriggerIntervalContinuousHandler` 处理不同类型的持续体；时间入口见 [MOBA 帧驱动](#64-mobacontinuousticksystem帧驱动)。 |
| 标签 | `MobaContinuousTagRuleService` 是单独初始化的 World 服务，自行向管理器登记为准入策略和 Binder。`RefreshTagRequirements` 使有效标签缓存失效、请求 owner 调和并发出变更通知，不通过一个 Manager 私有标签规则字段执行。 |

`MobaContinuousManager.Dispose()` 清掉自身的事件、间隔处理器和装配引用，并调用 OwnerBound Binder 的 `Dispose` 停止其订阅。这个方法本身不遍历已注册对象逐个 `End`，也不调用 `Clear`；不能把服务释放当作所有领域实例都已结束的回执。

### 6.2 MobaContinuousRuntimeBase：运行时基类

[`MobaContinuousRuntimeBase`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Runtime/MobaContinuousRuntimeBase.cs) 实现 MOBA 持续体自身的状态转换、计时和结束事件，不负责管理器准入、索引或领域帧调度。运行时内部的 `ElapsedRaw` 和 `IntervalRemainingRaw` 都是 Q32.32 定点整数；`ElapsedSeconds`、`IntervalRemainingSeconds` 是换算后的秒数视图。推进 elapsed 时只累加正步长，周期处理器直接在 raw 间隔上运算。`ResetElapsed()` 只清 elapsed，不重置周期余额。

| 调用 | 状态与钩子顺序 |
| --- | --- |
| `Activate()` | 已活跃或已终止则返回。先进入 `Activating`，运行 `OnActivating()`；返回 `false` 时直接以 `Interrupted` 完成，不走普通 `OnEnding`。接受后先置 `Active`，再调用 `OnActivated()`。 |
| `Pause()` / `Resume()` | 仅从 `Active` 暂停、从 `Paused` 恢复；先写状态，再调用子类钩子。状态变更不代表钩子成功，例如某些领域 runtime 可在暂停钩子里结束自身。 |
| `End(reason)` / `Abort(reason)` | 普通结束先调用 `OnEnding`；若钩子抛出，后续终态写入不保证执行。`Completed` 映射为 `Expired`，其余原因映射为 `Aborted`；`Abort` 转为 `End(Interrupted)`。终态写入后发 `OnEnded`，然后清除自身修饰器捕获。事件回调仍可能抛出，后续清理没有 `finally` 保证。 |

这些是实例钩子，不是 Manager 的 Binder 或公开通知。需要管理器检查和维护索引时，使用 `TryActivate` / `TryPause` / `TryResume` 等托管入口；两层失败语义不要合并，管理侧补偿见 [注册、结束与补偿边界](#44-注册结束与补偿边界)。

### 6.3 BuffContinuousRuntime：Buff 的运行时

[`BuffContinuousRuntime`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Buffs/Runtime/BuffContinuousRuntime.cs) 将 Buff 的寿命计时、间隔状态、状态回写、调试视图和战斗执行上下文接入 MOBA 连续体。领域容器仍持有 `BuffRuntime`；Buff 的持续体以目标 Actor 为 owner。运行时绑定 `BuffRuntime` 和来源上下文，配置分别公开业务层数、用于投影的层数及独立的 `ModifierSourceId`。

- **时长与刷新。** 正时长保存为 `_durationRaw`，无限期用 `null` 表示，对外 `RemainingSeconds` 返回正无穷。有限剩余时长为 `max(0, durationRaw - elapsedRaw)` 的秒数视图。`BuffContinuousBindingService.EnsureActive` 创建缺失或已终止的持续体，否则复用实例；刷新来源、时长、层数及标签后清零 elapsed，再从 `BuffRuntime` 回填间隔余额。已活跃时不重新激活，MOBA 管理器会重投影并刷新标签。是否重置周期、时长采用哪一份值，仍由 [Buff 叠层与刷新流程](03-BuffSystem.md#7-叠层与刷新策略)决定。
- **推进与回写。** `TickManaged` 对有限寿命做 raw 比较，达到时长时 `End(Completed)`；`SyncManagedState` 仅把剩余寿命和间隔余额写回已绑定的 `BuffRuntime`，不是跨端同步 API，也不负责从列表移除 Buff。领域收尾见 [Buff/Projectile/Motion 的协作](#73-与-buffprojectilemotion-的协作)。
- **执行来源。** 优先取已绑定 `BuffRuntime` 的有效来源快照，缺失时根据 origin 或运行时来源信息构造降级视图；仍无法形成有效战斗执行来源时，`TryGetCombatExecutionContext` 返回 `false`，不会仅因持续体已登记就假定可执行周期效果。

### 6.4 MobaContinuousTickSystem：帧驱动

MOBA Battle World 的系统装配将 [`MobaContinuousTickSystem`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Systems/Continuous/MobaContinuousTickSystem.cs) 放在 `Execute` 阶段的 `MobaSystemOrder.ContinuousTick`。该系统初始化时解析 `IWorldClock` 与 `IContinuousManager`，执行时读取 `IWorldClock.DeltaTime`（秒）。缺少任一依赖、步长小于等于零，或解析到的管理器不是 `MobaContinuousManager`，都不会调用 `Tick`。系统只消费 World 已提供的步长，不另建时钟，也不从 Triggering 取时间。

[`MobaContinuousManager.Tick`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Runtime/MobaContinuousManager.cs) 遍历活跃持续体，跳过已暂停、已终止或未通过有效标签执行检查的对象。通过检查后，先推进 `IMobaTickableContinuous.TickManaged`，再按需重投影随时间衰减的 Modifier、调用间隔处理器，最后调用可选的 `SyncManagedState`。`IContinuous`、`IContinuousManager` 和 `DefaultContinuousManager` 均不提供这条帧驱动；生命周期 Binder 也不调用 `Tick`。

---

## 7. 与其他包的协作

### 7.1 与 Triggering 包的协作

MOBA 在同一个 `MobaContinuousManager` 上组合生命周期 Binder 与间隔处理器。对 `MobaTriggerIntervalContinuousRuntime` 而言，同一份过程配置中的 `TriggerIds` 和 `IntervalTriggerIds` 可以并存，但走不同入口：

| 路径 | 入口与责任 | 不负责 |
| --- | --- | --- |
| `OwnerBound` 事件订阅 | `TriggerIds` 由 `MobaContinuousOwnerBoundTriggerLifecycleBinder` 在激活时按 owner key 提交绑定。事件到达时检查活跃门禁；暂停只关闭门禁，结束或注销释放对应订阅。与被动技能经 Actor 期望名单调和的区别见[持续触发计划调和](02-TriggeringSystem.md#8-持续触发计划调和)。 | 不递减间隔计时，也不按间隔扫描事件订阅。 |
| 间隔按 ID 执行 | `IntervalTriggerIds` 投影为 `IMobaContinuousPeriodicConfig.IntervalEffectIds`。周期到点且可取得战斗执行上下文时，`MobaTriggerIntervalContinuousHandler` 按配置顺序为正数 ID 构造携带当前 `IContinuous` 的请求，经 `MobaTriggerExecutionGateway.ExecuteDirectTrigger` 进入 Effect 执行服务。 | 不创建订阅；已存在但非 `Global` 的计划不会转成 owner 订阅。Buff 由自己的间隔 Handler 处理。 |
| 每帧推进 | World 的 `MobaContinuousTickSystem` 给 `MobaContinuousManager` 传步长；runtime 推进 elapsed time 和到期状态，`MobaContinuousTickProcessor` 推进间隔余额。 | 不由事件派发驱动，也不使用 [Triggering 的可选扁平动作调度](02-TriggeringSystem.md#53-可选扁平动作调度的交接)作为时钟。 |

**过程启动与结束。** 被动技能读取 `ContinuousProcessIds`，通过 [`MobaTriggerIntervalContinuousService.UpsertProcess`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Triggering/MobaTriggerIntervalContinuousService.cs) 查配置并申请激活。服务按 owner context、过程 ID、来源 Actor 和解析后的目标 Actor 复用未终止实例；相同键不会重置间隔。缺少依赖或配置、未满足脱战条件或激活被拒绝时返回 `false`。Owner 收尾或移除过程配置时，服务请求结束对应实例并清理自己的索引；脱战条件不再满足时，owner 调和可主动中断。正常到期由 runtime 在 `TickManaged` 中结束，因此同一帧若已到期，不会再派发该实例的间隔请求。

**请求与结果。** [`MobaTriggerIntervalContinuousHandler`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Triggering/MobaTriggerIntervalContinuousHandler.cs) 在派发前还会检查配置要求的脱战条件；跳过不等于暂停或结束。间隔处理器先更新间隔余额再调用 Handler；`ExecuteDirectTrigger` 不向 Handler 回传执行结果。Effect 服务返回 `false` 不会让该轮间隔回退、补发或结束实例；异常不是 `false`，Handler 不吞掉执行异常。完成一次周期推进不等于每个计划都已产生效果。[按 ID 的计划边界](02-TriggeringSystem.md#64-moba-计划绑定与释放)仍由 Triggering 专题说明。

**保留的兼容能力。** `ContinuousExecutorBase<TCtx>` 本身不实现 `IContinuous`，派生的 `ContinuousExecutorAdapter<TCtx>` 才提供桥接。适配器的 `InternalTick` 依赖外部驱动，公共管理器不会自动调用它。仓库内 `ContinuousExecutorRegistryTests` 仍消费基类与注册表；本次所核 MOBA 装配不经过这套类型。这些类型仍保留，不据此标为已下线或推荐给新宿主；定位见 [Triggering 正式 API 边界](../../../Unity/Packages/com.abilitykit.triggering/Documentation~/FormalApiBoundary.md)。

### 7.2 与 Behavior 包的协作

`BehaviorRuntime` 实现 `IContinuous`，让行为实例接入生命周期管理；这不是把 BehaviorTree 节点运行栈交给 Continuous。接口映射为 `Created → Inactive`、`Running → Active`、`Paused → Paused`、`Completed → Expired`、`Interrupted → Aborted`。`Activate` 委托 `Start`；`End(Completed)` 完成，其他原因转为中断并以 `Interrupted` 通知。

| 层次 | 责任与边界 |
| --- | --- |
| Continuous | 登记、准入、激活/暂停/终止与 Binder。`IContinuous` 不含 Tick，`DefaultContinuousManager` 不推进 Decision/Executor，也不消费行为输出或释放 Decision。`Unregister` / `Clear` 不等于终止。 |
| Behavior | `BehaviorRuntime.Tick` 更新时间、决策与执行，并复用一帧的输出；`BehaviorManager` 可推进已登记行为、终态时同步释放其可处置的 Decision，关停用 `Dispose`。 |
| Pipeline 或宿主 | `AbilityBehaviorPhase` 等直接驱动方自行消费意图并安排终止和资源收尾；阶段退出解绑不等于销毁 Decision。同一 Runtime 只能有一个 Tick 拥有者。 |
| BehaviorTree | 独立负责节点栈、黑板和树局部状态；若由 Decision 适配，启停和恢复由适配器及宿主负责。 |

组合两个管理器时，不能把 Behavior 创建后已自动 `Start()` 理解为已经通过 Continuous 准入。需要准入控制时，应在依赖该激活资格的推进前完成装配与校验。完成或中断先写终态，再调用 Behavior 回调，最后发 `IContinuous.OnEnded`；若前段清理或订阅者失败，Continuous 可能收不到结束通知。宿主应核对两侧登记和资源，不把终态、解除登记和释放合并为一个成功条件。

接入和输出消费见[包内 Behavior 使用指南](../../../Unity/Packages/com.abilitykit.behavior/Document/Behavior行为执行模块开发设计文档.md)。

### 7.3 与 Buff/Projectile/Motion 的协作

`MobaContinuousManager` 管理的是持续体，不接管 Actor 容器、Motion 求解或弹体模拟。同一个对象可同时有持续体和领域状态，结束持续体并不等于已完成领域清理。

| 对象 | 谁推进 | 谁清理 |
| --- | --- | --- |
| Buff | [`BuffContinuousRuntime`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Buffs/Runtime/BuffContinuousRuntime.cs) 由 Manager 推进寿命，并把寿命和间隔余额回写 `BuffRuntime`。周期由 `BuffContinuousIntervalHandler` 消费，发布间隔事件并执行阶段效果。 | `MobaBuffLifecycleReconcileSystem` 在 `ContinuousTick` 之后对账终态与移除标签。`BuffEndFlow` 先从 Actor 的 Buff 名单移除，再结束或解绑持续体、清理上下文和监听、释放领域运行时。持续体变成终态不代表 Buff 已从名单移除。 |
| Motion source | [`MobaMotionContinuousRuntime`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Motion/MobaMotionContinuousRuntime.cs) 激活时把 source 加入 Actor 的 `MotionPipeline`；Manager 推进持续体并检查 source 是否已停止。位移求解和 Transform 回写由 `MobaMotionTickSystem` 驱动的 Pipeline 完成，不由 Manager 再算一次。 | source 不再活跃时，持续体尝试执行落点触发并正常结束；暂停或执行门禁阻断可使该持续体中断。结束时取消 source，若仍能找到所属 Actor 的 Motion 则从 Pipeline 移除，不销毁 Actor。 |
| Projectile 发射过程 | `MobaProjectileService` 在有 Manager 时激活 [`MobaProjectileLaunchContinuous`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Projectile/Launch/MobaProjectileLaunchContinuous.cs)。Manager 推进其寿命计时并轮询发射序列是否完成；未装 Manager 才走直接启动分支，激活被拒绝不会回退到直接发射。 | 持续体结束时委托序列停止。内置 Repeat 序列尝试取消后续调度，不回收已飞出的弹体；`MobaProjectileLauncherCleanupSystem` 在无活动弹、无待发调度且已过结束时间（如设置）后提交 Launcher 的 despawn 请求。 |
| Projectile 弹体 | [`ProjectileTickSystem`](../../../Unity/Packages/com.abilitykit.combat.projectile/Runtime/Projectile/Systems/ProjectileTickSystem.cs) 推进 `IProjectileService`，负责该层的发射调度和飞行模拟；MOBA 的 `MobaProjectileSyncSystem` 消费投射物事件，不是飞行时钟。 | 弹体退出事件由 MOBA Exit Handler 转成对应投射物 Actor 的 despawn 请求；Actor 实体由 `MobaActorDespawnCleanupSystem` 统一收尾。发射过程停止、弹体退出、实体清理是三个不同的动作。 |

更多领域细节见[投射物的 MOBA 发射流程](04-ProjectileSystem.md#91-发射流程)和 [Motion 领域连续运行时](../09-ImplementationExamples/MOBA/16-DomainContinuousRuntimeAndTemporaryEntityLifecycle.md#4-motion-领域连续运行时)。

---

## 8. 设计约束与扩展点

### 8.1 约束

| 约束 | 说明 |
|---|---|
| 公共包只实现领域无关的管理逻辑 | `DefaultContinuousManager` 可以维护 owner 索引、状态操作、策略与 Binder；Buff 叠层、周期、投影和标签规则留在业务层 |
| 禁止在 Continuous 包中定义具体游戏配置类 | 公共包只保留最小配置与能力接口，配置 DTO、目录和默认值由 moba.runtime 等项目层定义 |
| 默认管理器不解释实体 | 它持有持续体引用并按 `OwnerId` 建索引；Owner 与 ECS Entity 的映射由宿主定义。 |
| 默认管理器没有 Tick | 实例或宿主负责时间推进与到期检查。MOBA 采用 World 系统顺序，不是其他宿主的包级要求。 |
| 回调不等于完整事务 | 注册阶段 Binder 异常有回滚/补偿；其他领域副作用仍需项目定义异常与补偿策略 |
| `Clear` 不等于关停 | `Clear` 解除登记并通知 Binder，不主动终止仍活跃的 runtime；关停由宿主协调结束、解绑和领域资源清理。 |
| OwnerId 在租约内不可变 | Manager 建立和移除 owner 索引时都读取 Config.OwnerId，运行中变更会破坏反向清理 |

### 8.2 扩展点

| 扩展面 | 当前装配入口 | 不代表 |
| --- | --- | --- |
| 公共持续体 | 实现 [`IContinuous`](../../../Unity/Packages/com.abilitykit.continuous/Runtime/Contracts/IContinuous.cs)，由宿主显式登记或请求激活，并安排时间和收尾。 | 不要求继承 `MobaContinuousRuntimeBase`；登记不自动接入领域 Tick、配置编译或恢复。 |
| 公共准入与 Binder | 通过 [`DefaultContinuousManager`](../../../Unity/Packages/com.abilitykit.continuous/Runtime/Management/DefaultContinuousManager.cs) 构造参数或 `AddAdmissionPolicy` / `AddLifecycleBinder` 交给具体管理器。独立接入及移除注意事项见[包内可选策略接口](../../../Unity/Packages/com.abilitykit.continuous/Documentation~/Usage.md#可选策略接口)。 | 不是 `IContinuousManager` 的安装接口；添加不会重放已有实例的生命周期，也不会重新审核它们。 |
| MOBA 受管运行时 | [MOBA 管理器的帧驱动](#64-mobacontinuousticksystem帧驱动)识别已激活实例的 `IMobaTickableContinuous` 等领域接口；周期派发另有 [Periodic 条件](#53-periodic周期模型)。 | `MobaContinuousRuntimeBase` 公布实例基础行为，不负责替宿主创建或激活实例，也不为每种派生类型提供作者化和恢复支持。 |
| MOBA 修饰器投影 | [`MobaContinuousModifierProjectorRegistry`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Modifiers/MobaContinuousModifierProjectorRegistry.cs) 可由持有者显式注册投影器，同一 `TargetKind` 重复注册会被拒绝。正式管理器在 `OnInit` 私有创建 Registry 并显式注册内置投影器。 | 外部可创建自己的 Registry，不等于能向当前 World 所用的 Registry 注入投影器；只实现接口或声明常量不会接通生产链。 |
| MOBA 周期间隔 | `IMobaContinuousIntervalHandler` 是公开接口，但 [`MobaContinuousTickProcessor`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Runtime/MobaContinuousTickProcessor.cs) 是内部实现。正式管理器固定把 Buff 和 Trigger 间隔 Handler 放进私有列表再构造处理器。 | 没有面向包外的 Handler 安装入口；实现接口不会被正式 World 自动发现或调用。 |

扩展评审需分别确认**接口能实现、目标宿主能安装、正式消费者会调用**。若还要求配置作者化、Player 构建或恢复，应单独提供对应证据；独立 Registry 或内部测试夹具不能替代正式链路。MOBA 机制新增或改变仍按[机制治理](../../MobaMechanismGovernance.md)确认，本节不授予变更许可。

---

## 9. 证据与关联文档

### 9.1 证据状态与已知限制

- **E0 实现**：`com.abilitykit.continuous` 提供接口、配置扩展、状态/结束原因、策略、Binder 和 `DefaultContinuousManager`。
- **公共契约局部核校**：2026-11-30 对照 `Runtime/Contracts/`、默认管理器和显式标签策略，核对同配置多实例及不可中断的既有测试断言；未重新执行测试。
- **扩展面局部核校**：2026-11-30 静态核对默认管理器的显式策略/Binder 装配与 MOBA 管理器的投影、间隔装配，并对照既有投影器重复注册与间隔处理测试入口。未执行宿主、外部程序集消费、Player/AOT 或恢复验证。
- **E1 示例**：MOBA 提供 Manager、runtime 基类、Tick processor、Modifier projector 和标签规则等组合实现。
- **E2 集成**：MOBA Buff、Motion、Projectile、Triggering 与 Behavior runtime 消费 Continuous 契约。
- **E3 契约**：2026-11-27 `core-stability` 的 `Continuous package tests` 单步 3 项通过，覆盖正常生命周期与 owner 索引、不可中断拒绝、激活 Binder 失败后的结束与注销。未复跑历史 MOBA 测试或完整门禁。
- **Behavior 局部核校**：同日隔离执行既有 `BehaviorManagerLifecycleTests`，`3/3`，仅覆盖正常完成/中断释放和 `Dispose`；源工程定向运行被 `ConsoleMobaEpisodeTests` 的 `CS0122` / `CS0117` 阻断。两组测试不证明连续体与行为的完整联动；协作及异常窗口按源码核对。日志见 `local/Logs/dotnet/20261127-203236-behavior-docs/` 和 `local/Logs/test-gates/behavior-docs/20261127-203515-core-stability/core-stability/`。
- **MOBA 与 Triggering 局部核校**：2026-11-29 静态追踪 World 系统、Manager、被动过程装配、Binder、间隔 Handler 和 Effect 请求链；对照 `MobaContinuousLifecycleTests` 的间隔断言和 `ContinuousExecutorRegistryTests` 的兼容执行器断言。未执行宿主、测试或同步恢复链，不新增运行证据等级。
- **MOBA 周期与领域清理局部核校**：2026-11-29 对照 `MobaContinuousLifecycleTests` 的余量、补跑上限和非法周期断言；上下文缺失、float 分支及 Buff、Motion source、发射过程和弹体的推进与清理仅按源码核对。未运行宿主、测试或同步恢复链，不新增运行证据等级。
- **Buff 堆叠与 Cue 局部核校**：2026-11-29 对照 `BuffStackingPolicyApplierTests` 的单元断言，并静态追踪 Apply、持续体刷新、提交补偿及 Cue 上报链。单元断言不证明托管寿命或客户端播放；未运行宿主或测试。
- **标签与修饰器局部核校**：2026-11-29 对照 `MobaTagResultTests` 的暂停后移除和多来源门禁断言，以及 `MobaModifierAttributeSourceTests` 的层数、曲线、来源碰撞和投影失败断言；仅静态核对，不新增运行或恢复证据。
- **MOBA 管理器与运行时局部核校**：2026-11-29 静态追踪 World 服务、Manager 装配、基类状态转换、Buff 绑定和状态回写；对照 `MobaContinuousLifecycleTests` 的基础状态转换和拒绝激活断言。未运行宿主、测试或恢复链；`Dispose` 的说明仅对应方法体，不代表已验证 World 关停顺序。
- **E4/E5**：尚无跨项目 runtime、完整恢复、异常补偿、长局容量和性能预算的统一场景或发布门禁。

默认管理器未声明线程安全，也不提供时间源、序列化或完整 snapshot。OwnerId 只是关联键，稳定性、World 隔离和跨端映射由宿主保证。五类 MOBA runtime 的通过不能替代其他游戏对自身持续规则的契约测试。

注册 Binder 补偿、公开事件异常、暂停/恢复 Binder 异常、OwnerId 变化及 `Clear` 部分完成按源码核对，未加专项断言。Unity、业务关闭、外部资源清理以及项目恢复链未验证。

| 文档 | 关系 |
|---|---|
| [11-PlanActions DSL 与 Continuous Runtime 深潜](../09-ImplementationExamples/MOBA/11-PlanActionsAndContinuousRuntimeDeepDive.md) | 深入理解 PlanAction 如何驱动 Continuous Runtime |
| [13-持续行为能力组合设计](../09-ImplementationExamples/MOBA/13-ContinuousCapabilityCompositionDesign.md) | 五种 runtime model 的能力组合边界 |
| [16-领域连续运行时与临时实体生命周期](../09-ImplementationExamples/MOBA/16-DomainContinuousRuntimeAndTemporaryEntityLifecycle.md) | Motion source、Summon 与 Continuous 的生命周期协作 |
| [BehaviorTree 包设计](../13-FrameworkCore/07-BehaviorTreePackageDesign.md) | 独立树执行、局部快照与观察边界 |
| [Pipeline 与 Continuous 状态边界审查](../10-EngineeringQuality/13-PipelineContinuousStateReview.md) | 有序名单、领域状态与可选恢复适配的实际边界 |

---

*证据等级：E0 与局部 E3；既有项目消费证据保留原范围。*
