using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World.DI;
using AbilityKit.Demo.Moba.Attributes;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Payload;

namespace AbilityKit.Demo.Moba.Services
{
    public static class SkillRulePayloadFields
    {
        private const string PayloadPrefix = "payload:";
        private const string LegacyFieldPrefix = "field:";
        internal const string ParameterPathPrefix = "skill.param.";

        public const string SkillId = "skill.id";
        public const string SkillSlot = "skill.slot";
        public const string SkillLevel = "skill.level";
        public const string SkillCost = "skill.cost";
        public const string SkillCooldownMs = "skill.cooldown_ms";
        public const string SkillCooldownRemainingMs = "skill.cooldown_remaining_ms";
        public const string CasterActorId = "caster.actor_id";
        public const string TargetActorId = "target.actor_id";
        public const string CasterMana = "caster.mana";
        public const string CasterManaMax = "caster.mana.max";
        public const string CasterManaPercent = "caster.mana.percent";
        public const string CasterResourceMana = "caster.resource.2";
        public const string CasterResourceManaMax = "caster.resource.2.max";

        public static int FieldId(string name)
        {
            return string.IsNullOrEmpty(name) ? 0 : StableStringId.Get(PayloadPrefix + name);
        }

        public static int LegacyFieldId(string name)
        {
            return string.IsNullOrEmpty(name) ? 0 : StableStringId.Get(LegacyFieldPrefix + name);
        }
    }

    [GeneratePayloadAccessorOptions(InstanceDynamicNumericFields = true, DynamicFieldPrefix = SkillRulePayloadFields.ParameterPathPrefix,
        DynamicFieldNamesProvider = typeof(SkillParameterPayloadReader))]
    [GeneratePayloadAccessor(typeof(SkillPipelineContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.SkillId), nameof(SkillPipelineContext.SkillId), PayloadAccessorValueKind.Int, true)]
    [GeneratePayloadAccessor(typeof(SkillPipelineContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.SkillSlot), nameof(SkillPipelineContext.SkillSlot), PayloadAccessorValueKind.Int, true)]
    [GeneratePayloadAccessor(typeof(SkillPipelineContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.SkillLevel), nameof(TryReadSkillLevel), PayloadAccessorValueKind.ClampMinOneInt, true, SourceIsReader = true)]
    [GeneratePayloadAccessor(typeof(SkillPipelineContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.CasterActorId), nameof(SkillPipelineContext.CasterActorId), PayloadAccessorValueKind.Int, true, FieldIdLabel = SkillRulePayloadFields.CasterActorId)]
    [GeneratePayloadAccessor(typeof(SkillPipelineContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.TargetActorId), nameof(SkillPipelineContext.TargetActorId), PayloadAccessorValueKind.Int, true, FieldIdLabel = SkillRulePayloadFields.TargetActorId)]
    [GeneratePayloadAccessor(typeof(SkillPipelineContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.SkillCost), "ResolvedConfiguration.ResourceCost", PayloadAccessorValueKind.Int, true, AvailableWhen = "ResolvedConfiguration.IsValid")]
    [GeneratePayloadAccessor(typeof(SkillPipelineContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.SkillCooldownMs), "ResolvedConfiguration.CooldownMs", PayloadAccessorValueKind.Int, true, AvailableWhen = "ResolvedConfiguration.IsValid")]
    [GeneratePayloadAccessor(typeof(SkillPipelineContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.SkillCooldownRemainingMs), nameof(TryReadCooldownRemaining), PayloadAccessorValueKind.Double, true, SourceIsReader = true)]
    [GeneratePayloadAccessor(typeof(SkillPipelineContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.CasterMana), nameof(TryReadMana), PayloadAccessorValueKind.Double, true, SourceIsReader = true)]
    [GeneratePayloadAccessor(typeof(SkillPipelineContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.CasterManaMax), nameof(TryReadManaMax), PayloadAccessorValueKind.Double, true, SourceIsReader = true)]
    [GeneratePayloadAccessor(typeof(SkillPipelineContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.CasterManaPercent), nameof(TryReadManaPercent), PayloadAccessorValueKind.Double, true, SourceIsReader = true)]
    [GeneratePayloadAccessor(typeof(SkillPipelineContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.CasterResourceMana), nameof(TryReadMana), PayloadAccessorValueKind.Double, true, SourceIsReader = true)]
    [GeneratePayloadAccessor(typeof(SkillPipelineContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.CasterResourceManaMax), nameof(TryReadManaMax), PayloadAccessorValueKind.Double, true, SourceIsReader = true)]
    public sealed partial class SkillPipelineContextPayloadAccessor
    {
        private readonly IWorldResolver _services;
        private MobaConfigDatabase _configs;
        private MobaActorLookupService _actors;
        private IFrameTime _time;
        private readonly SkillParameterPayloadReader _parameters = new SkillParameterPayloadReader();

