# Flow 使用契约与限制

> 文档类型：包使用契约
> 核校状态：2026-11-25 对照运行时实现和样例；2026-11-27 局部复核运行收尾、对象所有权、唤醒及 HFSM 适配。历史验证不代表发布候选签核。

从[包 README](../README.md)导入 Flow Examples。Flow 负责组合和推进节点树；宿主持有 Session/Host，提供 Tick 节奏和外部事件路由。流程不是后台任务调度器。

## 启动和推进

Unity 使用 `FlowPools.RegisterDefaultConfig()` 注册默认池配置，再创建 `FlowSession`，订阅事件并调用 `Start(root)`。Start 会同步执行一次 `Step(0)`，使根节点立即进入并可订阅事件。之后宿主按逻辑步调用 `Step(deltaTime)`。正常完成或 `Stop()` 只结束当前运行，Session 仍可再次启动；不再使用时才释放。

`FlowWakeUp` 只属于取得它的那次运行。运行收尾时句柄失效，不再持有 Runner；之后即使同一 Runner 重新启动或归池后重新租借，旧句柄的 `Wake()` 也是无操作。有效的 `Wake()` 可能在调用线程同步推进节点树，不提供跨线程同步或调度保证；Unity 回调应在主线程唤醒。重复 Wake 会以 `Step(0)` 再推进，默认每次 Wake 最多 Pump 128 次；超过上限报告异常、将运行标为 Failed，并尝试中断根节点。

## Context 和资源

`FlowContext` 按类型存储值。`BeginScope()` 创建槽位作用域，须按后进先出顺序释放，不会对槽内对象调用 `Dispose()`。Runner 的根作用域承载 `FlowWakeUp` 与诊断对象；结束运行时一并释放该次运行内未关闭的子作用域，保留外层数据。旧的子作用域句柄此后失效，不会移除新运行的槽位。`FlowRunner.Dispose()` 还会清空整个 Context。

`UsingResourceNode<T>` 调用 create 并将值写入当前 Context 层。收尾时先清理仍活动的子节点，再移除资源槽并调用 dispose 委托；即使子节点清理抛错，也会尝试释放资源。dispose 抛错后不会再次释放同一个值。这不是跨节点事务，不会回滚委托已执行的副作用。

## 失败与收尾

提供器或 `FlowSession.Started` 抛错时，异常直接传给调用方，Runner 不启动此次运行。Runner 自身的启动通知抛错时，先以 `Failed` 收尾，再传播原异常；尚未进入的根节点不会收到 `Interrupt()`。`Enter()` / `Tick()` 异常会上报，Runner 尝试中断根节点，以 `Failed` 收尾。显式 `Stop()` 使用 `Interrupt()`，并在完成作用域清理和完成通知后传播中断阶段的异常。

终态通知抛错会上报，但不会阻断运行作用域清理；退出或中断时，诊断抛错也不会跳过该节点的清理。

`ParallelAllNode` 和 `RaceNode` 在进入途中失败时，只清理已经尝试进入的分支。退出或中断时按输入顺序尝试清理每个仍活动的分支，不因前一项抛错而跳过后续分支；`RaceNode` 仍先退出胜出分支，再中断其余分支。这两个组合节点和 `UsingResourceNode<T>` 在同一次收尾中遇到单个异常时保留原异常，多个异常时按清理顺序放进 `AggregateException`。这不改变 `FinallyNode` 的阶段调度，也不保证自定义节点内部的其他清理会继续执行。

`SequenceNode`、`IfNode`、`SwitchNode<TKey>`、`TimeoutNode` 和 `FinallyNode` 在调用子节点的 `Enter()` 前登记活动状态。若子节点的 `Enter()` 抛错，Runner 会尝试中断该子节点；若进入诊断先抛错、未调用子节点的 `Enter()`，则不清理该子节点。`Exit()` 或 `Interrupt()` 开始前会清除活动状态，收尾抛错后不会再调用同一子节点的清理回调。`FinallyNode` 的后续阶段仍只在主阶段返回终态且退出成功后启动，不因异常或主动取消而启动。

节点、诊断和通知回调不得重入同一流程的启动、停止、释放或归池；这也适用于 `FlowSession.Started` 和 `FlowHost` 的根节点提供器。重入释放以 `InvalidOperationException` 拒绝，不解绑回调，也不归还仍在执行的对象。Runner 回调中的 `Step()` / `Wake()` 不进行嵌套遍历；Runner 启动期间的请求由首次 `Step(0)` 承接，结束时丢弃。

节点可能因 Pump 在同一帧被多次以 `deltaTime = 0` 推进。时间节点应正确处理零步长；Enter/Exit/Interrupt 应保持幂等。Flow Runner 和 Context 没有并发保证。

