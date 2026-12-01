# MOBA PlanActions DSL 与 Continuous Runtime 深潜

> 文档类型：MOBA 项目应用组合深潜
> 核校状态：部分核校。2026-11-30 按当前工作区源码核对第 7 节的间隔过程、发射调度、施法 Run 和通用包装器；未运行宿主、测试或恢复链。
> 其余章节保留 2026-08-16 基线，未随本批重新核校。
>
> 本文补充 MOBA 示例中还未单独展开的两条关键设计线：一条是 Trigger Plan Action 的 DSL/Schema/Module 体系，另一条是 Buff/Projectile/Passive 等 continuous runtime 的生命周期、视图化查询与上下文边界。它们共同决定了“配置动作如何被解析成强类型执行单元”，以及“持续行为如何在运行时被观测、诊断和复用”。

## 1. 设计目标

| 目标 | 说明 | 代表源码 |
|------|------|----------|
| 强类型动作 DSL | 用 schema 统一定义 action 名称、参数解析、验证与执行，避免每个玩法模块手写字符串解析 | `MobaPlanActionSchemaBase<TActionArgs>` |
| 动作模块标准化 | 通过 module base 统一 ActionId、诊断输出、依赖解析与执行包装 | `MobaPlanActionModuleBase<TActionArgs, TModule>` |
| 配置驱动注册 | 启动时集中注册所有 plan action module，动作名与实现类一一对应 | `PlanActionModuleRegistry`、`PlanTriggeringStage` |
| 持续运行时可观测 | continuous runtime 不只是内部状态，还要能被查询成稳定 view 供诊断/回放/调试消费 | `MobaContinuousRuntimeQueryService`、`MobaContinuousRuntimeView` |
| 上下文边界可追踪 | source actor、target actor、root context、owner context、live runtime boundary 都要被保留下来 | `MobaContextSourceView`、`MobaContinuousRuntimeDebugInfo` |

## 2. PlanActions 与 Continuous Runtime 的关系

MOBA 的触发链路可以拆成两层：

1. **PlanActions DSL 层**：负责把 TriggerPlan 中的 action 配置解析成强类型 args，再由 module 执行到实际 gameplay service；
2. **Continuous Runtime 层**：负责表达“会持续存在并可被步进/查询/绑定”的实体，例如 Buff、Projectile、Passive、Area 等。

这两层不是割裂的：很多 plan action 会创建或刷新 continuous runtime，continuous runtime 也会回头暴露 context/debug 信息给 validation、trace 和 presentation。

```mermaid
flowchart TB
    subgraph Config[TriggerPlan 配置]
        Plan[TriggerPlanJsonDatabase]
        Action[Action 配置]
    end

    subgraph DSL[PlanActions DSL]
        Schema[MobaPlanActionSchemaBase]
        Module[MobaPlanActionModuleBase]
        Registry[PlanActionModuleRegistry]
        Exec[MobaEffectExecutionService]
    end

    subgraph Continuous[持续运行时]
        Runtime[MobaContinuousRuntimeBase]
        Buff[BuffContinuousRuntime]
        Projectile[MobaProjectileLaunchContinuous]
        Query[MobaContinuousRuntimeQueryService]
        View[MobaContinuousRuntimeView]
    end

    subgraph Observability[诊断与验证]
        Diagnostics[MobaPlanActionDiagnostics]
        Validation[MobaRuntimeValidationService]
        Context[MobaContextIntegrityRuntimeValidator]
    end

    Plan --> Action --> Schema --> Module --> Exec
    Registry --> Module
    Module --> Runtime
    Runtime --> Query --> View
    Runtime --> Diagnostics
    Query --> Validation --> Context
```

## 3. `MobaPlanActionSchemaBase<TActionArgs>`：动作 DSL 的语义入口

`MobaPlanActionSchemaBase<TActionArgs>` 是所有 MOBA 计划动作结构描述的统一基类。它解决三个问题：

- **动作命名**：`ActionName` 是配置中的唯一语义名；
- **参数解析**：把 `Dictionary<string, ActionArgValue>` 解析为强类型 `TActionArgs`；
- **参数验证**：通过 `TryValidateArgs` 提前发现配置错误。

### 关键能力

| 能力 | 说明 |
|------|------|
| `ConfigActionName` | 配置侧动作名 |
| `ActionId` | 通过 `PlanActionRegisterUtil.GetActionId(ActionName)` 映射为稳定 id |
| `ArgsType` | 反射/注册时识别参数类型 |
| `ParseArgs(...)` | 读取命名参数并结合 `ExecCtx<IWorldResolver>` 解析运行时值 |
| `TryValidateArgs(...)` | 对 action 参数做配置期校验 |

