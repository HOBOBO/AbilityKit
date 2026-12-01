# Shooter 本地验收 API

> 文档类型：使用指南
> 适用范围：`com.abilitykit.demo.shooter.view.runtime` 中的本地验收子集，安装依赖见 [package.json](../package.json)。
> 核校状态：部分核校；限目录、矩阵结果及单会话的所有权，不覆盖联网与生产场景装配。
> 事实基线：2026-11-27

从 [`ShooterAcceptanceLab`](../Runtime/Client/Synchronization/ShooterAcceptanceLab.cs) 开始（命名空间 `AbilityKit.Demo.Shooter.View`）。程序化验收不需要 Editor 包、场景或 Gateway。

从 Starter 登录并连接真实 Gateway 是另一条路径，见[正式联机接入](Multiplayer.md)。

- **批量运行：** `RunCatalogMatrix()` 遍历 `ShooterAcceptanceCatalog.SyncModeMatrix.Rows` 中 `IsRunnable` 的模板，与 `NetworkEnvironments` 组合。每个组合独立创建、运行并释放会话。若将结果用作严格验收，检查 `AllCompleted`；拿到 `DemoHarnessBatchResult` 不等于通过，`Degraded`、`Unsupported` 和 `Failed` 均不算完成。
- **单次对照：** 通过 `ShooterAcceptanceLab.Create(...)` 创建已启动的 `ShooterAcceptanceSession`，调用方在结束时 `Dispose()`。`Run(...)` 会推进当前会话，并返回状态与指标；再次调用不是从初始状态重跑。需要独立复现时，创建新会话并保持配置、步长和种子一致。
- **模拟网络：** `ApplyNetwork(...)` 更新会话使用的模拟配置，并在有本地权威驱动时更新该驱动；不重建控制器，也不会修改真实 Gateway 或系统网络。可选的本地权威世界用于比较，不是服务器。

如果只想验证一组条件，先选择可运行模板和目录预设；如果拿到非完成结果，记录 `Reason`，不要把本地结果当作真实网络、同步恢复或画面验收。
