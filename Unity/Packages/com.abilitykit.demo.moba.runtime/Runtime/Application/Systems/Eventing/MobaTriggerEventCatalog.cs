using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Ability.Share.Effect;
using AbilityKit.Combat.Projectile;
using AbilityKit.Demo.Moba.Config.Core;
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
using AbilityKit.Triggering.Runtime.Config.Plans;

namespace AbilityKit.Demo.Moba.Systems
{
    /// <summary>
    /// MOBA 示例的项目级 Trigger 事件目录。事件名由生产者所属领域定义，目录引用原常量。
    /// 此类型只声明框架 Effect 事件的订阅映射，发布仍由框架负责。
    /// 生产者领域与此类型的声明共同生成唯一映射清单，不重复登记。
    /// 按 EffectId 派生的 Buff 事件和按根所有者派生的召唤物事件由各自的命名方法生成，
    /// 分别使用 buff. 和 summon. 的绑定，不枚举运行时后缀。其余前缀不承诺任意后缀都有生产者。
    /// </summary>
    [MobaTriggerEvent(EffectTriggering.EventNames.Apply, typeof(EffectEventArgs))]
    [MobaTriggerEvent(EffectTriggering.EventNames.Tick, typeof(EffectEventArgs))]
    [MobaTriggerEvent(EffectTriggering.EventNames.Remove, typeof(EffectEventArgs))]
    internal static class MobaTriggerEventCatalog
    {
        private static readonly Lazy<MobaEventSubscriptionRegistry> DeclaredEvents =
            new Lazy<MobaEventSubscriptionRegistry>(MobaEventSubscriptionRegistry.CreateGeneratedOnly);

        private static readonly Lazy<HashSet<Type>> SubscriptionPayloadTypes = new Lazy<HashSet<Type>>(() =>
            new HashSet<Type>(EnumerateDeclaredMappings().Select(mapping => mapping.ArgsType)));

        /// <summary>
        /// 枚举正式生成目录，不包含运行时追加的扩展绑定。
        /// </summary>
        internal static IEnumerable<(string EventIdOrPrefix, Type ArgsType, bool IsPrefix)> EnumerateDeclaredMappings() =>
            DeclaredEvents.Value.EnumerateMappings();

        /// <summary>
        /// 确认精确声明或已列出的固定前缀成员的类型。普通前缀匹配仍可用于运行时订阅，
        /// 但不足以确认作者化字段契约；返回类型尚未应用全局订阅通道转换。
        /// </summary>
        internal static Type ResolveConfirmedEventType(string eventName)
        {
            if (string.IsNullOrEmpty(eventName)) return null;
            var events = DeclaredEvents.Value;
            if (events.TryGetExactArgsType(eventName, out var exactType)) return exactType;
            return MobaGeneratedEventMappingManifest.IsKnownPrefixEvent(eventName) &&
                events.TryGetArgsType(eventName, out var prefixType) ? prefixType : null;
        }

        internal static bool TryGetPayloadFields(Type payloadType, out IReadOnlyList<MobaPayloadFieldDescriptor> fields)
        {
            if (MobaGeneratedPayloadAccessorManifest.TryGetFields(payloadType, out fields)) return true;
            fields = Array.Empty<MobaPayloadFieldDescriptor>();
            return payloadType != null && (SubscriptionPayloadTypes.Value.Contains(payloadType) || MobaGeneratedEventMappingManifest.HasGlobalPayloadType(payloadType));
        }

        internal static bool TryGetPublication(string eventName, out MobaTriggerPublication publication) =>
            MobaGeneratedEventMappingManifest.TryGetPublication(eventName, out publication);

        /// <summary>
        /// 分别返回全局订阅的总线通道与实际载荷。默认两者均为类型通道声明的载荷类型。
        /// </summary>
        internal static (Type ChannelType, Type PayloadType) ResolveGlobalSubscription(string eventName, Type argsType) =>
            MobaGeneratedEventMappingManifest.TryGetGlobalObjectPayload(eventName, out var payloadType)
                ? (typeof(object), payloadType ?? argsType) : (argsType, argsType);

        /// <summary>
        /// 事件字段按实际入口读取；未完成类型映射的事件仍视为未知。
        /// </summary>
        internal static Type ResolveSubscriptionPayloadType(string eventName, Type argsType, TriggerPlanScope scope) =>
            argsType != null && scope == TriggerPlanScope.Global
                ? ResolveGlobalSubscription(eventName, argsType).PayloadType : argsType;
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
