using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    internal sealed partial class LocalStateSyncMotionRosterCut
    {
        internal MobaBuffStateRecoveryProvider.TimedBuffValues TimedValues => _buffs?.ExportValues() ??
            throw new InvalidOperationException("有限执行域缺少完整 Buff 域。");

        internal MobaSkillRecoveryContinuousMember[] WriteExecutionOrder()
        {
            var buffs = TimedValues;
            var members = new MobaSkillRecoveryContinuousMember[_pausedByTags.Length];
            foreach (var binding in _buffPositions)
            {
                var index = Array.FindIndex(buffs.Entries, item => item.TargetActorId == binding.Target &&
                    item.BuffId == binding.Buff && item.SourceActorId == binding.Source && item.SourceContextId == binding.Context);
                if (index < 0) throw new InvalidOperationException("Buff 持续对象缺少领域值。");
                members[binding.Index] = new() { Kind = 3, Member = index };
            }
            if (_castPosition is { } cast) members[cast.Index] = new() { Kind = 2, Member = 0,
                Key = cast.Key, ElapsedRaw = cast.Elapsed, IntervalRemainingRaw = cast.Interval };
            var motion = 0;
            for (var index = 0; index < members.Length; index++)
                if (members[index].Kind == 0) members[index] = new() { Kind = 1, Member = motion++ };
            if (motion != _sources.Length) throw new InvalidOperationException("Continuous 顺序未完整覆盖领域状态。");
            return members;
        }

        internal static LocalStateSyncMotionRosterCut ReadExecution(in LocalStateSyncCastStamp stamp,
            in MobaSkillRecoveryPayloadV3 payload)
        {
            var finite = payload.Motion;
            var motion = ReadNetwork(in stamp, in finite.Baseline, finite);
            var buffs = payload.Buffs.Select(LocalStateSyncExecutionValues.Buff).ToArray();
            var values = new MobaBuffStateRecoveryProvider.TimedBuffValues
            {
                Entries = buffs.Select(item => item.Entry).ToArray(), Metadata = buffs.Select(item => item.Metadata).ToArray(),
                ContextIds = payload.BuffContextIds.ToArray(), NextContextId = payload.NextBuffContextId,
                Hud = payload.Hud.Select(item => (item.InstanceKey, item.SourceVersion, item.TargetVersion)).ToArray()
            };
            var buffPositions = new List<(int, int, int, int, long)>();
            (int, string, long, long)? castPosition = null;
            var usedBuffs = new HashSet<int>(); var motionIndex = 0;
            for (var index = 0; index < payload.Continuous.Length; index++)
            {
                var member = payload.Continuous[index];
                switch (member.Kind)
                {
                    case 1 when member.Member == motionIndex && motionIndex < motion._sources.Length:
                        motionIndex++; break;
                    case 2 when member.Member == 0 && !castPosition.HasValue && payload.Runners.Length == 1 &&
                        !string.IsNullOrEmpty(member.Key) && member.ElapsedRaw >= 0 && member.IntervalRemainingRaw == 0:
                        castPosition = (index, member.Key, member.ElapsedRaw, member.IntervalRemainingRaw); break;
                    case 3 when member.Member >= 0 && member.Member < buffs.Length && usedBuffs.Add(member.Member):
                        var buff = buffs[member.Member].Entry;
                        buffPositions.Add((index, buff.TargetActorId, buff.BuffId, buff.SourceActorId, buff.SourceContextId)); break;
                    default: throw new InvalidOperationException("Continuous 身份、顺序或精确计时无效。");
                }
                if (member.Kind != 2 && (!string.IsNullOrEmpty(member.Key) || member.ElapsedRaw != 0 || member.IntervalRemainingRaw != 0))
                    throw new InvalidOperationException("非 Pipeline 注册项携带重复计时。");
            }
            if (motionIndex != motion._sources.Length || usedBuffs.Count != buffs.Length || castPosition.HasValue != (payload.Runners.Length == 1))
                throw new InvalidOperationException("Continuous 未完整覆盖运动、Buff 或 Pipeline。");
            return new LocalStateSyncMotionRosterCut(in stamp, motion._actors, motion._sources, motion._liveHitCast,
                motion._nextSourceId, motion._intervals, motion._intervalPositions, new bool[payload.Continuous.Length],
                new MobaBuffStateRecoveryProvider.TimedBuffCut(values), buffPositions.ToArray(), castPosition);
        }

        internal void ValidateExecution(IWorldResolver services, in MobaSkillCastRuntimeServiceSnapshot casts,
            IReadOnlyList<MobaExecutionContextNode> contexts) =>
            _buffs.ValidateValues(services.Resolve<MobaBuffStateRecoveryProvider>(), in casts, contexts);

        internal void ValidateExecutionPipeline(string configId)
        {
            if (_castPosition.HasValue != (configId != null) ||
                _castPosition is { } cast && cast.Key != configId)
                throw new InvalidOperationException("Continuous Pipeline 身份与待恢复配置不匹配。");
        }
    }
}
