using System;
using System.Collections.Generic;
using AbilityKit.Ability.Host;
using AbilityKit.Demo.Moba.Share;
using AbilityKit.Demo.Moba.Triggering;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 会话最近一次成功提交的 HUD 持久截面。独占复制的协议载荷，
    /// 每次读取重新解码并衰减展示计时，不保存事件、确认游标或预测状态。
    /// </summary>
    internal sealed class StateSyncCommittedHudState
    {
        private readonly Dictionary<string, (int ActorId, int EntityVersion)> _players =
            new Dictionary<string, (int ActorId, int EntityVersion)>(StringComparer.OrdinalIgnoreCase);
        private readonly byte[] _skills;
        private readonly byte[] _cues;
        private readonly byte[] _shields;
        private readonly byte[] _indicators;
        internal readonly int Generation;
        internal readonly Guid Stream;
        internal readonly ulong WorldId;
        internal readonly int Tick;
        internal readonly double CommittedSeconds;

        internal StateSyncCommittedHudState(int generation, in GatewayStateSyncSnapshot snapshot,
            MobaStateSyncPlayerBaselinePayload? players, BattleContext context, double committedSeconds)
        {
            Generation = generation;
            Stream = snapshot.StateStreamGeneration;
            WorldId = snapshot.WorldId;
            Tick = snapshot.Frame;
            CommittedSeconds = committedSeconds;
            _skills = players is { } baseline ? Copy(baseline.Skills) : null;
            _cues = Copy(snapshot.PresentationCueBaseline);
            _shields = Copy(snapshot.ShieldStateBaseline);
            _indicators = Copy(snapshot.ActorIndicatorBaseline);
            if (players is { } committedPlayers)
                foreach (var player in committedPlayers.Players)
                    _players.Add(player.PlayerId, (player.ActorId, context.GetActorEntityVersion(player.ActorId)));
        }

        internal bool MatchesLocalActor(BattleContext context)
        {
            var playerId = context.ResolveLocalControlPlayerId();
            return !string.IsNullOrEmpty(playerId) && context.LocalActorId > 0 &&
                _players.TryGetValue(playerId, out var player) && player.ActorId == context.LocalActorId &&
                player.EntityVersion == context.GetActorEntityVersion(context.LocalActorId);
        }

        internal bool TryRead(double now, out WorldStateSnapshot[] channels)
        {
            channels = null;
            if (double.IsNaN(now) || double.IsInfinity(now) ||
                double.IsNaN(CommittedSeconds) || double.IsInfinity(CommittedSeconds) ||
                CommittedSeconds < 0 || now < CommittedSeconds) return false;
            var seconds = now - CommittedSeconds;
            var milliseconds = (int)Math.Min(int.MaxValue, Math.Floor(seconds * 1000d));
            var result = new List<WorldStateSnapshot>(4);
            if (_skills != null)
            {
                var entries = MobaSkillStateSnapshotCodec.Deserialize(_skills);
                for (var i = 0; i < entries.Length; i++)
                {
                    ref var entry = ref entries[i];
                    var remaining = Math.Max(0L, (long)entry.CooldownRemainingMs);
                    if (entry.Availability == MobaSkillAvailabilityState.CoolingDown &&
                        entry.CooldownEndTimeMs > entry.ServerTimeMs)
                        remaining = Math.Max(remaining, (long)Math.Min(int.MaxValue,
                            (double)entry.CooldownEndTimeMs - entry.ServerTimeMs));
                    entry.CooldownRemainingMs = (int)Math.Max(0L, remaining - milliseconds);
                    /*
                     * 接收端会合并绝对时间戳与剩余值。重建同一展示锚点，
                     * 防止旧 end-server 差值把已扣除的冷却重新加回来。
                     */
                    entry.ServerTimeMs = 0;
                    entry.CooldownEndTimeMs = entry.CooldownRemainingMs;
                    entry.ChargeRecoveryRemainingMs = Age(entry.ChargeRecoveryRemainingMs, milliseconds);
                    entry.SharedCooldownRemainingMs = Age(entry.SharedCooldownRemainingMs, milliseconds);
                    entry.GlobalCooldownRemainingMs = Age(entry.GlobalCooldownRemainingMs, milliseconds);
                    if (entry.Availability == MobaSkillAvailabilityState.CoolingDown &&
                        entry.CooldownRemainingMs == 0)
                        entry.Availability = MobaSkillAvailabilityState.Available;
                }
                result.Add(new WorldStateSnapshot(MobaOpCodes.Snapshot.SkillState,
                    MobaSkillStateSnapshotCodec.Serialize(entries)));
            }
            if (_cues != null)
            {
                var active = new List<MobaPresentationCueSnapshotEntry>();
                foreach (var value in MobaPresentationCueSnapshotCodec.Deserialize(_cues))
                {
                    var entry = value;
                    if (entry.SnapshotKind != (int)PresentationCueSnapshotKind.ActiveBaseline) continue;
                    if (MobaPresentationCueKeys.ResolveLifetime(in entry) != PresentationCueLifetime.PersistentState) continue;
                    if (entry.RemainingSeconds > 0)
                    {
                        if (entry.RemainingSeconds <= seconds) continue;
                        entry.RemainingSeconds -= (float)seconds;
                    }
                    entry.ElapsedSeconds = (float)Math.Min(float.MaxValue,
                        Math.Max(0d, entry.ElapsedSeconds) + seconds);
                    active.Add(entry);
                }
                /*
                 * 空活动集仍保留结束标记，消费者才能撤下先前的持久状态；
                 * 未提供整个通道时则不合成空基线，也不借用上一次提交。
                 */
                active.Add(new MobaPresentationCueSnapshotEntry {
                    SnapshotKind = (int)PresentationCueSnapshotKind.ActiveBaselineEnd });
                result.Add(new WorldStateSnapshot(MobaOpCodes.Snapshot.PresentationCue,
                    MobaPresentationCueSnapshotCodec.Serialize(active.ToArray())));
            }
            if (_shields != null)
                result.Add(new WorldStateSnapshot(MobaOpCodes.Snapshot.ShieldState, Copy(_shields)));
            if (_indicators != null)
                result.Add(new WorldStateSnapshot(MobaOpCodes.Snapshot.ActorIndicatorState, Copy(_indicators)));
            channels = result.ToArray();
            return true;
        }

        private static int Age(int value, int milliseconds) => (int)Math.Max(0L, (long)value - milliseconds);
        private static byte[] Copy(byte[] value) => value is { Length: > 0 } ? (byte[])value.Clone() : null;
    }
}