        public SkillPipelineContextPayloadAccessor(MobaConfigDatabase configs, MobaActorLookupService actors, IFrameTime time = null)
        {
            _configs = configs;
            _actors = actors;
            _time = time;
        }

        public SkillPipelineContextPayloadAccessor(IWorldResolver services)
        {
            _services = services;
        }

        private partial bool SupportsDynamicNumericField(int fieldId) => _parameters.Supports(ResolveConfigs(null), fieldId);

        private partial bool TryReadDynamicNumeric(in SkillPipelineContext args, int fieldId, out double value) =>
            _parameters.TryRead(ResolveConfigs(args), args.SkillId, args.GetSkillLevel(), fieldId, out value);

        private bool TryReadSkillLevel(in SkillPipelineContext args, out int value)
        {
            value = args.GetSkillLevel();
            return true;
        }

        private bool TryReadCooldownRemaining(in SkillPipelineContext args, out double value)
        {
            value = GetCooldownRemainingMs(args);
            return true;
        }

        private bool TryReadMana(in SkillPipelineContext args, out double value) =>
            TryGetResource(args, args.CasterActorId, ResourceType.Mana, out value, out _);

        private bool TryReadManaMax(in SkillPipelineContext args, out double value) =>
            TryGetResource(args, args.CasterActorId, ResourceType.Mana, out _, out value);

        private bool TryReadManaPercent(in SkillPipelineContext args, out double value)
        {
            value = 0d;
            if (!TryGetResource(args, args.CasterActorId, ResourceType.Mana, out var current, out var max) || max <= 0d) return false;
            value = current / max;
            return true;
        }

        private bool TryGetResource(SkillPipelineContext context, int actorId, ResourceType resourceType, out double current, out double max)
        {
            current = 0d;
            max = 0d;
            var actors = ResolveActors(context);
            if (actorId <= 0 || resourceType == ResourceType.None || actors == null) return false;
            if (!actors.TryGetActorEntity(actorId, out var actor) || actor == null) return false;
            if (!actor.hasResourceContainer || actor.resourceContainer.Value == null || actor.resourceContainer.Value.Map == null) return false;
            if (!actor.resourceContainer.Value.Map.TryGetValue(resourceType, out var state) || state == null) return false;

            current = MobaResourceFixedConvert.ToSingle(state.Current);
            max = ResolveResourceMax(actor, state, resourceType);
            // ReserveCast debits the live resource before the shared release
            // trigger runs. Project the cast-owned reservation back into the
            // release predicate so the same cost is not checked twice.
            if (context.TryGetSkillRuntimeHandle(out var handle) &&
                context.WorldServices != null &&
                context.WorldServices.TryResolve<MobaSkillEconomyService>(out var economy) && economy != null &&
                economy.TryGetReleaseResourceAdjustment(in handle, resourceType, out var adjustment, out _))
            {
                current += MobaResourceFixedConvert.ToSingle(adjustment);
            }
            return true;
        }

