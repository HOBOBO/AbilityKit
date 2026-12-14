using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.World.Diagnostics
{
    /// <summary>
    /// 按世界标识保存进程内最新报告；锁只保护索引操作，不保护报告对象本身。
    /// </summary>
    public static class WorldDebugRegistry
    {
        private static readonly Dictionary<string, WorldCompositionReport> Reports = new Dictionary<string, WorldCompositionReport>(StringComparer.Ordinal);
        private static readonly object SyncRoot = new object();

        /// <summary>
        /// 登记或覆盖同标识报告；忽略空报告，空标识按空字符串索引。
        /// </summary>
        public static void Report(WorldCompositionReport report)
        {
            if (report == null) return;
            var key = report.WorldId ?? string.Empty;
            lock (SyncRoot)
            {
                Reports[key] = report;
            }
        }

        /// <summary>
        /// 查找当前记录的报告引用；空标识按空字符串查找。
        /// </summary>
        public static bool TryGet(string worldId, out WorldCompositionReport report)
        {
            lock (SyncRoot)
            {
                return Reports.TryGetValue(worldId ?? string.Empty, out report);
            }
        }

        /// <summary>
        /// 复制当前报告引用的集合，不复制报告对象，也不承诺枚举顺序。
        /// </summary>
        public static IReadOnlyCollection<WorldCompositionReport> GetAll()
        {
            lock (SyncRoot)
            {
                return new List<WorldCompositionReport>(Reports.Values);
            }
        }

        /// <summary>
        /// 移除指定标识的报告，空标识按空字符串处理；不影响世界本身。
        /// </summary>
        public static void Clear(string worldId)
        {
            lock (SyncRoot)
            {
                Reports.Remove(worldId ?? string.Empty);
            }
        }

        /// <summary>
        /// 清空进程内全部报告引用，不释放关联世界。
        /// </summary>
        public static void ClearAll()
        {
            lock (SyncRoot)
            {
                Reports.Clear();
            }
        }
    }
}
