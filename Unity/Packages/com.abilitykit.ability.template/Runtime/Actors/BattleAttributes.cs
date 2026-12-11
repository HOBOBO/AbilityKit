#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Attributes.Core;
using AbilityKit.Modifiers;

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 角色的稀疏属性存储。注册表为模板独占，属性实例不跨世界共享。
    /// </summary>
    internal sealed class BattleAttributes
    {
        private static readonly AttributeRegistry Registry = AttributeRegistry.CreateIsolated();
        private static readonly AttributeId Armor = Registry.Register(new AttributeDef("Armor"));
        private readonly Dictionary<uint, AttributeContext> _actors = new Dictionary<uint, AttributeContext>();

        static BattleAttributes() => Registry.Freeze();

        internal void Initialize(uint actor, int armor)
        {
            if (armor != 0) GetOrCreate(actor).SetBase(Armor, armor);
        }

        internal float GetArmor(uint actor) => _actors.TryGetValue(actor, out var context)
            ? Math.Max(0f, context.GetValue(Armor))
            : 0f;

        internal int AddArmorModifier(uint actor, int delta) =>
            delta == 0 ? 0 : GetOrCreate(actor).AddModifier(Armor, ModifierOp.Add, delta);

        internal void RemoveArmorModifier(uint actor, int handle)
        {
            if (handle != 0) _actors[actor].RemoveModifier(Armor, handle);
        }

        internal void RemoveActor(uint actor) => _actors.Remove(actor);

        internal void Clear() => _actors.Clear();

        private AttributeContext GetOrCreate(uint actor)
        {
            if (_actors.TryGetValue(actor, out var context)) return context;
            context = new AttributeContext { Registry = Registry };
            _actors.Add(actor, context);
            return context;
        }
    }
}
