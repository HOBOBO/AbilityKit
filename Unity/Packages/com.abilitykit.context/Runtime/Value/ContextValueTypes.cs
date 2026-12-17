using System;

namespace AbilityKit.Context
{
    /// <summary>
    /// 注册表范围内的本地实体引用，由编号和代次区分同一数字编号的不同实例。
    /// </summary>
    public readonly struct ContextEntityReference
    {
        /// <summary>
        /// 标识引用所属的本地注册表实例。
        /// </summary>
        public readonly Guid RegistryId;
        /// <summary>
        /// 注册表内的数字实体编号，可能被重用。
        /// </summary>
        public readonly long EntityId;
        /// <summary>
        /// 本地实体代次，区分编号重用前后的实例。
        /// </summary>
        public readonly long Generation;

        /// <summary>
        /// 原样保存注册表编号、实体编号和代次，不检查实体是否存在。
        /// </summary>
        public ContextEntityReference(Guid registryId, long entityId, long generation)
        {
            RegistryId = registryId;
            EntityId = entityId;
            Generation = generation;
        }

        /// <summary>
        /// 检查注册表身份非空且编号、代次为正；不代表注册表查询一定成功。
        /// </summary>
        public bool IsValid => RegistryId != Guid.Empty && EntityId > 0 && Generation > 0;
    }

    /// <summary>
    /// 描述实体引用校验、实时属性查询或字段读取的结果。
    /// </summary>
    public enum ContextEntityQueryStatus
    {
        /// <summary>
        /// 找到本次请求所需的实体、属性或数据。
        /// </summary>
        Found = 0,
        /// <summary>
        /// 引用本身不符合有效格式。
        /// </summary>
        InvalidReference = 1,
        /// <summary>
        /// 当前注册表中不存在该实体编号。
        /// </summary>
        Unavailable = 2,
        /// <summary>
        /// 注册表身份或实体代次与引用不匹配。
        /// </summary>
        IdentityMismatch = 3,
        /// <summary>
        /// 已定位实体，但没有取得指定属性。
        /// </summary>
        PropertyMissing = 4,
        /// <summary>
        /// 已定位属性，但没有读到指定字段和类型的值。
        /// </summary>
        FieldMissing = 5
    }

    /// <summary>
    /// 封装一次实时读取的状态、实体引用及字段值。
    /// </summary>
    public readonly struct ContextRealtimeValue<T>
    {
        /// <summary>
        /// 实时查询得到的状态码。
        /// </summary>
        public readonly ContextEntityQueryStatus Status;
        /// <summary>
        /// 本次读取使用的实体引用。
        /// </summary>
        public readonly ContextEntityReference Reference;
        /// <summary>
        /// 读取到的值；失败时应查看状态，不以默认值判断成败。
        /// </summary>
        public readonly T Value;
        /// <summary>
        /// 仅当状态为已找到且引用格式有效时返回真。
        /// </summary>
        public bool Found => Status == ContextEntityQueryStatus.Found && Reference.IsValid;

        internal ContextRealtimeValue(ContextEntityQueryStatus status, in ContextEntityReference reference, T value)
        {
            Status = status;
            Reference = reference;
            Value = value;
        }
    }

    /// <summary>
    /// 上下文值来源。
    /// </summary>
    public enum ContextValueSource
    {
        /// <summary>
        /// 尚未定位可用的值来源。
        /// </summary>
        None = 0,
        /// <summary>
        /// 值来自实时实体的属性读取。
        /// </summary>
        Realtime = 1,
        /// <summary>
        /// 值来自明确选择的快照记录。
        /// </summary>
        Snapshot = 2
    }

}
