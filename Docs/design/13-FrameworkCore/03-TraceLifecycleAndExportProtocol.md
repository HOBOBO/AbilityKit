# Trace 生命周期与诊断快照

> 文档类型：FrameworkCore canonical
> 事实基线：2026-11-24
> 文档版本：v4.1
>
## 一、文档定位

Trace 包提供一棵按因果关系组织的运行时树。一个根节点代表一次完整来源，例如技能释放、效果执行或一次服务调用；子节点记录该来源继续派生出的阶段和结果。框架保存父子关系、创建与结束帧、结束原因和业务元数据，调用方可以查询链路、订阅变化或导出快照。

本文讨论通用 Trace 注册表，不展开 MOBA 技能、Effect 和伤害的业务链路。MOBA 的生产接入与字段映射见 [MOBA Trace、Context 与 Effect 执行深潜](../09-ImplementationExamples/MOBA/09-TraceContextEffectDeepDive.md)。

当前实现位于 `com.abilitykit.trace`。Runtime 禁止引用 Unity 引擎，只直接依赖 `com.abilitykit.context`（属性桥）；同包的 Editor 程序集提供树窗口和节点详情插件。通用 Trace 包不定义持久化协议。跨包边界见 [Context Flow、Snapshot 与 Trace 桥接](04-ContextFlowSnapshotAndTraceBridge.md)，MOBA 的观测字段和伤害结果归 [Runtime Context 设计](../../../Unity/Packages/com.abilitykit.demo.moba.runtime/Document/RuntimeContext运行时值与快照设计文档.md)。

## 二、核心模型

### 2.1 树结构与业务元数据分离

`TraceTreeRegistryBase` 保存所有玩法都需要的结构字段：

| 数据 | 作用 |
|---|---|
| `ContextId` | 注册表内的节点标识，由单调递增 ID 生成器分配 |
| `RootId` | 所属根节点，根节点的 `RootId` 等于自身 `ContextId` |
| `ParentId` | 直接父节点；根节点为 `0` |
| `Kind` | 节点类型整数，具体枚举由业务层定义 |
| `CreatedFrame` | 创建帧 |
| `EndedFrame` | 结束帧；是否结束应以 `IsEnded` 判断 |
| `EndReason` | 结束原因整数，具体枚举由业务层定义 |
| `IsEnded` | 节点是否已经结束 |

`TraceTreeRegistry<T>` 通过 `ITraceMetadataStore<T>` 管理业务元数据。业务注册表继承 `TraceMetadata`，实现 `CreateMetadata()` 及字段提取方法，不需要把 SkillId、Damage 或业务对象塞进通用树记录。

叶子节点还可以通过 `ITraceLeafDataStore` 挂接数值快照或调试数据。`SetLeafData()` 会检查目标当前是否为叶子；节点以后新增子节点时，框架不会自动迁移或删除此前写入的数据，因此调用方仍需约束写入时机。

```mermaid
flowchart TB
    Caller[业务调用方] --> Registry[TraceTreeRegistry T]
    Registry --> Structure[结构存储<br/>context root parent frame state]
    Registry --> Metadata[ITraceMetadataStore T<br/>业务元数据]
    Registry --> Leaf[ITraceLeafDataStore<br/>叶子附加数据]
    Registry --> Events[RegistryEvent<br/>增量变更通知]
    Structure --> Snapshot[TraceNodeSnapshot]
    Metadata --> Snapshot
    Snapshot --> Export[TraceTreeExportDto]
```

### 2.2 根状态包含两组计数

每个根保存 `ActiveCount`、`ExternalRefCount` 和 `LastTouchedFrame`：

- `ActiveCount` 是树中尚未结束的节点数。创建根时为 `1`，创建子节点加一，每个节点首次结束时减一。
- `ExternalRefCount` 表示树外仍有持有者。`RetainRoot()` 增加计数，`ReleaseRoot()` 减少计数；计数已为零时不变更、不发事件。
- `LastTouchedFrame` 在创建或结束节点、命中 `EnsureRoot()`、恢复生命周期或撤销活动预测节点时更新；若最后一个外部引用在整树结束后才释放，也会刷新该帧。

节点结束与根可回收是两个不同条件。`ActiveCount == 0` 说明整棵树没有活动节点；只有外部引用也为零，并满足保留帧策略时，`Purge()` 才会删除根及其数据。

## 三、创建与结束

### 3.1 Create、Begin 与 Scope

