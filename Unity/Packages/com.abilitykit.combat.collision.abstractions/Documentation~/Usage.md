# Collision Abstractions 使用指南

> 文档类型：使用指南
> 适用范围：0.1.0 当前 Runtime；环境与依赖见 [package.json](../package.json)。
> 核校状态：部分核校；2026-11-27 复核碰撞体所有权、可选能力、查询结果与 Grid 容量，验证范围见文末。
> 事实基线：2026-11-27 公共查询契约；可运行示例保留 2026-11-25 的验收证据。

## 目标与前置条件

逻辑世界接收局部 ColliderShape 与世界 Transform3，返回 ColliderId / RaycastHit。调用方管理业务实体映射、更新和删除。方向使用单位向量，距离与形状采用一致世界尺度。安装、依赖及命名空间见[包入口](../README.md)。

## 完整示例与预期结果

以下完整 Console 示例对 Naive 和 Grid 执行同样的注册、射线、重叠与删除操作。对象中心在 X=5、半径为 1，最近命中距离约为 4。

```csharp
using System;
using System.Collections.Generic;
using AbilityKit.Combat.Collision;
using AbilityKit.Core.Mathematics;

public static class Program
{
    public static void Main()
    {
        foreach (var kind in new[] { BroadphaseType.Naive, BroadphaseType.Grid })
        {
            using var service = new CollisionService(new CollisionWorldOptions
            { BroadphaseType = kind, GridCellSize = 4f, InitialCapacity = 64 });
            var world = service.World;
            var transform = new Transform3(new Vec3(5, 0, 0), Quat.Identity, Vec3.One);
            var shape = ColliderShape.CreateSphere(Vec3.Zero, 1f);
            var id = world.Add(transform, shape, layerId: 1);
            var filter = new LayerFilter(1 << 1);
            var ray = new Ray3(Vec3.Zero, Vec3.Right);
            if (!world.Raycast(ray, 10f, filter, out var hit) ||
                hit.Collider != id || Math.Abs(hit.Distance - 4f) > 0.001f)
                throw new Exception("射线结果不符合预期");
            var results = new List<ColliderId>();
            var sphere = new Sphere(new Vec3(5, 0, 0), 2f);
            var added = world.OverlapSphere(sphere, filter, results);
            if (added != 1 || results.Count != 1 || results[0] != id)
                throw new Exception("重叠查询失败");
            results.Clear(); // 查询追加结果；复用列表前自行清空。
            if (world.OverlapSphere(sphere, LayerFilter.None, results) != 0)
                throw new Exception("空过滤器失效");
            if (!world.Remove(id) || world.UpdateTransform(id, transform))
                throw new Exception("删除后仍可更新");
            if (world.Raycast(ray, 10f, filter, out _)) throw new Exception("删除后仍命中");
            Console.WriteLine($"Collision {kind}: register, raycast, overlap, remove OK");
        }
    }
}
```

预期打印 Naive、Grid 各一行且不抛异常。例子显式 Remove 后释放服务，Dispose 不代替 Collider 生命周期清理。

## 生命周期与查询输出

| 入口 | 当前契约 |
| --- | --- |
| `Add(transform, localShape, layerId)` | 保存局部形状与世界变换；不要烘焙世界坐标后再次传非单位变换 |
| `UpdateTransform/Shape/Layer`、`Update` | 更新已有碰撞体；`Update` 同时更新变换和局部形状，不改变层；无效或已删除 ID 返回 `false` |
| `Remove` | 返回是否成功，不发业务事件；ID 从 1 递增、不复用、不跨世界通用 |
| `Raycast` | 返回参与检测的候选中的最近命中；未命中时 `false` 且 `hit = default` |
| `OverlapSphere` | 追加至调用方 List，返回本次新增数量；`null` 列表抛 `ArgumentNullException` |
| `IColliderBoundsSource.CopyColliderBounds` | 追加保守中心/半径描述，不是完整几何或业务身份快照 |
| `CollisionService.Dispose` | 当前无清理动作；世界也没有统一 Dispose/Clear 接口 |

注册时保存 `(所属世界, ColliderId)` 与业务对象的映射，在查询前显式同步变换、形状和层。Naive 直接读保存的值；Grid 的变换或形状更新也会同步广相登记，层更新只影响后续过滤。移除后清除业务映射和旧 ID 引用；`Dispose` 不执行这一流程，重建世界也不能沿用旧 ID。

### 查询能力与排序

`ICollisionWorld` 只保证基础 `Raycast` 和 `OverlapSphere`。Naive/Grid 都实现 `ISphereSweepCollisionWorld`、`IOrientedBoxSweepCollisionWorld` 和 `IShapeOverlapCollisionWorld`；对注入的世界用 `is` 检查所需端口。**端口缺失不是一次查询未命中。** 支持端口但返回 `false` 或 `0`，也不应因此改用另一种几何；只有业务明确允许近似时，才为不支持的端口设计并声明回退。`IColliderBoundsSource` 与 `ICollisionWorldDebugView` 也是独立的可选能力，不是业务快照。

射线与 OBB 扫掠在遇到等距候选时保留遍历中先命中的一项；球扫掠在内置 Naive/Grid 中选择最小 ColliderId（Naive 按 ID 顺序扫描，Grid 显式比较 ID）。单结果 API 不提供自行重排等距候选的机会。重叠查询仅按遍历顺序追加，不保证按距离或 ID 排序；需要选择第一项时，在本次有效结果上执行显式业务排序。更换后端或在 Grid 中移动对象，均可能改变未定义排序的结果次序。

