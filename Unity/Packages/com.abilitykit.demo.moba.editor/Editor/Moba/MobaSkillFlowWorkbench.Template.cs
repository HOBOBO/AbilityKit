using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using AbilityKit.BattleScenario.Editor;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Game.Battle.Moba.Config;
using AbilityKit.Scenario;
using Sirenix.OdinInspector;
using Sirenix.OdinInspector.Editor;
using UnityEditor;
using UnityEngine;

namespace AbilityKit.Ability.Impl.BattleDemo.Moba.Editor
{
    internal sealed partial class MobaSkillFlowWorkbench
    {
        private void OpenProjectileTemplate()
        {
            RequireEdit();
            var flow = _flow;
            var skillId = _skillId;
            if (flow == null || Skill?.Value<int>("CastFlowId") != flow.Id)
                throw new InvalidOperationException("请先切换到技能的施法 Flow。");

            var dialog = CreateInstance<MobaProjectileDraftWindow>();
            dialog.Configure(skillId, flow.Id, phase =>
            {
                RequireEdit();
                if (!ReferenceEquals(flow, _flow) || _skillId != skillId)
                    throw new InvalidOperationException("技能或 Flow 已切换，请重新打开模板。");
                if (Skill?.Value<int>("PreCastFlowId") == flow.Id ||
                    Consumers(_content.Rows(MobaExplainPublishedContent.Skills), flow.Id).Any(row => row.Value<int>("Id") != skillId))
                    throw new InvalidOperationException("此 Flow 被其他技能或预施法共享。模板不会修改共享 Flow；请在普通阶段编辑中处理。");
                var draft = flow.PreviewAppend(phase);
                var compiled = MobaSkillPipelineExporter.CompileFlow(draft);
                var (configs, triggers) = MobaExplainWorkbenchTools.ReadPublishedValidationInputs();
                var report = new MobaRuntimeValidationReport();
                MobaBattleConfigReferenceValidator.ValidateSkillFlow(configs, triggers, report, new SkillFlowMO(compiled), "flow", skillId);
                if (report.ErrorCount > 0) throw new InvalidOperationException(string.Join("\n", report.Entries
                    .Where(entry => entry.Severity == MobaRuntimeValidationSeverity.Error).Select(entry => $"{entry.Path}：{entry.Message}")));
                if (!EditorUtility.DisplayDialog("追加发射阶段", $"在 Flow #{flow.Id} 末尾新增一个 ActionEditor 时间轴阶段。" +
                    "不会替换已有阶段；确认现有流程不会重复发射。", "追加草稿", "取消")) return false;
                if (!AddWorkbenchPhase(flow, null, phase)) return false;
                SetMessage("已追加投射物发射阶段，可撤销；未保存或发布。请用命中、落空用例确认实际行为。");
                return true;
            });
            dialog.titleContent = new GUIContent("定向投射物制作模板");
            dialog.minSize = new Vector2(455, 505);
            dialog.ShowUtility();
        }
    }

    /// <summary>
    /// 为已有发射规则准备时间轴阶段和一对独立验收草稿；不创建技能、Trigger、投射物资产或发布 Flow。
    /// </summary>
    internal sealed class MobaProjectileDraftWindow : OdinEditorWindow
    {
        [ShowInInspector, BoxGroup("当前技能"), HideLabel, DisplayAsString]
        private string _context;
        [BoxGroup("1 · 发射阶段"), LabelText("已发布的发射 Trigger ID"), MinValue(1), SerializeField]
        private int _triggerId;
        [BoxGroup("1 · 发射阶段"), LabelText("阶段时长 (ms)"), MinValue(1), SerializeField]
        private int _duration = 800;
        [BoxGroup("1 · 发射阶段"), LabelText("发射打点 (ms)"), MinValue(0), SerializeField]
        private int _release = 250;
        [BoxGroup("2 · 命中 / 落空验收"), LabelText("引用 .battlescene"), Sirenix.OdinInspector.FilePath(Extensions = "battlescene", AbsolutePath = true), SerializeField]
        private string _scene = "";
        [BoxGroup("2 · 命中 / 落空验收"), LabelText("施法者别名"), SerializeField]
        private string _caster = "caster";
        [BoxGroup("2 · 命中 / 落空验收"), LabelText("实际技能槽号"), MinValue(1), SerializeField]
        private int _slot = 1;
        [BoxGroup("2 · 命中 / 落空验收"), LabelText("DamageApply 配置 ID"), MinValue(1), SerializeField]
        private int _damageId;
        [BoxGroup("2 · 命中 / 落空验收"), LabelText("命中方向（世界坐标）"), SerializeField]
        private Vector3 _hit = Vector3.forward;
        [BoxGroup("2 · 命中 / 落空验收"), LabelText("落空方向（世界坐标）"), SerializeField]
        private Vector3 _miss = Vector3.right;
        [ShowInInspector, HideLabel, DisplayAsString(false)]
        private string _status = "请已有发射规则先走 Trigger 的正常发布流程。验收方向请按场景站位调整。";
        private Func<SkillTimelinePhaseDef, bool> _append;
        private int _skillId;

        internal void Configure(int skillId, int flowId, Func<SkillTimelinePhaseDef, bool> append)
        {
            _skillId = skillId;
            _context = $"技能 #{skillId} · 施法 Flow #{flowId} · 仅创建草稿";
            _append = append;
        }

        [BoxGroup("1 · 发射阶段"), Button("追加发射阶段草稿"), EnableIf(nameof(CanAppend))]
        private void AppendPhase() => Run(() =>
        {
            if (_append?.Invoke(MobaProjectileDraft.BuildPhase(_triggerId, _duration, _release)) == true)
            {
                _append = null;
                _status = "阶段已追加，可回技能管线编辑或撤销。";
            }
        });