### 解析辅助方法

基类提供了一组面向配置 DSL 的读取工具：

- `ReadFloat` / `ReadInt` / `ReadBool` / `ReadEnum`：按别名从 named args 取值；
- `ReadPositiveInts`：读取正整数数组；
- `RequireAny`：强制某组参数至少存在一个；
- `TryReadCurrentPayloadNumber` / `ReadCurrentPayloadInt`：从当前 trigger payload 读取字段值。

这些方法意味着动作配置并不是“直接写死一个字段名”，而是可以演化出兼容历史配置的别名集合。

```mermaid
sequenceDiagram
    participant Registry as ActionSchemaRegistry
    participant Schema as MobaPlanActionSchemaBase
    participant Args as named args / payload
    participant Ctx as ExecCtx<IWorldResolver>

    Registry->>Schema: parse request
    Schema->>Args: ReadFloat / ReadInt / ReadEnum
    Schema->>Ctx: resolve numeric ref / payload field
    Schema-->>Registry: typed TActionArgs
```

## 4. `MobaPlanActionModuleBase<TActionArgs, TModule>`：动作执行模板

`MobaPlanActionModuleBase` 负责把 schema 输出的强类型 args 执行到 gameplay 代码。

### 关键职责

| 职责 | 说明 |
|------|------|
| ActionId 收敛 | `ActionId` 只从 `Schema.ActionId` 派生，避免重复声明 |
| ActionName 映射 | 通过 `IMobaPlanActionMetadata` 暴露配置名 |
| 依赖解析 | `TryResolveRequired<T>` 统一请求 world service |
| 诊断输出 | `LogRejected` / `LogApplied` / `LogInvestigation` 统一写日志 |

### 为什么要有 module base

如果没有这层基类，每个 action module 都要重复：

- 取 ActionId；
- 找 action 名；
- 处理依赖缺失；
- 输出一致的诊断文本。

基类让“动作模块”的差异只剩下真正业务逻辑。

## 5. 典型 PlanAction 模块族

当前 MOBA 的 action 族已经覆盖了多种玩法语义：

| 族 | 示例 |
|----|------|
| 技能 | `StartCooldown`、`ConsumeResource`、`CancelSkill`、`SpawnSummon`、`ShootProjectile` |
| 战斗 | `GiveDamage`、`TakeDamage`、`AddBuff`、`RemoveBuff`、`AddShield`、`RemoveShield` |
| 运动 | `Dash`、`Blink`、`Pull` |
| 调试/表现 | `DebugLog`、`PlayPresentation` |
| 游戏变量 | `SetGameplayVar`、`AddGameplayVar` |
| 结束控制 | `EndGame` |

这些模块的共同模式是：

1. schema 解析配置参数；
2. module 在 `Execute` 中请求运行时依赖；
3. 通过 `MobaPlanActionDiagnostics` 输出 rejected/applied/investigation；
4. 必要时创建/刷新 continuous runtime 或调用 combat/buff/projectile service。

## 6. 启动期安装：`PlanTriggeringStage`

`PlanTriggeringStage` 在 bootstrap 阶段调用 `MobaEffectExecutionService.InitializePlanActions()`，由服务统一注册所有 plan action 模块。

这意味着：

- 动作注册不散落在具体 buff 或 skill 里；
- 启动时可以一次性检查缺失 schema/module；
- 动作表与执行链路同步进入世界。

```mermaid
flowchart TD
    A[Bootstrap / PlanTriggeringStage] --> B[InitializePlanActions]
    B --> C[PlanActionModuleRegistry]
    C --> D[注册全部 schema/module]
    D --> E[Trigger execution 可用]
```

## 7. Continuous Runtime：持续行为对象化

`MobaContinuousRuntimeBase` 是持续运行时的最底层基类。`BuffContinuousRuntime`、`MobaProjectileLaunchContinuous` 等都以它为基础实现。

### 连续运行时的核心特征

- 不是一次性 action，而是可持续存在的 runtime 实体；
- 具有 owner/source/target/context 信息；
- 支持生命周期事件；
- 能被 query service 视图化；
- 可绑定 tag rule、modifier、state sync、debug source。

### 典型实现

