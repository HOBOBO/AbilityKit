namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 声明结束对局的普通参数和从事件取得胜方的开关。
    /// </summary>
    [GenerateMobaPlanActionSchema(AbilityKit.Demo.Moba.Systems.TriggeringConstants.Actions.EndGame,
        AuthoringDisplayName = "结束游戏", AuthoringCategory = "Action/Gameplay")]
    public readonly struct EndGameArgs
    {
        public readonly int ReasonId;
        public readonly int WinTeamId;
        public readonly bool WinTeamFromEvent;

        /// <summary>
        /// 指定结束原因、固定胜方和是否改用事件中的胜方。
        /// </summary>
        public EndGameArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, false, "reason_id", "reasonid", "id")] int reasonId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, false, "win_team_id", "team_id", "win_team")] int winTeamId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 0d, false, "win_team_from_event")] bool winTeamFromEvent = false)
        {
            ReasonId = reasonId;
            WinTeamId = winTeamId;
            WinTeamFromEvent = winTeamFromEvent;
        }
    }
}
