# Motion Pipeline 与约束求解

> **文档类型**：Canonical 设计（Motion 组合与约束求解内核）
> **事实基线**：2026-11-27（部分核校：来源生命周期、约束求解与局部恢复）
> **文档版本**：v3.3
> **证据范围**：当前包 Runtime 源码与直属 .NET `72/72`；Unity、MOBA 和双同步链未复跑
> **不覆盖**：完整角色控制器、物理世界、网络权威、完整回滚与项目资源生命周期

本文维护 `com.abilitykit.combat.motion` 与世界宿主、碰撞后端和恢复所有者之间的设计边界。具体接入和完整调用示例见[包内使用指南](../../../Unity/Packages/com.abilitykit.combat.motion/Document/Usage.md)；MOBA 如何把 Motion 接入 PlanAction、Trigger 和临时实体生命周期，见领域示例专题。

## 1. 能力定位

Motion 包把“谁想移动”与“最终允许移动多少”拆成两个阶段：

- `IMotionSource` 产生本 tick 的期望位移。
- `MotionPipeline` 选择、抑制并合成多个 source。
- `IMotionSolver` 把期望位移解析为可应用位移。
- `MotionState` 保存位置、速度、朝向和累计时间。
- `IMotionEventSink` 接收命中、到达和过期事件。

它不负责：

- 创建或销毁领域实体。
- 解释技能配置、Buff 或 TriggerPlan。
- 自动同步 Unity Transform、ECS 组件或网络快照。
- 提供确定性的物理世界实现。
- 保存包含 pipeline 成员身份、solver、事件接收者和外部资源的完整世界快照；Policy 规则可独立捕获为纯值。

因此 Motion 是纯 C# 的移动组合内核，领域层仍需负责 source 创建、tick 调度、状态同步、事件转译和资源释放。

| 层级 | 职责 |
|------|------|
| Motion 框架 | Source 组合、组内竞争与 suppression、Solver 协议、事件、固定步长辅助和局部快照 |
| 项目应用层 | 角色控制器、碰撞世界、技能/Buff 到 Source 的映射、状态同步、完整回滚、归因和资源生命周期 |
| MOBA 示例 | Dash/Jump/Pull PlanAction、MotionComponent、Continuous 绑定和临时实体接线 |

框架输出的是可应用位移和求解结果，不拥有 Transform、ECS 实体或网络权威。项目可以整体替换控制器和碰撞后端，而不改变公共 Source/Solver 契约。

## 2. 源码与验证入口

| 内容 | 路径 |
|------|------|
| Unity Runtime | `Unity/Packages/com.abilitykit.combat.motion/Runtime/MotionSystem` |
| .NET 镜像工程 | `src/AbilityKit.Combat.Motion/AbilityKit.Combat.Motion.csproj` |
| Unity Editor 测试 | `Unity/Packages/com.abilitykit.combat.motion/Tests/Editor/MotionSystemTests.cs` |
| .NET 契约测试 | `src/AbilityKit.Combat.Motion.Tests` |
| Package Samples | `Unity/Packages/com.abilitykit.combat.motion/Samples~/MotionExamples` |
| MOBA 初始化 | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Systems/Motion/MobaMotionInitSystem.cs` |
| MOBA 领域集成 | [领域 Continuous 运行时与临时实体生命周期](../09-ImplementationExamples/MOBA/16-DomainContinuousRuntimeAndTemporaryEntityLifecycle.md) |

Unity asmdef 依赖 Core 和 Collision Abstractions。`.NET` 工程链接 Unity package Runtime 源码，以 `net10.0` 编译，适合无 Unity 引擎宿主的逻辑验证。

## 3. 核心对象与数据所有权

```mermaid
flowchart LR
    Domain[Domain Runtime] --> Sources[IMotionSource List]
    Domain --> State[MotionState]
    Sources --> Pipeline[MotionPipeline]
    Policy[MotionPipelinePolicy] --> Pipeline
    Pipeline --> Desired[MotionOutput.DesiredDelta]
    Desired --> Solver[IMotionSolver]
    Constraints[ConstraintsProvider] --> Solver
    World[IMotionCollisionWorld] --> Solver
    Solver --> Applied[MotionSolveResult]
    Applied --> State
    Applied --> Events[IMotionEventSink]
