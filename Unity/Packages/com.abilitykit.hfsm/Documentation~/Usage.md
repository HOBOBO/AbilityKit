# HFSM 运行时使用契约

> 文档类型：包使用契约
> 核校状态：2026-11-25 对照 Definition、RuntimeBindings、快照接口和两个随包 Samples；2026-11-27 局部复核确定性运行时推进、停止和兼容适配边界。未执行 Unity Editor/Player。

从[包入口](../README.md)导入 HFSM Runtime Sample。当前主线读取稳定 Definition，绑定运行时代码，再使用逻辑帧和固定时间推进；编辑器 GraphAsset 是编辑源，不是运行时实例。

## 装配与推进

`DefinitionJson.Load` 解析定义，`DefinitionValidator.ValidateOrThrow` 检查结构；构造 `StateMachineRuntime<TOwner>` 时传入 owner、definition 和 `RuntimeBindings<TOwner>`。Bindings 用稳定键注册状态、条件及动作工厂，运行时在构造阶段校验并编译定义。详见[真实样例](../Samples~/HfsmRuntimeSample/Runtime/HfsmRuntimeSample.cs)：它展示状态、条件、转移动作绑定、初始化、触发和监视注册。

调用方持有 runtime 和 owner，并负责单一逻辑时钟：

1. 建立并验证 Definition 和对应 Bindings。
2. 创建 runtime，首次调用 `Initialize(frame, time)` 建立初始活动路径。
3. 按非递减时间和严格递增 frame 调用 `Tick(frame, time)`。条件变化后确实需要再执行同帧逻辑时，用 `ReevaluateCurrentFrame()`；它用当前帧和时间重走 Tick 核心，增量为零，仍可能执行状态逻辑、转移和回调。只检查活动状态时用 `GetActivePath()`。
4. 用 `Trigger(triggerId)` 派发显式触发；返回 true 表示已接受，包括进入 pending 的转移。
5. 在宿主停止推进时调用 `Shutdown()`。它按活动子机到父状态的顺序退出，不等待普通转移的退出许可；调用方仍负责 owner 和外部资源。

`Fixed64` 时间必须来自宿主逻辑时钟。运行时拒绝负 frame/time、倒退时间及重复或倒退 Tick frame；它不会读取 Unity wall clock 或自行补帧。

若已有接入用的是 Flow 的 `StateMachineFlowRunner<...>`，它只包装同一命名空间下的兼容 `StateMachine<...>`，不调用上述 API。排查“改了 `Step(deltaTime)` 但延时没变”时，应检查兼容 `TransitionAfter` 的计时器：默认基于 `Stopwatch`，需要宿主时间时显式提供 `ITimer`。不要把适配器的 `Step(0)` 当作确定性内核的同帧重评。

## 快照与失败

`CaptureSnapshot()` 捕获定义 hash、时钟、层级机结构状态，以及实现 `IStateSnapshotParticipant` 的状态 payload。它不自动快照 owner、外部服务或未实现该接口的状态对象。

`RestoreSnapshot()` 先校验结构与 participant payload，再写 participant 和运行时字段；它不重放 Enter/Exit。若 participant 写入抛错，runtime 会进入 Faulted，已经发生的 participant 写入不会事务回滚。运行时观察器的诊断通知异常会被隔离；`Initialize()`、`Tick()`、同帧重评、`Trigger()` 或 `Shutdown()` 中的状态、条件、动作等运行回调异常会向外传播，并将 runtime 标为 Faulted。若 `Shutdown()` 抛错，状态可能只退出了一部分；不要重复调用来补偿，应停止推进并由宿主按应用策略收尾。

Definition 在构造时被复制并编译。修改原始 authoring 对象不会改变已有 runtime；变更定义需创建新实例。多个 runtime 不应共享带有跨运行可变状态的绑定对象，状态和动作使用工厂实例化以隔离运行状态。

## 运行时监视器

- 播放时打开 `Window > AbilityKit > HFSM 运行时监视器`，选择已注册实例。右侧只画当前层的直接状态和转移；子机卡片显示子状态数量与已采到的活动状态。双击卡片或点击左侧状态树入口进入子机，用面包屑返回祖先；「活动层」跳到活动叶状态并居中。
- 「按转移分列」从无入边的链起点沿同层有向转移排布，环中的回边不推后既有节点，离散状态另排。快照未声明初始状态，排序不会把当前活动状态误当初始状态；横向、纵向和网格布局也只作用于当前层。任意状态和退出本机在快照可定位时显示为独立端点；缺少归属的转移不会被猜配到某层。
- 默认只画本层活动状态的出边（含本层的「任意状态」转移）；无活动状态时可单击节点查看它的入边和出边。单击空白或使用「活动层」恢复跟随，打开「全部转移」可总览本层。统计显示可见转移数 / 本层总数，按配置转移计数，不按合并后的连线计数。切换模式不会改变节点布局。
- 左键拖空白或中键拖画布平移，滚轮围绕指针缩放；画布足够大时可点小地图跳转。「适配」只调整镜头，返回已看过的层可恢复本次会话的镜头。连线的候选高亮不代表其条件已经通过。
- 拖动节点，或开启「调线」拖动可见连线上的方块，只修改当前层草稿；右键恢复单条路线的默认画法。确定性定义按机器和转移 ID 分别画同向边，画面金色边表示该层最近完成的转移（可见时）；无定义 ID 的旧观察提供者仍按端点合并同向边。确认后点击「保存布局」才写入本地。
- 布局优先级为本地覆盖、同版本正式资源、自动布局。正式布局由托管定义的编辑器显式保存，不参与战斗发布。个人 JSON 保存在 `UserSettings/AbilityKit/HfsmRuntimeLayouts/`；「重排本层」清掉草稿中的个人覆盖，点击「保存布局」后才移除原本地文件。重新打开监视器只恢复已保存布局。布局不会改写定义、执行或快照状态。

## 源码和验证范围

- Definition、Bindings、快照参与接口位于 `com.abilitykit.hfsm.core` 的 `Runtime/Core/`；Unity 适配和 Editor 仍在本包。
- [Runtime Sample](../Samples~/HfsmRuntimeSample/README.md) 展示导入、定义文件替换、触发与 Monitor。
- [Complete Showcase](../Samples~/CompleteHfsmShowcase/README.md) 展示编辑器资产导出和项目侧复杂动作策略。

2026-11-27 `.NET` 的 `core-stability` → `HFSM deterministic runtime contract tests` 单步 56 项通过；不覆盖 Unity 图形界面、场景导入、Mono/IL2CPP 或项目自身时钟与快照集成。
