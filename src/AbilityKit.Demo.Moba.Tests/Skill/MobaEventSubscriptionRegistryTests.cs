using AbilityKit.Ability.World.DI;
using AbilityKit.Core.Eventing;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Events.Buff;
using AbilityKit.Demo.Moba.Events.Summon;
using AbilityKit.Demo.Moba.Events.Unit;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Buffs.Triggering;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Triggering;
using AbilityKit.Triggering.Eventing;
using System.Reflection;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Skill;

public sealed class MobaEventSubscriptionRegistryTests
{
    [Fact]
    public void Constructor_UsesGeneratedExactAndPrefixMappings()
    {
        AppContext.SetSwitch("AbilityKit.Moba.DisableEventMappingReflectionFallback", true);
        try
        {
            var registry = new MobaEventSubscriptionRegistry();

            Assert.True(registry.TryGetArgsType(DamagePipelineEvents.AfterApply, out var exactType));
            Assert.Equal(typeof(DamageResult), exactType);
            Assert.True(registry.TryGetArgsType("skill.generated_manifest_probe", out var prefixType));
            Assert.Equal(typeof(SkillCastContext), prefixType);

            var declaredMappings = typeof(MobaTriggerEventAttribute).Assembly
                .GetTypes()
                .SelectMany(type => type.GetCustomAttributes<MobaTriggerEventAttribute>(inherit: false))
                .ToArray();
            Assert.NotEmpty(declaredMappings);
            foreach (var mapping in declaredMappings)
            {
                var eventId = mapping.IsPrefix
                    ? mapping.EventIdOrPrefix + "generated_manifest_probe"
                    : mapping.EventIdOrPrefix;
                Assert.True(registry.TryGetArgsType(eventId, out var mappedType), eventId);
                Assert.Equal(mapping.ArgsType, mappedType);
            }
        }
        finally
        {
            AppContext.SetSwitch("AbilityKit.Moba.DisableEventMappingReflectionFallback", false);
        }
    }

    [Theory]
    [InlineData(MobaSkillTriggering.Events.BasicAttackLaunched, typeof(SkillCastContext))]
    [InlineData(MobaAreaTriggering.Delay, typeof(AreaEventArgs))]
    [InlineData(MobaAreaTriggering.Tick, typeof(AreaEventArgs))]
    [InlineData(MobaAreaTriggering.Expire, typeof(AreaEventArgs))]
    [InlineData(GameplayTriggerEvents.TimeExpired, typeof(GameplayLifecycleEventArgs))]
    [InlineData(MobaUnitTriggering.Events.Respawn, typeof(UnitEventPayload))]
    [InlineData(MobaSummonTriggering.Events.Died, typeof(SummonEventPayload))]
    [InlineData(MobaPresentationTriggering.Events.Play, typeof(PresentationEventArgs))]
    [InlineData(MobaPresentationTriggering.Events.Stop, typeof(PresentationEventArgs))]
    public void ProjectCatalog_ListsFixedPublishersThatUsePrefixBindings(string eventName, Type payloadType)
    {
        var registry = new MobaEventSubscriptionRegistry();

        Assert.Contains(eventName, MobaTriggerEventCatalog.PrefixBoundEvents);
        Assert.True(registry.TryGetArgsType(eventName, out var mappedType));
        Assert.Equal(payloadType, mappedType);
    }

    [Fact]
    public void ProjectCatalog_DoesNotTreatCompatibilityNamesOrDynamicInstancesAsFixedPublishers()
    {
        var prefixBoundEvents = MobaTriggerEventCatalog.PrefixBoundEvents;
        var mappings = typeof(MobaTriggerEventCatalog).GetCustomAttributes<MobaTriggerEventAttribute>();
        var exactNames = mappings.Where(mapping => !mapping.IsPrefix).Select(mapping => mapping.EventIdOrPrefix);

        Assert.Equal(prefixBoundEvents.Count, prefixBoundEvents.Distinct(StringComparer.Ordinal).Count());
        Assert.Empty(prefixBoundEvents.Intersect(exactNames, StringComparer.Ordinal));
        Assert.DoesNotContain(MobaAreaTriggering.Stay, prefixBoundEvents);
        Assert.DoesNotContain(TriggeringConstants.Events.OnBuffAdded, prefixBoundEvents);

        var registry = new MobaEventSubscriptionRegistry();
        var buffEffect = MobaBuffTriggering.Events.WithEffect(MobaBuffTriggering.Events.Apply, 17);
        var summonByOwner = MobaSummonTriggering.Events.SpawnedByOwner(42);
        Assert.DoesNotContain(buffEffect, prefixBoundEvents);
        Assert.DoesNotContain(summonByOwner, prefixBoundEvents);
        Assert.True(registry.TryGetArgsType(buffEffect, out var buffPayload));
        Assert.Equal(typeof(BuffEventArgs), buffPayload);
        Assert.True(registry.TryGetArgsType(summonByOwner, out var summonPayload));
        Assert.Equal(typeof(SummonEventPayload), summonPayload);
    }

