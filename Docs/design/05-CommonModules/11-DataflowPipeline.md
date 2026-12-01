# 5.11 Dataflow：同步处理链与领域状态传递

> 文档类型：Canonical 设计
> 事实基线：2026-11-27，核校顶层执行快照、阶段完成边界和实例所有权；Damage 仅核对状态传递接口，未重新验收。

## 1. 能力与职责

Dataflow 只规定一次同步调用中如何顺序调用处理器、传播输入和汇总结果。它不提供阶段间静态类型转换、执行调度、事务回滚或领域校验。选择哪些阶段、怎样持有 Context、何时发布新管线和怎样处理部分副作用，是消费者与宿主的责任。

| 源码入口 | 职责 |
| --- | --- |
| [DataflowPipeline](../../../Unity/Packages/com.abilitykit.dataflow/Runtime/Core/Pipeline/DataflowPipeline.cs) | 按快照推进顶层处理器，区分成功、中断和异常 |
| [DataflowResult](../../../Unity/Packages/com.abilitykit.dataflow/Runtime/Core/Pipeline/DataflowResult.cs) | 保存最后一次顶层返回值、完成数和失败身份，不复制输出对象 |
| [DataflowContext](../../../Unity/Packages/com.abilitykit.dataflow/Runtime/Core/Context/DataflowContext.cs) | 提供调用级中断、Source 和按 `(name, type)` 寻址的槽位；不托管领域值的生命周期 |
| [Damage 处理器](../../../Unity/Packages/com.abilitykit.combat.damage/Runtime/Damage/Processor/DamageProcessors.cs) | 消费通用处理链，通过具体 Context 维护跨阶段的 `DamageResult` |

## 2. 执行快照与所有权

`Execute` 先处理 null Context 和预先中断，再取顶层处理器引用数组。回调内串行增删处理器不会改变当前调用的遍历顺序，但会改变之后取快照的调用；同线程嵌套 `Execute` 也取自己的快照，能看到已经提交到列表的变更，不复用外层快照。失败索引属于当前快照，不应用后来变更过的列表反查。

`Build` / `Clone` 复制可修改的列表结构，不复制 Processor 实例或闭包；执行快照同样只保留引用。隔离配置无需深克隆，但跨调用的可变状态须由创建方隔离，不能靠结构拷贝取得。建议宿主先构建新管线，再在自己管理的边界切换引用，而不是与 `Execute` 并发修改原列表。冻结列表是调用约束，不是 Runtime 提供的冻结 API。每次调用独占 Context，输入、输出和槽位载荷是否共享由宿主决定。

## 3. 阶段完成与领域交接

阶段的 `Process` 整体返回才提交该阶段的 `Output` 和计数，即使它返回前设置了 `Abort`，最后一阶段也一样。若 `Process` 抛出，即便先设置过 `Abort`，结果为 Failure，保留前一完整阶段的返回值；Context 的标记和其他副作用不撤销。组合处理器是一个顶层阶段，内部抛错不会把已完成子阶段的返回值提升为顶层部分输出。保留返回值不是保存历史对象状态：失败阶段若修改过该对象，引用仍指向被修改后的对象。

同一条管线的阶段共享 `TInput` / `TOutput`，只有返回值运行时匹配 `TInput` 才回灌。Damage 使用 `DamageRequest → DamageResult`，各阶段仍收到原 Request，而从 `DamageCalculationContext.Result` 取得本次结果，通过 `OnAfterProcess` 回写给下一阶段。传普通 Context 不会被通用管线识别为误配，Damage 处理器会走新建结果的分支，也没有领域结果可供回写，不能指望得到正确的阶段累积。伤害规则与装配见[伤害计算设计](../08-GameplayModules/06-DamageCalculation.md)；通用符号、结果表与示例见[包内使用指南](../../../Unity/Packages/com.abilitykit.dataflow/Documentation~/Usage.md)。

## 4. 验证边界

- 本轮同源 .NET `core-stability` 单步 `Dataflow pipeline tests`：21 项通过。断言覆盖兼容回灌、预先/末阶段中断、部分输出、`Name` 读取失败、快照与下一次执行、浅复制、组合和槽位契约。
- 嵌套调用的快照、先中断后抛错、组合失败后的顶层部分输出、普通 Context 误配按源码核对，未新增专项用例。
- 历史 Damage 5 项测试与 Samples 采用见[完成计划的 Batch AE](../11-DocumentationCompletionPlan.md#5-当前优化矩阵与优先级)及伤害专题；本轮未运行 Damage、完整门禁、Unity、生产场景或性能验证。
