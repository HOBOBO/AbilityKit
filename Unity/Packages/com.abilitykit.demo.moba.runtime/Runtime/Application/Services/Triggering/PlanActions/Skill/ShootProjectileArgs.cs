using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Demo.Moba.Services.Combat.Magnitude;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// shoot_projectile Action 的强类型参数。
    /// </summary>
    [MobaPlanActionTraceCandidate(MobaExecutionKind.ProjectileLaunch, "projectile_id", RequiredIdField = "launcher_id")]
    [GenerateMobaPlanActionSchema("shoot_projectile", AuthoringDisplayName = "发射投射物", AuthoringCategory = "Action/Projectile",
        AuthoringDisplayAfter = "track_target", AuthoringDisplayFields = new[] { "use_aim_distance", "result", "result_count", "magnitude", "target" })]
    public readonly struct ShootProjectileArgs
    {
        /// <summary>
        /// 发射器 ID。
        /// </summary>
        public readonly int LauncherId;

        /// <summary>
        /// 弹体 ID。
        /// </summary>
        public readonly int ProjectileId;

        public readonly int ContinuousProcessId;
        public readonly MobaActionTargetRequest TargetRequest;
        public readonly bool TrackTarget;
        public readonly bool UseAimDistance;
        public readonly BlackboardWriteTarget ResultTarget;
        public readonly BlackboardWriteTarget ResultCountTarget;
        /// <summary>
        /// 发射前按配置计算数值，后续效果读取本次施法黑板中的结果。
        /// </summary>
        public readonly MobaEffectMagnitudeSpec LaunchMagnitude;

        public ShootProjectileArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, true, "launcher_id", "launcherid", "launcher", RequirePresenceOnly = true, AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.ProjectileLauncherSemanticId)] int launcherId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, true, "projectile_id", "projectileid", "projectile", RequirePresenceOnly = true, AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.ProjectileSemanticId)] int projectileId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "continuous_process_id", "continuousprocessid", "continuous_id", "continuousid")] int continuousProcessId,
            [MobaPlanActionArg(MobaPlanActionArgKind.TargetRequest, 0, false, "target", UseTargetParseContext = false)] in MobaActionTargetRequest targetRequest,
            [MobaPlanActionArg(MobaPlanActionArgKind.BoolNonZero, 0, false, "track_target", "tracktarget", "tracking", "homing")] bool trackTarget,
            [MobaPlanActionArg(MobaPlanActionArgKind.BlackboardIntegerOutput, 0, false, "result", "result_id", "launcher_result")] BlackboardWriteTarget resultTarget = default,
            [MobaPlanActionArg(MobaPlanActionArgKind.BlackboardIntegerOutput, 0, false, "result_count", "projectile_count")] BlackboardWriteTarget resultCountTarget = default,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 1, false, "use_aim_distance")] bool useAimDistance = true,
            [MobaPlanActionArg(MobaPlanActionArgKind.Magnitude, 0, false, "magnitude", MagnitudeUseZeroFallback = true,
                MagnitudeSnapshotCaptureError = "Projectile launch magnitude requires Snapshot and a capture target.")] MobaEffectMagnitudeSpec launchMagnitude = default)
        {
            LauncherId = launcherId;
            ProjectileId = projectileId;
            ContinuousProcessId = continuousProcessId;
            TargetRequest = targetRequest;
            TrackTarget = trackTarget; UseAimDistance = useAimDistance;
            ResultTarget = resultTarget;
            ResultCountTarget = resultCountTarget;
            LaunchMagnitude = launchMagnitude;
        }

        public static ShootProjectileArgs Default => new ShootProjectileArgs(0, 0, 0, default, false);
    }
}
