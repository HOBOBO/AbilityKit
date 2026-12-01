# 5.3 定时器框架：SystemTimer、DefaultScheduler 与任务状态机

> 本文从源码解释 AbilityKit 的时间与调度能力。当前实现不是传统的 `Delay/Loop/FrameDelay + ITimerHandle` 体系，而是分成轻量计时器、调度器、调度任务和世界时钟几层，各自服务不同场景。
>
> 文档类型：Canonical 设计 · 2026-11-27 部分核校：调度周期、回调与任务所有权，以及可选的 Host 装配；其他世界时钟与项目接线未重验。独立接入见 [Timer 使用指南](../../../Unity/Packages/com.abilitykit.timer/Documentation~/Usage.md)。

---

## 1. 能力定位

> **设计取舍**：统一调度入口，但不统一接管所有时钟。Timer 包提供宿主驱动的任务调度；需要世界级调度时，可显式安装 `TimerSchedulerModule`，在世界创建时装配 `IScheduler`，由 Host PostTick 推进。它不是框架默认安装的逻辑根，不要求既有消费者迁移。
>
> **时间基裁定（2026-08-17，已落地）**：与其他核心战斗包一致——**对外 float 无感、内部 Fixed64 定点**。三个任务（Delay/Periodic/Continuous）内部用 `Fixed64` raw 累加（经 `DeterministicMathBridge.ToFixed/ToSingle` 单次边界换算，非 dyadic 值向零截断），公开 API（`Tick(float)`/`ElapsedTime`/`Duration`）保持 float 不变。已接线 deterministic 依赖（asmdef/package.json/csproj 三件套）。

定时器框架解决的是“在 Tick 推进中按时间执行任务”的问题。

它适合：

- 延迟执行一次回调。
- 按固定周期重复执行回调。
- 每帧或每个逻辑 Tick 持续执行回调，直到外部完成或超时。
- 在非 Unity 环境中使用 `Stopwatch` 做轻量计时。
- 把世界时间推进和任务调度从具体玩法系统里拆出来。

它不负责：

- 网络帧同步的权威帧推进。帧同步应由 FrameSync/Host 驱动。
- 复杂技能生命周期编排。技能、Buff、持续行为应由 Triggering/Ability/Gameplay 模块表达。
- 多线程调度。`DefaultScheduler.Tick(deltaTime)` 是同步遍历任务列表。

责任边界如下：

| 层级 | 应负责 | 不应由该层统一规定 |
|------|--------|--------------------|
| Timer 包 | 计时、任务状态和同步 Tick 调度的最小机制 | 世界自动安装、技能语义、网络权威时间和业务失败补偿 |
| Host / World 接入 | scheduler 所有权、Tick 来源、暂停/销毁顺序和逻辑时间选择 | 默认把真实时间注入确定性战斗 |
| 项目应用层 | period/duration 校验、回调异常策略、任务句柄管理和业务终止协议 | 假设任务有稳定执行顺序或自动随世界运行 |
| 示例 | 说明 API 形态和典型回调 | 作为已验证的生产调度方案 |

因此 Timer 是可直接组装的底层时间工具，而不是开包即自动运行的应用套件。游戏可按自身确定性、暂停和生命周期要求接入，无需让框架固定战斗时间模型。

源码入口：

