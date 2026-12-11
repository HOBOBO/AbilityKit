namespace AbilityKit.Triggering.Blackboard
{
    /// <summary>
    /// 描述键声明的值类型和读写许可；声明与数据是否存在无关。
    /// </summary>
    public readonly struct BlackboardKeySchema
    {
        /// <summary>
        /// 键声明要求的值类型。
        /// </summary>
        public readonly BlackboardKeyType Type;
        /// <summary>
        /// 供校验入口检查的读取许可。
        /// </summary>
        public readonly bool CanRead;
        /// <summary>
        /// 供校验入口检查的写入许可。
        /// </summary>
        public readonly bool CanWrite;

        /// <summary>
        /// 记录声明类型与权限，不分配存储槽。
        /// </summary>
        public BlackboardKeySchema(BlackboardKeyType type, bool canRead, bool canWrite)
        {
            Type = type;
            CanRead = canRead;
            CanWrite = canWrite;
        }
    }

    /// <summary>
    /// 提供黑板键声明查询，不要求声明中的键已有值。
    /// </summary>
    public interface IBlackboardSchema
    {
        /// <summary>
        /// 读取指定键的声明，未声明时返回 false。
        /// </summary>
        bool TryGetKeySchema(int keyId, out BlackboardKeySchema schema);
    }

    /// <summary>
    /// 供运行时黑板显式选择支持由类型化动作输出声明键。
    /// 由静态配置确定键的黑板只需要提供声明查询，不应借此扩展键集合。
    /// </summary>
    public interface IDynamicBlackboardSchema : IBlackboardSchema
    {
        /// <summary>
        /// 尝试登记类型化动作输出所需的键声明；不写入动作结果值。
        /// </summary>
        bool TryDefineKey(int keyId, BlackboardKeyType type, bool canRead = true, bool canWrite = true);
    }

    /// <summary>
    /// 按键读写黑板值的基础接口。键声明、写入许可与跨类型读取由实现或上层契约规定。
    /// </summary>
    public interface IBlackboard
    {
        /// <summary>
        /// 尝试按整数读取；用返回值区分未命中与零值。
        /// </summary>
        bool TryGetInt(int keyId, out int value);
        /// <summary>
        /// 为指定键写入整数值。
        /// </summary>
        void SetInt(int keyId, int value);

        /// <summary>
        /// 尝试按布尔值读取；用返回值区分未命中与 false 值。
        /// </summary>
        bool TryGetBool(int keyId, out bool value);
        /// <summary>
        /// 为指定键写入布尔值。
        /// </summary>
        void SetBool(int keyId, bool value);

        /// <summary>
        /// 尝试按单精度浮点数读取。
        /// </summary>
        bool TryGetFloat(int keyId, out float value);
        /// <summary>
        /// 为指定键写入单精度浮点数。
        /// </summary>
        void SetFloat(int keyId, float value);

        /// <summary>
        /// 尝试按双精度浮点数读取；实现可以兼容其他数值类型。
        /// </summary>
        bool TryGetDouble(int keyId, out double value);
        /// <summary>
        /// 为指定键写入双精度浮点数。
        /// </summary>
        void SetDouble(int keyId, double value);

        /// <summary>
        /// 尝试按字符串读取；以返回值判断键是否读到。
        /// </summary>
        bool TryGetString(int keyId, out string value);
        /// <summary>
        /// 为指定键写入字符串值。
        /// </summary>
        void SetString(int keyId, string value);
    }
}
