# Combat Targeting 使用指南

> 文档类型：使用指南
> 适用范围：`com.abilitykit.combat.targeting` 0.1.0，Runtime 与 .NET 10 镜像
> 核校状态：部分核校；查询装配、排序、租约和失败语义见第 3–5 节
> 事实基线：2026-11-27

## 1. 目标与前置条件

目标是从宿主提供的中性 ID 流中筛选目标。宿主负责 ID 与世界映射、候选索引、位置坐标约定、阵营/资格、时序和跨帧有效性。本包不依赖具体实体系统；EntityId 只携带 ulong，不含 registry 或 generation。

版本、Unity 与依赖见 [package.json](../package.json)，安装及命名空间见[包 README](../README.md)。Rule/Scorer 中 Vec2 是包内中性二维值，不是 UnityEngine.Vector2；宿主自行决定二维平面，例如 Unity 世界的 XZ。

## 2. 完整示例：圆内最近两个目标

下面是完整 Console 程序。示例的 FixedCandidates / Positions 是本地适配器，不是包内置类型。结果为 2、3，距离评分返回负距离平方，因此默认降序是最近优先。预期输出 `targeting query contracts passed`。

```csharp
using System;
using System.Collections.Generic;
using AbilityKit.Battle.SearchTarget;
using AbilityKit.Battle.SearchTarget.Rules;
using AbilityKit.Battle.SearchTarget.Scorers;
using AbilityKit.Battle.SearchTarget.Selectors;

internal static class Program
{
    private static void Main()
    {
        SearchQuery query;
        using (var builder = SearchPipelineBuilder.Create())
        {
            builder.From(new FixedCandidates());
            builder.Filter(new ExcludeEntityRule(new EntityId(1)));
            builder.Filter(new CircleShapeRule(Vec2.Zero, 5));
            builder.ScoreBy(new DistanceToEntityScorer(new EntityId(1)));
            builder.Select(new StreamingTopKByScoreSelector());
            builder.Take(2);
            query = builder.Build();
        }

        var engine = new TargetSearchEngine();
        var context = TargetingPool.RentContext();
        try
        {
            context.PositionProvider = new Positions();
            var ids = new List<EntityId> { new EntityId(99) };
            engine.SearchIds(in query, context, ids);
            Require(ids.Count == 2 && ids[0].Value == 2 && ids[1].Value == 3);
            // 另一个重载返回池化结果，必须在本租约内消费。
            using (var pooled = engine.SearchIds(in query, context))
            {
                Require(pooled.Ids.Count == 2 && pooled.Ids[0].Value == 2);
            }
        }
        finally { TargetingPool.Release(context); }
        Console.WriteLine("targeting query contracts passed");
    }
    private static void Require(bool value)
    {
        if (!value) throw new InvalidOperationException("Targeting example failed.");
    }
    private sealed class FixedCandidates : ICandidateProvider
    {
        public void ForEachCandidate<TConsumer>(in SearchQuery query, SearchContext context,
            ref TConsumer consumer) where TConsumer : struct, ICandidateConsumer
        {
            for (int id = 1; id <= 4; id++) consumer.Consume(new EntityId(id));
        }
    }
    private sealed class Positions : IPositionProvider
    {
        public bool TryGetPosition(EntityId entity, out Vec2 position)
        {
            switch (entity.Value)
            {
                case 1: position = Vec2.Zero; return true;
                case 2: position = new Vec2(1, 0); return true;
                case 3: position = new Vec2(3, 0); return true;
                case 4: position = new Vec2(9, 0); return true;
                default: position = default(Vec2); return false;
            }
        }
    }
}
```

## 3. 查询、租约与失败

| 边界 | 使用契约 |
| --- | --- |
| Builder | `Build` 复制规则和排序项序列，不重置或归还 Builder；由调用方 `Dispose`。可变 `ref struct` 即使不能装箱也可以复制，构建中不要保留、继续使用或分别释放多个副本 |
| Query | 列表结构独立于 Builder，Provider/Rule/Scorer/Selector 实例浅共享。把 `Rules` / `Orders` 当作只读，不将其转回数组写入；复用时保持策略及其依赖有效 |
| Context | 每笔并发或重入查询独占；框架能力用 PositionProvider / EntityKeyProvider / SearchStats 属性注入，没有通用 SetService |
| 扩展数据 | 静态持有 SearchContextKey<T>，用 SetData / TryGetData；按键实例隔离，名称只诊断，值类型仍可能装箱 |
| 调用方 List | SearchIds 先 Clear，再写本次结果；调用者拥有列表，不能并发共享或跨下一次查询保存视图 |
| 池化 Result | 用 `using` / `Dispose`；`Ids` 是实时只读视图，`Clear` 会反映到视图，归还后视图断开并变空。不能继续使用旧结果或已经取得的枚举器；需要持有结果就在归还前用 `CopyTo` 复制（先清空目标列表） |
| 池化 Context | 用 `try/finally` 归还或用 `Dispose`。归还后旧引用既不能读取也不能再次释放：重新租出的同一实例没有为旧引用保留独立代际 |

