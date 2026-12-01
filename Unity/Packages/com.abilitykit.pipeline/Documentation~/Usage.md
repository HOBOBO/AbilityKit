# Pipeline 使用契约与限制

> 文档类型：包使用契约
> 事实基线：2026-11-27；局部核校跨帧 Run 的阶段顺序、启动登记、回调和清理。随包样例未在本轮单独复跑。
> 2026-11-30 补充核对停止 Run 的三种入口，仅静态核对，未复跑测试。

从[包 README](../README.md)安装并导入 **Pipeline Usage** 样例。包提供一次能力运行的阶段编排，宿主持有 Run 并提供每步时间；阶段和领域动作不决定技能规则、逻辑时钟或持久化策略。

## 装配和推进

Unity 使用包自动初始化的 `Pipeline` 门面。跨宿主需要隔离注册表时，显式持有 `PipelineRuntime`，初始化后为 Pipeline 传入该 Runtime；省略时会沿用全局 `PipelineRegistry.Instance`。`.NET` 镜像的同名门面不含 Unity 场景加载钩子，只有该镜像提供静态 `Pipeline.Initialize()`。

以下完整方法使用导入样例的类型，按固定步长有界推进技能管线。预期重复效果执行三次并进入 `Completed`；实际宿主应每逻辑步调用一次 `Tick`：

```csharp
using System;
using AbilityKit.Pipeline;
using AbilityKit.Pipeline.Examples;

public static class PipelineQuickStart
{
    public static int Run()
    {
        var count = 0;
        var pipeline = AbilityPipelineUsageExample.BuildSkillPipeline((ctx, index) => count++);
        var context = new ExampleAbilityPipelineContext();
        var config = new DefaultAbilityPipelineConfig();
        var run = pipeline.Start(config, context);
        try
        {
            for (var step = 0; step < 100 && run.State == EAbilityPipelineState.Executing; step++)
                run.Tick(0.1f);
            if (run.State != EAbilityPipelineState.Completed || count != 3)
                throw new InvalidOperationException("Pipeline did not complete as expected.");
            return count;
        }
        finally
        {
            run.Release();
        }
    }
}
```

`State` 来自 `IPipelineRunControl`，执行中为 `Executing`，终态为 `Completed` 或 `Failed`；取消标志另见 `IsCancelled`。宿主负责步长来源、暂停和中断时机、领域结算及跨帧状态捕获。

## 运行与阶段状态

- `AddPhase` / `InsertPhase` 修改定义列表；`RemovePhase` 只移除第一个匹配 ID，各阶段 ID 不由这些 API 检查唯一性。`Start` / `AttachRun` 按定义顺序组装并 `Reset` 每个运行阶段，创建独立列表。组装完成后修改定义列表不会改当前 Run 的列表。
- 含可变执行状态的阶段要支持重叠运行，应通过 `IAbilityPipelinePhaseInstanceFactory<TCtx>` 为每个 Run 创建独立实例。无工厂时 `Reset` 的就是原对象，新的 Run 可能重置旧 Run 在用的阶段。不要在运行中重置或并发修改定义。
- 跨帧 Run 的阶段开始、完成都先调用对应 ID 的扩展点，再调用业务事件和 trace。`AddExtensionPoint` 的 `order` 当前不参与排序，按添加顺序分发。扩展点列表与业务事件由定义持有，未随 Run 快照；应在启动前装配，运行中不要改动。
- `ShouldExecute` 返回 `false` 时跳过阶段，不触发该阶段开始或完成通知。`Tick` 先检查取消，再检查暂停，然后检查 Context 中断；因此取消在暂停时也能于下一次 Tick 生效。当前跨帧阶段恢复推进后，后续同步阶段可在同一 Tick 内依次完成。

## 启动与终态清理

