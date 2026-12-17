using System;
using System.Collections.Generic;

namespace AbilityKit.Context
{
    /// <summary>
    /// 提供受管快照的只读查询和旧式最新视图，不负责采集或恢复状态。
    /// </summary>
    public interface IContextSnapshotReader
    {
        /// <summary>
        /// 返回当前仍保留的受管历史记录数。
        /// </summary>
        int HistoryCount { get; }
        /// <summary>
        /// 返回已登记的载荷类型描述集合。
        /// </summary>
        IReadOnlyList<ContextSnapshotType> GetSnapshotTypes();
        /// <summary>
        /// 校验存储实例、快照编号和实体代次，成功时输出对应记录。
        /// </summary>
        ContextSnapshotQueryStatus Query(in ContextSnapshotReference reference, out ContextSnapshotRecord record);
        /// <summary>
        /// 查询指定快照并按期望的载荷类型读取命名字段，失败时通过状态说明原因。
        /// </summary>
        ContextSnapshotValue<TValue> ReadSnapshot<TSnapshot, TValue>(in ContextSnapshotReference reference, string key)
            where TSnapshot : IImmutableContextSnapshot;
        /// <summary>
        /// 返回指定实体与代次的现存历史，不包含已裁剪记录。
        /// </summary>
        IReadOnlyList<ContextSnapshotRecord> GetHistory(long entityId, long generation);
        /// <summary>
        /// 查找该实体代次下最近保存且符合载荷类型和可选采集类别的记录。
        /// </summary>
        bool TryGetLatest<T>(long entityId, long generation, string kind, out ContextSnapshotRecord record)
            where T : IImmutableContextSnapshot;
        /// <summary>
        /// 按实体编号读取最新视图；该入口不校验实体代次。
        /// </summary>
        bool TryGetRecord(long entityId, out ContextSnapshotRecord record);
    }

    /// <summary>
    /// 区分载荷登记用途；标记本身不会触发自动采集或恢复。
    /// </summary>
    public enum ContextSnapshotPurpose
    {
        /// <summary>
        /// 载荷用于观测和诊断。
        /// </summary>
        Observation = 0,
        /// <summary>
        /// 载荷登记为恢复用途；应用恢复仍由调用方负责。
        /// </summary>
        Recovery = 1
    }

    /// <summary>
    /// 描述查询快照或读取快照字段的结果。
    /// </summary>
    public enum ContextSnapshotQueryStatus
    {
        /// <summary>
        /// 找到符合本次查询条件的记录或字段。
        /// </summary>
        Found = 0,
        /// <summary>
        /// 引用缺少有效存储身份或正数编号。
        /// </summary>
        InvalidReference = 1,
        /// <summary>
        /// 当前存储尚未分配请求中的快照编号。
        /// </summary>
        NotCaptured = 2,
        /// <summary>
        /// 快照编号曾处于分配范围内，但记录当前不可用。
        /// </summary>
        Unavailable = 3,
        /// <summary>
        /// 存储身份、实体编号或代次与记录不一致。
        /// </summary>
        IdentityMismatch = 4,
        /// <summary>
        /// 记录的载荷不兼容请求的快照类型。
        /// </summary>
        TypeMismatch = 5,
        /// <summary>
        /// 字段键为空，或载荷不能按所请求的字段类型读取该键。
        /// </summary>
        FieldMissing = 6
    }

    /// <summary>
    /// 存储实例范围内的快照引用；实体代次由逻辑所有者提供，不能从快照版本推断。
    /// </summary>
    public readonly struct ContextSnapshotReference
    {
        /// <summary>
        /// 快照所属的本地存储实例身份。
        /// </summary>
        public readonly Guid StorageId;
        /// <summary>
        /// 由存储分配的快照编号，不是业务版本或模拟帧。
        /// </summary>
        public readonly long SnapshotId;
        /// <summary>
        /// 被采集的实体编号。
        /// </summary>
        public readonly long EntityId;
        /// <summary>
        /// 采集时显式提供的实体代次，用于区分复用的实体编号。
        /// </summary>
        public readonly long Generation;

        /// <summary>
        /// 保存给定的快照身份字段，构造时不查询存储。
        /// </summary>
        public ContextSnapshotReference(Guid storageId, long snapshotId, long entityId, long generation)
        {
            StorageId = storageId;
            SnapshotId = snapshotId;
            EntityId = entityId;
            Generation = generation;
        }

        /// <summary>
        /// 检查非空存储身份及正数编号；不保证记录仍保留。
        /// </summary>
        public bool IsValid => StorageId != Guid.Empty && SnapshotId > 0 && EntityId > 0 && Generation > 0;
    }

