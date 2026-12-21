namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 声明击杀计分动作的参数，供生成的运行时 Schema 和编辑器复用。
    /// </summary>
    [GenerateMobaPlanActionSchema(AbilityKit.Demo.Moba.Systems.TriggeringConstants.Actions.AwardTeamKillScore,
        AuthoringDisplayName = "英雄击杀计分", AuthoringCategory = "Action/Gameplay")]
    public readonly struct AwardTeamKillScoreArgs
    {
        public readonly int KeyBaseId;
        public readonly double Points;

        /// <summary>
        /// 指定计分键基址和本次增加的分值。
        /// </summary>
        public AwardTeamKillScoreArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, true, "key_base_id")] int keyBaseId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1d, false, "points")] double points)
        {
            KeyBaseId = keyBaseId;
            Points = points;
        }
    }
}
