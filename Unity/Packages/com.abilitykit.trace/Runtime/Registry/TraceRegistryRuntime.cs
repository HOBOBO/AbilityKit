using System;
using System.Collections;
using System.Collections.Generic;

namespace AbilityKit.Trace
{
    /// <summary>
    /// 标识注册表完成的结构或生命周期变更。
    /// </summary>
    public enum TraceRegistryEventKind
    {
        /// <summary>
        /// 创建了一棵新的溯源树。
        /// </summary>
        RootCreated = 0,

        /// <summary>
        /// 向已有溯源树添加了子节点。
        /// </summary>
        ChildCreated = 1,

        /// <summary>
        /// 单个节点结束，该节点也可能是根节点。
        /// </summary>
        NodeEnded = 2,

        /// <summary>
        /// 结束整树的操作完成，区别于单个节点的结束通知。
        /// </summary>
        RootEnded = 3,

        /// <summary>
        /// 增加了根的外部保留引用。
        /// </summary>
        RootRetained = 4,

        /// <summary>
        /// 释放了根的外部保留引用。
        /// </summary>
        RootReleased = 5,

        /// <summary>
        /// 整棵树回收后逐节点通知。ContextId 是被移除节点，RootId 是实际所属根。
        /// </summary>
        RootPurged = 6,

        /// <summary>
        /// 清空了注册表中的节点和索引。
        /// </summary>
        RegistryCleared = 7,

        /// <summary>
        /// 恢复了已有节点的生命周期记录，不逐节点重播创建和结束事件。
        /// </summary>
        LifecycleRestored = 8,

        /// <summary>
        /// 撤销了预测节点；上下文 ID 字段记录撤销标记的边界值。
        /// </summary>
        PredictionRetracted = 9
    }

    /// <summary>
    /// 用于诊断订阅的注册表事件，不是可重放的业务命令。
    /// </summary>
    public readonly struct TraceRegistryEvent
    {
        /// <summary>
        /// 本次注册表变更的类别，决定其余字段的解释方式。
        /// </summary>
        public readonly TraceRegistryEventKind Kind;

        /// <summary>
        /// 节点变更时记录上下文 ID；批量变更时按事件类别解释，不保证可查询为节点。
        /// </summary>
        public readonly long ContextId;

        /// <summary>
        /// 受影响的根 ID；没有指定根时为零。
        /// </summary>
        public readonly long RootId;

        /// <summary>
        /// 节点的直接父 ID；没有适用父节点时为零。
        /// </summary>
        public readonly long ParentId;

        /// <summary>
        /// 事件关联节点的业务类型编码；未携带类型时为零。
        /// </summary>
        public readonly int NodeKind;

        /// <summary>
        /// 注册表记录的本次变更帧号。
        /// </summary>
        public readonly int Frame;

        /// <summary>
        /// 事件携带的业务原因编码；未提供时为零。
        /// </summary>
        public readonly int Reason;

        /// <summary>
        /// 构造事件值，不查找节点，也不派发通知。
        /// </summary>
        public TraceRegistryEvent(
            TraceRegistryEventKind kind,
            long contextId,
            long rootId,
            long parentId,
            int nodeKind,
            int frame,
            int reason = 0)
        {
            Kind = kind;
            ContextId = contextId;
            RootId = rootId;
            ParentId = parentId;
            NodeKind = nodeKind;
            Frame = frame;
            Reason = reason;
        }
    }

