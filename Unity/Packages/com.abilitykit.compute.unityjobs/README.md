# AbilityKit 计算：Unity Jobs

此包为 Unity 提供可选的作业依赖跟踪和原生缓冲区。安装后不会替换业务包的默认实现，也不会注册通用计算后端。

## 定位与依赖

这是依赖 Unity Jobs 的平台适配包。直接依赖 `com.abilitykit.compute` 和 `com.unity.collections`，版本及最低 Unity 版本见 [`package.json`](package.json)。业务扩展负责具体作业、加速结果验证和托管回退。

## 源码入口

| 目录 | 职责 |
| --- | --- |
| [`Runtime/Planning/`](Runtime/Planning/) | 构建有向无环图，并跟踪每轮的依赖与完成句柄。 |
| [`Runtime/Buffers/`](Runtime/Buffers/) | 持有可复用的持久原生数组。 |
| [`Tests/Editor/`](Tests/Editor/) | 作业依赖、调度收尾及缓冲区生命周期的 EditMode 回归。 |

## 接入与约束

1. 用 `UnityJobPlanBuilder` 添加节点并构建计划。添加依赖、查询句柄和登记作业时均拒绝默认节点标识及其他计划的标识。标识的相等比较和哈希仍只看下标，不用于判断归属。
2. 调用 `BeginSchedule`，按依赖顺序为每个节点调用 `GetDependency`，在业务程序集中直接 `.Schedule(...)` 具体作业，并立即 `Record` 实际句柄。本包不提供通用调度桥接；使用 Burst 时，业务扩展保留具体作业类型和调用点供 Player AOT 生成。
3. 调用 `EndSchedule` 取得合并句柄，再用 `Complete` 完成本轮；空计划也跟踪传入的上游依赖。调度中途失败时，`Complete` 只能等待上游和已登记的作业，未登记句柄由调用方收尾。
4. `UnityComputeBuffer<T>` 返回借用的数组视图。调用方不单独释放视图；需要扩容或释放所有者时，先完成所有引用该数组的作业。成功扩容会使旧视图失效，不复制旧内容。容量倍增溢出不会释放旧数组。