引擎不封装业务异常为 Result 状态，Provider、Rule、Scorer、Selector、Mapper 或基础统计回调异常会传播。只有详细诊断 `OnDecision` 的异常被隔离，见[运行时手册的统计契约](Manual.md#可选统计默认不启用)。内部租约在 `finally` 归还，调用方仍要清理自己的 Context 并丢弃可能部分写入的列表。

直接调用引擎时，无 Provider 得到空结果；通过 `TargetQueryDatabase.TrySearchIds` 时，未注册、工厂返回 false 或工厂给出的查询缺 Provider 都返回 false。目录列表重载在参数非 null 后先清空输出，池化重载在返回 false 时结果为 null；正常执行但未命中返回 true（空列表或仍需释放的空结果）。工厂与执行抛出的异常不会被目录转换为 false。

无位置服务或候选位置缺失时 Circle/Sector 不匹配。距离评分缺位置返回负无穷；要排除缺位置候选，显式加 `RequireHasPositionRule`。映射重载先选 ID，再按顺序映射，跳过映射失败且不补选；统计的是映射前的 ID 结果数。

## 4. 排序、去重与扩展路径

`ScoreBy` 清掉此前所有排序项再设主项，`ThenScoreBy` 追加，`OrderByScoreAscending` / `OrderByScoreDescending` 只改主项方向。`*ById` 查找不到组件时保留已有配置，不等于清除，也不能当配置校验。引擎默认排序和内置 Top-K 按各项方向作字典序比较，最后按稳定键升序；所有分数和键均相同则不承诺相对顺序。距离评分为负距离平方，降序才是最近优先。

默认保留重复；选择 `DistinctCandidatesByEntityKey` 后，同键保留第一个通过规则且各项评分均非 NaN 的候选，不按最高分替换，即使该代表最终没有入选。键默认是 `EntityId.Value`；自定义键也影响集合组合及同分排序。正负无穷仍参与排序。

`Take(0)` 表示不限，负值被拒绝。正 K 配合 `IStreamingTopKByScoreSelector` 才走融合路径，且不调用 Selector 回调；普通自定义 Selector 读取完整、未预排序的合格命中，Writer 仅限制写出数并忽略无效 ID，不替它排序、去重或验证命中成员。`Take` 不限制候选遍历。完整成本、目录和注册表契约见[运行时手册](Manual.md)。

CircleShapeRule、SectorShapeRule 和 DistanceToEntityScorer 已实现；旧文档中的 OrientedRectShapeRule、Resolved*Rule2D 和参考系解析器不是本包当前 API。矩形或动态几何由项目实现 ITargetRule，动态查询可由 ITargetQueryFactory 基于 Context 构建。按[组合示例](Examples.md)组织，不把包外 Entitas/EntityManager 适配器当运行时依赖。

## 5. 验证范围与维护

2026-11-27 对照 [Builder](../Runtime/SearchTarget/Pipeline/SearchPipelineBuilder.cs)、[Query](../Runtime/SearchTarget/Queries/SearchQuery.cs)、[目录](../Runtime/SearchTarget/Queries/TargetQueryDatabase.cs)、[Engine](../Runtime/SearchTarget/Execution/TargetSearchEngine.cs)、[Context](../Runtime/SearchTarget/Execution/SearchContext.cs)和[Result](../Runtime/SearchTarget/Execution/SearchResult.cs)。同源 .NET 契约测试 79 项通过，本页示例保留 2026-11-25 的运行证据，本轮未单独复跑。

2026-11-28 在独立 Unity 2022.3.62f1 Editor 项目中使用本地 UPM 归档执行了构建器与两种 Top-K 的消费探针；该探针不等同于复跑本页完整示例。未验证注册表安装、Unity Player、真实世界/空间索引、跨端确定性、性能预算或完整 gate/CI。返回[文档导航](README.md)。