| 源码 | 作用 |
|------|------|
| `Unity/Packages/com.abilitykit.timer/Runtime/Core/Interfaces/ITimer.cs` | 轻量计时器接口，只暴露 `Elapsed` 和 `Reset()` |
| `Unity/Packages/com.abilitykit.timer/Runtime/Core/Timer/SystemTimer.cs` | 基于 `Stopwatch` 的系统计时器 |
| `Unity/Packages/com.abilitykit.timer/Runtime/Core/Interfaces/IScheduler.cs` | 调度器接口，负责创建和 Tick 调度任务 |
| `Unity/Packages/com.abilitykit.timer/Runtime/Core/Scheduler/DefaultScheduler.cs` | 默认调度器，内部持有 `TaskList` |
| `Unity/Packages/com.abilitykit.timer/Runtime/Core/Scheduler/TaskList.cs` | 内部数组任务列表，删除时用尾元素覆盖 |
| `Unity/Packages/com.abilitykit.timer/Runtime/Core/Interfaces/IScheduledTask.cs` | 调度任务契约，暴露状态、取消、更新、完成 |
| `Unity/Packages/com.abilitykit.timer/Runtime/Core/Interfaces/TaskState.cs` | 任务状态枚举 |
| `Unity/Packages/com.abilitykit.timer/Runtime/Core/Tasks/DelayTask.cs` | 延迟任务 |
| `Unity/Packages/com.abilitykit.timer/Runtime/Core/Tasks/PeriodicTask.cs` | 周期任务 |
| `Unity/Packages/com.abilitykit.timer/Runtime/Core/Tasks/ContinuousTask.cs` | 持续任务 |
| `Unity/Packages/com.abilitykit.world.di/Runtime/World/Services/IWorldClock.cs` | 世界时间服务接口，记录 `DeltaTime` 和累计 `Time` |
| `Unity/Packages/com.abilitykit.host/Runtime/Host/Framework/HostRuntime.cs` | Host Tick 入口，驱动世界 Tick |
| `src/AbilityKit.Timer/AbilityKit.Timer.csproj` | `.NET` 工程直接编译 package Runtime 源码，是无 Unity 构建入口 |

---

## 2. 四层时间模型

```mermaid
flowchart TB
    Driver["外部驱动\\nUnity Update / FixedStep / Server Loop"] --> Host["HostRuntime.Tick(deltaTime)"]
    Host --> Worlds["IWorldManager.Tick"]
    Worlds --> Clock["IWorldClock.Tick\\nDeltaTime + Time"]
    Worlds --> Systems["World/System Tick"]

    Driver --> Scheduler["DefaultScheduler.Tick(deltaTime)"]
    Scheduler --> Tasks["IScheduledTask.Update"]

    Utility["SystemTimer\\nStopwatch elapsed"] --> LocalMeasure["局部耗时测量"]
```

这几层不要混用：

| 层 | 解决的问题 | 典型使用 |
|----|------------|----------|
| `SystemTimer` | 测量真实经过时间 | 工具、非 Unity 环境、性能测量、超时判断 |
| `IWorldClock` | 世界内累计逻辑时间 | 系统读取当前世界时间和本帧 `DeltaTime` |
| `DefaultScheduler` | 在 Tick 中推进任务 | 延迟、周期、持续回调 |
| `HostRuntime.Tick` | 驱动世界运行 | Demo、Server、Unity Adapter 调用统一入口 |

---

## 3. ITimer 与 SystemTimer

源码中的 `ITimer` 非常小：

```csharp
public interface ITimer
{
    float Elapsed { get; }
    void Reset();
}
```

`SystemTimer` 使用 `System.Diagnostics.Stopwatch`：

```mermaid
flowchart LR
    Create["TimerUtility.CreateStarted"] --> New["new SystemTimer"]
    New --> Reset["Reset"]
    Reset --> Stopwatch["Stopwatch.Restart"]
    Stopwatch --> Elapsed["Elapsed seconds"]
    Elapsed --> Compare[">, <, >=, <= operators"]
```

适合的用法：

```csharp
var timer = TimerUtility.CreateStarted();

// some work

if (timer > 0.5f)
{
    // elapsed more than 0.5 seconds
}
```

`SystemTimer` 测量真实系统时间，不属于世界逻辑帧时间。帧同步、回放、确定性模拟不应依赖真实时间决定逻辑结果。

`SystemTimer` 虽然是 struct，但内部字段是引用类型 `Stopwatch`。首次 `Reset()` 会创建该对象；复制一个已启动的 `SystemTimer` 会让两个 struct 副本共享同一个 `Stopwatch`，任一副本再次 `Reset()` 都会影响另一副本观察到的时间。不要把它当作复制后相互独立的值计时器。

