# Collision Abstractions 文档索引

> 文档类型：使用导航
> 事实基线：2026-11-27；公共查询与生命周期局部核校。

| 阅读目标 | 入口 |
| --- | --- |
| 定位、依赖与安装 | [包入口](../README.md) |
| 注册、查询、过滤与容量边界 | [使用指南](Usage.md) |
| 区分端口缺失、未命中和结果顺序 | [查询能力与排序](Usage.md#查询能力与排序) |
| 排查 Grid 静默漏检 | [Grid 候选截断](Usage.md#grid-候选截断) |
| 核对查询契约 | [ICollisionWorld 与 Naive](../Runtime/Math/CollisionWorld.cs) |
| 核对实际后端选择 | [CollisionWorldFactory](../Runtime/Collision/CollisionWorldFactory.cs) |
| 查看版本历史 | [CHANGELOG](../CHANGELOG.md) |
| 访问旧材料 | [历史说明](../Document/CombatCollision碰撞抽象模块开发设计文档.md) |

旧说明中的 CollisionWorld / CollisionShapes.cs 不作为当前类型入口；本包已有 Grid，不再按“仅抽象、无空间分区”理解。
