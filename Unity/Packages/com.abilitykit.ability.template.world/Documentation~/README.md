# 受管战斗世界使用指南

> 文档类型：使用指南  
> 适用范围：`0.1.0-preview.1`；核校状态：部分核校（仓库 .NET 10、Unity 2022.3.62f1 Windows x64 IL2CPP；未覆盖发布安装）  
> 事实基线：2026-12-08

## 首次接入

在 Package Manager 中选择 **AbilityKit Battle Template World Adapter → Samples → Managed Battle Quickstart → Import**，在空场景对象上添加 `ManagedBattleQuickstartBehaviour`，进入 Play Mode。也可在 .NET 宿主中编译[同一份纯 C# 示例](../Samples~/ManagedBattleQuickstart/ManagedBattleQuickstart.cs)。

示例用同一份 `BattleWorldDefinition` 创建 `red` 和 `blue`，让各局筛选服务给出不同结果。第 1 步两局目标生命分别为 75 和 100；销毁 `red` 后，`blue` 继续推进到第 2 步；批量关闭后无存活世界。

## 接入契约

1. 用 `WorldTypeRegistry.RegisterBattleTemplate(worldType)` 登记类型，将 `RegistryWorldFactory` 交给 `WorldManager`。
2. 用 `BattleWorldSetup` 传入内容定义和可选开局回调，再为每局调用 `CreateOptions(id, worldType)`。可用返回选项的 `ServiceBuilder` 和 `Modules` 添加本局服务；不要跨局共享可变的 builder 或服务实例。
3. `WorldManager.Create()` 成功后才登记世界。将结果转换成 `ManagedBattleWorld`，通过 `Battle` 提交指令和读结果，通过 `Services` 读取本局服务。
4. 用 `Tick(FixedDeltaTime)` 推进一次。对局结束用 `WorldManager.Destroy(id)`，宿主关闭用 `DisposeAll()`；不要独立释放受管 `Battle` 或借用的服务解析器。

## 时钟与服务

- 适配器只接受等于 `FixedDeltaTime` 的 `deltaTime`，每次恰好调用一次 `BattleWorld.Step()`；不积累实际时间，也不自动补帧。需要把渲染或墙钟时间转换成固定步时，由宿主执行转换。若用管理器的统一 `Tick()`，该组世界应使用相同固定步长；不同步长的世界可以分组调度。
- 各世界独立构建根容器与一个世界范围的作用域，`Services` 可解析创建时的 `WorldId` 和 `BattleWorldDefinition`。配置在初始化时生效，模块通过 `WorldModulePlanner` 装配；容器不参与逐步战斗计算。
- `IBattleTargetFilter` 未注册时使用模板默认阵营规则；注册后在开局回调前解析一次。用 `Scoped`、`Singleton` 或显式的外部实例注册；构造失败不会静默回退。开局回调可装配单位和读取服务，不可调用战斗推进或释放。
- 每局正常销毁及初始化失败时，依次释放战斗、作用域和根容器。容器拥有已解析的受管服务，外部注册实例由调用方释放。不要在战斗或管理器回调内创建或销毁受管世界。帧推进失败后，沿用模板的失败语义，由宿主在安全边界销毁该局，而不是重试或回滚该步。

## 验证范围

2026-12-08，同一份双对局示例在 .NET 10 与隔离 Unity 工程中运行，三条输出逐行一致。Unity 从 Package Manager 导入样例并运行 Windows x64 IL2CPP Player，依赖使用预置的本地包。模板回归另覆盖非法步长和开局失败后的资源释放。本包不选择会话时钟，不包含协议、同步恢复或表现逻辑；未验证发布源安装、其他 Player 平台或网络会话。