---

## 4. 世界时钟 IWorldClock

世界时钟只保存两个值：

```csharp
public interface IWorldClock
{
    float DeltaTime { get; }
    float Time { get; }
    void Tick(float deltaTime);
}
```

`WorldClock.Tick(deltaTime)` 的实现是：

```csharp
DeltaTime = deltaTime;
Time += deltaTime;
```

它的定位是“世界服务”，不是任务调度器：

```mermaid
sequenceDiagram
    participant Driver as Host/外部循环
    participant World as World
    participant Clock as WorldClock
    participant System as 逻辑系统

    Driver->>World: Tick(deltaTime)
    World->>Clock: Tick(deltaTime)
    Clock-->>World: DeltaTime/Time updated
    World->>System: Tick or Execute
    System->>Clock: read DeltaTime/Time
```

如果系统只需要知道“这一帧过了多久、当前世界时间是多少”，读取 `IWorldClock` 即可。如果系统需要“2 秒后执行一个回调、每 0.5 秒执行一次回调”，应使用 `IScheduler`。

---

## 5. IScheduler 的真实 API

源码中的调度器接口：

```csharp
public interface IScheduler
{
    string Name { get; set; }
    int Count { get; }

    IScheduledTask ScheduleDelay(Action callback, float delaySeconds);
    IScheduledTask SchedulePeriodic(Action callback, float periodSeconds, float durationSeconds = -1, int maxExecutions = -1);
    IScheduledTask ScheduleContinuous(Action<float> onTick, Action onComplete = null, float durationSeconds = -1);

    void CancelAll();
    void CancelByName(string name);
    void Tick(float deltaTime);
}
```

三类任务对应三种行为：

| API | 任务类型 | 行为 |
|-----|----------|------|
| `ScheduleDelay` | `DelayTask` | 累计时间达到 delay 后执行一次回调并完成 |
| `SchedulePeriodic` | `PeriodicTask` | 每累计一个 period 执行一次；正 `maxExecutions` 限制次数，正 `duration` 为总时长截止 |
| `ScheduleContinuous` | `ContinuousTask` | 每次 Tick 调用 `onTick(deltaTime)`，可由 duration 或外部 `Complete()` 结束 |

接口注释中的“Tick 返回值不分配”只说明 `Tick` 没有返回集合，并不等于调度体系整体零分配：每次 Schedule 都会创建任务对象，`TaskList` 超过当前容量时还会分配两倍容量的新数组并复制。接口也没有按名称查询或枚举任务的公开 API，不能把注释中的“任务检索能力”当作已实现契约。

---

## 6. DefaultScheduler.Tick 流程

`DefaultScheduler` 串行推进一个内部 `TaskList`（初始容量 16）。Tick 进入时拒绝同实例重入，再从起始尾索引向前扫描：

```mermaid
flowchart TB
    Start["DefaultScheduler.Tick(deltaTime)"] --> Loop["for i = Count - 1; i >= 0; i--"]
    Loop --> Task["task = _tasks[i]"]
    Task --> Update["task.Update(deltaTime)"]
    Update -->|抛错| Fail["取消并移除失败任务，原样抛出"]
    Update --> Done{IsCompleted or IsCanceled?}
    Done -->|是| Remove["_tasks.RemoveAt(i)"]
    Done -->|否| Next["i--"]
    Remove --> Next
    Next --> More{还有任务?}
    More -->|是| Loop
    More -->|否| End["结束"]
```

从后往前遍历加上 `TaskList.RemoveAt` 的尾元素覆盖删除，可以避免删除当前任务后还要整体搬移数组。

`TaskList.RemoveAt(index)` 的行为：

