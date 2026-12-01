# 同步事件契约

> 文档类型：包使用契约 · 2026-11-27 部分核校：同步分发、`once` 重入、载荷释放及失败路径；未重验跨包或 Unity 接入。

源码统一位于 `Runtime/Eventing`，命名空间保持 `AbilityKit.Core.Eventing`。事件通道由整数标识与参数静态类型共同区分；字符串名称先通过 `StableStringIdRegistry` 映射为稳定 V1 标识，因此字符串入口与对应整数入口共享通道。

`EventDispatcher.cs` 管理通道登记、发布入口和参数释放；同一类型的 `EventDispatcher.Channel.cs` 承载私有通道、监听器排序及快照分发，不引入第二套派发实现。

## 作用域与调用顺序

`EventDispatcher` 在发布线程同步执行回调，优先级较高者先执行，同优先级保持注册顺序。它不保证线程安全；订阅、退订、发布和清空由单一所有者管理，或在整个操作外同步。`GlobalEventDispatcher` 共享进程实例，不自动提供战斗世界、场景或测试隔离。

多监听器发布使用当次快照。回调中增删订阅只改变之后取得的监听列表，随后发起的嵌套发布立即看到变更。旧快照已选中的项不会因退订或 `Clear()` 失效；需要阻止尚未执行的业务逻辑，应在回调中检查所有者是否有效。旧退订句柄不会误删重新创建的订阅。

`once` 限制的是该订阅项最多进入回调一次，不保证由外层发布先触发，也不等待回调成功。监听项在调用前从实时列表移除，再标记已执行；内层先消费的项会被外层旧快照跳过。回调抛出异常后也不重试。普通回调仍可嵌套发布，分发器没有全局递归深度保护。

## 参数所有权与失败行为

`Publish` 默认启用 `autoReleaseArgs`。整数入口和非 `null` 字符串入口在 `finally` 尝试处理参数，即使没有监听器；字符串解析失败也会进入外层的释放流程。字符串内部委托整数入口时关闭内层释放，不会因这种转接释放两次。

| 参数情况 | 行为 |
|---|---|
| 实现 `IDisposable` | 调用 `Dispose`，隔离其异常，不再尝试对象池归还 |
| 非空且未实现 `IDisposable` | `Pools.TryRelease` 只查全局作用域，不搜索独立或命名池，也不验证当前借用权。成功即结束，抛错则传播，不走兜底 |
| 全局归还返回 `false` 且实现 `IPoolable` | 调用 `OnPoolRelease` 并隔离其异常，不表示已进入某个对象池 |
| 其他参数 | 不额外处理 |

处理器异常会被隔离，后续监听器继续执行；接口不返回处理成功结果。全局池归还抛错发生在收尾阶段，不回滚已运行的监听器，不应重发事件。归还是否可以重试取决于失败阶段，参见 [对象池失败边界](Pooling.md#生命周期与失败边界)。字符串订阅或注册入口拒绝空引用名称，但允许空字符串；字符串发布入口遇到空引用名称时直接返回，参数仍由调用方持有，不会自动释放。

### 局部池与共享载荷

载荷来自局部池、由其他模块拥有，或会被多次/嵌套发布时，由一处所有者负责收尾。各层发布都显式传 `autoReleaseArgs: false`，在全部同步调用结束后由原所有者归还一次。以下片段在已有 `dispatcher` 和原池 `pool` 的方法中使用；若监听器转发同一载荷，内层也必须关闭自动释放：

```csharp
using (var lease = pool.GetPooled())
{
    dispatcher.Publish("sample.before", lease.Value, autoReleaseArgs: false);
    dispatcher.Publish("sample.after", lease.Value, autoReleaseArgs: false);
}
```

监听器不接管归还权，不应跨帧保留参数引用；需要延迟处理时先复制必要数据。不要让内层默认释放仍被外层其他监听器使用的载荷。

## 订阅句柄与键值

`IEventSubscription` 只提供幂等的 `Unsubscribe`，不继承 `IDisposable`，也不负责释放回调目标。所有者卸载时应显式退订。

`EventKey.cs` 声明带运行时参数类型的非泛型键；`EventKey.Generic.cs` 声明 `EventKey<TArgs>`，在类型参数中表达参数类型。二者保留各自的构造和相等语义。字符串键与整数键不因显示内容相同而相等；默认结构值不等同于显式构造的零值整数键。其 `GetHashCode` 只适用于运行时集合，不是持久化或协议标识。

当前分发器接收字符串或整数事件标识，参数类型通过泛型调用隔离；键值类型的存在不表示分发器提供以键值类型为参数的发布或订阅重载。

## 最小示例

```csharp
using AbilityKit.Core.Eventing;

var dispatcher = new EventDispatcher();
var lastValue = 0;
var subscription = dispatcher.Subscribe<int>(
    "sample.value",
    value => lastValue = value);
try
{
    dispatcher.Publish("sample.value", 7, autoReleaseArgs: false);
}
finally
{
    subscription.Unsubscribe();
}
```

发布队列、线程切换、跨网络传输、持久化、世界生命周期及具体事件目录由所属模块负责。准入及兼容规则见 [Core 边界](CoreBoundary.md)。
