using System;

namespace AbilityKit.Modifiers
{
    /*
     * 修改器键
     */

    /// <summary>
    /// 修改器键。
    /// 用于标识修改器的作用目标（属性、技能参数、状态等）。
    ///
    /// 32 位压缩存储：
    /// [Reserved:8][Custom:8][SubCategory:8][Category:8]
    ///
    /// 使用示例：
    /// ```csharp
    /// // 预定义键
    /// ModifierKey.AttackPower
    /// ModifierKey.MaxHealth
    ///
    /// // 自定义键
    /// var key = ModifierKey.Create(categoryId: 10, subCategoryId: 2, customId: 0);
    ///
    /// // 业务层扩展分类
    /// ModifierKey.Categories.Projectile = 30;
    /// ```
    /// </summary>
    public struct ModifierKey : IEquatable<ModifierKey>
    {
        /// <summary>
        /// 压缩后的键值
        /// </summary>
        public uint Packed;

        /// <summary>
        /// 创建自定义键
        /// </summary>
        /// <param name="categoryId">分类 ID (0-255)</param>
        /// <param name="subCategoryId">子分类 ID (0-255)</param>
        /// <param name="customId">自定义 ID (0-255)</param>
        public static ModifierKey Create(byte categoryId = 0, byte subCategoryId = 0, byte customId = 0)
        {
            return new ModifierKey
            {
                Packed = (uint)((categoryId << 16) | (subCategoryId << 8) | customId)
            };
        }

        /// <summary>
        /// 从压缩值创建
        /// </summary>
        public static ModifierKey FromPacked(uint packed) => new ModifierKey { Packed = packed };

        /// <summary>
        /// 无效键
        /// </summary>
        public static ModifierKey None => default;

        /// <summary>
        /// 是否为有效键
        /// </summary>
        public bool IsValid => Packed != 0;

        /// <summary>
        /// 是否为空键
        /// </summary>
        public bool IsEmpty => Packed == 0;

        #region 预定义键

        /*
         * 属性相关
         */
        /// <summary>
        /// 返回攻击力对应的预定义属性键。
        /// </summary>
        public static ModifierKey AttackPower => Create(1, 0);
        /// <summary>
        /// 返回最大生命值对应的预定义属性键。
        /// </summary>
        public static ModifierKey MaxHealth => Create(1, 1);
        /// <summary>
        /// 返回移动速度对应的预定义属性键。
        /// </summary>
        public static ModifierKey MoveSpeed => Create(1, 2);
        /// <summary>
        /// 返回防御力对应的预定义属性键。
        /// </summary>
        public static ModifierKey Defense => Create(1, 3);

        /*
         * 护盾相关
         */
        /// <summary>
        /// 返回护盾容量上限对应的预定义键。
        /// </summary>
        public static ModifierKey ShieldMax => Create(2, 0);
        /// <summary>
        /// 返回护盾恢复对应的预定义键。
        /// </summary>
        public static ModifierKey ShieldRegen => Create(2, 1);

        /*
         * 伤害相关
         */
        /// <summary>
        /// 返回伤害加成对应的预定义键。
        /// </summary>
        public static ModifierKey DamageBonus => Create(3, 0);
        /// <summary>
        /// 返回暴击率对应的预定义键。
        /// </summary>
        public static ModifierKey CriticalRate => Create(3, 1);
        /// <summary>
        /// 返回暴击伤害对应的预定义键。
        /// </summary>
        public static ModifierKey CriticalDamage => Create(3, 2);

        /*
         * 状态相关
         */
        /// <summary>
        /// 返回无敌状态对应的预定义键。
        /// </summary>
        public static ModifierKey StateInvincible => Create(100, 0);
        /// <summary>
        /// 返回沉默状态对应的预定义键。
        /// </summary>
        public static ModifierKey StateSilence => Create(100, 1);
        /// <summary>
        /// 返回免疫状态对应的预定义键。
        /// </summary>
        public static ModifierKey StateImmune => Create(100, 2);

        #endregion

        #region 分类访问器

        /// <summary>
        /// 从打包值的第 16 至 23 位提取大类编号。
        /// </summary>
        public byte Category => (byte)(Packed >> 16);
        /// <summary>
        /// 从打包值的第 8 至 15 位提取子类编号。
        /// </summary>
        public byte SubCategory => (byte)(Packed >> 8);
        /// <summary>
        /// 从打包值的低八位提取自定义编号。
        /// </summary>
        public byte CustomId => (byte)Packed;

        #endregion

        #region 分类扩展

        /// <summary>
        /// 分类扩展点
        /// </summary>
        public static class Categories
        {
            /// <summary>
            /// 属性键所用的大类编号。
            /// </summary>
            public const byte Attribute = 1;
            /// <summary>
            /// 护盾键所用的大类编号。
            /// </summary>
            public const byte Shield = 2;
            /// <summary>
            /// 伤害键所用的大类编号。
            /// </summary>
            public const byte Damage = 3;
            /// <summary>
            /// 状态键所用的大类编号。
            /// </summary>
            public const byte State = 100;
            /// <summary>
            /// 投射物键所用的大类编号。
            /// </summary>
            public const byte Projectile = 30;
            /// <summary>
            /// 范围效果键所用的大类编号。
            /// </summary>
            public const byte AOE = 31;
            /// <summary>
            /// 技能键所用的大类编号。
            /// </summary>
            public const byte Skill = 40;
            /// <summary>
            /// 自定义键所用的大类编号。
            /// </summary>
            public const byte Custom = 200;
        }

        #endregion

        #region IEquatable

        /// <summary>
        /// 以完整打包值判断两个键是否相等。
        /// </summary>
        public bool Equals(ModifierKey other) => Packed == other.Packed;
        /// <summary>
        /// 仅当对象也是修饰键且打包值相等时返回真。
        /// </summary>
        public override bool Equals(object obj) => obj is ModifierKey other && Equals(other);
        /// <summary>
        /// 使用打包值作为哈希值。
        /// </summary>
        public override int GetHashCode() => (int)Packed;
        /// <summary>
        /// 当且仅当两个键的打包值相同时返回真。
        /// </summary>
        public static bool operator ==(ModifierKey a, ModifierKey b) => a.Packed == b.Packed;
        /// <summary>
        /// 当且仅当两个键的打包值不同时返回真。
        /// </summary>
        public static bool operator !=(ModifierKey a, ModifierKey b) => a.Packed != b.Packed;
        /// <summary>
        /// 按大类、子类和自定义编号输出诊断文本。
        /// </summary>
        public override string ToString() => $"ModifierKey({Category}.{SubCategory}.{CustomId})";

        #endregion
    }
}