| API | 行为 | 引用计数 |
|---|---|---|
| `CreateRoot()` | 创建根节点 | 不增加外部引用 |
| `CreateChild()` | 在已有节点下创建子节点 | 不增加外部引用 |
| `BeginRoot()` | `CreateRoot()` 后调用 `RetainRoot()` | 根引用加一 |
| `BeginChild()` | `CreateChild()` 后对所属根调用 `RetainRoot()` | 根引用加一 |
| `CreateRootScope()` | 返回 `TraceRootScope` | Dispose 时释放根引用 |
| `CreateChildScope()` | 返回 `TraceTreeScope` | End/Dispose 时结束子节点并释放自身持有的根引用 |

内部生成 ID 与显式提供 ID 的建树入口共用提交路径：先验证身份并准备、写入元数据，再提交树结构、子索引和根计数，最后推进分配游标并通知。元数据工厂失败或遵守接口契约的存储拒绝写入时，不留下节点、不推进游标、不发事件。自定义工厂与存储不得重入注册表写操作；存储抛异常时必须保留原有映射。

创建子节点要求父节点存在，否则抛出 `ArgumentException`。当前实现允许在已经结束的父节点下继续创建子节点，也允许只结束父节点而让子节点继续活动；通用注册表没有强制结构状态机。领域接入若需要更严格的树约束，应在查询或提交边界增加显式校验。MOBA 的 `ValidateChainDetailed()` 已检查根身份、RootId 一致性、父节点存在性、跨根父子关系、环和子节点计数，但该校验不会自动阻止通用注册表写入。

子节点未显式传入来源、目标或 Actor 时，会从根元数据继承，而不是从直接父节点逐级复制。这样可以让整棵树保持相同的原始来源，同时让节点通过自己的元数据记录局部参数。

### 3.2 生命周期时序

```mermaid
sequenceDiagram
    participant B as 业务代码
    participant R as TraceTreeRegistry
    participant M as MetadataStore
    participant O as 观察者

    B->>R: BeginRoot(kind, origin)
    R->>R: CreateRoot / ActiveCount = 1
    R->>M: SetMetadata(rootId)
    R-->>O: RootCreated
    R->>R: RetainRoot / ExternalRefCount = 1
    R-->>O: RootRetained
    R-->>B: rootId

    B->>R: CreateChild(rootId, kind)
    R->>R: 建立父子关系 / ActiveCount + 1
    R->>M: SetMetadata(childId)
    R-->>O: ChildCreated

    B->>R: End(childId, reason)
    R->>R: 标记结束 / ActiveCount - 1
    R-->>O: NodeEnded

    B->>R: EndRoot(rootId, reason)
    R->>R: 递归结束仍活动的节点
    R-->>O: NodeEnded x N
    R-->>O: RootEnded

    B->>R: ReleaseRoot(rootId)
    R-->>O: RootReleased
    B->>R: Purge(frame, keepEndedFrames)
    R->>M: Clear(nodeId) x N
    R-->>O: RootPurged
```

`End()` 是幂等式的状态变更：节点不存在或已经结束时返回 `false`，不会重复减少活动计数。`EndRoot()` 深度优先遍历整棵子树，只结束仍活动的节点，并返回本次实际结束数量。

### 3.3 Scope 的实际语义

`TraceRootScope.Dispose()` 只执行 `ReleaseRoot()`，不会自动调用 `EndRoot()`。调用方需要明确区分“当前持有者不再保留树”和“业务链路已经结束”。

`TraceTreeScope.End()` / `Dispose()` 结束子节点并释放作用域取得的根引用，作用域副本共享同一个持有状态，不会重复释放。直接使用 `BeginChild()` 而不经作用域时，调用方仍须手动配对 `ReleaseRoot()`。

## 四、回收契约

### 4.1 Purge 条件

`Purge(currentFrame, keepEndedFrames)` 只回收满足全部条件的真根：根节点已结束、`ActiveCount == 0`、`ExternalRefCount == 0`。启用正值保留窗口时，还须满足 `currentFrame - LastTouchedFrame >= keepEndedFrames`；不能只从根节点的 `EndedFrame` 起算，否则长尾子节点刚结束就可能被回收。`currentFrame` 须与注册表使用同一帧时钟；非正保留帧表示不等待。批量清理在删除每棵树前复检条件，返回实际删除的根数。

`TryPurgeRoot(rootId)` 对单棵树执行同样的资格检查，但不等待窗口；缺失 ID、子节点 ID、活动或仍被持有的根返回 `false`，不发通知。`PurgeRoot(rootId)` 保留原签名，执行相同的保护，只是不返回结果。

回收先删除整棵树的结构、父子索引、业务元数据和叶子数据，再按子节点先于父节点的顺序逐节点发布兼容事件 `RootPurged`。事件的 `ContextId` 标识被移除节点，`RootId` 标识实际所属根，诊断消费者可按 `ContextId` 淘汰自己的附加数据。