    [Fact]
    public void ProjectCatalog_PreservesExplicitExtensionsAndSpecialUnitPayloads()
    {
        var registry = new MobaEventSubscriptionRegistry();
        registry.RegisterPrefix<int>("skill.cast.");
        registry.RegisterExact<string>(MobaSkillTriggering.Events.CastFail);
        registry.RegisterPrefix<string>("unit.hero.");

        Assert.True(registry.TryGetArgsType(MobaSkillTriggering.Events.CastStart, out var narrowedType));
        Assert.Equal(typeof(int), narrowedType);
        Assert.True(registry.TryGetArgsType(MobaSkillTriggering.Events.CastFail, out var extendedExactType));
        Assert.Equal(typeof(string), extendedExactType);
        Assert.True(registry.TryGetArgsType(MobaUnitTriggering.Events.Die, out var deathType));
        Assert.Equal(typeof(UnitDieEventPayload), deathType);
        Assert.True(registry.TryGetArgsType(MobaUnitTriggering.Events.HeroTakedown, out var takedownType));
        Assert.Equal(typeof(HeroTakedownEventPayload), takedownType);
    }

    [Fact]
    public void BuffEvents_PreserveLegacyKeysPayloadAndOrderAcrossConfigInstances()
    {
        var bus = new EventBus();
        var publisher = new BuffEventPublisher(bus);
        const int effectA = 42;
        const int effectB = 17;
        const int buffId = 100;
        var effectEvent = MobaBuffTriggering.Events.WithEffect(MobaBuffTriggering.Events.Apply, effectA);
        var replacementEvent = MobaBuffTriggering.Events.WithEffect(MobaBuffTriggering.Events.Apply, effectB);
        var removeEvent = MobaBuffTriggering.Events.WithEffect(MobaBuffTriggering.Events.Remove, effectB);
        var received = new List<(string Channel, string Name, int Effect)>();

        IDisposable SubscribeTyped(string name) => bus.Subscribe(
            new EventKey<BuffEventArgs>(StableStringId.Get("event:" + name)),
            payload => received.Add(("typed", payload.EventId, payload.EffectId)));

        using var apply = SubscribeTyped(MobaBuffTriggering.Events.Apply);
        using var addEffect = SubscribeTyped(effectEvent);
        using var replacement = SubscribeTyped(replacementEvent);
        using var remove = SubscribeTyped(MobaBuffTriggering.Events.Remove);
        using var removeEffect = SubscribeTyped(removeEvent);
        using var untyped = bus.Subscribe(new EventKey<object>(StableStringId.Get("event:" + effectEvent)), payload =>
        {
            var buffArgs = Assert.IsType<BuffEventArgs>(payload);
            received.Add(("object", buffArgs.EventId, buffArgs.EffectId));
        });

        var buff = new BuffMO(new BuffDTO { Id = buffId, OnAddEffects = [effectA, 0, effectA], OnRemoveEffects = [effectB] });
        var replacementBuff = new BuffMO(new BuffDTO { Id = buffId, OnAddEffects = [effectB] });
        publisher.PublishApplyOrRefresh(buff, 1, 2, 3f, null);
        publisher.PublishAddEffects(buff, 1, 2, null);
        publisher.PublishRemove(buff, 1, 2, null, default);
        publisher.PublishAddEffects(replacementBuff, 1, 2, null);

        Assert.Equal(new[]
        {
            ("typed", MobaBuffTriggering.Events.Apply, 0),
            ("typed", effectEvent, effectA), ("object", effectEvent, effectA),
            ("typed", effectEvent, effectA), ("object", effectEvent, effectA),
            ("typed", MobaBuffTriggering.Events.Remove, 0), ("typed", removeEvent, effectB),
            ("typed", replacementEvent, effectB),
        }, received);
    }

    [Fact]
    public void SkillPublish_PreservesLegacyKeyOrderAndTemporaryFailReason()
    {
        var bus = new EventBus();
        var context = new SkillCastContext { WorldServices = new EventBusResolver(bus), FailReason = "previous" };
        var observed = new List<(string Channel, string Reason)>();
        var failId = StableStringId.Get("event:skill.cast.fail");
        var customId = StableStringId.Get("event:skill.test.custom");

        using var typed = bus.Subscribe(new EventKey<SkillCastContext>(failId), payload =>
            observed.Add(("typed", payload.FailReason)));
        using var untyped = bus.Subscribe(new EventKey<object>(failId), payload =>
            observed.Add(("object", Assert.IsType<SkillCastContext>(payload).FailReason)));
        using var custom = bus.Subscribe(new EventKey<SkillCastContext>(customId), payload =>
            observed.Add(("custom", payload.FailReason)));

        MobaSkillTriggering.Publish(MobaSkillTriggering.Bound.CastFail, context, "bound");
        Assert.Equal("previous", context.FailReason);
        MobaSkillTriggering.Publish("skill.test.custom", context, "extension");
        Assert.Equal("previous", context.FailReason);
        Assert.Equal(new[] { ("typed", "bound"), ("object", "bound"), ("custom", "extension") }, observed);
    }

    [Fact]
    public void RegisterExact_RejectsConflictingDuplicate()
    {
        var registry = new MobaEventSubscriptionRegistry();
        registry.RegisterExact("test.duplicate", typeof(int));

        Assert.Throws<InvalidOperationException>(() =>
            registry.RegisterExact("test.duplicate", typeof(string)));
    }

    private sealed class EventBusResolver(IEventBus eventBus) : IWorldResolver
    {
        public object Resolve(Type serviceType) => serviceType == typeof(IEventBus) ? eventBus : null!;
        public T Resolve<T>() => TryResolve<T>(out var instance) ? instance : default!;

        public bool TryResolve(Type serviceType, out object instance)
        {
            instance = Resolve(serviceType);
            return instance != null;
        }

        public bool TryResolve<T>(out T instance)
        {
            if (Resolve(typeof(T)) is T typed)
            {
                instance = typed;
                return true;
            }

            instance = default!;
            return false;
        }
    }
}