```mermaid
flowchart LR
    Remove["RemoveAt index"] --> Dec["_count--"]
    Dec --> Check{"index < _count?"}
    Check -->|是| Move["_items[index] = _items[_count]"]
    Check -->|否| Clear
    Move --> Clear["_items[_count] = null"]
```

回调可以添加、取消或完成任务，不能再次调用同一实例的 `Tick()`（抛出 `InvalidOperationException`），也不应直接 `Update()` 已纳入调度的任务。回调中新加入的任务即使被尾部交换到当前位置，也不会在当前 Tick 推进。跨任务没有稳定的到期或注册顺序，不应把列表顺序用作玩法排序。

---

## 7. 任务状态机

`IScheduledTask` 暴露状态、取消、完成和更新：

```mermaid
stateDiagram-v2
    [*] --> Running: task added
    Running --> Running: Update(deltaTime)
    Running --> Completed: Complete or internal condition
    Running --> Canceled: RequestCancel(reason)
    Completed --> Removed: scheduler Tick observes state
    Canceled --> Removed: scheduler Tick observes state
```

`TaskState` 定义了 `Pending`、`Running`、`Completed`、`Canceled`、`TimedOut`。当前三个内置任务只产生 `Running`、`Completed`、`Canceled`；`Pending` 和 `TimedOut` 是枚举预留值，没有内置状态路径。状态不是队列成员资格，也不是回调已执行的凭据：零延迟任务注册后可立即报告 `Completed`，回调仍要等首次推进。取消和外部完成只是写标记，通常要到调度器遍历检查才移除。

`ScheduledTaskBase` 保存公共字段：

| 字段/属性 | 说明 |
|-----------|------|
| `Name` | 用于 `CancelByName` 的任务名 |
| `StartTime` | 起始时间戳，由外部设置，当前默认调度器不主动赋值 |
| `CancelReason` | 取消原因 |
| `_canceled` | 取消标记 |
| `_completed` | 完成标记 |

---

## 8. DelayTask

`DelayTask` 的行为很直接：累计 `_elapsed`，到达 `_delay` 后调用回调并完成。

```mermaid
flowchart TB
    Start["DelayTask.Update"] --> Guard{显式完成或已取消?}
    Guard -->|是| End["返回"]
    Guard -->|否| Add["_elapsed += deltaTime"]
    Add --> Due{"_elapsed >= _delay?"}
    Due -->|否| End
    Due -->|是| Complete["_completed = true"]
    Complete --> Invoke["callback.Invoke"]
```

使用示例：

```csharp
var scheduler = new DefaultScheduler();

scheduler.ScheduleDelay(() =>
{
    // execute once after 2 seconds of scheduler Tick time
}, 2f);

scheduler.Tick(deltaTime);
```

---

## 9. PeriodicTask

`PeriodicTask` 负责固定间隔重复执行：

```mermaid
flowchart TB
    Start["PeriodicTask.Update"] --> Guard{IsCompleted or canceled?}
    Guard -->|是| End["返回"]
    Guard -->|否| Add["累计总耗时"]
    Add --> Loop{"下次触发时刻已到期?"}
    Loop -->|否| End
    Loop --> Count{达到 maxExecutions?}
    Count -->|是| End
    Count -->|否| Duration{超过 duration?}
    Duration -->|是| End
    Duration -->|否| Invoke["callback.Invoke"]
    Invoke --> Inc["_executionCount++"]
    Inc --> Stopped{回调内取消或显式完成?}
    Stopped -->|是| End
    Stopped -->|否| Advance["下次触发时刻加一个 period"]
    Advance --> Loop
```

关键细节：按 `_nextFireRaw <= _elapsedRaw` 补执行周期回调，正数截止值恰好等于触发时刻时也执行。如果某一帧 `deltaTime` 很大，可能在同一个 Tick 中执行多次周期回调。总耗时不因补触发而扣减。

该行为影响逻辑正确性：