[`AwaitCallbackNode`](../Runtime/Flow/Nodes/AwaitCallbackNode.cs) 每次进入都会重新订阅，订阅可以同步完成。当前订阅只接受首次完成结果；在退出或中断时，先让回调失效，再释放订阅资源。同一次运行内重复进入该节点，也不能用旧回调完成新订阅。完成委托必须在流程驱动线程调用，本节点不负责跨线程调度。

## 释放与归池

| 目的 | 操作 | 需要留意 |
| --- | --- | --- |
| 结束本次运行，下次复用 | `Stop()` | 结束当前根节点，清理本次作用域但保留外层 Context；中断抛错仍收尾，再传播异常。 |
| 不再使用自己构造的对象 | `Dispose()` | Runner 即使中断抛错也会清空 Context 并解除持有；Session/Host 先解绑对外回调，再释放内部租约，不派发释放导致的终态通知。 |
| 归还池化对象 | 调对应的 `FlowPools.ReleaseRunner`、`ReleaseSession` 或 `ReleaseHost` | 中断异常在归还后抛出，不要因此重试归还。直接归还 Runner 仍可触发其取消通知，不等同 Session/Host 释放。 |

宿主需要在 `Finished` 后释放时，回调里只登记请求，等外层 `Start()`、`Step()` 或 `Wake()` 返回再执行。重入归池被拒绝时**尚未释放**，与中断异常在归还后重新抛出不同。归还后不要继续使用原对象或缓存的 Context；旧 `FlowWakeUp` 不需要手工复位，也不会推进下一次运行。

## 兼容 HFSM 事件适配

用 [`StateMachineFlowRunner<...>`](../Runtime/Flow/StateMachineFlowRunner.cs) 时，传入 `FlowContext`、兼容 `StateMachine<...>` 和 `FlowEventQueue<TEvent>`。`Start()` 进入状态机；生产者将事件放入队列，由宿主调用 `Step(deltaTime)`，按出队顺序逐个 `Trigger`，之后执行一次 `OnLogic()`。该入口不运行流程树，也不驱动 `StateMachineRuntime<TOwner>`。

- **改步长但转移时间不变**：适配器不消费 `deltaTime`，`Step(0)` 也会派发事件并执行逻辑。兼容 `TransitionAfter` 默认基于 `Stopwatch`；若需要由宿主管时间，应配置兼容机自己的 `ITimer`，不是调整 Flow 步长。
- **回调可以入队，不能重入驱动**：同一适配器的 `Start()`、`Stop()`、`Step()`、`Dispose()` 由宿主串行调用。状态机回调重入这些入口会抛出 `InvalidOperationException`，即使同样的调用在回调之外是空操作。运行结束或抛错后解除该限制，但不会自动撤销回调副作用。
- **退出失败仍清空队列**：`Stop()` 和 `Dispose()` 先标记当前运行已停止，再调用 `OnExit()`。无论退出成功或抛错，都会丢弃积压事件（包括退出回调新入队的事件）；如有异常，原异常向外传播。适配器只清理队列，不回滚状态机或外部资源，也不会再次调用失败的退出回调。宿主应隔离故障，不要直接重启失败的状态机。

## 源码和验证范围

- [FlowRunner](../Runtime/Flow/FlowRunner.cs)、[FlowSession](../Runtime/Flow/FlowSession.cs)、[FlowContext](../Runtime/Flow/FlowContext.cs)：驱动、所有权和 Scope。
- [FlowPools](../Runtime/Flow/Pooling/FlowPools.cs)与 [UsingResourceNode](../Runtime/Flow/Blocks/UsingResourceNode.cs)：对象归还与业务资源清理是不同职责。
- [Flow Examples](../Samples~/FlowExamples/README.md)：Session、Wake、组合、Scope 和异常样例。

- .NET：2026-11-30 运行 `foundation-units` 的 `Flow engine tests` 单步，296 项通过。回调节点用例覆盖同一运行中重新订阅、停止后重启及同步重复完成。适配器用例覆盖出队顺序、正常停止和释放，以及 `OnExit()` 抛错时清空事件、保留原异常、不重复退出。
- Unity 2022.3.62f1：`instance2` 共享源码工程通过 Editor 批处理编译。另在干净工程只直接声明 Flow，从本地注册表安装候选归档；验证 Flow 与 HFSM Core 的程序集来源并执行 `StateMachineFlowRunner`，未解析完整 HFSM、Editor Platform、AI 或 Animation。
- 同一隔离工程仅额外引入 Unity Test Framework，Starter PlayMode 2 项通过，覆盖启动、完成后释放、取消、重启及旧唤醒句柄失效。未验证正式注册表安装、独立 Player 或跨线程派发。

Unity 记录来自此前核校，本批未重跑。
