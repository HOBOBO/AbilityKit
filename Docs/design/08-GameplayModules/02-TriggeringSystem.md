# 8.2 触发器系统

> 文档类型：Canonical 设计（Triggering 跨模块边界）
> 事实基线：2026-11-29 静态核校第 6–8 节的 JSON 计划绑定、MOBA RulePlan、Effect 会话与持续订阅；公共 Runner 的分发、通知、作用域及扁平动作调度沿用 2026-11-27 的局部核校，其他领域装配未重验。
> 文档版本：v3.6
>
> 本文从源码出发说明 AbilityKit 中 Triggering 的真实职责：它不是单一的“条件-动作脚本”，而是由 `TriggerPlan<TArgs>`、`TriggerRunner<TCtx>`、计划数据库、函数/动作注册表、MOBA 规则计划执行器和持续触发计划调和系统共同组成的可扩展玩法执行层。

---

## 目录

- [8.2 触发器系统](#82-触发器系统)
  - [目录](#目录)
  - [1. 能力定位](#1-能力定位)
    - [1.1 职责归属与应用策略](#11-职责归属与应用策略)
  - [2. 源码入口](#2-源码入口)
  - [3. 设计总览](#3-设计总览)
  - [4. 核心数据模型](#4-核心数据模型)
    - [4.1 `TriggerPlan<TArgs>`](#41-triggerplantargs)
    - [4.2 `ActionArgValue` 与 Schema](#42-actionargvalue-与-schema)
    - [4.3 `FunctionRegistry` 与 `ActionRegistry`](#43-functionregistry-与-actionregistry)
  - [5. 运行时执行主线](#5-运行时执行主线)
    - [5.1 执行顺序](#51-执行顺序)
    - [5.2 运行时行为](#52-运行时行为)
    - [5.3 可选扁平动作调度的交接](#53-可选扁平动作调度的交接)
  - [6. JSON 计划加载与注册](#6-json-计划加载与注册)
    - [6.1 数据结构重点](#61-数据结构重点)
    - [6.2 装载与执行的关系](#62-装载与执行的关系)
    - [6.3 模块注册](#63-模块注册)
  - [7. MOBA 玩法中的规则计划协作](#7-moba-玩法中的规则计划协作)
    - [7.1 执行器职责](#71-执行器职责)
    - [7.2 运行时依赖](#72-运行时依赖)
    - [7.3 规则计划执行流程](#73-规则计划执行流程)
    - [7.4 与 TriggerRunner 事件主线的边界](#74-与-triggerrunner-事件主线的边界)
  - [8. 持续触发计划调和](#8-持续触发计划调和)
    - [8.1 数据承载](#81-数据承载)
    - [8.2 系统调和](#82-系统调和)
    - [8.3 相关系统链路](#83-相关系统链路)
  - [9. 扩展点与约束](#9-扩展点与约束)
    - [9.1 扩展点](#91-扩展点)
    - [9.2 关键约束](#92-关键约束)
  - [10. 证据与关联文档](#10-证据与关联文档)
    - [10.1 证据状态与已知限制](#101-证据状态与已知限制)

---

## 1. 能力定位

Triggering 是 AbilityKit 的“玩法规则执行层”，负责把事件、条件、动作、执行控制、Cue、调度模式组合成可运行的计划。

它解决的问题不是“写一个巨大的技能类”，而是：

- 如何将事件分发给多个触发器，并保持稳定排序。
- 如何将条件表达为函数、表达式、黑板/数值引用等可组合结构。
- 如何将动作抽象为可注册、可解析、可调试的模块。
- 如何支持持续行为、打断、优先级阻塞、调度与短路。
- 如何把规则计划接到 MOBA 的技能、Buff、投射物、表现和战斗原语上。

Triggering 的核心对象是 `TriggerPlan<TArgs>`，核心运行器是 [`TriggerRunner<TCtx>`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Runner/TriggerRunner.cs#L16)，核心计划数据库是 [`TriggerPlanJsonDatabase`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Plans/Serialization/Json/Database/TriggerPlanJsonDatabase.cs#L20)。

### 1.1 职责归属与应用策略

| 层级 | 拥有的职责 | 典型内容 |
|------|------------|----------|
| Triggering 框架 | 计划模型、Runner 顺序、注册表、Schema/参数承载、执行控制和持续执行器协议 | `TriggerPlan<TArgs>`、`TriggerRunner<TCtx>`、`FunctionRegistry`、`ActionRegistry` |
| 项目应用层 | 事件 ID 与 payload 语义、条件/动作目录、世界解析、失败是否阻断、订阅与卸载时机 | 伤害、资源、阵营、技能阶段、项目诊断码和配置发布策略 |
| MOBA 示例 | RulePlan 同步门禁、PlanActionModule 扫描、持续计划调和和 Effect/Trace 会话 | 一套可参考的领域接线，不是 Triggering 包的默认宿主 |

框架保证的是“如何执行计划”，不是“项目应有哪些计划”。事件目录、动作副作用和失败策略必须由使用方版本化；把这些内容固定进框架会使通用包反向依赖具体战斗规则。

---

## 2. 源码入口

| 能力 | 关键类型 | 源码 |
|------|----------|------|
| 触发计划模型 | `TriggerPlan<TArgs>` | [`TriggerPlan.cs`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Plans/Model/TriggerPlan.cs#L12) |
| 动作参数与模块接口 | `IActionSchema`, `IPlanActionModule` | [`ActionArgs.cs`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Plans/Model/ActionArgs.cs#L47) |
| 函数注册表 | `FunctionRegistry` | [`FunctionRegistry.cs`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Registries/FunctionRegistry.cs#L6) |
| 动作注册表 | `ActionRegistry` | [`ActionRegistry.cs`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Registries/ActionRegistry.cs#L6) |
| 主运行器 | `TriggerRunner<TCtx>` | [`TriggerRunner.cs`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Runner/TriggerRunner.cs#L16) |
| JSON 计划库 | `TriggerPlanJsonDatabase` | [`TriggerPlanJsonDatabase.cs`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Plans/Serialization/Json/Database/TriggerPlanJsonDatabase.cs#L20) |
| MOBA 计划执行器 | `MobaTriggerPlanExecutor` | [`MobaTriggerPlanExecutor.cs`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Triggering/Execution/MobaTriggerPlanExecutor.cs#L13) |
| MOBA 动作模块注册 | `PlanActionModuleRegistry` | [`PlanActionModuleRegistry.cs`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Triggering/PlanActions/Core/PlanActionModuleRegistry.cs#L12) |
| 持续触发计划调和 | `MobaOngoingTriggerPlansReconcileSystem` | [`MobaOngoingTriggerPlansReconcileSystem.cs`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Systems/Triggering/MobaOngoingTriggerPlansReconcileSystem.cs#L10) |
| 持续触发计划存储 | `OngoingTriggerPlansComponent` | [`OngoingTriggerPlansComponent.cs`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Domain/Components/OngoingTriggerPlansComponent.cs#L8) |

---

## 3. 设计总览

Triggering 的设计可分为四层：

1. **计划模型层**：定义触发器、条件、动作、Cue、调度和执行控制。
2. **运行时层**：`TriggerRunner<TCtx>` 负责订阅事件、排序、评估、执行和生命周期通知。
3. **计划装载层**：`TriggerPlanJsonDatabase` 从 JSON / Source DTO 解析出可运行计划。
4. **领域协作层**：MOBA 项目通过 `MobaTriggerPlanExecutor`、`PlanActionModuleRegistry`、`MobaEffectExecutionService`、`MobaTriggerPlanSubscriptionService` 把触发器接到玩法系统。

```mermaid
flowchart TD
    EventBus[Event Bus / World Event] --> Runner["TriggerRunner<TCtx>"]
    Runner --> Plans["TriggerPlan<TArgs>"]
    Runner --> Functions[FunctionRegistry]
    Runner --> Actions[ActionRegistry]
    Runner --> Observer[ITriggerObserver]
    Runner --> Lifecycle[ITriggerLifecycle]

    Json[TriggerPlanJsonDatabase] --> Plans
    Json --> Cue[ITriggerCue / CueFactory]

    MOBA[MobaTriggerPlanExecutor] --> Json
    MOBA --> Runner
    MOBA --> Effects[MobaEffectExecutionService]
    MOBA --> PlanActions[PlanActionModuleRegistry]
    MOBA --> RuntimeDeps[EventBus / FunctionRegistry / ActionRegistry / PayloadAccessorRegistry]

    Buff[Buff / Passive / Gameplay / Skill] --> MOBA
    PlanActions --> Combat[Combat 原语与 Effect / Projectile / Damage]
```

这个设计的关键点是：

- 触发器计划是**数据结构**，不是硬编码类层级。
- 动作执行是**注册表驱动**，不是 switch 巨型分支。
- 持续事件订阅由领域层显式装配：被动技能按期望调和，Continuous 按生命周期绑定，不由 Runner 自动发现。
- MOBA 玩法把 Triggering 当作规则执行背板，而不是替代技能系统。

---

## 4. 核心数据模型

### 4.1 `TriggerPlan<TArgs>`

[`TriggerPlan<TArgs>`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Plans/Model/TriggerPlan.cs#L12) 是触发器的不可变主模型，包含：

- `Phase`：阶段。
- `Priority`：优先级。
- `TriggerId`：触发器 ID。
- `InterruptPriority`：打断阈值。
- `PredicateKind` / `HasPredicate` / `PredicateId` / `PredicateExpr`：条件定义。
- `Actions`：动作调用数组。
- `Cue`：表现 Cue。
- `Schedule`：调度模式。
- `ExecutionControl`：执行控制。

源码中提供了三类构造器：

- 无条件触发器。
- 函数条件触发器。
- 表达式条件触发器。

这说明 Triggering 在抽象上同时支持：

- 纯数据判定；
- 函数条件；
- 表达式树条件；
- 多动作串联；
- 生命周期控制。

### 4.2 `ActionArgValue` 与 Schema

[`ActionArgs.cs`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Plans/Model/ActionArgs.cs#L11) 定义了动作参数系统：

- `ActionArgValue`：具名参数值引用。
- `IActionSchema<TActionArgs, TCtx>`：动作参数 Schema。
- `ITriggerActionParseContextAwareSchema<TActionArgs, TCtx>`：支持解析上下文。
- `ITriggerArgsAwareActionSchema<TActionArgs, TCtx>`：支持读取触发参数。
- `IPlanActionModule`：动作模块注册接口。

这表示 Triggering 的动作不是“只存一个字符串函数名”，而是具备：

- 强类型参数解析；
- 上下文感知；
- 运行时注册；
- 与 WorldResolver/DI 的集成。

### 4.3 `FunctionRegistry` 与 `ActionRegistry`

[`FunctionRegistry`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Registries/FunctionRegistry.cs#L6) 和 [`ActionRegistry`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Registries/ActionRegistry.cs#L6) 分别负责：

- 条件函数的注册与精确类型检索；
- 动作委托的注册与精确类型检索。

它们都带有 `IsDeterministic` 标记，该标记直接服务于帧同步、回放和可复现性边界。

---

## 5. 运行时执行主线

[`TriggerRunner<TCtx>`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Runner/TriggerRunner.cs#L16) 是 Triggering 的主运行器。

它的职责包括：

- 监听 `EventBus`。
- 维护按事件键分组的触发器列表。
- 稳定排序并执行。
- 评估条件。
- 执行动作。
- 管理短路和优先级阻塞。
- 通知 observer / lifecycle。
- 将需要延迟的扁平动作登记给宿主注入的 `IFlatActionScheduler`，不推进时间。

### 5.1 执行顺序

```mermaid
sequenceDiagram
    participant Bus as EventBus
    participant Runner as "TriggerRunner<TCtx>"
    participant Obs as ITriggerObserver
    participant Life as ITriggerLifecycle
    participant Fn as FunctionRegistry
    participant Act as ActionRegistry

    Bus->>Runner: 进入类型化事件回调
    Runner->>Runner: 捕获有序候选快照
    Runner->>Life: OnEventDispatching
    loop 按快照遍历仍有效且未被阻塞的条目
        Runner->>Life: OnBeforeEvaluate
        Runner->>Obs: OnEvaluate(false)
        Runner->>Fn: 求值条件（若由计划绑定）
        Runner->>Obs: OnEvaluate(实际结果)
        alt 条件通过
            Runner->>Act: 执行动作（若由计划绑定）
        else 条件拒绝
            Runner->>Life: OnConditionFailed
        end
    end
    Runner->>Life: 循环正常退出后 OnEventDispatched
```

### 5.2 运行时行为

宿主决定规则的 phase、priority 和同优先级的注册顺序；Runner 按 phase 升序、priority 降序、注册顺序派发。快照固定的是顺序，不是条目状态：新增注册只对之后取快照的派发可见，尚未进入的已注销条目仍会跳过。同步嵌套派发可见新注册；不要把该语义外推成并发安全或业务事务。

注册句柄归装配它的宿主作用域所有；最后一条注销后，且注销回调没有添加新条目时，Runner 才解除该槽的总线订阅。取消调度任务和撤销领域副作用不是退订的一部分。同一个宿主若同时装配事件订阅、调度任务和领域资源，应分别关闭，而不是只清注册列表。调用契约见[包内分发与作用域](../../../Unity/Packages/com.abilitykit.triggering/Documentation~/Overview.md#七分发与作用域)。

通知异常不使用同一策略：注册/注销和派发完成通知、Trace、短路反馈和失败诊断有局部隔离；普通评估或执行前后通知仍可能中止本次 Runner 循环，且不保证调用派发完成通知。外部观察者应自行隔离异常，业务资源的释放不应依赖这些通知必达。

这套结构使得 Triggering 可以稳定承载：

- Buff 触发；
- 被动技能触发；
- 玩法规则触发；
- 表现 Cue 分发；
- 持续调度。

### 5.3 可选扁平动作调度的交接

Triggering 管规则订阅与动作绑定，`IFlatActionScheduler` 管非即时扁平动作的登记，宿主管时钟与收尾。安装默认实现不会自动启动调度；即时动作与执行树不交给扁平调度器执行。

| 阶段 | 负责方与边界 |
| --- | --- |
| 注册规则 | [`RegisterPlan`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Plans/Execution/TriggerRunnerPlanExtensions.cs) 检查扁平 `Actions` 中是否存在非即时模式；缺少 `IFlatActionScheduler` 时在新增订阅前拒绝。注册成功不等于完成计划校验，不登记动作，也不开始计时。 |
| 派发并登记 | [`PlannedTrigger`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Plans/Model/PlannedTrigger.cs) 进入混合动作执行分支后先调用 `BindPlan`。通过默认实现的能力预检后，计划按顺序执行即时动作或登记槽位。能力预检失败不会执行同计划的即时动作；后续某个槽位登记失败不撤销此前的执行或登记。 |
| 宿主推进 | 宿主串行调用 `Update` 推进毫秒时间。计划绑定的调度动作及条件使用登记时的 payload 与 `ExecCtx`；推进端传入的 dispatcher context 不会替换这些值，捕获引用也不等于保存快照。 |
| 停用或替换 | 规则句柄和调度分组各自独立：退订不取消已登记动作，移除分组也不退订。默认实现以 `TriggerId` 分组、以计划动作索引换槽；同一绑定可替换槽位，另一绑定使用同一 ID 前要确保旧分组已释放。宿主在安全点先退订、停止推进，再清理分组，最后按所有权释放池。 |

默认 `ActionSchedulerManager` 接受 `Delayed`、`Periodic` 和 `Continuous`，不承接 `Timeline` 或 `WithRollback`，也不提供调度状态的快照与恢复。接线、替换异常与停机顺序见 [ActionScheduling 包使用指南](../../../Unity/Packages/com.abilitykit.triggering.actionscheduling/README.md)；独立的时间线数据与播放边界见 [ActionTimeline 设计](../05-CommonModules/08-ActionTimelineDataAndPlayback.md)。

---

## 6. JSON 计划加载与注册

[`TriggerPlanJsonDatabase`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Plans/Serialization/Json/Database/TriggerPlanJsonDatabase.cs#L20) 是计划装载入口。

它支持两种数据来源：

1. **运行时格式**：`Triggers + Strings`，直接加载。
2. **源格式**：`triggers + actions/conditions/nodes`，自动转换后加载。

### 6.1 数据结构重点

`TriggerPlanJsonDatabase` 里包含：

- `TriggerPlanDatabaseDto`
- `TriggerPlanDto`
- `TriggerPlanModuleTemplateDto`
- `TriggerPlanModuleInstanceDto`
- `PredicatePlanDto`
- `ActionCallPlanDto`
- `ExecutionControlPlanDto`
- `ExecutionNodeDto`

这说明触发器计划不止是“条件 + 动作”扁平结构，而是支持：

- 模板化；
- 模块实例化；
- 表达式/节点化执行；
- Cue 工厂；
- ID/字符串表分离。

### 6.2 装载与执行的关系

```mermaid
flowchart TD
    Source[Source JSON / DTO] --> Parser[TriggerPlanJsonParser]
    Parser --> Reader[规范化 DTO 并构建候选记录]
    Reader --> DB[TriggerPlanJsonDatabase]
    DB --> Plan[TriggerPlan<TArgs>]
    DB --> Root[ITriggerPlanExecutable]
    DB --> CueFactory[ICueFactory]
    DB --> Strings[String Table]
```

`TriggerPlanJsonDatabase.LoadFromDto()` 在候选转换成功后一起替换记录、按 ID 的记录/计划/执行根索引、字符串表与黑板初始化集合。能查到新记录不等于引用完整性已校验；JSON 转换和 MOBA 启动校验是不同阶段，职责见[加载行为基线](../../TriggerPlanLoadingBaseline.md)。

候选转换本身也不是纯函数：`CueFactory.Create` 可能在后续记录失败前产生外部副作用。直接装载时 `Records` 可保留重复 Trigger ID，按 ID 取最后一条；`MergeFrom` 则按同 ID 的生效记录合并。加载和合并既不注册事件，也不替换已经注册的回调。旧 `RegisterAll` 已移除，通用调用方式见[包内正式入口](../../../Unity/Packages/com.abilitykit.triggering/Documentation~/FormalApiBoundary.md#首发稳定入口)。

### 6.3 模块注册

MOBA 的 `PlanActionModuleRegistry` 优先使用生成清单，仅在清单为空且允许时回退到本程序集扫描。`PlanTriggeringStage` 先通过 `InitializePlanActions` 注册执行委托和 Schema，再做启动校验，最后绑定全局计划。模块排序、Schema 和执行槽的边界见[配置系统设计](../05-CommonModules/04-ConfigurationSystem.md#7-triggerplan-与-actionschema)；加载成功或 Schema 通过都不代表对应执行委托已绑定。

### 6.4 MOBA 计划绑定与释放

`Scope` 不是订阅状态。`Global` 既可用于事件订阅，也可作为显式执行计划；启动阶段跳过 `EventId == 0` 的记录。按 ID 执行的配置应按[机制规范](../../MobaMechanismGovernance.md)及项目约定保持 Callable，不因设为 `Global` 就同时绑定无关事件。

| 消费路径 | 如何绑定与执行 | 由谁释放 |
| --- | --- | --- |
| 全局事件 | [`PlanTriggeringStage`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Systems/Bootstrap/Flow/Stages/PlanTriggeringStage.cs) 在启动校验后遍历有事件的 `Global` 记录，排除玩法表引用和 `gameplay.` 事件。按事件名取载荷类型，缺映射时抛错；类载荷走对应通道，非类载荷走 `object` 通道。有 `ExecutionRoot` 时用该记录的执行树，否则才按扁平计划注册。 | 阶段不保存返回的句柄，没有逐计划卸载或在同一 Runner 上重绑的入口。按 World 一次性装配理解，不把重载数据库视为取消旧订阅，也不把 Runner 当作可集中 `Dispose` 的服务。 |
| 当前玩法事件 | [`MobaGameplayTriggerBindingService`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Gameplay/Triggering/MobaGameplayTriggerBindingService.cs) 按当前玩法的 `TriggerIds` 取得生效的 `Global` 事件记录，与普通全局事件复用 `MobaGlobalEventPlanRegistration`。类载荷走类型通道，非类载荷走 `object`；有执行根时只执行该根，无根时按扁平计划注册。玩法校验检查实际执行的动作，定时玩法仍要求 `gameplay.time_expired` 中有 `end_game`。 | 服务持有句柄，`Bind` 先解除旧绑定，`Unbind` / `Dispose` 逐条释放；玩法启动的调用方在 `Bind` 返回失败时也会 `Unbind`。这不等于绑定批次天然原子。 |
| `OwnerBound` | [`MobaTriggerPlanSubscriptionService`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Triggering/MobaTriggerPlanSubscriptionService.cs) 在 `OnInit` 建索引，通过 `ApplyTriggers` 按 `(ownerKey, triggerId)` 增删；需要事件与正确作用域，按实际载荷类型绑定（包括值类型），同记录的根可用于执行。派发时根据 owner 门禁、执行来源及 owner 黑板评估与执行，不是全局广播。 | 服务持有每项注册和 owner 黑板租约。移除旧项时退订；空列表、`Stop`、反初始化或释放时清理对应句柄。重新 `OnInit` 先停旧注册再建索引，领域调用方仍需重建期望绑定。 |
| 按 ID 显式执行 | 正式 `ExecuteTrigger` / `ExecuteRulePlan` 要求 `Global`，不依赖事件订阅；执行器按 ID 从同一生效记录取计划和根。对存在但作用域不符的记录直接拒绝，不转为 owner 订阅。 | 不持有订阅句柄。每次执行由执行链处理其临时上下文与集合，不接管宿主另行登记的调度任务。 |

通用 Runner 的注册通知已隔离异常，注册方仍可取得句柄；注销通知异常也不妨碍后续检查并清理最后一个总线订阅。这个保证不覆盖总线自身失败，也不使批量绑定变成事务。释放订阅句柄不会取消已进入的动作或清掉独立调度，见[分发与作用域](../../../Unity/Packages/com.abilitykit.triggering/Documentation~/Overview.md#七分发与作用域)。

---

## 7. MOBA 玩法中的规则计划协作

MOBA 项目并不是直接把 `TriggerRunner<TCtx>` 暴露给技能逻辑，而是通过 [`MobaTriggerPlanExecutor`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Triggering/Execution/MobaTriggerPlanExecutor.cs#L13) 做适配。技能 Pipeline 中的 [`SkillRulePlanPhase`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Skills/Pipeline/Phases/SkillRulePlanPhase.cs#L7) 会直接调用 `ExecuteRulePlan(triggerId, context)`，因此 RulePlan 阶段是技能释放主链路上的同步门禁点，不是被动订阅式触发器。

### 7.1 执行器职责

`MobaTriggerPlanExecutor` 按 ID 取同一条生效记录的计划和执行根。技能调用的 `ExecuteRulePlan` 要求已存在的记录为 `Global`，不创建事件订阅；低层 `Execute` 不做此 Scope 检查，正式效果入口仍按自己的契约校验作用域。两种入口对**计划 Predicate 未命中**的返回策略不同：

| 情况 | 返回或传播 |
| --- | --- |
| 计划 Predicate 未命中 | 正常求值且没有提前中断时，低层 `Execute` 返回 `true`，`ExecuteRulePlan` 返回 `false`。前者的 `true` 不表示有动作执行。 |
| Predicate 求值后已设置 `Cancel` 或 `StopPropagation` | 不执行动作，直接返回 `Evaluate` 的布尔值，不走未命中策略。 |
| 正式 Effect 的预算拒绝或领域条件未通过 | 返回 `false`，不执行计划；与计划 Predicate 未命中是不同阶段。 |
| 执行根返回结果／扁平计划执行完成 | 根路径要求 `result.IsSuccess && !control.IsActionRejected`，即 `Skipped`、`Failed` 或标记拒绝均为 `false`，`Success(0)` 仍可能为 `true`。扁平路径正常返回后只检查 `!control.IsActionRejected`。 |
| 无有效记录或执行异常 | 低层查不到记录时告警并返回 `false`；正式 `ExecuteTriggerPlan` 缺计划时抛错。执行器内部构造执行上下文或执行计划抛错时走 Triggering 域 `ReportAndThrow`，不把异常转换成普通 `false`。 |

`SkillRulePlanPhase` 按配置顺序执行正数 ID。任一项返回失败且 `AbortOnFailure` 为 `true` 时写入配置或默认 `FailReason`、设置 `IsAborted` 并停止；为 `false` 时继续下一项。异常不走该布尔分支，也不会因 `AbortOnFailure=false` 被吞掉。

### 7.2 运行时依赖

[`MobaTriggerPlanExecutorRuntime.cs`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Triggering/Execution/MobaTriggerPlanExecutorRuntime.cs#L11) 定义了：

- `MobaTriggerPlanRuntimeDependencies`
- `MobaTriggerPlanEffectResolver`
- `MobaTriggerPlanExecutionContextFactory`
- `MobaTriggerPlanExecutionRunner`

执行上下文依赖 World 服务、事件总线、函数/动作注册表和 Payload 访问器。`ExecuteRulePlan` 只有在解析到 `MobaEffectExecutionService` 且尚无活动 Effect scope 时才转入正式会话；已有活动 scope 时直接在当前会话中执行，无该服务时保留独立执行路径。上下文工厂在有当前 Effect 时暴露该服务，并根据当前执行上下文选择黑板解析器；没有 Effect 时使用 World 提供的解析器，不凭空创建正式上下文。

### 7.3 规则计划执行流程

```mermaid
flowchart TD
    A["SkillRulePlanPhase：对本项捕获提交状态"] --> B["ExecuteRulePlan：检查 Scope"]
    B --> C{"有 Effect 服务且尚无活动 scope？"}
    C -->|是| D["正式 Effect：检查计划和预算，打开会话"]
    D --> E{"领域条件通过？"}
    E -->|否| F["会话按失败完成"]
    E -->|是| G["会话内回到执行器，复用活动 scope"]
    G --> H["取生效记录并构造执行上下文"]
    C -->|否| H
    H --> I["求值 Predicate，按需执行根或扁平动作"]
    I --> J["返回布尔结果；正式会话完成并释放"]
    F --> K["Phase 按失败处理"]
    J --> K2["Phase 按结果继续或中止"]
```

图示为主路径；异常仍向上传播。资源和补偿分别归以下所有者：

- **执行器**：优先借用当前 Effect 的集合；借不到才创建临时 `TriggerCollectionStore`，并在 `finally` 只释放自己创建的集合。
- **正式 Effect 会话**：最外层执行帧创建并拥有集合，嵌套帧借用父集合。`Complete` 按布尔结果结束 Effect scope；未完成就退出时按失败结束，随后按栈序弹出自己的帧并退出预算。弹出时只释放该帧拥有的集合，不清理借用资源。这些是会话清理，不是玩法状态回滚。
- **技能阶段**：每个 ID 单独捕获 `MobaSkillCommitTransaction`。事务已进入执行但未成功提交时触发补偿；未装配事务管线则由阶段在 `finally` 补偿。当前回滚仅恢复已捕获的资源当前值、技能冷却时长与到期时间，不撤回先前已成功的 RulePlan，也不保证撤回其他业务副作用。

### 7.4 与 TriggerRunner 事件主线的边界

[`TriggerRunner<TCtx>`](../../../Unity/Packages/com.abilitykit.triggering/Runtime/Runner/TriggerRunner.cs#L16) 的真实主线包括：

1. `Register` 把触发器插入按 `phase -> priority -> order` 排序的列表，并确保对应 `EventKey<TArgs>` 已订阅到 `IEventBus`。
2. `Dispatch` 进入 Runner 时取候选快照，复位传入的 `ExecutionControl`（为空才新建），再构造本次 `ExecCtx<TCtx>`。
3. 每个 entry 先检查 `ExecutionControl.ShouldBlock`，再执行 `Evaluate`。
4. 条件失败会通知 lifecycle、observer 和 Cue；在 `EInterruptPolicy.Strict` 下会中断当前事件派发。
5. 动作执行后如果 `ExecutionControl.IsHardStopped`，会按 `Cancel` 或 `StopPropagation` 结束后续触发器。
6. 需要默认扁平动作调度的宿主可选装 `com.abilitykit.triggering.actionscheduling`，注入 `ActionSchedulerManager` 并负责推进与清理；即时规则无需装配。

```mermaid
sequenceDiagram
    participant Bus as IEventBus
    participant Runner as TriggerRunner
    participant Ctrl as ExecutionControl
    participant Entry as TriggerRunnerEntry
    participant Cue as Trigger Cue
    participant Life as Lifecycle/Observer

    Bus->>Runner: OnEvent(args, control)
    Runner->>Ctrl: Reset / Create ExecCtx
    loop sorted entries
        Runner->>Ctrl: ShouldBlock(phase, priority)
        alt blocked
            Runner->>Cue: ShortCircuit Skipped
        else not blocked
            Runner->>Entry: Evaluate(args, execCtx)
            alt condition failed
                Runner->>Life: OnConditionFailed
                Runner->>Cue: OnConditionFailed
            else condition passed
                Runner->>Life: OnConditionPassed
                Runner->>Entry: Execute(args, execCtx)
                alt hard stopped
                    Runner->>Cue: ShortCircuit Cancel/StopPropagation
                else executed
                    Runner->>Cue: OnExecuted
                end
            end
        end
    end
```

事件响应和被动订阅通过 Runner 派发；技能 Flow 的同步判定读取 `SkillRulePlanPhase -> MobaTriggerPlanExecutor.ExecuteRulePlan` 的结果。两套结果不能互推：例如直接入口读取根的 `Skipped` / `Failed`，而通用 Runner 的成功通知不等同于根成功，见[包内执行根结果基线](../../../Unity/Packages/com.abilitykit.triggering/Documentation~/ExecutionRootOutcomeBaseline.md#p0行为基线不是新语义)。

---

## 8. 持续触发计划调和

MOBA 有两条 `OwnerBound` 订阅来源：被动技能把期望计划写到 Actor 组件，由系统调和；Buff 等声明了 `TriggerIds` 的 Continuous 由生命周期 Binder 直接绑定。两条链共用订阅服务，但不共用期望名单或失效策略。这里讨论事件订阅，不是固定间隔执行或扁平动作调度。

### 8.1 数据承载

[`OngoingTriggerPlansComponent`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Domain/Components/OngoingTriggerPlansComponent.cs) 的 `Active` 保存期望条目 `OwnerKey + TriggerIds`，不是 Runner 已生效的注册列表。被动生命周期以 listener 的 `SourceContextId` 为 `OwnerKey`，按被动配置复制计划 ID；条目变化时替换组件并推进 `Revision`，首次添加从 `1` 开始，空名单时移除组件。`Revision` 不是订阅版本或成功确认，调和系统不据此跳过扫描。

### 8.2 系统调和

[`MobaOngoingTriggerPlansReconcileSystem`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Systems/Triggering/MobaOngoingTriggerPlansReconcileSystem.cs) 在 `Execute` 阶段收集同时有 `ActorId` 和 `OngoingTriggerPlans` 的实体；系统顺序为 `ContinuousTick → BuffLifecycleReconcile → OngoingTriggerPlansReconcile → GameplayTick`。没有期望条目时仍提交空列表，以便清掉已消失的 owner。

[`MobaTriggerPlanReconcileService`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Triggering/MobaTriggerPlanReconcileService.cs) 按 owner 比较上一次提交的 ID 序列：先比较哈希，再比较确切顺序，避免碰撞误判；新增或变更时调用 `ApplyOwnerBoundTriggers`，空 ID 或先前跟踪的 owner 不再出现时调用 `StopOwnerBoundTriggers`。它只清理由本服务跟踪的缺席 owner，不扫描全 World 的实际订阅。

调和缓存记录的是**提交过的期望**，不是订阅回执。网关不返回逐项结果；注册被跳过或记录异常但调用正常返回时，相同序列不会触发自动重试。调和服务 `Dispose` 只清缓存，实际句柄和 owner 黑板租约由[订阅服务](#64-moba-计划绑定与释放)持有和释放。Actor 卸载也会直接停止组件中列出的 owner，不必等下一次调和。

### 8.3 相关系统链路

```mermaid
flowchart LR
    Passive["被动生命周期"] --> Component["Actor 组件：期望计划"]
    Component --> ReconcileSys["Execute 阶段扫描"]
    ReconcileSys --> ReconcileSvc["按 owner 调和期望"]
    Continuous["Continuous 生命周期"] --> Binder["OwnerBound Binder"]
    ReconcileSvc --> Gateway["MobaTriggerExecutionGateway"]
    Binder --> Gateway
    Gateway --> Subscription["订阅服务：句柄与黑板租约"]
    Subscription --> Runner["TriggerRunner<IWorldResolver>"]
```

[`MobaContinuousOwnerBoundTriggerLifecycleBinder`](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Triggering/MobaContinuousOwnerBoundTriggerLifecycleBinder.cs) 由 `MobaContinuousManager` 安装。激活时要求配置有 `TriggerIds`，且实例能提供有效执行来源；满足条件后，以执行上下文和配置派生的负数 `OwnerKey` 复制名单并请求订阅，不写 Actor 的期望组件。

- **暂停和恢复**不退订或重订。匹配该 Binder 的触发由门禁检查实例是否活动、未暂停且未终止；有句柄不代表当前事件允许执行。
- **结束、注销或替换绑定**移除本实例的 gate/来源记录并请求停止该 owner 的订阅；Binder 释放时停止其持有的全部绑定并注销门禁。实际 Runner 注销和黑板释放仍归订阅服务。

---

## 9. 扩展点与约束

### 9.1 扩展点

| 扩展点 | 方式 | 适用场景 |
|--------|------|----------|
| 新条件函数 | 注册到 `FunctionRegistry` | 冷却、距离、标签、资源、状态判断 |
| 新动作函数 | 注册到 `ActionRegistry` | 伤害、治疗、位移、召唤、表现 |
| 新动作模块 | 实现 `IPlanActionModule` 并加 `[PlanActionModule]` | MOBA 专用计划动作 |
| 新计划来源 | 扩展 `TriggerPlanJsonDatabase` 转换器 | UGC、编辑器、在线热更 |
| 新触发执行入口 | 封装领域执行器 | 其他玩法模块接入 Triggering |
| 新持续计划调和逻辑 | 扩展 reconcile system / service | 光环、被动、区域、召唤体 |

### 9.2 关键约束

1. **TriggerPlan 是数据，不是逻辑容器**：逻辑应落在 function / action / executable / runner 中。
2. **动作必须可注册、可定位**：不能依赖隐藏反射魔法替代注册表。
3. **条件与动作要考虑确定性**：帧同步和回放场景下，随机和时间必须受控。
4. **持续计划必须显式调和**：不要把长期行为藏在单次触发执行中。
5. **MOBA 规则计划应尽量走正式 Effect/Trace 会话**：这样才能接入诊断、追踪与统一清理。
6. **PlanAction 模块应避免把战斗原语写死成一层巨类**：应拆成小动作模块并按职责组合。
7. **不要混淆事件触发与直接计划执行**：`TriggerRunner<TCtx>` 面向事件订阅和排序派发，`MobaTriggerPlanExecutor.ExecuteRulePlan` 面向同步规则门禁。
8. **技能 RulePlan 失败语义必须显式配置**：需要阻断释放时应使用 `AbortOnFailure`，并提供可诊断的 `FailReason`。
9. **Action observer 属于失败路径的一部分**：`ITriggerActionExecutionScopeObserver.EnterActionExecution` 当前在 action 的 `try/finally` 之外调用；Enter 抛错时 action 与 Exit 都不会执行。Exit 位于 `finally`，若 action 与 Exit 同时抛错，Exit 异常可能覆盖原始 action 异常。领域接入必须让 observer 幂等且不抛错，或在适配器内自行保留原始失败。
10. **快照不冻结条目有效性**：回调内释放注册只让尚未进入的条目失效；已进入的动作及其资源仍按自身执行契约收尾。

---

## 10. 证据与关联文档

### 10.1 证据状态与已知限制

- **E0 实现**：TriggerPlan、Runner、注册表、JSON 计划库和持续执行器均有源码入口。
- **E1 示例**：MOBA 的 RulePlan、PlanActionModule 与持续计划配置给出高接入参考。
- **E2 集成**：技能、Buff、被动、投射物和区域效果均通过 MOBA 应用层消费 Triggering。
- **2026-11-29 局部 E0/E2**：核对第 6 节的实际绑定与释放路径，查阅 [全局执行根](../../../src/AbilityKit.Demo.Moba.Tests/Triggering/MobaGlobalExecutionRootTests.cs) 与 [owner 订阅](../../../src/AbilityKit.Demo.Moba.Tests/Triggering/MobaTriggerPlanSubscriptionServiceTests.cs) 测试源码；未执行测试、宿主或热重载，不提升证据等级。
- **2026-11-29 局部 E0/E2**：核对第 7 节的 RulePlan 路由、返回、补偿与集合所有权；[技能提交补偿](../../../src/AbilityKit.Demo.Moba.Tests/Skill/SkillCommitAtomicityTests.cs)和[动作拒绝](../../../src/AbilityKit.Demo.Moba.Tests/Triggering/PlanActionRejectionTests.cs)仅作测试入口及断言参考，本批未运行。
- **2026-11-29 局部 E0/E2**：核对第 8 节的被动期望调和、Continuous 生命周期与共享订阅清理。[调和测试](../../../src/AbilityKit.Demo.Moba.Tests/Triggering/MobaTriggerPlanReconcileServiceTests.cs)检查哈希碰撞仍会重新提交请求；不证明实际订阅成功，本批未运行测试或战斗 World。
- **E3 契约**：2026-11-27 Windows / .NET 10 Debug 的 `core-stability` 分别运行 `Triggering tests`（192/192）和 `Triggering action scheduling tests`（71/71）单步。前者覆盖分发、通知隔离及动作异常后的作用域退出；后者覆盖默认调度装配、登记上下文、槽位替换、宿主推进和清理。Enter 抛错与 Exit 覆盖原异常按源码核对。未运行 Unity、项目技能链或完整门禁。
- **E4 场景**：Console/Unity 历史 artifact 对实际触发路径提供日期化证据，但不覆盖全部计划类型、热更、异常补偿或持续订阅组合；当前 MOBA 主工程 `279/305` 也不能作为当次完整触发链通过证明。
- **E5 门禁**：尚无针对计划兼容性、配置迁移、全动作目录和性能预算的统一发布门禁。

当前实现仍要求项目自行解决 payload 版本化、未知动作/函数的发布策略、配置批量替换的一致性、observer 的异常隔离，以及动作产生部分副作用后的补偿。Runner 的存在不使一组业务动作自动具备事务性。

- [Buff 系统](03-BuffSystem.md) - Buff 生命周期。
- [投射物系统](04-ProjectileSystem.md) - 投射物实现。

---

*证据等级：本轮为局部 E0/E2；既有公共包 E3 和历史场景 E4 保持原覆盖范围。*