- 好处：低帧率下不会永久丢失周期次数。
- 风险：单帧可能集中执行多次回调，回调应保持轻量，并注意玩法上是否允许补帧。
- 周期转换为非正的 `Fixed64` 秒数时，构造抛出 `ArgumentOutOfRangeException`（也包括截断为零的极小正周期）。

需要有限周期任务时用正 `durationSeconds`（总时长截止）或正 `maxExecutions`，两者可叠加。

---

## 10. ContinuousTask

持续任务每次更新都会调用 `onTick(deltaTime)`：

```mermaid
flowchart TB
    Start["ContinuousTask.Update"] --> Guard{IsCompleted or canceled?}
    Guard -->|是| End["返回"]
    Guard -->|否| Add["_elapsed += deltaTime"]
    Add --> Tick["onTick(deltaTime)"]
    Tick --> Duration{"未取消或完成，且达到正数截止?"}
    Duration -->|否| End
    Duration -->|是| Complete["_completed = true"]
    Complete --> CompleteCallback["onComplete.Invoke"]
```

持续任务适合：

- 逐帧更新一个过渡值。
- 在固定持续时间内执行某个采样或检查。
- 由外部调用 `Complete()` 主动结束。

`onTick` 接收完整步长，即使这一步跨过截止也不裁剪。`onComplete` 只在自然到期、且 `onTick` 未取消或显式完成任务时调用。`Complete()` 与取消都只写标记，不调用 `onComplete`；业务清理不能只放在完成回调中。

```csharp
var task = scheduler.ScheduleContinuous(
    onTick: dt => UpdateChanneling(dt),
    onComplete: () => FinishChanneling(),
    durationSeconds: 3f);

// 提前结束时，Complete() 本身不会调用 onComplete。
FinishChanneling();
task.Complete();
```

---

## 11. 取消与命名

调度器支持取消所有任务或按名称取消：

```csharp
var task = scheduler.ScheduleDelay(Explode, 1.5f);
task.Name = "Projectile:42:Explode";

scheduler.CancelByName("Projectile:42:Explode");
```

取消流程：

```mermaid
sequenceDiagram
    participant Caller as 调用方
    participant Scheduler as DefaultScheduler
    participant Task as IScheduledTask

    Caller->>Scheduler: CancelByName(name)
    Scheduler->>Scheduler: iterate tasks
    Scheduler->>Task: RequestCancel("Canceled by name: ...")
    Caller->>Scheduler: Tick(deltaTime)
    Scheduler->>Task: Update(deltaTime)
    Scheduler->>Task: IsCanceled?
    Scheduler->>Scheduler: RemoveAt(i)
```

`CancelByName` 只为任务写入取消标记。真正从 `TaskList` 移除发生在下一次或当前 Tick 遍历检查时。`CancelAll` 具有相同语义；两者都没有取消回调，也不会清空任务对象持有的委托。

---

## 12. 和 Host Tick 的关系

Host 层源码中 `HostRuntime.Tick(deltaTime)` 的职责是驱动世界：

```mermaid
sequenceDiagram
    participant Driver as 外部循环
    participant Host as HostRuntime
    participant Options as HostOptions Hooks
    participant Worlds as IWorldManager

    Driver->>Host: Tick(deltaTime)
    Host->>Options: PreTick.Invoke(deltaTime)
    Host->>Options: OnPreTick?.Invoke(deltaTime)
    Host->>Worlds: Tick(deltaTime)
    Host->>Options: PostTick.Invoke(deltaTime)
    Host->>Options: OnPostTick?.Invoke(deltaTime)
```

`DefaultScheduler` 是否在 Host Tick 内运行由宿主装配决定。有三种接法，按实例择一：

