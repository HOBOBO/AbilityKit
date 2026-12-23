namespace AbilityKit.Demo.Moba.Services
{
    using AbilityKit.Demo.Moba.Events.Summon;
    using AbilityKit.Demo.Moba.Systems;

    [MobaTriggerEvent("summon.", typeof(SummonEventPayload), isPrefix: true)]
    [MobaTriggerPrefixMember(MobaSummonTriggering.Events.Spawned, nameof(MobaSummonTriggering.Events.Spawned))]
    [MobaTriggerPrefixMember(MobaSummonTriggering.Events.Despawned, nameof(MobaSummonTriggering.Events.Despawned))]
    [MobaTriggerPrefixMember(MobaSummonTriggering.Events.Died, nameof(MobaSummonTriggering.Events.Died))]
    public static partial class MobaSummonTriggering
    {
        public static class Events
        {
            public const string Spawned = "summon.spawn";
            public const string Despawned = "summon.despawn";
            public const string Died = "summon.die";

            public static string SpawnedByOwner(int rootOwnerActorId) => $"summon.spawn.owner.{rootOwnerActorId}";
            public static string DespawnedByOwner(int rootOwnerActorId) => $"summon.despawn.owner.{rootOwnerActorId}";
            public static string DiedByOwner(int rootOwnerActorId) => $"summon.die.owner.{rootOwnerActorId}";
        }

        internal static partial class Bound
        {
            internal static MobaBoundTriggerEvent<SummonEventPayload> SpawnedByOwner(int rootOwnerActorId) => new(Events.SpawnedByOwner(rootOwnerActorId));
            internal static MobaBoundTriggerEvent<SummonEventPayload> DespawnedByOwner(int rootOwnerActorId) => new(Events.DespawnedByOwner(rootOwnerActorId));
            internal static MobaBoundTriggerEvent<SummonEventPayload> DiedByOwner(int rootOwnerActorId) => new(Events.DiedByOwner(rootOwnerActorId));
        }

        public static class Args
        {
            public const string SummonActorId = "summon.actorId";
            public const string SummonId = "summon.id";
            public const string OwnerActorId = "summon.ownerActorId";
            public const string RootOwnerActorId = "summon.rootOwnerActorId";
            public const string Reason = "summon.reason";
        }
    }
}
