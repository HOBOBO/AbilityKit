# Continuous 使用契约与限制

> 文档类型：包使用契约
> 事实基线：2026-11-30 静态核对公共接口、状态和可选配置；默认管理器的补偿、通知和清理沿用 2026-11-27 核校范围。其他 `IContinuousManager` 实现不一定具有相同契约。

从[包入口](../README.md)开始。该包负责持续对象外壳和管理器中的注册/活动索引，不负责推进持续对象的时间，也不替调用方创建 Buff、修饰器、定时器或快照恢复语义。

## 生命周期与所有者

`IContinuousConfig.OwnerId` 是管理器所有者索引的键。`IContinuous` 自己实现激活、暂停、恢复、结束及 elapsed time；`DefaultContinuousManager` 管理实例注册、准入、批量操作、活动集合和生命周期通知，不提供 `Tick`。

- `Config.Id` 是调用方定义的配置标识，不是实例键。两个实例可共用同一份配置；结束其中一个不会按配置 ID 移除另一个。需要限制同一配置的实例数时，由宿主制定规则。
- `CanBeInterrupted` 只限制默认管理器的 `TryInterrupt` 及经它执行的 `InterruptAll`；不限制 `TryEnd`。`TryEnd` 的默认原因是 `Completed`，`Unregister` 默认是 `CleanedUp`，后者只注销。
- `Inactive` 只表示未激活，`Expired` 和 `Aborted` 是终态，不表示已注销或释放业务资源。实例写入终态后应发 `OnEnded`，让默认管理器同步回收登记。
- 接收 `IContinuousManager` 的代码只能依赖接口提供的生命周期、按 owner 查询和批量操作及计数；需要 `LastRejectReason`、Binder 管理、全局查询或 `Clear` 时，应在装配处明确依赖默认实现或由宿主另行提供。

典型流程由宿主装配入口驱动：

1. 创建配置和持续实例，注册到所属管理器。
2. 使用 `TryActivate` 请求激活；准入拒绝可读 `LastRejectReason`。它不是所有 `false` 或异常路径的统一错误码。
3. 由领域执行器推进实例自己的时间或效果，并按需要调用暂停、恢复、结束或中断。
4. 实例应在进入终态时发出 `OnEnded`，让管理器同步更新索引。宿主另外负责结束后仍需释放的领域资源，以及意外留下的注册。

| 操作 | 当前契约 |
| --- | --- |
| `Register` | 空实例、空配置或准入拒绝返回 `false`；已登记的有效实例重复注册返回 `true`，不重复通知。Binder 注册失败的补偿范围见下方 |
| `TryActivate` | 未注册时先注册。激活准入拒绝返回 `false`，不撤回刚完成的注册。首次转为 Active 后的 Binder 或公开 `OnActivated` 抛错时，尽力 `End(CleanedUp)` 并注销，保留原通知异常；实例 `Activate()` 本身抛错不走这段补偿 |
| `TryPause` / `TryResume` | 实例达到目标状态后才更新活动索引，再通知 Binder；通知抛错不回滚。恢复前检查激活准入；两者不校验已登记，调用方应只对仍归该管理器管理的对象使用 |
| `TryEnd` / `TryInterrupt` | 调用实例的 `End` / `Abort` 并读取终态；中断尊重 `CanBeInterrupted`。返回值不证明资源均已释放；若实例不发 `OnEnded`，管理器不会靠这两个方法自动注销 |
| `Unregister` / `Clear` | 解除登记、索引和结束订阅，再发送注销通知；不会调用 `End` / `Abort`，也不等于释放对象资源 |

## 失败与补偿

- 注册先建立索引和 `OnEnded` 订阅，再按 Binder 快照通知。Binder 抛错时撤销这次登记，以 `CleanedUp` 逆序调用已尝试 Binder 的 `OnUnregistered`（包括抛错的 Binder）；补偿回调异常被忽略，不会再发管理器的公开注销事件。外部资源仍由 Binder 或宿主负责，不能假定已全部撤回。
- 管理器的公开 `OnRegistered` 在补偿范围之外。订阅者抛错时，调用失败但登记和订阅仍在；重试 `Register` 不会补发该通知。
- 收到实例 `OnEnded` 时，管理器先移除 active 索引，通知结束 Binder，并在 `finally` 尝试注销。如果结束通知与注销都抛错，后者可能覆盖前者。注销通知抛错时不会重新登记，也不保证后续 Binder 或公开事件已执行；重试注销不会重放已移除对象的通知。

