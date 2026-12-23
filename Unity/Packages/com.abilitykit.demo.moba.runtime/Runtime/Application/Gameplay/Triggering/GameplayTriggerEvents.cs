using AbilityKit.Demo.Moba.Services;
using AbilityKit.Triggering.Eventing;

namespace AbilityKit.Demo.Moba.Gameplay.Triggering
{
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerEvent("gameplay.", typeof(GameplayLifecycleEventArgs), isPrefix: true)]
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerPrefixMember(GameplayTriggerEvents.Started, nameof(GameplayTriggerEvents.Started))]
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerPrefixMember(GameplayTriggerEvents.Tick, nameof(GameplayTriggerEvents.Tick))]
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerPrefixMember(GameplayTriggerEvents.TimeExpired, nameof(GameplayTriggerEvents.TimeExpired))]
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerPrefixMember(GameplayTriggerEvents.ScoreChanged, nameof(GameplayTriggerEvents.ScoreChanged))]
    [global::AbilityKit.Demo.Moba.Systems.MobaTriggerPrefixMember(GameplayTriggerEvents.Ended, nameof(GameplayTriggerEvents.Ended))]
    public static partial class GameplayTriggerEvents
    {
        public const string Started = "gameplay.started";
        public const string Tick = "gameplay.tick";
        public const string TimeExpired = "gameplay.time_expired";
        public const string ScoreChanged = "gameplay.score_changed";
        public const string Ended = "gameplay.ended";

        public const string FrameIndexField = "frame_index";
        public const string ElapsedSecondsField = "elapsed_seconds";
        public const string DeltaSecondsField = "delta_seconds";
        public const string WinTeamIdField = "win_team_id";
        public const string TeamIdField = "team_id";
        public const string ScoreField = "score";

        /// <summary>
        /// 使用与触发计划一致的载荷字段 ID。
        /// </summary>
        public static int FieldId(string fieldName) => StableStringId.Get("payload:" + fieldName);

    }

    public sealed class GameplayLifecycleEventArgs
    {
        public int FrameIndex { get; }

        public float ElapsedSeconds { get; }

        public float DeltaSeconds { get; }

        public string Reason { get; }

        public int WinTeamId { get; }
        public int TeamId { get; }
        public double Score { get; }

        public GameplayLifecycleEventArgs(int frameIndex, float elapsedSeconds, float deltaSeconds, string reason,
            int winTeamId = 0, int teamId = 0, double score = 0d)
        {
            FrameIndex = frameIndex;
            ElapsedSeconds = elapsedSeconds;
            DeltaSeconds = deltaSeconds;
            Reason = reason;
            WinTeamId = winTeamId;
            TeamId = teamId;
            Score = score;
        }
    }
}
