using System;
using System.Collections.Generic;
using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.Projectile
{
    /// <summary>
    /// 使用固定种子围绕世界竖轴散射；每次构建都从同一随机序列起点开始，不使用世界随机数。
    /// </summary>
    public sealed class ScatterPattern : IProjectileSpawnPattern
    {
        private readonly int _count;
        private readonly float _maxAngleDeg;
        private readonly uint _seed;

        internal int Count => _count;
        internal float MaxAngleDeg => _maxAngleDeg;
        internal uint Seed => _seed;

        /// <summary>
        /// 设置单轮生成数、最大偏航角（度）和随机种子；数量限制在一到一千零二十四之间，角度取绝对值。
        /// </summary>
        public ScatterPattern(int count, float maxAngleDeg, int seed)
        {
            _count = MathUtil.Clamp(count, 1, 1024);
            _maxAngleDeg = MathUtil.Abs(maxAngleDeg);
            _seed = (uint)seed;
        }

        /// <summary>
        /// 追加偏航后的生成参数，保留基准参数的槽位信息；单枚或角度近零时直接追加原始参数。
        /// 传入空结果列表引用时无操作。
        /// </summary>
        public void Build(in ProjectileSpawnParams baseSpawn, List<ProjectileSpawnParams> results)
        {
            if (results == null) return;

            if (_count <= 1 || MathUtil.IsZero(_maxAngleDeg))
            {
                results.Add(baseSpawn);
                return;
            }

            /*
             * 每次构建都重新从配置种子开始取样；种子为零时用一替代，避免异或移位状态一直为零。
             */
            var rng = new XorShift32(_seed == 0 ? 1u : _seed);

            for (int i = 0; i < _count; i++)
            {
                var t = rng.NextFloat01();
                var angleDeg = (t * 2f - 1f) * _maxAngleDeg;
                var angleRad = angleDeg * (System.MathF.PI / 180f);

                var rot = Quat.FromAxisAngle(Vec3.Up, angleRad);
                var dir = rot.Rotate(baseSpawn.Direction).Normalized;
                results.Add(baseSpawn.WithDirection(in dir));
            }
        }

        /// <summary>
        /// 为散射角度生成局部随机序列，状态仅在当次模式构建期间存在。
        /// </summary>
        private struct XorShift32
        {
            private uint _state;

            public XorShift32(uint seed)
            {
                _state = seed;
            }

            public uint NextUInt()
            {
                var x = _state;
                x ^= x << 13;
                x ^= x >> 17;
                x ^= x << 5;
                _state = x;
                return x;
            }

            public float NextFloat01()
            {
                /*
                 * 取低二十四位并除以该位宽的最大值，将样本映射到含端点的零到一。
                 */
                return (NextUInt() & 0x00FFFFFFu) / 16777215f;
            }
        }
    }
}
