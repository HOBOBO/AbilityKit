using AbilityKit.Ability.Host;
using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Protocol.Moba;

namespace AbilityKit.Game.Flow.Battle.ViewEvents
{
    internal sealed class DebugBattleViewEventSink : IBattleViewEventSink
    {
        public void OnShieldStateSnapshot(in FrameSnapshotData snapshot) { }
        private readonly DebugBattleViewEventLineBuffer _lines;
        private readonly DebugBattleViewEventFormatter _formatter;

        public int Total => _lines.Total;

        public DebugBattleViewEventSink(
            int maxLines,
            DebugBattleViewEventFormatter formatter = null,
            DebugBattleViewEventSinkFactory factory = null)
        {
            factory ??= new DebugBattleViewEventSinkFactory();

            _lines = factory.CreateLines(maxLines);
            _formatter = formatter ?? factory.CreateFormatter();
        }

        public string[] GetRecentLines()
        {
            return _lines.GetRecentLines();
        }

        public void OnDamageResult(in DamageResult result)
        {
            _lines.Push(_formatter.FormatDamageResult(in result));
        }

        public void OnProjectileHit(in ProjectileHitEvent evt)
        {
            _lines.Push(_formatter.FormatProjectileHit(in evt));
        }

        public void OnSummonEvent(string eventId, in DemoMobaSummonEventPayload payload)
        {
            _lines.Push($"[Summon] {eventId}: summonActorId={payload.SummonActorId}, summonId={payload.SummonId}, owner={payload.OwnerActorId}, reason={payload.Reason}");
        }

        public void OnEnterGameSnapshot(ISnapshotEnvelope packet, BattleEnterGameSnapshot res)
        {
            _lines.Push(_formatter.FormatEnterGame(in res));
        }

        public void OnActorTransformSnapshot(ISnapshotEnvelope packet, ActorTransformData[] entries)
        {
            _lines.Push(_formatter.FormatActorTransforms(entries));
        }

        public void OnProjectileEventSnapshot(ISnapshotEnvelope packet, ProjectileEventData[] entries)
        {
            _lines.Push(_formatter.FormatProjectiles(entries));
        }

        public void OnAreaEventSnapshot(ISnapshotEnvelope packet, AreaEventData[] entries)
        {
            _lines.Push(_formatter.FormatAreas(entries));
        }

        public void OnDamageEventSnapshot(ISnapshotEnvelope packet, DamageEventData[] entries)
        {
            _lines.Push(_formatter.FormatDamages(entries));
        }

        /// <summary>
        /// 记录已解码 Cue 的条目数；调试摘要不使用表现帧号。
        /// </summary>
        public void ApplyPresentationCues(PresentationCueData[] entries, int snapshotFrame)
        {
            _lines.Push(_formatter.FormatPresentationCues(entries));
        }

        public bool RefreshPresentationState() => false;

        public void Tick()
        {
        }

        public void Clear()
        {
        }
    }

    internal sealed class DebugBattleViewEventSinkFactory
    {
        public DebugBattleViewEventLineBuffer CreateLines(int maxLines)
        {
            return new DebugBattleViewEventLineBuffer(maxLines);
        }

        public DebugBattleViewEventFormatter CreateFormatter()
        {
            return new DebugBattleViewEventFormatter();
        }
    }
}