| 接入方式 | 说明 |
|----------|------|
| 显式安装 Host 扩展 | [`TimerSchedulerModule`](../../../Unity/Packages/com.abilitykit.host.extension/Runtime/Time/TimerSchedulerModule.cs) 在 `BeforeCreateWorld` 注册世界服务工厂，在 `PostTick` 用宿主传入的秒增量推进当前已绑定世界；不是从 `IWorldClock` 读值。卸载停止驱动并解除模块绑定，不等同于清空仍由世界容器或调用方持有的 scheduler。 |
| 世界服务持有 scheduler | 某个世界系统在自己的 Tick 中调用 `scheduler.Tick(clock.DeltaTime)` |
| 外部运行时持有 scheduler | Demo、工具或 Adapter 在外部循环里直接 Tick scheduler |

确定性要求高的逻辑应使用统一的逻辑 `deltaTime`，并由 Host/World 驱动。工具计时、加载等待、非确定性 UI 反馈可以使用 `SystemTimer`。

---

## 13. 参数、异常与分配边界

### 13.1 参数由调用方保证

当前构造和 Schedule 入口不校验 callback、delay、duration、maxExecutions 或 `Tick(deltaTime)`（period 除外，见下表）。实际边界包括：

| 输入 | 当前结果 |
|------|----------|
| null callback | 任务仍可推进并完成，只是不执行回调 |
| `delaySeconds <= 0` | 2026-08-17 起 `DelayTask.Update` 的守卫改为只检查“已触发完成/已取消”，零或负延迟任务会在首次 Update 触发一次 callback 后完成（此前 callback 会被吞掉） |
| 周期不能转换为正定点秒数 | 构造抛 `ArgumentOutOfRangeException` |
| 负 `deltaTime` | elapsed 会倒退，没有异常或诊断 |
| 非正 duration | 被解释为无限期，而不是立即完成 |
| 非正 maxExecutions | 被解释为无限次数 |

框架边界当前偏向低开销工具，而不是防御式公共 API。配置和外部输入必须在调用 scheduler 前验证。

### 13.2 回调异常直接传播

`DefaultScheduler` 在同一次 Tick 内取消并移除抛错任务（保留任务已有的取消原因），然后原样抛出异常。未访问的任务不推进，也没有累积待补的时间；已访问任务及回调副作用不回滚。调度器清除 Tick 重入标记，下一次可正常推进剩余队列，但失败任务不再重试。

状态写入时机不等于业务提交：Delay 和持续任务自然到期会先写完成标记再调用到期回调；周期次数只在回调返回后递增。直接调用任务 `Update()` 不经过调度器的异常清理。回调方如需独立容错或业务补偿，应定义自己的处理协议，不能用重放整个 Tick 或等待 `onComplete` 补发代替。

### 13.3 取消与调度器所有权

`RequestCancel()` 和 `CancelAll()` 只写标记，队列在本次或后续 Tick 访问相应任务时才会移除它。`DefaultScheduler` 没有 `Dispose` 或 `Clear`。关闭时先禁止再注册，可在外层边界用一次 `Tick(0f)` 清理已全部取消的队列，或解除对整个 scheduler 的持有。若调用方仍持有任务句柄，句柄仍保留委托，出队不等于所有引用已释放。

### 13.4 分配模型

scheduler 初始化时创建容量 16 的数组。Schedule 创建新的 class 任务；容量满时 `TaskList` 创建两倍容量数组并复制。Tick 的正常遍历和尾部覆盖删除不主动创建集合，但委托闭包、任务创建、扩容及业务回调仍可能产生 GC。高频玩法热路径应先做 profile，再决定复用回调、预留更大容量或引入池化，而不是依据接口注释声明零 GC。

---

## 14. 接入与成熟度证据

证据等级采用 E0–E5：E0 为源码可读，E1 为构建/静态检查，E2 为真实消费者，E3 为自动契约测试，E4 为真实运行验收，E5 为持续阻断门禁。下表只声明当前实际具备的等级。

