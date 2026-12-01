using System;

namespace AbilityKit.Battle.SearchTarget.Rules
{
    /// <summary>
    /// 以给定圆心和半径筛选二维位置。
    /// </summary>
    [TargetRule(0x0101, "CircleShape", 0)]
    public sealed class CircleShapeRule : ITargetRule
    {
        private readonly Vec2 _origin;
        private readonly float _radius;
        private readonly float _radiusSqr;

        /// <summary>
        /// 使用宿主位置坐标的单位；半径非正时没有匹配。
        /// </summary>
        public CircleShapeRule(Vec2 origin, float radius)
        {
            _origin = origin;
            _radius = radius;
            _radiusSqr = radius * radius;
        }

        /// <summary>
        /// 位置可用且在圆内或圆周上时通过。
        /// </summary>
        public bool IsMatch(in SearchQuery query, SearchContext context, EntityId candidate)
        {
            if (_radius <= 0f) return false;
            var pos = context.PositionProvider;
            if (pos == null) return false;
            if (!pos.TryGetPosition(candidate, out var p)) return false;

            var d = p.Subtract(_origin);
            return d.SqrMagnitude <= _radiusSqr;
        }
    }

    /// <summary>
    /// 以给定原点、方向和半径筛选二维扇形。
    /// </summary>
    [TargetRule(0x0102, "SectorShape", 1)]
    public sealed class SectorShapeRule : ITargetRule
    {
        private readonly Vec2 _origin;
        private readonly Vec2 _forward;
        private readonly float _radius;
        private readonly float _radiusSqr;
        private readonly float _cosHalfAngle;

        /// <summary>
        /// 半角以度为单位；零方向采用正纵轴，半径使用宿主位置坐标的单位。
        /// </summary>
        public SectorShapeRule(Vec2 origin, Vec2 forward, float radius, float halfAngleDegrees)
        {
            _origin = origin;
            _radius = radius;
            _radiusSqr = radius * radius;

            var mag = forward.SqrMagnitude;
            if (mag > 0f)
            {
                var inv = 1f / AbilityKit.Core.Mathematics.MathUtil.Sqrt(mag);
                _forward = forward.Multiply(inv);
            }
            else
            {
                _forward = Vec2.Up;
            }

            var halfAngleRad = halfAngleDegrees * (float)Math.PI / 180f;
            /*
             * 统一使用确定性余弦入口计算角度阈值，避免直接依赖不同运行时的余弦实现。
             */
            _cosHalfAngle = AbilityKit.Core.Mathematics.DeterministicMathBridge.Cos(halfAngleRad);
        }

        /// <summary>
        /// 位置不可用或半径非正时拒绝；距离和方向均满足扇形约束时通过。
        /// </summary>
        public bool IsMatch(in SearchQuery query, SearchContext context, EntityId candidate)
        {
            if (_radius <= 0f) return false;
            var pos = context.PositionProvider;
            if (pos == null) return false;
            if (!pos.TryGetPosition(candidate, out var p)) return false;

            var rel = p.Subtract(_origin);
            if (rel.SqrMagnitude > _radiusSqr) return false;

            var mag = rel.Magnitude;
            if (mag <= 1e-6f) return true;

            var dir = rel.Multiply(1f / mag);
            return dir.Dot(_forward) >= _cosHalfAngle;
        }
    }

    /// <summary>
    /// 只允许白名单中的句柄通过。
    /// </summary>
    [TargetRule(0x0201, "Whitelist", 100)]
    public sealed class WhitelistRule : ITargetRule
    {
        private readonly IEntityIdSet _set;

        /// <summary>
        /// 保存集合引用，不创建成员快照；空集合引用不允许任何候选。
        /// </summary>
        public WhitelistRule(IEntityIdSet set)
        {
            _set = set;
        }

        /// <summary>
        /// 按集合的成员定义判断候选是否在白名单中。
        /// </summary>
        public bool IsMatch(in SearchQuery query, SearchContext context, EntityId candidate)
        {
            return _set != null && _set.Contains(candidate);
        }
    }

    /// <summary>
    /// 拒绝黑名单中的句柄。
    /// </summary>
    [TargetRule(0x0202, "Blacklist", 100)]
    public sealed class BlacklistRule : ITargetRule
    {
        private readonly IEntityIdSet _set;

        /// <summary>
        /// 保存集合引用，不创建成员快照；空集合引用不排除候选。
        /// </summary>
        public BlacklistRule(IEntityIdSet set)
        {
            _set = set;
        }

        /// <summary>
        /// 候选不在黑名单中或没有配置黑名单时通过。
        /// </summary>
        public bool IsMatch(in SearchQuery query, SearchContext context, EntityId candidate)
        {
            return _set == null || !_set.Contains(candidate);
        }
    }

    /// <summary>
    /// 按实体句柄排除一个目标，不调用自定义实体键。
    /// </summary>
    [TargetRule(0x0203, "ExcludeEntity", 100)]
    public sealed class ExcludeEntityRule : ITargetRule
    {
        private readonly EntityId _excluded;

        /// <summary>
        /// 记录不允许通过的句柄。
        /// </summary>
        public ExcludeEntityRule(EntityId excluded)
        {
            _excluded = excluded;
        }

        /// <summary>
        /// 候选句柄与排除句柄不相等时通过。
        /// </summary>
        public bool IsMatch(in SearchQuery query, SearchContext context, EntityId candidate)
        {
            return candidate != _excluded;
        }
    }

    /// <summary>
    /// 显式要求候选句柄有效；查询引擎已在执行规则前进行同样校验。
    /// </summary>
    [TargetRule(0x0204, "RequireValidId", 200)]
    public sealed class RequireValidIdRule : ITargetRule
    {
        /// <summary>
        /// 可复用的无状态实例。
        /// </summary>
        public static readonly RequireValidIdRule Instance = new RequireValidIdRule();

        /// <summary>
        /// 创建无状态的句柄检查规则。
        /// </summary>
        public RequireValidIdRule() { }

        /// <summary>
        /// 仅在候选句柄有效时通过。
        /// </summary>
        public bool IsMatch(in SearchQuery query, SearchContext context, EntityId candidate)
        {
            return candidate.IsValid;
        }
    }

    /// <summary>
    /// 要求上下文可以提供候选位置。
    /// </summary>
    [TargetRule(0x0205, "RequireHasPosition", 200)]
    public sealed class RequireHasPositionRule : ITargetRule
    {
        /// <summary>
        /// 可复用的无状态实例。
        /// </summary>
        public static readonly RequireHasPositionRule Instance = new RequireHasPositionRule();

        private RequireHasPositionRule() { }

        /// <summary>
        /// 仅当位置提供者存在且能解析候选位置时通过。
        /// </summary>
        public bool IsMatch(in SearchQuery query, SearchContext context, EntityId candidate)
        {
            var pos = context.PositionProvider;
            return pos != null && pos.TryGetPosition(candidate, out _);
        }
    }
}
