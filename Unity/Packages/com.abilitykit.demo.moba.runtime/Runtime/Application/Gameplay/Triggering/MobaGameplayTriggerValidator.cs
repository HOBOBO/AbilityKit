using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Config.BattleDemo.MO;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Gameplay.Structures;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using EActionScheduleMode = AbilityKit.Triggering.Runtime.Config.EActionScheduleMode;

namespace AbilityKit.Demo.Moba.Gameplay.Triggering
{
    public sealed class MobaGameplayTriggerRuntimeValidator : IMobaRuntimeValidator
    {
        public string Name => "gameplay.trigger";

        public void Validate(in MobaRuntimeValidationContext context, MobaRuntimeValidationReport report)
        {
            if (report == null) return;

            context.TryResolve<TriggerPlanJsonDatabase>(out var db);
            context.TryResolve<MobaEventSubscriptionRegistry>(out var eventRegistry);
            context.TryResolve<MobaConfigDatabase>(out var configs);
            MobaGameplayTriggerValidator.ValidateDatabase(db, eventRegistry, report, configs);
        }
    }

    public static class MobaGameplayTriggerValidator
    {
        private const string Source = "gameplay.trigger";

        public static bool Validate(TriggerPlanJsonDatabase db, MobaEventSubscriptionRegistry eventRegistry, MobaConfigDatabase configs = null)
        {
            var report = new MobaRuntimeValidationReport();
            ValidateDatabase(db, eventRegistry, report, configs);
            Report(report);
            return !report.HasErrors;
        }

        public static void ValidateDatabase(TriggerPlanJsonDatabase db, MobaEventSubscriptionRegistry eventRegistry, MobaRuntimeValidationReport report, MobaConfigDatabase configs = null)
        {
            if (report == null) return;

            if (db?.Records == null || db.Records.Count == 0)
            {
                report.Info(Source, "trigger.database", "gameplay trigger database is empty");
                return;
            }

            var support = new MobaPayloadReadSupport(configs);
            for (int i = 0; i < db.Records.Count; i++)
            {
                var record = db.Records[i];
                if (!IsGameplayRecord(record))
                {
                    continue;
                }

                ValidateRecord(record, eventRegistry, support, $"trigger[{record.TriggerId}:{record.EventName}]", report);
            }
        }

        public static bool ValidateGameplay(GameplayMO gameplay, TriggerPlanJsonDatabase db, MobaEventSubscriptionRegistry eventRegistry, MobaConfigDatabase configs = null)
        {
            var report = new MobaRuntimeValidationReport();
            ValidateGameplay(gameplay, db, eventRegistry, report, configs);
            Report(report);
            return !report.HasErrors;
        }

        public static void ValidateGameplay(GameplayMO gameplay, TriggerPlanJsonDatabase db, MobaEventSubscriptionRegistry eventRegistry, MobaRuntimeValidationReport report, MobaConfigDatabase configs = null)
        {
            if (report == null) return;

            if (gameplay == null)
            {
                AddError(report, "gameplay", "gameplay config is null");
                return;
            }

            if (db == null)
            {
                AddError(report, $"gameplay[{gameplay.Id}]", "trigger database is null", gameplay.Id.ToString());
                return;
            }

            var triggerIds = gameplay.TriggerIds;
            if (triggerIds == null || triggerIds.Count == 0)
            {
                AddError(report, $"gameplay[{gameplay.Id}]", "gameplay has no trigger ids", gameplay.Id.ToString());
                return;
            }

            var support = new MobaPayloadReadSupport(configs);
            var seen = new HashSet<int>();
            var hasTimeExpiredRule = false;
            for (int i = 0; i < triggerIds.Count; i++)
            {
                var triggerId = triggerIds[i];
                var path = $"gameplay[{gameplay.Id}].triggerIds[{i}]={triggerId}";
                if (triggerId <= 0 || !seen.Add(triggerId))
                {
                    AddError(report, path, "invalid or duplicate trigger id", triggerId.ToString());
                    continue;
                }
                if (!db.TryGetRecordByTriggerId(triggerId, out var record))
                {
                    AddError(report, path, "trigger id not found in trigger database", triggerId.ToString());
                    continue;
                }

                var hasEndGame = ValidateRecord(record, eventRegistry, support, path, report);
                if (record.EventName == GameplayTriggerEvents.TimeExpired && hasEndGame)
                    hasTimeExpiredRule = true;
            }
            if (gameplay.DefaultDurationMs > 0 && !hasTimeExpiredRule)
                AddError(report, $"gameplay[{gameplay.Id}]", "timed gameplay requires gameplay.time_expired trigger with end_game action", gameplay.Id.ToString());
        }

