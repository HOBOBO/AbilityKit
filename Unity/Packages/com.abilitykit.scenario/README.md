# AbilityKit Scenario

本包定义玩法中立的战斗测试场景数据（IR），让编辑器、无头程序等载体交换同一份场景描述。它不创建世界、不执行动作，也不求值项目断言。

## 源码入口

| 目录 | 职责 |
| --- | --- |
| [Model](Runtime/Model/) | 场景、执行策略、世界布置、时间线、命令和观察声明。 |
| [Validation](Runtime/Validation/) | 校验场景结构和执行时间边界，汇总可检测的错误。 |
| [Serialization](Runtime/Serialization/) | 供编辑器和无头载体交换可信场景 JSON。 |

## 接入与限制

包版本、最低 Unity 版本和 Newtonsoft.Json 依赖见 [package.json](package.json)。运行时不依赖 Unity 引擎。

1. 构造 `TestScenario`，或用 `ScenarioCodec` 从可信来源读取。读取不会自动运行结构校验；现有 JSON 保留多态类型元数据，不要交给它处理不可信输入。
2. 调用 `TestScenarioValidator.Validate` 检查结构，或用 `ThrowIfInvalid` 一次报告全部诊断。角色、障碍、时间线、命令、准备动作和网络观察列表可以为空，但列表本身及其中的条目不得为 `null`；条目诊断使用原始下标。世界参数允许空字典，但字典本身不得为 `null`。准备动作、网络观察和世界参数的内容仍由载体解释。
3. 调用 `ResolveExecution` 取得策略：显式 `Execution` 优先，缺失时才使用旧的 `TickRate`、`TimeoutMs` 字段和默认结束条件。载体负责应用策略、解释配置引用、动作和断言。

提供角色位置或朝向时，各分量必须为有限值；障碍位置与尺寸同样如此，尺寸还须各轴非负。校验不归一化朝向，不限制坐标范围，也不解释障碍形状。

读取 JSON 时，省略的字段沿用模型默认值；显式 `null` 不再替换为默认值，因此 `"actors": null` 会被结构校验拒绝，而省略 `actors` 或使用 `"actors": []` 都合法。可选的 `"execution": null` 仍使用旧字段回退。写入 JSON 时仍省略空值属性；如需导出有效场景，请先校验对象再写入。
