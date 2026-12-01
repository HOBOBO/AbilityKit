using System;
using System.Collections.Generic;

namespace AbilityKit.Trace
{
    /// <summary>
    /// 指定单棵诊断树中节点的输出顺序。
    /// </summary>
    public enum TraceExportOrder
    {
        /// <summary>
        /// 将所有节点按上下文 ID 升序输出，不强制父节点在子节点之前。
        /// </summary>
        ContextId = 0,

        /// <summary>
        /// 从根开始按先序输出，同一父节点下按上下文 ID 升序访问。
        /// </summary>
        TreePreOrder = 1
    }

    /// <summary>
    /// 诊断快照的输出选项。节点和深度上限限制输出，不保证限制查询成本。
    /// </summary>
    public readonly struct TraceExportOptions
    {
        /// <summary>
        /// 使用上下文 ID 顺序导出，不限制节点深度。
        /// </summary>
        public TraceExportOptions(int maxNodes, bool activeOnly, bool includeMetadata)
            : this(maxNodes, activeOnly, includeMetadata, 0, TraceExportOrder.ContextId)
        {
        }

        /// <summary>
        /// 指定单树输出限制、根筛选、元数据开关和节点顺序。
        /// </summary>
        public TraceExportOptions(int maxNodes, bool activeOnly, bool includeMetadata, int maxDepth, TraceExportOrder order)
        {
            MaxNodes = maxNodes;
            ActiveOnly = activeOnly;
            IncludeMetadata = includeMetadata;
            MaxDepth = maxDepth;
            Order = order;
        }

        /// <summary>
        /// 深度筛选后每棵树最多输出的节点数；非正值表示不限。
        /// </summary>
        public int MaxNodes { get; }

        /// <summary>
        /// 批量导出是否仅选择活动根；不筛选单根导出的节点。
        /// </summary>
        public bool ActiveOnly { get; }

        /// <summary>
        /// 是否在输出中引用节点元数据；关闭时输出空引用。
        /// </summary>
        public bool IncludeMetadata { get; }

        /// <summary>
        /// 输出允许的最大深度，根深度为零；非正值表示不限。
        /// </summary>
        public int MaxDepth { get; }

        /// <summary>
        /// 单树的输出顺序；未识别的值按上下文 ID 排序。
        /// </summary>
        public TraceExportOrder Order { get; }

        /// <summary>
        /// 不筛选根、不限制输出，并保留元数据引用。
        /// </summary>
        public static TraceExportOptions Full => new TraceExportOptions(0, false, true);

        /// <summary>
        /// 批量导出时仅选活动根，不限制单树输出，并保留元数据引用。
        /// </summary>
        public static TraceExportOptions ActiveOnlyDefault => new TraceExportOptions(0, true, true);
    }

    /// <summary>
    /// 诊断快照的节点投影。元数据可包含业务对象引用，导出不会深拷贝或清洗它。
    /// </summary>
    public readonly struct TraceNodeExportDto
    {
        /// <summary>
        /// 从未提供创建帧和独立结束标记的数据构造节点；仅将非零结束帧视为已结束。
        /// </summary>
        public TraceNodeExportDto(
            long contextId,
            long rootId,
            long parentId,
            int kind,
            string kindName,
            int endedFrame,
            int endReason,
            int childCount,
            object metadata)
            : this(
                contextId,
                rootId,
                parentId,
                kind,
                kindName,
                0,
                endedFrame,
                endReason,
                childCount,
                metadata,
                endedFrame != 0)
        {
        }

        /// <summary>
        /// 构造完整节点投影，结束标记单独保存，因此允许节点在零帧结束。
        /// </summary>
        public TraceNodeExportDto(
            long contextId,
            long rootId,
            long parentId,
            int kind,
            string kindName,
            int createdFrame,
            int endedFrame,
            int endReason,
            int childCount,
            object metadata,
            bool isEnded)
        {
            ContextId = contextId;
            RootId = rootId;
            ParentId = parentId;
            Kind = kind;
            KindName = kindName;
            CreatedFrame = createdFrame;
            EndedFrame = endedFrame;
            EndReason = endReason;
            ChildCount = childCount;
            Metadata = metadata;
            IsEnded = isEnded;
        }

        /// <summary>
        /// 节点在注册表中的上下文 ID。
        /// </summary>
        public long ContextId { get; }

        /// <summary>
        /// 节点所属的根上下文 ID。
        /// </summary>
        public long RootId { get; }

        /// <summary>
        /// 直接父节点 ID，根节点为零。
        /// </summary>
        public long ParentId { get; }

        /// <summary>
        /// 业务定义的节点类型编码。
        /// </summary>
        public int Kind { get; }

        /// <summary>
        /// 由注册表提供的类型显示名，可为空。
        /// </summary>
        public string KindName { get; }

        /// <summary>
        /// 节点创建时记录的逻辑帧号。
        /// </summary>
        public int CreatedFrame { get; }

        /// <summary>
        /// 节点的结束帧号；应结合独立的结束标记解释。
        /// </summary>
        public int EndedFrame { get; }

        /// <summary>
        /// 业务记录的节点结束原因编码。
        /// </summary>
        public int EndReason { get; }

        /// <summary>
        /// 查询时注册表中的直接子节点数，不受导出裁剪影响。
        /// </summary>
        public int ChildCount { get; }

        /// <summary>
        /// 可选的业务元数据引用，不是不可变副本。
        /// </summary>
        public object Metadata { get; }

        /// <summary>
        /// 表示节点是否已经结束，不根据帧号重新推断。
        /// </summary>
        public bool IsEnded { get; }

        /// <summary>
        /// 表示节点的上下文 ID 是否与所属根 ID 相同。
        /// </summary>
        public bool IsRoot => ContextId == RootId;
    }

