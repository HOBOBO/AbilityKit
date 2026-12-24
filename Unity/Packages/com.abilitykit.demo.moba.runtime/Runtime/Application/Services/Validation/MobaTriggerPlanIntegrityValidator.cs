using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Systems;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Payload;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Config.Plans;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using AbilityKit.Triggering.Variables.Numeric;

namespace AbilityKit.Demo.Moba.Services
{
    public sealed class MobaTriggerPlanIntegrityValidator : IMobaRuntimeValidator
    {
        public const string SourceName = "trigger.plan.integrity";

        public string Name => SourceName;

        public void Validate(in MobaRuntimeValidationContext context, MobaRuntimeValidationReport report)
        {
            if (report == null) return;

            if (!context.TryResolve<TriggerPlanJsonDatabase>(out var database) || database == null)
            {
                report.Error(SourceName, "trigger.database", "TriggerPlanJsonDatabase is required for trigger plan integrity validation.", nameof(TriggerPlanJsonDatabase), blocksStartup: true, category: MobaRuntimeValidationCategory.Config);
                return;
            }

            context.TryResolve<MobaEventSubscriptionRegistry>(out var eventRegistry);
            context.TryResolve<IPayloadAccessorRegistry>(out var payloadRegistry);
            context.TryResolve<MobaConfigDatabase>(out var configs);
            ValidateDatabase(database, eventRegistry, payloadRegistry, report, configs);
        }

        public static void ValidateDatabase(
            TriggerPlanJsonDatabase database,
            MobaEventSubscriptionRegistry eventRegistry,
            IPayloadAccessorRegistry payloadRegistry,
            MobaRuntimeValidationReport report, MobaConfigDatabase configs = null)
        {
            if (report == null) return;
            var records = database?.Records;
            if (records == null || records.Count == 0)
            {
                report.Error(SourceName, "trigger.database.records", "TriggerPlanJsonDatabase has no records; configured trigger plans cannot execute during battle bootstrap.", nameof(TriggerPlanJsonDatabase), code: "moba.trigger.plan.empty", category: MobaRuntimeValidationCategory.Config);
                return;
            }

            var ids = new HashSet<int>();
            var support = new MobaPayloadReadSupport(configs, payloadRegistry);
            var arguments = Array.Empty<KeyValuePair<string, ActionArgValue>>();
            for (int i = 0; i < records.Count; i++)
            {
                var record = records[i];
                var path = $"trigger.records[{i}].{record.TriggerId}";
                ValidateRecord(database, eventRegistry, support, record, path, ids, report, ref arguments);
            }
        }

        private static void ValidateRecord(
            TriggerPlanJsonDatabase database,
            MobaEventSubscriptionRegistry eventRegistry,
            MobaPayloadReadSupport support,
            TriggerPlanJsonDatabase.Record record,
            string path,
            HashSet<int> ids,
            MobaRuntimeValidationReport report,
            ref KeyValuePair<string, ActionArgValue>[] arguments)
        {
            var businessId = record.TriggerId > 0 ? record.TriggerId.ToString() : null;
            if (record.TriggerId <= 0)
            {
                report.Error(SourceName, path + ".triggerId", "trigger id must be positive.", businessId, category: MobaRuntimeValidationCategory.Config);
                return;
            }

            if (!ids.Add(record.TriggerId))
            {
                report.Error(SourceName, path + ".triggerId", "duplicated trigger id in TriggerPlanJsonDatabase records.", businessId, code: "moba.trigger.plan.duplicate_id", category: MobaRuntimeValidationCategory.Config, businessNumericId: record.TriggerId);
            }

            if (!database.TryGetRecordByTriggerId(record.TriggerId, out _))
            {
                report.Error(SourceName, path + ".index", "trigger record is not reachable from TriggerPlanJsonDatabase.TryGetRecordByTriggerId; database indexes are inconsistent.", businessId, code: "moba.trigger.plan.index_missing", category: MobaRuntimeValidationCategory.Config, businessNumericId: record.TriggerId);
            }

            if (!database.TryGetPlanByTriggerId(record.TriggerId, out _))
            {
                report.Error(SourceName, path + ".planIndex", "trigger plan is not reachable from TriggerPlanJsonDatabase.TryGetPlanByTriggerId; effect execution cannot resolve this trigger.", businessId, code: "moba.trigger.plan.plan_index_missing", category: MobaRuntimeValidationCategory.Config, businessNumericId: record.TriggerId);
            }

            var argsType = ResolveEventArgsType(record, eventRegistry);
            ValidateScopeAndEvent(record, eventRegistry, argsType, path, businessId, report);
            var payloadType = MobaTriggerEventCatalog.ResolveSubscriptionPayloadType(record.EventName, argsType, record.Scope);
            ValidatePlan(database, record, payloadType, support, path + ".plan", businessId, report, ref arguments);
        }