回收时机由启用 Trace 的宿主决定；普通释放、读取或导出不会隐式清理，MOBA 适配器也不自动调度。宿主接入周期回收前，应明确诊断保留窗口及消费时机。回收只移除诊断投影，不删除 Context；后续 Context 对账仍可能重建投影。

2026-11-26 限定核校：通过 .NET 的 MOBA 技能局部回滚 provider 导入检查点，确认对账会从权威 Context 重建仍已结束的旧树，并将回收窗口从对账帧重新计算；若检查点把旧根还原为活动，也能重新投影并阻止提前回收。另确认在旧父链已回收、仍存在于 Context 时，晚到子节点会被临时投影为根，后续对账会报告身份冲突；权威 Context 仍保持原父子关系。这是局部回滚与诊断适配证据，不覆盖 Unity 或两种同步模式的端到端行为。

接入建议（待确认，未启用）：先在 MOBA Trace 适配器内区分历史淘汰与预测撤销。普通对账不重新纳入已淘汰且仍已结束的历史；恢复为活动的根可重新投影；新子节点需要已淘汰的父链时，应先从权威 Context 恢复所需祖先，再挂接子节点。修复验证后，才在显式开启回看窗口的交互诊断宿主里，于世界步进和诊断发布完成后低频调用 `Purge`，沿用该会话的逻辑帧时钟和现有活动状态／引用计数保护。全量取证不启用周期回收；查询、Editor 刷新和 Context 观察回调不触发回收。此方案不裁剪权威 Context、不修改同步及恢复语义。

`Clear()` 是注册表级重置：清空全部树和归属数据，发布 `RegistryCleared`，不回绕内部 ID 分配器。`Dispose()` 先从 `TraceRegistryDirectory` 注销，再调用 `Clear()`。ID 只在注册表及会话语境内有意义，不能脱离会话持久化为全局身份。

### 4.2 Revision 与事件

每次 `Publish()` 都会让 `Revision` 加一。事件包括根和子节点创建、节点和根结束、根 retain/release、根清理以及注册表清空。观察者可以用 Revision 判断查询视图是否变化。事件由调用线程同步执行，注册表逐个隔离订阅者异常，但不提供线程同步保护。

因此：

- 订阅者异常不回滚已经提交的变更，也不会阻断其他订阅者；可通过 `ObserverException` 观察失败。
- 订阅回调中的重入修改需要由接入层约束。
- 注册表应由逻辑线程单线程访问；当前 API 不构成并发容器。

## 五、查询与导出

### 5.1 运行时查询

注册表提供三类只读视图：

- 根视图：`GetRootStates()`、`GetActiveRoots()`、`GetEndedRoots()` 和 `TryGetRootState()`。
- 节点视图：`TryGetNodeSnapshot()`、`GetNodesByRoot()`、`GetNodesByKind()` 和 `TryGetChildren()`。
- 结构统计：`TryBuildChain()` 与 `TryGetRootStats()`。

这些接口返回快照或枚举，不承诺在枚举期间允许修改注册表。`TryGetChildren()` 返回按创建顺序排列的只读实时视图，不暴露可写子索引，也不复制子列表；移除父节点或清理注册表后应重新查询。`TryBuildChain()` 的顺序是目标节点到根节点；需要根到叶顺序时由调用方反转结果。

### 5.2 导出选项

`ExportRoot()` 与 `ExportRoots()` 将运行时快照转换为 `TraceTreeExportDto`。导出字段包括节点 ID、父子归属、Kind、创建与结束帧、结束原因、子节点数、结束状态和可选元数据。

`TraceExportOptions` 控制以下边界：

| 选项 | 语义 |
|---|---|
| `MaxNodes` | 大于零时限制每棵树输出的节点数 |
| `ActiveOnly` | 在批量导出时只选择仍有活动节点的根 |
| `IncludeMetadata` | 是否附带业务元数据对象 |
| `MaxDepth` | 大于零时过滤深度超过上限的节点，根深度为零 |
| `Order` | 按 `ContextId` 或树前序排列 |

`ActiveOnly` 只过滤根，不会过滤活动根中的已结束节点。若需要“树内只输出活动节点”，当前诊断导出没有对应选项。

树前序会先按 `ContextId` 排序兄弟节点，再从根递归遍历；无法从根到达的节点会按 `ContextId` 追加。`Truncated` 在节点上限或深度上限省略内容时为 `true`。它只表示本次导出不完整，不说明原树是否仍在运行。

