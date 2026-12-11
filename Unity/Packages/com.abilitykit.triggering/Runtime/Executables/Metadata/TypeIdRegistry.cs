using System;

namespace AbilityKit.Triggering.Runtime.Executable
{
    /// <summary>
    /// 供兼容执行配置与条件扫描共享的保留类型标识清单。
    /// </summary>
    public static class TypeIdRegistry
    {
        /// <summary>
        /// 旧式执行节点的内置类型标识。
        /// </summary>
        public static class Executable
        {
            /// <summary>
            /// 顺序遍历节点的配置标识。
            /// </summary>
            public const int Sequence = 1001;
            /// <summary>
            /// 候选选择节点的配置标识。
            /// </summary>
            public const int Selector = 1002;
            /// <summary>
            /// 并列子节点组合的配置标识。
            /// </summary>
            public const int Parallel = 1003;
            /// <summary>
            /// 单条件分支节点的配置标识。
            /// </summary>
            public const int If = 1004;
            /// <summary>
            /// 多条件及默认分支节点的配置标识。
            /// </summary>
            public const int IfElse = 1005;
            /// <summary>
            /// 多路索引选择节点的配置标识。
            /// </summary>
            public const int Switch = 1006;
            /// <summary>
            /// 固定次数循环节点的配置标识。
            /// </summary>
            public const int Repeat = 1007;
            /// <summary>
            /// 按执行结果迭代节点的配置标识。
            /// </summary>
            public const int Until = 1008;
            /// <summary>
            /// 定时包装节点的配置标识。
            /// </summary>
            public const int Timed = 1009;
            /// <summary>
            /// 周期包装节点的配置标识。
            /// </summary>
            public const int Periodic = 1010;
            /// <summary>
            /// 外部推进包装节点的配置标识。
            /// </summary>
            public const int External = 1011;
            /// <summary>
            /// 已绑定动作调用叶子的配置标识。
            /// </summary>
            public const int ActionCall = 1012;
            /// <summary>
            /// 延迟描述叶子的配置标识。
            /// </summary>
            public const int Delay = 1013;
            /// <summary>
            /// 随机选择节点的配置标识。
            /// </summary>
            public const int RandomSelector = 1014;
        }

        /// <summary>
        /// 旧式条件节点的内置类型标识。
        /// </summary>
        public static class Condition
        {
            /// <summary>
            /// 通用多条件组合的配置标识。
            /// </summary>
            public const int Multi = 2001;
            /// <summary>
            /// 逻辑反转条件的配置标识。
            /// </summary>
            public const int Not = 2002;
            /// <summary>
            /// 要求全部条件通过的配置标识。
            /// </summary>
            public const int And = 2003;
            /// <summary>
            /// 允许任一条件通过的配置标识。
            /// </summary>
            public const int Or = 2004;
            /// <summary>
            /// 比较两个数值引用的配置标识。
            /// </summary>
            public const int NumericCompare = 2005;
            /// <summary>
            /// 进行载荷字段比较的配置标识。
            /// </summary>
            public const int PayloadCompare = 2006;
            /// <summary>
            /// 固定布尔结果条件的配置标识。
            /// </summary>
            public const int Const = 2008;
        }
    }

    /// <summary>
    /// 声明兼容执行器的序列化类型标识及默认调度元数据。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
    public sealed class ExecutableTypeIdAttribute : Attribute
    {
        /// <summary>
        /// 供旧式配置匹配此类型的数字键。
        /// </summary>
        public int TypeId { get; }
        /// <summary>
        /// 供配置和诊断识别此类型的名称。
        /// </summary>
        public string TypeName { get; }
        /// <summary>
        /// 声明该类型支持组合子节点。
        /// </summary>
        public bool IsComposite { get; }
        /// <summary>
        /// 声明该类型提供调度包装，不表示任务已登记。
        /// </summary>
        public bool IsScheduled { get; }
        /// <summary>
        /// 旧式配置默认时长，单位为毫秒。
        /// </summary>
        public float DefaultDurationMs { get; }
        /// <summary>
        /// 旧式配置默认周期，单位为毫秒。
        /// </summary>
        public float DefaultPeriodMs { get; }

        /// <summary>
        /// 保存用于识别类型的固定标识、名称及特征标志。
        /// </summary>
        public ExecutableTypeIdAttribute(int typeId, string typeName, bool isComposite = false, bool isScheduled = false, float defaultDurationMs = 0f, float defaultPeriodMs = 0f)
        {
            TypeId = typeId;
            TypeName = typeName;
            IsComposite = isComposite;
            IsScheduled = isScheduled;
            DefaultDurationMs = defaultDurationMs;
            DefaultPeriodMs = defaultPeriodMs;
        }
    }

    /// <summary>
    /// 声明兼容条件的类型标识与可读名称。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
    public sealed class ConditionTypeIdAttribute : Attribute
    {
        /// <summary>
        /// 供旧式配置匹配此类型的数字键。
        /// </summary>
        public int TypeId { get; }
        /// <summary>
        /// 供配置和诊断识别此类型的名称。
        /// </summary>
        public string TypeName { get; }

        /// <summary>
        /// 保存条件类型标识和配置名称，不构造条件实例。
        /// </summary>
        public ConditionTypeIdAttribute(int typeId, string typeName)
        {
            TypeId = typeId;
            TypeName = typeName;
        }
    }

}