        private double GetCooldownRemainingMs(SkillPipelineContext context)
        {
            // Independent child recasts reserve their own zero-cooldown input;
            // the original slot cooldown continues running on the loadout.
            if (context != null && context.TryGetSkillRuntimeHandle(out var handle) &&
                context.WorldServices != null &&
                context.WorldServices.TryResolve<MobaSkillCastRuntimeService>(out var casts) && casts != null &&
                casts.TryGetRecastArea(in handle, out _)) return 0d;
            var actors = ResolveActors(context);
            if (context == null || actors == null) return 0d;
            if (!MobaSkillRuntimeAccess.TryGetActiveSkill(actors, context.CasterActorId, context.SkillSlot, context.SkillId, out var runtime) || runtime == null) return 0d;

            var now = MobaSkillRuntimeAccess.GetCurrentTimeMs(ResolveTime(context));
            return Math.Max(0d, runtime.CooldownEndTimeMs - now);
        }

        private MobaConfigDatabase ResolveConfigs(SkillPipelineContext context)
        {
            if (context != null && context.WorldServices != null && context.WorldServices.TryResolve<MobaConfigDatabase>(out var configs) && configs != null)
            {
                _configs = configs;
                return configs;
            }

            if (_configs == null && _services != null)
            {
                _services.TryResolve(out _configs);
            }

            return _configs;
        }

        private MobaActorLookupService ResolveActors(SkillPipelineContext context)
        {
            if (context != null && context.WorldServices != null && context.WorldServices.TryResolve<MobaActorLookupService>(out var actors) && actors != null)
            {
                _actors = actors;
                return actors;
            }

            if (_actors == null && _services != null)
            {
                _services.TryResolve(out _actors);
            }

            return _actors;
        }

        private IFrameTime ResolveTime(SkillPipelineContext context)
        {
            if (context != null && context.WorldServices != null && context.WorldServices.TryResolve<IFrameTime>(out var time) && time != null)
            {
                _time = time;
                return time;
            }

            if (_time == null && _services != null)
            {
                _services.TryResolve(out _time);
            }

            return _time;
        }

        private static double ResolveResourceMax(global::ActorEntity actor, ResourceState state, ResourceType resourceType)
        {
            if (state != null && state.LastMax > AbilityKit.Deterministic.Fixed64.Zero) return MobaResourceFixedConvert.ToSingle(state.LastMax);
            if (actor == null || !actor.hasAttributeGroup || actor.attributeGroup.Group == null) return 0d;

            var attr = resourceType switch
            {
                ResourceType.Hp => BattleAttributeType.MAX_HP,
                ResourceType.Mana => BattleAttributeType.MAX_MANA,
                _ => BattleAttributeType.None
            };

            return attr != BattleAttributeType.None
                ? actor.attributeGroup.Group.GetValue(MobaAttributeIds.Get(attr))
                : 0d;
        }
    }

    [GeneratePayloadAccessorOptions(InstanceDynamicNumericFields = true, DynamicFieldPrefix = SkillRulePayloadFields.ParameterPathPrefix,
        DynamicFieldNamesProvider = typeof(SkillParameterPayloadReader))]
    [GeneratePayloadAccessor(typeof(SkillCastContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.SkillId), nameof(SkillCastContext.SkillId), PayloadAccessorValueKind.Int, true)]
    [GeneratePayloadAccessor(typeof(SkillCastContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.SkillSlot), nameof(SkillCastContext.SkillSlot), PayloadAccessorValueKind.Int, true)]
    [GeneratePayloadAccessor(typeof(SkillCastContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.SkillLevel), nameof(SkillCastContext.SkillLevel), PayloadAccessorValueKind.ClampMinOneInt, true)]
    [GeneratePayloadAccessor(typeof(SkillCastContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.CasterActorId), nameof(SkillCastContext.CasterActorId), PayloadAccessorValueKind.Int, true, FieldIdLabel = SkillRulePayloadFields.CasterActorId)]
    [GeneratePayloadAccessor(typeof(SkillCastContext), typeof(SkillRulePayloadFields), nameof(SkillRulePayloadFields.TargetActorId), nameof(SkillCastContext.TargetActorId), PayloadAccessorValueKind.Int, true, FieldIdLabel = SkillRulePayloadFields.TargetActorId)]
    public sealed partial class SkillCastContextPayloadAccessor
    {
        private readonly IWorldResolver _services;
        private readonly SkillParameterPayloadReader _parameters = new SkillParameterPayloadReader();
        private MobaConfigDatabase _configs;

