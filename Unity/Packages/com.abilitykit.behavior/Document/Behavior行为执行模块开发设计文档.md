# Ability-Kit Behavior 行为执行模块开发设计文档

> 文档类型：包内使用指南；保留旧 `Document/` 路径。版本与依赖见 [package.json](../package.json)。
> 核校状态：2026-11-27 部分核校，范围为帧级输出、Manager/直接驱动与 `IContinuous` 生命周期。恢复载荷和项目集成未复验。

## 一、定位与边界

`com.abilitykit.behavior` 是一个按 Tick 驱动的行为决策与执行运行时。它把一次行为拆成两个可替换阶段：`IBehaviorDecision` 根据上下文和世界查询产生 `DecisionResult`，`IBehaviorExecutor` 将结果解释为移动、事件、效果、完成或中断意图。

Behavior 负责驱动 Decision/Executor 和处理帧级意图，不负责遍历行为树节点、管理黑板或观察时间轴。若 Decision 包装独立的 BehaviorTree Runtime，树的推进、停止和释放仍由该适配器负责；Behavior 不自动驱动树，也不依赖其编辑器。

## 二、运行模型

### 2.1 每帧决策与执行

运行中的 `BehaviorRuntime.Tick(deltaTime, frame)` 执行以下顺序：

```text
Running Tick
  -> 写入 CurrentFrame、累加 Q32.32 时间
  -> 清空 BehaviorOutput 和 Runtime 请求标记
  -> Decision.Decide(Context, World)
  -> Executor.Execute(Result, Context, Output)
  -> 优先处理完成请求，其次处理中断请求
  -> 检查 DurationSeconds
```

`BehaviorOutput` 是复用的帧级意图缓冲区。宿主只在实际执行过的 Tick 后消费一次；持续意图需要逐帧重新发布。暂停、终止和非 Running Tick 不会清空上一帧输出，不能把残留事件当作新事件。`PendingEvents` / `PendingEffects` 是底层列表的视图，需要延后消费时复制必要数据，不要保留视图。

`DefaultExecutor` 只翻译 `Continue` 的有目标移动、`Complete` 与 `Interrupt`，不会兑现运动、事件、效果或 `ChangeState`；消费端由宿主装配。`RequestComplete` / `RequestInterrupt` 是当次执行中的请求，不是跨帧命令队列：在 Tick 之前设置会被入口清掉。Tick 外要立即收尾，使用显式 `Complete` / `Interrupt`。

### 2.2 生命周期

```text
Created -> Running -> Completed
                  \-> Interrupted
Running <-> Paused
```

`Start()` 只接受 Created；`Pause()` / `Resume()` 只改变此实例的阶段，不转发给 Decision、树或外部运动系统。非 Running 时不计时。`ElapsedSeconds` 是累积定点时间的浮点视图；到期检查发生在 Decision/Executor 之后，因此到期 Tick 仍可能生成输出。

实现 `IContinuous` 时的映射为：

| BehaviorPhase | ContinuousState |
|---|---|
| Created | Inactive |
| Running | Active |
| Paused | Paused |
| Completed | Expired |
| Interrupted | Aborted |

完成和中断先写终态，再调用 `OnComplete` / `OnInterrupt`，最后才发 `IContinuous.OnEnded`。绑定了 `BehaviorManager` 时，清理发生于前一组同步回调；直接创建不自动获得此清理。`IContinuous.End(Completed)` 完成，其他 End 原因转成中断，`OnEnded` 报告 `Interrupted`，不保留原枚举值。

## 三、所有权与清理

| 入口 | 装配与推进 | 停止和释放 |
| --- | --- | --- |
| `BehaviorManager` | 用 `CreateBehavior(config)` 注册并启动；提供 Decision、拥有者、可选 Executor、World 和持续时间。单一宿主调用 `manager.Tick(dt, frame)`，自行消费所需输出。 | 终态回调同步解除订阅、释放可 `Dispose` 的 Decision、移除绑定和索引，再发 `OnBehaviorEnded`。Executor 与 World 不由 Manager 自动释放。 |
| 直接 `new BehaviorRuntime(config)` | 提供兼容的 Decision / Executor / World；自行 `Start()`、`Tick(dt, frame)`，并消费当前 Tick 输出。 | 需要显式终止、解除订阅和释放自有资源；`Complete` / `Interrupt` 不负责销毁 Decision。 |
| `AbilityBehaviorPhase` | 阶段直接创建、启动并推进 Runtime；`ProcessOutput` 消费移动、效果和事件，由子类实现领域操作。 | 阶段中断会先中断仍 Running 的 Runtime；`Cleanup` 只解除订阅并丢弃引用，`OnExit` / `Reset` 不替代终止或 `Dispose`。接入方应安排资源所有者的收尾，不要再把该实例交给另一个驱动。 |
| `IContinuous` | 默认持续体管理器可接管登记、激活、暂停和终止通知；它不调用 `BehaviorRuntime.Tick`。 | 解除登记不是终止，也不释放 Decision。宿主要协调谁执行终止、谁清理资源。 |