```mermaid
flowchart LR
    Roots[RootState 集合] --> RootFilter{ActiveOnly}
    RootFilter --> Snapshots[按 RootId 收集快照]
    Snapshots --> Depth[构建深度映射]
    Depth --> Order{ContextId 或 TreePreOrder}
    Order --> Limits[应用 MaxDepth 和 MaxNodes]
    Limits --> DTO[TraceTreeExportDto]
    Limits --> Flag[Truncated]
```

### 5.3 导出仅供诊断

导出 DTO 只用于编辑器、调试和测试验收，不是权威状态、存档格式、网络同步协议或预测回滚检查点。`object Metadata` 可包含业务对象引用，并未深拷贝或脱敏；包也不保证字段兼容、固定 JSON Schema 或可逆导入。长期证据或跨进程交换应由消费者投影到独立、版本化且明确允许公开的格式。

导出不会增加外部引用计数。节点和深度上限限制的是输出，不是运行开销：当前仍需先收集整棵树再裁剪，不宜在高频逻辑路径上当作低成本查询。

需要跨版本留存时，应由上层投影到带 Schema 版本的分析产物。Diagnostics 的 Analysis Artifact 已提供 Trace section，可作为稳定工程证据的承载层；该主题见 `10-EngineeringQuality/07-AnalysisArtifactAndRuntimeEvidence.md`。

MOBA 验收的 Unity 和 Console 共用节点投影，节点帧来自 Trace，时间由世界帧时钟换算。分析界面和 Smoke 导出可以读保留节点，但这类诊断快照不证明某个事件未发生。

`mustNotContain` 只接受场景执行前开启、执行后读取的完整采集窗口；窗口内回收、清空、预测撤回或投影失败都会使证据不完整。离线回读还需配套的 `_summary.json`，用例标识、帧范围、记录数和 JSONL 的 SHA-256 必须一致。旧快照或截断文件仍可用来确认实际观察到的节点，不能证明不存在。指定 `underEffectId` 时，还须观察到该效果所属的根树。

## 六、生产接入

MOBA 的正式主链路由 `MobaExecutionContextRegistry` 创建和结束 Skill、Effect、Action、Damage、Buff、Projectile 与 Summon 的执行 Context。它实现 `IContextLifecycleSource<MobaExecutionContextNode>`，在权威状态提交后发布生命周期事件。`com.abilitykit.demo.moba.trace.adapter` 是可选模块：订阅这些事件并把节点投影到 `MobaTraceRegistry`，未安装 Adapter 时业务执行和回滚语义不变。

Observer 失败由 Context 注册表逐个隔离，不能否决或回滚已提交状态。预测撤销与生命周期恢复也由 Context 主导；恢复发布 `Reconciled` 后，Adapter 从 Context 快照重建 Trace 投影。技能 rollback payload 只保存 Execution Context 节点和 next-id，不包含独立 Trace rollback section。

长生命周期 Trace 留存仍是可选观测层自身的职责。安装 Adapter 后，retention handle 管理 Trace 历史可查询性；`OwnerContextId` 只是业务路由身份，不自动授予 Trace release 权限，也不成为业务生命周期的真值来源。

接入时建议遵循以下约束：

1. 根节点对应一个可解释的原始请求，不要按每个低层函数创建根。
2. `Kind` 和 `EndReason` 由业务集中注册，避免不同模块复用相同整数表达不同语义。
3. Context 节点结束必须先提交，Trace 再通过 observer 投影；观察失败只进入可选诊断，不得改变业务结果。
4. 跨帧 runtime 必须显式记录自己取得的 retention handle，并覆盖正常结束、强制结束、清空、释放和创建失败回滚。
5. 在验收、诊断导出或恢复边界调用领域结构校验；不要把“能够写入注册表”等同于“链路结构有效”。
6. 导出前决定是否需要保留元数据；元数据可能包含业务对象，不应默认进入网络或公开日志。
7. 运行时定期执行 `Purge()`，并监控 RootCount、TotalNodeCount、长期非零外部引用和 stale retained root 告警。

## 七、验证现状与待补测试

`com.abilitykit.trace` 包目录仍没有独立的 Runtime 或 Editor 测试程序集，因此通用注册表的全部组合契约尚未形成包级 E3。MOBA Editor 测试已提供寄宿式 E3 证据：`MobaTraceDiagnosticProducerTests` 覆盖有效树、缺失根和把 child 当作 root 的稳定结构错误；ownership fixture 覆盖 Buff、Projectile、Summon 和 Skill runtime 的 retain/release 与强制清理；Effect diagnostics fixture 覆盖 Action 成功、失败、重复退出和异常 cleanup 的 exactly-once 结果。

