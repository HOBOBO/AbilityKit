using System;
using AbilityKit.Core.Eventing;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Runtime.Config.Plans;

namespace AbilityKit.Triggering.Runtime.Plan.Json
{
    /// <summary>
    /// 将 JSON 文档转成可查询的运行时记录；完整转换成功后才返回新存储。
    /// </summary>
    internal static class TriggerPlanJsonReader
    {
        private static readonly TriggerPlanJsonParser _parser = new TriggerPlanJsonParser();

        internal static TriggerPlanRecordStore<TriggerPlanJsonDatabase.Record> Read(
            string json, string sourceName, Func<TriggerCueDescriptor, ITriggerCue> createCue,
            out TriggerPlanJsonDatabase.TriggerPlanDatabaseDto dto, out TriggerPlanJsonFormat format)
        {
#if NET10_0_OR_GREATER
            using (AbilityKit.Diagnostics.ThreadStage.Begin("trigger.parse"))
#endif
                dto = Parse(json, sourceName, out format);
            return Read(dto, createCue);
        }

        internal static TriggerPlanJsonDatabase.TriggerPlanDatabaseDto Parse(
            string json, string sourceName, out TriggerPlanJsonFormat format)
        {
            if (string.IsNullOrEmpty(json))
                throw new InvalidOperationException($"Trigger plan json is empty: {sourceName ?? "<json>"}");

            var result = _parser.Parse(json, sourceName);
            var dto = result.Dto;
            format = result.Format;
            if (result.Success && dto != null)
                return dto;

            var error = result.FirstError;
            var message = string.IsNullOrEmpty(error.Message)
                ? "Unknown trigger plan json parse error"
                : error.Message;
            throw new InvalidOperationException($"Failed to parse trigger plan json: {sourceName ?? "<json>"}. {message}", error.Exception);
        }

        internal static TriggerPlanRecordStore<TriggerPlanJsonDatabase.Record> Read(
            TriggerPlanJsonDatabase.TriggerPlanDatabaseDto dto, Func<TriggerCueDescriptor, ITriggerCue> createCue,
            TriggerPlanJsonDatabase.DocumentLoadMeasurement timing = null)
        {
            var started = timing != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            try
            {
#if NET10_0_OR_GREATER
                using var expand = AbilityKit.Diagnostics.ThreadStage.Begin("trigger.expand");
#endif
                dto = TriggerPlanModuleExpander.Expand(dto);
            }
            finally { if (timing != null) timing.Expand = System.Diagnostics.Stopwatch.GetTimestamp() - started; }
            started = timing != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            try
            {
#if NET10_0_OR_GREATER
                using var build = AbilityKit.Diagnostics.ThreadStage.Begin("trigger.build");
#endif
                var store = new TriggerPlanRecordStore<TriggerPlanJsonDatabase.Record>(
                    record => (record.TriggerId, record.ExecutionRoot), dto?.Strings, dto?.Blackboards,
                    timing?.TemplateHit == true ? dto?.Triggers?.Count ?? 0 : 0);
                if (dto?.Triggers == null) return store;

                var referenceCatalog = new Lazy<TriggerPlanExecutionNodeReferenceCatalog>(
                    () => new TriggerPlanExecutionNodeReferenceCatalog(dto), isThreadSafe: false);
                var detail = timing?.MeasureRecords == true ? timing : null;

                foreach (var trigger in dto.Triggers)
                {
                    if (trigger == null || trigger.TriggerId <= 0) continue;

                    var eventId = trigger.EventId;
                    if (eventId == 0 && !string.IsNullOrEmpty(trigger.EventName))
                        eventId = StableStringId.Get("event:" + trigger.EventName);

                    var cueDescriptor = new TriggerCueDescriptor(
                        kind: trigger.CueId,
                        cueId: trigger.CueId,
                        primaryAssetId: trigger.CuePrimaryAssetId,
                        secondaryAssetId: trigger.CueSecondaryAssetId,
                        payload: trigger.CuePayload);
                    var cueStarted = detail != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
                    var cue = createCue(cueDescriptor) ?? NullTriggerCue.Instance;
                    if (detail != null) detail.CueFactory += System.Diagnostics.Stopwatch.GetTimestamp() - cueStarted;
                    var (plan, executionRoot) = TriggerPlanConverter.Convert(trigger, referenceCatalog, cue, detail);
                    var scope = trigger.Scope is TriggerPlanScope.Global or TriggerPlanScope.OwnerBound ||
                        Enum.IsDefined(typeof(TriggerPlanScope), trigger.Scope) ? trigger.Scope : TriggerPlanScope.Global;
                    var record = new TriggerPlanJsonDatabase.Record(
                        trigger.TriggerId, trigger.EventName, eventId, scope, in plan, executionRoot);
                    var appendStarted = detail != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
#if NET10_0_OR_GREATER
                    using (AbilityKit.Diagnostics.ThreadStage.Begin("trigger.appendIndex"))
#endif
                        store.Append(in record);
                    if (detail != null)
                    {
                        detail.Append += System.Diagnostics.Stopwatch.GetTimestamp() - appendStarted;
                        detail.Records++;
                    }
                }

                return store;
            }
            finally { if (timing != null) timing.Convert = System.Diagnostics.Stopwatch.GetTimestamp() - started; }
        }
    }
}