        private static void ValidateScopeAndEvent(TriggerPlanJsonDatabase.Record record, MobaEventSubscriptionRegistry eventRegistry, Type argsType, string path, string businessId, MobaRuntimeValidationReport report)
        {
            if (!Enum.IsDefined(typeof(TriggerPlanScope), record.Scope))
            {
                report.Error(SourceName, path + ".scope", $"trigger plan scope is not recognized. scope={record.Scope}", businessId, code: "moba.trigger.plan.invalid_scope", category: MobaRuntimeValidationCategory.Config, businessNumericId: record.TriggerId);
            }

            var hasEventName = !string.IsNullOrWhiteSpace(record.EventName);
            var hasEventId = record.EventId != 0;
            if (!hasEventName && !hasEventId)
            {
                // Eventless records are explicit plans resolved and executed by trigger id.
                return;
            }

            if (!hasEventName)
            {
                report.Error(SourceName, path + ".eventName", $"{record.Scope} trigger plan with an event id must declare event name.", businessId, code: "moba.trigger.plan.event_name_missing", category: MobaRuntimeValidationCategory.Config, businessNumericId: record.TriggerId);
                return;
            }

            if (!hasEventId)
            {
                report.Error(SourceName, path + ".eventId", $"{record.Scope} trigger plan with an event name must declare non-zero event id.", businessId, code: "moba.trigger.plan.event_id_missing", category: MobaRuntimeValidationCategory.Config, businessNumericId: record.TriggerId);
                return;
            }

            var expectedEventId = TriggeringIdUtil.GetEventEid(record.EventName);
            if (record.EventId != expectedEventId)
            {
                report.Error(
                    SourceName,
                    path + ".eventId",
                    $"trigger event id does not match the stable id derived from event name. eventName={record.EventName}, expected={expectedEventId}, actual={record.EventId}",
                    businessId,
                    code: "moba.trigger.plan.event_id_mismatch",
                    category: MobaRuntimeValidationCategory.Config,
                    businessNumericId: record.TriggerId);
            }

            if (eventRegistry == null)
            {
                report.Warning(SourceName, path + ".eventRegistry", "MobaEventSubscriptionRegistry is not resolved; event args type cannot be checked.", businessId, code: "moba.trigger.plan.event_registry_missing", category: MobaRuntimeValidationCategory.Config, businessNumericId: record.TriggerId);
                return;
            }

            if (argsType == null)
            {
                report.Error(SourceName, path + ".eventName", $"trigger event is not registered. eventName={record.EventName}", businessId, code: "moba.trigger.plan.event_unregistered", category: MobaRuntimeValidationCategory.Config, businessNumericId: record.TriggerId);
            }
        }

        private static Type ResolveEventArgsType(
            TriggerPlanJsonDatabase.Record record,
            MobaEventSubscriptionRegistry eventRegistry)
        {
            if (eventRegistry == null || string.IsNullOrWhiteSpace(record.EventName)) return null;
            return eventRegistry.TryGetArgsType(record.EventName, out var argsType) ? argsType : null;
        }

        private static void ValidatePlan(
            TriggerPlanJsonDatabase database,
            TriggerPlanJsonDatabase.Record record,
            Type argsType,
            MobaPayloadReadSupport support,
            string path,
            string businessId,
            MobaRuntimeValidationReport report,
            ref KeyValuePair<string, ActionArgValue>[] arguments)
        {
            var plan = record.Plan;
            ValidateNumericRef(plan.PredicateArg0, argsType, support, path, businessId, report, ".predicate.arg0");
            ValidateNumericRef(plan.PredicateArg1, argsType, support, path, businessId, report, ".predicate.arg1");
            ValidatePredicateExpr(plan.PredicateExpr, argsType, support, path, businessId, report);
            ValidateActions(database, record, argsType, support, path, businessId, report, ref arguments);
        }

        private static void ValidatePredicateExpr(
            PredicateExprPlan expr,
            Type argsType,
            MobaPayloadReadSupport support,
            string path,
            string businessId,
            MobaRuntimeValidationReport report)
        {
            var nodes = expr.Nodes;
            if (nodes == null) return;

            for (int i = 0; i < nodes.Length; i++)
            {
                var node = nodes[i];
                ValidateNumericRef(node.Left, argsType, support, path, businessId, report, ".left", nodeIndex: i);
                ValidateNumericRef(node.Right, argsType, support, path, businessId, report, ".right", nodeIndex: i);
            }
        }

