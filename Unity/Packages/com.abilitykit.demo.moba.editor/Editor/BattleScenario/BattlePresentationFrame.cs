#if UNITY_EDITOR
using AbilityKit.Demo.Moba.Services.StateMachine;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Network.Battle.Projection;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Demo.Moba.Editor.BattleScenario
{
    /// <summary>
    /// MOBA 视口在单个逻辑帧消费的角色投影和表现事件。
    /// </summary>
    internal readonly struct BattlePresentationFrame
    {
        internal readonly struct ActorSample
        {
            internal readonly ActorProjectionData Projection;
            internal readonly MobaCharacterActionState Action;

            internal ActorSample(ActorProjectionData projection, MobaCharacterActionState action)
            {
                Projection = projection;
                Action = action;
            }
        }

        internal readonly ActorSample[] Actors;
        internal readonly CharacterActionData[] ActionUpdates;
        internal readonly MobaPresentationCueSnapshotEntry[] Cues;
        internal readonly MobaProjectileEventSnapshotEntry[] Projectiles;
        internal readonly MobaActorDespawnSnapshotEntry[] Despawns;
        internal readonly ChargeSample[] Charges;

        internal readonly struct ChargeSample
        {
            internal readonly int ActorId, Slot, Current, Max;
            internal readonly long RecoveryRemainingMs;

            internal ChargeSample(int actorId, int slot, int current, int max, long recoveryRemainingMs)
            {
                ActorId = actorId;
                Slot = slot;
                Current = current;
                Max = max;
                RecoveryRemainingMs = recoveryRemainingMs;
            }
        }

        internal BattlePresentationFrame(ActorSample[] actors, CharacterActionData[] actionUpdates, MobaPresentationCueSnapshotEntry[] cues,
            MobaProjectileEventSnapshotEntry[] projectiles, MobaActorDespawnSnapshotEntry[] despawns,
            ChargeSample[] charges = null)
        {
            Actors = actors;
            ActionUpdates = actionUpdates;
            Cues = cues;
            Projectiles = projectiles;
            Despawns = despawns;
            Charges = charges ?? System.Array.Empty<ChargeSample>();
        }
    }
}
#endif
