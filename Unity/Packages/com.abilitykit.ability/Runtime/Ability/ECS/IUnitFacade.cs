using AbilityKit.Attributes.Core;
using AbilityKit.Ability.Share.ECS;
using GameplayTagContainer = AbilityKit.GameplayTags.GameplayTagContainer;

namespace AbilityKit.ECS
{
    using EffectContainer = AbilityKit.Ability.Share.Effect.EffectContainer;

    /// <summary>
    /// 向技能系统暴露单位的标识、标签、属性和效果，不要求调用方依赖具体 ECS 实现。
    /// </summary>
    public interface IUnitFacade
    {
        /// <summary>
        /// 门面所代表的单位标识，用于在所属世界中定位该单位。
        /// </summary>
        EcsEntityId Id { get; }

        /// <summary>
        /// 门面提供给技能系统读取和匹配的标签容器；不保证与世界标签服务共用同一容器。
        /// </summary>
        GameplayTagContainer Tags { get; }

        /// <summary>
        /// 技能系统读取单位属性及执行属性效果时使用的上下文。
        /// </summary>
        AttributeContext Attributes { get; }

        /// <summary>
        /// 管理附着于该单位的效果实例所使用的容器。
        /// </summary>
        EffectContainer Effects { get; }
    }
}