        private static void ValidateActions(
            TriggerPlanJsonDatabase database,
            TriggerPlanJsonDatabase.Record record,
            Type argsType,
            MobaPayloadReadSupport support,
            string path,
            string businessId,
            MobaRuntimeValidationReport report,
            ref KeyValuePair<string, ActionArgValue>[] arguments)
        {
            if (record.ExecutionRoot == null && (record.Plan.Actions == null || record.Plan.Actions.Length == 0))
            {
                report.Warning(SourceName, path + ".actions", "trigger plan has no direct actions; this is valid only when ExecutionRoot supplies executable behavior.", businessId, code: "moba.trigger.plan.no_actions", category: MobaRuntimeValidationCategory.Config);
                return;
            }

            foreach (var (action, actionPath) in MobaEffectiveTriggerActions.Enumerate(record, path))
            {
                if (action.Id.Value == 0)
                {
                    report.Error(SourceName, actionPath + ".id", "action id must be non-zero.", businessId, code: "moba.trigger.plan.action_id_missing", category: MobaRuntimeValidationCategory.Config);
                    continue;
                }

                ValidateActionSchedule(action, actionPath, businessId, report);
                ValidateActionArgs(action, database, argsType, support, actionPath, businessId, report, ref arguments);
            }
        }

        private static void ValidateActionSchedule(ActionCallPlan action, string path, string businessId, MobaRuntimeValidationReport report)
        {
            if (action.ScheduleParam < 0f)
            {
                report.Error(SourceName, path + ".scheduleParam", "action schedule parameter cannot be negative.", businessId, code: "moba.trigger.plan.action_schedule_negative", category: MobaRuntimeValidationCategory.Config);
            }

            if (action.MaxExecutions == 0)
            {
                report.Warning(SourceName, path + ".maxExecutions", "action max executions is zero; action will never execute.", businessId, code: "moba.trigger.plan.action_zero_execution", category: MobaRuntimeValidationCategory.Config);
            }
        }

        private static void ValidateActionArgs(
            ActionCallPlan action,
            TriggerPlanJsonDatabase database,
            Type argsType,
            MobaPayloadReadSupport support,
            string path,
            string businessId,
            MobaRuntimeValidationReport report,
            ref KeyValuePair<string, ActionArgValue>[] arguments)
        {
            if (!ActionSchemaRegistry.TryGet(action.Id, out var schema) || schema == null)
            {
                report.Error(SourceName, path + ".schema", $"action schema is not registered. actionId={action.Id.Value}", businessId, code: "moba.trigger.plan.action_schema_missing", category: MobaRuntimeValidationCategory.Config);
                return;
            }

            var args = PrepareArguments(action, database, ref arguments);
            if (!schema.TryValidateArgs(args, out var error))
            {
                report.Error(SourceName, path + ".args", $"action args invalid. actionId={action.Id.Value}, error={error}", businessId, code: "moba.trigger.plan.action_args_invalid", category: MobaRuntimeValidationCategory.Config);
            }

            for (int i = 0; i < args.Length; i++)
            {
                var reference = args[i].Value.Ref;
                if (reference.Kind == ENumericValueRefKind.PayloadField || reference.Kind == ENumericValueRefKind.Blackboard)
                    ValidateNumericRef(reference, argsType, support, path, businessId, report, ".args.", args[i].Key);
            }
            ValidateIndirectPayloadFields(action, argsType, support, path, businessId, report);
        }

        private static void ValidateIndirectPayloadFields(ActionCallPlan action, Type argsType,
            MobaPayloadReadSupport support, string path, string businessId, MobaRuntimeValidationReport report)
        {
            if (action.Args == null) return;
            foreach (var contract in MobaPlanActionPayloadReferences.ForAction(action.Id))
            {
                foreach (var pair in action.Args)
                {
                    if (!MobaPlanActionSchemaBase<object>.IsAlias(pair.Key, contract.Aliases)) continue;
                    var reference = pair.Value.Ref;
                    if (pair.Value.Kind == ActionArgKind.NumericValue && reference.Kind == ENumericValueRefKind.Const)
                    {
                        var invalidId = !MobaPlanActionPayloadReferences.TryResolveFieldId(reference.ConstValue, out var fieldId);
                        var diagnosticPath = path + ".args." + pair.Key;
                        if (invalidId || (fieldId == 0 && !contract.AllowsZero))
                            report.Error(SourceName, diagnosticPath, "indirect payload field id must resolve to a valid non-zero integer.", businessId,
                                code: "moba.trigger.plan.indirect_payload_field_invalid", category: MobaRuntimeValidationCategory.Config);
                        else if (fieldId != 0 && (contract.ReadOn == null || (argsType != null && contract.ReadOn.IsAssignableFrom(argsType))) &&
                            support.IsUnsupported(argsType, fieldId, contract.ReadKind))
                            report.Error(SourceName, diagnosticPath,
                                $"indirect payload field is not supported by trigger event args. argsType={argsType.Name}, fieldId={fieldId}, readKind={contract.ReadKind}", businessId,
                                code: "moba.trigger.plan.indirect_payload_field_incompatible", category: MobaRuntimeValidationCategory.Config);
                    }
                    break;
                }
            }
        }