    /// <summary>
    /// 用于编辑器、调试和验收的 Trace 诊断快照，不是权威状态或稳定的序列化格式。
    /// 不用于网络同步、存档或回滚；长期证据须转换为独立的版本化产物。
    /// </summary>
    public sealed class TraceTreeExportDto
    {
        /// <summary>
        /// 包装给定节点列表，不复制列表；空引用按空列表处理。
        /// </summary>
        public TraceTreeExportDto(long rootId, IReadOnlyList<TraceNodeExportDto> nodes, bool truncated)
        {
            RootId = rootId;
            Nodes = nodes ?? Array.Empty<TraceNodeExportDto>();
            Truncated = truncated;
        }

        /// <summary>
        /// 本次查询指定的根 ID，即使未找到节点也保留此值。
        /// </summary>
        public long RootId { get; }

        /// <summary>
        /// 按查询顺序排列的节点列表，可能不包含注册表中的全部节点。
        /// </summary>
        public IReadOnlyList<TraceNodeExportDto> Nodes { get; }

        /// <summary>
        /// 表示有节点因深度或数量上限未输出；恰好达到上限不算截断。
        /// </summary>
        public bool Truncated { get; }
    }

    /// <summary>
    /// 在注册表所属的逻辑线程上导出诊断快照，不授予额外的根保留引用。
    /// </summary>
    public static class TraceTreeExportExtensions
    {
        /// <summary>
        /// 导出指定根的完整诊断视图，默认包含业务元数据。
        /// </summary>
        public static TraceTreeExportDto ExportRoot(this TraceTreeRegistryBase registry, long rootId)
        {
            return ExportRoot(registry, rootId, TraceExportOptions.Full);
        }

        /// <summary>
        /// 按指定顺序和输出上限导出单根诊断视图。找不到该根时返回空视图。
        /// </summary>
        public static TraceTreeExportDto ExportRoot(this TraceTreeRegistryBase registry, long rootId, TraceExportOptions options)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            if (rootId == 0) return new TraceTreeExportDto(rootId, Array.Empty<TraceNodeExportDto>(), false);

            var snapshots = registry.GetNodeSnapshotsByRoot(rootId);
            return BuildExport(registry, rootId, snapshots, options);
        }