Manager 从后往前推进注册序列表，不按字典枚举、也不按 Priority 排序；本次推进的当前项自结束可同步移除。回调里创建行为、删除其他项或再次 Tick 不受隔离，可能破坏遍历顺序；把这些跨项操作排队到 Tick 外。

关停时先停止驱动，再调用 `BehaviorManager.Dispose()`：它会中断 Running 和 Paused 实例，清理其他登记项及恢复保留项。正常清空后再次调用不重复释放，但没有禁止重新创建的 disposed 守卫，也不隔离每项释放或通知的异常。宿主应把它作为退出入口而非重置方法。

## 四、异常与失败边界

Decision 或 Executor 抛出的异常会被捕获并转换为 `Interrupt($"Exception: {ex.Message}")`。这保证行为不会继续运行，但当前中断原因主要保留异常消息，不包含异常类型、堆栈、行为实例和帧号等结构化诊断信息。需要可靠故障定位时，宿主应在 Decision/Executor 外层记录结构化日志，并避免把敏感信息直接放入用户可见原因。

其他必须显式处理的边界：

| 边界 | 当前语义 | 接入要求 |
|---|---|---|
| 空或无效 Decision | 依赖创建配置与调用方保证 | 创建前校验并拒绝 |
| Duration | 只在 Running Tick 中累计 | 暂停期间是否计时由宿主语义决定，不能默认推断 |
| 持续输出 | 每帧清空 | 每帧重发意图 |
| Pause | 只改变 Runtime 阶段 | 外部系统需自行停止/恢复 |
| 终态回调失败 | Phase 已写入；前序回调抛错可阻止后续 `IContinuous.OnEnded`。若 Decision.Dispose 抛错，Manager 可能已解绑回调但尚未删除条目 | 不把终态当成已清理；避免收尾回调抛错，异常后核对 Behavior/Continuous 索引、订阅和自有资源 |
| Tick 内异常 | Decision/Executor 失败会尝试中断，已推进的时间、State、已有输出和外部动作不会回滚 | 将失败帧输出交由宿主明确处理，不假定自动丢弃；在扩展边界提供诊断 |

## 五、目录与扩展点

```text
Runtime/
├── Core/       BehaviorPhase、DecisionResult、BehaviorEntityId 等值类型
├── Interface/  IBehaviorContext、IBehaviorDecision、IBehaviorExecutor、Output 契约
├── Runtime/    BehaviorRuntime、BehaviorManager、恢复相关入口
├── Executor/   执行器扩展基类
└── Pipeline/   AbilityBehaviorPhase
```

扩展 Decision 时应保持纯决策边界：通过 `IBehaviorContext` 读取配置、状态和目标，通过 `IWorldQuery` 查询世界，不直接持有 Manager 或修改外部系统。扩展 Executor 时应明确每种 `DecisionKind` 的副作用归属；若需要 ChangeState、事件总线或效果系统，应由上层适配器消费输出，而不是把跨模块生命周期偷偷放入默认 Executor。

## 六、消费者与证据

2026-11-27，Windows / .NET 10 Debug：本地隔离工程直接引用 Behavior .NET 镜像和仓库既有的 `BehaviorManagerLifecycleTests`，通过 `3/3`。覆盖完成/中断清理、正常 `Dispose` 及重复调用，不覆盖回调故障或 Phase。原 MOBA 测试工程被同工程的 `ConsoleMobaEpisodeTests` 编译错误阻断；隔离通过不代表原工程、Unity、项目恢复或完整门禁通过。Continuous 包的单步测试另计，不视为 Behavior 集成测试。

源码见 [BehaviorRuntime](../Runtime/Runtime/BehaviorRuntime.cs)、[BehaviorManager](../Runtime/Runtime/BehaviorManager.cs)、[AbilityBehaviorPhase](../Runtime/Pipeline/AbilityBehaviorPhase.cs)。恢复是独立的可选契约，见 [BehaviorManagerRecovery](../Runtime/Runtime/BehaviorManagerRecovery.cs)；普通终止和释放不能用静默保留/重绑替代。

## 七、采用门槛

新接入先确定唯一驱动、输出消费时点和资源拥有者；再验证正常完成、中断、暂停后关闭和异常路径。需要世界恢复时，另行验证依赖重绑与上层快照契约，不把生命周期测试当成恢复证明。

跨包的装配和管理边界由仓库 `Docs/design/08-GameplayModules/11-ContinuousFrameworkDesign.md` 维护；BehaviorTree 执行与快照见 `Docs/design/13-FrameworkCore/07-BehaviorTreePackageDesign.md`。