`GetAllContinuous`、`GetAllActiveContinuous` 返回列表副本，但元素仍是原对象引用；它们不是状态快照。按 owner 查询也不应作为跨线程并发集合使用。

## 可选策略接口

- `IDurationConfig`、`ITagConfig`、`IMutexConfig`、`IHierarchyConfig`、`IStackConfig` 只提供数据契约。`DurationSeconds` 的 `null` 表示无限期；默认管理器不按这些接口自动计时、暂停、实现互斥、级联结束或增减层数。
- 可以通过构造参数或 `AddAdmissionPolicy` 显式添加 `IContinuousAdmissionPolicy`。无参构造不安装额外策略，仍检查基本前置条件；`AllowAllContinuousAdmissionPolicy.Instance` 不是自动装配的玩法策略。
- 若需要根据同 owner 的其他活跃实例拒绝激活，可显式安装 `BlockByOwnerActiveTagsPolicy` 并传入阻止标签集合。该策略用其他实例的 `ITagConfig.Tags.HasAny` 匹配输入，不读取候选的 `BlockByTags`，不会自动暂停、移除或替换实例。
- `IContinuousLifecycleBinder` 用于接入修改器、视图或统计等横切状态。可通过 `DefaultContinuousManager` 的 `lifecycleBinders` 参数或 `AddLifecycleBinder` 安装，建议在登记首个实例前完成装配。添加不补发已有实例的注册或激活通知；移除 Binder 只从回调列表移除，不替它解绑已经写入的状态。依赖结束或注销通知清理时，应等清理完成再移除 Binder。
- `RemoveAdmissionPolicy` 只移除后续检查的策略，不撤销已通过的注册或激活。策略和 Binder 的增删属于默认实现，不是 `IContinuousManager` 的通用安装入口。
- `IContinuousLifecycleBinder` 的结束与注销钩子不同：只注销不会触发结束钩子。区分由实例终止释放的资源与由 Binder 解绑的资源，避免遗漏或重复释放。

## 批量清理与恢复边界

`Clear` 按调用开始时的注册顺序快照逐项注销。一项抛错会中止后续项；当前项即使已经移出索引，也可能没有完成通知，对象还可能保持 Active。不要把 `Clear` 当成战局关闭。需要尽量清完时，宿主应先停止推进，取 `GetAllContinuous` 的引用列表副本，逐项按领域约定结束并确认终态，处理残留注册与外部资源，分别捕获并汇总异常。管理器计数归零不能证明领域资源已释放。

`GetOwnerContinuous` 是只读实时视图，不要一边枚举一边改注册。`GetAllContinuous`、`GetAllActiveContinuous` 和 `GetOwnerActiveContinuous` 返回的是成员列表副本，不复制对象状态。注册期间保持 `Config.OwnerId` 不变；否则注销按新值查找，旧索引可能残留。

回调与外部事件同步执行，异常可能传播；不要在策略、绑定器或事件中重入改变同一管理器的活动集合，除非调用方已针对具体路径验证。该管理器没有并发保证。

受保护的 `RestoreRegistrationForRollback` 只重建注册、owner/active 索引和内部结束订阅。它不执行准入、生命周期回调、绑定器补偿或公开事件；派生恢复器必须自行处理相关状态和一致性。本轮没有验证任何项目恢复链。

## 源码与证据

- [`Runtime/Contracts/`](../Runtime/Contracts/)：持续对象、配置、管理器接口及状态与结束原因。
- [`Runtime/Policies/`](../Runtime/Policies/)：注册与激活的准入策略、生命周期绑定器。
- [`DefaultContinuousManager`](../Runtime/Management/DefaultContinuousManager.cs)：默认管理器、索引和回调顺序。

2026-11-27 `core-stability` 的 Continuous 单步 3 项通过：正常生命周期及 owner 索引、不可中断拒绝、激活 Binder 失败后的结束与注销。注册补偿、公开事件失败、结束异常覆盖与 `Clear` 部分完成按源码核对，未新增专项用例；未验证 Unity、并发或项目恢复。

2026-11-30 仅静态核对上述公共契约、策略与 Binder 装配及既有断言，未重新运行测试。
