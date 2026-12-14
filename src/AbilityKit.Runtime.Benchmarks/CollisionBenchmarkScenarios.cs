using AbilityKit.Benchmarking;
using AbilityKit.Combat.Collision;
using AbilityKit.Core.Mathematics;

namespace AbilityKit.Runtime.Benchmarks;

internal static class CollisionBenchmarkScenarios
{
    internal static void AddTo(List<IBenchmarkScenario> cases, bool full)
    {
        cases.Add(new CandidateQuery(256, "sparse"));
        cases.Add(new CandidateQuery(256, "dense-one-cell"));
        cases.Add(new CandidateQuery(256, "dense-multi-cell"));
        cases.Add(new GridMove(256, crossesCell: false));
        cases.Add(new GridMove(256, crossesCell: true));
        AddOverlapPair(cases, 256, dense: false);
        AddOverlapPair(cases, 256, dense: true);
        if (full)
        {
            cases.Add(new CandidateQuery(1024, "dense-one-cell"));
            cases.Add(new CandidateQuery(1024, "dense-multi-cell"));
            AddOverlapPair(cases, 1024, dense: true);
        }
    }

    private static void AddOverlapPair(List<IBenchmarkScenario> cases, int count, bool dense)
    {
        cases.Add(new WorldOverlap(count, dense, grid: false));
        cases.Add(new WorldOverlap(count, dense, grid: true));
    }

    private static BenchmarkDescriptor Describe(string name, string operation, int count, string layout, string backend) =>
        new(name, "collision", operation, new Dictionary<string, string>
        {
            [BenchmarkWorkloadDimensions.Scope] = BenchmarkScenarioScopes.Package,
            ["colliders"] = count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["layout"] = layout,
            ["backend"] = backend,
            ["gridCellSize"] = "4"
        });

    private static Vec3 Position(int index) => new(2 + (index % 32) * 8, 2, 2 + (index / 32) * 8);

    private static Aabb Bounds(in Vec3 center, float radius)
    {
        var offset = new Vec3(radius, radius, radius);
        return new Aabb(center - offset, center + offset);
    }

    /// <summary>
    /// 隔离候选收集；密集跨格场景对每个碰撞体访问八次，但只应返回一个 ID。
    /// </summary>
    private sealed class CandidateQuery(int count, string layout) : BenchmarkScenarioBase
    {
        private readonly GridBroadphase _grid = new(poolSize: count);
        private readonly int[] _results = new int[count + 1];
        private readonly int _expected = layout == "sparse" ? 1 : count;
        private readonly Aabb _query = Bounds(layout == "dense-multi-cell" ? new Vec3(4, 4, 4) : Position(0), .5f);
        private long _total;

        public override BenchmarkDescriptor Descriptor { get; } = Describe(
            $"collision-grid-query-{layout}-{count}", "query", count, layout, "grid");

        public override void Setup()
        {
            for (var index = 0; index < count; index++)
                _grid.Update(index + 1, layout == "sparse" ? Bounds(Position(index), .5f) : _query);
        }

        public override void IterationSetup() => _total = 0;

        public override long Execute(int invocationCount)
        {
            for (var index = 0; index < invocationCount; index++)
                _total += _grid.Query(_query, _results, _results.Length);
            if (_total != (long)_expected * invocationCount)
                throw new InvalidOperationException("Unexpected broadphase candidate count.");
            return invocationCount;
        }

        public override void Validate()
        {
            if (_grid.Query(_query, _results, _results.Length) != _expected)
                throw new InvalidOperationException("Unexpected broadphase result size.");
            for (var index = 0; index < _expected; index++)
                if (_results[index] != index + 1)
                    throw new InvalidOperationException("Unexpected broadphase candidate order or duplicate.");
        }

        public override string GetDeterminismDigest() => $"candidates-per-query={_expected};total={_total}";
    }

