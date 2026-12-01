using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Diagnostics;
using AbilityKit.Game.Editor.Diagnostics;

namespace AbilityKit.Game.Editor
{
    /// <summary>
    /// 读取离线档案里的效果定义、实体关系与执行事实，不用当前工程配置补写历史。
    /// </summary>
    internal sealed class BattleOfflineEffectDetails
    {
        internal string Title { get; private set; }
        internal string Source { get; private set; }
        internal string Target { get; private set; }
        internal string Subject { get; private set; }
        internal string ParameterAvailability { get; private set; }
        internal List<(string Label, string Value)> Configuration { get; } = new List<(string, string)>();
        internal List<(string Label, string Value)> Execution { get; } = new List<(string, string)>();

        internal static BattleOfflineEffectDetails Read(BattleDiagnosticOfflineSession session, in BattleDiagnosticTraceNodeSummary node)
        {
            var details = new BattleOfflineEffectDetails
            {
                Title = BattleDebugDisplayText.TraceKind(node.Kind)
            };
            details.ReadParticipants(session, node.Scope, node.StartFrame, node.SourceObject, node.TargetObject);
            var reference = node.Definition.HasDefinitionId ? node.Definition : node.SkillDefinition;
            details.ReadConfiguration(session, node.Scope, reference, reportMissing: node.Kind == "EffectAction" || node.Kind == "EffectExecution");

            var effect = node.ExecutionFacts;
            if (effect.IsCaptured && effect.HasStageSnapshot)
            {
                details.Execution.Add(("入口状态", $"{effect.StackCount} 层 · 已经过 {effect.ElapsedSeconds:0.###} 秒"));
                details.Execution.Add(("入口剩余 / 总时长", $"{effect.RemainingSeconds:0.###} / {effect.DurationSeconds:0.###} 秒"));
            }
            else if (node.Kind == "EffectExecution")
                details.Execution.Add(("入口参数", effect.IsCaptured ? "档案未记录阶段参数" : Missing(effect.Availability)));

            if (node.Kind == "EffectAction") details.ReadAction(session, in node);
            return details;
        }

        internal static BattleOfflineEffectDetails Read(BattleDiagnosticOfflineSession session, in BattleDiagnosticEvent item)
        {
            var details = new BattleOfflineEffectDetails { Title = BattleDebugDisplayText.EventKind(item.Kind) };
            details.ReadParticipants(session, item.Scope, item.Frame, item.SourceActor, item.TargetActor);
            if (item.SubjectObject.HasRuntimeId)
                details.Subject = BattleDebugOfflineRelations.Caption(session, item.Scope, item.SubjectObject, item.Frame, includeNamedId: false);
            if (item.ConfigId != 0)
                details.ReadConfiguration(session, item.Scope, new BattleDiagnosticDefinitionReference(item.DefinitionKind, item.ConfigId), reportMissing: false);

            if (item.Payload.TryGetDamageCalculation(out var damage)) details.ReadDamage(in damage);
            else if (item.Payload.TryGetBuffLifecycle(out var buff))
            {
                details.Execution.Add(("状态", BattleDebugDisplayText.BuffLifecycleStage(buff.Stage)));
                if (buff.Stage == BattleDiagnosticBuffLifecycleStage.StackChanged)
                    details.Execution.Add(("层数变化", $"{buff.PreviousStackCount} 层 → {buff.StackCount} 层"));
                else if (buff.Stage != BattleDiagnosticBuffLifecycleStage.Removed)
                    details.Execution.Add(("当前层数", $"{buff.StackCount} 层"));
                if (buff.Stage != BattleDiagnosticBuffLifecycleStage.Removed && buff.DurationMilliseconds > 0)
                    details.Execution.Add(("剩余时间", Seconds(buff.RemainingMilliseconds)));
            }
            else if (item.Payload.TryGetTargetSearch(out var search))
            {
                details.Execution.Add(("选目标结果", $"{search.CandidateCount} 个候选 · {search.EligibleCount} 个符合 · 选中 {search.SelectedCount} 个"));
                if (search.SelectedCount == 0)
                    details.Target = "未选中目标";
                else
                {
                    var targets = new List<string>();
                    foreach (var token in (search.SelectedActorIds ?? string.Empty).Split(','))
                    {
                        if (targets.Count == 5) break;
                        if (long.TryParse(token, out var id) && id > 0)
                            targets.Add(ActorCaption(session, item.Scope, id, item.Frame));
                    }
                    if (targets.Count > 0)
                        details.Target = string.Join("、", targets) + (search.SelectedCount > targets.Count ? "（其余见原始事件）" : string.Empty);
                    else if (search.SelectedCount > 0 && !item.TargetActor.HasRuntimeId)
                        details.Target = "档案未提供可解析的选中对象";
                }
            }
            else if (item.Payload.TryGetSkillFailure(out var failure) && !string.IsNullOrWhiteSpace(failure.Message))
                details.Execution.Add(("失败原因", failure.Message));
            else if (item.Payload.TryGetSkillExecution(out var skill))
                details.Execution.Add(("施放阶段", BattleDebugDisplayText.SkillExecutionStage(skill.Stage)));
            else if (item.Outcome == BattleDiagnosticEventOutcome.Succeeded && item.Kind == BattleDiagnosticEventKind.ProjectileHit)
                details.Execution.Add(("命中", "已命中；实际伤害以结算记录为准"));
            else if (item.Kind == BattleDiagnosticEventKind.Damage || item.Kind == BattleDiagnosticEventKind.Heal)
                details.Execution.Add(("结算数值", "档案未提供结构化实际值，原始记录可另行查看"));

            return details;
        }

