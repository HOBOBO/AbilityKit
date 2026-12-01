# Triggering — 事件触发规则引擎

## 一、定位

Triggering 回答的问题是：**当事件发生时，哪些游戏规则应被评估，满足什么条件，以及按什么顺序执行哪些动作？** 延迟与周期是可选的规则能力，不是触发或即时执行的前提。

它是 AbilityKit 的事件触发与规则执行包，正式主线围绕 `TriggerRunner<TCtx>`、`TriggerPlan<TArgs>`、`PlannedTrigger<TArgs, TCtx>`、`ExecCtx<TCtx>`、`ActionRegistry`、`FunctionRegistry` 和验证体系展开。包内不假设 Buff、子弹、AOE 等业务概念；这些概念应作为项目层动作、条件、上下文或调度驱动接入。

Triggering 与 Pipeline 的关系：Pipeline 负责流程编排，Triggering 负责流程中事件响应与规则执行。两者互补，不互相替代。

## 二、正式主线

1. **只用触发**：只需类型化通知时用 `EventBus`；需要条件和稳定顺序时，用 `TriggerRunner` 注册手写 `ITrigger`。无需 JSON、时钟或调度推进。
2. **即时数据规则**：用 `TriggerPlan`、注册表及验证表达「事件 → 条件 → 动作」。配置可由代码构造，不强制加载文件；`Cooldown` 等带时间的触发资格另需宿主提供时间语义，但不是未来任务。
3. **时间扩展**：只有声明延迟、周期或持续任务时，才选用对应调度入口。宿主决定何时推进和清理任务。

```text
TriggerRunner<TCtx>
├── Register / RegisterPlan       → 注册手写触发器或数据化计划
├── Dispatch / EventBus.Publish   → 发布事件并触发规则
└── Phase → Priority → Order      → 稳定排序与执行顺序

TriggerPlan<TArgs>
├── PredicateExprPlan             → 数据化条件表达式
└── ActionCallPlan[]              → 数据化动作调用

ExecCtx<TCtx>
├── Context                       → 项目上下文
├── FunctionRegistry              → 条件函数扩展点
├── ActionRegistry                → 动作扩展点
├── BlackboardResolver            → 黑板数据解析
├── NumericDomains                → 数值域解析
└── ExecutionControl              → StopPropagation / Cancel
```

## 三、扩展方式

- 条件扩展：通过 `FunctionRegistry` 注册确定性或非确定性函数，再由 `PredicateExprPlan` 引用。
- 动作扩展：通过 `ActionRegistry` 注册强类型动作，再由 `ActionCallPlan` 引用。
- 上下文扩展：通过自定义 `TCtx`、`ITriggerContextSource<TCtx>` 或 `ITriggerDispatcherContext` 提供项目服务。
- 调度扩展：按任务语义选择下表的专项入口，不能互相替代。
- 校验扩展：通过 `ITriggerValidator<TCtx>` 或独立验证器在运行前发现配置错误。

### 配置驱动 Action

