using System;
using System.Collections.Generic;

namespace AbilityKit.BehaviorTree.Diagnostics
{
    /// <summary>
    /// 在进程内以弱引用登记可观察的行为树；登记操作受锁保护，不同步视图自身的状态。
    /// </summary>
    public static class DebugRegistry
    {
        private static readonly object Gate = new();
        private static readonly Dictionary<long, WeakReference<TreeDebugView>> Views = new();
        private static long _nextId = 1;

        /// <summary>
        /// 返回仍可访问的登记数量，并清理已失效项；不构建或排序视图列表。
        /// </summary>
        public static int Count
        {
            get
            {
                lock (Gate)
                {
                    return ScanLiveEntriesLocked();
                }
            }
        }

        /// <summary>
        /// 为测试清空登记，不重置登记序号；不能与依赖同一登记表的测试并发执行。
        /// </summary>
        public static void ClearForTests()
        {
            lock (Gate)
            {
                Views.Clear();
            }
        }

        /// <summary>
        /// 弱引用登记非空视图，每次调用返回独立句柄；调用方负责保持视图存活并按需注销。
        /// </summary>
        public static DebugHandle Register(TreeDebugView view)
        {
            if (view == null) throw new ArgumentNullException(nameof(view));
            lock (Gate)
            {
                var handle = new DebugHandle(_nextId++);
                Views.Add(handle.Id, new WeakReference<TreeDebugView>(view));
                return handle;
            }
        }

        /// <summary>
        /// 移除指定句柄对应的登记，不释放视图；空句柄和已移除的登记均不产生操作。
        /// </summary>
        public static void Unregister(DebugHandle handle)
        {
            if (handle == null) return;
            lock (Gate)
            {
                Views.Remove(handle.Id);
            }
        }

        /// <summary>
        /// 返回按登记序号升序排列的新视图列表；列表持有视图的强引用，视图状态不是快照。
        /// </summary>
        public static List<TreeDebugView> GetViews()
        {
            lock (Gate)
            {
                var entries = CollectEntriesLocked();
                var result = new List<TreeDebugView>(entries.Count);
                foreach (var entry in entries) result.Add(entry.View);
                return result;
            }
        }

        /// <summary>
        /// 返回按登记序号升序排列的新列表；登记项持有视图的强引用，不复制视图状态。
        /// </summary>
        public static List<DebugRegistryEntry> GetEntries()
        {
            lock (Gate)
            {
                return CollectEntriesLocked();
            }
        }

        /// <summary>
        /// 清空调用方列表后写入升序登记项；列表不得同时被其他线程使用，登记项持有视图的强引用。
        /// </summary>
        public static void CopyEntries(List<DebugRegistryEntry> target)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            lock (Gate)
            {
                target.Clear();
                CollectEntriesLocked(target);
            }
        }

        private static List<DebugRegistryEntry> CollectEntriesLocked()
        {
            var entries = new List<DebugRegistryEntry>(Views.Count);
            CollectEntriesLocked(entries);
            return entries;
        }

        private static void CollectEntriesLocked(List<DebugRegistryEntry> entries)
        {
            ScanLiveEntriesLocked(entries);
            entries.Sort(static (left, right) => left.Id.CompareTo(right.Id));
        }

        private static int ScanLiveEntriesLocked(List<DebugRegistryEntry>? entries = null)
        {
            var liveCount = 0;
            List<long>? dead = null;
            foreach (var pair in Views)
            {
                if (pair.Value.TryGetTarget(out var view))
                {
                    liveCount++;
                    entries?.Add(new DebugRegistryEntry(pair.Key, view));
                    continue;
                }
                dead ??= new List<long>();
                dead.Add(pair.Key);
            }
            if (dead != null)
            {
                foreach (var id in dead) Views.Remove(id);
            }
            return liveCount;
        }
    }
}
