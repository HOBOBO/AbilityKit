namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 将生成的配置参数组装为既有表现请求，保留参数类型的公开构造方式。
    /// </summary>
    public sealed partial class PlayPresentationSchema
    {
        private static PlayPresentationArgs CreateArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, true, "template_id", "templateid", "id",
                RequirePresenceOnly = true, DisplayName = "templateId")] int templateId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "target_mode", "targetmode", "target")] int targetMode,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "duration_ms", "durationms")] int durationMs,
            [MobaPlanActionArg(MobaPlanActionArgKind.BoolNonZero, 0, false, "stop")] bool stop,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "x")] float positionX,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "y")] float positionY,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "z")] float positionZ,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1, false, "scale")] float scale,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "radius")] float radius)
        {
            return new PlayPresentationArgs(templateId)
            {
                TargetMode = targetMode,
                DurationMs = durationMs,
                Stop = stop,
                X = positionX,
                Y = positionY,
                Z = positionZ,
                Scale = scale,
                Radius = radius,
            };
        }
    }
}
