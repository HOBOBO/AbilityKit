# 5.10 HotReload：Entitas 系统热替换

> 文档类型：Canonical 设计
> 事实基线：2026-11-27，核校 Runtime 的候选安装、世界绑定、服务覆盖和失败收尾。未重验项目的 Editor 装载链。

## 1. 能力与责任

HotReload 接受宿主已选定的 `IHotfixEntry`，替换某个 Entitas 世界内由代理执行的系统组。**宿主**选择程序集与 Entry、核对版本并确定不与 Tick 重叠的安全点；**Runtime**负责候选系统的安装、初始化和代理切换；**Entry/系统**负责业务资源补偿。包不提供程序集发现或卸载、数据迁移、灰度发布或联机战斗中途切换。

| 入口 | 所有权与作用 |
| --- | --- |
| [HotReloadRuntime](../../../Unity/Packages/com.abilitykit.hotreload/Runtime/HotReload/Lifecycle/HotReloadRuntime.cs) | 按 `IEntitasWorld` 实例在弱表中登记状态；同 `WorldId` 的不同实例不共享 Entry、代理或 overlay |
| [HotfixSystemProxy](../../../Unity/Packages/com.abilitykit.hotreload/Runtime/HotReload/Lifecycle/HotfixSystemProxy.cs) | 加入 `world.Systems`，转发 `Execute` / `Cleanup`；不转发 Initialize，TearDown 调用世界释放 |
| [HotfixServiceOverlay](../../../Unity/Packages/com.abilitykit.hotreload/Runtime/HotReload/Services/HotfixServiceOverlay.cs) | 每个候选单独创建，按精确 `Type` 查覆盖，未命中时回退世界服务；清空覆盖不释放资源，也不关闭旧 resolver 引用 |
| [HotReloadStaticRegistry](../../../Unity/Packages/com.abilitykit.hotreload/Runtime/HotReload/Reset/HotReloadStaticRegistry.cs) | 进程级显式重置回调；同 ID 覆盖，`ResetAll` 按快照尝试全部并聚合失败，释放世界不会自动注销回调 |

## 2. Apply 的提交点

```mermaid
flowchart LR
    A[宿主在安全点调用 Apply] --> B[全局门禁：并发或重入立即拒绝]
    B --> C[重置静态状态并确保代理已挂载]
    C --> D[候选 Install 和 Initialize]
    D --> E[旧 Entry Uninstall 和旧系统 TearDown]
    E --> F[清空旧覆盖并切换代理目标]
```

门禁跨世界共享，不排队，也不锁住 `Execute` / `Cleanup`；宿主仍需串行化 Tick、Apply 和 Release。`Install` 收到候选 `Entitas.Systems`，而 `Uninstall` 收到 `world.Systems` 和当前 overlay，不应假设两个参数指向同一个系统组。

| 失败阶段 | 当前实现与宿主边界 |
| --- | --- |
| 静态重置或代理准备 | 停止 Apply。静态回调此前已执行的副作用不撤回；代理可能早于首个候选成功而挂载 |
| 候选 Install / Initialize | 不切换代理；先清候选 overlay，再尝试候选 `TearDown`，不调用候选 Entry 的 `Uninstall`。因此未纳入系统清理的订阅或资源必须由 Entry/宿主补偿，不能依赖清理阶段再从候选 overlay 取得原覆盖 |
| 旧 Uninstall / TearDown | 不提交候选，并按同样方式尝试清理候选。代理仍指向旧组，但旧组可能已经部分拆除，不等于可用版本回滚；宿主应暂停推进并评估重建 |

当前结果是 `bool` 和诊断字符串；候选清理异常可与主异常一同记录，不是稳定的阶段枚举或可回滚事务。即使 Install 前失败，静态副作用也可能已发生；不要仅按 `false` 判断世界可继续 Tick。

## 3. 关闭与跨模块边界

`ReleaseWorld` 在取得门禁后先将代理目标设为空，再分别尝试旧 Entry `Uninstall` 和系统 `TearDown`，最后清覆盖并移除世界登记。清理本身报错时也会解绑，重复调用无法补偿；**门禁拒绝则不同**，此时没有开始清理。方法不从 `world.Systems` 移除旧代理；同一个存活世界显式释放后再 Apply 会再挂一个代理，不宜作为反复开关。需要继续热替换用 `Apply`；世界退出用 `ReleaseWorld`。

[EntitasWorld](../../../Unity/Packages/com.abilitykit.world.entitas/Runtime/World/Core/EntitasWorld.cs) 的系统 TearDown 到达代理时也会触发释放；代理将失败转换为异常，世界 Dispose 会记录系统 TearDown 异常。需要直接处理释放结果的宿主应在安全点显式释放。弱引用登记不等于自动释放业务资源，更不代表程序集卸载。

配置表重载是另一条链：[配置系统设计](04-ConfigurationSystem.md)管理表与版本；HotReload 包内的 `ConfigReloadDebugListener` 只在编辑器播放初始化时挂接日志监听，不加载 DLL，不调用 `Apply`。

## 4. 接入与证据

独立接入见 [HotReload 使用指南](../../../Unity/Packages/com.abilitykit.hotreload/Documentation~/Usage.md)。2026-11-27 `core-stability` 的 `HotReload runtime contract tests` 单步 13 项通过，覆盖实例隔离、成功提交、生命周期异常、重入拒绝和显式/自动释放。候选清理不调用 Entry `Uninstall`、释放后旧代理保留等细节由源码确认；未运行完整门禁、Unity、程序集卸载或真实宿主 Tick 竞争。

文档类型：Canonical 设计 | 事实基线：2026-11-27 Runtime 局部核校 | 证据等级：E0 源码、E3 .NET 局部契约；未新增 E4/E5

*文档版本：v1.0 | 最后更新：2026-11-27*