    /// <summary>
    /// 非泛型节点查询结果；结构字段按值复制，元数据仍可引用业务对象。
    /// </summary>
    public readonly struct TraceNodeSnapshot
    {
        /// <summary>
        /// 查询到的节点 ID；默认快照使用零表示无结果。
        /// </summary>
        public readonly long ContextId;

        /// <summary>
        /// 节点在查询时所属的根 ID。
        /// </summary>
        public readonly long RootId;

        /// <summary>
        /// 节点在查询时的父 ID；根节点没有父级，使用零。
        /// </summary>
        public readonly long ParentId;

        /// <summary>
        /// 节点的业务类型编码。
        /// </summary>
        public readonly int Kind;

        /// <summary>
        /// 节点创建时记录的逻辑帧号。
        /// </summary>
        public readonly int CreatedFrame;

        /// <summary>
        /// 节点结束时记录的逻辑帧号；需结合结束标记判断是否已结束。
        /// </summary>
        public readonly int EndedFrame;

        /// <summary>
        /// 业务记录的节点结束原因编码。
        /// </summary>
        public readonly int EndReason;

        /// <summary>
        /// 查询时的直接子节点数，不随之后的树结构更新。
        /// </summary>
        public readonly int ChildCount;

        /// <summary>
        /// 查询时取得的业务元数据引用，可能为空，不会深拷贝。
        /// </summary>
        public readonly object Metadata;
        private readonly bool _isEnded;

        /// <summary>
        /// 从不含创建帧和独立结束标记的数据构造快照，仅将非零结束帧视为已结束。
        /// </summary>
        public TraceNodeSnapshot(
            long contextId,
            long rootId,
            long parentId,
            int kind,
            int endedFrame,
            int endReason,
            int childCount,
            object metadata)
            : this(
                contextId,
                rootId,
                parentId,
                kind,
                0,
                endedFrame,
                endReason,
                childCount,
                metadata,
                endedFrame != 0)
        {
        }

        /// <summary>
        /// 从完整节点记录构造快照，结束标记独立保存，允许节点在零帧结束。
        /// </summary>
        public TraceNodeSnapshot(
            long contextId,
            long rootId,
            long parentId,
            int kind,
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
            CreatedFrame = createdFrame;
            EndedFrame = endedFrame;
            EndReason = endReason;
            ChildCount = childCount;
            Metadata = metadata;
            _isEnded = isEnded;
        }

        /// <summary>
        /// 表示快照记录的节点是否已经结束。
        /// </summary>
        public bool IsEnded => _isEnded;

        /// <summary>
        /// 表示上下文 ID 是否等于根 ID；使用前应检查快照有效性。
        /// </summary>
        public bool IsRoot => ContextId == RootId;

        /// <summary>
        /// 表示查询时是否没有子节点；使用前应检查快照有效性。
        /// </summary>
        public bool IsLeaf => ChildCount == 0;

        /// <summary>
        /// 表示快照包含非零节点 ID，不保证节点当前仍在注册表中。
        /// </summary>
        public bool IsValid => ContextId != 0;
    }

    /// <summary>
    /// 为诊断工具登记当前可发现的注册表，不拥有注册表的生命周期，也不提供并发同步。
    /// </summary>
    public static class TraceRegistryDirectory
    {
        private static readonly List<TraceTreeRegistryBase> s_registries = new List<TraceTreeRegistryBase>(16);
        private static readonly IReadOnlyList<TraceTreeRegistryBase> s_registryView = new RegistryView();

        /// <summary>
        /// 获取复用的实时只读视图，按登记顺序排列；枚举期间不得增删注册表。
        /// </summary>
        public static IReadOnlyList<TraceTreeRegistryBase> Registries => s_registryView;

        /// <summary>
        /// 在目录末尾登记注册表；已登记时返回失败并保留原有位置。
        /// </summary>
        public static bool Register(TraceTreeRegistryBase registry)
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            if (s_registries.Contains(registry)) return false;

            s_registries.Add(registry);
            return true;
        }

        /// <summary>
        /// 移除目录登记但不释放注册表；未登记或传入空引用时返回失败。
        /// </summary>
        public static bool Unregister(TraceTreeRegistryBase registry)
        {
            if (registry == null) return false;
            return s_registries.Remove(registry);
        }

        /// <summary>
        /// 移除全部目录登记，不清空也不释放其中的注册表。
        /// </summary>
        public static void Clear()
        {
            s_registries.Clear();
        }

        /// <summary>
        /// 用当前目录的注册表引用替换输出列表的内容，后续目录变动不会改写该列表。
        /// </summary>
        public static void CopyTo(List<TraceTreeRegistryBase> output)
        {
            if (output == null) throw new ArgumentNullException(nameof(output));
            output.Clear();
            output.AddRange(s_registries);
        }

        /// <summary>
        /// 只通过只读列表接口代理目录，不暴露底层可变集合。
        /// </summary>
        private sealed class RegistryView : IReadOnlyList<TraceTreeRegistryBase>
        {
            public int Count => s_registries.Count;
            public TraceTreeRegistryBase this[int index] => s_registries[index];
            public IEnumerator<TraceTreeRegistryBase> GetEnumerator() => s_registries.GetEnumerator();
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
