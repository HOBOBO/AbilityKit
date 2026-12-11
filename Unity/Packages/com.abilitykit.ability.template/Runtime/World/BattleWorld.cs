#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.World.Svelto;
using Svelto.ECS;

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 单线程逻辑战斗世界，独占角色与投射物状态。宿主驱动固定步并负责释放。
    /// </summary>
    public sealed class BattleWorld : IDisposable
    {
        private static ExclusiveGroup Actors => ActorDescriptor.Group;

        private readonly BattleWorldDefinition _definition;
        private readonly SveltoWorldContext _world;
        private readonly BattleCasting _casting;
        private readonly BattleMovement _movement;
        private readonly BattleProjectiles _projectiles;
        private readonly BattleDamage _damage;
        private readonly BattleHealing _healing;
        private readonly BattleCastResources _resources = new BattleCastResources();
        private readonly BattleAttributes _attributes = new BattleAttributes();
        private readonly IBattleTargetFilter? _targetFilter;
        private readonly BattleEffects? _effects;
        private readonly ActorSpatialIndex? _actorIndex;
        private uint _actorId;
        private long _tick;
        private bool _stepping, _faulted, _disposed;

        /// <summary>
        /// 创建独立世界并复制技能定义。重复或无效技能在创建阶段拒绝。
        /// </summary>
        public BattleWorld(int ticksPerSecond, IEnumerable<ProjectileSkill> skills, IBattleTargetFilter? targetFilter = null)
            : this(ticksPerSecond, skills, targetFilter, null)
        {
        }

        /// <summary>
        /// 创建独立世界并校验技能对区域的引用。目录可共享，区域和 Buff 状态按世界隔离。
        /// </summary>
        public BattleWorld(int ticksPerSecond, IEnumerable<ProjectileSkill> skills, IBattleTargetFilter? targetFilter,
            BattleEffectCatalog? effects)
            : this(ticksPerSecond, skills, targetFilter, effects, true)
        {
        }

        internal BattleWorld(int ticksPerSecond, IEnumerable<ProjectileSkill> skills, IBattleTargetFilter? targetFilter,
            BattleEffectCatalog? effects, bool useSpatialIndex)
            : this(DefineLegacyWorld(ticksPerSecond, skills, effects, null), targetFilter, useSpatialIndex)
        {
        }

        /// <summary>
        /// 创建支持弹体和直击的独立世界；两种技能定义共享主键空间。重复创建时可复用配置定义。
        /// </summary>
        public BattleWorld(int ticksPerSecond, IEnumerable<ProjectileSkill> skills, IBattleTargetFilter? targetFilter,
            BattleEffectCatalog? effects, IEnumerable<DirectHitSkill> directHitSkills)
            : this(DefineLegacyWorld(ticksPerSecond, skills, effects,
                directHitSkills ?? throw new ArgumentNullException(nameof(directHitSkills))), targetFilter, true)
        {
        }

        internal BattleWorld(BattleWorldDefinition definition, IBattleTargetFilter? targetFilter, bool useSpatialIndex)
        {
            _definition = definition;
            _targetFilter = targetFilter;
            if (useSpatialIndex) _actorIndex = new ActorSpatialIndex();
            if (definition.Effects != null) _effects = new BattleEffects(definition.Effects, _attributes);
            _world = new SveltoWorldContext();
            _movement = new BattleMovement(_world.EntitiesDB, definition.TicksPerSecond);
            _projectiles = new BattleProjectiles(_world, definition.TicksPerSecond, _actorIndex, targetFilter, _effects);
            _healing = new BattleHealing(_world.EntitiesDB);
            _casting = new BattleCasting(definition, _world.EntitiesDB, targetFilter, _projectiles, _resources, _healing);
            _damage = new BattleDamage(_attributes, ClearActorCombatState);
        }

        private static BattleWorldDefinition DefineLegacyWorld(int ticksPerSecond, IEnumerable<ProjectileSkill> skills,
            BattleEffectCatalog? effects, IEnumerable<DirectHitSkill>? directHitSkills)
        {
            if (ticksPerSecond <= 0) throw new ArgumentOutOfRangeException(nameof(ticksPerSecond));
            if (skills == null) throw new ArgumentNullException(nameof(skills));
            return new BattleWorldDefinition(ticksPerSecond, skills, directHitSkills, effects);
        }

        /// <summary>
        /// 世界已完成的固定步数，从零开始。
        /// </summary>
        public long Tick { get { EnsureIdle(); return _tick; } }

        /// <summary>
        /// 包括已接收但尚未进入首步的在途投射物数量。
        /// </summary>
        public int ProjectileCount { get { EnsureIdle(); return _projectiles.Count; } }

        /// <summary>
        /// 最近完成步可读取的命中结果数。
        /// </summary>
        public int HitCount { get { EnsureIdle(); return _damage.Count; } }

        /// <summary>
        /// 最近完成步实际提交的治疗结果数。
        /// </summary>
        public int HealCount { get { EnsureIdle(); return _healing.Count; } }

        /// <summary>
        /// 最近完成步结束时的存活区域数。
        /// </summary>
        public int AreaCount { get { EnsureIdle(); return _effects?.AreaCount ?? 0; } }

        /// <summary>
        /// 读取特定目标、标记和来源的 Buff 到期步号；不存在时返回失败与零。
        /// </summary>
        public bool TryGetBuff(uint targetId, int buffId, uint sourceId, out long expiresAtTick)
        {
            EnsureIdle();
            expiresAtTick = 0;
            return _effects != null && _effects.TryGetBuff(targetId, buffId, sourceId, out expiresAtTick);
        }

        /// <summary>
        /// 读取最近完成步指定序号的命中副本：先弹体（发射顺序），再直击（受理顺序）。
        /// </summary>
        public BattleHit GetHit(int index)
        {
            EnsureIdle();
            return _damage.GetHit(index);
        }

        /// <summary>
        /// 读取最近完成步指定序号的治疗结果，按受理顺序排列。
        /// </summary>
        public BattleHeal GetHeal(int index)
        {
            EnsureIdle();
            return _healing.GetHeal(index);
        }

        /// <summary>
        /// 按当前世界的单位定义生成独立实例，由宿主提供阵营和出生位置。
        /// 未知定义或非法位置会拒绝生成，不分配角色 ID。
        /// </summary>
        public uint SpawnActor(int actorDefinitionId, int team, BattlePoint position)
        {
            EnsureIdle();
            if (!_definition.TryGetActorDefinition(actorDefinitionId, out var actor))
                throw new ArgumentException($"Unknown actor definition id: {actorDefinitionId}.", nameof(actorDefinitionId));
            return SpawnActorCore(team, position, actor.Radius, actor.Vitals.InitialHealth, actor.Vitals.MaxHealth,
                actor.Vitals.CastResource, actor.SkillIds, actor.Vitals.Armor, actor.Vitals.MoveSpeed);
        }

        /// <summary>
        /// 创建角色并复制装备技能列表；未定义或重复的技能会拒绝整次创建。
        /// </summary>
        public uint SpawnActor(int team, BattlePoint position, float radius, int health, IReadOnlyList<int> skillIds)
            => SpawnActor(team, position, radius, health, skillIds, 0);

        /// <summary>
        /// 创建具备非负基础护甲的角色。生命与位置由世界持有，护甲由属性模块求值。
        /// </summary>
        public uint SpawnActor(int team, BattlePoint position, float radius, int health, IReadOnlyList<int> skillIds, int armor)
            => SpawnActorCore(team, position, radius, health, health, 0, skillIds, armor, 0);

        /// <summary>
        /// 使用初始数值（含施法资源、基础护甲和移动速度）创建角色，并复制装备技能列表。
        /// </summary>
        public uint SpawnActor(int team, BattlePoint position, float radius, BattleActorVitals vitals, IReadOnlyList<int> skillIds)
        {
            EnsureIdle();
            if (vitals.MaxHealth == 0) throw new ArgumentException("Vitals must be constructed with a positive maximum health.", nameof(vitals));
            return SpawnActorCore(team, position, radius, vitals.InitialHealth, vitals.MaxHealth, vitals.CastResource,
                skillIds, vitals.Armor, vitals.MoveSpeed);
        }

        private uint SpawnActorCore(int team, BattlePoint position, float radius, int health, int maxHealth, int resource,
            IReadOnlyList<int> skillIds, int armor, float moveSpeed)
        {
            EnsureIdle();
            if (!position.IsFinite) throw new ArgumentException("Non-finite position.", nameof(position));
            if (!(radius > 0) || float.IsInfinity(radius)) throw new ArgumentOutOfRangeException(nameof(radius));
            if (health <= 0) throw new ArgumentOutOfRangeException(nameof(health));
            if (armor < 0) throw new ArgumentOutOfRangeException(nameof(armor));
            if (skillIds == null) throw new ArgumentNullException(nameof(skillIds));

            var cooldowns = _casting.PrepareLoadout(skillIds);

            var id = checked(++_actorId);
            var initializer = _world.EntityFactory.BuildEntity<ActorDescriptor>(id, Actors);
            initializer.Init(new ActorComponent
            {
                Id = id, Team = team, X = position.X, Y = position.Y, Radius = radius, Health = health, MaxHealth = maxHealth
            });
            _world.SubmitEntities();
            _actorIndex?.Invalidate();
            _attributes.Initialize(id, armor);
            _resources.Initialize(id, resource);
            _casting.Equip(id, cooldowns);
            _movement.Register(id, moveSpeed);
            return id;
        }

        /// <summary>
        /// 移除角色及其战斗状态；已受理的弹体、直击和治疗不因来源移除而取消。
        /// </summary>
        public bool RemoveActor(uint id)
        {
            EnsureIdle();
            if (!_world.EntitiesDB.Exists<ActorComponent>(id, Actors)) return false;
            _world.EntityFunctions.RemoveEntity<ActorDescriptor>(id, Actors);
            _world.SubmitEntities();
            _actorIndex?.Invalidate();
            ClearActorCombatState(id);
            return true;
        }

        /// <summary>
        /// 设置角色直线移动的目的地，下一固定步开始生效。拒绝时保留原指令。
        /// </summary>
        public BattleMoveResult TryMoveActor(uint actorId, BattlePoint destination)
        {
            EnsureIdle();
            var entities = _world.EntitiesDB;
            if (!entities.Exists<ActorComponent>(actorId, Actors)) return BattleMoveResult.ActorUnavailable;
            ref var actor = ref entities.QueryEntity<ActorComponent>(actorId, Actors);
            return actor.Health == 0 ? BattleMoveResult.ActorUnavailable : _movement.SetDestination(in actor, destination);
        }

        /// <summary>
        /// 取消活动移动指令，不修改已提交的位置；没有活动指令时返回失败。
        /// </summary>
        public bool TryStopActor(uint actorId)
        {
            EnsureIdle();
            return _movement.Stop(actorId);
        }

        /// <summary>
        /// 读取角色状态副本；已移除或不存在的角色返回失败。
        /// </summary>
        public bool TryGetActor(uint id, out BattleActorState state)
        {
            EnsureIdle();
            if (_world.EntitiesDB.Exists<ActorComponent>(id, Actors))
            {
                state = _world.EntitiesDB.QueryEntity<ActorComponent>(id, Actors).Read();
                return true;
            }

            state = default;
            return false;
        }

        /// <summary>
        /// 读取存活角色的当前有效护甲。死亡、移除或未知角色返回失败与零。
        /// </summary>
        public bool TryGetActorArmor(uint id, out float armor)
        {
            EnsureIdle();
            armor = 0;
            if (!_world.EntitiesDB.Exists<ActorComponent>(id, Actors) ||
                _world.EntitiesDB.QueryEntity<ActorComponent>(id, Actors).Health == 0) return false;
            armor = _attributes.GetArmor(id);
            return true;
        }

        /// <summary>
        /// 读取存活角色的施法资源余额；死亡、移除或未知角色返回失败与零。
        /// </summary>
        public bool TryGetActorCastResource(uint id, out int resource)
        {
            EnsureIdle();
            resource = 0;
            if (!_world.EntitiesDB.Exists<ActorComponent>(id, Actors) ||
                _world.EntitiesDB.QueryEntity<ActorComponent>(id, Actors).Health == 0) return false;
            resource = _resources.GetBalance(id);
            return true;
        }

        /// <summary>
        /// 同步校验并接收一次施法，在调用顺序中记录冷却并准备下一固定步的弹体。
        /// </summary>
        public CastResult TryCast(uint casterId, int skillId, BattlePoint aim)
        {
            EnsureIdle();
            return _casting.TryCastProjectile(casterId, skillId, aim, _tick);
        }

        /// <summary>
        /// 同步校验指定目标，在受理时记录冷却，排入下一步的直击结算。不创建弹体。
        /// </summary>
        public CastResult TryCastDirectHit(uint casterId, int skillId, uint targetId)
        {
            EnsureIdle();
            return _casting.TryCastDirectHit(casterId, skillId, targetId, _tick);
        }

        /// <summary>
        /// 受理对自身或友方的治疗；仅受理时扣费并开始冷却，治疗在下一步伤害之后提交。
        /// </summary>
        public CastResult TryCastDirectHeal(uint casterId, int skillId, uint targetId)
        {
            EnsureIdle();
            return _casting.TryCastDirectHeal(casterId, skillId, targetId, _tick);
        }

        /// <summary>
        /// 推进一个固定步：撤销到期 Buff、移动角色、探测弹体并提交伤害和治疗，最后推进区域。失败的世界必须释放。
        /// </summary>
        public void Step()
        {
            EnsureIdle();
            _stepping = true;
            try
            {
                var nextTick = checked(_tick + 1);
                _world.SubmitEntities();
                _damage.BeginStep();
                _effects?.ExpireBuffs(nextTick);
                _movement.Step(_actorIndex);
                _projectiles.Step(nextTick, _damage);
                _casting.CommitDirectHits(_damage);
                _healing.Step();
                _effects?.StepAreas(nextTick, _world.EntitiesDB, Actors, _targetFilter, _actorIndex);

                _tick = nextTick;
            }
            catch
            {
                _faulted = true;
                throw;
            }
            finally
            {
                _stepping = false;
            }
        }

        /// <summary>
        /// 释放世界和 Svelto 资源；不能在筛选回调中调用。
        /// </summary>
        public void Dispose()
        {
            if (_stepping || _casting.IsCheckingTarget) throw new InvalidOperationException("Cannot dispose during a battle callback or step.");
            if (_disposed) return;
            _disposed = true;
            _movement.Clear();
            _attributes.Clear();
            _resources.Clear();
            _world.Dispose();
        }

        private void ClearActorCombatState(uint id)
        {
            _movement.RemoveActor(id);
            _casting.RemoveLoadout(id);
            _resources.RemoveActor(id);
            _effects?.RemoveTarget(id);
            _attributes.RemoveActor(id);
        }

        private void EnsureIdle()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(BattleWorld));
            if (_stepping || _casting.IsCheckingTarget || _faulted)
                throw new InvalidOperationException("Cannot access the battle during a callback, step, or after a failed step.");
        }

    }
}
