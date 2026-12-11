using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Runtime.Executable
{
    /// <summary>
    /// 可选值包装器
    /// </summary>
    /// <typeparam name="T">值类型</typeparam>
    [Serializable]
    public struct Optional<T> where T : struct
    {
        /// <summary>
        /// 显式设置时保存的值；使用前应检查是否有值。
        /// </summary>
        public T Value;
        /// <summary>
        /// 区分未提供与明确提供类型默认值。
        /// </summary>
        public bool HasValue;

        /// <summary>
        /// 包装给定值并标记为存在。
        /// </summary>
        public Optional(T value)
        {
            Value = value;
            HasValue = true;
        }

        /// <summary>
        /// 表示未给定该配置项的默认包装值。
        /// </summary>
        public static Optional<T> None => default;
        /// <summary>
        /// 把给定值包装为已明确提供的配置项。
        /// </summary>
        public static Optional<T> Some(T value) => new Optional<T>(value);
        /// <summary>
        /// 已提供时取保存值，否则使用给定默认值。
        /// </summary>
        public T GetValueOrDefault(T defaultValue = default) => HasValue ? Value : defaultValue;
    }

    /// <summary>
    /// 可序列化的行为配置
    /// </summary>
    [Serializable]
    public class ExecutableConfig
    {
        /// <summary>
        /// 可选的兼容节点或条件类型标识，用于选择转换策略。
        /// </summary>
        public int TypeId;
        /// <summary>
        /// 用于匹配旧式配置类型的名称。
        /// </summary>
        public string TypeName;
        /// <summary>
        /// 按配置顺序保存待转换子节点。
        /// </summary>
        public List<ExecutableConfig> Children;
        /// <summary>
        /// 用于装配条件分支的可选条件描述。
        /// </summary>
        public ConditionConfig Condition;
        /// <summary>
        /// 动作类型节点携带的调用描述。
        /// </summary>
        public Optional<ActionCallConfig> ActionCall;
        /// <summary>
        /// 需要调度包装时使用的设置。
        /// </summary>
        public ScheduleConfig Schedule;
        /// <summary>
        /// 延迟节点的可选参数描述。
        /// </summary>
        public Optional<DelayConfig> Delay;
        /// <summary>
        /// 多路选择节点的可选选择器及分支表。
        /// </summary>
        public SwitchConfig Switch;
        /// <summary>
        /// 扩展策略可读取的额外浮点参数表。
        /// </summary>
        public Dictionary<string, float> FloatParams;
        /// <summary>
        /// 扩展策略可读取的额外文本参数表。
        /// </summary>
        public Dictionary<string, string> StringParams;
    }

    /// <summary>
    /// 可序列化的条件配置
    /// </summary>
    [Serializable]
    public class ConditionConfig
    {
        /// <summary>
        /// 可选的兼容节点或条件类型标识，用于选择转换策略。
        /// </summary>
        public int TypeId;
        /// <summary>
        /// 用于匹配旧式配置类型的名称。
        /// </summary>
        public string TypeName;
        /// <summary>
        /// 以载荷为比较来源时要读取的字段标识。
        /// </summary>
        public int FieldId;
        /// <summary>
        /// 待转换为比较关系的配置文本。
        /// </summary>
        public string CompareOp;
        /// <summary>
        /// 载荷比较使用的右侧值描述。
        /// </summary>
        public NumericValueRefDto CompareValue;
        /// <summary>
        /// 表示反转载荷比较结果。
        /// </summary>
        public bool Negate;
        /// <summary>
        /// 兼容数值比较的左侧引用。
        /// </summary>
        public NumericValueRefDto Left;
        /// <summary>
        /// 兼容数值比较的右侧引用。
        /// </summary>
        public NumericValueRefDto Right;
        /// <summary>
        /// 组合条件包含的子条件描述。
        /// </summary>
        public List<ConditionConfig> Children;
        /// <summary>
        /// 描述子条件应按全部通过还是任一通过组合。
        /// </summary>
        public string Combinator;
    }

    /// <summary>
    /// 可序列化的 Action 调用配置
    /// </summary>
    [Serializable]
    public struct ActionCallConfig
    {
        /// <summary>
        /// 供转换器查找动作委托的数值标识。
        /// </summary>
        public int ActionId;
        /// <summary>
        /// 用于选择动作委托签名的位置参数个数。
        /// </summary>
        public int Arity;
        /// <summary>
        /// 第一个位置参数的序列化引用。
        /// </summary>
        public NumericValueRefDto Arg0;
        /// <summary>
        /// 第二个位置参数的序列化引用。
        /// </summary>
        public NumericValueRefDto Arg1;
    }

    /// <summary>
    /// 可序列化的调度行为配置
    /// </summary>
    [Serializable]
    public struct ScheduleConfig
    {
        /// <summary>
        /// 决定兼容包装类别的调度模式文本。
        /// </summary>
        public string ScheduleMode;
        /// <summary>
        /// 配置的延迟或持续时间，单位为毫秒。
        /// </summary>
        public float DurationMs;
        /// <summary>
        /// 配置的周期毫秒数。
        /// </summary>
        public float PeriodMs;
        /// <summary>
        /// 携带期望执行次数；能否应用取决于转换策略与宿主。
        /// </summary>
        public int MaxExecutions;
        /// <summary>
        /// 留给扩展调度策略解释的目标描述。
        /// </summary>
        public string Target;
        /// <summary>
        /// 留给扩展策略处理的修饰器配置列表。
        /// </summary>
        public List<ModifierDataConfig> Modifiers;
        /// <summary>
        /// 面向扩展的投射物资源名称；DTO 不加载资源。
        /// </summary>
        public string ProjectilePrefab;
        /// <summary>
        /// 面向扩展的投射物速度配置，运行语义由消费方定义。
        /// </summary>
        public float ProjectileSpeed;
        /// <summary>
        /// 面向扩展的投射物最大距离配置。
        /// </summary>
        public float ProjectileMaxDistance;
        /// <summary>
        /// 供调度包装使用的中断许可配置。
        /// </summary>
        public bool CanBeInterrupted;
    }

    /// <summary>
    /// 可序列化的延迟配置
    /// </summary>
    [Serializable]
    public struct DelayConfig
    {
        /// <summary>
        /// 声明延迟的毫秒值，不是当前等待进度。
        /// </summary>
        public float DelayMs;
    }

    /// <summary>
    /// 可序列化的 Switch 配置
    /// </summary>
    [Serializable]
    public class SwitchConfig
    {
        /// <summary>
        /// 兼容转换器用于解析选择值的配置文本。
        /// </summary>
        public string ValueSelector;
        /// <summary>
        /// 可匹配的分支值及其子节点配置。
        /// </summary>
        public List<SwitchCaseConfig> Cases;
        /// <summary>
        /// 没有匹配候选时采用的可选节点配置。
        /// </summary>
        public ExecutableConfig DefaultCase;
    }

    /// <summary>
    /// 可序列化的 Switch Case 配置
    /// </summary>
    [Serializable]
    public struct SwitchCaseConfig
    {
        /// <summary>
        /// 用于匹配选择结果的整数值。
        /// </summary>
        public int Value;
        /// <summary>
        /// 匹配后执行的分支节点配置。
        /// </summary>
        public ExecutableConfig Body;
    }

    /// <summary>
    /// 可序列化的修改器数据配置
    /// </summary>
    [Serializable]
    public struct ModifierDataConfig
    {
        /// <summary>
        /// 扩展修饰器用于识别目标属性的键。
        /// </summary>
        public string Key;
        /// <summary>
        /// 传给修饰器消费方的浮点参数。
        /// </summary>
        public float Value;
        /// <summary>
        /// 交给扩展解释的修饰方式标识。
        /// </summary>
        public string ModifierType;
    }

    /// <summary>
    /// 可序列化的数值引用 DTO
    /// </summary>
    [Serializable]
    public struct NumericValueRefDto
    {
        /// <summary>
        /// 指定由转换器读取的数值来源类别。
        /// </summary>
        public string Kind;
        /// <summary>
        /// 常量来源携带的数值。
        /// </summary>
        public double ConstValue;
        /// <summary>
        /// 黑板来源携带的板标识。
        /// </summary>
        public int BoardId;
        /// <summary>
        /// 黑板来源携带的键标识。
        /// </summary>
        public int KeyId;
        /// <summary>
        /// 载荷来源携带的字段标识。
        /// </summary>
        public int FieldId;
        /// <summary>
        /// 变量来源携带的域标识。
        /// </summary>
        public string DomainId;
        /// <summary>
        /// 变量来源交由域解释的局部键。
        /// </summary>
        public string Key;
        /// <summary>
        /// 表达式来源保留的源码文本。
        /// </summary>
        public string ExprText;
        /// <summary>
        /// 标记该引用是否必须成功解析。
        /// </summary>
        public bool Required;
        /// <summary>
        /// 区分明确指定回退值与未配置回退。
        /// </summary>
        public bool HasFallback;
        /// <summary>
        /// 启用回退时传给运行时引用的数值。
        /// </summary>
        public double FallbackValue;
        /// <summary>
        /// 是否携带单独的结果下界。
        /// </summary>
        public bool HasMin;
        /// <summary>
        /// 启用下界时使用的数值。
        /// </summary>
        public double MinValue;
        /// <summary>
        /// 是否携带单独的结果上界。
        /// </summary>
        public bool HasMax;
        /// <summary>
        /// 启用上界时使用的数值。
        /// </summary>
        public double MaxValue;
        /// <summary>
        /// 是否显式提供求值缩放系数。
        /// </summary>
        public bool HasScale;
        /// <summary>
        /// 启用缩放时传递的乘法系数。
        /// </summary>
        public double Scale;
        /// <summary>
        /// 传给运行时引用的加法偏移。
        /// </summary>
        public double Offset;
        /// <summary>
        /// 供来源诊断显示的标签。
        /// </summary>
        public string Label;
        /// <summary>
        /// 附带的作用域说明，不直接查找作用域实例。
        /// </summary>
        public string Scope;
        /// <summary>
        /// 检查是否指定来源类别；不验证其余字段是否合法。
        /// </summary>
        public bool HasValue => !string.IsNullOrEmpty(Kind);
    }
}
