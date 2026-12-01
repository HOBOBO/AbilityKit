# SkillLibrary 使用契约与限制

> 文档类型：使用指南
> 适用范围：0.1.0 当前 Runtime；环境与依赖见 [package.json](../package.json)。
> 核校状态：部分核校；派生回填、替换更新、查询视图和失败边界，历史正文未整体刷新。
> 事实基线：2026-11-27；源码、完整本地示例和局部探针，无专属测试工程。

## 目标与前置条件

SkillLibrary 保存主键到技能数据的关系，通过 selector 派生分类 bucket。它不加载配置、不施放技能，也不驱动冷却。安装与命名空间见[包入口](../README.md)。调用方维护数据资源、稳定键与单线程写入入口。

## 完整示例与预期结果

以下完整 Console 示例使用只读分类对象，更新时创建新对象，让 selector 能读取旧、新分类。后加多键索引会回填已有记录。

```csharp
using System;
using System.Linq;
using AbilityKit.Ability.Battle.SkillLibrary;

public static class Program
{
    private sealed class SkillData
    {
        public string School { get; }
        public string[] Tags { get; }
        public SkillData(string school, params string[] tags)
        { School = school; Tags = tags; }
    }

    public static void Main()
    {
        var skills = new SkillLibrary<int, SkillData>();
        var bySchool = skills.CreateDerivedKeyedIndex(d => d.School);
        if (!skills.Add(100, new SkillData("Fire", "damage"))) throw new Exception("添加失败");
        var byTag = skills.CreateDerivedMultiKeyIndex(d => d.Tags);
        if (byTag.Get("damage").Count != 1) throw new Exception("回填失败");
        var fireBefore = bySchool.Get("Fire").ToArray();
        if (!skills.Update(100, new SkillData("Frost", "control"), new SkillUpdate(1, null)))
            throw new Exception("更新失败");
        if (bySchool.Get("Fire").Count != 0 || bySchool.Get("Frost").Count != 1 ||
            byTag.Get("damage").Count != 0 || byTag.Get("control").Count != 1 ||
            fireBefore.Length != 1)
            throw new Exception("索引差分或复制失败");
        if (!skills.TryGet(100, out var data) || data.School != "Frost")
            throw new Exception("主数据不匹配");
        skills.Remove(100);
        if (skills.Count != 0 || byTag.Get("control").Count != 0)
            throw new Exception("删除未清理");
        Console.WriteLine("SkillLibrary: backfill, replace, snapshot, remove OK");
    }
}
```

预期打印末行且不抛异常。示例不修改已提交的数据；数组也由调用方保持只读约定。

## 数据、索引与所有权

| 操作 | 当前行为 |
| --- | --- |
| `Add/Remove` | 重复添加或删除缺失键返回 false；成功先改主字典，再通知索引 |
| `TryGet/Get` | 前者返回是否存在，后者缺键抛 KeyNotFoundException；数据不会克隆 |
| `CreateDerivedKeyedIndex` | 一条数据派生一个分类键 |
| `CreateDerivedMultiKeyIndex` | 一条数据派生多个键；selector 返回 null 等同无分类 |
| `Update` | 先替换主数据，再把 old/new data 交给索引；缺失键返回 false |
| `NotifyUpdated` | 不替换数据；把同一当前对象同时作为 old/new 传入。缺失键不通知 |
| `AddIndex` | 先挂载再遍历已有数据回填；失败可能留下挂载和部分 bucket |
| `RemoveIndex` | 只解除一条匹配登记，不清空或释放旧索引；不要重复挂载同一实例 |

索引保存主键，不复制技能对象。容器没有总 `Clear` 或 `Dispose`；外部资源由原拥有者释放。配置替换时用权威技能记录构建独立 Library，校验主键和派生分类后，在读写安全点一并切换 Library 与索引引用；包不提供原子切换。

## 原地修改的限制

**不能用 NotifyUpdated 修复原地变更的分类。** 两个内建索引都从 old/new data 读取键，没有保存每条技能的旧分类。先原地改成 Frost，old/new 都是 Frost，Fire bucket 就不会移除；多键数组原地修改也会丢失旧集合。此后即便删除主数据，回调仍只看到修改后的分类，旧 bucket 可能残留。

用新对象 `Update` **之前**，必须保留旧对象及其分类集合不变；一旦旧分类已丢失，再替换数据也不能修复原 bucket，应从权威记录重建。`NotifyUpdated` 可供有独立旧值缓存的自定义索引使用，不是对象变更追踪。内建索引也不按 `SkillUpdate.Type` 过滤。

## 查询、比较器与异常

- 分类 `Get` 缺键返回空集合，`TryGet` 失败输出 null。命中返回当前 bucket 视图，不是快照。同键 bucket 清空再建后，旧引用不会刷新；保存结果时复制，需读当前结果时重新查询。`Keys` 也是集合视图，不保证排序。
- 通过技能库工厂创建的单键和多键索引使用与主表相同的主键比较器；等价主键可用于更新或删除。查询结果返回分组当前保存的键表示，不保证统一大小写等显示形式。直接构造的内建索引仍使用默认主键比较器；含自定义主键比较器的库应使用工厂，而不是手动挂载直接构造的索引。
- 每个索引使用自己的分类比较器做查询和更新差分。比较器判定等价的分类保留原分组；真实换键会从旧分组移除技能。主表的 `TKey` 和内建索引的 `TIndexKey` 要求 `notnull`。
- selector 应稳定且无副作用。多键添加或删除时，延迟枚举异常可能留下部分写入。主字典与派生索引不是事务，失败后不要继续提供未校验的查询，也不要通过重复挂载或重试写入补偿；必要时重建新实例。
- 不支持并发读写；遍历结果时不要重入修改。多键更新会建立差分集合，没有零分配承诺。

## 常见问题与迁移

| 现象 | 定位与处理 |
| --- | --- |
| 新旧分类同时查到主键 | 是否原地改了对象或数组；改为替换数据，重建受影响容器 |
| 查到主键却没有主数据 | 索引已失配或持有解除挂载的旧视图；从权威数据重建 |
| 加索引中途失败 | 索引已挂载且部分回填，不要暴露为有效查询入口 |
| 旧说明称自动同步 | 仅指受控 Add/Remove/Update 回调，不表示跟踪任意对象变更 |

## 验证范围与关联文档

2026-11-27 在 Windows / .NET 10 Debug 编译运行完整示例；探针验证了回填失败后仍挂载，以及原地修改后再替换无法清理旧分类。2026-11-28 新增专属回归，覆盖等价分类保留分组、等价主键更新和删除，并接入 `core-stability` 的 `Combat skill library index tests` 步骤。不覆盖完整失败矩阵或宿主重建切换。

源码见 [SkillLibrary](../Runtime/SkillLibrary/SkillLibrary.cs)、[单键索引](../Runtime/SkillLibrary/DerivedKeyedSkillIndex.cs)、[多键索引](../Runtime/SkillLibrary/DerivedMultiKeySkillIndex.cs)及[包内样例](../Runtime/SkillLibrary/SkillLibraryExample.cs)。未运行 Unity、干净 UPM 安装、真实技能执行、热重载、压力或 CI；旧资料见[历史索引](../Document/README.md)。
