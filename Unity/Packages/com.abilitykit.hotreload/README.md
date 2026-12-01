# AbilityKit HotReload

HotReload 为 Entitas 世界提供可选的系统热替换。运行时 API 位于 `AbilityKit.Ability.HotReload`。宿主选择 `IHotfixEntry`，在世界线程的安全点调用 `HotReloadRuntime.Apply`。候选未提交时不会切换执行目标，但不回滚外部副作用。宿主可在销毁世界前显式调用 `ReleaseWorld` 并检查结果；世界系统 TearDown 到达代理时也会触发释放。

- `Runtime/`：依赖 Entitas 协议，不引用 Unity 引擎，也不负责程序集装载。
- `Editor/`：只在 Unity Editor 的 Play Mode 启动时注册配置日志监听；它不装载程序集，也不参与系统替换。包装配仍声明该日志旁路使用的 Ability 与 Core 依赖。
- 版本与依赖见 [package.json](package.json)。从 [HotReload 使用指南](Documentation~/Usage.md) 开始接入，确认安全点、候选失败与世界关闭的处理方式。

不承诺程序集卸载、生产灰度、联机战斗中途切换或跨 world 的原子更新。

## 运行时源码入口

| 目录 | 职责 |
| --- | --- |
| [Contracts](Runtime/HotReload/Contracts/) | 宿主选定的入口与可选日志接口。 |
| [Lifecycle](Runtime/HotReload/Lifecycle/) | 按世界实例协调候选准备、代理切换及释放。 |
| [Services](Runtime/HotReload/Services/) | 热修复独立的服务覆盖与底层解析回退。 |
| [Reset](Runtime/HotReload/Reset/) | 进程级静态重置登记与快照执行。 |