> 2026-11-29 按源码核对执行注册与具名参数模块；未运行宿主或示例，不扩大[正式 API 范围](FormalApiBoundary.md#首发稳定入口)。

1. **先注册执行委托。** 将 `ActionId` 和匹配计划的委托签名注册到宿主交给 Runner 的 `ActionRegistry`，再由 `ActionCallPlan` 引用。同一 ID 可以有不同委托类型；绑定缺槽时同时检查事件载荷、`TCtx` 和参数个数。注册时的确定性标记是调用方承诺，不是对实现的自动证明。
2. **单独验证配置。** Schema 不是执行委托。项目需要具名参数准入时，可登记 `ActionSchemaRegistry` 并由项目校验器 `TryGet` 后调用 `TryValidateArgs`；这不是 JSON 加载或计划注册的隐式行为。Schema 按 ID 存在静态表中，同 ID 再注册会替换前项，不随单个 World 释放。不要依赖它隔离各 World 的同名但不同义参数。
3. **需要强类型具名解析时显式接线。** 若现有宿主使用 `NamedArgsPlanActionModuleBase<TArgs, TCtx, TModule>`，把它注册到目标 `ActionRegistry` 后会同时登记具名委托和 Schema。具名输入优先走 `ITriggerActionParseContextAwareSchema`，其次走 `ITriggerArgsAwareActionSchema`；若只实现普通 `IActionSchema<TArgs, TCtx>`，回落路径会尝试把原始字典转成 `TArgs`，并不调用普通 Schema 的 `ParseArgs`。该转换失败会在模块处理器内记录异常；排查时先确认实际走到了哪个解析入口。

`AutoPlanAction` 是另一条显式模块入口：宿主调用 `IPlanActionModule.Register`，内置路径委托给实例的 `ParseFrom` 和 `Execute`；默认 `TryValidateArgs` 不拒绝输入。它不提供自动发现或启动验证。新项目优先使用上面的显式委托注册；需要组合现有模块时再选相应辅助入口。

## 四、调度边界

即时接入不创建动作管理器或调用 `Tick` / `Update`。使用非即时扁平动作时，宿主显式注入并推进自己持有的管理器。缺少管理器会明确失败，不会转成即时执行；见[正式入口与错误边界](FormalApiBoundary.md#专项宿主入口)。

| 层级 | 定位 | 推荐状态 |
| --- | --- | --- |
| `IFlatActionScheduler` | 扁平 `TriggerPlan` 的延迟、周期、连续动作；宿主自实现，或选装 `com.abilitykit.triggering.actionscheduling` | 可选专项，核心只依赖登记接口 |
| `ITriggerExecutionScheduler` | 执行树的时间节点向宿主登记子树，可复用包内 `TriggerExecutionScheduler` | 可选专项 |
| `Runtime.Schedule` | 早期通用调度与适配层 | 已移除，仅作历史定位 |
| `Runtime.Scheduler` | 已删除的旧入口 | 仅作历史定位，不是现存调度层 |

独立业务定时由宿主负责，可在定时任务到期时发布即时事件。Buff 等持续行为仍由宿主的领域系统管理；旧独立调度的退役与替代范围见[正式入口边界](FormalApiBoundary.md#旧独立业务调度已移除)。

## 五、最小接入示例

从 Package Manager 导入 **Triggering Mainline**，运行 `FormalTriggeringMainlineExample.RunOnce()` 验证即时规则，或单独运行 `RunNestedDispatchOnce()` 查看嵌套派发和退订。两者都不加载 JSON、不装配调度、不推进时间。排队事件的 `Flush` 另见 **Triggering Queued Events**（事件刷新不是时间调度）。详见[样例盘点](SampleInventory.md)。

## 六、稳定性约束

- 数据化计划进入运行前应显式校验结构与引用。UGC 等不受信内容的权限、准入与运行预算由宿主或包外扩展负责，见[通用校验与宿主扩展](FormalApiBoundary.md#通用校验与宿主扩展)。
- `ExecPolicy.RequireDeterministic` 检查计划绑定使用的注册标记；宿主负责可重演的时间、输入和随机流，见[确定性边界](FormalApiBoundary.md#确定性边界)。
- Runtime 包不应新增 Buff、Projectile、AOE 等项目词汇；这些应下沉到 Demo、Samples 或业务包。
- 遗留目录保留是为了兼容现有 GUID 和旧项目引用，不代表正式主线入口。

## 七、分发与作用域

> 2026-11-27 局部核校：`TriggerRunner` 的注册快照、通知异常和 `TriggerPlanActionInvoker` 的动作作用域。这里不定义宿主定时或业务补偿策略。

**排序与注册。** `Register` 返回单条注册的 `IDisposable`。同一类型化事件内先按 `phase` 升序，再按 `priority` 降序，同值按注册先后。运行器进入派发时捕获有序候选，不是在总线 `Publish` 时冻结规则。回调新增的规则不进入本次快照，嵌套派发可见更新后的注册；已注销且尚未进入的条目会被跳过，已经进入的条目不因此半途停止。这些是串行重入契约，不是跨线程安全承诺。

**释放责任。** 由注册方保存句柄，在所属作用域结束时 `Dispose`。句柄先放弃持有权，再移除条目和通知注销，重复释放同一注册无效；注销通知返回时若该槽仍无条目，才解除总线订阅。因此注销回调补注册同一事件时不会误退订。退订不取消已经进入的动作，也不替宿主清理另行登记的调度任务。

| 回调或执行点 | 失败边界 |
| --- | --- |
| `OnRegistered` / `OnUnregistered` / `OnEventDispatched` | 捕获并记录回调异常，不回滚注册、注销或派发结果 |
| `ITriggerTracer`、短路和动作失败诊断 | 对应通知有局部异常隔离，诊断失败不改短路判定或把成功重分类为动作失败 |
| `OnEventDispatching`、普通评估前后、动作前后及对应 Cue | 并非统一隔离；抛错可提前中止 Runner 派发，`OnEventDispatched` 不是 `finally` 通知。Trace 已进入后会尝试结束 |
| `ITrigger.Evaluate` / `ITrigger.Execute` | 评估抛错上报并停止当前 Runner 循环；动作抛错上报，不计入执行数，未触发硬停止且后续通知未抛错时继续派发。直接执行计划不会获得 Runner 的这层异常处理 |

`ITriggerObserver.OnEvaluate` 在条件执行前先收到 `passed: false`，成功求值后再收到真实结果，不能把第一次 `false` 计作条件拒绝。计划动作作用域是另一接口：`ITriggerActionExecutionScopeObserver.EnterActionExecution` 抛错时不会调用动作或 `ExitActionExecution`，已取得的局部资源应由 Enter 自行清理。Enter 正常返回后，Exit 在 `finally` 中调用，`succeeded` 只在动作及其行为 Cue 正常结束后为 `true`；Exit 抛错可能覆盖原异常。观察者应在自身边界记录错误并完成清理，不依赖 Runner 回滚已发生的副作用。

源码入口：[派发](../Runtime/Runner/TriggerRunner.Dispatch.cs)、[事件槽](../Runtime/Runner/TriggerRunner.Subscriptions.cs)、[通知](../Runtime/Runner/TriggerRunner.Notifications.cs)、[动作作用域](../Runtime/Plans/Execution/TriggerPlanActionInvoker.cs)。同源 .NET 单步 192 项通过；Enter/Exit 双失败边界按源码核对，未验证 Unity 或完整业务触发链。
