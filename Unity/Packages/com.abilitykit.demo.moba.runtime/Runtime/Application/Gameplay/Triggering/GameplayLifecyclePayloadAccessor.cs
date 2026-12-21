namespace AbilityKit.Demo.Moba.Gameplay.Triggering
{
    /// <summary>
    /// 生命周期事件的数值字段声明；读取、支持判断与编辑器字段描述由同一声明生成。
    /// </summary>
    [GeneratePayloadAccessor(typeof(GameplayLifecycleEventArgs), typeof(GameplayTriggerEvents), nameof(GameplayTriggerEvents.FrameIndexField), nameof(GameplayLifecycleEventArgs.FrameIndex), PayloadAccessorValueKind.Int, FieldIdLabel = "帧序号")]
    [GeneratePayloadAccessor(typeof(GameplayLifecycleEventArgs), typeof(GameplayTriggerEvents), nameof(GameplayTriggerEvents.ElapsedSecondsField), nameof(GameplayLifecycleEventArgs.ElapsedSeconds), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(GameplayLifecycleEventArgs), typeof(GameplayTriggerEvents), nameof(GameplayTriggerEvents.DeltaSecondsField), nameof(GameplayLifecycleEventArgs.DeltaSeconds), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(GameplayLifecycleEventArgs), typeof(GameplayTriggerEvents), nameof(GameplayTriggerEvents.WinTeamIdField), nameof(GameplayLifecycleEventArgs.WinTeamId), PayloadAccessorValueKind.Int, FieldIdLabel = "获胜队伍 ID")]
    [GeneratePayloadAccessor(typeof(GameplayLifecycleEventArgs), typeof(GameplayTriggerEvents), nameof(GameplayTriggerEvents.TeamIdField), nameof(GameplayLifecycleEventArgs.TeamId), PayloadAccessorValueKind.Int, FieldIdLabel = "队伍 ID")]
    [GeneratePayloadAccessor(typeof(GameplayLifecycleEventArgs), typeof(GameplayTriggerEvents), nameof(GameplayTriggerEvents.ScoreField), nameof(GameplayLifecycleEventArgs.Score), PayloadAccessorValueKind.DoubleOnly)]
    public sealed partial class GameplayLifecyclePayloadAccessor
    {
    }
}
