using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.Share.Effect;
using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Events.Buff;
using AbilityKit.Demo.Moba.Events.Summon;
using AbilityKit.Demo.Moba.Events.Unit;
using AbilityKit.Demo.Moba.Gameplay.Structures;
using AbilityKit.Demo.Moba.Gameplay.Triggering;
using AbilityKit.Demo.Moba.Minions;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs.Triggering;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Demo.Moba.Services.Triggering;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using AbilityKit.Demo.Moba.Triggering;
using AbilityKit.Triggering.Payload;

namespace AbilityKit.Demo.Moba.Systems
{
    /// <summary>
    /// MOBA 示例的项目级 Trigger 事件目录。事件名由生产者所属领域定义，目录引用原常量。
    /// 类型上的声明保留正式运行时的精确绑定、前缀绑定和既有兼容项（如 on_buff_added）。
    /// 按 EffectId 派生的 Buff 事件和按根所有者派生的召唤物事件由各自的命名方法生成，
    /// 分别使用 buff. 和 summon. 的绑定，不枚举运行时后缀。其余前缀不承诺任意后缀都有生产者。
    /// </summary>
    [MobaTriggerEvent("skill.", typeof(SkillCastContext), isPrefix: true)]
    [MobaTriggerEvent(MobaBuffTriggering.Prefixes.Buff, typeof(BuffEventArgs), isPrefix: true)]
    [MobaTriggerEvent(MobaBuffTriggering.Events.ApplyOrRefresh, typeof(BuffEventArgs))]
    [MobaTriggerEvent(MobaBuffTriggering.Events.Remove, typeof(BuffEventArgs))]
    [MobaTriggerEvent(MobaBuffTriggering.Events.Interval, typeof(BuffEventArgs))]
    [MobaTriggerEvent(TriggeringConstants.Events.OnBuffAdded, typeof(BuffEventArgs))]
    [MobaTriggerEvent(MobaAreaTriggering.Prefix, typeof(AreaEventArgs), isPrefix: true)]
    [MobaTriggerEvent(EffectTriggering.EventNames.Apply, typeof(EffectEventArgs))]
    [MobaTriggerEvent(EffectTriggering.EventNames.Tick, typeof(EffectEventArgs))]
    [MobaTriggerEvent(EffectTriggering.EventNames.Remove, typeof(EffectEventArgs))]
    [MobaTriggerEvent(MobaPresentationTriggering.Prefixes.Presentation, typeof(PresentationEventArgs), isPrefix: true)]
    [MobaTriggerEvent("gameplay.", typeof(GameplayLifecycleEventArgs), isPrefix: true)]
    [MobaTriggerEvent(DamagePipelineEvents.AttackCreated, typeof(AttackInfo))]
    [MobaTriggerEvent(DamagePipelineEvents.BeforeCalc, typeof(AttackInfo))]
    [MobaTriggerEvent(DamagePipelineEvents.CalcBegin, typeof(AttackCalcInfo))]
    [MobaTriggerEvent(DamagePipelineEvents.AfterBase, typeof(AttackCalcInfo))]
    [MobaTriggerEvent(DamagePipelineEvents.AfterMitigate, typeof(AttackCalcInfo))]
    [MobaTriggerEvent(DamagePipelineEvents.AfterShield, typeof(AttackCalcInfo))]
    [MobaTriggerEvent(DamagePipelineEvents.CalcFinal, typeof(AttackCalcInfo))]
    [MobaTriggerEvent(DamagePipelineEvents.BeforeApply, typeof(AttackCalcInfo))]
    [MobaTriggerEvent(DamagePipelineEvents.AfterApply, typeof(DamageResult))]
    [MobaTriggerEvent(DamagePipelineEvents.HealthCommitted, typeof(MobaHealthChangeResult))]
    [MobaTriggerEvent(HealPipelineEvents.BeforeApply, typeof(MobaHealRequest))]
    [MobaTriggerEvent(HealPipelineEvents.AfterApply, typeof(MobaHealthChangeResult))]
    [MobaTriggerEvent(ProjectileTriggering.Events.Hit, typeof(ProjectileHitEvent))]
    [MobaTriggerEvent(ProjectileTriggering.Events.Spawn, typeof(ProjectileSpawnEvent))]
    [MobaTriggerEvent(ProjectileTriggering.Events.Tick, typeof(ProjectileTickEvent))]
    [MobaTriggerEvent(ProjectileTriggering.Events.Exit, typeof(ProjectileExitEvent))]
    [MobaTriggerEvent("summon.", typeof(SummonEventPayload), isPrefix: true)]
    [MobaTriggerEvent("unit.", typeof(UnitEventPayload), isPrefix: true)]
    [MobaTriggerEvent(MobaUnitTriggering.Events.Die, typeof(UnitDieEventPayload))]
    [MobaTriggerEvent(MobaUnitTriggering.Events.HeroTakedown, typeof(HeroTakedownEventPayload))]
    [MobaTriggerEvent(MobaStructureEvents.Damaged, typeof(MobaStructureEventArgs))]
    [MobaTriggerEvent(MobaStructureEvents.Destroyed, typeof(MobaStructureEventArgs))]
    [MobaTriggerEvent(MobaMinionEvents.BaseDamage, typeof(MobaMinionBaseDamageEvent))]
    internal static class MobaTriggerEventCatalog
    {
        private static readonly Lazy<HashSet<Type>> SubscriptionPayloadTypes = new Lazy<HashSet<Type>>(() =>
            new HashSet<Type>(MobaEventSubscriptionRegistry.CreateGeneratedOnly().EnumerateMappings().Select(mapping => mapping.ArgsType)));