    /// <summary>
    /// 测量同格更新与跨格更新；每轮在两组坐标之间往返，不将初始建表计入耗时。
    /// </summary>
    private sealed class GridMove(int count, bool crossesCell) : BenchmarkScenarioBase
    {
        private readonly GridBroadphase _grid = new(poolSize: count);
        private readonly Aabb[] _start = new Aabb[count];
        private readonly Aabb[] _end = new Aabb[count];
        private bool _atEnd;

        public override BenchmarkDescriptor Descriptor { get; } = Describe(
            $"collision-grid-update-{(crossesCell ? "cross-cell" : "same-cell")}-{count}", "collider-update", count,
            crossesCell ? "cross-cell" : "same-cell", "grid");

        public override void Setup()
        {
            var delta = new Vec3(crossesCell ? 4 : 1, 0, 0);
            for (var index = 0; index < count; index++)
            {
                _start[index] = Bounds(Position(index), .5f);
                _end[index] = Bounds(Position(index) + delta, .5f);
                _grid.Update(index + 1, _start[index]);
            }
        }

        public override long Execute(int invocationCount)
        {
            for (var iteration = 0; iteration < invocationCount; iteration++)
            {
                _atEnd = !_atEnd;
                var bounds = _atEnd ? _end : _start;
                for (var index = 0; index < count; index++)
                    _grid.Update(index + 1, bounds[index]);
            }
            return (long)invocationCount * count;
        }

        public override void Validate()
        {
            var output = new int[count];
            var current = _atEnd ? _end : _start;
            var previous = _atEnd ? _start : _end;
            for (var index = 0; index < count; index++)
            {
                if (_grid.Query(current[index], output, output.Length) != 1 || output[0] != index + 1 ||
                    (crossesCell && _grid.Query(previous[index], output, output.Length) != 0))
                    throw new InvalidOperationException("Unexpected grid membership after movement.");
            }
        }

        public override string GetDeterminismDigest() => $"colliders={count};end={_atEnd}";
    }

    /// <summary>
    /// 通过完整碰撞世界执行带层过滤的球体重叠；网格和朴素后端使用相同夹具。
    /// </summary>
    private sealed class WorldOverlap(int count, bool dense, bool grid) : BenchmarkScenarioBase
    {
        private readonly ICollisionWorld _world = grid ? new GridCollisionWorld(initialCapacity: count) : new NaiveCollisionWorld();
        private readonly List<ColliderId> _hits = new(count);
        private readonly Sphere _query = new(dense ? new Vec3(4, 4, 4) : Position(0), .5f);
        private readonly LayerFilter _filter = new(1 << 1);
        private readonly int _expected = dense ? (count + 1) / 2 : 1;
        private long _total;

        public override BenchmarkDescriptor Descriptor { get; } = Describe(
            $"collision-world-overlap-{(grid ? "grid" : "naive")}-{(dense ? "dense" : "sparse")}-{count}",
            "overlap", count, dense ? "dense" : "sparse", grid ? "grid" : "naive");

        public override void Setup()
        {
            var shape = ColliderShape.CreateSphere(Vec3.Zero, .5f);
            for (var index = 0; index < count; index++)
            {
                var center = dense ? _query.Center : Position(index);
                _world.Add(new Transform3(center, Quat.Identity, Vec3.One), shape, 1 + index % 2);
            }
        }

        public override void IterationSetup() => _total = 0;

        public override long Execute(int invocationCount)
        {
            for (var index = 0; index < invocationCount; index++)
            {
                _hits.Clear();
                _total += _world.OverlapSphere(_query, _filter, _hits);
            }
            if (_total != (long)_expected * invocationCount)
                throw new InvalidOperationException("Unexpected overlap count.");
            return invocationCount;
        }

        public override void Validate()
        {
            _hits.Clear();
            if (_world.OverlapSphere(_query, _filter, _hits) != _expected || _hits.Count != _expected ||
                !_hits.Select(hit => hit.Value).Order().SequenceEqual(Enumerable.Range(0, _expected).Select(index => index * 2 + 1)))
                throw new InvalidOperationException("Unexpected overlap IDs or layer filtering.");
        }

        public override string GetDeterminismDigest() => $"hits-per-query={_expected};total={_total}";
    }
}
