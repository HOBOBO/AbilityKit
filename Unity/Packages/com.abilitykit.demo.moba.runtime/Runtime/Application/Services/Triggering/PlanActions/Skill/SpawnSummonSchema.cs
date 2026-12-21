using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;
using Newtonsoft.Json.Linq;
using AbilityKit.Demo.Moba.Services.Combat.Magnitude;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    public sealed partial class SpawnSummonSchema
    {
        private const string BirthAttributesName = "birth_attributes";
        /// <summary>
        /// 保留原 Args 构造入口，生成器按此强类型工厂的参数声明读取配置。
        /// </summary>
        private static SpawnSummonArgs CreateArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "summon_id", "summonid", "id", AuthoringRequired = true, AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.SummonSemanticId)] int summonId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "position_mode", "positionmode", "position")] int positionMode,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "rotation_mode", "rotationmode", "rotation")] int rotationMode,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "interval_ms", "intervalms")] float intervalMs,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "duration_ms", "durationms")] float durationMs,
            [MobaPlanActionArg(MobaPlanActionArgKind.String, 0, false, "duration_skill_level_parameter", ConstantPolicy = MobaPlanActionConstantPolicy.DomainValidated)] string durationParameter,
            [MobaPlanActionArg(MobaPlanActionArgKind.Custom, 0, false, BirthAttributesName, ReaderMethod = nameof(ReadBirthAttributeArgument))]
            MobaSummonBirthAttributeSpec[] birthAttributes,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "total_count", "totalcount", "count")] int totalCount,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "query_template_id", "querytemplateid", "query_id", AuthoringSemanticId = MobaTriggerAuthoringSemanticIds.SearchQuerySemanticId)] int queryTemplateId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "target_mode", "targetmode", "target")] int targetMode,
            [MobaPlanActionArg(MobaPlanActionArgKind.BlackboardIntegerOutput, 0, false, "result", "result_id", "summon_result")] BlackboardWriteTarget result,
            [MobaPlanActionArg(MobaPlanActionArgKind.BlackboardIntegerOutput, 0, false, "result_count", "summon_count")] BlackboardWriteTarget resultCount)
        {
            return new SpawnSummonArgs(summonId)
            {
                PositionMode = positionMode,
                RotationMode = rotationMode,
                IntervalMs = intervalMs,
                DurationMs = durationMs,
                DurationSkillLevelParameter = durationParameter,
                BirthAttributes = birthAttributes,
                TotalCount = totalCount,
                QueryTemplateId = queryTemplateId,
                TargetMode = targetMode,
                ResultTarget = result,
                ResultCountTarget = resultCount
            };
        }

        [MobaPlanActionAuthoringField(BirthAttributesName, MobaPlanActionArgKind.String, ConstantPolicy = MobaPlanActionConstantPolicy.DomainValidated)]
        private static MobaSummonBirthAttributeSpec[] ReadBirthAttributeArgument(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
            => ReadBirthAttributes(MobaEffectMagnitudeSchemaReader.ReadString(namedArgs, in ctx, BirthAttributesName));

        private bool TryValidateAdditionalArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, out string error)
        {
            foreach (var pair in args)
            {
                if (pair.Key == "duration_skill_level_parameter")
                {
                    if (pair.Value.Kind != ActionArgKind.StringValue || string.IsNullOrWhiteSpace(pair.Value.StringValue))
                    { error = "duration_skill_level_parameter requires a non-empty constant name"; return false; }
                }
                if (pair.Key == BirthAttributesName)
                {
                    if (pair.Value.Kind != ActionArgKind.StringValue || string.IsNullOrWhiteSpace(pair.Value.StringValue))
                    { error = "birth_attributes requires constant JSON"; return false; }
                    try { ReadBirthAttributes(pair.Value.StringValue); }
                    catch (Exception ex) { error = ex.Message; return false; }
                }
            }
            error = null;
            return true;
        }

        private static MobaSummonBirthAttributeSpec[] ReadBirthAttributes(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            var array = JArray.Parse(json);
            var result = new MobaSummonBirthAttributeSpec[array.Count];
            var seen = new HashSet<int>();
            for (var i = 0; i < array.Count; i++)
            {
                if (!(array[i] is JObject item) || item.Count != 2 ||
                    item["attribute"]?.Type != JTokenType.Integer || !(item["magnitude_terms"] is JArray terms))
                    throw new InvalidOperationException("birth_attributes entries require attribute and magnitude_terms.");
                var attribute = (int)item["attribute"];
                if (!Enum.IsDefined(typeof(BattleAttributeType), attribute) || attribute <= 0 || !seen.Add(attribute))
                    throw new InvalidOperationException("Invalid or duplicate summon birth attribute.");
                var magnitude = new MobaEffectMagnitudeSpec(default, default,
                    terms: MobaEffectMagnitudeSchemaReader.ReadTerms(terms.ToString()));
                result[i] = new MobaSummonBirthAttributeSpec((BattleAttributeType)attribute, in magnitude);
            }
            return result;
        }
    }
}
