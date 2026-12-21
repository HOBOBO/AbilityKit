using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Services.Combat.Magnitude;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Modifiers;
using AbilityKit.Triggering.Blackboard;
using AbilityKit.Triggering.Runtime;
using AbilityKit.Triggering.Runtime.Plan;
using AbilityKit.Triggering.Runtime.Plan.Json;
using AbilityKit.Triggering.Variables.Numeric;
using Newtonsoft.Json.Linq;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;

[assembly: MobaPlanActionExternalOptions(typeof(MagnitudeSourceType),
    nameof(MagnitudeSourceType.Fixed), "固定值", nameof(MagnitudeSourceType.Scalable), "等级曲线",
    nameof(MagnitudeSourceType.Attribute), "属性", nameof(MagnitudeSourceType.TimeDecay), "时间衰减",
    nameof(MagnitudeSourceType.ContextFloat), "上下文数值", nameof(MagnitudeSourceType.SkillLevelParameter), "技能等级参数")]
[assembly: MobaPlanActionExternalOptions(typeof(DecayType),
    nameof(DecayType.Linear), "线性", nameof(DecayType.Exponential), "指数", nameof(DecayType.Logarithmic), "对数",
    nameof(DecayType.EaseOut), "缓出", nameof(DecayType.EaseIn), "缓入", nameof(DecayType.EaseInOut), "缓入缓出")]

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    internal enum MobaMagnitudeLevelSource
    {
        [MobaPlanActionOption("Skill level")]
        Skill = 0,
        [MobaPlanActionOption("Current hero level")]
        CurrentHero = 1,
    }

    internal static class MobaEffectMagnitudeSchemaReader
    {
        /// <summary>
        /// 区分来源、作者化量值和公式元数据；公式启用依据已登记字段名，不以角色筛选。
        /// </summary>
        internal enum FieldRole
        {
            Source,
            PrimaryAmount,
            Metadata,
            Terms,
            TermsMetadata,
        }

        /// <summary>
        /// 关联 Reader 使用的规范字段及其在公式中的角色。
        /// </summary>
        internal readonly struct FieldDefinition
        {
            internal FieldDefinition(MobaPlanActionCompositeField field, FieldRole role)
            {
                Field = field;
                Role = role;
            }

            internal MobaPlanActionCompositeField Field { get; }
            internal FieldRole Role { get; }
            internal bool SuppliesAuthoringAmount => Role == FieldRole.PrimaryAmount || Role == FieldRole.Terms;
        }

        /// <summary>
        /// 主项与次项使用相同的字段模板；曲线索引范围同时约束解析与作者化展开。
        /// </summary>
        internal sealed class SourceFields
        {
            internal SourceFields(string prefix)
            {
                Prefix = prefix;
                Type = new MobaPlanActionCompositeField(typeof(MagnitudeSourceType), Prefix + "_type");
                Value = Field(MobaPlanActionArgKind.Float, "value");
                Coefficient = Field(MobaPlanActionArgKind.Float, "coefficient");
                Attribute = Field(MobaPlanActionArgKind.Int, "attribute");
                Duration = Field(MobaPlanActionArgKind.Float, "duration");
                Decay = new MobaPlanActionCompositeField(typeof(DecayType), Prefix + "_decay");
                ContextKey = Field(MobaPlanActionArgKind.String, "context_key");
                Parameter = Field(MobaPlanActionArgKind.String, "parameter");
                var curves = new MobaPlanActionCompositeField[32];
                for (var i = 0; i < curves.Length; i++)
                    curves[i] = Field(MobaPlanActionArgKind.Float, "curve_" + i);
                Curves = Array.AsReadOnly(curves);
            }

            private MobaPlanActionCompositeField Field(MobaPlanActionArgKind kind, string suffix)
                => new MobaPlanActionCompositeField(kind, Prefix + "_" + suffix);

            internal string Prefix { get; }
            internal MobaPlanActionCompositeField Type { get; }
            internal MobaPlanActionCompositeField Value { get; }
            internal MobaPlanActionCompositeField Coefficient { get; }
            internal MobaPlanActionCompositeField Attribute { get; }
            internal MobaPlanActionCompositeField Duration { get; }
            internal MobaPlanActionCompositeField Decay { get; }
            internal MobaPlanActionCompositeField ContextKey { get; }
            internal MobaPlanActionCompositeField Parameter { get; }
            internal IReadOnlyList<MobaPlanActionCompositeField> Curves { get; }
        }

        private const string Prefix = "magnitude";
        private const string CoefficientParameterSuffix = "coefficient_parameter";
        internal static readonly SourceFields BaseSource = new SourceFields(Prefix);
        internal static readonly SourceFields SecondarySource = new SourceFields(Prefix + "_secondary");
        internal static readonly MobaPlanActionCompositeField SecondaryCoefficientParameter = new MobaPlanActionCompositeField(
            MobaPlanActionArgKind.String, SecondarySource.Prefix + "_" + CoefficientParameterSuffix);
        internal static readonly MobaPlanActionCompositeField Terms = new MobaPlanActionCompositeField(MobaPlanActionArgKind.String, Prefix + "_terms");
        internal static readonly MobaPlanActionCompositeField LevelSource = new MobaPlanActionCompositeField(typeof(MobaMagnitudeLevelSource), Prefix + "_level_source");
        internal static readonly MobaPlanActionCompositeField Combine = new MobaPlanActionCompositeField(typeof(MobaEffectMagnitudeCombine), Prefix + "_combine");
        internal static readonly MobaPlanActionCompositeField SourceRole = new MobaPlanActionCompositeField(typeof(MobaEffectSourceRole), Prefix + "_source_role");
        internal static readonly MobaPlanActionCompositeField Evaluation = new MobaPlanActionCompositeField(typeof(MobaEffectEvaluationPolicy), Prefix + "_evaluation");
        internal static readonly MobaPlanActionCompositeField Capture = new MobaPlanActionCompositeField(MobaPlanActionArgKind.BlackboardNumberOutput, Prefix + "_capture");

        /// <summary>
        /// 按编辑器展示顺序列出顶层公式字段；不包含动作自己的输出或嵌套项字段。
        /// </summary>
        internal static IReadOnlyList<FieldDefinition> Fields { get; } = BuildFields();
        private static readonly HashSet<string> CanonicalTermsFields = BuildCanonicalTermsFields();
        private static readonly HashSet<string> RegisteredFieldNames = BuildRegisteredFieldNames();

        private static HashSet<string> BuildRegisteredFieldNames()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var definition in Fields)
                names.Add(definition.Field.Name);
            return names;
        }

        /// <summary>
        /// 仅校验公式命名空间中的键；本动作的已声明参数不属于未知公式键。
        /// </summary>
        internal static string ValidateArgumentKey(string actionName, string key, string[] actionAliases)
        {
            if (key == null || !key.StartsWith(Prefix + "_", StringComparison.OrdinalIgnoreCase) ||
                RegisteredFieldNames.Contains(key) || Matches(key, actionAliases))
                return null;

            return $"{actionName} has an unknown magnitude parameter '{key}'.";
        }

        private static IReadOnlyList<FieldDefinition> BuildFields()
        {
            var fields = new List<FieldDefinition>
            {
                new FieldDefinition(Terms, FieldRole.Terms),
                new FieldDefinition(BaseSource.Value, FieldRole.PrimaryAmount),
                new FieldDefinition(BaseSource.Type, FieldRole.Source),
                new FieldDefinition(LevelSource, FieldRole.Metadata),
                new FieldDefinition(BaseSource.Coefficient, FieldRole.Source),
                new FieldDefinition(BaseSource.Attribute, FieldRole.Source),
                new FieldDefinition(BaseSource.Duration, FieldRole.Source),
                new FieldDefinition(BaseSource.Decay, FieldRole.Source),
                new FieldDefinition(BaseSource.ContextKey, FieldRole.Source),
                new FieldDefinition(BaseSource.Parameter, FieldRole.PrimaryAmount),
                new FieldDefinition(SecondarySource.Type, FieldRole.Source),
                new FieldDefinition(SecondarySource.Value, FieldRole.Source),
                new FieldDefinition(SecondarySource.Coefficient, FieldRole.Source),
                new FieldDefinition(SecondaryCoefficientParameter, FieldRole.Source),
                new FieldDefinition(SecondarySource.Attribute, FieldRole.Source),
                new FieldDefinition(SecondarySource.Duration, FieldRole.Source),
                new FieldDefinition(SecondarySource.Decay, FieldRole.Source),
                new FieldDefinition(SecondarySource.ContextKey, FieldRole.Source),
                new FieldDefinition(SecondarySource.Parameter, FieldRole.Source),
                new FieldDefinition(Combine, FieldRole.Metadata),
                new FieldDefinition(SourceRole, FieldRole.Metadata),
                new FieldDefinition(Evaluation, FieldRole.TermsMetadata),
                new FieldDefinition(Capture, FieldRole.TermsMetadata),
            };
            foreach (var curve in BaseSource.Curves)
                fields.Add(new FieldDefinition(curve, FieldRole.Source));
            foreach (var curve in SecondarySource.Curves)
                fields.Add(new FieldDefinition(curve, FieldRole.Source));
            return fields.AsReadOnly();
        }

        private static HashSet<string> BuildCanonicalTermsFields()
        {
            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (var definition in Fields)
                if (definition.Role == FieldRole.Terms || definition.Role == FieldRole.TermsMetadata)
                    fields.Add(definition.Field.Name);
            return fields;
        }

        public static MobaEffectMagnitudeSpec Read(
            Dictionary<string, ActionArgValue> args,
            in ExecCtx<IWorldResolver> ctx,
            float fallbackValue,
            string[] actionAliases = null)
        {
            if (!HasMagnitudeArgs(args)) return default;

            if (HasName(args, Terms.Name))
            {
                foreach (var pair in args)
                    if (pair.Key.StartsWith(Prefix + "_", StringComparison.OrdinalIgnoreCase) &&
                        !CanonicalTermsFields.Contains(pair.Key) &&
                        (RegisteredFieldNames.Contains(pair.Key) || !Matches(pair.Key, actionAliases)))
                        throw new InvalidOperationException("magnitude_terms cannot be mixed with legacy magnitude sources.");
                var terms = ReadTerms(ReadString(args, in ctx, Terms.Aliases));
                var termsPolicy = ReadEnum(args, in ctx, MobaEffectEvaluationPolicy.Realtime, Evaluation.Name);
                TryReadBlackboardTarget(args, out var capture, Capture.Name);
                return new MobaEffectMagnitudeSpec(default, default, evaluationPolicy: termsPolicy,
                    captureTarget: capture, terms: terms);
            }

            var baseSource = ReadSource(args, in ctx, BaseSource, fallbackValue, out var baseSkillParameter);
            string secondarySkillParameter = null;
            string secondaryCoefficientSkillParameter = null;
            var secondarySource = HasRegisteredField(args, SecondarySource.Prefix + "_")
                ? ReadSource(args, in ctx, SecondarySource, 0f, out secondarySkillParameter)
                : default;
            if (HasName(args, SecondaryCoefficientParameter.Name))
                secondaryCoefficientSkillParameter = ReadString(args, in ctx, SecondaryCoefficientParameter.Aliases);
            var combine = ReadEnum(args, in ctx, MobaEffectMagnitudeCombine.Add,
                Combine.Aliases);
            var sourceRole = ReadEnum(args, in ctx, MobaEffectSourceRole.AttributionActor,
                SourceRole.Aliases);
            var policy = ReadEnum(args, in ctx, MobaEffectEvaluationPolicy.Realtime,
                Evaluation.Aliases);
            TryReadBlackboardTarget(args, out var captureTarget,
                Capture.Aliases);
            return new MobaEffectMagnitudeSpec(
                in baseSource,
                in secondarySource,
                combine,
                sourceRole,
                policy,
                captureTarget,
                enabled: true,
                baseSkillLevelParameter: baseSkillParameter,
                secondarySkillLevelParameter: secondarySkillParameter,
                secondaryCoefficientSkillLevelParameter: secondaryCoefficientSkillParameter,
                useCurrentHeroLevel: ReadEnum(args, in ctx, MobaMagnitudeLevelSource.Skill, LevelSource.Aliases) == MobaMagnitudeLevelSource.CurrentHero);
        }

        /// <summary>
        /// 已登记的来源、量值和元数据均能启用公式；动作参数不参与判定。
        /// </summary>
        public static bool HasMagnitudeArgs(Dictionary<string, ActionArgValue> args)
        {
            return HasRegisteredField(args);
        }

        /// <summary>
        /// 对需要显式冻结并输出公式结果的消费者，校验已解析组合的快照捕获约束。
        /// 未启用公式时不要求捕获目标。
        /// </summary>
        internal static void RequireSnapshotCapture(in MobaEffectMagnitudeSpec magnitude, string error)
        {
            if (magnitude.Enabled &&
                (magnitude.EvaluationPolicy != MobaEffectEvaluationPolicy.Snapshot ||
                 !MobaPlanActionOutput.IsConfigured(magnitude.CaptureTarget)))
                throw new InvalidOperationException(error);
        }

        internal static bool TryValidateTerms(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args, string[] actionAliases, out string error)
        {
            error = null;
            Dictionary<string, ActionArgValue> dictionary = null;
            foreach (var pair in args)
                if (string.Equals(pair.Key, Terms.Name, StringComparison.OrdinalIgnoreCase))
                {
                    if (pair.Value.Kind != ActionArgKind.StringValue || string.IsNullOrWhiteSpace(pair.Value.StringValue))
                    { error = "magnitude_terms requires constant JSON"; return false; }
                    dictionary = new Dictionary<string, ActionArgValue>(StringComparer.OrdinalIgnoreCase);
                    break;
                }
            if (dictionary == null) return true;
            foreach (var pair in args) dictionary.Add(pair.Key, pair.Value);
            try { Read(dictionary, default, 0, actionAliases); return true; }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        /// <summary>
        /// 标量 Trigger 参数使用 JSON 字符串承载有序数值项。
        /// 各项只描述来源，冻结与快照由外层公式统一管理，禁止嵌套公式。
        /// </summary>
        internal static MobaEffectMagnitudeSpec[] ReadTerms(string json)
        {
            JArray array;
            try { array = JArray.Parse(json); }
            catch (Exception ex) { throw new InvalidOperationException("Invalid magnitude_terms JSON array.", ex); }
            if (array.Count == 0) throw new InvalidOperationException("magnitude_terms must not be empty.");
            var terms = new MobaEffectMagnitudeSpec[array.Count];
            for (var i = 0; i < array.Count; i++)
            {
                if (!(array[i] is JObject item)) throw new InvalidOperationException("Magnitude term must be an object.");
                var args = new Dictionary<string, ActionArgValue>(StringComparer.OrdinalIgnoreCase);
                foreach (var field in item.Properties())
                {
                    var name = Prefix + "_" + field.Name;
                    switch (field.Name)
                    {
                        case "parameter":
                        case CoefficientParameterSuffix:
                            if (field.Value.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)field.Value))
                                throw new InvalidOperationException("Magnitude parameter must be a non-empty string.");
                            args.Add(name, ActionArgValue.OfString((string)field.Value, name));
                            break;
                        case "type": case "value": case "attribute": case "coefficient": case "source_role":
                            if ((field.Value.Type != JTokenType.Integer && field.Value.Type != JTokenType.Float) ||
                                double.IsNaN((double)field.Value) || double.IsInfinity((double)field.Value) ||
                                Math.Abs((double)field.Value) > float.MaxValue)
                                throw new InvalidOperationException("Magnitude term requires finite numeric fields.");
                            if ((field.Name == "type" || field.Name == "attribute" || field.Name == "source_role") &&
                                ((double)field.Value != Math.Truncate((double)field.Value) ||
                                 (double)field.Value < 0 || (double)field.Value > int.MaxValue))
                                throw new InvalidOperationException("Magnitude enum and attribute fields require non-negative integers.");
                            if (field.Name == "type" && (double)field.Value != 0 && (double)field.Value != 2 &&
                                (double)field.Value != 6 && (double)field.Value != 7)
                                throw new InvalidOperationException("Unsupported magnitude term type.");
                            if (field.Name == "source_role" &&
                                ((double)field.Value > byte.MaxValue ||
                                 !Enum.IsDefined(typeof(MobaEffectSourceRole), Enum.ToObject(typeof(MobaEffectSourceRole), (int)field.Value))))
                                throw new InvalidOperationException("Invalid magnitude source role.");
                            args.Add(name, ActionArgValue.OfConst((double)field.Value, name));
                            break;
                        default: throw new InvalidOperationException("Unknown magnitude term field: " + field.Name);
                    }
                }
                var type = ReadEnum(args, default, MagnitudeSourceType.Fixed, BaseSource.Type.Name);
                if (type != MagnitudeSourceType.Fixed && type != MagnitudeSourceType.Attribute &&
                    type != MagnitudeSourceType.SkillLevelParameter && type != MagnitudeSourceType.HeroLevelSkillParameter)
                    throw new InvalidOperationException("Magnitude term requires Fixed, Attribute, SkillLevelParameter or HeroLevelSkillParameter.");
                var role = ReadEnum(args, default, MobaEffectSourceRole.AttributionActor, SourceRole.Name);
                if (!Enum.IsDefined(typeof(MobaEffectSourceRole), role)) throw new InvalidOperationException("Invalid magnitude source role.");
                var attribute = ReadInt(args, default, 0, BaseSource.Attribute.Name);
                if (type == MagnitudeSourceType.Attribute &&
                    (attribute <= 0 || !Enum.IsDefined(typeof(BattleAttributeType), attribute)))
                    throw new InvalidOperationException("Attribute magnitude term requires a valid battle attribute.");
                var source = ReadSource(args, default, BaseSource, 0, out var parameter);
                if (type == MagnitudeSourceType.Fixed)
                    source = MagnitudeSource.Fixed(source.Data0 * ReadFloat(args, default, 1f, BaseSource.Coefficient.Name));
                var coefficientParameter = ReadString(args, default, Prefix + "_" + CoefficientParameterSuffix);
                if (!string.IsNullOrEmpty(coefficientParameter) && type != MagnitudeSourceType.Attribute)
                    throw new InvalidOperationException("coefficient_parameter requires Attribute.");
                /*
                 * 系数参数沿用既有 Attribute 次项求值，避免添加另一份等级参数读取逻辑。
                 */
                terms[i] = type == MagnitudeSourceType.Attribute
                    ? new MobaEffectMagnitudeSpec(default, in source, sourceRole: role,
                        secondaryCoefficientSkillLevelParameter: coefficientParameter)
                    : new MobaEffectMagnitudeSpec(in source, default, sourceRole: role, baseSkillLevelParameter: parameter);
            }
            return terms;
        }

        /// <summary>
        /// 对加载参数使用与运行时解析相同的公式字段集合。
        /// </summary>
        public static bool HasMagnitudeArgs(ReadOnlySpan<KeyValuePair<string, ActionArgValue>> args)
        {
            for (var i = 0; i < args.Length; i++)
            {
                if (RegisteredFieldNames.Contains(args[i].Key))
                    return true;
            }
            return false;
        }

        private static MagnitudeSource ReadSource(
            Dictionary<string, ActionArgValue> args,
            in ExecCtx<IWorldResolver> ctx,
            SourceFields fields,
            float fallbackValue,
            out string skillLevelParameter)
        {
            skillLevelParameter = null;
            var type = ReadEnum(args, in ctx, MagnitudeSourceType.Fixed,
                fields.Type.Aliases);
            var hasSkillParameter = HasName(args, fields.Parameter.Name);
            if (type == MagnitudeSourceType.SkillLevelParameter || type == MagnitudeSourceType.HeroLevelSkillParameter)
            {
                skillLevelParameter = ReadString(args, in ctx, fields.Parameter.Aliases);
                if (string.IsNullOrWhiteSpace(skillLevelParameter))
                    throw new InvalidOperationException($"Magnitude source '{fields.Prefix}' requires a non-empty skill level parameter name.");
            }
            else if (hasSkillParameter)
            {
                throw new InvalidOperationException($"Magnitude source '{fields.Prefix}' supplies a skill level parameter but selects {type}.");
            }
            var value = ReadFloat(args, in ctx, fallbackValue,
                fields.Value.Aliases);
            var coefficient = ReadFloat(args, in ctx, 1f, fields.Coefficient.Aliases);
            switch (type)
            {
                case MagnitudeSourceType.Scalable:
                    return MagnitudeSource.LevelCurve(value, ReadCurve(args, in ctx, fields.Curves), coefficient);
                case MagnitudeSourceType.Attribute:
                    var attribute = ReadInt(args, in ctx, 0, fields.Attribute.Aliases);
                    return MagnitudeSource.Attribute(ModifierKey.FromPacked((uint)Math.Max(0, attribute)), coefficient);
                case MagnitudeSourceType.TimeDecay:
                    var duration = ReadFloat(args, in ctx, 0f, fields.Duration.Aliases);
                    var decay = ReadEnum(args, in ctx, DecayType.Linear, fields.Decay.Aliases);
                    return MagnitudeSource.TimeDecay(value, duration, coefficient, decay);
                case MagnitudeSourceType.ContextFloat:
                    var key = ReadString(args, in ctx, fields.ContextKey.Aliases);
                    return MagnitudeSource.ContextFloat(key, coefficient, value);
                case MagnitudeSourceType.SkillLevelParameter:
                    return new MagnitudeSource { Type = MagnitudeSourceType.SkillLevelParameter, Data1 = coefficient };
                case MagnitudeSourceType.HeroLevelSkillParameter:
                    return new MagnitudeSource { Type = MagnitudeSourceType.HeroLevelSkillParameter, Data1 = coefficient };
                case MagnitudeSourceType.Pipeline:
                    throw new InvalidOperationException("Magnitude Pipeline must be supplied by a registered code or config template.");
                default:
                    return MagnitudeSource.Fixed(value);
            }
        }

        private static float[] ReadCurve(Dictionary<string, ActionArgValue> args, in ExecCtx<IWorldResolver> ctx, IReadOnlyList<MobaPlanActionCompositeField> fields)
        {
            List<float> values = null;
            for (var i = 0; i < fields.Count; i++)
            {
                if (!TryReadNumber(args, in ctx, out var value, fields[i].Aliases)) break;
                if (values == null) values = new List<float>(8);
                values.Add((float)value);
            }
            return values == null || values.Count == 0 ? null : values.ToArray();
        }

        private static bool HasRegisteredField(Dictionary<string, ActionArgValue> args, string prefix = null)
        {
            if (args == null) return false;
            foreach (var pair in args)
            {
                if (RegisteredFieldNames.Contains(pair.Key) &&
                    (prefix == null || pair.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) return true;
            }
            return false;
        }

        private static bool HasName(Dictionary<string, ActionArgValue> args, string name)
        {
            if (args == null) return false;
            foreach (var pair in args)
            {
                if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static float ReadFloat(Dictionary<string, ActionArgValue> args, in ExecCtx<IWorldResolver> ctx, float fallback, params string[] names)
            => TryReadNumber(args, in ctx, out var value, names) ? (float)value : fallback;

        private static int ReadInt(Dictionary<string, ActionArgValue> args, in ExecCtx<IWorldResolver> ctx, int fallback, params string[] names)
            => TryReadNumber(args, in ctx, out var value, names) ? (int)Math.Round(value) : fallback;

        private static TEnum ReadEnum<TEnum>(Dictionary<string, ActionArgValue> args, in ExecCtx<IWorldResolver> ctx, TEnum fallback, params string[] names)
            where TEnum : struct, Enum
            => TryReadNumber(args, in ctx, out var value, names)
                ? (TEnum)Enum.ToObject(typeof(TEnum), (int)Math.Round(value))
                : fallback;

        internal static string ReadString(
            Dictionary<string, ActionArgValue> args,
            in ExecCtx<IWorldResolver> ctx,
            params string[] names)
        {
            if (args == null) return string.Empty;
            foreach (var pair in args)
            {
                if (!Matches(pair.Key, names)) continue;
                if (pair.Value.Kind == ActionArgKind.StringValue)
                    return pair.Value.StringValue ?? string.Empty;

                if (pair.Value.Kind == ActionArgKind.NumericValue &&
                    pair.Value.Ref.Kind == ENumericValueRefKind.Const &&
                    ctx.Context != null &&
                    ctx.Context.TryResolve<TriggerPlanJsonDatabase>(out var plans) &&
                    plans != null &&
                    plans.TryGetString((int)Math.Round(pair.Value.Ref.ConstValue), out var value))
                    return value ?? string.Empty;
            }
            return string.Empty;
        }

        private static bool TryReadBlackboardTarget(Dictionary<string, ActionArgValue> args, out BlackboardWriteTarget target, params string[] names)
        {
            target = default;
            if (args == null) return false;
            foreach (var pair in args)
            {
                if (!Matches(pair.Key, names) || pair.Value.Kind != ActionArgKind.BlackboardTarget) continue;
                target = pair.Value.BlackboardTarget;
                return true;
            }
            return false;
        }

        private static bool TryReadNumber(Dictionary<string, ActionArgValue> args, in ExecCtx<IWorldResolver> ctx, out double value, params string[] names)
        {
            value = default;
            if (args == null) return false;
            foreach (var pair in args)
            {
                if (!Matches(pair.Key, names) || pair.Value.Kind != ActionArgKind.NumericValue) continue;
                if (pair.Value.Ref.Kind == ENumericValueRefKind.Const)
                {
                    value = pair.Value.Ref.ConstValue;
                    return true;
                }
                return NumericValueRefResolver.TryResolve(pair.Value.Ref, default(object), ctx, out value);
            }
            return false;
        }

        private static bool Matches(string key, string[] names)
        {
            if (key == null || names == null) return false;
            for (var i = 0; i < names.Length; i++)
            {
                if (string.Equals(key, names[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