        /// <summary>
        /// 参数缓冲仅属于本次数据库校验，返回的切片只覆盖当前动作，在下一次填充前同步消费。
        /// </summary>
        private static ReadOnlySpan<KeyValuePair<string, ActionArgValue>> PrepareArguments(
            ActionCallPlan action,
            TriggerPlanJsonDatabase database,
            ref KeyValuePair<string, ActionArgValue>[] args)
        {
            var named = action.Args != null && action.Args.Count > 0;
            var count = named ? action.Args.Count : Math.Min((int)action.Arity, 2);
            if (count == 0) return ReadOnlySpan<KeyValuePair<string, ActionArgValue>>.Empty;
            if (args.Length < count) args = new KeyValuePair<string, ActionArgValue>[count];
            if (named)
            {
                var index = 0;
                foreach (var pair in action.Args)
                {
                    args[index++] = new KeyValuePair<string, ActionArgValue>(
                        pair.Key,
                        ResolveStringTableReference(pair.Value, pair.Key, database));
                }

                return args.AsSpan(0, index);
            }

            args[0] = new KeyValuePair<string, ActionArgValue>(
                "arg0",
                ResolveStringTableReference(ActionArgValue.Of(action.Arg0, "arg0"), "arg0", database));
            if (action.Arity > 1)
            {
                args[1] = new KeyValuePair<string, ActionArgValue>(
                    "arg1",
                    ResolveStringTableReference(ActionArgValue.Of(action.Arg1, "arg1"), "arg1", database));
            }

            return args.AsSpan(0, count);
        }

        private static ActionArgValue ResolveStringTableReference(
            ActionArgValue value,
            string argumentName,
            TriggerPlanJsonDatabase database)
        {
            if (database == null
                || value.Kind != ActionArgKind.NumericValue
                || value.Ref.Kind != ENumericValueRefKind.Const)
            {
                return value;
            }

            var rawId = value.Ref.ConstValue;
            if (rawId < int.MinValue || rawId > int.MaxValue || rawId != Math.Truncate(rawId))
            {
                return value;
            }

            var stringId = (int)rawId;
            return database.TryGetString(stringId, out var stringValue)
                   && !string.IsNullOrWhiteSpace(stringValue)
                ? ActionArgValue.OfString(stringValue, argumentName)
                : value;
        }

        private static void ValidateNumericRef(
            NumericValueRef valueRef,
            Type argsType,
            MobaPayloadReadSupport support,
            string path,
            string businessId,
            MobaRuntimeValidationReport report,
            string suffix,
            string argumentName = null,
            int nodeIndex = -1)
        {
            string DiagnosticPath() => nodeIndex < 0
                ? path + suffix + argumentName
                : $"{path}.predicateExpr.nodes[{nodeIndex}]{suffix}";

            switch (valueRef.Kind)
            {
                case ENumericValueRefKind.PayloadField:
                    if (valueRef.FieldId == 0)
                    {
                        report.Error(SourceName, DiagnosticPath(), "payload field ref must declare non-zero field id.", businessId, code: "moba.trigger.plan.payload_field_missing", category: MobaRuntimeValidationCategory.Config);
                    }
                    else if (support.IsUnsupported(argsType, valueRef.FieldId))
                    {
                        report.Error(
                            SourceName,
                            DiagnosticPath(),
                            $"payload field is not supported by trigger event args. argsType={argsType.Name}, fieldId={valueRef.FieldId}",
                            businessId,
                            code: "moba.trigger.plan.payload_field_incompatible",
                            category: MobaRuntimeValidationCategory.Config);
                    }
                    break;
                case ENumericValueRefKind.Blackboard:
                    if (valueRef.BoardId == 0 || valueRef.KeyId == 0)
                    {
                        report.Warning(SourceName, DiagnosticPath(), "blackboard ref should declare non-zero board id and key id.", businessId, code: "moba.trigger.plan.blackboard_ref_incomplete", category: MobaRuntimeValidationCategory.Config);
                    }
                    break;
            }
        }

    }
}
