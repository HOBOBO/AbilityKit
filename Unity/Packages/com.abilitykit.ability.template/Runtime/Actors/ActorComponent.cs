using Svelto.ECS;

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 角色的权威位置、碰撞半径和生命值；只在世界内部读写。
    /// </summary>
    internal struct ActorComponent : IEntityComponent
    {
        public uint Id;
        public int Team;
        public float X, Y, Radius;
        public int Health, MaxHealth;

        internal BattleActorState Read() => new BattleActorState(Id, Team, new BattlePoint(X, Y), Health, MaxHealth);
    }

    /// <summary>
    /// 定义角色组件布局和所在的世界内实体组。
    /// </summary>
    internal sealed class ActorDescriptor : GenericEntityDescriptor<ActorComponent>
    {
        internal static readonly ExclusiveGroup Group = new ExclusiveGroup();
    }
}
