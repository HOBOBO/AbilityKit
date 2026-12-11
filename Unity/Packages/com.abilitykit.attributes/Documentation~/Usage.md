# Attributes 使用契约与限制

> 文档类型：包使用契约
> 核校状态：部分核校；2026-11-27 对照源码复核注册、求值顺序、缓存失效与静默读取。验证范围见文末。

从[包入口](../README.md)查看安装条件与最小用法。本文只说明使用本包时必须掌握的行为。

## 注册与对象上下文

- 在应用启动期用 `AttrRegistry.Register` 注册属性。冻结前同名注册沿用原 ID 并替换定义。在定义注册完毕后，由应用统一调用 `AttrRegistry.Freeze()` 构建依赖图并检查循环；冻结后禁止注册，但仍可查询已知名称。运行时只查不建用 `AttrRegistry.TryAttr`，不要用会在冻结前创建缺失定义的 `AttrRegistry.Attr`。库或插件不应擅自冻结进程共享的默认注册表。
- `AttributeContext` 未设置注册表时使用 `AttributeRegistry.DefaultRegistry`。使用自定义 `IAttributeRegistry` 时，在创建组或读写属性前设置 `AttributeContext.Registry`，并由实现负责属性定义和依赖查询；不要在已有属性实例的上下文中切换注册表。
- 库或模板可以通过 `AttributeRegistry.CreateIsolated()` 创建空的独立注册表，注册自己的定义并冻结后再交给 `AttributeContext.Registry`，不影响进程共享的默认注册表。
- `AttributeId` 的相等性、哈希和排序只看 `RawId`；`IsValid` 只表示非零，不验证是否已注册。不同目录中同号的 ID 不可混用。对外保存项目约定的稳定键，并在目标注册表重新解析；自定义目录的名称和组信息从该注册表查询，不依赖 `AttributeId.Name` 的默认表回退或 `AttributeId.Group`。
- 内置 `AttributeExpressionFormula` 解析属性名时查默认注册表；使用隔离目录时，为需要引用该目录的公式提供自己的属性名解析和依赖声明，不要把默认表解析出的 ID 传给自定义 Context。

## 修改器与读取

- `AddModifier(id, data)` 由参数 `id` 选定属性实例，不按 `data.Key` 二次路由。返回的句柄只属于该实例；单项移除用原上下文、属性 ID 和句柄调用 `RemoveModifier`。`ClearModifiers(sourceId)` 在本上下文已创建的组内清理对应来源，传 `0` 会清除全部。业务层负责来源分配与 Buff 生命周期，不把运行时句柄当作存档或网络身份。

### 求值与失效

- `SetBase` 和修改器增删不会立即求值。`GetValue` 在属性为 dirty 时按“活跃修饰器 → `ModifierResult` → 属性公式 → 约束 → 写缓存”的顺序重算，否则直接读缓存。内置默认组合依次处理覆盖、加法、百分比加成、乘法；首个覆盖终止默认组合。无覆盖时结果为 `(base + AddSum) * PercentProduct * MulProduct`，百分比逐项乘 `1 + value`。覆盖不跳过后续的属性公式和约束。
- 默认组合内，同操作优先级按 `ModifierData.Priority` 降序、`SourceId` 升序；都相同则保留本次输入顺序。属性实例按活跃槽位收集输入，删后重加可能复用槽位，不要把同键决胜当作永久的添加先后。
- 依赖按定义中的 `DependsOn` 和公式提供的依赖建图；修改器动态读取不会自动加入该图。直接依赖在上游重算且最终值变化后才标脏，不是写入时递归刷新整条链。需要刷新整条派生链时，按上游到下游的顺序求值。正常求值先触发 Context 订阅再标脏直接依赖；不要在通知里假定下游已更新，订阅异常也可能截断失效传播。
- 时钟或 `Level` 的赋值本身不标脏。`TimeDecay` 在实际求值时使用 `ElapsedTime`，持续读缓存不会推进衰减。`SetFloat` / `SetInt` 在数值变化时会标脏直接引用该键的 `ContextFloat` 修改器，不扫描管道内部或任意自定义公式。采用动态来源前，先确认宿主在哪个时点使属性失效。

## 静默实时求值

`AttributeContext.GetValueSilently(id)` 与 `GetValue(id)` 使用相同的公式、Modifier、约束及缓存。它仍会重新计算 dirty 属性并将依赖属性标脏，但不触发此次同步调用范围内、同一 Context 的 Instance `Changed`、Group `AttributeChanged` 和 Context `AttributeChanged`。通过公式、Modifier 或直接访问 Group/Instance 发生的同 Context 嵌套读取也处于该静默范围。

已持有具体属性组时使用 `AttributeGroup.GetValueSilently(id)`，它读取该组并沿所属 Context 建立同一静默范围。
Context 入口仍按 registry 为 ID 选择组；显式创建的业务组可能不同，不能用 Context 入口代替实际组的值。
两入口的通知、异常退出与缓存合同一致。

此入口用于状态恢复后的派生投影。读取完成后不排队或补发历史通知；后续正常求值继续按正常规则通知。发生异常时传播原异常并退出静默范围，已完成的缓存更新不回退。它不负责序列化、对象生命周期或事务，也不抑制任意自定义公式中的外部副作用。

静默范围只属于本 Context 的同步调用，不向其他 Context 隐式传播，不支持并发访问。正常业务应继续使用 `GetValue`；不要以静默读取替代正常玩法变化通知。调用前仍须保证恢复所需的属性基值、Modifier 与其他输入已按自身所有权恢复。

静默读取也不是强制重算：若下游仍是干净缓存，读它不会主动刷新已标脏的上游。恢复流程应先按自己的权威数据契约恢复基值及必要的修饰器、等级和上下文输入，再按依赖顺序求取派生值；不要用派生缓存反推权威状态。

## 验证范围

2026-11-27 在 `.NET 10` 执行 `core-stability` 的 `Attributes correctness and allocation tests`（13 项）和 `Modifiers tests`（108 项）两个单步，均通过。属性 ID 隔离边界、属性层对动态输入的失效以及恢复编排按源码核对，不计作专项用例；未运行完整门禁、Unity 或项目恢复链。
