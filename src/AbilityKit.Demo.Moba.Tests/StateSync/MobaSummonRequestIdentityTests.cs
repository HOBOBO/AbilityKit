using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.StateSync;

[Collection("Moba rollback allocation measurements")]
public sealed class MobaSummonCodecTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static MobaSummonRollbackProvider CreateProvider(bool withActors)
    {
        var service = new MobaSummonService();
        if (withActors)
        {
            var entries = new MobaSummonRollbackEntry[8];
            for (var index = 0; index < entries.Length; index++)
                entries[index] = new MobaSummonRollbackEntry(100, 100, 8 - index, default, default);
            service.RestoreRollbackState(new MobaSummonRollbackState(entries, [], []));
        }
        for (var actor = 8; actor > 0; actor--)
        {
            var identity = new MobaSummonInputIdentity(actor, 3, 0x100000001L + actor, 44);
            var ticket = service.ReserveInputRequest(in identity);
            service.RejectInputRequest(in ticket);
        }
        return new MobaSummonRollbackProvider(service, new MobaActorRegistry(), new MobaSkillCastRuntimeService());
    }

    [Fact]
    public void V2_layout_is_stable_and_failed_reads_do_not_pollute_the_next_operation()
    {
        var provider = CreateProvider(true);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(2);
        writer.Write(8);
        for (var actor = 1; actor <= 8; actor++)
        {
            writer.Write(100); writer.Write(100); writer.Write(actor);
            writer.Write(new byte[173]);
        }
        for (var section = 0; section < 2; section++)
        {
            writer.Write(8);
            for (var actor = 1; actor <= 8; actor++)
            {
                writer.Write(actor); writer.Write(3); writer.Write(0x100000001L + actor);
                writer.Write(44); writer.Write(1);
                if (section == 0) { writer.Write(false); writer.Write(0); writer.Write(44); }
            }
        }
        var expected = stream.ToArray();
        var payload = provider.Export(default);
        Assert.Equal(expected, payload);
        Assert.Throws<EndOfStreamException>(() => provider.ValidateImport(default, payload[..^1]));
        Assert.Throws<InvalidOperationException>(() => provider.ValidateImport(default, [.. payload, 0]));
        payload[^4] = 0;
        Assert.Throws<InvalidOperationException>(() => provider.ValidateImport(default, payload));
        provider.ValidateImport(default, expected);
        Assert.Equal(expected, provider.Export(default));
    }

    [Fact]
    public void Warm_codec_allocates_only_the_owned_export_array()
    {
        var provider = CreateProvider(true);
        var journal = CreateProvider(false);
        var payload = provider.Export(default);
        var requests = journal.Export(default);
        const int iterations = 1024;
        static long Measure(Action action)
        {
            for (var index = 0; index < 256; index++) action();
            var before = System.GC.GetAllocatedBytesForCurrentThread();
            for (var index = 0; index < iterations; index++) action();
            return System.GC.GetAllocatedBytesForCurrentThread() - before;
        }
        var owned = Measure(() => System.GC.KeepAlive(new byte[payload.Length]));
        var export = Measure(() => System.GC.KeepAlive(provider.Export(default)));
        var validate = Measure(() => provider.ValidateImport(default, payload));
        var import = Measure(() => journal.Import(default, requests));
        output.WriteLine($"Summon codec B/op: owned={owned / iterations}, export={export / iterations}, validate={validate / iterations}, journal import={import / iterations}");
        Assert.Equal(owned, export);
        Assert.Equal(0, validate);
        Assert.Equal(0, import);
        Assert.Equal(requests, journal.Export(default));
    }
}

