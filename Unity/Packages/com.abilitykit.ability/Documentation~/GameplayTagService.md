# GameplayTagService 使用契约

> 文档类型：使用指南
> 适用范围：Ability 包的 `GameplayTagService`，不适用于任意 `IGameplayTagService` 实现。
> 事实基线：2026-11-27；局部核校来源计数、容器借用、模板和清理。

## 1. 装配与写入

使用 `AbilityKit.Ability.Tags.GameplayTagService` 实现 `AbilityKit.GameplayTags.IGameplayTagService`，按 World 作用域装配并初始化。通过模板 Id 应用前还需注册并可解析 `ITagTemplateRegistry`。服务不是全局单例。使用有效标签、正数 `ownerId` 和非零 `GameplayTagSource`；由宿主为需要独立撤销的来源分配不同身份，并在撤销时复用同一身份。

| 操作 | 数据与通知 |
| --- | --- |
| `AddTag` | 为 `(owner, tag, source)` 加一；同源重复调用也加一。显式标签由无到有时发布 Added |
| `RemoveTag` | 只减指定来源的一次引用；该来源未持有则返回 false。最后一个引用移除后才发布 Removed |
| `ApplyTemplate` | 可选检查 Requirements，先按 `RemoveTags` 清除这些标签的全部来源，再按传入来源处理 `GrantTags`；同一标签可同时出现在该次 Delta 的 Added 和 Removed 中 |
| `RemoveTemplate` | 按 `RemoveTags` 清除全部来源。source 用于有效性检查和事件归因，不限定被删除的引用；不会撤回 `GrantTags` |
| `ClearOwner` | 先移除该 Owner 的登记与引用；存在显式标签时，以 `GameplayTagSource.System` 发出一次聚合 Removed |
| `Dispose` | 清理所有 Owner 登记，不发布 Delta |

模板不是对称租约。要按来源撤销，记录每次成功的 `AddTag` 并用同一来源调用 `RemoveTag`，不要用 `RemoveTemplate` 替代。

## 2. 查询与通知

- `HasTag(ownerId, tag, exact: ...)` 不创建 Owner 状态。`GetTags` 对正数 Owner 懒创建并返回内部可变容器，无效 Owner 返回 null。将返回值视为只读借用；需要留存时复制集合，复制不保留来源计数。
- `ClearOwner` 解除登记，不就地修改旧容器，后续 `GetTags` 可创建空状态。`TagEffectRouter` 在分发前取当前容器，因此清理通知也可能重新创建空状态。不要用旧引用代表当前 Owner。
- `TagsChanged` 在写入后同步调用。直接订阅者抛错可阻止后续订阅者收到通知，但不会回滚状态。`TagEffectRouter` 隔离自己订阅者的异常，但不为订阅列表做快照。宿主应串行访问服务，不在分发中修改订阅关系或重入写同一 Owner。

## 3. 验证范围

本轮对照 [GameplayTagService](../Runtime/Ability/Tags/GameplayTagService.cs) 和 [TagEffectRouter](../Runtime/Ability/Tags/TagEffectRouter.cs)。`.NET` 聚焦测试 2 项通过，覆盖来源引用边沿及 `ClearOwner` 聚合事件；模板、可变别名和回调异常按源码核对，未运行 Unity 或完整 Ability 套件。