        private void ReadParticipants(BattleDiagnosticOfflineSession session, BattleDiagnosticSessionScope scope, int frame,
            BattleDiagnosticRuntimeObjectReference source, BattleDiagnosticRuntimeObjectReference target)
        {
            Source = source.HasRuntimeId ? BattleDebugOfflineRelations.Caption(session, scope, in source, frame, includeNamedId: false) : "未记录来源";
            Target = target.HasRuntimeId ? BattleDebugOfflineRelations.Caption(session, scope, in target, frame, includeNamedId: false) : "未记录目标";
            if (Source == Target && source != target)
            {
                Source = BattleDebugOfflineRelations.Caption(session, scope, in source, frame);
                Target = BattleDebugOfflineRelations.Caption(session, scope, in target, frame);
                if (Source == Target)
                {
                    Source += $"（代次 {source.Generation}）";
                    Target += $"（代次 {target.Generation}）";
                }
            }
        }

        private void ReadAction(BattleDiagnosticOfflineSession session, in BattleDiagnosticTraceNodeSummary node)
        {
            var facts = node.ActionFacts;
            if (!facts.IsCaptured)
            {
                Execution.Add(("动作结算", Missing(facts.Availability)));
                return;
            }
            var before = facts.TargetBefore;
            var after = facts.TargetAfter;
            if (facts.HasAfter && before.HasHp && after.HasHp && before.IsSameBinding(in after))
                Execution.Add(("目标生命值快照", $"{before.Hp:0.###} → {after.Hp:0.###}"));
            for (var index = 0; index < Math.Min(5, facts.Commits.Count); index++)
            {
                var commit = facts.Commits[index];
                var recipient = ActorCaption(session, node.Scope, commit.TargetActorId,
                    facts.HasAfter && facts.Frame != facts.EndFrame ? BattleDiagnosticFrames.Invalid : facts.Frame);
                var kind = commit.Kind switch { 0 => "伤害提交", 1 => "治疗提交", 2 => "重生提交", _ => "生命值提交" };
                Execution.Add((kind, $"{recipient} · 实际值 {commit.AppliedValue:0.###} · 生命值 {commit.OldHp:0.###} → {commit.TargetHp:0.###}"));
            }
            if (facts.Commits.Count > 5)
                Execution.Add(("其他提交", $"还有 {facts.Commits.Count - 5} 条留存记录，见技术证据"));
            if (!facts.CommitsComplete || facts.CommitsTruncated)
                Execution.Add(("采集范围", "生命值提交记录不完整"));
            if (facts.Commits.Count == 0 && facts.DamageAvailability == BattleDiagnosticDataAvailability.Available)
            {
                foreach (var result in facts.DamageResults)
                {
                    var calculation = result.Calculation;
                    Execution.Add(("结算目标", ActorCaption(session, node.Scope, result.TargetActorId, result.Frame)));
                    ReadDamage(in calculation);
                    break;
                }
                if (facts.DamageResults.Count > 1 || facts.DamageResultsTruncated)
                    Execution.Add(("其他伤害结算", "完整留存记录与覆盖状态见技术证据"));
            }
        }

        private void ReadDamage(in BattleDiagnosticDamageCalculationPayload damage)
        {
            if (damage.Stage == BattleDiagnosticDamageStage.Completed)
            {
                Execution.Add(("实际扣血", DamageValue(damage.AppliedHpDamageRaw)));
                if (damage.ShieldAbsorbRaw > 0) Execution.Add(("护盾吸收", DamageValue(damage.ShieldAbsorbRaw)));
            }
            else Execution.Add(("伤害结算", damage.Stage switch
            {
                BattleDiagnosticDamageStage.TargetMissing => "未找到目标",
                BattleDiagnosticDamageStage.ShieldCommitRejected => "护盾变更未获提交",
                BattleDiagnosticDamageStage.HealthCommitRejected => "生命值变更未获提交",
                BattleDiagnosticDamageStage.InvalidRequest => "伤害请求无效",
                BattleDiagnosticDamageStage.TransactionRejected => "伤害事务未获提交",
                BattleDiagnosticDamageStage.ExecutionFailed => "执行异常，提交结果需核对",
                BattleDiagnosticDamageStage.PostCommitNotificationFailed => "已提交，后续通知失败",
                _ => "未知阶段，见技术证据"
            }));
            if (damage.HasCalculation)
            {
                Execution.Add(("基础伤害（计算）", DamageValue(damage.BaseDamageRaw)));
                Execution.Add(("减免后伤害（计算）", DamageValue(damage.MitigatedDamageRaw)));
            }
        }

