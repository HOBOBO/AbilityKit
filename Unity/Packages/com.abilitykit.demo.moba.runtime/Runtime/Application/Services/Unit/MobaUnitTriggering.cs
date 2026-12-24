namespace AbilityKit.Demo.Moba.Services
{
    using AbilityKit.Demo.Moba.Events.Unit;
    using AbilityKit.Demo.Moba.Systems;

    [MobaTriggerEvent("unit.", typeof(UnitEventPayload), isPrefix: true)]
    [MobaTriggerPrefixMember(MobaUnitTriggering.Events.Spawn, nameof(MobaUnitTriggering.Events.Spawn), GlobalObjectChannel = true, Publication = MobaTriggerPublication.IncludesObject)]
    [MobaTriggerPrefixMember(MobaUnitTriggering.Events.Despawn, nameof(MobaUnitTriggering.Events.Despawn), GlobalObjectChannel = true, Publication = MobaTriggerPublication.IncludesObject)]
    [MobaTriggerPrefixMember(MobaUnitTriggering.Events.Respawn, nameof(MobaUnitTriggering.Events.Respawn), Publication = MobaTriggerPublication.IncludesObject)]
    [MobaTriggerEvent(MobaUnitTriggering.Events.Die, typeof(UnitDieEventPayload), GlobalObjectChannel = true, BindingMember = nameof(MobaUnitTriggering.Events.Die))]
    [MobaTriggerEvent(MobaUnitTriggering.Events.HeroTakedown, typeof(HeroTakedownEventPayload), BindingMember = nameof(MobaUnitTriggering.Events.HeroTakedown))]
    public static partial class MobaUnitTriggering
    {
        public static class Events
        {
            public const string Spawn = "unit.spawn";
            public const string Despawn = "unit.despawn";
            public const string Die = "unit.die";
            public const string HeroTakedown = "unit.hero.takedown";
            public const string Respawn = "unit.respawn";
        }

        public static class Args
        {
            public const string ActorId = "unit.actorId";
            public const string Team = "unit.team";
            public const string MainType = "unit.mainType";
            public const string UnitSubType = "unit.subType";
            public const string OwnerPlayerId = "unit.ownerPlayerId";
        }
    }
}
