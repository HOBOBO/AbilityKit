using System;

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 创建单位时可复用的数值配置；不保存本场战斗状态。
    /// </summary>
    public readonly struct BattleActorVitals
    {
        /// <summary>
        /// 创建存活单位的初始值；初始生命必须在一到最大生命之间，其余数值不得为负。
        /// </summary>
        public BattleActorVitals(int maxHealth, int initialHealth, int castResource = 0, int armor = 0)
            : this(maxHealth, initialHealth, castResource, armor, 0)
        {
        }

        /// <summary>
        /// 创建带基础移动速度的单位配置。速度为有限非负值，单位为世界距离每秒；零表示不可移动。
        /// </summary>
        public BattleActorVitals(int maxHealth, int initialHealth, int castResource, int armor, float moveSpeed)
        {
            if (maxHealth <= 0) throw new ArgumentOutOfRangeException(nameof(maxHealth));
            if (initialHealth <= 0 || initialHealth > maxHealth) throw new ArgumentOutOfRangeException(nameof(initialHealth));
            if (castResource < 0) throw new ArgumentOutOfRangeException(nameof(castResource));
            if (armor < 0) throw new ArgumentOutOfRangeException(nameof(armor));
            if (!(moveSpeed >= 0) || float.IsInfinity(moveSpeed)) throw new ArgumentOutOfRangeException(nameof(moveSpeed));
            (MaxHealth, InitialHealth, CastResource, Armor, MoveSpeed) = (maxHealth, initialHealth, castResource, armor, moveSpeed);
        }

        /// <summary>
        /// 治疗可恢复到的生命上限。
        /// </summary>
        public int MaxHealth { get; }

        /// <summary>
        /// 创建单位时的当前生命值。
        /// </summary>
        public int InitialHealth { get; }

        /// <summary>
        /// 该单位的初始施法资源余额。
        /// </summary>
        public int CastResource { get; }

        /// <summary>
        /// 未受 Buff 修正的基础护甲。
        /// </summary>
        public int Armor { get; }

        /// <summary>
        /// 每秒可移动的世界距离。未设置时为零。
        /// </summary>
        public float MoveSpeed { get; }
    }
}
