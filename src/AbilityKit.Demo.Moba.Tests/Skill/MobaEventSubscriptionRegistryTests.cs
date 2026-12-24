using AbilityKit.Ability.Share.Effect;
using AbilityKit.Ability.World.DI;
using AbilityKit.Core.Eventing;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Events.Buff;
using AbilityKit.Demo.Moba.Events.Summon;
using AbilityKit.Demo.Moba.Events.Unit;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Minions;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Buffs.Triggering;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages;
using AbilityKit.Demo.Moba.Triggering;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Runtime.Config.Plans;
using System.Reflection;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Skill;

public sealed class MobaEventSubscriptionRegistryTests
{
    [Fact]
    public void Constructor_UsesGeneratedExactAndPrefixMappings()
    {
        var registry = MobaEventSubscriptionRegistry.CreateGeneratedOnly();
        var declared = typeof(MobaEventSubscriptionRegistry).Assembly.GetTypes()
            .SelectMany(type => type.GetCustomAttributes<MobaTriggerEventAttribute>(inherit: false))
            .Select(mapping => (mapping.EventIdOrPrefix, mapping.ArgsType, mapping.IsPrefix))
            .OrderBy(mapping => mapping.EventIdOrPrefix, StringComparer.Ordinal).ThenBy(mapping => mapping.IsPrefix);
        var actual = registry.EnumerateMappings()
            .OrderBy(mapping => mapping.EventIdOrPrefix, StringComparer.Ordinal).ThenBy(mapping => mapping.IsPrefix);
        Assert.NotEmpty(declared);
        Assert.Equal(declared, actual);
        Assert.True(registry.TryGetArgsType(DamagePipelineEvents.AfterApply, out var exactType));
        Assert.Equal(typeof(DamageResult), exactType);
        Assert.True(registry.TryGetArgsType("skill.generated_manifest_probe", out var prefixType));
        Assert.Equal(typeof(SkillCastContext), prefixType);
    }

    [MobaTriggerEvent("test.external.manifest", typeof(DamageResult), GlobalObjectChannel = true, GlobalPayloadType = typeof(object))]
    [MobaTriggerEvent("test.external.prefix.", typeof(DamageResult), isPrefix: true,
        KnownGlobalObjectEvents = new[] { "test.external.prefix.start" })]
    private sealed class ExternalMapping { }