        private static bool ValidateRecord(
            TriggerPlanJsonDatabase.Record record,
            MobaEventSubscriptionRegistry eventRegistry,
            MobaPayloadReadSupport support,
            string path,
            MobaRuntimeValidationReport report)
        {
            var businessId = record.TriggerId == 0 ? null : record.TriggerId.ToString();
            ValidateEvent(record, eventRegistry, path, report, businessId);
            Type payloadType = null;
            eventRegistry?.TryGetArgsType(record.EventName, out payloadType);
            payloadType = MobaTriggerEventCatalog.ResolveSubscriptionPayloadType(record.EventName, payloadType, record.Scope);
            return ValidatePlan(record, path, report, businessId, fieldId => support.IsUnsupported(payloadType, fieldId));
        }

        private static void Report(MobaRuntimeValidationReport report)
        {
            if (report == null) return;
            if (report.Entries.Count == 0)
            {
                MobaRuntimeLog.Info(MobaRuntimeLogModule.Triggering, MobaRuntimeLogPurpose.Validation, nameof(MobaGameplayTriggerValidator), "validation completed. gameplay trigger configs are valid");
                return;
            }

            MobaRuntimeLog.Warning(
                MobaRuntimeLogModule.Triggering,
                MobaRuntimeLogPurpose.Validation,
                nameof(MobaGameplayTriggerValidator),
                "validation completed. " + report.FormatSummary() +
                (report.HasErrors ? "\n" + report.FormatAllEntries() : string.Empty));
        }

        private static bool IsGameplayRecord(TriggerPlanJsonDatabase.Record record)
        {
            return !string.IsNullOrEmpty(record.EventName)
                   && record.EventName.StartsWith("gameplay.", StringComparison.OrdinalIgnoreCase);
        }

        private static void ValidateEvent(
            TriggerPlanJsonDatabase.Record record,
            MobaEventSubscriptionRegistry eventRegistry,
            string path,
            MobaRuntimeValidationReport report,
            string businessId)
        {
            if (record.EventId == 0)
            {
                AddError(report, path, "event id is empty", businessId);
            }

            if (record.Scope != TriggerPlanScope.Global)
            {
                AddWarning(report, path, $"gameplay trigger scope is {record.Scope}; lifecycle gameplay events are normally global", businessId);
            }

            if (eventRegistry == null || !eventRegistry.TryGetArgsType(record.EventName, out var argsType) || argsType == null)
            {
                AddError(report, path, $"event '{record.EventName}' is not registered in MobaEventSubscriptionRegistry", businessId);
            }
        }

        private static bool ValidatePlan(TriggerPlanJsonDatabase.Record record, string path, MobaRuntimeValidationReport report, string businessId, Func<int, bool> isUnsupported)
        {
            var plan = record.Plan;
            ValidatePayloadRef(plan.PredicateArg0, path + ".predicate.arg0", report, businessId, isUnsupported);
            ValidatePayloadRef(plan.PredicateArg1, path + ".predicate.arg1", report, businessId, isUnsupported);
            ValidatePredicateExpr(plan.PredicateExpr, path + ".predicate", report, businessId, isUnsupported);

            var hasEndGame = false;
            var hasActions = false;
            foreach (var (action, actionPath) in MobaEffectiveTriggerActions.Enumerate(record, path))
            {
                hasActions = true;
                if (record.ExecutionRoot != null && action.Schedule.Mode != EActionScheduleMode.Immediate)
                    AddError(report, actionPath, "execution tree action must use an explicit scheduled node, not flat action scheduling", businessId);
                ValidateAction(action, actionPath, report, businessId, isUnsupported);
                hasEndGame |= action.Id.Value == TriggeringConstants.EndGameId.Value;
            }
            if (!hasActions)
                AddError(report, path, record.ExecutionRoot == null
                    ? "gameplay trigger has no actions"
                    : "gameplay execution root has no actions", businessId);

            return hasEndGame;
        }

