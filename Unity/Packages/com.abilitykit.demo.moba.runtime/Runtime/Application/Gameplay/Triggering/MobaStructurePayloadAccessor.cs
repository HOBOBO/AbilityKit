using AbilityKit.Demo.Moba.Gameplay.Structures;

namespace AbilityKit.Demo.Moba.Gameplay.Triggering
{
    /// <summary>
    /// 建筑事件的完整数值读取契约，伤害和剩余生命值不提供整数读取。
    /// </summary>
    [GeneratePayloadAccessor(typeof(MobaStructureEventArgs), typeof(MobaStructurePayloadFields), nameof(MobaStructurePayloadFields.StructureActorId), nameof(MobaStructureEventArgs.StructureActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaStructureEventArgs), typeof(MobaStructurePayloadFields), nameof(MobaStructurePayloadFields.StructureId), nameof(MobaStructureEventArgs.StructureId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaStructureEventArgs), typeof(MobaStructurePayloadFields), nameof(MobaStructurePayloadFields.Kind), nameof(MobaStructureEventArgs.Kind), PayloadAccessorValueKind.Enum)]
    [GeneratePayloadAccessor(typeof(MobaStructureEventArgs), typeof(MobaStructurePayloadFields), nameof(MobaStructurePayloadFields.TeamId), nameof(MobaStructureEventArgs.TeamId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaStructureEventArgs), typeof(MobaStructurePayloadFields), nameof(MobaStructurePayloadFields.WinnerTeamId), nameof(MobaStructureEventArgs.WinnerTeamId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaStructureEventArgs), typeof(MobaStructurePayloadFields), nameof(MobaStructurePayloadFields.SourceActorId), nameof(MobaStructureEventArgs.SourceActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaStructureEventArgs), typeof(MobaStructurePayloadFields), nameof(MobaStructurePayloadFields.Damage), nameof(MobaStructureEventArgs.Damage), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(MobaStructureEventArgs), typeof(MobaStructurePayloadFields), nameof(MobaStructurePayloadFields.RemainingHp), nameof(MobaStructureEventArgs.RemainingHp), PayloadAccessorValueKind.DoubleOnly)]
    public sealed partial class MobaStructurePayloadAccessor
    {
    }
}
