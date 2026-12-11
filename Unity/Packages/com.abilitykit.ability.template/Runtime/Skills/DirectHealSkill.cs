using System;

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 对自己或单个友方角色施加治疗，不穿过弹体流程。
    /// </summary>
    public readonly struct DirectHealSkill
    {
        /// <summary>
        /// 定义技能主键、中心距上限、冷却、治疗量和可选的资源消耗。
        /// </summary>
        public DirectHealSkill(int id, float range, int cooldownTicks, int healing, int resourceCost = 0)
        {
            if (id <= 0 || !(range > 0) || float.IsInfinity(range) || cooldownTicks < 0 || healing <= 0)
                throw new ArgumentException("Expected positive skill id, finite range and healing, and nonnegative cooldown.");
            if (resourceCost < 0) throw new ArgumentOutOfRangeException(nameof(resourceCost));
            (Id, Range, CooldownTicks, Healing, ResourceCost) = (id, range, cooldownTicks, healing, resourceCost);
        }

        /// <summary>
        /// 内容主键，必须大于零且不能与其他技能重复。
        /// </summary>
        public int Id { get; }

        /// <summary>
        /// 受理时允许的最大中心距，包含边界，不计入碰撞半径。
        /// </summary>
        public float Range { get; }

        /// <summary>
        /// 每个角色独立记录的技能冷却步数；零表示不限制频率。
        /// </summary>
        public int CooldownTicks { get; }

        /// <summary>
        /// 治疗量上限；实际治疗不超过缺失生命。
        /// </summary>
        public int Healing { get; }

        /// <summary>
        /// 受理一次施法消耗的资源；零表示免费。
        /// </summary>
        public int ResourceCost { get; }
    }
}