        /// <summary>
        /// 导出符合条件的根。活动筛选仅作用于根，输出上限按每棵树计算。
        /// </summary>
        public static IReadOnlyList<TraceTreeExportDto> ExportRoots(this TraceTreeRegistryBase registry, TraceExportOptions options)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));

            var roots = options.ActiveOnly ? registry.GetActiveRoots() : registry.GetRootStates();
            var result = new List<TraceTreeExportDto>();
            foreach (var root in roots)
            {
                result.Add(registry.ExportRoot(root.RootId, options));
            }

            return result;
        }

        private static TraceTreeExportDto BuildExport(TraceTreeRegistryBase registry, long rootId, IEnumerable<TraceNodeSnapshot> snapshots, TraceExportOptions options)
        {
            var maxNodes = options.MaxNodes;
            var truncated = false;
            var nodes = new List<TraceNodeExportDto>();
            var snapshotList = new List<TraceNodeSnapshot>(snapshots);
            snapshotList.Sort((left, right) => left.ContextId.CompareTo(right.ContextId));
            var childrenByParent = options.Order == TraceExportOrder.TreePreOrder || options.MaxDepth > 0
                ? BuildChildIndex(snapshotList)
                : null;
            var depthByContextId = options.MaxDepth > 0
                ? BuildDepthMap(rootId, childrenByParent)
                : null;
            var orderedSnapshots = options.Order == TraceExportOrder.TreePreOrder
                ? TraversePreOrder(rootId, snapshotList, childrenByParent)
                : snapshotList;

            foreach (var snapshot in orderedSnapshots)
            {
                if (depthByContextId != null && depthByContextId.TryGetValue(snapshot.ContextId, out var depth) && depth > options.MaxDepth)
                {
                    truncated = true;
                    continue;
                }

                if (maxNodes > 0 && nodes.Count >= maxNodes)
                {
                    truncated = true;
                    break;
                }

                nodes.Add(ToDto(registry, in snapshot, options.IncludeMetadata));
            }

            return new TraceTreeExportDto(rootId, nodes, truncated);
        }

        private static Dictionary<long, List<TraceNodeSnapshot>> BuildChildIndex(IReadOnlyList<TraceNodeSnapshot> sortedSnapshots)
        {
            var childrenByParent = new Dictionary<long, List<TraceNodeSnapshot>>();
            foreach (var snapshot in sortedSnapshots)
            {
                if (snapshot.ParentId == 0) continue;
                if (!childrenByParent.TryGetValue(snapshot.ParentId, out var children))
                {
                    children = new List<TraceNodeSnapshot>();
                    childrenByParent.Add(snapshot.ParentId, children);
                }
                children.Add(snapshot);
            }
            return childrenByParent;
        }

        private static IEnumerable<TraceNodeSnapshot> TraversePreOrder(
            long rootId,
            List<TraceNodeSnapshot> sortedSnapshots,
            IReadOnlyDictionary<long, List<TraceNodeSnapshot>> childrenByParent)
        {
            var visited = new HashSet<long>();
            var rootIndex = sortedSnapshots.FindIndex(snapshot => snapshot.ContextId == rootId);
            if (rootIndex >= 0)
            {
                var pending = new Stack<TraceNodeSnapshot>();
                pending.Push(sortedSnapshots[rootIndex]);
                while (pending.Count > 0)
                {
                    var snapshot = pending.Pop();
                    if (!visited.Add(snapshot.ContextId)) continue;
                    yield return snapshot;

                    if (!childrenByParent.TryGetValue(snapshot.ContextId, out var children)) continue;
                    for (var index = children.Count - 1; index >= 0; index--)
                        pending.Push(children[index]);
                }
            }

            foreach (var snapshot in sortedSnapshots)
            {
                if (visited.Add(snapshot.ContextId))
                    yield return snapshot;
            }
        }

        private static Dictionary<long, int> BuildDepthMap(
            long rootId, IReadOnlyDictionary<long, List<TraceNodeSnapshot>> childrenByParent)
        {
            var depthByContextId = new Dictionary<long, int>();
            var pending = new Stack<(long ContextId, int Depth)>();
            pending.Push((rootId, 0));
            while (pending.Count > 0)
            {
                var (contextId, depth) = pending.Pop();
                if (depthByContextId.ContainsKey(contextId)) continue;
                depthByContextId.Add(contextId, depth);

                if (!childrenByParent.TryGetValue(contextId, out var children)) continue;
                foreach (var child in children)
                    pending.Push((child.ContextId, depth + 1));
            }
            return depthByContextId;
        }

        private static TraceNodeExportDto ToDto(TraceTreeRegistryBase registry, in TraceNodeSnapshot snapshot, bool includeMetadata)
        {
            return new TraceNodeExportDto(
                snapshot.ContextId,
                snapshot.RootId,
                snapshot.ParentId,
                snapshot.Kind,
                registry.GetKindName(snapshot.Kind),
                snapshot.CreatedFrame,
                snapshot.EndedFrame,
                snapshot.EndReason,
                snapshot.ChildCount,
                includeMetadata ? snapshot.Metadata : null,
                snapshot.IsEnded);
        }
    }
}
