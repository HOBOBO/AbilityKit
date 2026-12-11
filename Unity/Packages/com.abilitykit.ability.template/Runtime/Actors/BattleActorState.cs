#nullable enable
namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 角色在当前世界中的只读状态副本；死亡角色保留到宿主明确移除。
    /// </summary>
    public readonly struct BattleActorState
    {
        internal BattleActorState(uint id, int team, BattlePoint position, int health, int maxHealth) =>
            (Id, Team, Position, Health, MaxHealth) = (id, team, position, health, maxHealth);

        /// <summary>
        /// 世界内身份，不可跨世界使用。
        /// </summary>
        public uint Id { get; }

        /// <summary>
        /// 阵营；默认只允许不同阵营之间命中。
        /// </summary>
        public int Team { get; }

        /// <summary>
        /// 逻辑平面中的位置。
        /// </summary>
        public BattlePoint Position { get; }

        /// <summary>
        /// 当前生命值；零表示死亡。
        /// </summary>
        public int Health { get; }

        /// <summary>
        /// 角色的生命上限，死亡时仍可读取。
        /// </summary>
        public int MaxHealth { get; }
    }
}
