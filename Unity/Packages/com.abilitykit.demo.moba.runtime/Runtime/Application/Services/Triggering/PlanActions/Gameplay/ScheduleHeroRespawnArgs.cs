namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 声明安排英雄复活动作的参数，供生成的运行时 Schema 和编辑器复用。
    /// </summary>
    [GenerateMobaPlanActionSchema(AbilityKit.Demo.Moba.Systems.TriggeringConstants.Actions.ScheduleHeroRespawn,
        AuthoringDisplayName = "安排英雄复活", AuthoringCategory = "Action/Gameplay")]
    public readonly struct ScheduleHeroRespawnArgs
    {
        public readonly int DelayMilliseconds;
        public readonly int SpawnIndex;
        public readonly float HealthRatio;
        public readonly int MaxRespawns;

        /// <summary>
        /// 指定复活延迟、出生点索引、生命比例和复活次数上限。
        /// </summary>
        public ScheduleHeroRespawnArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 5000d, true, "delay_ms")] int delayMilliseconds,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, false, "spawn_index")] int spawnIndex,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1d, false, "health_ratio")] float healthRatio,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, false, "max_respawns")] int maxRespawns)
        {
            DelayMilliseconds = delayMilliseconds;
            SpawnIndex = spawnIndex;
            HealthRatio = healthRatio;
            MaxRespawns = maxRespawns;
        }
    }
}
