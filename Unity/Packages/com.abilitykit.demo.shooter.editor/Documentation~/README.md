# Shooter 编辑器本地验收

> 文档类型：使用指南
> 适用范围：Shooter Demo Editor，版本、Unity 和依赖以 [package.json](../package.json) 为准。
> 核校状态：部分核校；已对照窗口、批处理和本地矩阵调用，未实测窗口交互或独立安装。
> 事实基线：2026-11-27

## 最短路径

1. 安装本包及其依赖，等 Unity 完成编译。保持 Edit Mode，且不运行 Shooter 会话或等待远程启动。
2. 打开 `Tools/AbilityKit/示例/射击/射击示例工作台`，找到「验收规格」区，点击「运行完整验收矩阵」。无须切换场景、启动演示、登录或填写服务器信息。
3. 在窗口看通过或失败摘要，在 Console 查每个组合的结果与原因。**「运行 BasicCombat 基线」是另一项检查，不能代替矩阵。**

矩阵为目录中可运行的**同步模板 × 模拟网络预设**，包括可运行的实验模板，不含保留模板；不读取窗口当前选中的模式或服务器。它使用本地场景会话进行验证，不覆盖 Unity 画面、真实 Gateway、双端 Room、联机恢复或 Player 构建。

## 结果与排错

| 现象 | 先查什么 |
| --- | --- |
| 看不到菜单 | 确认已安装 Editor 包，而不只是 View Runtime；先排除 Unity 编译错误 |
| 按钮不可点 | 结束演示及待处理的远程操作，退出 Play Mode 并等状态切换完成 |
| 显示未通过 | 在 Console 找到 `Shooter acceptance matrix:` 及首个非 `Completed` 条目；记录模板对应的同步模型、承载器和原因，不靠切换窗口里的服务器重试 |

窗口和批处理共用 [`ShooterAcceptanceAutomation.RunCatalogMatrixOrThrow()`](../Editor/Windows/ShooterAcceptanceAutomation.cs)。直接返回结果的会话 API 属于 View Runtime；此 Editor 入口只有全部结果为 `Completed` 才通过，`Degraded` 也不算完成。批处理入口不依赖打开窗口。