public sealed class MobaSummonRequestIdentityTests
{
    [Fact]
    public void Rejected_request_is_cached_per_ordinal_and_restored_with_summon_state()
    {
        var service = new MobaSummonService();
        var identity = new MobaSummonInputIdentity(12, 3, 91, 44);
        var first = service.ReserveInputRequest(in identity);
        service.RejectInputRequest(in first);

        Assert.True(service.TryGetInputRequestResult(in first, out var accepted, out var actorId));
        Assert.False(accepted);
        Assert.Equal(0, actorId);

        var checkpoint = service.CaptureRollbackState();
        var second = service.ReserveInputRequest(in identity);
        Assert.Equal(2, second.Ordinal);
        service.RejectInputRequest(in second);

        service.RestoreRollbackState(checkpoint);
        Assert.True(service.TryGetInputRequestResult(in first, out accepted, out actorId));
        Assert.False(accepted);
        Assert.Equal(0, actorId);
        var replayed = service.ReserveInputRequest(in identity);
        Assert.Equal(second.Ordinal, replayed.Ordinal);
        Assert.False(service.TryGetInputRequestResult(in replayed, out _, out _));
    }

    [Fact]
    public void Pipeline_context_rollback_preserves_originating_input_identity()
    {
        var identity = new MobaSummonInputIdentity(12, 3, 91, 44);
        var request = new SkillCastRequest(98123, 2, 12, 0, Vec3.Zero, Vec3.Forward,
            null, null, null, null, summonInputIdentity: identity);
        var original = new SkillPipelineContext();
        original.Initialize(new object(), request);

        var checkpoint = original.CaptureRollbackState();
        var restored = new SkillPipelineContext();
        restored.Initialize(new object(), request);
        restored.RestoreRollbackState(checkpoint);

        Assert.Equal(identity, restored.SummonInputIdentity);
        Assert.True(restored.TryGetExecutionSnapshot(out var snapshot));
        Assert.Equal(identity, snapshot.SummonInputIdentity);
    }

    [Fact]
    public void Trigger_snapshot_mutations_preserve_input_identity()
    {
        var identity = new MobaSummonInputIdentity(12, 3, 91, 44);
        var snapshot = new MobaTriggerExecutionSnapshot(EffectContextKind.Skill,
            12, 0, 701, 701, 701, 1, 98123, 44).WithSummonInputIdentity(in identity);

        var updated = snapshot.WithTrigger(2, 98124).WithFrame(45);
        var rebuilt = MobaTriggerExecutionSnapshotBuilder.Create().FromSnapshot(in updated).Build();

        Assert.Equal(identity, rebuilt.SummonInputIdentity);
        Assert.Equal(2, rebuilt.TriggerId);
        Assert.Equal(45, rebuilt.Frame);
    }

    [Fact]
    public void Summon_rollback_payload_restores_request_journal_and_ordinal_allocator()
    {
        var identity = new MobaSummonInputIdentity(12, 3, 91, 44);
        var source = new MobaSummonService();
        var ticket = source.ReserveInputRequest(in identity);
        source.RejectInputRequest(in ticket);
        var sourceProvider = new MobaSummonRollbackProvider(source, new MobaActorRegistry(),
            new MobaSkillCastRuntimeService());
        var payload = sourceProvider.Export(default);

        var restored = new MobaSummonService();
        var restoredProvider = new MobaSummonRollbackProvider(restored, new MobaActorRegistry(),
            new MobaSkillCastRuntimeService());
        restoredProvider.Import(default, payload);

        Assert.True(restored.TryGetInputRequestResult(in ticket, out var accepted, out var actorId));
        Assert.False(accepted);
        Assert.Equal(0, actorId);
        Assert.Equal(2, restored.ReserveInputRequest(in identity).Ordinal);
    }

    [Fact]
    public void Confirmation_prunes_results_without_resetting_delayed_descendant_ordinals()
    {
        var service = new MobaSummonService();
        var identity = new MobaSummonInputIdentity(12, 3, 91, 44);
        var first = service.ReserveInputRequest(in identity);
        service.RejectInputRequest(in first);

        service.PruneConfirmedRequests(44);
        Assert.False(service.TryGetInputRequestResult(in first, out _, out _));

        var delayedDescendant = service.ReserveInputRequest(in identity);
        Assert.Equal(2, delayedDescendant.Ordinal);
    }
}
