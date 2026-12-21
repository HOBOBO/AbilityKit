using AbilityKit.Triggering.Runtime.Plan;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [GenerateMobaPlanActionSchema(AbilityKit.Demo.Moba.Systems.TriggeringConstants.Actions.QueryTargetCollection,
        AuthoringDisplayName = "查询目标集合", AuthoringCategory = "Action/Targeting",
        AuthoringDisplayAfter = "result", AuthoringDisplayFields = new[] { "target" })]
    public readonly struct QueryTargetCollectionArgs
    {
        public QueryTargetCollectionArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target")] in MobaActionTargetRequest targetRequest,
            [MobaPlanActionArg(MobaPlanActionArgKind.BlackboardIntegerOutput, 0, true, "result", "collection")] in BlackboardWriteTarget resultTarget)
        {
            TargetRequest = targetRequest;
            ResultTarget = resultTarget;
        }

        public MobaActionTargetRequest TargetRequest { get; }
        public BlackboardWriteTarget ResultTarget { get; }
    }
}
