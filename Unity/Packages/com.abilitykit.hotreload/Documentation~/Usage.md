# HotReload 使用指南

> 文档类型：包使用指南 · 适用范围：`com.abilitykit.hotreload` 0.1.0。2026-11-27 对照 Runtime 核校接入、替换失败与释放；未验 Unity Editor/Player。

## 接入与预期结果

1. 依赖版本见 [package.json](../package.json)。宿主持有已初始化的 Entitas `IEntitasWorld` 实例，并选定实现 [`IHotfixEntry`](../Runtime/HotReload/Contracts/IHotfixEntry.cs) 的入口。包不扫描 DLL，也不创建世界。
2. `Install` 将系统加到传入的候选 `Entitas.Systems`。不要直接改世界主系统表。若需要覆盖服务，传入的 `IWorldResolver` 在这里是 overlay；按精确类型 `Set` / `Remove`，不要用 `null` 表示删除。覆盖实例及外部订阅由业务代码负责释放。
3. 在世界线程的帧边界，调用 `HotReloadRuntime.Apply(world, entry, out var error)`。成功后，下一次世界执行通过代理运行新系统，候选已经初始化，无需宿主再调用 `Initialize`。连续更新在同一世界上继续调用 `Apply`，不用先手动释放。

## 失败与收尾

| 现象 | 处理方式 |
| --- | --- |
| 报并发或重入转换正在执行 | 当前请求没有进入转换。不要在 `Install`、`Uninstall`、系统生命周期或重置回调中嵌套调用；由宿主安排到后续安全点。门禁不阻止世界 Tick |
| 报 `candidate setup` 失败 | 尚未调用候选 `Install`，也没有拆除已提交系统。若世界服务解析器不可用，先检查世界初始化和组装状态，再在安全点重试。已执行的静态重置不回滚，已登记的代理槽位保留 |
| 候选 Install 或 Initialize 失败 | 旧代理目标不变；Runtime 清候选覆盖并尝试系统 `TearDown`，**不会调用候选 Entry 的 `Uninstall`**。将外部副作用放在可补偿边界；需要参与清理的对象由系统或宿主显式持有，不只存在于 overlay |
| 旧 Uninstall 或 TearDown 失败 | 候选没有提交，但旧系统可能部分拆除；不要继续盲目 Tick 或重试，先暂停并核查是否需要重建世界 |
| `ReleaseWorld` 返回清理错误 | 代理已断开，已提交入口、系统和服务覆盖已清除；重试不会补清原对象。记录错误并处理业务资源。若错误是门禁拒绝，则尚未开始释放 |

关闭时先停止 Tick，调用 `HotReloadRuntime.ReleaseWorld(world, out var error)` 并处理结果，再销毁世界。世界系统 TearDown 到达代理时也会触发释放；自动路径不替代宿主的错误处理。`ReleaseWorld` 不卸载程序集，也不摘除主系统表中的空代理。同一个仍存活的世界在原主系统表上重新 `Apply` 时复用该槽位，不改变相对执行顺序。常规连续替换仍直接 `Apply`，不需要先释放。

通过 [`HotReloadStaticRegistry`](../Runtime/HotReload/Reset/HotReloadStaticRegistry.cs) 注册的重置回调是进程级的，Apply 会尝试重置整个快照。快照在锁内取得、在锁外执行；回调期间的登记变更不影响当前快照。用稳定 ID 注册，由注册者在卸载时注销；一次 Apply 失败不会回滚已经执行的重置。

## 验证范围

2026-11-30 `.NET` 的 `HotReload runtime contract tests` 单步 18 项通过，包含世界服务读取抛错或返回空时的候选准备失败及恢复后重试。证据仅覆盖 Runtime 局部契约，不覆盖 Unity 装载、程序集卸载、联机安全点或发布资格。包内编辑器配置日志监听器与 `Apply` 无关。
