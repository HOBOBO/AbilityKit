#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Ability.Battle.SkillLibrary;

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 已验证的战斗内容。可重复创建独立世界；运行状态和宿主的目标筛选不保存在定义中。
    /// </summary>
    public sealed class BattleWorldDefinition
    {
        private readonly SkillLibrary<int, ProjectileSkill> _projectileSkills = new SkillLibrary<int, ProjectileSkill>();
        private readonly SkillLibrary<int, DirectHitSkill> _directHitSkills = new SkillLibrary<int, DirectHitSkill>();
        private readonly SkillLibrary<int, DirectHealSkill> _directHealSkills = new SkillLibrary<int, DirectHealSkill>();
        private readonly Dictionary<int, BattleActorDefinition> _actorDefinitions = new Dictionary<int, BattleActorDefinition>();

        /// <summary>
        /// 创建仅包含弹体和直击技能目录的战斗定义。
        /// </summary>
        public BattleWorldDefinition(int ticksPerSecond, IEnumerable<ProjectileSkill>? projectileSkills,
            IEnumerable<DirectHitSkill>? directHitSkills, BattleEffectCatalog? effects)
            : this(ticksPerSecond, projectileSkills, directHitSkills, effects, null)
        {
        }

        /// <summary>
        /// 创建包含弹体、直击和治疗技能目录的战斗定义。
        /// </summary>
        public BattleWorldDefinition(int ticksPerSecond, IEnumerable<ProjectileSkill>? projectileSkills,
            IEnumerable<DirectHitSkill>? directHitSkills, BattleEffectCatalog? effects,
            IEnumerable<DirectHealSkill>? directHealSkills)
            : this(ticksPerSecond, projectileSkills, directHitSkills, effects, directHealSkills, null)
        {
        }

        /// <summary>
        /// 复制技能和单位目录，在建局前校验主键、区域引用和单位所装备的技能引用。省略的目录视为空目录。
        /// </summary>
        public BattleWorldDefinition(int ticksPerSecond, IEnumerable<ProjectileSkill>? projectileSkills = null,
            IEnumerable<DirectHitSkill>? directHitSkills = null, BattleEffectCatalog? effects = null,
            IEnumerable<DirectHealSkill>? directHealSkills = null, IEnumerable<BattleActorDefinition>? actorDefinitions = null)
        {
            if (ticksPerSecond <= 0) throw new ArgumentOutOfRangeException(nameof(ticksPerSecond));
            TicksPerSecond = ticksPerSecond;
            Effects = effects;

            if (projectileSkills != null)
            {
                foreach (var skill in projectileSkills)
                {
                    if (skill.Id == 0 || !_projectileSkills.Add(skill.Id, skill))
                        throw new ArgumentException($"Invalid or duplicate skill id: {skill.Id}.", nameof(projectileSkills));
                    if (skill.OnHitAreaId != 0 && (effects == null || !effects.Contains(skill.OnHitAreaId)))
                        throw new ArgumentException($"Skill {skill.Id} references an unknown area: {skill.OnHitAreaId}.", nameof(projectileSkills));
                }
            }

            if (directHitSkills != null)
            {
                foreach (var skill in directHitSkills)
                    if (skill.Id == 0 || _projectileSkills.ContainsKey(skill.Id) || !_directHitSkills.Add(skill.Id, skill))
                        throw new ArgumentException($"Invalid or duplicate skill id: {skill.Id}.", nameof(directHitSkills));
            }

            if (directHealSkills != null)
            {
                foreach (var skill in directHealSkills)
                    if (skill.Id == 0 || ContainsSkill(skill.Id) || !_directHealSkills.Add(skill.Id, skill))
                        throw new ArgumentException($"Invalid or duplicate skill id: {skill.Id}.", nameof(directHealSkills));
            }

            if (actorDefinitions != null)
            {
                foreach (var actor in actorDefinitions)
                {
                    if (actor == null)
                        throw new ArgumentException("Actor definitions cannot contain null.", nameof(actorDefinitions));
                    if (!_actorDefinitions.TryAdd(actor.Id, actor))
                        throw new ArgumentException($"Duplicate actor definition id: {actor.Id}.", nameof(actorDefinitions));
                    foreach (var skillId in actor.SkillIds)
                        if (!ContainsSkill(skillId))
                            throw new ArgumentException($"Actor definition {actor.Id} references an unknown skill: {skillId}.", nameof(actorDefinitions));
                }
            }
        }

        /// <summary>
        /// 每秒逻辑步数；宿主自行调度实际时间。
        /// </summary>
        public int TicksPerSecond { get; }

        /// <summary>
        /// 创建从第零步开始的世界；调用方负责驱动、独占调用和释放。
        /// </summary>
        public BattleWorld CreateWorld(IBattleTargetFilter? targetFilter = null) => new BattleWorld(this, targetFilter, true);

        internal BattleEffectCatalog? Effects { get; }

        internal bool TryGetActorDefinition(int id, out BattleActorDefinition actor) =>
            _actorDefinitions.TryGetValue(id, out actor!);

        internal bool ContainsSkill(int id) =>
            _projectileSkills.ContainsKey(id) || _directHitSkills.ContainsKey(id) || _directHealSkills.ContainsKey(id);

        internal bool TryGetProjectileSkill(int id, out ProjectileSkill skill) => _projectileSkills.TryGet(id, out skill);

        internal bool TryGetDirectHitSkill(int id, out DirectHitSkill skill) => _directHitSkills.TryGet(id, out skill);

        internal bool TryGetDirectHealSkill(int id, out DirectHealSkill skill) => _directHealSkills.TryGet(id, out skill);
    }
}
