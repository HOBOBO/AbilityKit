#nullable enable
using System;

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 直线、首个接触即消失的投射物技能定义。一个世界内定义不可热换。
    /// </summary>
    public readonly struct ProjectileSkill
    {
        /// <summary>
        /// 定义技能主键、每秒速度、寿命步数、冷却步数和固定伤害。
        /// </summary>
        public ProjectileSkill(int id, float speed, int lifetimeTicks, int cooldownTicks, int damage)
            : this(id, speed, lifetimeTicks, cooldownTicks, damage, 0)
        {
        }

        /// <summary>
        /// 定义可在提交伤害后生成区域的投射物；零表示不派生区域。
        /// </summary>
        public ProjectileSkill(int id, float speed, int lifetimeTicks, int cooldownTicks, int damage, int onHitAreaId)
            : this(id, speed, lifetimeTicks, cooldownTicks, damage, onHitAreaId, 0)
        {
        }

        /// <summary>
        /// 定义弹体伤害、可选派生区域和施法受理时一次性扣除的资源。
        /// </summary>
        public ProjectileSkill(int id, float speed, int lifetimeTicks, int cooldownTicks, int damage, int onHitAreaId, int resourceCost)
        {
            if (id <= 0 || !(speed > 0) || float.IsInfinity(speed) || lifetimeTicks <= 0 || cooldownTicks < 0 || damage <= 0)
                throw new ArgumentException("Expected positive skill id, finite speed, lifetime and damage, and nonnegative cooldown.");
            if (onHitAreaId < 0) throw new ArgumentOutOfRangeException(nameof(onHitAreaId));
            if (resourceCost < 0) throw new ArgumentOutOfRangeException(nameof(resourceCost));

            (Id, Speed, LifetimeTicks, CooldownTicks, Damage) = (id, speed, lifetimeTicks, cooldownTicks, damage);
            OnHitAreaId = onHitAreaId;
            ResourceCost = resourceCost;
        }

        /// <summary>
        /// 内容主键，必须大于零。
        /// </summary>
        public int Id { get; }

        /// <summary>
        /// 投射物每秒前进的世界单位数。
        /// </summary>
        public float Speed { get; }

        /// <summary>
        /// 投射物最多参与多少次固定步探测。
        /// </summary>
        public int LifetimeTicks { get; }

        /// <summary>
        /// 每个角色独立记录的技能冷却步数；零表示不限制频率。
        /// </summary>
        public int CooldownTicks { get; }

        /// <summary>
        /// 单次命中的基础伤害；提交时扣减目标的有效护甲，再以剩余生命为上限。
        /// </summary>
        public int Damage { get; }

        /// <summary>
        /// 提交正伤害后在接触点生成的区域定义主键。
        /// </summary>
        public int OnHitAreaId { get; }

        /// <summary>
        /// 受理一次施法消耗的资源；零表示免费。
        /// </summary>
        public int ResourceCost { get; }
    }

    /// <summary>
    /// 指定单个角色、无需投射物的直击技能定义。一个世界内定义不可热换。
    /// </summary>
    public readonly struct DirectHitSkill
    {
        /// <summary>
        /// 定义技能主键、中心距上限、冷却步数和基础伤害。
        /// </summary>
        public DirectHitSkill(int id, float range, int cooldownTicks, int damage)
            : this(id, range, cooldownTicks, damage, 0)
        {
        }

        /// <summary>
        /// 定义直击及施法受理时一次性扣除的资源。
        /// </summary>
        public DirectHitSkill(int id, float range, int cooldownTicks, int damage, int resourceCost)
        {
            if (id <= 0 || !(range > 0) || float.IsInfinity(range) || cooldownTicks < 0 || damage <= 0)
                throw new ArgumentException("Expected positive skill id, finite range and damage, and nonnegative cooldown.");

            if (resourceCost < 0) throw new ArgumentOutOfRangeException(nameof(resourceCost));
            (Id, Range, CooldownTicks, Damage, ResourceCost) = (id, range, cooldownTicks, damage, resourceCost);
        }

        /// <summary>
        /// 内容主键，必须大于零且不能与弹体技能重复。
        /// </summary>
        public int Id { get; }

        /// <summary>
        /// 受理时允许的最大中心距，包含等于上限的目标；不计入目标半径。
        /// </summary>
        public float Range { get; }

        /// <summary>
        /// 每个角色独立记录的技能冷却步数；零表示不限制频率。
        /// </summary>
        public int CooldownTicks { get; }

        /// <summary>
        /// 单次直击的基础伤害；提交时扣减目标的有效护甲，再以剩余生命为上限。
        /// </summary>
        public int Damage { get; }

        /// <summary>
        /// 受理一次施法消耗的资源；零表示免费。
        /// </summary>
        public int ResourceCost { get; }
    }

    /// <summary>
    /// 施法请求的同步准入结果；只有接受项会排入战斗并记录冷却。
    /// </summary>
    public enum CastResult
    {
        /// <summary>
        /// 已接受，下一次固定步开始推进弹体或尝试结算直击、治疗。
        /// </summary>
        Accepted,
        /// <summary>
        /// 施法者不存在或已经死亡。
        /// </summary>
        CasterUnavailable,
        /// <summary>
        /// 该技能未装备在施法者身上，或与使用的施法入口不匹配。
        /// </summary>
        SkillUnavailable,
        /// <summary>
        /// 该技能未到冷却结束步。
        /// </summary>
        CoolingDown,
        /// <summary>
        /// 瞄准点不是有限坐标，或与施法起点重合。
        /// </summary>
        InvalidAim,
        /// <summary>
        /// 指定目标不存在、已死亡，或不符合该技能的目标规则。
        /// </summary>
        InvalidTarget,
        /// <summary>
        /// 指定目标中心超过技能距离上限。
        /// </summary>
        TargetOutOfRange,
        /// <summary>
        /// 当前资源余额不足；本次请求未排入战斗，也不改变冷却。
        /// </summary>
        InsufficientResource
    }
}
