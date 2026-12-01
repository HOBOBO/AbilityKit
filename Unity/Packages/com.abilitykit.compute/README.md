# AbilityKit 计算

`AbilityKit.Compute` 定义可移植的批量计算内核、后端链、验证、回退和观测契约。
它不安装全局后端，也不替代业务包的托管实现语义。

## 定位与环境

本包运行时采用纯 C#，不引用 Unity 引擎程序集，也无直接 UPM 依赖。包版本及最低 Unity 版本以 [`package.json`](package.json) 为准。可选的 Unity Jobs 后端由独立包 `com.abilitykit.compute.unityjobs` 提供，核心计算包不依赖它。

## 源码入口

| 目录 | 职责 |
| --- | --- |
| [`Runtime/Contracts/`](Runtime/Contracts/) | `IComputeKernel`、`IComputeBackend`、`IComputeResultValidator` 定义单元素计算、批量执行及验收契约。 |
| [`Runtime/Execution/`](Runtime/Execution/) | `ComputeBackendChain` 按顺序探测、执行和回退；选项和结果描述整个请求。 |
| [`Runtime/Diagnostics/`](Runtime/Diagnostics/) | 单次尝试状态、失败原因和逐次观察接口。 |
| [`Runtime/Backends/`](Runtime/Backends/) | 托管顺序与并行实现，由应用显式装配。 |

## 使用约束

- 将选定的后端按优先级传给 `ComputeBackendChain`；需要托管兜底时，将 `ManagedSequentialComputeBackend` 显式放在末尾。后端不可用、拒绝或在探测 / 执行时抛出异常，都会继续尝试下一项；空链不会隐式添加后端。
- 后端链在构造时读取并校验后端标识，在执行时使用已登记的值。尝试结果的标识与登记不一致时，按登记标识报告故障并继续回退；可用性仍按请求探测。
- 为可能产生业务无效值的输出提供验证器。配置后每个报告成功的后端都须通过验证，包括托管兜底；验证拒绝或抛出异常均记为 `InvalidOutput`。未配置验证器时不会自动检查业务值。
- 输入和输出缓冲区由调用方持有。失败或拒绝不会回滚写入；仅当 `ComputeExecutionResult.Succeeded` 为真时，才消费前 `count` 项。内核不得依赖元素执行顺序或修改共享状态。
- 观察器同步接收验证后的尝试状态，不参与决策；回调抛出异常不会改变回退顺序或最终结果。空链的 `compute.none` 仅为结果中的诊断标识，不算一次尝试。
