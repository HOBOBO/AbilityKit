using AbilityKit.Ability.World.DI;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Share.ECS;
using AbilityKit.Ability.Share.ECS.Entitas;
using AbilityKit.Ability.Share.Effect;
using AbilityKit.Ability.World.Services.Attributes;
using AbilityKit.Attributes.Core;
using AbilityKit.Demo.Moba.Attributes;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.ECS;
using AbilityKit.Effect;
using AbilityKit.Modifiers;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Diagnostics;

public sealed class MobaBattleDiagnosticSnapshotCaptureTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Sample_MissingOrEmptyExplanation_PreservesRawModifier(bool registerExplanation)
    {
        var session = new BattleDiagnosticSessionScope("attribute-test", "world", 1);
        var attributes = new BattleDiagnosticActorAttributeStore(session);
        var registry = new MobaActorRegistry();
        var entity = new ActorContext().CreateEntity();
        var context = new AttributeContext();
        var group = new AttributeGroup("sample", context);
        group.SetBase(MobaAttributeIds.PHYSICS_ATTACK, 20f);
        group.AddModifier(MobaAttributeIds.PHYSICS_ATTACK, ModifierOp.Add, 5f, 77);
        entity.AddAttributeGroup(group, context);
        registry.Register(10, entity);

        var explanations = new EmptyExplanationService();
        var injection = WorldTestInjector.For(new MobaBattleDiagnosticStateSampler(
                registry, new BattleDiagnosticStateStore(session), () => 27, () => 100L))
            .With<IBattleDiagnosticActorAttributeStore>(attributes);
        if (registerExplanation)
            injection.With<IMobaContinuousModifierExplainService>(explanations);
        var sampler = injection.Build();

        Assert.True(sampler.Sample(), sampler.LastSampleError);
        Assert.Equal(27, sampler.LastSuccessfulSampleFrame);
        if (registerExplanation)
            Assert.Equal((10, MobaContinuousModifierTargetKind.Attribute), Assert.Single(explanations.Calls));
        else
            Assert.Empty(explanations.Calls);
        var attribute = Assert.Single(attributes.QueryActorAttributes(1, 27, 10).Items,
            item => item.AttributeId == MobaAttributeIds.PHYSICS_ATTACK.RawId);
        Assert.Equal(20f, attribute.BaseValue);
        Assert.Equal(25f, attribute.FinalValue);
        Assert.Equal(1, attribute.ModifierCount);
        var modifier = Assert.Single(attributes.QueryActorAttributeModifiers(2, 27, 10).Items);
        Assert.Equal(77, modifier.SourceId);
        Assert.False(modifier.HasExplanation);
    }

    private sealed class EmptyExplanationService : IMobaContinuousModifierExplainService
    {
        public List<(int ActorId, int TargetKind)> Calls { get; } = new();

        public IReadOnlyList<MobaContinuousModifierExplainResult> ExplainActiveModifiers(int ownerActorId, int targetKind)
        {
            Calls.Add((ownerActorId, targetKind));
            return Array.Empty<MobaContinuousModifierExplainResult>();
        }

        public IReadOnlyList<MobaContinuousModifierExplainResult> ExplainActiveModifiers(int ownerActorId) =>
            throw new NotSupportedException();

        public IReadOnlyList<MobaContinuousModifierExplainResult> ExplainActiveModifiers(int ownerActorId, int targetKind, int targetId) =>
            throw new NotSupportedException();

        public bool TryExplainModifier(MobaContinuousModifierEntry entry, out MobaContinuousModifierExplainResult result) =>
            throw new NotSupportedException();
    }

    [Fact]
    public void EffectApplication_RoundTripsOnlyTheObservedInstanceAndKeepsUnobservedSourceMissing()
    {
        using var container = CreateBuilder().Build();
        using var scope = container.CreateScope();
        var collector = scope.Resolve<MobaBattleDiagnosticEventCollector>();
        var observer = new MobaEffectApplicationObserver(collector, null, null);
        var provider = new EffectObserverProvider(observer);
        var clock = new FrameTime();
        clock.StepTo(new FrameIndex(5), 0.125f);
        var source = new EntitasUnitFacade(10);
        var firstHost = new EntitasUnitFacade(20);
        var secondHost = new EntitasUnitFacade(30);
        var spec = new GameplayEffectSpec(EffectDurationPolicy.Infinite, 0f, 0f, default, null, null);
        collector.CaptureMode = BattleDiagnosticCaptureMode.Full;
        var first = firstHost.Effects.Apply(spec, new EffectExecutionContext(provider, clock, source, firstHost, 42, firstHost, null));
        collector.CaptureMode = BattleDiagnosticCaptureMode.Events;
        var second = secondHost.Effects.Apply(spec, new EffectExecutionContext(provider, clock, firstHost, secondHost, 77, secondHost, null));
        Assert.Equal(first.Id, second.Id);
        collector.CaptureMode = BattleDiagnosticCaptureMode.Full;
        var effects = new List<BattleDiagnosticActorEffect>();
        Assert.True(MobaBattleDiagnosticStateSampler.TrySampleActorEffects(collector.Scope, 8, 20, firstHost, effects, observer));
        Assert.True(MobaBattleDiagnosticStateSampler.TrySampleActorEffects(collector.Scope, 8, 30, secondHost, effects, observer));
        Assert.True(scope.Resolve<IBattleDiagnosticActorEffectStore>().TryReplaceSnapshot(8, new long[] { 20, 30 }, effects));
        var snapshot = scope.Resolve<IMobaBattleDiagnosticSnapshotCapture>().CaptureSnapshot();
        var json = MobaBattleDiagnosticArtifactCodec.ExportSnapshotToString(snapshot);
        var restored = MobaBattleDiagnosticArtifactCodec.ImportSnapshot(json);
        var captured = Assert.Single(restored.Effects.Items, effect => effect.Application.IsCaptured);
        Assert.Equal(20, captured.ActorId);
        Assert.Equal(5, captured.Application.Frame);
        Assert.Equal(10, captured.Application.SourceActor.RuntimeId);
        Assert.Equal(42, captured.Application.SourceContextId);
        Assert.Contains(restored.Effects.Items, effect => effect.ActorId == 30 && !effect.Application.IsCaptured);
    }

    private sealed class EffectObserverProvider(IEffectApplicationObserver observer) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(IEffectApplicationObserver) ? observer : null;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LocalSession_ActorStoresRemainAvailableRegardlessOfTrace(bool withTrace)
    {
        var builder = CreateBuilder();
        if (withTrace)
            builder.AddModule(new MobaTraceAdapterModule());
        using var container = builder.Build();
        using var scope = container.CreateScope();
        var session = scope.Resolve<IBattleDiagnosticReadOnlySession>();
        var info = session.SessionInfo;
        Assert.Equal(withTrace, info.Supports(BattleDiagnosticCapabilities.Trace));
        Assert.True(info.Supports(BattleDiagnosticCapabilities.ActorAttributes));
        Assert.True(info.Supports(BattleDiagnosticCapabilities.ActorBuffs));
        Assert.True(info.Supports(BattleDiagnosticCapabilities.ActorTags));
        Assert.True(info.Supports(BattleDiagnosticCapabilities.ActorEffects));
        Assert.True(info.Supports(BattleDiagnosticCapabilities.RuntimeObjects));

        var buffs = scope.Resolve<IBattleDiagnosticActorBuffStore>();
        Assert.True(buffs.TryReplaceSnapshot(27, new long[] { 10 }, Array.Empty<BattleDiagnosticActorBuff>()));
        Assert.Equal(buffs.Revision, session.ActorBuffStoreRevision);
        Assert.Equal(BattleDiagnosticQueryPhase.Empty, session.QueryActorBuffs(1, 27, 10).Status.Phase);
    }

    [Fact]
    public void WithoutTraceAdapter_ResolvesAndCapturesEventsWithEmptyTrace()
    {
        using var container = CreateBuilder().Build();
        using var scope = container.CreateScope();
        Assert.False(container.IsRegistered(typeof(IBattleDiagnosticTraceSnapshotSource)));

        var collector = scope.Resolve<MobaBattleDiagnosticEventCollector>();
        collector.CaptureMode = BattleDiagnosticCaptureMode.Events;
        var draft = new MobaBattleDiagnosticEventDraft(
            BattleDiagnosticEventKind.Damage,
            BattleDiagnosticEventChannel.DamageAndHeal);
        Assert.True(scope.Resolve<IMobaBattleDiagnosticEventSink>().TryCollect(in draft));

        var capture = scope.Resolve<IMobaBattleDiagnosticSnapshotCapture>();
        var snapshot = capture.CaptureSnapshot();

        Assert.Same(capture, scope.Resolve<IMobaBattleDiagnosticSnapshotCapture>());
        Assert.Equal(collector.Scope, snapshot.SessionInfo.Scope);
        Assert.Single(snapshot.Events.Events);
        Assert.False(snapshot.SessionInfo.Supports(BattleDiagnosticCapabilities.Trace));
        Assert.Empty(snapshot.Trace.Nodes);
        Assert.Equal(0L, snapshot.Trace.Revision);
        Assert.False(snapshot.Trace.Truncated);
        Assert.True(snapshot.Trace.IsStable);
    }

    [Fact]
    public void WithTraceAdapter_CapturesRegisteredTraceNodes()
    {
        using var container = CreateBuilder().AddModule(new MobaTraceAdapterModule()).Build();
        using var scope = container.CreateScope();
        var registry = scope.Resolve<MobaTraceRegistry>();
        var rootId = registry.CreateObservationRoot(MobaExecutionKind.SkillCast, 501);

        var snapshot = scope.Resolve<IMobaBattleDiagnosticSnapshotCapture>().CaptureSnapshot();

        Assert.True(snapshot.SessionInfo.Supports(BattleDiagnosticCapabilities.Trace));
        Assert.Equal(rootId, Assert.Single(snapshot.Trace.Nodes).ContextId);
        Assert.Equal(registry.Revision, snapshot.Trace.Revision);
    }

    [Fact]
    public void WithTraceSourceFromDifferentSession_RejectsScopeMismatch()
    {
        using var container = CreateBuilder()
            .RegisterExternalInstance<IBattleDiagnosticTraceSnapshotSource>(new MismatchedTraceSource())
            .Build();
        using var scope = container.CreateScope();

        var exception = Assert.Throws<System.Reflection.TargetInvocationException>(
            () => scope.Resolve<IMobaBattleDiagnosticSnapshotCapture>());

        Assert.IsType<ArgumentException>(exception.InnerException);
    }

    private static WorldContainerBuilder CreateBuilder() =>
        new WorldContainerBuilder()
            .AddModule(new AttributeWorldServicesModule(
                WorldServiceProfile.Default,
                new[] { typeof(MobaBattleDiagnosticSnapshotCapture).Assembly },
                new[] { "AbilityKit.Demo.Moba.Services" }))
            .RegisterExternalInstance<IMobaContinuousModifierExplainService>(new EmptyExplanationService())
            .RegisterExternalInstance(new MobaBattleDiagnosticEventCollector(
                new BattleDiagnosticSessionScope("snapshot-test", "world", 1),
                16,
                () => 0,
                () => 0L));

    private sealed class MismatchedTraceSource : IBattleDiagnosticTraceSnapshotSource
    {
        public BattleDiagnosticSessionScope Scope => new("different-session", "different-world", 1);

        public BattleDiagnosticTraceTrackSnapshot CaptureTraceSnapshot() =>
            throw new InvalidOperationException("A mismatched trace source must not be captured.");
    }
}
