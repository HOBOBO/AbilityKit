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
        /// <summary>
        /// 召唤出生属性的配置键，供构造参数、读取器和校验共用。
        /// </summary>
        internal const string BirthAttributesName = "birth_attributes";

        /// <summary>
        /// 读取已声明的出生属性公式，不执行召唤或数值求值。
        /// </summary>
        [MobaPlanActionAuthoringField(BirthAttributesName, MobaPlanActionArgKind.String, ConstantPolicy = MobaPlanActionConstantPolicy.DomainValidated)]
        internal static MobaSummonBirthAttributeSpec[] ReadBirthAttributeArgument(Dictionary<string, ActionArgValue> namedArgs, ExecCtx<IWorldResolver> ctx)
            => ReadBirthAttributes(MobaEffectMagnitudeSchemaReader.ReadString(namedArgs, in ctx, BirthAttributesName));

        private static bool TryValidateAdditionalArgument(in KeyValuePair<string, ActionArgValue> pair, out string error)
        {
            error = null;
            if (pair.Key != BirthAttributesName) return true;
            if (pair.Value.Kind != ActionArgKind.StringValue || string.IsNullOrWhiteSpace(pair.Value.StringValue))
            {
                error = "birth_attributes requires constant JSON";
                return false;
            }
            try
            {
                ReadBirthAttributes(pair.Value.StringValue);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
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
