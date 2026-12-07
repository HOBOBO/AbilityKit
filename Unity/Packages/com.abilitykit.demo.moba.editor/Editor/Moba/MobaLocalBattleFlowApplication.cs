using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Config.BattleDemo;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Game;
using AbilityKit.Game.Flow;
using AbilityKit.Triggering.Runtime.Plan.Json;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using static AbilityKit.Ability.Impl.BattleDemo.Moba.Editor.MobaExplainPublishedContent;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    /// <summary>
    /// 在本机 Play Mode 内请求重开，不保存或发布资产，以新世界实际加载的 Flow 为确认依据。
    /// </summary>
    internal static class MobaLocalBattleFlowApplication
    {
        internal static string Status { get; private set; }
        private static Task<string> _pending;

        static MobaLocalBattleFlowApplication() => EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.EnteredPlayMode) Status = null;
        };

        internal static bool CanApply(out string reason)
        {
            if (_pending != null && !_pending.IsCompleted)
            {
                reason = "正在等待本地战斗应用配置。";
                return false;
            }
            if (!TryGetHost(out var flow))
            {
                reason = "请先在当前 Unity Play Mode 进入本地战斗。";
                return false;
            }
            return flow.CanRestartEditorLocalBattle(out reason);
        }

        internal static async void Apply()
        {
            if (!CanApply(out var reason)) { Status = reason; return; }
            if (!EditorUtility.DisplayDialog("应用已发布 Flow", "将结束当前本地测试战斗，按原设置开新局（当前局内进度不保留）。只读取已发布配置，不保存或发布草稿。", "预检并重开", "取消")) return;
            Status = "预检已发布 Flow…";
            try
            {
                if (!TryGetHost(out var flow)) throw new InvalidOperationException("本地宿主已退出。");
                var path = PublishedPath(Flows);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                var snapshot = Snapshot.Parse(File.ReadAllText(Absolute(path)));
                _pending = flow.RestartEditorLocalBattle(snapshot.Validate, snapshot.Verify);
                Status = $"待应用：正在重开本地战斗（Flow {snapshot.Revision}）。";
                var applied = await _pending;
                Status = $"已生效：Flow {applied}。";
            }
            catch (Exception error)
            {
                Status = $"未确认应用：{error.Message}";
            }
            finally
            {
                _pending = null;
            }
        }

        private static bool TryGetHost(out GameFlowDomain flow)
        {
            flow = null;
            return EditorApplication.isPlaying && GameEntry.IsInitialized && GameEntry.Instance.TryGet(out flow) && flow != null;
        }

        /// <summary>
        /// 固定请求时的发布内容；用当前对局依赖预检，用新对局数据库做回读确认。
        /// </summary>
        internal sealed class Snapshot
        {
            private readonly Dictionary<int, SkillFlowDTO> _rows;
            internal string Revision { get; }

            private Snapshot(Dictionary<int, SkillFlowDTO> rows)
            {
                _rows = rows;
                using var sha = SHA256.Create();
                var json = MobaSkillPipelineExporter.RuntimeContent(rows.Values.OrderBy(row => row.Id).ToArray()).ToString(Formatting.None);
                Revision = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(json)), 0, 6).Replace("-", string.Empty).ToLowerInvariant();
            }

            internal static Snapshot Parse(string json)
            {
                var authored = JArray.Parse(json);
                var rows = (SkillFlowDTO[])JsonNetMobaConfigDtoDeserializer.Instance.DeserializeDtoArray(json, typeof(SkillFlowDTO));
                if (rows.Length == 0 || rows.Length != authored.Count) throw new InvalidDataException("已发布 Flow 为空或含有无效行。");
                var byId = new Dictionary<int, SkillFlowDTO>();
                foreach (var row in rows)
                {
                    if (row == null || row.Id <= 0 || !byId.TryAdd(row.Id, row))
                        throw new InvalidDataException($"已发布 Flow 的 ID 为空、无效或重复：{row?.Id}。");
                }
                return new Snapshot(byId);
            }

            internal void Validate(IWorldResolver services)
            {
                var configs = GetConfigs(services);
                if (!services.TryResolve<TriggerPlanJsonDatabase>(out var triggers) || triggers == null)
                    throw new InvalidOperationException("本地对局缺少已加载的 Trigger 配置。");

                Validate(configs, triggers);
            }

            internal void Validate(MobaConfigDatabase configs, TriggerPlanJsonDatabase triggers)
            {
                var report = new MobaRuntimeValidationReport();
                foreach (var skill in configs.GetAllSkills())
                {
                    ValidateReference(skill.Id, skill.PreCastFlowId, "preCastFlow");
                    ValidateReference(skill.Id, skill.CastFlowId, "castFlow");
                }
                if (report.HasErrors)
                {
                    var firstError = report.Entries.First(entry => entry.Severity == MobaRuntimeValidationSeverity.Error);
                    throw new InvalidDataException($"发布 Flow 预检失败（{report.ErrorCount} 个错误）：{report.FormatEntry(firstError)}");
                }

                void ValidateReference(int skillId, int flowId, string field)
                {
                    if (flowId <= 0) return;
                    if (!_rows.TryGetValue(flowId, out var flow))
                        throw new InvalidDataException($"技能 #{skillId} 引用的 Flow #{flowId} 未发布。");
                    MobaBattleConfigReferenceValidator.ValidateSkillFlow(configs, triggers, report,
                        new SkillFlowMO(flow), $"skill.{skillId}.{field}.{flowId}", skillId);
                }
            }

            internal string Verify(IWorldResolver services)
            {
                ConfirmLoaded(GetConfigs(services));
                return Revision;
            }

            internal void ConfirmLoaded(MobaConfigDatabase configs)
            {
                if (configs.GetTable<SkillFlowMO>().Count != _rows.Count)
                    throw new InvalidOperationException("新对局加载的 Flow 数量与申请版本不同。");
                foreach (var expected in _rows.Values)
                    if (!configs.TryGetSkillFlow(expected.Id, out var loaded) || !JToken.DeepEquals(
                        MobaSkillPipelineExporter.RuntimeContent(new SkillFlowMO(expected)), MobaSkillPipelineExporter.RuntimeContent(loaded)))
                        throw new InvalidOperationException($"新对局加载的 Flow #{expected.Id} 与申请版本不同。");
            }

            private static MobaConfigDatabase GetConfigs(IWorldResolver services) =>
                services.TryResolve<MobaConfigDatabase>(out var configs) && configs != null
                    ? configs : throw new InvalidOperationException("本地对局配置库不可用。");
        }
    }
}
