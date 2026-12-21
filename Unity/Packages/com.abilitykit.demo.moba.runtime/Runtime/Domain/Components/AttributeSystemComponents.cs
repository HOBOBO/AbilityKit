using System.Collections.Generic;
using AbilityKit.Attributes.Core;
using AbilityKit.Deterministic;
using AbilityKit.Demo.Moba.Services.Triggering.PlanActions;
using Entitas;
using Entitas.CodeGeneration.Attributes;

namespace AbilityKit.Demo.Moba.Components
{
    [Actor]
    [EntitasBlob]
    public sealed class AttributeGroupComponent : IComponent
    {
        public AttributeGroup Group;
        public AttributeContext Ctx;
    }

    public enum ResourceType
    {
        [MobaPlanActionOption("无")]
        None = 0,
        [MobaPlanActionOption("生命值")]
        Hp,
        [MobaPlanActionOption("法力")]
        Mana,
        [MobaPlanActionOption("怒气")]
        Rage,
        [MobaPlanActionOption("能量")]
        Energy,
        [MobaPlanActionOption("弹药")]
        Ammo,
        [MobaPlanActionOption("连击点")]
        ComboPoint,
    }

    /// <summary>
    /// 资源当前值以 Q32.32 定点存储（raw long），帧回滚与状态哈希按 raw 值对账。
    /// float 只允许在表现/IO 边界经 <see cref="MobaResourceFixedConvert"/> 换算出现。
    /// </summary>
    public sealed class ResourceState
    {
        public Fixed64 Current;
        public Fixed64 LastMax;
        public AttributeId MaxAttribute;
    }

    public sealed class ResourceContainer
    {
        public Dictionary<ResourceType, ResourceState> Map;
    }

    [Actor]
    [EntitasBlob]
    public sealed class ResourceContainerComponent : IComponent
    {
        public ResourceContainer Value;
        public bool Initialized;
    }
}
