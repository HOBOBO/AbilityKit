namespace AbilityKit.Context
{
    /// <summary>
    /// 快照接口
    /// 实体瞬时状态的基础身份；受管不可变载荷使用 IImmutableContextSnapshot。
    /// </summary>
    public interface IContextSnapshot
    {
        /// <summary>
        /// 快照载荷所属的实体编号。
        /// </summary>
        long EntityId { get; }
        /// <summary>
        /// 载荷创建时记录的 Unix 毫秒时间，不等于存储写入时间。
        /// </summary>
        long CreatedAtMs { get; }
    }

    /// <summary>
    /// 为基础快照补充业务版本和采集帧。
    /// </summary>
    public interface IVersionedContextSnapshot : IContextSnapshot
    {
        /// <summary>
        /// 载荷提供的业务版本，与本地快照编号无关。
        /// </summary>
        long Version { get; }
        /// <summary>
        /// 载荷所属的采集帧；受管保存要求与捕获元数据一致。
        /// </summary>
        int Frame { get; }
    }

    /// <summary>
    /// 与运行时对象分离的不可变载荷；构造后不得改动或暴露可变运行时引用。
    /// 由载荷暴露的集合也必须不可变，存储不会替实现方复制内容。
    /// </summary>
    public interface IImmutableContextSnapshot : IVersionedContextSnapshot, IContextValueProvider
    {
    }

    /// <summary>
    /// 保存快照载荷和入库元数据，兼容旧式最新视图与受管历史。
    /// </summary>
    public readonly struct ContextSnapshotRecord
    {
        /// <summary>
        /// 保存快照载荷引用，不是对对象的深拷贝。
        /// </summary>
        public readonly IContextSnapshot Snapshot;
        /// <summary>
        /// 保存记录时采用的业务版本。
        /// </summary>
        public readonly long Version;
        /// <summary>
        /// 保存记录时采用的采集帧。
        /// </summary>
        public readonly int Frame;
        /// <summary>
        /// 存储接收记录时的 Unix 毫秒时间。
        /// </summary>
        public readonly long SavedAtMs;
        /// <summary>
        /// 受管记录的本地精确引用，旧式记录使用默认引用。
        /// </summary>
        public readonly ContextSnapshotReference Reference;
        /// <summary>
        /// 登记的受管载荷类型标识；旧式记录为空引用。
        /// </summary>
        public readonly string TypeId;
        /// <summary>
        /// 登记的模式版本；旧式记录为零。
        /// </summary>
        public readonly int SchemaVersion;
        /// <summary>
        /// 载荷登记用途；旧式记录默认为观测。
        /// </summary>
        public readonly ContextSnapshotPurpose Purpose;
        /// <summary>
        /// 受管快照的采集类别；旧式记录为空引用。
        /// </summary>
        public readonly string Kind;
        /// <summary>
        /// 记录生成时采集的销毁标志，不修改载荷。
        /// </summary>
        public readonly bool IsDestroyed;

        /// <summary>
        /// 构造旧式记录，保留载荷引用，并从支持销毁标记的载荷读取当前标志。
        /// </summary>
        public ContextSnapshotRecord(IContextSnapshot snapshot, long version, int frame, long savedAtMs)
            : this(snapshot, version, frame, savedAtMs, default, null, 0, ContextSnapshotPurpose.Observation, null,
                snapshot is IDestroyableSnapshot destroyable && destroyable.IsDestroyed)
        {
        }

        internal ContextSnapshotRecord(IContextSnapshot snapshot, long version, int frame, long savedAtMs,
            ContextSnapshotReference reference, string typeId, int schemaVersion,
            ContextSnapshotPurpose purpose, string kind, bool isDestroyed)
        {
            Snapshot = snapshot;
            Version = version;
            Frame = frame;
            SavedAtMs = savedAtMs;
            Reference = reference;
            TypeId = typeId;
            SchemaVersion = schemaVersion;
            Purpose = purpose;
            Kind = kind;
            IsDestroyed = isDestroyed;
        }

        /// <summary>
        /// 返回载荷的实体编号，空载荷返回零。
        /// </summary>
        public long EntityId => Snapshot?.EntityId ?? 0;
        /// <summary>
        /// 表示记录含有载荷，不检验历史是否仍在存储中。
        /// </summary>
        public bool IsValid => Snapshot != null;
        /// <summary>
        /// 表示记录带有格式有效的受管引用，不检验引用是否仍可查。
        /// </summary>
        public bool IsManaged => Reference.IsValid;
    }
}
