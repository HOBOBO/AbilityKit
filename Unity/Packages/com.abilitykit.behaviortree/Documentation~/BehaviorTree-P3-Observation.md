# 行为树 P3 观测与离线调试

> 文档类型：使用指南；适用范围：当前包 Runtime 与 Unity Editor，依赖见 [package.json](../package.json)。
> 核校状态：2026-11-27 部分核校；自动登记、轮询采样、观察记录及离线查看按源码确认，未运行 Unity。

## 接入实时观察

1. 导入 **Complete Runtime Observation** 示例，按[示例说明](../Samples~/CompleteRuntimeObservation/README.md)进入 Play Mode；已有宿主可在 `TreeRuntime.Create` 时提供非空 `TreeRunOptions.DebugName`，用 `DebugOwnerLabel` 区分业务拥有者。
2. 打开 `Tools/AbilityKit/框架/行为树/运行时观察`，选择实例。宿主继续通过 `Enable`、`Update(frame, time)` 驱动树；窗口主动读取 `TreeDebugView`，预期可看到节点状态、活动路径、帧号和黑板。
3. 用「冻结视图」暂停自动采样，「单步采样」只抓取当前视图，并不执行下一逻辑帧。需要推进逻辑时，应使用宿主或示例 Inspector 的驱动入口。
4. 实例退出时调用 `Dispose` 注销；`Disable` 只停止执行，入口仍可能在列表中。实例注销后保留已采样历史；切换实例时控制器清空该时间轴，如需保留先导出。

## 采样边界

`ObservationSettings` 负责共享默认值和限制：

- 默认采样间隔：`0.2` 秒。
- 允许采样间隔：`0.01` 至 `10` 秒。
- 默认时间轴容量：`200` 个采样。
- 允许时间轴容量：`1` 至 `10000` 个采样。

调整窗口的「间隔」「容量」或 `ObservationController` 的同名设置。间隔必须是有限正值，合法正值夹取到范围内；容量必须为正整数，超过上限时夹取。缩小容量会丢弃较旧样本。轮询按编辑器时间到期采样，不会按逻辑帧补采，也不保证覆盖两次观察之间的状态变化。

## 记录 DTO

观测记录通过稳定 DTO 类序列化，不保存运行时或编辑器对象图：

- `ObservationRecordingDto`、`ObservationSnapshotDto`
- `ObservationNodeDto`、`ObservationBlackboardDto`、`ObservationStringMapEntryDto`

DTO 将枚举保存为整数、映射保存为已排序键值数组、黑板值保存为平行的基本类型数组，使 JSON 结构确定，避免依赖字典序列化。

记录格式当前为 `FormatVersion = 1`。它保存历史显示数据，不含树运行栈、节点恢复负载、随机流或输入历史，**不能**交给 `TreeRuntime.RestoreState`，不能用于世界回滚或重新执行行为树。

## 核心 API

编辑器端通过 `ObservationRecording.ToJson`、`TimelineFromJson`、`SnapshotToJson`、`SnapshotFromJson`、`ExportToFile` 和 `ImportTimelineFromFile` 交换数据。`ObservationOfflineReplay` 的 `Seek`、`StepPrevious`、`StepNext` 和 `JumpToLatest` 只切换显示位置。

观测窗口通过工具栏提供入口：

- 「导出记录」保存已采样时间轴，分享前检查其中的黑板和拥有者标签。
- 「导入回放」加载观察记录，不需连接实时实例。用「上一个」「下一个」「最新」或拖动游标查看；「返回实时」退出离线视图。

## 规模说明

注册表只弱引用登记视图；读取 `Count` 时扫描存活项并移除失效项，不构建或排序登记列表。`GetEntries` 和 `CopyEntries` 按登记序号升序提供当前成员，但返回项持有视图的强引用，不是运行时状态快照。`CopyEntries` 会先清空调用方列表再写入，不追加到旧结果。

轮询复用控制器的登记列表；采样仍读取整组节点显示状态和黑板，并复制历史所需的数据，避免后续帧写入污染旧样本。时间轴容量只约束样本数，不是固定内存或零分配承诺。

[Editor 观察测试源码](../Tests/Editor/DebugObservationSessionTests.cs)有规模和记录边界用例，本轮未运行，不作为性能结论。

## 诊断

`EditorDiagnostics.AnalyzeObservation` 报告采样数、容量、间隔、断开后的历史和最大容量风险。看不到实例时先检查创建时是否启用 `DebugName`、实例是否已销毁、窗口和宿主是否在同一进程；实例存在但帧不动时检查宿主是否驱动 `Update`，不要用持续刷新替代逻辑驱动。

## 验证范围与关联文档

2026-11-27 Windows / .NET 10 Debug 的 BehaviorTree Runtime 单步 `171/171`，覆盖运行栈、局部恢复和 Runtime 调试登记等用例，不覆盖 Unity 窗口操作、观察记录的 Editor 测试、真实项目回滚或样例 Play Mode。源码见 [DebugRegistry](../Runtime/Diagnostics/DebugRegistry.cs)、[ObservationController](../Editor/Debugging/Observation/ObservationController.cs)和 [ObservationRecording](../Editor/Debugging/Observation/ObservationRecording.cs)。
