# com.abilitykit.triggering.actionscheduling

> 文档类型：包入口与使用指南；适用版本及环境见 [package.json](package.json)。
> 核校状态：部分核校，2026-11-27；核对公共 Runner 接线、登记、推进和收尾，不含 Unity 或项目集成验收。

Triggering 的可选扁平动作调度扩展。即时规则不需要安装本包；自有调度的项目可以直接实现 `IFlatActionScheduler`，无需引用内置实现。

## 接入

1. 安装本包，在使用方的 asmdef 中显式引用 `AbilityKit.Triggering.ActionScheduling`（同时按需引用 `AbilityKit.Triggering`、`AbilityKit.Core`）。.NET 使用方直接引用 `AbilityKit.Triggering.ActionScheduling.csproj`。
2. 创建 `ActionSchedulerManager`（命名空间 `AbilityKit.Triggering.Runtime.ActionScheduler`），将其作为 `flatActionScheduler` 注入 `TriggerRunner<TCtx>`。安装本包不会自动注册服务或推进时间。
3. 用 `runner.RegisterPlan(eventKey, plan)` 注册并保管返回的句柄。没有注入调度器时，只要计划的扁平 `Actions` 含非即时模式，该入口就会拒绝订阅；已注入也不代表调度模式已通过预检。事件派发、规则进入混合动作执行后，才调用 `BindPlan` 并登记实际到达的非即时槽位。
4. 在宿主循环中串行调用 `manager.Update(deltaMs, dispatcherContext)` 推进；计时使用宿主提供的增量，不从注册规则或收到事件的墙钟时间推算。停用时按[推进、停止与释放](#推进停止与释放)回收，不能只释放注册句柄。

## 首发 API

| 公开类型 | 支持的宿主入口 |
| --- | --- |
| `ActionSchedulerManager` | 构造时可传池；通过 `IFlatActionScheduler` 注入；用 `Update` 串行推进，`RemoveScheduler` / `Clear` 清理。`SchedulerCount` 是当前分组数，`TotalActionCount` 是当前持有实例数，包括尚未回收的终态实例，并非正在执行的数量。 |
| `ActionSchedulerPools` | 按默认配置构造，可给诊断作用域命名；`Prewarm` 预热、`Dispose` 释放。`GetDebugSnapshots` 仅在 Unity Editor 可用，用于诊断，不承诺固定的池明细。 |

## 登记与失败处理

非即时扁平动作按 `TriggerId` 分组，组内以动作在计划中的索引作为槽位。同一规则绑定再次触发时替换对应槽位，而不是追加一份待执行动作。分组按绑定 owner 的引用识别归属，不按计划内容判断相等；即使用同一份计划数据重新调用 `RegisterPlan`，也是新的绑定。需要换绑定时，先退订旧规则并清理旧分组，再启用新规则。

| 失败发生点 | 调度状态 |
| --- | --- |
| `BindPlan` 发现不支持的调度模式或执行策略 | 在规则开始执行动作前拒绝；不创建分组、不登记槽位、不执行同计划的即时动作。 |
| 新实例准备失败 | 该槽位原有实例及其计时进度保留（原来没有实例则仍为空）；归还已租用的执行器也失败时，按装配、归还顺序聚合原异常。 |
| 新实例已登记，旧实例清理失败 | 新实例仍留在该槽位，后续可以推进；中断失败仍会尝试归还旧实例，两步都失败时按中断、归还顺序聚合异常。 |
| 同一次触发中的某个槽位登记失败 | 不回滚此前已登记的槽位或已执行的即时动作，也不继续处理本次规则的剩余动作。 |

能力预检发生在派发进入混合计划时，不代替装载时的完整计划校验。默认实现接受 `Delayed`、`Periodic`、`Continuous`，拒绝 `Timeline`、`WithRollback` 和未知的调度模式或执行策略。即时动作不属于调度器的预检范围。

通过 `TriggerRunner<TCtx>` 派发时，预检及登记异常均按规则动作失败报告。**收到失败诊断不等于登记未生效**；不要为消除错误直接重派发整个事件，否则可能再次运行即时动作，或重新替换已有待执行动作。

通过计划绑定的调度动作及条件使用**当前槽位实例登记时**的 payload 和 `ExecCtx`，不是 `Update` 参数里的 dispatcher context。同槽换新后使用新登记的数据；旧槽保留时仍使用旧登记的数据。捕获不等于深拷贝，宿主应保证被捕获引用的生命周期，不能假定其内容被冻结。

## 推进、停止与释放

- `Update` 只接受有限的非负毫秒增量。负数、`NaN` 和正负无穷在读取宿主上下文、修改调度状态之前抛出 `ArgumentOutOfRangeException`。`Update(0, ...)` 不增加经过时间，但不是空操作：仍可执行已满足执行条件的动作（例如零间隔 `Continuous`），并回收终态实例。
- 宿主增量和计划配置仍使用 `float` 毫秒值；默认实现用 `double` 累计时间及记录重试期限，避免长时间运行后常见的小步长被单精度舍掉。这不会恢复输入提交前已丢失的精度，也不提供固定点时钟或跨平台回滚保证。
- `Periodic` 和 `Continuous` 达到正数 `MaxExecutions` 后完成，`-1` 表示不限次数。`Continuous` 的间隔为 `0` 时，每次宿主推进最多执行一次。
- 正间隔的 `Periodic` 和 `Continuous` 在一次 `Update` 跨过多个间隔时，每个实例最多执行一次，不补跑，也不把错过的周期计入 `MaxExecutions`。下一次到期从本次实际执行的宿主时间重新计时，不对齐原来的周期。例如间隔为 10 ms，登记后首次推进 35 ms 只执行一次，下次最早在累计 45 ms 执行。需要固定周期对齐或补跑时，由宿主自行分步推进，或注入自定义 `IFlatActionScheduler`。
- 宿主串行调用 `Update`，不要从调度回调重入同一管理器的推进或清理。暂停推进只需停止调用 `Update`；事件仍可派发、计划仍可登记。
- 单个动作的条件或执行失败不会阻止本次推进的其他动作；执行器收到动作失败时，可能按计划策略重试。此隔离不涵盖宿主上下文读取或终态实例归还失败；`Update` 抛出此类异常时，已经推进的动作不会回滚。
- 结束规则时，在宿主安全点先释放注册句柄，再调用 `RemoveScheduler(triggerId)` 清理该组动作；移除分组不会解除订阅，未退订的规则可在后续派发重新登记。管理器推进并确认分组为空时会自动移除它。
- 整体关闭时，先退订相关规则并停止推进，在回调和推进之外调用 `Clear()`。如果使用宿主提供的池，最后释放池（共享池需等所有使用方清理完毕）。这些操作不撤销已执行动作的业务副作用。
- 清理若因重入检查被拒绝，不会开始移除。通过检查后，`RemoveScheduler` 即使报告清理异常也会移除目标分组；`Clear` 会继续清理其他分组、清空索引，再报告异常。重新调用清理不会重试已经从索引移除的实例。
- 对象池归还包装执行器失败时，仍尝试归还它持有的内部执行器。只有一处失败时保留原异常；两处都失败时，`AggregateException` 按包装器、内部执行器的顺序保留原异常。

## 能力边界

分组、动作实例、执行器和池配置是内部实现，不是扩展点；需要自定义调度行为时应实现 `IFlatActionScheduler`。上述失败语义属于本包的默认实现，不是所有调度器的互换承诺。

这是原内置扁平动作调度的独立装配，不接管执行树、事件派发、帧时钟或恢复策略。周期、持续、重试和 `Queued` 是本实现行为，不是其他调度器的互换承诺；本包不提供调度快照或预测回滚契约。

## 源码目录

| 目录 | 职责 |
| --- | --- |
| `Runtime/Scheduling/` | [`ActionSchedulerManager`](Runtime/Scheduling/ActionSchedulerManager.cs) 提供宿主入口；管理器、分组、实例及工厂负责登记、推进和回收的编排。 |
| `Runtime/Execution/` | 定义内部执行器，并实现默认执行和重试。 |
| `Runtime/Pooling/` | 管理实例及执行器的租用与归还，池的生命周期仍由宿主负责。 |
| `Runtime/Compatibility/` | 保留 `Queued` 执行策略的兼容包装器。 |

以上目录共用同一个运行时程序集，不构成独立模块或扩展点。显式装配、槽位替换及宿主推进示例见 [Unity 接入测试源码](Tests/Editor/ActionSchedulerAdapterTests.cs)。

2026-11-27，Windows / .NET 10 Debug 下 `core-stability` 的 `Triggering action scheduling tests` 单步 71/71，`Triggering tests` 单步 192/192。未运行 Unity EditMode、实际业务链或完整门禁；不据此声明独立 Unity 安装已验证。
