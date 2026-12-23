using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using AbilityKit.Ability.Config;
using AbilityKit.Core.Mathematics;
using AbilityKit.Deterministic;
using AbilityKit.HFSM.Definition;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AbilityKit.Demo.Moba.Services.StateMachine
{
    /// <summary>Project-side declarations; the HFSM package only sees registered conditions.</summary>
    public sealed class MobaCharacterBindings
    {
        public const string ResourcePath = "moba/character_bindings";
        private static readonly ConditionalWeakTable<StateMachineDefinition, MobaCharacterBindings> ByDefinition =
            new ConditionalWeakTable<StateMachineDefinition, MobaCharacterBindings>();
        public string DefinitionId { get; set; }
        public List<MobaConditionBinding> Conditions { get; set; } = new List<MobaConditionBinding>();
        public List<MobaStateBinding> States { get; set; } = new List<MobaStateBinding>();
        public List<MobaCastBinding> Casts { get; set; } = new List<MobaCastBinding>();
        public MobaDeathCastBinding DeathCasting { get; set; }
        [JsonIgnore]
        public string Fingerprint
        {
            get
            {
                using (var hash = SHA256.Create())
                    return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(this))));
            }
        }

        public static MobaCharacterBindings For(StateMachineDefinition definition) =>
            definition != null && ByDefinition.TryGetValue(definition, out var bindings)
                ? bindings : new MobaCharacterBindings();

        public static void Attach(StateMachineDefinition definition, MobaCharacterBindings bindings)
        {
            if (definition == null || bindings == null) throw new ArgumentNullException();
            bindings.Validate(definition);
            ByDefinition.Remove(definition);
            ByDefinition.Add(definition, JsonConvert.DeserializeObject<MobaCharacterBindings>(JsonConvert.SerializeObject(bindings)));
        }

        public static StateMachineDefinition Load(StateMachineDefinition definition, ITextAssetLoader loader)
        {
            MobaCharacterHfsmParameterService.ValidateParameterDeclarations(definition);
            if (loader != null && loader.TryLoadText(ResourcePath, out var json) && !string.IsNullOrWhiteSpace(json))
            {
                var all = JsonConvert.DeserializeObject<MobaCharacterBindings[]>(json) ?? Array.Empty<MobaCharacterBindings>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in all)
                    if (item == null || string.IsNullOrWhiteSpace(item.DefinitionId) || !seen.Add(item.DefinitionId))
                        throw new InvalidOperationException("Character binding definition ids must be unique.");
                var index = Array.FindIndex(all, item => item.DefinitionId == definition.DefinitionId);
                if (index >= 0)
                {
                    var binding = all[index];
                    if (definition.Parameters.Any(parameter => parameter.Type != StateMachineParameterType.Float))
                        ValidateDiscreteJsonValues(definition, (JObject)JArray.Parse(json)[index]);
                    Attach(definition, binding);
                }
            }
            return definition;
        }

        private static void ValidateDiscreteJsonValues(StateMachineDefinition definition, JObject document)
        {
            var types = definition.Parameters.Where(parameter => parameter.Type != StateMachineParameterType.Float)
                .ToDictionary(parameter => parameter.Id, parameter => parameter.Type);
            var conditions = document.GetValue("Conditions", StringComparison.OrdinalIgnoreCase) as JArray;
            var casts = document.GetValue("Casts", StringComparison.OrdinalIgnoreCase) as JArray;
            var expressions = conditions?.OfType<JObject>()
                .Select(condition => condition.GetValue("Expression", StringComparison.OrdinalIgnoreCase))
                .OfType<JObject>().SelectMany(expression => expression.DescendantsAndSelf().OfType<JObject>())
                ?? Enumerable.Empty<JObject>();
            foreach (var expression in expressions)
                ValidateDiscreteJsonValue(types, expression.GetValue("ParameterId", StringComparison.OrdinalIgnoreCase), expression);
            foreach (var cast in casts?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                var samples = cast.GetValue("ParameterSnapshots", StringComparison.OrdinalIgnoreCase) as JArray;
                foreach (var sample in samples?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
                    if ((sample.GetValue("SourceParameterId", StringComparison.OrdinalIgnoreCase)?.Value<int>() ?? 0) == 0)
                        ValidateDiscreteJsonValue(types, sample.GetValue("TargetParameterId", StringComparison.OrdinalIgnoreCase), sample);
            }
        }

        private static void ValidateDiscreteJsonValue(Dictionary<int, StateMachineParameterType> types, JToken id, JObject owner)
        {
            if (id == null || !types.TryGetValue(id.Value<int>(), out var type)) return;
            var token = owner.GetValue("Value", StringComparison.OrdinalIgnoreCase);
            if (token != null && ((token.Type != JTokenType.Integer && token.Type != JTokenType.Float) ||
                !StateMachineParameterDefinition.AcceptsValue(type, token.Value<double>())))
                throw new InvalidOperationException($"Invalid {type} value for character parameter {id} at {token.Path}.");
        }

        /// <summary>
        /// 按当前列表顺序返回首个路径匹配的状态绑定，未命中返回空。
        /// </summary>
        public MobaStateBinding State(string path)
        {
            foreach (var state in States)
                if (state.Path == path) return state;
            return null;
        }

        /// <summary>
        /// 按当前列表顺序返回首个技能绑定，未命中返回空。
        /// </summary>
        public MobaCastBinding Cast(int skillId)
        {
            foreach (var cast in Casts)
                if (cast.SkillId == skillId) return cast;
            return null;
        }

        /// <summary>
        /// 返回首个匹配条件的表达式，不缓存可变绑定。
        /// </summary>
        public MobaConditionExpression Condition(string key)
        {
            foreach (var condition in Conditions)
                if (condition.Key == key) return condition.Expression;
            return null;
        }

        public void Validate(StateMachineDefinition definition)
        {
            if (definition == null || Conditions == null || States == null || Casts == null ||
                DefinitionId != definition.DefinitionId)
                throw new InvalidOperationException("Character binding definition mismatch.");
            MobaCharacterHfsmParameterService.ValidateParameterDeclarations(definition);
            var parameters = definition.Parameters.ToDictionary(parameter => parameter.Id);
            DeathCasting?.Validate();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var condition in Conditions)
            {
                if (condition == null || string.IsNullOrWhiteSpace(condition.Key) || !keys.Add(condition.Key) ||
                    MobaCharacterHfsmProfile.IsSupportedConditionKey(condition.Key))
                    throw new InvalidOperationException("Invalid or duplicate character condition binding.");
                var count = 0;
                condition.Expression?.Validate(parameters, 0, ref count);
                if (condition.Expression == null) throw new InvalidOperationException("Missing character condition expression.");
            }
            var paths = new HashSet<string>(StringComparer.Ordinal);
            CollectPaths(definition, definition.RootMachineId, string.Empty, paths, new HashSet<string>());
            keys.Clear();
            foreach (var state in States)
                if (state == null || !paths.Contains(state.Path) || !keys.Add(state.Path) ||
                    (state.CastContext != "None" && state.CastContext != "Current" && state.CastContext != "RetainCommitted") ||
                    (state.CastKind != "Any" && state.CastKind != "BasicAttack" && state.CastKind != "Active" && state.CastKind != "Auxiliary") ||
                    (state.CaptureAim && string.IsNullOrWhiteSpace(state.AimScope)))
                    throw new InvalidOperationException("Invalid character state binding.");
            keys.Clear();
            foreach (var cast in Casts)
            {
                if (cast == null || cast.ParameterSnapshots == null || cast.SkillId <= 0 || !keys.Add(cast.SkillId.ToString()) ||
                    (cast.CastKind != "LoadoutSlot" && cast.CastKind != "BasicAttack" && cast.CastKind != "Active" && cast.CastKind != "Auxiliary") ||
                    (cast.LevelSource != "CurrentSlot" && cast.LevelSource != "Slot" && cast.LevelSource != "ActivationBuff") ||
                    (cast.LevelSource == "Slot" ? cast.LevelSourceSlot <= 0 : cast.LevelSourceSlot != 0) ||
                    (cast.LevelSource == "ActivationBuff" ? cast.LevelSourceBuffId <= 0 : cast.LevelSourceBuffId != 0) ||
                    (cast.AimSource != "Input" && cast.AimSource != "StateAimSnapshot" && cast.AimSource != "InputWithinStateCone") ||
                    (cast.AimSource != "Input" && (string.IsNullOrWhiteSpace(cast.AimScope) ||
                        !States.Exists(x => x.AimScope == cast.AimScope && x.CaptureAim))) ||
                    float.IsNaN(cast.AimConeHalfAngleDegrees) || float.IsInfinity(cast.AimConeHalfAngleDegrees) ||
                    (cast.AimSource == "InputWithinStateCone" ?
                        cast.AimConeHalfAngleDegrees <= 0 || cast.AimConeHalfAngleDegrees > 90 : cast.AimConeHalfAngleDegrees != 0))
                    throw new InvalidOperationException("Invalid character cast binding.");
                if ((cast.ActionRequestEvent != null || cast.ActionRequestPath != null) &&
                    (string.IsNullOrWhiteSpace(cast.ActionRequestEvent) || string.IsNullOrWhiteSpace(cast.ActionRequestPath) ||
                     !States.Exists(state => state.Path == cast.ActionRequestPath && state.CastContext != "None")))
                    throw new InvalidOperationException("Timeline cast action requires an event and a cast state binding.");
                var targets = new HashSet<int>();
                foreach (var sample in cast.ParameterSnapshots)
                    if (sample == null || !parameters.TryGetValue(sample.TargetParameterId, out var target) ||
                        !targets.Add(sample.TargetParameterId) || !target.SupportedOperations.Contains((int)AbilityKit.Modifiers.ModifierOp.Override) ||
                        float.IsNaN(sample.Value) || float.IsInfinity(sample.Value) ||
                        (sample.SourceParameterId == 0
                            ? !StateMachineParameterDefinition.AcceptsValue(target.Type, sample.Value)
                            : !parameters.TryGetValue(sample.SourceParameterId, out var source) ||
                                (target.Type != StateMachineParameterType.Float && target.Type != source.Type)))
                        throw new InvalidOperationException("Invalid cast parameter snapshot binding.");
            }
        }

        private static void CollectPaths(StateMachineDefinition definition, string machineId, string prefix,
            HashSet<string> paths, HashSet<string> visited)
        {
            if (!visited.Add(machineId)) throw new InvalidOperationException("Cyclic character state topology.");
            var machine = definition.Machines.Find(x => x.Id == machineId);
            if (machine == null) throw new InvalidOperationException("Missing character state machine.");
            foreach (var state in machine.States)
            {
                var path = prefix + machineId + "/" + state.Id;
                paths.Add(path);
                if (!string.IsNullOrEmpty(state.ChildMachineId))
                    CollectPaths(definition, state.ChildMachineId, path + "/", paths, visited);
            }
            visited.Remove(machineId);
        }
    }

    public sealed class MobaConditionBinding
    {
        public string Key { get; set; }
        public MobaConditionExpression Expression { get; set; }
    }

    public sealed class MobaConditionExpression
    {
        public string Fact { get; set; }
        public int ParameterId { get; set; }
        public string Comparison { get; set; } = "eq";
        public float Value { get; set; }
        public List<MobaConditionExpression> All { get; set; }
        public List<MobaConditionExpression> Any { get; set; }
        public MobaConditionExpression Not { get; set; }

        internal void Validate(IReadOnlyDictionary<int, StateMachineParameterDefinition> parameters, int depth, ref int count)
        {
            if (depth > 8 || ++count > 64) throw new InvalidOperationException("Character condition exceeds bounds.");
            var kinds = (Fact != null ? 1 : 0) + (ParameterId != 0 ? 1 : 0) + (All != null ? 1 : 0) +
                (Any != null ? 1 : 0) + (Not != null ? 1 : 0);
            if (kinds != 1 || float.IsNaN(Value) || float.IsInfinity(Value))
                throw new InvalidOperationException("Invalid character condition expression.");
            if (Fact != null && Fact != "alive" && Fact != "dead" && Fact != "controlled" && Fact != "casting" && Fact != "casting.automatic" &&
                Fact != "basic.attack.cast" && Fact != "active.skill.cast" && Fact != "auxiliary.skill.cast" && Fact != "moving" && Fact != "idle")
                throw new InvalidOperationException("Unknown character fact: " + Fact);
            if (ParameterId != 0 && (!parameters.TryGetValue(ParameterId, out var parameter) ||
                !StateMachineParameterDefinition.AcceptsComparison(parameter.Type, Comparison) ||
                !StateMachineParameterDefinition.AcceptsValue(parameter.Type, Value)))
                throw new InvalidOperationException($"Invalid comparison or value for character parameter {ParameterId}.");
            if (All != null || Any != null)
            {
                var children = All ?? Any;
                if (children.Count == 0) throw new InvalidOperationException("Empty character condition group.");
                foreach (var child in children)
                {
                    if (child == null) throw new InvalidOperationException("Null character condition.");
                    child.Validate(parameters, depth + 1, ref count);
                }
            }
            Not?.Validate(parameters, depth + 1, ref count);
        }

        internal bool Evaluate(MobaCharacterHfsmFacts facts, StateMachineDefinition definition, Func<string, bool> fact)
        {
            if (Fact != null) return fact(Fact);
            if (Not != null) return !Not.Evaluate(facts, definition, fact);
            if (All != null) return All.TrueForAll(x => x.Evaluate(facts, definition, fact));
            if (Any != null) return Any.Exists(x => x.Evaluate(facts, definition, fact));
            var fallback = definition.Parameters.Find(x => x.Id == ParameterId)?.DefaultValue ?? 0f;
            var value = facts.Parameters?.Resolve(facts.ActorId, ParameterId, fallback) ?? fallback;
            switch (Comparison)
            {
                case "eq": return value == Value;
                case "ne": return value != Value;
                case "lt": return value < Value;
                case "le": return value <= Value;
                case "gt": return value > Value;
                case "ge": return value >= Value;
                default: throw new InvalidOperationException("Invalid character parameter comparison.");
            }
        }
    }

    public sealed class MobaStateBinding
    {
        public string Path { get; set; }
        public string CastContext { get; set; } = "None";
        public string CastKind { get; set; } = "Any";
        public string AimScope { get; set; }
        public bool CaptureAim { get; set; }
    }

    public sealed class MobaCastBinding
    {
        public int SkillId { get; set; }
        /// <summary>
        /// 等级来源为当前槽、显式槽，或激活模式 Buff 持有的原 Cast。
        /// </summary>
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public string LevelSource { get; set; } = "CurrentSlot";
        /// <summary>
        /// 显式来源槽的编号，从一开始；仅 Slot 来源使用。
        /// </summary>
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public int LevelSourceSlot { get; set; }
        /// <summary>
        /// 激活模式的 Buff 定义；同施法者有效来源必须唯一。
        /// </summary>
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public int LevelSourceBuffId { get; set; }
        public string CastKind { get; set; } = "LoadoutSlot";
        /// <summary>
        /// 由时间轴发起的转换事件和必须当帧进入的状态路径；未配置时沿用隐式施法入口。
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string ActionRequestEvent { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string ActionRequestPath { get; set; }
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool RespectActionControl { get; set; }
        public string AimSource { get; set; } = "Input";
        public string AimScope { get; set; }
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public float AimConeHalfAngleDegrees { get; set; }

        /// <summary>Validate the horizontal input against a frozen scope axis without mutating either source.</summary>
        public bool TryConstrainInputAim(in Vec3 input, in Vec3 axis, out Vec3 direction)
        {
            direction = Vec3.Zero;
            if (AimSource != "InputWithinStateCone" || !Finite(input.X) || !Finite(input.Y) || !Finite(input.Z) ||
                !Finite(axis.X) || !Finite(axis.Y) || !Finite(axis.Z) || !Finite(AimConeHalfAngleDegrees) ||
                AimConeHalfAngleDegrees <= 0 || AimConeHalfAngleDegrees > 90) return false;
            var ray = DeterministicMathBridge.ToFixed(new Vec3(input.X, 0, input.Z));
            var basis = DeterministicMathBridge.ToFixed(new Vec3(axis.X, 0, axis.Z));
            if (ray.SqrMagnitude <= Fixed64.Zero || basis.SqrMagnitude <= Fixed64.Zero) return false;
            ray = ray.Normalized;
            basis = basis.Normalized;
            var cosine = DeterministicMath.Cos(Fixed64.FromSingle(AimConeHalfAngleDegrees) *
                DeterministicMath.Pi / Fixed64.FromInt32(180));
            // Include an authored boundary despite float input quantization, using the common math epsilon.
            if (ray.X * basis.X + ray.Z * basis.Z + DeterministicMathBridge.Epsilon < cosine) return false;
            direction = DeterministicMathBridge.ToVec3(ray);
            return true;
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        public List<MobaParameterSnapshotBinding> ParameterSnapshots { get; set; } = new List<MobaParameterSnapshotBinding>();
    }

    public sealed class MobaParameterSnapshotBinding
    {
        public int SourceParameterId { get; set; }
        public int TargetParameterId { get; set; }
        /// <summary>Explicit selected-candidate value when no source parameter is used.</summary>
        public float Value { get; set; }
    }

    public readonly struct MobaPreparedParameterSnapshot
    {
        public readonly int TargetParameterId;
        public readonly float Value;
        public MobaPreparedParameterSnapshot(int targetParameterId, float value)
        { TargetParameterId = targetParameterId; Value = value; }
    }
}