        private void ReadConfiguration(BattleDiagnosticOfflineSession session, BattleDiagnosticSessionScope scope,
            BattleDiagnosticDefinitionReference reference, bool reportMissing)
        {
            var definition = Resolve(session, scope, reference);
            if (definition == null)
            {
                if (reportMissing || reference.HasDefinitionId) ParameterAvailability = "档案未留存可解析的配置参数";
                return;
            }
            if (!string.IsNullOrWhiteSpace(definition.DisplayName)) Title += $" · {definition.DisplayName}";
            foreach (var item in definition.Metadata)
            {
                var field = item.Key switch
                {
                    "cooldownMs" => ("冷却", "秒"), "durationMs" => ("持续", "秒"), "intervalMs" => ("触发间隔", "秒"),
                    "delayMs" => ("生效延迟", "秒"), "lifetimeMs" => ("存续时间", "秒"),
                    "range" => ("施放距离", ""), "radius" => ("半径", ""), "maxDistance" => ("最大行程", ""),
                    "speed" => ("移动速度", ""), "maxTargets" => ("目标数量上限", ""), "maxStacks" => ("叠层上限", "层"),
                    "maxAlivePerOwner" => ("每名所有者存续上限", ""), "eventName" => ("触发事件", ""),
                    "despawnOnOwnerDie" => ("所有者死亡时移除", ""), _ => (null, null)
                };
                if (item.Key == "onHitEffectId" && item.ValueKind == BattleDiagnosticDefinitionMetadataValueKind.Integer &&
                    item.IntegerValue > 0 && item.IntegerValue <= int.MaxValue)
                {
                    var linked = Resolve(session, scope, new BattleDiagnosticDefinitionReference(BattleDiagnosticDefinitionKind.Effect, (int)item.IntegerValue));
                    Configuration.Add(("命中效果", string.IsNullOrWhiteSpace(linked?.DisplayName) ? "有配置引用，档案未留存名称" : linked.DisplayName));
                }
                if (field.Item1 == null) continue;
                var value = item.ValueKind switch
                {
                    BattleDiagnosticDefinitionMetadataValueKind.Integer when field.Item2 == "秒" => Seconds(item.IntegerValue),
                    BattleDiagnosticDefinitionMetadataValueKind.Integer => $"{item.IntegerValue} {field.Item2}".TrimEnd(),
                    BattleDiagnosticDefinitionMetadataValueKind.Number => $"{item.NumberValue:0.###}",
                    BattleDiagnosticDefinitionMetadataValueKind.Boolean => item.BooleanValue ? "是" : "否",
                    BattleDiagnosticDefinitionMetadataValueKind.String => item.StringValue,
                    _ => null
                };
                if (!string.IsNullOrWhiteSpace(value)) Configuration.Add((field.Item1, value));
            }
            if (Configuration.Count == 0) ParameterAvailability = "档案仅留存定义，未提供可读的配置参数";
        }

        private static BattleDiagnosticDefinition Resolve(BattleDiagnosticOfflineSession session, BattleDiagnosticSessionScope scope,
            BattleDiagnosticDefinitionReference reference)
        {
            if (!reference.IsResolved || session.SessionInfo.Scope != scope) return null;
            var result = session.QueryDefinition(1, in reference);
            return result.Items.Count > 0 && result.Items[0].IsResolved ? result.Items[0] : null;
        }

        private static string ActorCaption(BattleDiagnosticOfflineSession session, BattleDiagnosticSessionScope scope, long id, int frame) =>
            BattleDebugOfflineRelations.Caption(session, scope,
                BattleDiagnosticRuntimeObjectReference.Create(BattleDiagnosticRuntimeObjectKind.Actor, id), frame, includeNamedId: false);

        private static string Seconds(long milliseconds) => $"{milliseconds / 1000d:0.###} 秒";
        private static string DamageValue(long raw) => $"{BattleDiagnosticDamageCalculationPayload.ToDisplayValue(raw):0.###}";
        private static string Missing(BattleDiagnosticDataAvailability availability) =>
            availability == BattleDiagnosticDataAvailability.Evicted ? "记录已淘汰" : "档案未采集此快照";
    }
}
