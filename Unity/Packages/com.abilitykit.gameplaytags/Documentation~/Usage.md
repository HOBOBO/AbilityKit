# GameplayTags 使用指南

> 文档类型：使用指南
> 适用范围：`com.abilitykit.gameplaytags` 0.1.0 Runtime
> 事实基线：2026-11-27；局部核校目录、匹配、条件和容器。

## 1. 注册与查询

在宿主启动时注册目录，运行时优先用 `TryGetTag` 查询。`RegisterTags` 会补齐父标签并跳过无效名称；`RequestTag` 对有效的未知名称会注册到进程级目录，不是只读查询。不要在仍持有标签、容器或模板时重置目录：旧 Id 没有代际，重注册后可能指向其他标签。

```csharp
using System;
using AbilityKit.GameplayTags;

var manager = GameplayTagManager.Instance;
manager.RegisterTags(new[] { "Example.Control.Stunned", "Example.Control.Silenced" });
if (!manager.TryGetTag("Example.Control", out var control) ||
    !manager.TryGetTag("Example.Control.Stunned", out var stunned) ||
    !manager.TryGetTag("Example.Control.Silenced", out var silenced))
    throw new InvalidOperationException("Tag catalog is incomplete.");

var tags = new GameplayTagContainer(stunned);
var either = new GameplayTagQueryBuilder().RequireTags(stunned, silenced).Build();
var both = new GameplayTagQueryBuilder().RequireTags(stunned).RequireTags(silenced).Build();
if (!stunned.Matches(control) || control.Matches(stunned) || !tags.HasTag(control) ||
    tags.HasTagExact(control) || !either.Matches(tags) || both.Matches(tags))
    throw new InvalidOperationException("Unexpected tag matching result.");

Console.WriteLine("gameplay tag matching contracts passed");
```

## 2. 条件与容器

| 调用 | 当前契约 |
| --- | --- |
| `owned.Matches(query)` / `container.HasTag(query)` | 已持有的子标签匹配祖先查询，反向不成立；也可匹配自身 |
| `HasTagExact` / `Add` / `Remove` | 只查或改显式 Id，不自动写入或删除父标签；重复 `Add` 不计数 |
| `HasAny` / `HasAll` | 查询集为空或 null 时分别为 false / true；可传 `exact: true` |
| `RequireTags(a, b)` / `And(a, b)` | 单次批量调用是 Any；需要同时满足时用两个 `RequireTags` 节点或显式 `IncludeAllTags` |
| `GameplayTagQuery.Matches(container)` | null 按空集合求值；纯 `ExcludeTags` 在空容器上通过。无根 Query 不作限制 |
| `GameplayTagRequirements.IsSatisfiedBy(container)` | null 返回 false；检查禁止项 Any、必需项 All，再检查 Query。`Exact` 不改变附加 Query 运算符 |

Requirements 的单标签重载不传递 `Exact`，且从 Required / Blocked 一侧匹配，不能等同于只有一个元素的容器。`ContinuousTagRequirements.ShouldRemove` 在条件未配置或容器为 null 时返回 false；只配置禁止项时，非 null 的空容器会满足判断。

`GameplayTagContainer.Empty` 是可写的共享实例，不要修改。服务返回的容器也应只读借用；用 `new GameplayTagContainer(liveTags)` 复制独立集合，但这不是目录或来源计数快照。`GameplayTagStackContainer` 按精确 Id 计层，不区分来源。

## 3. 装配与持久化

- `RegisterTagsWithNotification` 只通知本批显式输入中新注册的规范化名称，不通知隐式父节点；监听器在锁外执行，单个监听异常不阻挡其他监听，并发批次不保证通知顺序。
- `GameplayTagConfigLoader.LoadFromData` 由宿主加载器处理，未装加载器时不枚举；`LoadFromNames` 直接注册，跳过空白，遇到其他非法名称可能中断，已注册项不回退。
- `GameplayTagTemplate` 是普通 C# 对象，而非 Unity 资产；编辑器标签目录由 `GameplayTagDatabase` 管理。`DefaultTagSerializer` 按名称读写，反序列化未知名称可能扩展目录。
- `FromNetIndex` 不解析已注册 Id；使用 Manager 的 `GetTagFromNetIndex` 反查。跨进程目录一致性和版本协商由宿主负责。

## 4. 验证范围

2026-11-27 同源 .NET 测试 231 项通过，覆盖层级、容器、查询、需求、模板、计数栈和序列化等局部契约；未单独运行本示例，也未验证 Unity 安装或业务场景。

源码入口：[Manager](../Runtime/GameplayTags/Core/GameplayTagManager.cs)、[Container](../Runtime/GameplayTags/Core/GameplayTagContainer.cs)、[Query](../Runtime/GameplayTags/Core/GameplayTagQuery.cs)、[Requirements](../Runtime/GameplayTags/Core/GameplayTagRequirements.cs)、[服务接口](../Runtime/GameplayTags/Service/Interfaces/IGameplayTagService.cs)。
