using AbilityKit.Demo.Moba.Events.Summon;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [GenerateMobaPlanActionSchema("remove_summon", AuthoringDisplayName = "移除召唤物", AuthoringCategory = "Action/Summon")]
    public readonly struct RemoveSummonArgs
    {
        public readonly int SummonId;
        public readonly int SummonActorId;
        public readonly int RootOwnerActorId;
        public readonly bool RemoveAll;
        public readonly SummonDespawnReason Reason;
        public readonly MobaActionTargetRequest TargetRequest;

        public RemoveSummonArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "summon_id", "summonid", "id", AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.SummonSemanticId)] int summonId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "summon_actor_id", "summonactorid", "actor_id", "actorid")] int summonActorId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "root_owner_actor_id", "rootowneractorid", "owner_actor_id", "owneractorid", "owner_id", "ownerid")] int rootOwnerActorId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 1, false, "remove_all", "removeall", "all")] bool removeAll,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)SummonDespawnReason.ManualRemove, false, "reason", "despawn_reason", "despawnreason", ValidateEnum = false, AuthoringNumericEnum = true)] SummonDespawnReason reason,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false)] in MobaActionTargetRequest targetRequest)
        {
            SummonId = summonId;
            SummonActorId = summonActorId;
            RootOwnerActorId = rootOwnerActorId;
            RemoveAll = removeAll;
            Reason = reason;
            TargetRequest = targetRequest;
        }
    }
}