2026-08-15 聚焦验证结果为：Trace fixture 15/15、ownership fixture 9/9、Effect diagnostics fixture 15/15。这些结果证明 MOBA 接入契约，不替代下列通用包专项测试：

| 优先级 | 测试与覆盖现状 |
|---|---|
| P0 | `CreateRoot/CreateChild/End/EndRoot` 对 ActiveCount 的变化与幂等性 |
| P0 | `TraceScopeLifecycleTests` 已覆盖子 Scope 配对、活动/持有拒绝、保留窗口与批量复检 |
| P1 | `TraceScopeLifecycleTests` 已覆盖整树清除和通知顺序；诊断测试覆盖逐节点附加数据随之淘汰 |
| P1 | 两种导出顺序、MaxDepth、MaxNodes 与 `Truncated` |
| P1 | 事件顺序、Revision 单调性、订阅者异常和重入边界 |
| P2 | Editor ViewModel 对大树和持续变化注册表的刷新成本 |

## 八、当前边界

- 注册表内部自增 ID 在 `Clear()` 后不回绕；ID 不能脱离 session 单独持久化。
- API 没有锁，事件同步执行，当前设计面向单逻辑线程。
- 可以在已结束父节点下创建子节点；严格结构校验由领域查询层显式执行，MOBA 校验不属于通用包写入门禁。
- `TraceRootScope.Dispose()` 不结束树；`TraceTreeScope.Dispose()` 结束节点并释放自身持有的根引用。
- `ReleaseRoot()` 对多余释放不执行操作；MOBA 用一次性 retention handle 和 stale-root 扫描补强。
- `OwnerContextId`、Context entity 与 Trace lifecycle ownership 是不同概念，不能互相推导。
- `ActiveOnly` 只筛选根，导出活动树时仍包含其中的已结束节点。
- 导出 DTO 的 metadata 是 `object`，没有稳定 Schema；长期证据应投影到版本化产物。
- 通用包缺少专项自动化测试；当前 E3 证据来自 MOBA 寄宿式生命周期、结构和诊断测试。

## 九、源码入口

| 职责 | 文件 |
|---|---|
| 注册表、树结构、生命周期、清理 | `Unity/Packages/com.abilitykit.trace/Runtime/Registry/TraceTreeRegistry.Core.cs` |
| 通用接口、元数据与根状态 | `Unity/Packages/com.abilitykit.trace/Runtime/Registry/TraceInterfaces.cs` |
| Scope 与扩展方法 | `Unity/Packages/com.abilitykit.trace/Runtime/Scopes/TraceTreeScope.cs` |
| 非泛型查询快照、注册目录和事件 | `Unity/Packages/com.abilitykit.trace/Runtime/Registry/TraceRegistryRuntime.cs` |
| 泛型查询快照 | `Unity/Packages/com.abilitykit.trace/Runtime/Query/TraceSnapshot.cs` |
| 导出选项与 DTO | `Unity/Packages/com.abilitykit.trace/Runtime/Export/TraceTreeExport.cs` |
| 来源与生命周期原因 | `Unity/Packages/com.abilitykit.trace/Runtime/Context/TraceOrigin.cs` |
| Editor 树视图 | `Unity/Packages/com.abilitykit.trace/Editor/Windows/TraceTreeWindow.cs` |
| MOBA Context 生命周期源 | `Unity/Packages/com.abilitykit.demo.moba.runtime/Runtime/Application/Services/Context/Execution/MobaExecutionContextRegistry.cs` |
| MOBA Trace Adapter 入口 | `Unity/Packages/com.abilitykit.demo.moba.trace.adapter/Runtime/MobaTraceAdapterModule.cs` |
| MOBA 结构校验 | `Unity/Packages/com.abilitykit.demo.moba.trace.adapter/Runtime/MobaTraceValidation.cs` |
| MOBA retention handle | `Unity/Packages/com.abilitykit.demo.moba.trace.adapter/Runtime/MobaTraceRetention.cs` |
| MOBA 生产接入深潜 | [MOBA Trace、Context 与 Effect 执行深潜](../09-ImplementationExamples/MOBA/09-TraceContextEffectDeepDive.md) |

## 十、结论

Trace 是带帧状态和业务元数据的因果诊断树。MOBA 的业务身份、生命周期和回滚真值只属于 Context。Trace 不接管玩法、同步、恢复或持久化；宿主选择保留时长和回收时机。

---

*文档版本：v4.1 | 最后更新：2026-11-24 | 正式边界：Context 是 MOBA 权威状态，Trace 是可选诊断投影*