        public SkillCastContextPayloadAccessor(IWorldResolver services = null)
        {
            _services = services;
        }

        private partial bool SupportsDynamicNumericField(int fieldId)
        {
            if (_services != null && _services.TryResolve<MobaConfigDatabase>(out var configs) && configs != null)
                _configs = configs;
            return _parameters.Supports(_configs, fieldId);
        }

        private partial bool TryReadDynamicNumeric(in SkillCastContext args, int fieldId, out double value)
        {
            value = 0d;
            if (args.WorldServices == null || !args.WorldServices.TryResolve<MobaConfigDatabase>(out var configs) || configs == null)
                return false;
            _configs = configs;
            return _parameters.TryRead(configs, args.SkillId, args.SkillLevel, fieldId, out value);
        }
    }

    /// <summary>
    /// 技能参数字段按当前配置库索引，读取始终以实际技能及等级表为准。
    /// 不跨配置库复用字段名索引，也不将配置相关字段注册到静态目录。
    /// </summary>
    internal sealed class SkillParameterPayloadReader
    {
        private readonly MobaConfiguredPayloadFieldIndex _index = new MobaConfiguredPayloadFieldIndex(
            SkillRulePayloadFields.ParameterPathPrefix, EnumerateNames, SkillRulePayloadFields.FieldId);

        internal bool Supports(MobaConfigDatabase configs, int fieldId)
        {
            return _index.Supports(configs, fieldId);
        }

        internal bool TryRead(MobaConfigDatabase configs, int skillId, int skillLevel, int fieldId, out double value)
        {
            value = 0d;
            if (configs == null || !_index.TryGetName(configs, fieldId, out var name) ||
                !configs.TryGetSkill(skillId, out var skill) || skill == null ||
                !configs.TryGetSkillLevelTable(skill.LevelTableId, out var table) || table == null ||
                !table.TryGetParameter(Math.Max(1, skillLevel), name, out var parameter)) return false;
            value = parameter;
            return true;
        }

        /// <summary>
        /// 仅枚举已被技能引用的等级表参数名称，供各读取器和作者化查询共用。
        /// </summary>
        internal static IEnumerable<string> EnumerateNames(MobaConfigDatabase configs)
        {
            if (configs == null) yield break;
            foreach (var skill in configs.GetAllSkills())
            {
                if (skill == null || skill.LevelTableId <= 0 ||
                    !configs.TryGetSkillLevelTable(skill.LevelTableId, out var table) || table?.ParamNames == null) continue;
                foreach (var name in table.ParamNames)
                {
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    yield return name;
                }
            }
        }
    }

    /// <summary>
    /// 对象边界仅负责解包和访问器分派；具体载荷由已登记实例或生成契约读取。
    /// </summary>
    public sealed class MobaObjectPayloadAccessor : IPayloadIntAccessor<object>, IPayloadDoubleAccessor<object>
    {
        private readonly PayloadAccessorRegistry _registry;

        public MobaObjectPayloadAccessor(PayloadAccessorRegistry registry)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        /// <summary>
        /// object 并不代表固定载荷契约，字段支持由具体事件类型判定。
        /// </summary>
        public void Register()
        {
            _registry.RegisterIntAccessor<object>(this);
            _registry.RegisterDoubleAccessor<object>(this);
        }

        public bool TryGet(in object args, int fieldId, out int value)
        {
            if (args is EffectContextWrapper wrapper)
            {
                object inner = wrapper.Inner;
                return TryGet(in inner, fieldId, out value);
            }
            var found = _registry.TryGetExactInt(args, fieldId, out value, out var handled);
            if (handled) return found;

            return MobaGeneratedPayloadAccessorManifest.TryReadInt(args, fieldId, out value, out _);
        }

        public bool TryGet(in object args, int fieldId, out double value)
        {
            if (args is EffectContextWrapper wrapper)
            {
                object inner = wrapper.Inner;
                return TryGet(in inner, fieldId, out value);
            }
            var found = _registry.TryGetExactDouble(args, fieldId, out value, out var handled);
            if (handled) return found;

            return MobaGeneratedPayloadAccessorManifest.TryReadDouble(args, fieldId, out value, out _);
        }
    }
}