```

### 3.1 Source 契约

`IMotionSource` 暴露：

- `GroupId`：所属移动组。
- `Stacking`：叠加或竞争方式。
- `Priority`：组内竞争优先级。
- `IsActive`：是否仍参与 pipeline。
- `Tick`：向 `outDesiredDelta` 写入本 tick 位移。
- `Cancel`：由 source 自己定义取消后的状态。

包内主要实现：

| Source | 用途 | 默认完成事件 | 快照 |
|--------|------|--------------|------|
| `LocomotionMotionSource` | 世界或局部输入移动 | 不会自然完成 | 输入、速度、空间、优先级 |
| `TrajectoryMotionSource` | 按时间采样冲刺或跳跃 | Arrive | 时间、active、组与优先级 |
| `FixedDeltaMotionSource` | 持续推力、击退、拉拽 | Expired | 剩余时间、每秒位移、组与优先级 |
| `PathFollowerMotionSource` | 路点跟随 | Arrive | 旧快照不含路径；`PathFollowerState` 含完整路径及运行值 |
| `ScaledMotionSource` | 包装并缩放内部 source | 随 inner 的活动状态；无显式事件类型时走 Pipeline 的 Arrive 默认值 | 只保存包装层参数 |

Pipeline 只管理成员引用。移除、清空、Reset 或 Dispose 都不调用 source 的 `Cancel`，也不归还 source；绑定和退场必须由同一个生命周期所有者协调。

### 3.2 State、Output 与 SolveResult

每次 tick 的输入输出角色不同：

- `MotionState` 是跨 tick 状态，由领域组件持有。
- `MotionOutput` 是本 tick 合成和求解结果，tick 开始时会 `Clear()`。
- `MotionSolveResult` 是 solver 返回的 applied delta 和 hit。

Pipeline 在 solver 返回后：

1. 写入 `output.AppliedDelta`。
2. 用 `AppliedDelta / dt` 计算 `output.NewVelocity`，非正 dt 时为零。
3. 把当前 `state.Forward` 写入 `output.NewForward`。
4. 将 applied delta 累加到 `state.Position`。
5. 更新 `state.Velocity`。
6. 将 dt 直接累加到 `state.Time`。

Pipeline 不会自动校验负 dt。领域调度器应在调用前保证 dt 合法且固定步长策略一致。

## 4. Pipeline Tick 的真实顺序

```mermaid
flowchart TD
    Start[Tick begins] --> Clear[Clear MotionOutput and scratch collections]
    Clear --> Cleanup[Remove null and pre-inactive sources]
    Cleanup --> Select[Select best non-additive source per group]
    Select --> Suppress[Build suppressed groups from winning override sources]
    Suppress --> Compose[Tick eligible sources and compose desired delta]
    Compose --> Finish[Notify source that became inactive during this tick]
    Finish --> CollisionPolicy[Select dominant collision policy]
    CollisionPolicy --> Solve[Solver resolves desired delta]
    Solve --> Commit[Write output and MotionState]
    Commit --> Hit[Emit hit event after state commit]
