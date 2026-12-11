#nullable enable
using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 命中后生成的圆形区域及其周期 Buff 定义。
    /// </summary>
    public readonly struct BattleAreaDefinition
    {
        /// <summary>
        /// 构造有限正半径的区域；寿命、周期和 Buff 时长均为固定步数。零效果键使用默认时长。
        /// </summary>
        public BattleAreaDefinition(int id, float radius, int lifetimeTicks, int pulseIntervalTicks,
            int buffId, int buffDurationTicks, int pulseEffectId = 0)
        {
            if (id <= 0 || !(radius > 0) || float.IsInfinity(radius) ||
                pulseIntervalTicks <= 0 || pulseIntervalTicks > lifetimeTicks ||
                buffId <= 0 || buffDurationTicks <= 0 || pulseEffectId < 0)
                throw new ArgumentException("Invalid periodic area definition.");

            (Id, Radius, LifetimeTicks, PulseIntervalTicks) = (id, radius, lifetimeTicks, pulseIntervalTicks);
            (BuffId, BuffDurationTicks, PulseEffectId) = (buffId, buffDurationTicks, pulseEffectId);
        }

        /// <summary>
        /// 区域定义主键。
        /// </summary>
        public int Id { get; }

        /// <summary>
        /// 以角色中心为检测点的世界单位半径。
        /// </summary>
        public float Radius { get; }

        /// <summary>
        /// 区域最多存活的步数；到期步上的计划脉冲仍会执行。
        /// </summary>
        public int LifetimeTicks { get; }

        /// <summary>
        /// 脉冲间隔，生成时不立即结算。
        /// </summary>
        public int PulseIntervalTicks { get; }

        /// <summary>
        /// 施加的状态标记主键。
        /// </summary>
        public int BuffId { get; }

        /// <summary>
        /// 默认 Buff 存续步数。
        /// </summary>
        public int BuffDurationTicks { get; }

        /// <summary>
        /// 显式注册的脉冲效果键；零使用默认效果。
        /// </summary>
        public int PulseEffectId { get; }
    }

    /// <summary>
    /// 为区域脉冲扩展提供的只读事实副本。
    /// </summary>
    public readonly struct AreaPulseContext
    {
        internal AreaPulseContext(long tick, uint sourceId, int skillId, in BattleAreaDefinition area, in BattleActorState target)
        {
            Tick = tick;
            SourceId = sourceId;
            SkillId = skillId;
            Area = area;
            Target = target;
        }

        /// <summary>
        /// 本次脉冲将提交的固定步号。
        /// </summary>
        public long Tick { get; }

        /// <summary>
        /// 发射时捕获的角色身份；来源可已离场。
        /// </summary>
        public uint SourceId { get; }

        /// <summary>
        /// 原始施法技能主键。
        /// </summary>
        public int SkillId { get; }

        /// <summary>
        /// 当前区域定义，包括默认状态标记和时长。
        /// </summary>
        public BattleAreaDefinition Area { get; }

        /// <summary>
        /// 本次脉冲的已入选目标。
        /// </summary>
        public BattleActorState Target { get; }
    }

    /// <summary>
    /// 包外的无状态脉冲效果，可调整或拒绝本次 Buff。不得重入世界。
    /// </summary>
    public interface IBattleAreaPulseEffect
    {
        /// <summary>
        /// 返回正的存续步数，或返回零跳过。负数无效并使当前世界停止推进。
        /// </summary>
        int ResolveBuffDuration(in AreaPulseContext context);
    }

    /// <summary>
    /// 一种可由区域施加的加法护甲 Buff。刷新同一来源的实例不重复添加修正。
    /// </summary>
    public readonly struct BattleBuffDefinition
    {
        /// <summary>
        /// 构造指定键的 Buff；正值加防，负值减防，零值只保留状态标记。
        /// </summary>
        public BattleBuffDefinition(int id, int armorDelta)
        {
            if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
            (Id, ArmorDelta) = (id, armorDelta);
        }

        /// <summary>
        /// 与区域 Buff 主键对应的正整数内容键。
        /// </summary>
        public int Id { get; }

        /// <summary>
        /// Buff 存续期间加入目标护甲的点数。
        /// </summary>
        public int ArmorDelta { get; }
    }

    /// <summary>
    /// 校验并绑定区域、Buff 定义与扩展。仅保存只读定义和无状态扩展引用，不持有跨步战斗状态。
    /// </summary>
    public sealed class BattleEffectCatalog
    {
        private readonly Dictionary<int, BoundArea> _areas = new Dictionary<int, BoundArea>();

        /// <summary>
        /// 复制定义，拒绝重复区域、未注册效果或空扩展实例。
        /// </summary>
        public BattleEffectCatalog(IEnumerable<BattleAreaDefinition> areas,
            IReadOnlyDictionary<int, IBattleAreaPulseEffect>? pulseEffects = null)
            : this(areas, pulseEffects, null)
        {
        }

        /// <summary>
        /// 为区域引用的 Buff 键绑定可选护甲修正；缺少定义的 Buff 仍作为纯标记处理。
        /// </summary>
        public BattleEffectCatalog(IEnumerable<BattleAreaDefinition> areas,
            IReadOnlyDictionary<int, IBattleAreaPulseEffect>? pulseEffects, IEnumerable<BattleBuffDefinition>? buffs)
        {
            if (areas == null) throw new ArgumentNullException(nameof(areas));
            var armorDeltas = new Dictionary<int, int>();
            if (buffs != null)
            {
                foreach (var buff in buffs)
                    if (buff.Id == 0 || !armorDeltas.TryAdd(buff.Id, buff.ArmorDelta))
                        throw new ArgumentException($"Invalid or duplicate buff id: {buff.Id}.", nameof(buffs));
            }

            if (pulseEffects != null)
            {
                foreach (var entry in pulseEffects)
                    if (entry.Key <= 0 || entry.Value == null)
                        throw new ArgumentException("Invalid pulse effect registration.", nameof(pulseEffects));
            }

            foreach (var area in areas)
            {
                if (area.Id == 0 || _areas.ContainsKey(area.Id))
                    throw new ArgumentException($"Invalid or duplicate area id: {area.Id}.", nameof(areas));

                IBattleAreaPulseEffect? effect = null;
                if (area.PulseEffectId != 0 &&
                    (pulseEffects == null || !pulseEffects.TryGetValue(area.PulseEffectId, out effect) || effect == null))
                    throw new ArgumentException($"Area {area.Id} references an unknown pulse effect: {area.PulseEffectId}.", nameof(areas));

                armorDeltas.TryGetValue(area.BuffId, out var armorDelta);
                _areas.Add(area.Id, new BoundArea(in area, effect, armorDelta));
            }
        }

        internal bool Contains(int id) => _areas.ContainsKey(id);

        internal BoundArea Get(int id) => _areas[id];

        internal readonly struct BoundArea
        {
            internal readonly BattleAreaDefinition Definition;
            internal readonly IBattleAreaPulseEffect? Effect;
            internal readonly int ArmorDelta;

            internal BoundArea(in BattleAreaDefinition definition, IBattleAreaPulseEffect? effect, int armorDelta) =>
                (Definition, Effect, ArmorDelta) = (definition, effect, armorDelta);
        }
    }
}
