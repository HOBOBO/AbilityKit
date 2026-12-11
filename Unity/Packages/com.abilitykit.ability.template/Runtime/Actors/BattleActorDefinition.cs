#nullable enable
using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 可在多个对局和阵营中复用的单位初始配置，不包含实例位置、阵营或运行状态。
    /// </summary>
    public sealed class BattleActorDefinition
    {
        /// <summary>
        /// 创建单位定义并复制技能列表。主键和半径必须为正，半径必须有限，技能不能重复；
        /// 未提供技能时为空列表。技能引用由战斗定义在建局前校验。
        /// </summary>
        public BattleActorDefinition(int id, float radius, BattleActorVitals vitals, IEnumerable<int>? skillIds = null)
        {
            if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
            if (!(radius > 0) || float.IsInfinity(radius)) throw new ArgumentOutOfRangeException(nameof(radius));
            if (vitals.MaxHealth == 0)
                throw new ArgumentException("Vitals must be constructed with a positive maximum health.", nameof(vitals));

            Id = id;
            Radius = radius;
            Vitals = vitals;
            var skills = new List<int>();
            if (skillIds != null)
            {
                var seen = new HashSet<int>();
                foreach (var skillId in skillIds)
                {
                    if (skillId == 0 || !seen.Add(skillId))
                        throw new ArgumentException($"Actor definition {id} has an invalid or duplicate skill id: {skillId}.", nameof(skillIds));
                    skills.Add(skillId);
                }
            }
            SkillIds = skills.AsReadOnly();
        }

        /// <summary>
        /// 战斗定义内唯一的单位配置主键，与生成后的角色 ID 无关。
        /// </summary>
        public int Id { get; }

        /// <summary>
        /// 以世界距离为单位的碰撞半径。
        /// </summary>
        public float Radius { get; }

        /// <summary>
        /// 每次生成时使用的初始数值，不随生成后的战斗结算变化。
        /// </summary>
        public BattleActorVitals Vitals { get; }

        /// <summary>
        /// 按配置顺序保存的只读初始技能列表，不包含实例冷却。
        /// </summary>
        public IReadOnlyList<int> SkillIds { get; }
    }
}
