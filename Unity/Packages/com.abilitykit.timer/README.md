# AbilityKit Timer (com.abilitykit.timer)

Timer 提供真实经过时间测量，以及由宿主按秒增量串行推进的延时、周期和持续任务。运行时不引用 Unity 引擎；Unity 版本及直接依赖以 [package.json](package.json) 为准。

## 接入

在已可解析本包与直接依赖的项目中，引用 `AbilityKit.Timer`。测量耗时使用 `TimerUtility.CreateStarted()`；需要执行任务时，创建 `DefaultScheduler`、注册任务，并由同一个宿主在每个逻辑步调用 `Tick(deltaTime)`。注册任务本身不会执行回调。

从 [Timer 使用指南](Documentation~/Usage.md) 开始：用两个手动步长验证首次回调，查看周期补触发、状态查询、取消与异常排查。宿主负责停止驱动并释放调度器及仍持有的任务引用；Timer 不会自行装配世界服务，也不提供快照或回滚。