`ColliderShape` 支持 Sphere、Aabb、Capsule、OBB。`OverlapShape` 支持 XZ 圆、扇形、矩形、环形，用碰撞体中心与近似半径判定，不能当作完整三维精确相交。

Sphere/Capsule 半径及 OBB 半尺寸使用缩放最大绝对分量保守处理；AABB 变换后重建保守包围盒。球扫掠的 Capsule 分支使用近似，不承诺所有形状精确 CCD。

## 过滤与后端选择

**LayerFilter 与层矩阵分开管理。** IncludeMask=0 表示不限制层；ExcludeMask 优先排除；LayerFilter.None 排除全部。IgnoredColliders 保存 int 数组引用并线性搜索，查询中不要修改数组。

掩码为 int，虽然层号校验接受 0–63，`1 << layer` 会令 32–63 与 0–31 冲突。当前应把查询层限定为 0–31。64×64 CollisionLayerMatrix 不能消除冲突；Raycast / Overlap / Sweep 不自动读取矩阵。源层关系和敌我资格由调用方明确判断。

| 选择 | 实际实现与约束 |
| --- | --- |
| 默认 / Naive | NaiveCollisionWorld，线性扫描历史 Entry；可作小规模对照 |
| Grid | GridCollisionWorld；CellSize > 0，InitialCapacity 为初始容量，查询缓冲随 Entry 容量扩展 |
| DynamicAabbTree | 工厂仍返回 Grid；树数据结构存在不等于 tree-backed world 已交付 |

### Grid 候选截断

2026-12-03 修复：Entry 扩容时查询缓冲同步扩展，覆盖全部已分配 ColliderId，避免层过滤前的候选被初始容量截断。超过初始容量后单位候选遮掉障碍的回归用例已纳入 MOBA 碰撞合同测试。此前固定缓冲的限制是历史行为。

按最坏查询覆盖范围和候选密度配置 Grid，用代表性数据对照 Naive。负 Z 的 Cell Key 符号扩展还可能导致键冲突，坐标范围、密度和性能预算须独立验证。

`GridBroadphase.Query` 在首次访问顺序下去重，最多写入 `min(maxResults, results.Length)` 条候选，容量不足时返回该顺序的前缀。碰撞体跨格迁移时可复用有上限的空格桶缓存；格子覆盖范围未变化时不改写桶。密集重叠仍可能让 Grid 访问大量候选，不应只按碰撞体总数选用后端。

### 可选完整形状捕获

内置 Naive/Grid 实现 `ICollisionShapeSnapshotSource`。在世界线程且无并发修改时，
`CaptureShapes(includeMask, destination)` 按原 ColliderId 升序追加完整局部形状、Transform3 和层，
返回所选层的单调修订；调用方负责清空或管理 destination。修订覆盖增删、形状、变换及换层，
同值更新不增加修订，两次采样间改回原值仍能检测。`CaptureQueryOptions()` 返回独立后端构造选项。

这不是帧历史、Actor 快照或层关系快照，也不自动重建任何业务对象。宿主负责序列化、预算、
同次权威状态绑定和失效区间；空结果与不支持接口不同。掩码沿原 LayerFilter 语义（0 为不限制），
仍应限定层 0–31。捕获不依赖 DebugView，关闭同步预测不需要调用捕获。

## 常见问题与运行边界

| 现象 | 定位与处理 |
| --- | --- |
| 改矩阵后射线仍命中 | 查询只按 LayerFilter；明确目标层掩码，或上层判断源/目标关系 |
| 结果越来越多 | List 由查询方持有，复用前 Clear |
| Grid 结果少于 Naive | 检查候选上限、变换同步和空间配置，不能直接当作无碰撞 |
| 移动后仍命中旧位置 | 框架不读 Unity Transform，宿主必须 Update |
| 等距命中顺序不同 | 核对具体 API；球扫掠使用最小 ID，其它查询不要以遍历顺序代替业务优先级 |

世界与 Grid 共享查询缓存没有线程安全或重入承诺，在单一逻辑线程同步/查询。几何层不负责积分、伤害或业务有效性；确定性数学内核不等于全后端、跨平台或全部业务顺序已验证。

## 验证范围与关联文档

2026-11-27 在 Windows / .NET 10 Debug 执行 `core-stability` 的 `Combat collision deterministic query tests` 单步，26 项通过，覆盖选定几何原语、定点射线和扫掠。后端能力、等距/追加顺序、过滤前截断以及更新与释放责任按源码核对，不计作专项测试。2026-11-25 的完整示例与限制探针为历史证据，本次未重跑。

源码：[世界/Naive](../Runtime/Math/CollisionWorld.cs)、[Grid](../Runtime/Collision/GridCollisionWorld.cs)、[过滤器](../Runtime/Collision/LayerFilter.cs)、[工厂](../Runtime/Collision/CollisionWorldFactory.cs)。未执行 Unity GUI/Player、干净 UPM 安装、完整业务、跨平台比对、压力预算或 CI，旧正文见[历史说明](../Document/CombatCollision碰撞抽象模块开发设计文档.md)。
