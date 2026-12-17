using System;
using System.Collections.Generic;
using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 围绕基准方向的世界竖轴偏航形成扇形，按等角间距分配槽位。
    /// </summary>
    public sealed class FanPattern : IProjectileSpawnPattern
    {
        private readonly int _count;
        private readonly float _totalAngleDeg;

        internal int Count => _count;
        internal float TotalAngleDeg => _totalAngleDeg;

        /// <summary>
        /// 设置单轮槽位数和总张角（度）；槽位数限制在一到一千零二十四之间，角度原样保留。
        /// </summary>
        public FanPattern(int count, float totalAngleDeg)
        {
            _count = MathUtil.Clamp(count, 1, 1024);
            _totalAngleDeg = totalAngleDeg;
        }

        /// <summary>
        /// 从负半张角到正半张角依次追加归一化方向；单槽或张角近零时仅追加一份保持原方向的参数。
        /// 传入空结果列表引用时无操作。
        /// </summary>
        public void Build(in ProjectileSpawnParams baseSpawn, List<ProjectileSpawnParams> results)
        {
            if (results == null) return;

            if (_count <= 1 || MathUtil.IsZero(_totalAngleDeg))
            {
                results.Add(baseSpawn.WithPatternSlot(0, 1));
                return;
            }

            var step = _totalAngleDeg / (_count - 1);
            var start = -_totalAngleDeg * 0.5f;

            for (int i = 0; i < _count; i++)
            {
                var angleDeg = start + step * i;
                var angleRad = angleDeg * (System.MathF.PI / 180f);
                var rot = Quat.FromAxisAngle(Vec3.Up, angleRad);
                var dir = rot.Rotate(baseSpawn.Direction).Normalized;

                results.Add(baseSpawn.WithDirection(in dir).WithPatternSlot(i, _count));
            }
        }
    }
}
