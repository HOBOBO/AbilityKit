using System;
using System.Reflection;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Core.Eventing;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Console;
using AbilityKit.Demo.Moba.Console.Battle.Config;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.EntityManager;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Protocol.Moba.StateSync;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Smoke;

[Collection("Moba rollback allocation measurements")]
public sealed class MobaSummonPruneAllocationTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Summon_prune_preserves_owner_order_and_reuses_buffers(bool discardHalf)
    {
        var summons = new MobaSummonService();
        var owners = Assert.IsType<Dictionary<int, List<int>>>(typeof(MobaSummonService)
            .GetField("_summonsByRootOwner", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(summons));
        var sources = Assert.IsType<Dictionary<int, SummonSourceContext>>(typeof(MobaSummonService)
            .GetField("_sourceBySummonActorId", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(summons));
        var confirmed = new HashSet<int>();
        var tracked = new List<int>(32);
        var expected = new List<int>();
        for (var id = 32; id > 0; id--)
            if (!discardHalf || id % 2 == 0)
            {
                confirmed.Add(id);
                expected.Add(id);
            }
        void Run()
        {
            tracked.Clear();
            owners[100] = tracked;
            for (var id = 32; id > 0; id--)
            {
                tracked.Add(id);
                sources[id] = default;
            }
            summons.PruneRollbackActors(confirmed);
        }
        for (var index = 0; index < 256; index++) Run();
        var start = System.GC.GetAllocatedBytesForCurrentThread();
        for (var index = 0; index < 1024; index++) Run();
        var allocated = System.GC.GetAllocatedBytesForCurrentThread() - start;
        output.WriteLine($"Summon prune half={discardHalf}: {allocated / 1024.0:F2} B/op");
        Assert.Equal(expected, owners[100]);
        Assert.True(confirmed.SetEquals(sources.Keys));
        summons.PruneRollbackActors(System.Array.Empty<int>());
        Assert.Empty(owners);
        Assert.Empty(sources);
        Assert.Equal(0, allocated);
    }
}

public sealed class MobaSummonRollbackTests
{
    [Fact]
    public void Rollback_prunes_unpublished_predicted_summon_spawn_snapshot()
    {
        var summons = new MobaSummonService();
        var snapshots = new MobaActorSpawnSnapshotService();
        SetPrivateField(summons, "_spawnSnapshots", snapshots);
        var sources = Assert.IsType<System.Collections.Generic.Dictionary<int, SummonSourceContext>>(
            typeof(MobaSummonService).GetField("_sourceBySummonActorId", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(summons));
        sources.Add(99, default);
        snapshots.Enqueue(new MobaActorSpawnSnapshotEntry { NetId = 99, Kind = (int)SpawnEntityKind.Summon, Code = 7 });

        summons.PruneRollbackActors(System.Array.Empty<int>());

        Assert.False(snapshots.TryGetSnapshot(default, out _));
    }

    [Fact]
    public void Summon_post_spawn_event_failure_reclaims_registered_entity()
    {
        var bootstrapper = new ConsoleBattleBootstrapper(BattleStartConfig.CreateDefault());
        try
        {
            bootstrapper.Initialize();
            bootstrapper.Start();
            for (var i = 0; i < 8 && bootstrapper.Context.EcsWorld == null; i++)
            {
                bootstrapper.Tick();
            }
            bootstrapper.SetupBattle();
            for (var i = 0; i < 10; i++)
            {
                bootstrapper.Tick();
            }

            var services = bootstrapper.RuntimeServices;
            Assert.NotNull(services);
            Assert.True(services.TryResolve<MobaActorRegistry>(out var registry) && registry != null);
            Assert.True(services.TryResolve<MobaEntityManager>(out var entities) && entities != null);
            Assert.True(services.TryResolve<MobaSummonService>(out var summons) && summons != null);

            var casterActorId = FindCasterActorId(registry);
            Assert.True(casterActorId > 0, "No summon caster was found.");
            Assert.True(registry.TryGet(casterActorId, out var caster) && caster != null);

            SetPrivateField(summons, "_eventBus", new ThrowingEventBus());

            var spawnPosition = caster.transform.Value.Position + Vec3.Forward;
            var forward = Vec3.Forward;
            var sourceContext = default(SummonSourceContext);
            Assert.False(summons.TrySummon(casterActorId, summonId: 1, in spawnPosition, in forward,
                in sourceContext, out var failedSummonActorId));
            Assert.Equal(0, summons.ActiveCount);
            Assert.Empty(FindSummonActorIds(registry));
            Assert.Empty(FindSummonActorIds(entities));
            Assert.True(services.TryResolve<MobaActorSpawnSnapshotService>(out var spawnSnapshots) && spawnSnapshots != null);
            if (spawnSnapshots.TryGetSnapshot(new FrameIndex(100000), out var snapshot))
            {
                var entries = MobaActorSpawnSnapshotCodec.Deserialize(snapshot.Payload);
                Assert.DoesNotContain(entries, entry => entry.NetId == failedSummonActorId);
            }
        }
        finally
        {
            bootstrapper.Stop();
            bootstrapper.Dispose();
        }
    }

    private static int FindCasterActorId(MobaActorRegistry registry)
    {
        foreach (var entry in registry.Entries)
        {
            var entity = entry.Value;
            if (entity != null && entity.hasTransform && entity.hasTeam)
            {
                return entry.Key;
            }
        }

        return 0;
    }

    private static int[] FindSummonActorIds(MobaActorRegistry registry)
    {
        var ids = new System.Collections.Generic.List<int>();
        foreach (var entry in registry.Entries)
        {
            if (entry.Value != null && entry.Value.hasSummonMeta)
            {
                ids.Add(entry.Key);
            }
        }

        return ids.ToArray();
    }

    private static int[] FindSummonActorIds(MobaEntityManager entities)
    {
        var ids = new System.Collections.Generic.List<int>();
        entities.GetRegisteredActorIds(ids);
        ids.RemoveAll(actorId =>
            !entities.TryGetActorEntity(actorId, out var entity) ||
            entity == null ||
            !entity.hasSummonMeta);
        return ids.ToArray();
    }

    private static void SetPrivateField(object target, string fieldName, object value)
    {
        var field = target.GetType().GetField(
            fieldName,
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        field.SetValue(target, value);
    }

    private sealed class ThrowingEventBus : IEventBus
    {
        public void Publish<TArgs>(EventKey<TArgs> key, in TArgs args)
        {
            throw new InvalidOperationException("Intentional summon post-spawn event failure.");
        }

        public void Publish<TArgs>(EventKey<TArgs> key, in TArgs args, ExecutionControl control)
        {
            throw new InvalidOperationException("Intentional summon post-spawn event failure.");
        }

        public bool HasSubscribers<TArgs>(EventKey<TArgs> key) => false;

        public IDisposable Subscribe<TArgs>(EventKey<TArgs> key, Action<TArgs> handler)
        {
            throw new NotSupportedException();
        }

        public IDisposable Subscribe<TArgs>(EventKey<TArgs> key, Action<TArgs, ExecutionControl> handler)
        {
            throw new NotSupportedException();
        }

        public void Flush()
        {
        }
    }
}
