namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public enum PresentationTargetMode
    {
        Explicit = 0,
        QueryTemplate = 1,
        Source = 2,
        Target = 3,
        Self = 4,
        PayloadAttacker = 5,
        PayloadTarget = 6,
        Position = 7,
        /// <summary>
        /// 仅从投射物生成事件读取世界位置与发射方向，播放一次且不跟随。
        /// </summary>
        ProjectileLaunchPose = 8,
    }

    /// <summary>
    /// 播放表现动作的运行时参数；请求键不从触发器配置读取。
    /// </summary>
    [MobaPlanActionTraceCandidate(MobaExecutionKind.PresentationPlay, "template_id", NonZeroField = "stop", NonZeroKind = MobaExecutionKind.PresentationStop)]
    [GenerateMobaPlanActionSchema(Systems.TriggeringConstants.Actions.PlayPresentation,
        AuthoringDisplayName = "播放表现", AuthoringCategory = "Action/Presentation")]
    public struct PlayPresentationArgs
    {
        public int TemplateId;
        public int TargetMode;
        public string RequestKey;
        public int DurationMs;
        public bool Stop;
        public float X;
        public float Y;
        public float Z;
        public float Scale;
        public float Radius;

        /// <summary>
        /// 使用默认表现参数创建指定模板的请求。
        /// </summary>
        public PlayPresentationArgs(int templateId) : this(templateId, 0, 0, false, 0, 0, 0, 1, 0)
        {
        }

        /// <summary>
        /// 使用已解析的表现参数创建请求，请求键由调用方按需设置。
        /// </summary>
        public PlayPresentationArgs(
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
            TemplateId = templateId;
            TargetMode = targetMode;
            RequestKey = null;
            DurationMs = durationMs;
            Stop = stop;
            X = positionX;
            Y = positionY;
            Z = positionZ;
            Scale = scale;
            Radius = radius;
        }
    }
}