```

### 4.1 清理

Tick 首先倒序移除 null 和已经 inactive 的 source。这个清理路径不会发 Arrive 或 Expired 事件。因此：

- 在进入 tick 前调用 `source.Cancel()`，随后由 pipeline 清理时不会产生完成事件。
- 业务主动移除 source 也不会产生完成事件。
- 完成事件只针对“本次 source.Tick 前 active，执行后变 inactive”的 source。

### 4.2 组内选择

`MotionStacking.Additive` source 不参与组内 winner 选择，只要未被 suppression 就会执行。

其余 stacking 值使用相同的组内选择机制：每组只保留最高 `Priority` 的 source。`ExclusiveHighestPriority` 与 `OverrideLowerPriority` 的组内差异不在选择阶段，而在后者还可以触发跨组 suppression。

`AddSource` 拒绝 `null`，追加后按优先级降序排序，不激活、不去重；宿主应防止重复注册同一实例。底层 `List.Sort` 的相等项顺序不应被当作确定性契约。帧同步或回放场景应保证同组竞争 source 的优先级唯一，或在上层建立稳定优先级编码。

### 4.3 跨组 suppression

只有赢得本组竞争且 stacking 为 `OverrideLowerPriority` 的 source 能依据 `MotionPipelinePolicy` 压制其他组。

默认 policy 定义：

- Ability 压制 Locomotion。
- Control 压制 Locomotion、Ability 和 Path。
- PassiveDisplacement 未被默认压制，可继续 additive 合成。

Policy 不是 pipeline 构造时自动安装的默认值。`Policy == null` 表示不做跨组 suppression。调用方若需要默认矩阵，必须显式设置 `MotionPipelinePolicy.CreateDefault()`。

suppression 按 group 生效，不比较 suppressor 与被压制 source 的优先级。一个低数值优先级但赢得本组的 override source，仍可压制 policy 指定的其他组。

碰撞策略的“主导 source”选择不复用任意自定义 group 顺序，而是硬编码按 `Control`、`Ability`、`Path`、`Locomotion`、`PassiveDisplacement` 依次查找。自定义 group 即使实现 `IMotionCollisionPolicySource` 并参与位移合成，也不会成为 `DominantCollisionPolicy` 的来源。项目若引入新 group，必须接受这一边界，或先扩展公共优先级协议并补顺序测试。

主导碰撞策略在来源推进之后选择：检查未受压制的组及其符合叠加规则的成员。仍活动的来源使用常态策略；本 Tick 完成且仍在名单中的来源可以通过 `IMotionCompletionCollisionPolicySource` 为本次求解提供完成策略。

### 4.4 Source 合成

Pipeline 倒序遍历排序后的 source：

- 跳过 inactive source。
- 跳过被 suppression 的 group。
- 非 additive source 只执行本组 winner。
- source 通过 `ref Vec3` 累加或改写 desired delta。

公共接口没有强制 source 只能做加法，也没有隔离 source 对 `MotionState` 的修改。包内 source 会更新朝向等状态；自定义 source 必须避免依赖未定义的同优先级执行顺序。

## 5. Solver 与约束

### 5.1 无 solver 路径

`Solver` 为 null 时回退 `NoMotionSolver.Instance`，直接把 desired delta 作为 applied delta。需要碰撞或活动范围约束时，调用方必须安装 `ConfigurableMotionSolver`。

### 5.2 ConfigurableMotionSolver 顺序

```mermaid
flowchart TD
    Resolve[Resolve MotionConstraints] --> Leash[Apply leash if enabled]
    Leash --> Override[Prefer dominant source collision settings]
    Override --> Collision{Collision enabled and world exists?}
    Collision -->|no| Accept[Accept post-leash delta]
    Collision -->|yes| Select[Select collision world if requested]
    Select --> Pass{Allow pass-through?}
    Pass -->|no| Sweep[Sweep and optional slide]
    Pass -->|yes| EndOverlap[Check candidate end overlap]
    Sweep --> EndOverlap
    EndOverlap --> Result[Apply end overlap policy]
