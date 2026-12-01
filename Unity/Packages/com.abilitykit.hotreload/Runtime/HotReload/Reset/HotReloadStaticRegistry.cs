#nullable enable
using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.HotReload
{
    /// <summary>
    /// 按稳定标识登记进程级静态重置回调；登记不随单个世界释放。
    /// </summary>
    public static class HotReloadStaticRegistry
    {
        private static readonly object SyncRoot = new object();
        private static readonly Dictionary<string, Action> Entries = new Dictionary<string, Action>(StringComparer.Ordinal);

        /// <summary>
        /// 登记回调；按区分大小写的序号比较标识，同标识替换原回调。
        /// </summary>
        public static void Register(string id, Action reset)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A non-empty reset id is required.", nameof(id));
            if (reset == null) throw new ArgumentNullException(nameof(reset));
            lock (SyncRoot)
            {
                Entries[id] = reset;
            }
        }

        /// <summary>
        /// 注销指定回调，不触发重置。
        /// </summary>
        public static bool Unregister(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (SyncRoot)
            {
                return Entries.Remove(id);
            }
        }

        /// <summary>
        /// 清除全部登记，不触发重置。
        /// </summary>
        public static void Clear()
        {
            lock (SyncRoot)
            {
                Entries.Clear();
            }
        }

        /// <summary>
        /// 同步尝试当前快照中的全部回调，完成后聚合异常。
        /// </summary>
        /// <remarks>
        /// 回调在调用线程、锁外执行，执行顺序不受契约保证；登记变更只影响后续快照。
        /// </remarks>
        public static void ResetAll()
        {
            Action[] resets;
            lock (SyncRoot)
            {
                resets = new Action[Entries.Count];
                Entries.Values.CopyTo(resets, 0);
            }

            List<Exception>? errors = null;
            for (var i = 0; i < resets.Length; i++)
            {
                try
                {
                    resets[i]();
                }
                catch (Exception e)
                {
                    if (errors == null)
                        errors = new List<Exception>();
                    errors.Add(e);
                }
            }

            if (errors != null)
                throw new AggregateException("One or more hot-reload static reset callbacks failed.", errors);
        }
    }
}
