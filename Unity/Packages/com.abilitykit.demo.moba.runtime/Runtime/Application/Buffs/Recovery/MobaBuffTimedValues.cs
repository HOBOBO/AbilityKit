using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AbilityKit.Continuous;
using AbilityKit.Demo.Moba.Services.Buffs.Runtime;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Demo.Moba.Services.Buffs
{
    public sealed partial class MobaBuffStateRecoveryProvider
    {
        /// <summary>
        /// 有限计时域的独立值。配置只携带指纹，运行依赖由原领域服务重绑。
        /// 数组由切片复制，调用方不能通过导出值污染已封存切片。
        /// </summary>
        internal sealed class TimedBuffValues
        {
            internal MobaBuffStateRecoveryEntry[] Entries;
            internal MobaBuffLocalRollbackEntry[] Metadata;
            internal long[] ContextIds;
            internal long NextContextId;
            internal (string Key, int SourceVersion, int TargetVersion)[] Hud;
        }

        internal sealed partial class TimedBuffCut
        {
            private readonly bool _usesConfigurationHashes;
            private readonly (string Key, int SourceVersion, int TargetVersion)[] _hudIdentities;

            internal static string ConfigurationHash(string value)
            {
                using var hash = SHA256.Create();
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", string.Empty);
            }

            private static MobaBuffLocalRollbackEntry Copy(MobaBuffLocalRollbackEntry value) => new()
            {
                TargetActorId = value.TargetActorId, BuffId = value.BuffId, SourceActorId = value.SourceActorId,
                SourceContextId = value.SourceContextId, RetainId = value.RetainId,
                ContextSource = MobaBuffContextSourceCheckpoint.Capture(value.ContextSource.ToView()),
                HasContinuous = value.HasContinuous, ModifierSourceId = value.ModifierSourceId,
                DurationRaw = value.DurationRaw, ElapsedRaw = value.ElapsedRaw,
                IntervalRemainingRaw = value.IntervalRemainingRaw, State = value.State, Configuration = value.Configuration
            };

            internal TimedBuffValues ExportValues() => new()
            {
                Entries = _entries.ToArray(), Metadata = _metadata.Select(value =>
                {
                    var copy = Copy(value);
                    if (!_usesConfigurationHashes) copy.Configuration = ConfigurationHash(copy.Configuration);
                    return copy;
                }).ToArray(), ContextIds = _contextIds.ToArray(), NextContextId = _nextContext,
                Hud = _hudIdentities?.ToArray() ?? _hud?.Select(item =>
                    (item.Entry.InstanceKey, item.SourceVersion, item.TargetVersion)).ToArray() ??
                    throw new InvalidOperationException("有限 Buff 值缺少完整 HUD 活动域。")
            };

            internal TimedBuffCut(TimedBuffValues values)
            {
                _entries = values.Entries.ToArray(); _metadata = values.Metadata.Select(Copy).ToArray();
                _contextIds = values.ContextIds.ToArray(); _nextContext = values.NextContextId;
                _hudIdentities = values.Hud.ToArray(); _usesConfigurationHashes = true;
                if (_entries.Length != _metadata.Length || _entries.Length != _contextIds.Length || _nextContext <= 0 ||
                    !_contextIds.SequenceEqual(_entries.Select(entry => entry.RuntimeContextId).OrderBy(id => id)) ||
                    _contextIds.Any(id => id <= 0 || id >= _nextContext) || _contextIds.Distinct().Count() != _contextIds.Length ||
                    _hudIdentities.Any(item => string.IsNullOrEmpty(item.Key) || item.SourceVersion <= 0 || item.TargetVersion <= 0) ||
                    _hudIdentities.Select(item => item.Key).Distinct().Count() != _hudIdentities.Length)
                    throw new InvalidOperationException("有限 Buff 值的完整名单、上下文或 HUD 身份无效。");
            }

            private MobaBuffLocalRollbackEntry[] ResolveMetadata(MobaBuffStateRecoveryProvider provider)
            {
                var values = _metadata.Select(Copy).ToArray();
                if (!_usesConfigurationHashes) return values;
                foreach (var value in values)
                {
                    var config = provider.CaptureLocalBuffConfiguration(value.BuffId);
                    if (value.Configuration != ConfigurationHash(config) || !value.HasContinuous ||
                        !value.DurationRaw.HasValue || value.DurationRaw <= value.ElapsedRaw ||
                        value.ElapsedRaw < 0 || value.IntervalRemainingRaw != 0 || value.ModifierSourceId != 0 ||
                        value.State != (int)ContinuousState.Active)
                        throw new InvalidOperationException("有限 Buff 配置、精确计时或生命周期不匹配。");
                    provider.ValidateFiniteTimedConfiguration(value.BuffId, true);
                    value.Configuration = config;
                }
                return values;
            }

            internal void ValidateValues(MobaBuffStateRecoveryProvider provider,
                in MobaSkillCastRuntimeServiceSnapshot casts, IReadOnlyList<MobaExecutionContextNode> nodes)
            {
                var prepared = PrepareValues(provider, in casts, nodes);
                ResolveHud(provider, prepared);
            }

            private (MobaPresentationCueSnapshotEntry Entry, int SourceVersion, int TargetVersion)[] ResolveHud(
                MobaBuffStateRecoveryProvider provider, IReadOnlyList<BuffContinuousRuntime> ordered)
            {
                if (_hudIdentities == null) return _hud;
                var identities = _hudIdentities.ToDictionary(item => item.Key, StringComparer.Ordinal);
                var result = new List<(MobaPresentationCueSnapshotEntry, int, int)>();
                foreach (var (_, cue) in DescribeHud(provider, ordered.ToArray()))
                {
                    if (!identities.Remove(cue.InstanceKey, out var id) ||
                        !provider._actors.MatchesEntityVersion(cue.SourceActorId, id.SourceVersion) ||
                        !provider._actors.MatchesEntityVersion(cue.TargetActorId, id.TargetVersion))
                        throw new InvalidOperationException("有限 Buff HUD 与领域身份或角色代际不匹配。");
                    result.Add((cue, id.SourceVersion, id.TargetVersion));
                }
                if (identities.Count != 0) throw new InvalidOperationException("有限 Buff HUD 含有孤立提示。");
                return result.ToArray();
            }
        }

        private void ValidateFiniteTimedConfiguration(int buffId, bool includesHud)
        {
            if (!_configs.TryGetBuff(buffId, out var config) || config.ContinuousTagTemplateId != 0 ||
                !includesHud && config.PresentationTemplateId != 0 || config.IntervalMs != 0 ||
                config.OnAddEffects?.Count > 0 || config.OnRemoveEffects?.Count > 0 || config.OnIntervalEffects?.Count > 0 ||
                config.TriggerIds?.Count > 0 || config.Modifiers?.Count > 0 || config.Tags?.Count > 0 ||
                config.DispelBlockedByTags?.Count > 0)
                throw new InvalidOperationException($"计时 Buff {buffId} 含有未覆盖的依赖。");
        }
    }
}