| 证据面 | 当前事实 | 结论 |
|--------|----------|------|
| 包源码 | 有完整的 timer、scheduler 和三种任务实现 | 可作为基础工具审阅和接入 |
| Host/World 装配 | 有 `TimerSchedulerModule`，需显式安装；本次未发现默认装配或项目主链直接调用 | 源码和测试装配不等于生产验证 |
| Timer 契约 | 2026-11-27，`.NET` 的 `foundation-units` → `Timer scheduling tests`：62 项通过 | 覆盖到期、补触发、取消、回调中新注册及重入拒绝、失败任务移除 |
| Host 扩展契约 | 2026-11-27，`core-stability` → `Host extension timer scheduler tests`：扩展测试工程共 65 项通过 | 含 Timer 的世界注册、PostTick 推进与解绑；65 项不是计时器专项用例数 |
| 示例 | 包使用指南有手动步长接入片段 | 不等于 Unity 或项目验收 |

未验证：三类任务所有回调异常组合、扩容性能、Unity 导入与 Player、真实项目装配及同步模式下的恢复。本轮未执行完整 gate。

---

## 15. 边界判断

### 15.1 把 ITimer 当成调度器

`ITimer` 只有 `Elapsed` 和 `Reset()`，不创建任务。需要延迟、周期、持续回调时使用 `IScheduler`。

### 15.2 以为任务会自动随世界 Tick

`DefaultScheduler` 不会自己运行。必须有外部调用 `Tick(deltaTime)`。

### 15.3 在帧同步逻辑里使用真实时间

`SystemTimer` 基于 `Stopwatch`，不同机器和回放环境下真实时间不可作为权威逻辑输入。帧同步逻辑应使用框架传入的逻辑 delta 或帧号。

### 15.4 依赖任务执行顺序

`TaskList.RemoveAt` 会用尾元素覆盖删除位置，任务列表不是稳定顺序容器。玩法顺序应由系统设计或计划执行器表达。

### 15.5 忽略大 delta 和非法 period

`PeriodicTask` 会在一个 Tick 内补齐多个到期触发。调用方需约束步长和周期，不能依赖引擎替其设置单次补触发预算；周期换算后必须大于零。

### 15.6 把 Complete 当作完成事件

外部 `Complete()` 只是状态写入，不调用 `ContinuousTask.onComplete`。需要统一完成通知时，应在 scheduler 之上定义自己的终止协议。

---

## 16. 源码阅读路径

1. `ITimer.cs` 与 `SystemTimer.cs`：计时器只测量经过时间。
2. `IScheduler.cs`：调度器公开能力。
3. `DefaultScheduler.Tick` 与 `TaskList.RemoveAt`：任务更新和移除方式。
4. `ScheduledTaskBase` 与 `TaskState`：状态和取消语义。
5. `DelayTask`、`PeriodicTask`、`ContinuousTask`：不同任务行为。
6. `IWorldClock` 与 `HostRuntime.Tick`：世界时间如何被外部驱动。

---

## 17. 和其他文档的关系

- [事件系统](./01-EventSystem.md)：事件派发是同步通知；跨时间推进的逻辑应放到 scheduler 或世界系统中。
- [对象池](./02-ObjectPool.md)：当前任务对象由调度器直接创建；如果未来高频创建任务，可考虑接入池化。
- [Host 运行时](../03-LogicalWorldHostDesign/01-HostRuntime.md)：Host 是世界 Tick 的统一入口。
- [触发器系统](../08-GameplayModules/02-TriggeringSystem.md)：复杂玩法持续行为通常应由 Triggering/Ability 表达，scheduler 更适合作为底层时间工具。
- [帧同步机制](../07-NetworkSynchronization/01-FrameSync.md)：确定性推进应以帧同步模块的逻辑帧为准，而不是 `SystemTimer` 的真实时间。

---

文档类型：Canonical 设计 | 事实基线：2026-11-27 局部核校，范围见篇首 | 证据等级：E0 源码及 E3 .NET 单步契约，见第 14 节；不外推为真实项目 E2/E4 或完整持续门禁 E5

*文档版本：v3.4 | 最后更新：2026-11-27*