| 类型 | 特点 |
|------|------|
| `BuffContinuousRuntime` | Buff 生命周期外壳，支持 duration、interval effect、state sync、debug source、execution context provider |
| `SkillPipelineContinuousRuntime` | 施法阶段的标签与门控外壳，不持有或推进 Run |
| `MobaTriggerIntervalContinuousRuntime` | 配置驱动的间隔触发过程，时长可选；周期分发与到期判断分开 |
| `MobaPipelineContinuousRuntime<TCtx>` | 可接收已创建 Run 的通用包装器；当前仓库 C# 源码中未找到构造调用方 |
| `MobaProjectileLaunchContinuous` | 启动发射并观察发射序列的完成条件；默认序列走 Projectile 帧调度 |

### 固定间隔与 Pipeline-backed 的边界

先按当前宿主的推进者辨认链路，再判断是否需要引入 Pipeline。间隔过程、发射序列和施法 Run 不是同一个执行器的不同配置。

| 当前链路 | 创建与推进 | 暂停、中断与收尾 |
| --- | --- | --- |
| 固定间隔触发 | 被动通过 [`MobaTriggerIntervalContinuousService.UpsertProcess`](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Triggering/MobaTriggerIntervalContinuousService.cs) 申请或复用实例。`MobaContinuousManager` 先推进时长，再由间隔处理器扣减余额、派发触发器。 | 管理器跳过已暂停或本帧不准执行的实例；对未收到执行步长的过程不扣减时间。运行时到期先结束，因此到期帧不会再派发间隔计划；owner 收尾由服务结束过程并清理索引。详见[间隔计划装配](../../08-GameplayModules/11-ContinuousFrameworkDesign.md#71-与-triggering-包的协作)。 |
| 默认投射物发射 | [`MobaProjectileService`](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Projectile/MobaProjectileService.cs) 创建 `MobaProjectileLaunchContinuous`，激活时启动发射。默认 [`RepeatProjectileLaunchSequence`](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Projectile/Launch/RepeatProjectileLaunchSequence.cs) 从下一逻辑帧安排一次或重复发射，由 [`ProjectileTickSystem`](../../../../Unity/Packages/com.abilitykit.combat.projectile/Runtime/Projectile/Systems/ProjectileTickSystem.cs) 驱动 Projectile 服务，不创建 Pipeline Run。 | 外壳的 Tick 只检查发射器是否已移除，或调度已结束、结束时间已到且无活动弹体。暂停外壳不会暂停独立 schedule；执行门控被拒绝时外壳请求中断。外壳结束后经 `StopLaunch` → `Sequence.Stop` 取消剩余调度、更新发射器状态，不直接销毁已发射弹体。 |
| 施法阶段 | [`SkillPipelineRunner`](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Skills/Pipeline/SkillPipelineRunner.cs) 启动 PreCast/Cast Run 并在 `Step` 推进；`SkillPipelineContinuousRuntime` 只参与标签投影和执行门控。 | 门控不通过时 Runner 跳过本次推进，不等同于调用 Run 的 `Pause()`。外壳终止或目标丢失策略要求取消时，Runner 中断 Run，再收尾业务上下文。PreCast 完成后衔接 Cast；终态由 Run 走框架清理、Runner 走领域收尾，其中已注册的 Context cleanup 会请求结束外壳。 |

[`MobaPipelineContinuousRuntime<TCtx>`](../../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Runtime/MobaPipelineContinuousRuntime.cs) 是另一种组合方式，不是上述链路的默认入口。构造器接收已有的 `IAbilityPipelineRun<TCtx>`，不创建阶段或启动 Run。成功激活并由管理器推进后，`TickManaged` 调用 `Run.Tick`，把 `Completed` / `Failed` 映射成外壳的完成 / 中断；暂停与恢复分别转发给 Run。

要区分 **Run 先终止**与**外壳先结束**：外壳收到非 `Completed` 的结束原因且 Run 仍在执行时调用 `Interrupt()`；外壳被提前按 `Completed` 结束时只调用 `Cancel()`。后者只记取消标志，须下一次 `Tick` 才走失败收尾，而终止后的外壳不会再获管理器推进。包装器没有额外调用 `Release()`，也未提供负责兜底的 `Dispose()`；若接入方允许这条提前结束路径，必须明确谁继续处理 Run 终态，不能把外壳注销当作 Run 已清理。通用 Run 契约见[包内使用指南](../../../../Unity/Packages/com.abilitykit.pipeline/Documentation~/Usage.md#停止-run)。

### 维护规则

- 不要把间隔过程扩成阶段编排器。条件等待、并行或重复阶段可以由领域流程编排；若考虑在发射序列内组合 Pipeline，先明确 Run 的时钟、阶段与资源所有者。当前默认发射序列未采用这种组合，扩展接口存在不代表已接入或已获机制批准。
- 不要让 motion/displacement 直接由通用 continuous 推 transform；位移源必须进入 motion pipeline 做优先级、叠加、覆盖和最终位移仲裁。
- pipeline-backed continuous 的 tag/modifier 生命周期以 outer continuous 为准，阶段内部不要再独立决定 tag 清理。
- 只有当流程需要被 query、debug、tag rule、modifier projection 或 interruption 统一治理时，才需要包一层 continuous。

## 8. `MobaContinuousRuntimeQueryService`：把持续运行时变成可查询视图

`MobaContinuousRuntimeQueryService` 是观察 continuous runtime 的标准入口。

### 它做了什么

| 方法 | 作用 |
|------|------|
| `GetOwnerContinuous(ownerActorId)` | 获取指定 owner 的连续运行时 |
| `GetAllContinuous()` | 获取全局 active continuous |
| `TryGetRuntimeView(continuous, out view)` | 单对象视图化 |
| `GetLifecycleReason(continuous)` | 返回最近生命周期事件与原因 |
| `GetTagRuleResult(continuous)` | 返回 tag rule 结果或解释 |

### 生命周期绑定

该 service 同时实现 `IContinuousLifecycleBinder`：

- `OnRegistered` / `OnActivated`：记录注册与激活；
- `OnPaused` / `OnResumed`：记录 tag rule/lifecycle 暂停恢复；
- `OnEnded` / `OnUnregistered`：记录结束原因。

这使 continuous runtime 不再只是“黑盒 IContinuous”，而是有可追踪原因的运行态对象。

```mermaid
sequenceDiagram
    participant Manager as IContinuousManager
    participant Query as MobaContinuousRuntimeQueryService
    participant Builder as MobaContinuousRuntimeViewBuilder
    participant Validator as Runtime/Diagnostics

    Manager->>Query: OnRegistered / OnActivated
    Manager->>Query: OnPaused / OnResumed / OnEnded
    Query->>Builder: Build(continuous)
    Builder-->>Query: MobaContinuousRuntimeView
    Query-->>Validator: lifecycle reason / tag rule result / view
```

## 9. `MobaContinuousRuntimeView`：持续运行时的稳定观测模型

`MobaContinuousRuntimeView` 把 continuous runtime 的结构和上下文压平为一个只读视图。

### 关键字段

- 身份：`Id`、`Kind`、`ConfigId`；
- 所有权：`OwnerId`、`OwnerActorId`、`SourceActorId`、`TargetActorId`；
- 上下文：`SourceContextId`、`ParentContextId`、`RootContextId`、`OwnerContextId`；
- 状态：`State`、`IsActive`、`IsPaused`、`IsTerminated`；
- 时间：`ElapsedSeconds`、`DurationSeconds`、`RemainingSeconds`、`IntervalSeconds`、`IntervalRemainingSeconds`；
- 结构：`Stack`、`MaxStack`、`IntervalEffectIds`、`Tags`、`Modifiers`；
- 诊断：`LastTagRuleResult`、`CurrentTagRuleResult`、`ContextSource`。

### 为什么要有 view

它解决的是“continuous runtime 的内部状态不能直接暴露给外部系统”的问题：

- 诊断系统需要稳定字段；
- replay/trace 需要可记录结构；
- 未来若 runtime 内部实现改变，view 可以保持兼容。

## 10. 运行时上下文边界

MOBA 的 continuous runtime 与 context 设计很强调边界来源：

- `MobaContextSourceView` 区分 origin / lineage / execution / runtime debug；
- `MobaContextSourceBoundary` 区分 snapshot / execution / live runtime；
- `HasLiveRuntime` 只表示存在真实 runtime backing；
- `HasRuntimeDiagnostics` 表示存在 runtime kind/config 等诊断元数据，不要求 live runtime；有效 capability handle 同样不会自动把 snapshot 提升为 live runtime。

`MobaContinuousRuntimeView` 和 `MobaContextIntegrityRuntimeValidator` 正是围绕这些边界工作：

- context 是否可解析；
- source actor / source context 是否同时存在；
- root context / owner context 是否完整；
- live runtime boundary 是否真的落在 live runtime source 上。

## 11. 这一层最值得关注的几个模块

| 模块 | 价值 |
|------|------|
| `GiveDamagePlanActionModule` | 展示 target resolve、combat pipeline、trace 输出、失败诊断 |
| `ShootProjectilePlanActionModule` | 展示 launch 参数、持续 runtime 创建、射击配置 DSL |
| `AddBuffPlanActionModule` | 展示 buff 绑定与 target request 解析 |
| `DashPlanActionModule` / `BlinkPlanActionModule` | 展示运动类 action 的方向解析与执行管线 |
| `PlayPresentationPlanActionModule` | 展示逻辑动作与表现模板的桥接 |

## 12. 仍值得继续拆分的点

| 候选专题 | 拆分理由 |
|----------|----------|
| PlanActions 全量 DSL | 当前文档覆盖了基类与注册/执行模式，仍可把每个动作族拆成独立配置文档（技能、战斗、运动、表现、调试） |
| Continuous Runtime 状态同步 | Buff/Projectile 等 runtime 的 state sync、tag rule、modifier explain 与 snapshot 还可继续深挖 |
| Continuous Runtime Debug Source | debug info 的结构化输出可以和 trace / validation 再合并成单文档 |

## 13. 源码锚点

| 主题 | 源码 |
|------|------|
| PlanAction 模块基类 | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Triggering/PlanActions/Core/MobaPlanActionModuleBase.cs` |
| PlanAction schema 基类 | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Triggering/PlanActions/Core/MobaPlanActionSchemaBase.cs` |
| PlanAction 注册 | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Triggering/PlanActions/Core/PlanActionModuleRegistry.cs` |
| PlanAction 注册工具 | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Triggering/PlanActions/Core/PlanActionRegisterUtil.cs` |
| Plan action 安装阶段 | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Systems/Bootstrap/Flow/Stages/PlanTriggeringStage.cs` |
| 运行时校验 | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Validation/MobaRuntimeValidation.cs` |
| Continuous 查询服务 | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Runtime/Views/MobaContinuousRuntimeQueryService.cs` |
| Continuous 视图定义 | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Runtime/Views/MobaContinuousRuntimeViews.cs` |
| Trigger interval continuous runtime | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Triggering/MobaTriggerIntervalContinuousRuntime.cs` |
| Pipeline-backed continuous runtime | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Continuous/Runtime/MobaPipelineContinuousRuntime.cs` |
| Buff continuous runtime | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Buffs/Runtime/BuffContinuousRuntime.cs` |
| Skill pipeline continuous runtime | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Skills/Pipeline/SkillPipelineContinuousRuntime.cs` |
| Projectile continuous runtime | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Projectile/Launch/MobaProjectileLaunchContinuous.cs` |
| Context source 视图 | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Context/Providers/MobaTriggerContextProviders.cs` |
| Context integrity validator | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Validation/MobaContextIntegrityRuntimeValidator.cs` |

## 14. 当前 DSL 收紧、失败事务与应用层边界

当前工作区的两个 PlanAction 变化体现了 DSL 应承担的真实责任：

| Action | 新增/收紧语义 | 失败行为 |
|--------|---------------|----------|
| `GiveDamage` | `attribute_source` 明确区分 AttributionActor 与 SkillCaster；攻击属性来源不改变 damage attribution actor | ratio 非零时无法解析 runtime/caster/attribute group 会显式 rejected，不再静默退化为纯基础伤害 |
| `SpawnArea` | `MobaAreaRuntimeService` 与 `MobaExecutionContextRegistry` 是必需依赖，source context 必须可建立 | 注册失败会 rollback area runtime、despawn area 并以 Failed 结束正式 Context；Trace 可选投影 |

配置完整性还必须早于运行时事务。2026-08-16 主 MOBA .NET 工程 279/305，26 项共同被 SpawnArea `duration 300ms < delay 400ms` 的 BootstrapStrict 校验阻断。View Runtime 147/147、Host 6/6、Acceptance 8/8 独立通过；本地 Unity ownership 9/9 证明 Buff/Projectile/Summon/Skill capability 清理，不覆盖 PlanAction 全 DSL。

ActionSchema、Continuous manager 和 Pipeline-backed continuous 是可复用机制；动作名字、参数兼容别名、属性来源策略、区域注册、MOBA runtime view 与 context lineage 都是项目应用层。不同游戏几乎必然拥有不同 DSL 和 continuous 组合，因此这里应保持高接入度参考，而不是框架默认动作全集。

*文档版本：v3.0 | 历史正文基线：2026-08-16；第 7 节核校范围见文首。*