        private static void ValidatePredicateExpr(PredicateExprPlan expr, string path, MobaRuntimeValidationReport report, string businessId, Func<int, bool> isUnsupported)
        {
            if (expr.Nodes == null)
            {
                return;
            }

            for (int i = 0; i < expr.Nodes.Length; i++)
            {
                var node = expr.Nodes[i];
                if (node.Kind != EBoolExprNodeKind.CompareNumeric)
                {
                    continue;
                }

                ValidatePayloadRef(node.Left, $"{path}.nodes[{i}].left", report, businessId, isUnsupported);
                ValidatePayloadRef(node.Right, $"{path}.nodes[{i}].right", report, businessId, isUnsupported);
            }
        }

        private static void ValidateAction(ActionCallPlan action, string path, MobaRuntimeValidationReport report, string businessId, Func<int, bool> isUnsupported)
        {
            if (!ActionSchemaRegistry.TryGet(action.Id, out var schema) || schema == null)
            {
                AddError(report, path, $"action schema is not registered. actionId={action.Id.Value}", businessId);
            }
            else if (!schema.TryValidateArgs(ToArgsArray(action), out var error))
            {
                AddError(report, path, $"action args invalid. actionId={action.Id.Value}, error={error}", businessId);
            }

            ValidatePayloadRef(action.Arg0, path + ".arg0", report, businessId, isUnsupported);
            ValidatePayloadRef(action.Arg1, path + ".arg1", report, businessId, isUnsupported);
            if (action.Args != null)
            {
                foreach (var pair in action.Args)
                    ValidatePayloadRef(pair.Value.Ref, path + "." + pair.Key, report, businessId, isUnsupported);
            }
        }

        private static KeyValuePair<string, ActionArgValue>[] ToArgsArray(ActionCallPlan action)
        {
            if (action.Args != null && action.Args.Count > 0)
            {
                var args = new KeyValuePair<string, ActionArgValue>[action.Args.Count];
                var index = 0;
                foreach (var pair in action.Args)
                {
                    args[index++] = pair;
                }

                return args;
            }

            if (action.Arity <= 0)
            {
                return Array.Empty<KeyValuePair<string, ActionArgValue>>();
            }

            var positional = new List<KeyValuePair<string, ActionArgValue>>(action.Arity);
            positional.Add(new KeyValuePair<string, ActionArgValue>("arg0", ActionArgValue.Of(action.Arg0, "arg0")));
            if (action.Arity > 1)
            {
                positional.Add(new KeyValuePair<string, ActionArgValue>("arg1", ActionArgValue.Of(action.Arg1, "arg1")));
            }

            return positional.ToArray();
        }

        private static void ValidatePayloadRef(NumericValueRef valueRef, string path, MobaRuntimeValidationReport report, string businessId, Func<int, bool> isUnsupported)
        {
            if (valueRef.Kind != ENumericValueRefKind.PayloadField)
            {
                return;
            }

            if (valueRef.FieldId == 0 ||
                isUnsupported(valueRef.FieldId))
            {
                AddError(report, path, $"unknown gameplay/battle payload field id={valueRef.FieldId}", businessId);
            }
        }

        private static void AddError(MobaRuntimeValidationReport report, string path, string message, string businessId = null)
        {
            report?.Error(Source, path, message, businessId);
        }

        private static void AddWarning(MobaRuntimeValidationReport report, string path, string message, string businessId = null)
        {
            report?.Warning(Source, path, message, businessId);
        }
    }
}