    /// <summary>
    /// 保存调用方提供的采集元数据，与不可变载荷一同入库。
    /// </summary>
    public readonly struct ContextSnapshotCapture
    {
        /// <summary>
        /// 被采集实体的正数代次。
        /// </summary>
        public readonly long Generation;
        /// <summary>
        /// 调用方提供的非负采集帧，保存时须与载荷帧一致。
        /// </summary>
        public readonly int Frame;
        /// <summary>
        /// 非空白采集类别，可用于筛选历史记录。
        /// </summary>
        public readonly string Kind;
        /// <summary>
        /// 采集时实体是否已销毁，不要求修改载荷对象。
        /// </summary>
        public readonly bool IsDestroyed;

        /// <summary>
        /// 验证代次为正、帧号非负且类别非空白后保存采集元数据。
        /// </summary>
        public ContextSnapshotCapture(long generation, int frame, string kind, bool isDestroyed = false)
        {
            if (generation <= 0) throw new ArgumentOutOfRangeException(nameof(generation));
            if (frame < 0) throw new ArgumentOutOfRangeException(nameof(frame));
            if (string.IsNullOrWhiteSpace(kind)) throw new ArgumentException("Capture kind is required.", nameof(kind));
            Generation = generation;
            Frame = frame;
            Kind = kind;
            IsDestroyed = isDestroyed;
        }
    }

    /// <summary>
    /// 保存受管快照载荷的登记信息，用于保存与诊断。
    /// </summary>
    public sealed class ContextSnapshotType
    {
        /// <summary>
        /// 对应的具体 CLR 载荷类型。
        /// </summary>
        public Type PayloadType { get; }
        /// <summary>
        /// 调用方登记的稳定类型标识，同一存储中不得重复。
        /// </summary>
        public string TypeId { get; }
        /// <summary>
        /// 登记时指定的正数模式版本，不是记录的业务版本。
        /// </summary>
        public int SchemaVersion { get; }
        /// <summary>
        /// 登记用途，由记录携带，不负责执行恢复。
        /// </summary>
        public ContextSnapshotPurpose Purpose { get; }

        internal ContextSnapshotType(Type payloadType, string typeId, int schemaVersion, ContextSnapshotPurpose purpose)
        {
            PayloadType = payloadType;
            TypeId = typeId;
            SchemaVersion = schemaVersion;
            Purpose = purpose;
        }
    }

    /// <summary>
    /// 封装快照字段读取的状态、记录与值；读取失败时值为默认值。
    /// </summary>
    public readonly struct ContextSnapshotValue<T>
    {
        /// <summary>
        /// 返回快照或字段查询状态。
        /// </summary>
        public readonly ContextSnapshotQueryStatus Status;
        /// <summary>
        /// 携带已定位的记录；未定位时为默认记录。
        /// </summary>
        public readonly ContextSnapshotRecord Record;
        /// <summary>
        /// 返回读取到的字段值；应结合状态区分真实默认值与读取失败。
        /// </summary>
        public readonly T Value;
        /// <summary>
        /// 表示记录与字段都已找到，不要求字段值非空。
        /// </summary>
        public bool Found => Status == ContextSnapshotQueryStatus.Found;

        internal ContextSnapshotValue(ContextSnapshotQueryStatus status, ContextSnapshotRecord record, T value)
        {
            Status = status;
            Record = record;
            Value = value;
        }
    }
}
