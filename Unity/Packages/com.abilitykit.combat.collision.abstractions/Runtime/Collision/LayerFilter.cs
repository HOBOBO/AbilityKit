using System;

namespace AbilityKit.Combat.Collision
{
    /// <summary>
    /// 按目标层掩码和碰撞体句柄筛选单次查询的候选，不读写碰撞层关系矩阵。
    /// </summary>
    /// <remarks>
    /// 排除掩码优先。掩码为三十二位，层三十二至六十三与层零至三十一共用相应位，不能独立筛选。
    /// </remarks>
    public readonly struct LayerFilter : IEquatable<LayerFilter>
    {
        /// <summary>
        /// 要检测的层掩码（位掩码）。为 0 时表示不限制。
        /// </summary>
        public readonly int IncludeMask;

        /// <summary>
        /// 要排除的层掩码（位掩码）
        /// </summary>
        public readonly int ExcludeMask;

        /// <summary>
        /// 要忽略的碰撞体句柄数组；为空引用时不排除任何句柄。过滤器不会复制数组。
        /// </summary>
        public readonly int[] IgnoredColliders;

        /// <summary>
        /// 用包含掩码创建过滤器；零掩码不限制层，不另设排除条件。
        /// </summary>
        public LayerFilter(int includeMask)
        {
            IncludeMask = includeMask;
            ExcludeMask = 0;
            IgnoredColliders = null;
        }

        /// <summary>
        /// 用包含掩码和忽略数组创建过滤器；保留数组引用，不复制元素。
        /// </summary>
        public LayerFilter(int includeMask, int[] ignoredColliders)
        {
            IncludeMask = includeMask;
            ExcludeMask = 0;
            IgnoredColliders = ignoredColliders;
        }

        private LayerFilter(int includeMask, int excludeMask, int[] ignoredColliders)
        {
            IncludeMask = includeMask;
            ExcludeMask = excludeMask;
            IgnoredColliders = ignoredColliders;
        }

        /// <summary>
        /// 检查目标的层是否应该被包含
        /// </summary>
        /// <param name="layer">目标层（0-63）</param>
        /// <returns>是否应该包含</returns>
        public bool IsLayerIncluded(int layer)
        {
            if (layer < 0 || layer >= 64)
                return false;

            var bit = 1 << layer;

            if ((ExcludeMask & bit) != 0)
                return false;

            if (IncludeMask != 0 && (IncludeMask & bit) == 0)
                return false;

            return true;
        }

        /// <summary>
        /// 判断两个层是否都通过此过滤器，不读取层对的响应配置。
        /// </summary>
        /// <param name="layerA">层 A</param>
        /// <param name="layerB">层 B</param>
        /// <returns>是否应该检测碰撞</returns>
        public bool ShouldDetectWith(int layerA, int layerB)
        {
            return IsLayerIncluded(layerA) && IsLayerIncluded(layerB);
        }

        /// <summary>
        /// 检查是否应该忽略特定的碰撞体
        /// </summary>
        public bool ShouldIgnore(int colliderId)
        {
            if (IgnoredColliders == null)
                return false;
            for (var i = 0; i < IgnoredColliders.Length; i++)
            {
                if (IgnoredColliders[i] == colliderId)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 创建带有排除层的过滤器
        /// </summary>
        public static LayerFilter IncludeExclude(int includeMask, int excludeMask)
        {
            return new LayerFilter(includeMask, excludeMask, null);
        }

        /// <summary>
        /// 创建带有排除层和忽略列表的过滤器
        /// </summary>
        public static LayerFilter IncludeExclude(int includeMask, int excludeMask, int[] ignoredColliders)
        {
            return new LayerFilter(includeMask, excludeMask, ignoredColliders);
        }

        /// <summary>
        /// 默认过滤器：包含所有层
        /// </summary>
        public static LayerFilter Default => new LayerFilter(0, 0, null);

        /// <summary>
        /// 空过滤器：排除所有
        /// </summary>
        public static LayerFilter None => new LayerFilter(0, ~0, null);

        /// <summary>
        /// 比较包含与排除掩码以及忽略数组引用，不逐项比较数组内容。
        /// </summary>
        public bool Equals(LayerFilter other)
        {
            return IncludeMask == other.IncludeMask &&
                   ExcludeMask == other.ExcludeMask &&
                   IgnoredColliders == other.IgnoredColliders;
        }

        /// <summary>
        /// 判断对象是否为具有相同掩码及同一忽略数组引用的过滤器。
        /// </summary>
        public override bool Equals(object obj) => obj is LayerFilter other && Equals(other);

        /// <summary>
        /// 根据两个掩码和忽略数组引用计算哈希值。
        /// </summary>
        public override int GetHashCode()
        {
            return HashCode.Combine(IncludeMask, ExcludeMask, IgnoredColliders);
        }

        /// <summary>
        /// 调试用：返回过滤器的字符串表示
        /// </summary>
        public override string ToString()
        {
            return $"LayerFilter(Include=0x{IncludeMask:X8}, Exclude=0x{ExcludeMask:X8})";
        }
    }
}
