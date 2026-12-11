using System;

namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 供配置及工具消费的黑板与键声明清单，不保存板值。
    /// </summary>
    [Serializable]
    public sealed class BlackboardSchema
    {
        /// <summary>
        /// 声明清单的格式版本。
        /// </summary>
        public int Version;
        /// <summary>
        /// 清单中登记的键声明。
        /// </summary>
        public BlackboardKeySchemaEntry[] Keys;
        /// <summary>
        /// 清单中登记的板名称映射。
        /// </summary>
        public BlackboardBoardSchemaEntry[] Boards;
    }

    /// <summary>
    /// 可序列化的键元数据条目。
    /// </summary>
    [Serializable]
    public struct BlackboardKeySchemaEntry
    {
        /// <summary>
        /// 用于后续解析的数值标识。
        /// </summary>
        public int Id;
        /// <summary>
        /// 用于配置引用或诊断的一致名称。
        /// </summary>
        public string Name;
        /// <summary>
        /// 键期望的实际存储类型，不表示当前是否有值。
        /// </summary>
        public BlackboardKeyType Type;
        /// <summary>
        /// 声明读取许可；实际值读取由黑板实现提供。
        /// </summary>
        public bool Readable;
        /// <summary>
        /// 声明写入许可；由写入校验入口消费。
        /// </summary>
        public bool Writable;
    }

    /// <summary>
    /// 可序列化的黑板名称与标识映射。
    /// </summary>
    [Serializable]
    public struct BlackboardBoardSchemaEntry
    {
        /// <summary>
        /// 用于后续解析的数值标识。
        /// </summary>
        public int Id;
        /// <summary>
        /// 用于配置引用或诊断的一致名称。
        /// </summary>
        public string Name;
    }
}
