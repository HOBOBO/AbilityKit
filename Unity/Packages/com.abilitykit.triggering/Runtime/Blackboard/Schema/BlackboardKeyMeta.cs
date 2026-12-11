namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 登记用于校验键引用的名称、类型和读写元数据。
    /// </summary>
    public readonly struct BlackboardKeyMeta
    {
        /// <summary>
        /// 用于后续解析的数值标识。
        /// </summary>
        public readonly int Id;
        /// <summary>
        /// 用于配置引用或诊断的一致名称。
        /// </summary>
        public readonly string Name;
        /// <summary>
        /// 键期望的实际存储类型，不表示当前是否有值。
        /// </summary>
        public readonly BlackboardKeyType Type;
        /// <summary>
        /// 声明读取许可；实际值读取由黑板实现提供。
        /// </summary>
        public readonly bool Readable;
        /// <summary>
        /// 声明写入许可；由写入校验入口消费。
        /// </summary>
        public readonly bool Writable;

        /// <summary>
        /// 保存键的声明信息，不创建或写入黑板槽。
        /// </summary>
        public BlackboardKeyMeta(int id, string name, BlackboardKeyType type, bool readable, bool writable)
        {
            Id = id;
            Name = name;
            Type = type;
            Readable = readable;
            Writable = writable;
        }
    }
}