```

Leash 在碰撞之前应用，判定范围只看 XZ 平面；`ClampToRadius` 的正常夹取保留 Y 分量。主导来源的碰撞配置整体覆盖 Provider 的碰撞配置，不覆盖 leash。碰撞禁用或没有 world 时直接接受 leash 处理后的位移；`AllowPassThrough` 只跳过行进 sweep，仍检查终点重叠。

非零 `SelectionKey` 在有 world 且启用碰撞时要求 `IMotionCollisionWorldSelector` 返回对应 world；无法选择则抛异常，不静默改用默认 world。直接调用 `Resolve` 使用显式传入的碰撞配置，不调用 Provider，不应用 leash，也不写回 `MotionState` 或发送管线事件。

Collision world 的职责包括：

- `Sweep`：计算沿途命中和候选 applied delta。
- `Overlap`：检查候选终点是否仍重叠。
- `TryProjectToFree` / `TryProjectToFreeDirectional`：由碰撞后端尝试按对应策略修正重叠终点。

### 5.3 结束重叠策略

当前实现的准确语义：

| 策略 | 当前结果 |
|------|----------|
| `AllowInside` | 接受 candidate delta |
| `ProjectToNearestFree` | 投影成功则使用投影位置；失败则返回零位移且丢弃 hit |
| `ProjectAlongDirection` | 用起点与候选终点尝试方向投影；成功则使用投影位置，失败则返回零位移且丢弃 hit |
| `ClampToLastValid` | 直接接受 candidate delta |
| `Reject` | 返回零位移且丢弃 hit |

`ClampToLastValid` 不保存“上一次有效位置”，也不做额外夹取；即使候选终点重叠，也和 `AllowInside` 一样返回候选位移与原 hit。两种投影均由 world 报告是否成功，solver 不再复查投影结果。

`Skin` 字段当前没有被 `ConfigurableMotionSolver` 传给 collision world 或参与计算。若项目依赖 skin，需要在 collision world 的 radius 解释中自行约定，或先补实现与测试。

### 5.4 异常边界

`ConstraintsProvider` 的取值失败有显式回退：

- provider 抛异常时调用 `IMotionSolverDiagnostics.OnConstraintsProviderException`。
- 如果诊断正常返回，solver 回退到 `MotionConstraints.Disabled`，停用 Provider 所给的 leash 和默认碰撞配置。
- 主导 source 仍可覆盖默认碰撞配置，所以不保证本 Tick 全量通过；诊断回调自身抛错会中断求解。

以下调用没有统一 try/catch：

- `IMotionSource.Tick`。
- `IMotionCollisionWorld` 的 Sweep、Overlap、Project。
- 自定义 `IMotionSolver.Solve`。
- `IMotionEventSink` 回调。
- diagnostics 回调自身。

这些扩展点异常会向 pipeline 调用者传播，并可能发生在部分 source 已推进内部时间、但 MotionState 尚未提交或已提交之后。生产接入应保证扩展点不抛异常，或在领域边界提供故障隔离和状态恢复。

失败点对应的提交位置并不相同：

| 失败点 | 已可能提交 | 尚未提交或不再执行 |
|--------|------------|--------------------|
| 某个 `source.Tick` | 更早 source 的内部时间与其对 `MotionState` 的直接修改；当前 source 也可能部分修改 | Solver、位置/速度提交、命中事件 |
| 完成事件 | 完成 source 已变 inactive，desired delta 已累积 | Solver 与本 tick 位移提交；下帧 inactive source 会被静默移除，不重发完成事件 |
| Collision world / Solver | 所有已执行 source 的进度和 source 对 state 的直接修改 | AppliedDelta、Position、Velocity、state.Time |
| Hit 事件 | Output、Position、Velocity、state.Time 已提交 | 仅调用方后续逻辑；Pipeline 不回滚 |
| Diagnostics | 取决于诊断触发位置；可能已完成碰撞查询或重叠决策 | 后续求解或返回，且原始故障可能被诊断异常覆盖 |

因此 Pipeline Tick 不是原子状态转换。若战斗要求异常后重试或回滚，宿主必须在 Tick 前保存 `MotionState` 和每个权威 source 的进度，并把碰撞命中、完成事件和领域触发设计成可去重的延迟提交；只恢复 `MotionState` 仍不足以撤销 source 时间、命中伤害或事件副作用。

## 6. 完成与命中事件

`IMotionEventSink` 的当前签名只携带 mover ID 和 MotionState；完成事件不携带 source 实例：

```csharp
void OnHit(int id, in MotionState state, in MotionHit hit);
void OnArrive(int id, in MotionState state);
void OnExpired(int id, in MotionState state);
```

事件时序：

- Arrive/Expired 在对应 source 的 Tick 后、solver 前触发，此时 state 可能已被 source 修改朝向，但位置尚未应用本 Tick 的求解位移。自定义来源未声明完成事件类型时默认 Arrive。
- Hit 在 solver 结果写入 state 后触发，回调看到的是提交后的状态。
- 完成 source 不会在同一 tick 立即从列表删除；下一 tick 的清理阶段才移除。
- Pipeline 不会自动释放完成 source。

事件回调中不要重入 Tick、归池或修改成员名单。宿主可以记录通知，在 Tick 退出后的安全点执行解绑、状态更新和释放。

同一实体并发多个 source 完成时，完成事件没有 source identity，业务无法仅凭回调区分是哪一个 source。需要精确归因时，应在领域层跟踪 source/runtime token，或通过独立领域事件包装，而不是依赖公共 sink。

## 7. 快照与确定性边界

`IMotionSnapshotSource` 只定义单个 source 的导入导出。`MotionSourceSnapshot` 是固定字段容器，不带 source 类型标识、schema version 或外部资源内容。

| 恢复对象 | 当前入口与边界 |
|----------|----------------|
| 来源的旧进度值 | `ExportSnapshot` / `ImportSnapshot`。轨迹、路点、inner source 和 FixedDelta 的常态/完成碰撞配置不在对应旧快照里。宿主先重建或核对兼容配置，再检查导入返回值；不能把返回 `true` 当作类型、枚举与配置身份已校验。 |
| 完整路径跟随值 | `PathFollowerState` 含整条路径、推进与仲裁参数、游标和活动态；捕获和恢复复制数组，不重新寻路、变更名单或发事件。 |
| 抑制矩阵 | `MotionPipelinePolicyState` 是完整规则值；验证后静默替换规则，不恢复 Policy 对象身份或共享关系。 |
| 运行时来源引用次序 | `CaptureSourceOrder` 返回独立数组，元素仍是活动或尚未清理的运行时对象引用，不是可持久化身份。`ValidateSourceOrder` / `RestoreSourceOrder` 只接受现有成员引用的完整无重复排列，不校验优先级顺序，也不调整成员资格。 |
| 运行时来源名单 | `RestoreSourceMembership` 接收完整目标列表，预检非空条目、引用唯一和优先级非递增后静默替换；不重新排序、不激活、不取消、不归池。宿主负责核验领域身份、所有权以及被移出来源的后续处理。 |

恢复所有者应在 Tick 外建立稳定身份与版本映射，预检目标成员、来源值和运行依赖，协调姿态、`MotionState`、Policy、Solver、Events 与碰撞/导航数据的恢复或重绑。各局部入口不是联合事务；整组恢复失败后的补偿仍由宿主负责。帧同步的检查点与重演、状态同步的权威状态重建分别遵循各自契约，不能用局部 Motion 数据互相替代，见[帧同步与状态同步预测回滚](../07-NetworkSynchronization/03.2-FrameStatePredictionRollback.md)。

同组同优先级排序、浮点数学、collision world 查询顺序和外部约束数据都会影响确定性。帧同步采用前需固定 dt、唯一优先级、轨迹配置和碰撞世界实现，并用 replay/hash 证明结果一致。

## 8. 对象池与生命周期

Motion 有两种 pipeline 所有权模式，不能混用。

### 8.1 直接拥有

```csharp
var pipeline = new MotionPipeline();
try
{
    pipeline.Tick(id, ref state, dt, ref output);
}
finally
{
    pipeline.Dispose();
}
```

构造函数会从内部池租用 source list、dictionary 和 int list。`Dispose` 归还这些集合，并使 pipeline 永久不可用；后续 Add、Remove、Clear、Reset 或 Tick 会抛 `ObjectDisposedException`。

### 8.2 对象池拥有

```csharp
var pipeline = MotionPipelinePool.Rent();
try
{
    pipeline.Policy = MotionPipelinePolicy.CreateDefault();
    pipeline.Tick(id, ref state, dt, ref output);
}
finally
{
    MotionPipelinePool.Release(pipeline);
}
```

`Release` 通过对象池调用 `Reset`，清空 source 引用、临时集合、solver、events 和 policy，然后保留内部集合供下次租用。不要在归还对象池前调用 `Dispose`，否则 Release 的 Reset 会因 disposed 状态抛异常。

无论哪种模式，都应先处理 source 所有权：

1. 清点宿主持有的全部 source（包括已被 Tick 自动移除的对象），在 Tick 外解除绑定。
2. 按所有权清理来源；只将租借的 source 归还对应对象池。
3. 再 Release 或 Dispose pipeline。

`MotionPipelinePool.Release(null)` 是空操作，但重复归还的保护取决于底层 pool；当前 pool 配置关闭 collection check，业务必须避免 double release。

## 9. 固定步长辅助器

`FixedStepRunner` 只累积 dt 并返回当前可执行的 step 数，不会自行调用 pipeline：

- 构造时非正 step 回退为 0.02 秒。
- `Accumulate(dt)` 对非正 dt 返回 0。
- 正 dt 先转换为 Q32.32 raw 并累加，再以整数除法一次计算全部可执行 step 数。
- `Accumulate(dt)` 在返回前已经从 accumulator 扣除 `count * step`，只保留不足一个 step 的余量。
- 当前类型没有 `MaxStepsPerTick`，不会限制单次返回的步数，也不会替项目执行丢帧或追帧策略。
- `ConsumeOneStep()` 只返回固定 step 的 float 表示，不再修改 accumulator。

上层应保存 `var count = runner.Accumulate(dt)`，循环 `count` 次，并把 `runner.ConsumeOneStep()` 作为每次 Tick 的步长。不能再额外把 `ConsumeOneStep` 理解为扣减动作。若需要单帧最大追步数、丢弃累计时间或降级保护，必须由宿主在调用前后显式实现；当前 helper 会把本次可执行步数全部交给调用方。

## 10. 生产接入建议

推荐的领域组件边界：

- 每个 mover 持有 `MotionPipeline`、`MotionState` 和 `MotionOutput`。
- 初始化时显式安装 solver、policy 和 event sink。
- 领域命令创建 source，并记录 source 到技能/Buff/runtime token 的关系。
- 固定系统阶段统一 tick，随后把 state 同步到 ECS 或快照输出。
- despawn 时先解绑成员，并按来源所有权清理，再释放 pipeline。

避免以下模式：

- 每个技能直接写实体位置，绕过统一 solver。
- 把 `Policy == null` 误认为默认 suppression 已启用。
- 依赖同优先级 source 的插入顺序。
- 在事件回调中把完成事件误认成已从 pipeline 删除。
- 把 source snapshot 当成完整 rollback snapshot。
- 对 pooled pipeline 调用 Dispose 后再 Release。

## 11. 测试现状与缺口

| 证据 | 2026-11-27 核校结果 |
|------|---------------------|
| E0 当前 Runtime | 核对注册和清理、事件提交点、碰撞配置覆盖和 world 选择、Provider 失败及完整名单恢复边界。这些源码结论不逐项等同于 suite 覆盖。 |
| E3 直属 .NET suite | `src/AbilityKit.Combat.Motion.Tests/AbilityKit.Combat.Motion.Tests.csproj`，Windows / .NET 10 / Debug，`72/72`。覆盖范围含基础叠加/碰撞 smoke、路径兼容、完整路径值及 Policy 恢复；结果在 `local/Logs/dotnet/20261127-200330-motion-docs/motion.trx`。 |
| 未复跑 | Unity Editor、D4 指南示例、MOBA 移动消费者、帧同步检查点和状态同步权威重建。包内示例和既有 MOBA 接入仍是 E1/E2 参考，不是当次集成验证。 |

若要扩大采用范围，优先在实际宿主验证：主导来源策略与 Provider 降级组合、项目碰撞后端的穿透和终点求解、通知异常后的补偿，以及来源重建和归池对有效身份的影响；分别验证两条同步链，不用局部重演代替世界级证据。

## 12. 采用结论

公共 Motion 已具备可复用的 source 合成、组策略、约束求解、池化和部分 source 快照能力，也有基础单测与 MOBA 实际接入。生产采用仍需由项目补齐确定性 collision world、完整回滚状态、事件归因、异常策略和生命周期验收。能力声明应限定为“移动组合与求解内核”，不能直接等同于完整角色控制器、物理系统或回滚移动方案。

证据分层为 E0 公共实现、E1 包内示例、E2 MOBA 实际消费者、E3 Unity/.NET 局部契约测试；当前没有完整控制器、外部碰撞世界、回滚恢复和长局性能的统一 E4/E5 证据。

---

*文档类型：Canonical 设计（Motion 组合与求解内核） | 事实基线：2026-11-27（部分核校） | 证据等级：E0 + 历史 E1/E2 + 局部 E3 | 文档版本：v3.3*
