using AbilityKit.Core.Mathematics;
using Xunit;

namespace AbilityKit.Combat.Collision.Abstractions.Tests;

public sealed class GridBroadphaseTests
{
    [Fact]
    public void Dense_multicell_query_deduplicates_in_first_visit_order_and_truncates_safely()
    {
        var grid = new GridBroadphase();
        var spanning = new Aabb(new Vec3(3, 3, 3), new Vec3(5, 5, 5));
        var ids = Enumerable.Range(1, 300).Select(index => 2_000 - index * 17).ToArray();
        foreach (var id in ids) grid.Update(id, spanning);

        var small = new int[5];
        Assert.Equal(3, grid.Query(spanning, small, 3));
        Assert.Equal(ids[..3], small[..3]);
        Assert.Equal(small.Length, grid.Query(spanning, small, int.MaxValue));
        Assert.Equal(ids[..small.Length], small);
        Assert.Equal(0, grid.Query(spanning, [], 3));

        var all = new int[ids.Length + 1];
        Assert.Equal(ids.Length, grid.Query(spanning, all, all.Length));
        Assert.Equal(ids, all[..ids.Length]);
    }

    [Fact]
    public void Reused_empty_bucket_does_not_leak_stale_colliders_after_move_remove_or_clear()
    {
        var grid = new GridBroadphase();
        var start = new Aabb(new Vec3(1, 1, 1), new Vec3(2, 2, 2));
        var destination = new Aabb(new Vec3(5, 1, 1), new Vec3(6, 2, 2));
        var results = new int[2];

        grid.Update(1, start);
        grid.Update(1, destination);
        Assert.Equal(0, grid.Query(start, results, results.Length));
        Assert.Equal(1, grid.Query(destination, results, results.Length));
        Assert.Equal(1, results[0]);

        grid.Remove(1);
        grid.Update(2, start);
        Assert.Equal(0, grid.Query(destination, results, results.Length));
        Assert.Equal(1, grid.Query(start, results, results.Length));
        Assert.Equal(2, results[0]);

        grid.Clear();
        Assert.Equal(0, grid.Query(start, results, results.Length));
        grid.Update(1, destination);
        Assert.Equal(1, grid.Query(destination, results, results.Length));
        Assert.Equal(1, results[0]);
    }
}