    /// <summary>
    /// 使用真实启动阶段的工厂，避免构造后再次扫描程序集绕过外部发现开关。
    /// </summary>
    [Fact]
    public void Bootstrap_RespectsDynamicDiscoveryAndKeepsAuthoringIsolated()
    {
        var builder = new WorldContainerBuilder();
        new TargetingAndSkillsStage().Configure(builder);
        using var container = builder.Build();
        using var scope = container.CreateScope();
        var registry = scope.Resolve<MobaEventSubscriptionRegistry>();
        var generated = MobaEventSubscriptionRegistry.CreateGeneratedOnly();
        var includeExternal = AppContext.TryGetSwitch("AbilityKit.Moba.EnableDynamicEventMappingDiscovery", out var enabled) && enabled;
        foreach (var key in new[] { "test.external.manifest", "test.external.prefix.start" })
        {
            Assert.False(generated.TryGetArgsType(key, out _));
            Assert.Equal(includeExternal, registry.TryGetArgsType(key, out var payload));
            if (includeExternal) Assert.Equal(typeof(DamageResult), payload);
        }

        if (!includeExternal)
            Assert.Equal(generated.EnumerateMappings(), registry.EnumerateMappings());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Registration_ExactAndLongestPrefixWinRegardlessOfOrder(bool broadFirst)
    {
        var registry = MobaEventSubscriptionRegistry.CreateGeneratedOnly();
        const string broad = "test.precedence.";
        const string narrow = "test.precedence.narrow.";
        if (broadFirst) registry.RegisterPrefix<int>(broad);
        registry.RegisterPrefix<string>(narrow);
        if (!broadFirst) registry.RegisterPrefix<int>(broad);
        registry.RegisterExact<double>(narrow);
        registry.RegisterExact(narrow, typeof(double));
        registry.RegisterPrefix(narrow, typeof(string));
        var error = Assert.Throws<InvalidOperationException>(() => registry.RegisterPrefix<bool>(narrow));
        Assert.Contains(narrow, error.Message);
        Assert.Equal(3, registry.EnumerateMappings().Count(item => item.EventIdOrPrefix.StartsWith(broad, StringComparison.Ordinal)));
        Assert.True(registry.TryGetArgsType(narrow, out var exact));
        Assert.Equal(typeof(double), exact);
        Assert.True(registry.TryGetArgsType(narrow + "event", out var specific));
        Assert.Equal(typeof(string), specific);
        Assert.True(registry.TryGetArgsType(broad + "event", out var general));
        Assert.Equal(typeof(int), general);
        Assert.False(registry.TryGetArgsType("TEST.precedence.narrow.event", out _));
    }

    [Fact]
    public void ExplicitDiscovery_AddsExternalBindingsOnlyToTheRequestedRegistry()
    {
        var registry = MobaEventSubscriptionRegistry.CreateGeneratedOnly();
        const string key = "test.external.manifest";
        const string prefixedKey = "test.external.prefix.start";
        Assert.False(registry.TryGetArgsType(key, out _));
        Assert.False(registry.TryGetArgsType(prefixedKey, out _));
        registry.DiscoverAndRegister(typeof(ExternalMapping).Assembly);
        var firstPass = registry.EnumerateMappings().ToArray();
        registry.DiscoverAndRegister(typeof(ExternalMapping).Assembly);
        Assert.Equal(firstPass, registry.EnumerateMappings());
        Assert.True(registry.TryGetArgsType(key, out var argsType));
        Assert.Equal(typeof(DamageResult), argsType);
        Assert.True(registry.TryGetArgsType(prefixedKey, out var prefixArgsType));
        Assert.Equal(typeof(DamageResult), prefixArgsType);
        Assert.Equal((typeof(DamageResult), typeof(DamageResult)), MobaTriggerEventCatalog.ResolveGlobalSubscription(key, argsType));
        Assert.Equal((typeof(DamageResult), typeof(DamageResult)), MobaTriggerEventCatalog.ResolveGlobalSubscription(prefixedKey, prefixArgsType));
        Assert.False(MobaGeneratedEventMappingManifest.IsKnownPrefixEvent(prefixedKey));
        Assert.False(MobaEventSubscriptionRegistry.CreateGeneratedOnly().TryGetArgsType(key, out _));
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

        Assert.True(MobaGeneratedEventMappingManifest.IsKnownPrefixEvent(eventName));
        Assert.True(registry.TryGetArgsType(eventName, out var mappedType));
        Assert.Equal(payloadType, mappedType);
    }

    [Fact]
    public void ProjectCatalog_DoesNotTreatCompatibilityNamesOrDynamicInstancesAsFixedPublishers()
    {
        var mappings = DeclaredMappings();
        var knownEvents = mappings.SelectMany(DeclaredKnownEvents);
        Assert.NotEmpty(knownEvents);
        Assert.All(knownEvents, eventName =>
            Assert.True(MobaGeneratedEventMappingManifest.IsKnownPrefixEvent(eventName), eventName));
        Assert.All(mappings.Where(mapping => !mapping.IsPrefix), mapping =>
            Assert.False(MobaGeneratedEventMappingManifest.IsKnownPrefixEvent(mapping.EventIdOrPrefix), mapping.EventIdOrPrefix));
        Assert.False(MobaGeneratedEventMappingManifest.IsKnownPrefixEvent(AreaTriggering.Events.Stay));
        Assert.False(MobaGeneratedEventMappingManifest.IsKnownPrefixEvent("skill.generated_manifest_probe"));

        var registry = new MobaEventSubscriptionRegistry();
        var buffEffect = MobaBuffTriggering.Events.WithEffect(MobaBuffTriggering.Events.Apply, 17);
        var summonByOwner = MobaSummonTriggering.Events.SpawnedByOwner(42);
        Assert.False(MobaGeneratedEventMappingManifest.IsKnownPrefixEvent(buffEffect));
        Assert.False(MobaGeneratedEventMappingManifest.IsKnownPrefixEvent(summonByOwner));
        Assert.True(registry.TryGetArgsType(buffEffect, out var buffPayload));
        Assert.Equal(typeof(BuffEventArgs), buffPayload);
        Assert.True(registry.TryGetArgsType(summonByOwner, out var summonPayload));
        Assert.Equal(typeof(SummonEventPayload), summonPayload);
    }

    [Fact]
    public void ProjectCatalog_ConfirmsOnlyDeclaredFixedEventNames()
    {
        var registry = MobaEventSubscriptionRegistry.CreateGeneratedOnly();
        var declarations = DeclaredMappings();
        Assert.Equal(registry.EnumerateMappings(), MobaTriggerEventCatalog.EnumerateDeclaredMappings());

        foreach (var declaration in declarations)
        {
            var eventNames = declaration.IsPrefix ? DeclaredKnownEvents(declaration) : new[] { declaration.EventIdOrPrefix };
            foreach (var eventName in eventNames)
            {
                Assert.True(registry.TryGetArgsType(eventName, out var expected));
                Assert.Equal(expected, MobaTriggerEventCatalog.ResolveConfirmedEventType(eventName));
            }

            if (!declaration.IsPrefix) continue;
            var dynamicName = declaration.EventIdOrPrefix + "__unconfirmed_contract_probe__";
            Assert.True(registry.TryGetArgsType(dynamicName, out _));
            Assert.Null(MobaTriggerEventCatalog.ResolveConfirmedEventType(dynamicName));
        }

        registry.DiscoverAndRegister(typeof(ExternalMapping).Assembly);
        Assert.True(registry.TryGetArgsType("test.external.manifest", out _));
        Assert.Null(MobaTriggerEventCatalog.ResolveConfirmedEventType("test.external.manifest"));
        Assert.Null(MobaTriggerEventCatalog.ResolveConfirmedEventType("test.external.prefix.start"));
        Assert.Null(MobaTriggerEventCatalog.ResolveConfirmedEventType(null));
        Assert.Null(MobaTriggerEventCatalog.ResolveConfirmedEventType(string.Empty));
    }

    [Theory]
    [InlineData(ProjectileTriggering.Events.Hit, MobaTriggerPublication.TypedOnly)]
    [InlineData(MobaSkillTriggering.Events.CastStart, MobaTriggerPublication.IncludesObject)]
    [InlineData(DamagePipelineEvents.AfterApply, MobaTriggerPublication.IncludesObject)]
    public void ProjectCatalog_Exposes_generated_publication_capabilities(string eventName, MobaTriggerPublication expected)
    {
        Assert.True(MobaTriggerEventCatalog.TryGetPublication(eventName, out var publication));
        Assert.Equal(expected, publication);
    }

    [Fact]
    public void ProjectCatalog_Does_not_infer_publication_for_unlisted_prefix_instances()
    {
        Assert.False(MobaTriggerEventCatalog.TryGetPublication(
            MobaSkillTriggering.Events.CastStart + ".unlisted", out _));
    }

    [Fact]
    public void ProjectCatalog_PreservesGlobalObjectChannelsAndActualPayloads()
    {
        var registry = MobaEventSubscriptionRegistry.CreateGeneratedOnly();
        var expectedObjectEvents = new Dictionary<string, Type>
        {
            [MobaUnitTriggering.Events.Spawn] = typeof(UnitEventPayload),
            [MobaUnitTriggering.Events.Despawn] = typeof(UnitEventPayload),
            [MobaUnitTriggering.Events.Die] = typeof(UnitDieEventPayload),
            [DamagePipelineEvents.HealthCommitted] = typeof(MobaHealthChangeResult),
            [HealPipelineEvents.BeforeApply] = typeof(MobaHealTransaction),
            [HealPipelineEvents.AfterApply] = typeof(MobaHealthChangeResult),
            [MobaMinionEvents.BaseDamage] = typeof(MobaMinionBaseDamageEvent),
        };
        var declarations = DeclaredMappings();
        var declaredNames = declarations.SelectMany(mapping => mapping.GlobalObjectChannel
            ? new[] { mapping.EventIdOrPrefix } : mapping.KnownGlobalObjectEvents)
            .Concat(DeclaredPrefixMembers().Where(entry => entry.Member.GlobalObjectChannel).Select(entry => entry.Member.EventName));
        Assert.Equal(expectedObjectEvents.Keys.OrderBy(name => name), declaredNames.OrderBy(name => name));
        foreach (var declaration in declarations)
        {
            var names = declaration.IsPrefix
                ? DeclaredKnownEvents(declaration).Append(declaration.EventIdOrPrefix + "__dynamic_probe__")
                : new[] { declaration.EventIdOrPrefix };
            foreach (var name in names)
            {
                Assert.True(registry.TryGetArgsType(name, out var argsType));
                var expected = expectedObjectEvents.TryGetValue(name, out var payloadType)
                    ? (typeof(object), payloadType) : (argsType, argsType);
                Assert.Equal(expected, MobaTriggerEventCatalog.ResolveGlobalSubscription(name, argsType));
                Assert.Equal(expected.Item2, MobaTriggerEventCatalog.ResolveSubscriptionPayloadType(name, argsType, TriggerPlanScope.Global));
                Assert.Equal(argsType, MobaTriggerEventCatalog.ResolveSubscriptionPayloadType(name, argsType, TriggerPlanScope.OwnerBound));
                Assert.True(MobaTriggerEventCatalog.TryGetPayloadFields(expected.Item2, out _));
            }
        }
        Assert.False(registry.TryGetExactArgsType(MobaUnitTriggering.Events.Spawn, out _));
        Assert.False(registry.TryGetExactArgsType(MobaUnitTriggering.Events.Despawn, out _));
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

    private static MobaTriggerEventAttribute[] DeclaredMappings() => typeof(MobaTriggerEventCatalog).Assembly.GetTypes()
        .SelectMany(type => type.GetCustomAttributes<MobaTriggerEventAttribute>(inherit: false)).ToArray();

    private static IEnumerable<(Type Owner, MobaTriggerPrefixMemberAttribute Member, MobaTriggerEventAttribute Prefix)> DeclaredPrefixMembers()
    {
        foreach (var owner in typeof(MobaTriggerEventCatalog).Assembly.GetTypes())
        foreach (var member in owner.GetCustomAttributes<MobaTriggerPrefixMemberAttribute>(inherit: false))
        {
            var prefix = owner.GetCustomAttributes<MobaTriggerEventAttribute>(inherit: false)
                .Where(mapping => mapping.IsPrefix && member.EventName.StartsWith(mapping.EventIdOrPrefix, StringComparison.Ordinal))
                .OrderByDescending(mapping => mapping.EventIdOrPrefix.Length).First();
            yield return (owner, member, prefix);
        }
    }

    private static IEnumerable<string> DeclaredKnownEvents(MobaTriggerEventAttribute mapping) =>
        mapping.KnownEvents.Concat(mapping.KnownGlobalObjectEvents)
            .Concat(DeclaredPrefixMembers().Where(entry => entry.Prefix.EventIdOrPrefix == mapping.EventIdOrPrefix && mapping.IsPrefix)
                .Select(entry => entry.Member.EventName));

    [Fact]
    public void Domain_generated_prefix_bindings_preserve_known_names_and_prefix_only_resolution()
    {
        var registry = MobaEventSubscriptionRegistry.CreateGeneratedOnly();
        var members = DeclaredPrefixMembers().ToArray();
        Assert.Contains(members, entry => entry.Owner == typeof(MobaSkillTriggering));
        Assert.Contains(members, entry => entry.Owner == typeof(MobaAreaTriggering));
        Assert.Contains(members, entry => entry.Owner == typeof(GameplayTriggerEvents));
        Assert.Contains(members, entry => entry.Owner == typeof(MobaPresentationTriggering));
        Assert.Contains(members, entry => entry.Owner == typeof(MobaUnitTriggering));
        Assert.Contains(members, entry => entry.Owner == typeof(MobaSummonTriggering));
        Assert.Contains(members, entry => entry.Member.EventName == MobaUnitTriggering.Events.Spawn && entry.Member.GlobalObjectChannel);
        Assert.Contains(members, entry => entry.Member.EventName == MobaUnitTriggering.Events.Despawn && entry.Member.GlobalObjectChannel);
        foreach (var (owner, member, prefix) in members)
        {
            var field = owner.GetNestedType("Bound", BindingFlags.NonPublic)!.GetField(member.BindingMember, BindingFlags.Static | BindingFlags.NonPublic)!;
            Assert.NotNull(field);
            Assert.True(field.IsInitOnly);
            Assert.Equal(typeof(MobaBoundTriggerEvent<>).MakeGenericType(prefix.ArgsType), field.FieldType);
            Assert.False(registry.TryGetExactArgsType(member.EventName, out _));
            Assert.True(registry.TryGetArgsType(member.EventName, out var payloadType));
            Assert.Equal(prefix.ArgsType, payloadType);
            Assert.Equal(payloadType, MobaTriggerEventCatalog.ResolveConfirmedEventType(member.EventName));
            Assert.Equal((member.GlobalObjectChannel ? typeof(object) : payloadType, payloadType),
                MobaTriggerEventCatalog.ResolveGlobalSubscription(member.EventName, payloadType));
            var binding = field.GetValue(null);
            Assert.Equal(member.EventName, field.FieldType.GetProperty("Name", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(binding));
            Assert.Equal(TriggeringIdUtil.GetEventEid(member.EventName), field.FieldType.GetProperty("Id", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(binding));
        }
    }

    [Fact]
    public void Domain_generated_bindings_share_exact_mapping_name_and_payload()
    {
        var registry = MobaEventSubscriptionRegistry.CreateGeneratedOnly();
        var owners = typeof(MobaTriggerEventCatalog).Assembly.GetTypes()
            .Where(type => type.GetCustomAttributes<MobaTriggerEventAttribute>(inherit: false).Any(mapping => mapping.BindingMember != null))
            .ToArray();
        Assert.Contains(typeof(DamagePipelineEvents), owners);
        Assert.Contains(typeof(HealPipelineEvents), owners);
        Assert.Contains(typeof(MobaUnitTriggering), owners);
        Assert.Contains(typeof(MobaBuffTriggering), owners);
        Assert.Contains(typeof(MobaMinionEvents), owners);
        Assert.Contains(typeof(AbilityKit.Demo.Moba.Gameplay.Structures.MobaStructureEvents), owners);
        Assert.Contains(typeof(AbilityKit.Demo.Moba.Runtime.Application.Systems.Projectile.MobaProjectileStageTriggerExecutor), owners);
        foreach (var owner in owners)
        {
            var declarations = owner.GetCustomAttributes<MobaTriggerEventAttribute>().Where(mapping => mapping.BindingMember != null).ToArray();
            var bound = owner.GetNestedType("Bound", BindingFlags.NonPublic);
            Assert.NotNull(bound);
            var fields = bound!.GetFields(BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotEmpty(declarations);
            foreach (var declaration in declarations)
            {
                Assert.False(declaration.IsPrefix);
                var field = Assert.Single(fields, candidate => candidate.Name == declaration.BindingMember);
                Assert.True(field.IsInitOnly);
                Assert.Equal(typeof(MobaBoundTriggerEvent<>).MakeGenericType(declaration.ArgsType), field.FieldType);
                Assert.True(registry.TryGetExactArgsType(declaration.EventIdOrPrefix, out var argsType));
                Assert.Equal(declaration.ArgsType, argsType);
                var binding = field.GetValue(null);
                Assert.Equal(declaration.EventIdOrPrefix, field.FieldType.GetProperty("Name", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(binding));
                Assert.Equal(TriggeringIdUtil.GetEventEid(declaration.EventIdOrPrefix), field.FieldType.GetProperty("Id", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(binding));
            }
        }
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

        using var typed = bus.Subscribe(new EventKey<SkillCastContext>(failId), payload =>
            observed.Add(("typed", payload.FailReason)));
        using var untyped = bus.Subscribe(new EventKey<object>(failId), payload =>
            observed.Add(("object", Assert.IsType<SkillCastContext>(payload).FailReason)));

        MobaSkillTriggering.Publish(MobaSkillTriggering.Bound.CastFail, context, "bound");
        Assert.Equal("previous", context.FailReason);
        Assert.Equal(new[] { ("typed", "bound"), ("object", "bound") }, observed);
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