        internal static bool TryGetPayloadFields(Type payloadType, out IReadOnlyList<MobaPayloadFieldDescriptor> fields)
        {
            if (MobaGeneratedPayloadAccessorManifest.TryGetFields(payloadType, out fields)) return true;
            fields = Array.Empty<MobaPayloadFieldDescriptor>();
            return SubscriptionPayloadTypes.Value.Contains(payloadType);
        }

        /// <summary>
        /// 全局规则默认使用声明的类型通道。这里显式保留已有生产者为全局规则发布的装箱通道，
        /// 不改变 Owner 绑定的类型映射，也不要求生产者为新事件同时发布两个通道。
        /// </summary>
        internal static Type ResolveGlobalChannelType(string eventName, Type argsType) => eventName switch
        {
            MobaUnitTriggering.Events.Spawn or MobaUnitTriggering.Events.Despawn or MobaUnitTriggering.Events.Die
                or DamagePipelineEvents.HealthCommitted or HealPipelineEvents.BeforeApply or HealPipelineEvents.AfterApply
                or MobaMinionEvents.BaseDamage => typeof(object),
            _ => argsType,
        };

        /// <summary>
        /// 由项目生产者发布、但沿用前缀绑定的固定事件。不生成精确订阅映射，
        /// 不作为配置校验白名单；编辑器可用它识别具有已知生产者的字段 ID 选择入口。
        /// </summary>
        internal static IReadOnlyList<string> PrefixBoundEvents { get; } = Array.AsReadOnly(new[]
        {
            MobaSkillTriggering.Events.PreCastStart,
            MobaSkillTriggering.Events.PreCastComplete,
            MobaSkillTriggering.Events.PreCastFail,
            MobaSkillTriggering.Events.PreCastInterrupt,
            MobaSkillTriggering.Events.CastStart,
            MobaSkillTriggering.Events.CastComplete,
            MobaSkillTriggering.Events.CastFail,
            MobaSkillTriggering.Events.CastInterrupt,
            MobaSkillTriggering.Events.BasicAttackLaunched,

            MobaAreaTriggering.Delay,
            MobaAreaTriggering.Spawn,
            MobaAreaTriggering.Enter,
            MobaAreaTriggering.Cross,
            MobaAreaTriggering.Exit,
            MobaAreaTriggering.Tick,
            MobaAreaTriggering.Expire,

            GameplayTriggerEvents.Started,
            GameplayTriggerEvents.Tick,
            GameplayTriggerEvents.TimeExpired,
            GameplayTriggerEvents.ScoreChanged,
            GameplayTriggerEvents.Ended,

            MobaUnitTriggering.Events.Spawn,
            MobaUnitTriggering.Events.Despawn,
            MobaUnitTriggering.Events.Respawn,

            MobaSummonTriggering.Events.Spawned,
            MobaSummonTriggering.Events.Despawned,
            MobaSummonTriggering.Events.Died,

            MobaPresentationTriggering.Events.Play,
            MobaPresentationTriggering.Events.Stop,
        });
    }

    /// <summary>
    /// 单次校验复用当前配置的字段目录，未提供配置时保留动态读取的未知状态。
    /// </summary>
    internal sealed class MobaPayloadReadSupport
    {
        private readonly MobaConfigDatabase _configs;
        private readonly IPayloadAccessorRegistry _registry;
        private readonly Dictionary<Type, HashSet<int>> _configured = new Dictionary<Type, HashSet<int>>();

        internal MobaPayloadReadSupport(MobaConfigDatabase configs, IPayloadAccessorRegistry registry = null)
        {
            _configs = configs;
            _registry = registry;
        }

        /// <summary>
        /// 查询当前校验上下文中的读取契约。返回 false 表示未知；返回 true 时由 supported 区分支持和不支持。
        /// 显式配置的动态字段集合优先于世界登记；无配置时保留静态契约及实际 registry 的判断。
        /// </summary>
        internal bool TryGetSupport(Type payloadType, int fieldId, MobaPayloadFieldReadKind readKind, out bool supported)
        {
            supported = false;
            if (payloadType == null) return false;
            if (!_configured.TryGetValue(payloadType, out var fields))
            {
                fields = _configs != null && MobaGeneratedPayloadAccessorManifest.TryGetDynamicFields(payloadType, out var catalog)
                    ? catalog.CollectFieldIds(_configs) : null;
                _configured.Add(payloadType, fields);
            }
            var integer = readKind == MobaPayloadFieldReadKind.Int;
            if (fields != null)
            {
                if (MobaGeneratedPayloadAccessorManifest.TryGetReadSupport(payloadType, fieldId, integer, out supported)) return true;
                supported = fields.Contains(fieldId);
                return true;
            }
            if (integer && _registry is PayloadAccessorRegistry concrete && concrete.TryIsIntFieldSupported(payloadType, fieldId, out supported))
                return true;
            if (!integer && _registry != null && _registry.TryIsFieldSupported(payloadType, fieldId, out supported))
                return true;
            if (MobaGeneratedPayloadAccessorManifest.TryGetReadSupport(payloadType, fieldId, integer, out supported))
                return true;
            return MobaTriggerEventCatalog.TryGetPayloadFields(payloadType, out var declared) && declared.Count == 0;
        }

        internal bool IsUnsupported(Type payloadType, int fieldId, MobaPayloadFieldReadKind readKind = MobaPayloadFieldReadKind.Double)
            => TryGetSupport(payloadType, fieldId, readKind, out var supported) && !supported;
    }
}
