
namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [MobaPlanActionTraceCandidate(MobaExecutionKind.BuffRemove, "buff_id")]
    [GenerateMobaPlanActionSchema("remove_buff", AuthoringDisplayName = "移除增益效果", AuthoringCategory = "Action/Buff")]
    public readonly struct RemoveBuffArgs
    {
        public readonly int BuffId;
        public readonly int SourceActorId;
        public readonly bool RemoveAll;
        public readonly int TagId;
        public readonly MobaExecutionEndReason Reason;
        public readonly MobaActionTargetRequest TargetRequest;

        public RemoveBuffArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "buff_id", "buffid", "id", AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.BuffSemanticId)] int buffId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "source_actor_id", "sourceactorid", "source_id", "sourceid")] int sourceActorId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 1, false, "remove_all", "removeall", "all", "clear")] bool removeAll,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "tag_id", "tagid", AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.ActiveGameplayTagSemanticId)] int tagId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)MobaExecutionEndReason.Dispelled, false, "reason", "remove_reason", "removereason", ValidateEnum = false, AuthoringNumericEnum = true)] MobaExecutionEndReason reason,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false)] in MobaActionTargetRequest targetRequest)
        {
            BuffId = buffId;
            SourceActorId = sourceActorId;
            RemoveAll = removeAll;
            TagId = tagId;
            Reason = reason;
            TargetRequest = targetRequest;
        }
    }
}