| 路径 | 当前契约 |
| --- | --- |
| `Start` / `AttachRun` | 先装配阶段，再执行启动回调或附着初始化，然后捕获当前 Registry 并登记。启动回调可以改变这次 Run 的 Registry；登记后 `SetRegistry` 不改变其注销归属 |
| 启动失败 | 归还框架阶段列表；若已进入登记及诊断步骤，则尽力从捕获的 Registry 注销。不调用 `ReleaseContext`，阶段工厂、初始化或回调产生的副作用由各自持有者清理 |
| 正常完成或失败 | 先写 Run 与 Context 终态并通知，再尝试 `ReleaseContext`、注销和归还列表。`ReleaseContext` 抛错不会跳过后两步；进入清理后，Registry 抛错也不阻止列表归还 |
| `Release()` | 仅丢弃仍在执行的 Run：改 Run 状态、注销并归还列表。不设置 Context 终态、不通知阶段中断、不调用普通完成/失败事件或 `ReleaseContext`。已经终止的 Run 不受影响 |

阶段的 `HandleError` 如再次抛错，原异常与处理器异常会一起报告。`PipelineDebugHooks` 隔离单个诊断订阅者的异常，但业务事件和 `IPipelineTraceRecorder` 不具备同样保障。终态通知抛错可跳过清理，且异常未必传出 `Tick`；不能用终态上的 `Release()` 补救，也不能用终态判断资源已归还。将业务回调和观测器的异常隔离在各自边界内，并由资源持有者记录、核查清理结果。

### 停止 Run

| 入口 | 何时生效、由谁收尾 |
| --- | --- |
| `Cancel()` | 只置 `IsCancelled`；执行中的 Run 在下一次 `Tick`（先于暂停判断）进入失败收尾，不调用活动阶段的中断钩子。宿主不能提交取消后就停止推进并丢失 Run 引用。 |
| `Interrupt()` | 对执行中的 Run 同步通知活动的可中断阶段，设置 Context 的中断标志并走失败收尾。不依赖下一次 `Tick`；阶段和通知抛错可能打断该路径。 |
| `Release()` | 丢弃执行中的 Run 并回收框架登记与阶段列表；不会通知业务中断，也不代替宿主释放业务资源。 |

外层对象停止推进、结束或注销，不会自动收尾其持有的 Run。由 Run 的所有者选择停止路径，并按上节的异常边界确认清理结果。

## 所有权、恢复与时间

管线实例、Run、Context、阶段实例和业务资源是不同所有者。确认 `ReleaseContext`、实例工厂和宿主注册表的责任后再交付运行。`SharedData` 是实时兼容字典，不是可校验快照；不要放入订阅、委托或服务引用并假定能恢复。

恢复业务字段需由调用方提供 `PipelineExecutionProgress` 捕获、校验和写回。先校验全树，再应用恢复；写回回调失败没有事务回滚。写回应直接设置已捕获状态，不要重放阶段进入动作。

阶段推进以宿主传入 `Tick(deltaTime)` 为准。样例中的 `AAbilityPipelineContext.ElapsedTime` 读取 `TimeProvider.Instance.RealtimeSinceStartup`，不代表系统自动采用逻辑帧时钟；参与确定性模拟时，应使用宿主权威时间并在恢复时一并处理。

## 源码与证据

- [样例入口](../Samples~/PipelineUsage/AbilityPipelineUsageExample.cs)：阶段组合和上下文归属。
- [Run 生命周期源码](../Runtime/Core/Pipeline/AbilityPipeline.Run.cs)和[阶段实例装配](../Runtime/Core/Pipeline/AbilityPipelinePhaseRuntime.cs)：核对注销、阶段列表归还及回调边界。

2026-11-27 的 `core-stability` Pipeline 单步 44 项通过，覆盖启动失败、Registry 归属、Active 阶段故障、取消/中断与正常终态清理等局部契约。扩展点排序与通知绕过清理的边界按源码核对，未新增专项测试；未运行 Unity Editor、Player、完整门禁或业务技能链。
