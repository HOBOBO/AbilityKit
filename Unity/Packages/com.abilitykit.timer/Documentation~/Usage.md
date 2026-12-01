# Timer 使用指南

> 文档类型：包使用指南  
> 适用范围：`com.abilitykit.timer` 0.1.0 当前源码；2026-11-28 核校调度步长与任务契约。Unity 版本及直接依赖见 [package.json](../package.json)。

## 选择时间入口

| 需求 | 入口 | 谁推进时间 |
| --- | --- | --- |
| 测量真实经过时间 | `TimerUtility.CreateStarted()` / `SystemTimer` | `Stopwatch`。未启动的默认 `SystemTimer` 返回 `0`，`Reset()` 开始或重新计时。它不派发任务，不是战斗逻辑时钟。 |
| 按业务或逻辑时间执行任务 | `IScheduler` / `DefaultScheduler` | 宿主每步串行调用一次 `Tick(deltaTime)`，传入有限、非负且能转换为定点秒数的增量。仅安装包、创建实例或注册任务都不会推进。 |

使用 `AbilityKit.Timer` 命名空间。若宿主已经驱动同一个 scheduler，不要再从 gameplay 或 Unity `Update()` 额外 Tick。三个内置任务使用 `Fixed64` 累计秒数；这并不提供权威帧、快照或回滚。

## 首次接入

以下片段放在方法内，可用两个手动步长验证延时。实际接入时，由宿主保存 `scheduler` 并提供步长：

```csharp
var scheduler = new AbilityKit.Timer.DefaultScheduler();
var fired = 0;
var task = scheduler.ScheduleDelay(() => fired++, 0.5f);
scheduler.Tick(0.25f);
System.Diagnostics.Debug.Assert(fired == 0);
scheduler.Tick(0.25f);
System.Diagnostics.Debug.Assert(fired == 1 && scheduler.Count == 0);
```

| 任务 | 当前到期规则 |
| --- | --- |
| `ScheduleDelay(callback, delaySeconds)` | 到期最多执行一次。零或负延迟在首次非负增量推进时到期，不在注册时执行；`IsCompleted` 可能在回调之前即为 `true`。 |
| `SchedulePeriodic(callback, periodSeconds, durationSeconds, maxExecutions)` | 首次触发在一个周期后；大步长可在同一次 Tick 补多次，触发时刻等于正数截止值时仍执行。非正时长或次数不设对应上限；周期必须能转换为正的定点秒数。仅计算已到期的触发，不会因未来触发时刻超出定点范围而取消当前任务。 |
| `ScheduleContinuous(onTick, onComplete, durationSeconds)` | 每次有效推进把原始 `deltaTime` 交给 `onTick`，越过截止也不裁剪这次步长；正时长自然到期且未在回调中取消或完成才调用 `onComplete`。非正时长不设截止。 |

## 取消、回调与排错

- `RequestCancel(reason)`、按精确名称匹配的 `CancelByName(name)`、`CancelAll()` 和 `Complete()` 都只写状态，不立即出队，也不触发业务清理。`Count` 含未移除的任务；区分取消与完成时看 `State` 或 `IsCanceled`，不要只看 `IsCompleted`。
- 回调同步运行，可注册、取消或完成任务；新任务最早下一次 Tick 执行。周期任务在回调中取消或完成自己后停止本次补触发。不要依赖不同任务的执行顺序，不要从回调递归 Tick 同一调度器（会抛出 `InvalidOperationException`），也不要直接 `Update()` 已交给调度器的任务。
- `DefaultScheduler.Tick` 在访问队列前拒绝负值、非有限值和超出 `Fixed64` 表示范围的步长（当前上界为 `2^31` 秒，不含上界），即使队列为空也抛出 `ArgumentOutOfRangeException`。拒绝时不调用回调、不移除任务，也不改动计时进度。零步长仍有效；合法步长不保证任务的累计计时永不溢出。
- 若推进或回调抛错，调度器立即取消、移除失败任务并重新抛出原异常，保留已有取消原因；已执行的副作用不回退，未访问的任务不补记这次增量。不要原样重放整个 Tick 来补进度。
- 关闭时先禁止继续注册，再取消当前任务；可以在外层边界用一次受控的 `Tick(0f)` 移除已取消任务，或解除对整个 scheduler 的持有。若另外保留任务句柄，也要解除对句柄的持有：取消本身不清空委托引用。

## 源码与验证

- [SystemTimer](../Runtime/Core/Timer/SystemTimer.cs)、[DefaultScheduler](../Runtime/Core/Scheduler/DefaultScheduler.cs)、[IScheduledTask](../Runtime/Core/Interfaces/IScheduledTask.cs) 和[任务实现](../Runtime/Core/Tasks/)。
- 2026-11-30，`.NET` 的 `foundation-units` → `Timer scheduling tests` 单步 73 项通过，新增周期触发接近定点上界时的三项回归；`core-stability` → `Host extension timer scheduler tests` 单步 65 项通过。未覆盖 Unity 安装、Editor/Player 运行或同步与回滚端到端链路。
