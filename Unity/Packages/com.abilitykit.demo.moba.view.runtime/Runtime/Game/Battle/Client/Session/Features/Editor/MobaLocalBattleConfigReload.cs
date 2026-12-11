#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AbilityKit.Ability.Config;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Config.BattleDemo;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Area;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Systems.Bootstrap.Flow.Stages;
using AbilityKit.Deterministic;
using AbilityKit.Game.Battle.Vfx;
using AbilityKit.Game.Platform.Unity.Presentation;
using AbilityKit.Triggering.Payload;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static AbilityKit.Game.Flow.MobaLocalBattleReloadBus;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 仅本地单机宿主拥有的发布候选。事件处理只排队；提交必须在两次模拟 Tick 之间。
    /// </summary>
    internal sealed class MobaLocalBattleConfigReload : IDisposable
    {
        private readonly Guid _session = Guid.NewGuid();
        private readonly IWorldResolver _services;
        private readonly MobaConfigDatabase _configs;
        private readonly TriggerPlanJsonDatabase _triggers;
        private readonly TableDrivenMobaSkillPipelineLibrary _pipelines;
        private readonly MobaSkillCastRuntimeService _casts;
        private readonly MobaTriggerExecutionRuntimeService _scheduler;
        private readonly MobaActorRegistry _actors;
        private readonly MobaAreaRuntimeService _areas;
        private readonly MobaLubanBinaryGroupDeserializer _numericTableReader;
        private readonly List<MobaAreaRuntimeInfo> _areaBuffer = new();
        private readonly FrozenTriggerSource _triggerSource;
        private readonly HashSet<int> _overlaidTriggerIds;
        private readonly MobaTriggerPlanLoadProfile _profile;
        private readonly Func<PublishedFiles> _readPublished;
        private readonly VfxDatabase _liveVfx;
        private readonly bool _hasPresentation;
        private readonly string _presentationTemplates;
        private long _triggerMutation;
        private Request? _queued;
        private Request? _observing;
        private Candidate _candidate;
        private double _deadline;
        private string _lastWaitReason;

        internal MobaLocalBattleConfigReload(IWorldResolver services, Func<PublishedFiles> readPublished = null,
            BattlePresentationSessionContext presentation = null)
        {
            _readPublished = readPublished ?? PublishedFiles.Read;
            _services = services;
            _configs = services.Resolve<MobaConfigDatabase>();
            _triggers = services.Resolve<TriggerPlanJsonDatabase>();
            _pipelines = services.Resolve<IMobaSkillPipelineLibrary>() as TableDrivenMobaSkillPipelineLibrary ??
                throw new InvalidOperationException("当前对局不使用表驱动技能管线。");
            _casts = services.Resolve<MobaSkillCastRuntimeService>();
            _scheduler = services.Resolve<MobaTriggerExecutionRuntimeService>();
            _actors = services.Resolve<MobaActorRegistry>();
            _areas = services.Resolve<MobaAreaRuntimeService>();
            var assets = services.Resolve<ITextAssetLoader>();
            _numericTableReader = new MobaLubanBinaryGroupDeserializer(assets);
            _hasPresentation = presentation != null;
            _liveVfx = presentation?.GetSessionVfx() ?? UnityVfxDatabaseLoader.LoadFromResources(PublishedFiles.VfxResource);
            _presentationTemplates = UnityEngine.Resources.Load<UnityEngine.TextAsset>(
                MobaPresentationTemplateResolver.TemplateResourcePath)?.text;
            _profile = services.Resolve<MobaTriggerPlanLoadProfile>();
            if (!ReferenceEquals(_profile, MobaTriggerPlanLoadProfile.Default))
                throw new InvalidOperationException("仅支持标准 MOBA 发布来源。");
            _triggerSource = new FrozenTriggerSource(assets);
            var initial = MobaTriggerPlanLoader.Load(_triggerSource, _profile, _triggers.CueFactory);
            if (initial.ContentRevision == null || initial.ContentRevision != _triggers.ContentRevision)
                throw new InvalidOperationException("发布 Trigger 基线与当前对局不符，请先重开一次。");
            var overlayProfile = new MobaTriggerPlanLoadProfile(_profile.Entries.Where(entry => entry.IsDirectory).ToArray(),
                failFastOnDirectoryLoad: true);
            _overlaidTriggerIds = new HashSet<int>(MobaTriggerPlanLoader.Load(_triggerSource, overlayProfile, _triggers.CueFactory)
                .Records.Select(record => record.TriggerId));
            _triggerMutation = _triggers.MutationVersion;
            Requested += Enqueue;
            Open(_session);
        }

        private void Enqueue(Request request)
        {
            if (request.Session != _session) return;
            if (_queued.HasValue)
            {
                Report(request, Status.Rejected, "已有刷新请求正在等待切换。");
                return;
            }
            _queued = request;
        }

        internal void BeforeTick(double now)
        {
            if (!_queued.HasValue) return;
            var request = _queued.Value;
            try
            {
                if (_candidate == null)
                {
                    var files = _readPublished();
                    if (files.Revision != request.Revision)
                        throw new InvalidOperationException("发布文件已变化，请重新发起刷新。");
                    _candidate = Prepare(files);
                    if (!_candidate.HasChanges)
                    {
                        FinishRequest(Status.Unchanged, "当前对局已使用这批已发布战斗配置。");
                        return;
                    }
                    _deadline = now + 30;
                }
                var waitReason = GetWaitReason(_candidate);
                if (waitReason != null)
                {
                    if (now >= _deadline) FinishRequest(Status.Rejected, $"{waitReason} 超时，旧版仍在使用；请在空闲场景重试或重开对局。");
                    else if (_lastWaitReason != waitReason)
                    {
                        _lastWaitReason = waitReason;
                        Report(request, Status.Waiting, waitReason);
                    }
                    return;
                }
                if (_candidate.ConfigVersion != _configs.Version || _triggerMutation != _triggers.MutationVersion)
                    throw new InvalidOperationException("对局配置在等待期间已被其他流程更新。");

                if (_candidate.HasGameplayChanges)
                    _configs.ReplacePublishedLocalBattleTables(_candidate.FlowChanged ? _candidate.Files.Flows : null,
                        _candidate.Projectiles.Json, _candidate.Buffs.Json, _candidate.Areas.Json);
                if (_candidate.TriggerIds.Count != 0)
                {
                    _triggers.AdoptValidatedPublishedContent(_candidate.Triggers);
                    _triggerSource.Aggregate = _candidate.Files.Triggers;
                    _triggerMutation = _triggers.MutationVersion;
                }
                foreach (var skillId in _candidate.SkillIds) _pipelines.InvalidatePublishedSkill(skillId);
                if (_candidate.Vfx != null) _liveVfx.AdoptValidatedPlayback(_candidate.Vfx);
                var canObserve = _candidate.SkillIds.Count > 0 || _candidate.TriggerIds.Count > 0;
                if (_candidate.HasGameplayChanges)
                {
                    MobaLocalReloadObservation.Watch(_pipelines, _candidate.SkillIds, _triggers, _candidate.TriggerIds);
                    _observing = canObserve ? request : (Request?)null;
                }
                FinishRequest(Status.Applied, $"已切换 {request.Revision.Substring(0, 12)}；" +
                    _candidate.Projectiles.Describe("投射物", "发射") + _candidate.Buffs.Describe("Buff", "施加") +
                    _candidate.Areas.Describe("AOE", "生成") +
                    (_candidate.Vfx != null ? $"已更新 {_candidate.VfxIds.Count} 个特效的播放默认值，新播放使用新版。" : string.Empty) +
                    (canObserve ? "等待实际施法或 Trigger 求值。" :
                        _candidate.FlowChanged ? "本次更新的 Flow 未绑定到技能。" : string.Empty));
            }
            catch (Exception error)
            {
                FinishRequest(Status.Rejected, error.Message);
            }
        }

        private string GetWaitReason(Candidate candidate)
        {
            if (!candidate.HasGameplayChanges) return null;
            var activeBuffId = 0;
            if (candidate.Buffs.HasChanges)
                foreach (var pair in _actors.Entries)
                {
                    var actor = pair.Value;
                    if (actor == null || !actor.hasBuffs || actor.buffs.Active == null) continue;
                    foreach (var buff in actor.buffs.Active)
                    {
                        if (buff == null || !candidate.Buffs.Ids.Contains(buff.BuffId)) continue;
                        if (float.IsPositiveInfinity(buff.Continuous?.RemainingSeconds ?? buff.Remaining))
                            throw new InvalidOperationException($"受影响的 Buff #{buff.BuffId} 为常驻实例，旧版仍在使用；请重开对局。");
                        activeBuffId = buff.BuffId;
                    }
                }
            if (activeBuffId != 0) return $"等待受影响的 Buff #{activeBuffId} 结束。";
            if (candidate.Areas.HasChanges && _areas.TryGetAreas(_areaBuffer))
            {
                var activeArea = _areaBuffer.Find(info => candidate.Areas.Ids.Contains(info.TemplateId));
                if (activeArea.TemplateId != 0) return $"等待受影响的 AOE #{activeArea.TemplateId} 结束。";
            }
            return _casts.Count == 0 && _scheduler.ActiveCount == 0 ? null : "等待在途施法、衍生对象和延迟 Trigger 执行结束。";
        }

        internal void AfterTick()
        {
            if (!_observing.HasValue) return;
            if (!MobaLocalReloadObservation.TryRead(_pipelines, _triggers, out var detail)) return;
            Report(_observing.Value, Status.Observed, detail);
            _observing = null;
        }

        private void FinishRequest(Status status, string detail)
        {
            var request = _queued.Value;
            _queued = null;
            _candidate = null;
            _lastWaitReason = null;
            Report(request, status, detail);
        }

        private Candidate Prepare(PublishedFiles files)
        {
            if (_triggerMutation != _triggers.MutationVersion)
                throw new InvalidOperationException("当前对局的 Trigger 已被其他流程更新。");

            var nextTriggers = MobaTriggerPlanLoader.Load(_triggerSource.WithAggregate(files.Triggers), _profile, _triggers.CueFactory);
            var changedTriggers = CompareTriggerDocuments(_triggerSource.Aggregate, files.Triggers, _triggers, nextTriggers);
            if (changedTriggers.Overlaps(_overlaidTriggerIds))
                throw new InvalidDataException("变更的 Trigger 被目录规则覆盖，当前聚合发布不会改变对局行为。");
            var rows = (SkillFlowDTO[])JsonNetMobaConfigDtoDeserializer.Instance.DeserializeDtoArray(files.Flows, typeof(SkillFlowDTO));
            var flowRows = ReadFlowRows(rows, JArray.Parse(files.Flows).Count);
            var changedFlows = new HashSet<int>(_configs.GetTable<SkillFlowMO>().All().Select(row => row.Id).Except(flowRows.Keys));
            foreach (var flow in flowRows.Values)
                if (!_configs.TryGetDto<SkillFlowDTO>(flow.Id, out var old) ||
                    !JToken.DeepEquals(JToken.FromObject(old), JToken.FromObject(flow))) changedFlows.Add(flow.Id);

            var projectiles = PrepareNumericTable<ProjectileDTO>(files.Projectiles, "投射物", _configs.GetTable<ProjectileMO>().All().Select(row => row.Id),
                row => row.Id, ValidateProjectile, nameof(ProjectileDTO.Speed), nameof(ProjectileDTO.LifetimeMs));
            var buffs = PrepareNumericTable<BuffDTO>(files.Buffs, "Buff", _configs.GetTable<BuffMO>().All().Select(row => row.Id),
                row => row.Id, ValidateBuff, nameof(BuffDTO.DurationMs));
            var areas = PrepareNumericTable<AoeDTO>(files.Areas, "AOE", _configs.GetTable<AoeMO>().All().Select(row => row.Id),
                row => row.Id, ValidateArea, nameof(AoeDTO.DurationMs), nameof(AoeDTO.Radius));
            var report = new MobaRuntimeValidationReport();
            if (changedTriggers.Count != 0)
            {
                _services.TryResolve<MobaEventSubscriptionRegistry>(out var events);
                _services.TryResolve<IPayloadAccessorRegistry>(out var payloads);
                MobaTriggerPlanIntegrityValidator.ValidateDatabase(nextTriggers, events, payloads, report);
            }

            var affectedSkills = new HashSet<int>();
            foreach (var skill in _configs.GetAllSkills())
            {
                CheckReference(skill.Id, skill.PreCastFlowId);
                CheckReference(skill.Id, skill.CastFlowId);
            }
            if (report.HasErrors)
                throw new InvalidDataException(report.FormatEntry(report.Entries.First(entry => entry.Severity == MobaRuntimeValidationSeverity.Error)));
            var vfx = PrepareVfx(files, out var vfxIds);
            return new Candidate(files, _configs.Version, changedFlows.Count != 0, affectedSkills, changedTriggers, nextTriggers,
                projectiles, buffs, areas, vfx, vfxIds);

            void CheckReference(int skillId, int flowId)
            {
                if (flowId <= 0) return;
                if (!flowRows.TryGetValue(flowId, out var flow))
                    throw new InvalidDataException($"技能 #{skillId} 引用的 Flow #{flowId} 不在发布表里。");
                if (changedFlows.Contains(flowId)) affectedSkills.Add(skillId);
                if (changedTriggers.Count != 0 || changedFlows.Contains(flowId))
                    MobaBattleConfigReferenceValidator.ValidateSkillFlow(_configs,
                        changedTriggers.Count != 0 ? nextTriggers : _triggers, report,
                        new SkillFlowMO(flow), $"skill.{skillId}.flow.{flowId}", skillId);
            }
        }

        private NumericTableChange PrepareNumericTable<T>(byte[] bytes, string name, IEnumerable<int> liveIds,
            Func<T, int> getId, Action<T, T> validate, params string[] fields) where T : class
        {
            var json = _numericTableReader.DescribeTable(bytes, typeof(T));
            var rows = (T[])_numericTableReader.CreateRows(json, typeof(T));
            var changed = GetChangedExistingRows(rows, name, liveIds,
                id => _configs.TryGetDto<T>(id, out var previous) ? previous : null, getId, validate, fields);
            return new NumericTableChange(changed.Count == 0 ? null : json, changed);
        }

        private VfxDatabase PrepareVfx(PublishedFiles files, out HashSet<int> changed)
        {
            if (_presentationTemplates == null || (_presentationTemplates != files.PresentationTemplates &&
                !JToken.DeepEquals(JToken.Parse(_presentationTemplates), JToken.Parse(files.PresentationTemplates))))
                throw new InvalidDataException("Cue 表现模板暂不支持热重载，请重开对局。");

            var rows = JsonConvert.DeserializeObject<VfxDTO[]>(files.Vfx,
                new JsonSerializerSettings { MissingMemberHandling = MissingMemberHandling.Error });
            if (rows == null) throw new InvalidDataException("特效发布表为空。");
            changed = GetChangedExistingRows(rows, "特效", _liveVfx.Ids,
                id => _liveVfx.TryGet(id, out var previous) ? previous : null, row => row.Id,
                (previous, row) =>
                {
                    if (row.Speed != previous.Speed && (row.Speed <= 0 || float.IsNaN(row.Speed) || float.IsInfinity(row.Speed)))
                        throw new InvalidDataException($"特效 #{row.Id} 的播放速度须为有限正值。");
                }, nameof(VfxDTO.DurationMs), nameof(VfxDTO.Speed));
            if (changed.Count == 0) return null;
            if (!_hasPresentation) throw new InvalidOperationException("当前宿主没有表现会话，不能热重载特效。");
            var candidate = VfxDatabase.FromEntries(rows);
            var errors = candidate.Validate();
            if (errors.Count != 0) throw new InvalidDataException(errors[0]);
            return candidate;
        }

        private static HashSet<int> GetChangedExistingRows<T>(IEnumerable<T> rows, string name, IEnumerable<int> liveIds,
            Func<int, T> getPrevious, Func<T, int> getId, Action<T, T> validate, params string[] fields) where T : class
        {
            var remainingIds = new HashSet<int>(liveIds);
            var changed = new HashSet<int>();
            foreach (var row in rows)
            {
                var id = row == null ? 0 : getId(row);
                var previous = id > 0 && remainingIds.Remove(id) ? getPrevious(id) : null;
                if (previous == null)
                    throw new InvalidDataException($"{name} ID 无效、重复或新增：#{id}。新增或删除需重开对局。");

                var before = JObject.FromObject(previous);
                var after = JObject.FromObject(row);
                var beforeJson = before.ToString(Formatting.None);
                if (string.Equals(beforeJson, after.ToString(Formatting.None), StringComparison.Ordinal)) continue;
                validate(previous, row);
                foreach (var field in fields) after[field] = before[field].DeepClone();
                if (!string.Equals(beforeJson, after.ToString(Formatting.None), StringComparison.Ordinal))
                    throw new InvalidDataException($"{name} #{id} 有不支持的字段改动，仅允许 {string.Join("、", fields)}；请重开对局。");
                changed.Add(id);
            }
            if (remainingIds.Count > 0)
                throw new InvalidDataException($"当前版本不热重载{name}删除（如 #{remainingIds.First()}），请重开对局。");
            return changed;
        }

        private static void ValidateProjectile(ProjectileDTO previous, ProjectileDTO row)
        {
            if (row.Speed != previous.Speed && !IsPositiveFixed(row.Speed))
                throw new InvalidDataException($"投射物 #{row.Id} 的速度须为定点数可表示的正值。");
            if (row.LifetimeMs != previous.LifetimeMs && row.LifetimeMs <= 0)
                throw new InvalidDataException($"投射物 #{row.Id} 的寿命须大于 0 毫秒。");
        }

        private static void ValidateBuff(BuffDTO previous, BuffDTO row)
        {
            if (row.DurationMs != previous.DurationMs && row.DurationMs <= 0)
                throw new InvalidDataException($"Buff #{row.Id} 的新持续时间须大于 0 毫秒。");
        }

        private static void ValidateArea(AoeDTO previous, AoeDTO row)
        {
            if (row.DurationMs != previous.DurationMs && row.DurationMs <= 0)
                throw new InvalidDataException($"AOE #{row.Id} 的新持续时间须大于 0 毫秒。");
            if (row.Radius != previous.Radius && (!IsPositiveFixed(row.Radius) || row.Radius <= row.InnerRadius ||
                row.Radius >= Math.Sqrt(Fixed64.MaxValue.ToDouble())))
                throw new InvalidDataException($"AOE #{row.Id} 的新外半径须为正值、大于内半径，且平方不超出定点数范围。");
        }

        private static bool IsPositiveFixed(float value) => value > 0f && value < Fixed64.MaxValue.ToDouble() &&
            Fixed64.FromSingle(value) != Fixed64.Zero;

        internal static Dictionary<int, SkillFlowDTO> ReadFlowRows(SkillFlowDTO[] rows, int expectedCount)
        {
            if (rows == null || rows.Length == 0 || rows.Length != expectedCount)
                throw new InvalidDataException("已发布 Flow 为空或含无效记录。");
            var result = new Dictionary<int, SkillFlowDTO>();
            foreach (var row in rows)
                if (row == null || row.Id <= 0 || !result.TryAdd(row.Id, row))
                    throw new InvalidDataException($"已发布 Flow 的 ID 无效或重复：{row?.Id}。");
            return result;
        }

        internal static HashSet<int> CompareTriggerDocuments(string before, string after,
            TriggerPlanJsonDatabase previous, TriggerPlanJsonDatabase next)
        {
            var oldRoot = JObject.Parse(before);
            var newRoot = JObject.Parse(after);
            if (!SameTriggerMetadata(oldRoot, newRoot))
                throw new InvalidDataException("Trigger 格式、黑板或已有共享字符串有变更，需重开对局。");

            var oldRows = ReadTriggers(oldRoot);
            var newRows = ReadTriggers(newRoot);
            if (oldRows.Keys.Except(newRows.Keys).Any())
                throw new InvalidDataException("当前版本不热重载 Trigger 删除，请重开对局。");
            var changed = new HashSet<int>();
            foreach (var pair in newRows)
            {
                if (oldRows.TryGetValue(pair.Key, out var oldRow) && JToken.DeepEquals(oldRow, pair.Value)) continue;
                if (!next.TryGetRecordByTriggerId(pair.Key, out var current) || !IsCallable(current) ||
                    (previous.TryGetRecordByTriggerId(pair.Key, out var old) && !IsCallable(old)))
                    throw new InvalidDataException($"Trigger #{pair.Key} 涉及事件订阅或所有者绑定，需重开对局。");
                changed.Add(pair.Key);
            }
            return changed;
        }

        private static bool SameTriggerMetadata(JObject before, JObject after)
        {
            var oldMeta = before.Properties().Where(property => property.Name != "Triggers" && property.Name != "Strings");
            var newMeta = after.Properties().Where(property => property.Name != "Triggers" && property.Name != "Strings");
            return JToken.DeepEquals(new JObject(oldMeta), new JObject(newMeta)) &&
                (before["Strings"] is not JObject oldStrings || oldStrings.Properties().All(property =>
                    JToken.DeepEquals(property.Value, after["Strings"]?[property.Name])));
        }

        private static Dictionary<int, JToken> ReadTriggers(JObject root)
        {
            if (!(root["Triggers"] is JArray rows)) throw new InvalidDataException("发布 Trigger 缺少 Triggers 数组。");
            var result = new Dictionary<int, JToken>();
            foreach (var row in rows)
            {
                var id = row.Value<int?>("TriggerId") ?? 0;
                if (id <= 0 || !result.TryAdd(id, row)) throw new InvalidDataException($"Trigger ID 无效或重复：{id}。");
            }
            return result;
        }

        private static bool IsCallable(TriggerPlanJsonDatabase.Record record) =>
            record.Scope == TriggerPlanScope.Global && record.EventId == 0 && string.IsNullOrEmpty(record.EventName);

        public void Dispose()
        {
            Requested -= Enqueue;
            Close(_session);
            MobaLocalReloadObservation.Clear(_pipelines, _triggers);
            if (_queued.HasValue) FinishRequest(Status.Rejected, "目标本地对局已退出。");
            _observing = null;
        }

        private sealed class Candidate
        {
            internal readonly PublishedFiles Files;
            internal readonly long ConfigVersion;
            internal readonly bool FlowChanged;
            internal readonly HashSet<int> SkillIds;
            internal readonly HashSet<int> TriggerIds;
            internal readonly TriggerPlanJsonDatabase Triggers;
            internal readonly NumericTableChange Projectiles;
            internal readonly NumericTableChange Buffs;
            internal readonly NumericTableChange Areas;
            internal readonly VfxDatabase Vfx;
            internal readonly HashSet<int> VfxIds;
            internal bool HasGameplayChanges => FlowChanged || TriggerIds.Count != 0 || Projectiles.HasChanges || Buffs.HasChanges || Areas.HasChanges;
            internal bool HasChanges => HasGameplayChanges || Vfx != null;

            internal Candidate(PublishedFiles files, long configVersion, bool flowChanged, HashSet<int> skillIds,
                HashSet<int> triggerIds, TriggerPlanJsonDatabase triggers, NumericTableChange projectiles, NumericTableChange buffs,
                NumericTableChange areas, VfxDatabase vfx, HashSet<int> vfxIds) =>
                (Files, ConfigVersion, FlowChanged, SkillIds, TriggerIds, Triggers, Projectiles, Buffs, Areas, Vfx, VfxIds) =
                (files, configVersion, flowChanged, skillIds, triggerIds, triggers, projectiles, buffs, areas, vfx, vfxIds);
        }

        private readonly struct NumericTableChange
        {
            internal readonly string Json;
            internal readonly HashSet<int> Ids;
            internal bool HasChanges => Ids.Count != 0;

            internal NumericTableChange(string json, HashSet<int> ids) => (Json, Ids) = (json, ids);

            internal string Describe(string name, string operation) =>
                HasChanges ? $"已更新 {Ids.Count} 个{name}模板，下一次{operation}使用新版。" : string.Empty;
        }

        private sealed class FrozenTriggerSource : IFileSystemTextLoader
        {
            private readonly ITextAssetLoader _loader;
            private readonly Dictionary<string, string> _documents;
            private readonly Dictionary<(string, string), string[]> _directories;
            internal string Aggregate { get; set; }

            internal FrozenTriggerSource(ITextAssetLoader loader)
            {
                _loader = loader;
                _documents = new Dictionary<string, string>(StringComparer.Ordinal);
                _directories = new Dictionary<(string, string), string[]>();
            }

            private FrozenTriggerSource(FrozenTriggerSource source, string aggregate) =>
                (_documents, _directories, Aggregate) = (source._documents, source._directories, aggregate);

            internal FrozenTriggerSource WithAggregate(string aggregate) => new FrozenTriggerSource(this, aggregate);

            public bool TryLoad(string path, out string text)
            {
                if (path == MobaTriggerPlanLoadProfile.PublishedAggregatePath)
                {
                    if (Aggregate == null && _loader != null && _loader.TryLoadText(path, out var loaded)) Aggregate = loaded;
                    text = Aggregate;
                    return text != null;
                }
                if (_documents.TryGetValue(path, out text)) return true;
                if (_loader == null || !_loader.TryLoadText(path, out text)) return false;
                _documents.Add(path, text);
                return true;
            }

            public IEnumerable<string> GetFiles(string directory, string pattern)
            {
                var key = (directory, pattern);
                if (_directories.TryGetValue(key, out var paths)) return paths;
                paths = (_loader as ITextAssetDirectoryLoader)?.GetTextAssetPaths(directory, pattern)?.ToArray() ?? Array.Empty<string>();
                _directories.Add(key, paths);
                return paths;
            }
        }
    }
}
#endif