        private bool CanAppend => _append != null && !EditorApplication.isPlayingOrWillChangePlaymode;

        [BoxGroup("2 · 命中 / 落空验收"), HorizontalGroup("2 · 命中 / 落空验收/用例"), Button("打开命中用例草稿")]
        private void OpenHit() => Run(() => OpenCase(true));

        [BoxGroup("2 · 命中 / 落空验收"), HorizontalGroup("2 · 命中 / 落空验收/用例"), Button("打开落空用例草稿")]
        private void OpenMiss() => Run(() => OpenCase(false));

        private void OpenCase(bool hit)
        {
            if (_skillId <= 0 || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请在 Edit Mode 从技能管线打开模板。");
            if (!File.Exists(_scene) || !string.Equals(Path.GetExtension(_scene), ".battlescene", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请选择已保存的 .battlescene 文件。");
            var scene = Path.GetFullPath(_scene);
            var title = $"技能 #{_skillId} · 投射物{(hit ? "命中" : "落空")}";
            var dsl = MobaProjectileDraft.BuildCaseDsl(_skillId, _caster, _slot, _damageId, _hit, _miss, hit);
            var template = new BattleScenarioAcceptanceTemplate(title, Path.GetFileName(scene), "只输入一次方向施法",
                hit ? "出现该技能的施法及指定伤害事件" : "出现该技能的施法，不出现指定伤害事件", () => scene, dsl);
            if (!EditorUtility.DisplayDialog("在 Battle Scenario 打开草稿", "将切换当前用例。请先保存上一份修改；也可以在用例编辑器撤销本次切换。", "打开草稿", "取消")) return;
            var window = GetWindow<BattleScenarioWindow>("战斗测试用例编辑器");
            ValidateSlot(window.CompileDslDraft(dsl, scene).Scenario, _caster, _slot, _skillId);
            window.CreateAcceptanceDraft(template);
            window.Show();
            window.Focus();
            _status = "已打开验收草稿。请检查断言和场景站位，再从 Battle Scenario 保存。";
        }

        private static void ValidateSlot(TestScenario scenario, string caster, int slot, int skillId)
        {
            var actor = scenario.Actors.Single(item => string.Equals(item.Alias, caster, StringComparison.OrdinalIgnoreCase));
            if (!MobaResolvedHeroLoadoutResolver.TryResolve(MobaConfigLoader.LoadDefault(), actor.HeroId, out var resolved, out var error))
                throw new InvalidOperationException(error);
            if (actor.SkillIds is { Length: > 0 })
                resolved = new MobaResolvedHeroLoadout(resolved.HeroId, resolved.Character, resolved.AttributeTemplate,
                    resolved.BasicAttackSkillId, actor.SkillIds, resolved.PassiveSkillIds);
            if (!new MobaActorSkillLoadoutInitializer().TryPrepare(in resolved, out var loadout, out error))
                throw new InvalidOperationException(error);
            if (SkillRuntimeSlots.Find(loadout.ActiveSkills, slot)?.SkillId != skillId)
                throw new InvalidOperationException($"场景角色 {caster} 的槽位 {slot} 未装配技能 #{skillId}。");
        }

        private void Run(Action action)
        {
            try { action(); }
            catch (Exception error) { _status = error.Message; }
        }
    }

    /// <summary>
    /// 将表单输入转换成现有 Flow 阶段和 Battle Scenario DSL，不修改作者数据。
    /// </summary>
    internal static class MobaProjectileDraft
    {
        internal static SkillTimelinePhaseDef BuildPhase(int triggerId, int duration, int release)
        {
            if (triggerId <= 0 || duration <= 0 || release < 0 || release >= duration)
                throw new ArgumentException("请填写有效的 Trigger ID，并让发射打点在阶段结束之前。");
            return new SkillTimelinePhaseDef
            {
                Timeline = new SkillTimelinePhaseDTO
                {
                    DurationMs = duration,
                    Events = new[] { new SkillTimelineEventDTO { AtMs = release, EffectId = triggerId, AbortOnFailure = true } }
                }
            };
        }

        internal static string BuildCaseDsl(int skillId, string caster, int slot, int damageId, Vector3 hit, Vector3 miss, bool expectHit)
        {
            if (skillId <= 0 || slot <= 0 || damageId <= 0 || !Regex.IsMatch(caster ?? "", @"\A[A-Za-z0-9_-]+\z"))
                throw new ArgumentException("请填写有效的技能槽、伤害配置 ID 与场景施法者别名（字母、数字、下划线或连字符）。");
            if (!Valid(hit) || !Valid(miss) || Vector3.Dot(hit.normalized, miss.normalized) > 0.999f)
                throw new ArgumentException("命中与落空方向必须有效且不同。");
            var direction = (expectHit ? hit : miss).normalized;
            var vector = FormattableString.Invariant($"{direction.x:G9},{direction.y:G9},{direction.z:G9}");
            return FormattableString.Invariant($"case skill-{skillId}-projectile-{(expectHit ? "hit" : "miss")}\ntag acceptance-template\nexecution settle=4500\nseed 12345\ncast {caster} slot={slot} at=600ms dir={vector}\nexpect trace SkillCast config={skillId}\nexpect {(expectHit ? "trace" : "no-trace")} DamageApply config={damageId}");

            static bool Valid(Vector3 value) => !float.IsNaN(value.sqrMagnitude) && !float.IsInfinity(value.sqrMagnitude) && value.sqrMagnitude > 0.0001f;
        }
    }
}
