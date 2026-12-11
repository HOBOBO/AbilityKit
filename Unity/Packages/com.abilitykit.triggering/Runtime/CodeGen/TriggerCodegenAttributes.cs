using System;
using AbilityKit.Core.Markers;

namespace AbilityKit.Triggering.CodeGen
{
    /// <summary>
    /// 为扫描器保存条件类型标记与其实现类型的对应关系，不是运行时函数委托表。
    /// </summary>
    public sealed class TriggerConditionRegistry : KeyedMarkerRegistry<string, TriggerConditionAttribute>
    {
        /// <summary>
        /// 供该类别的扫描入口复用的标记注册表。
        /// </summary>
        public static readonly TriggerConditionRegistry Instance = new();
    }

    /// <summary>
    /// 为扫描器保存动作名称与被发现的实现类型。
    /// </summary>
    public sealed class TriggerActionRegistry : KeyedMarkerRegistry<string, TriggerActionAttribute>
    {
        /// <summary>
        /// 供该类别的扫描入口复用的标记注册表。
        /// </summary>
        public static readonly TriggerActionRegistry Instance = new();
    }

    /// <summary>
    /// 为扫描器保存函数名称与被发现的实现类型。
    /// </summary>
    public sealed class TriggerFunctionRegistry : KeyedMarkerRegistry<string, TriggerFunctionAttribute>
    {
        /// <summary>
        /// 供该类别的扫描入口复用的标记注册表。
        /// </summary>
        public static readonly TriggerFunctionRegistry Instance = new();
    }

    /// <summary>
    /// 将类型声明标记为可发现的条件实现。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class TriggerConditionAttribute : MarkerAttribute
    {
        /// <summary>
        /// 条件扫描注册使用的字符串键。
        /// </summary>
        public string Type { get; }
        /// <summary>
        /// 用于工具界面展示的名称，可与登记键不同。
        /// </summary>
        public string DisplayName { get; set; }

        /// <summary>
        /// 以类型键初始化标记，默认展示名与键相同。
        /// </summary>
        public TriggerConditionAttribute(string type)
        {
            Type = type;
            DisplayName = type;
        }

        /// <summary>
        /// 仅在扫描目标为条件注册表时登记实现类型。
        /// </summary>
        public override void OnScanned(Type implType, IMarkerRegistry registry)
        {
            if (registry is TriggerConditionRegistry r)
            {
                r.Register(Type, implType);
            }
        }
    }

    /// <summary>
    /// 标记动作定义，供工具扫描名称和声明类型。
    /// </summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class TriggerActionAttribute : MarkerAttribute
    {
        /// <summary>
        /// 扫描登记所用的动作键。
        /// </summary>
        public string Name { get; }
        /// <summary>
        /// 用于工具界面展示的名称，可与登记键不同。
        /// </summary>
        public string DisplayName { get; set; }

        /// <summary>
        /// 以动作名称初始化标记；不直接绑定动作委托。
        /// </summary>
        public TriggerActionAttribute(string name)
        {
            Name = name;
            DisplayName = name;
        }

        /// <summary>
        /// 仅在扫描目标为动作注册表时登记实现类型。
        /// </summary>
        public override void OnScanned(Type implType, IMarkerRegistry registry)
        {
            if (registry is TriggerActionRegistry r)
            {
                r.Register(Name, implType);
            }
        }
    }

    /// <summary>
    /// 标记函数定义，供工具扫描名称和声明类型。
    /// </summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class TriggerFunctionAttribute : MarkerAttribute
    {
        /// <summary>
        /// 扫描登记所用的函数键。
        /// </summary>
        public string Name { get; }
        /// <summary>
        /// 用于工具界面展示的名称，可与登记键不同。
        /// </summary>
        public string DisplayName { get; set; }

        /// <summary>
        /// 以函数名称初始化标记；不直接绑定函数委托。
        /// </summary>
        public TriggerFunctionAttribute(string name)
        {
            Name = name;
            DisplayName = name;
        }

        /// <summary>
        /// 仅在扫描目标为函数注册表时登记实现类型。
        /// </summary>
        public override void OnScanned(Type implType, IMarkerRegistry registry)
        {
            if (registry is TriggerFunctionRegistry r)
            {
                r.Register(Name, implType);
            }
        }
    }

    /// <summary>
    /// 为动作或函数声明配置参数的顺序、类型及允许来源。
    /// </summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class TriggerParamAttribute : Attribute
    {
        /// <summary>
        /// 参数位置索引，用于按签名排列参数。
        /// </summary>
        public int Index { get; }
        /// <summary>
        /// 供配置和工具展示的参数名。
        /// </summary>
        public string Name { get; }
        /// <summary>
        /// 声明参数应按哪种值类型处理。
        /// </summary>
        public ETriggerParamType Type { get; }
        /// <summary>
        /// 允许给参数绑定的数据来源位集合。
        /// </summary>
        public ETriggerParamSource AllowedSources { get; }

        /// <summary>
        /// 保存参数元数据；简单重载默认使用整型常量。
        /// </summary>
        public TriggerParamAttribute(int index, string name)
        {
            Index = index;
            Name = name;
            Type = ETriggerParamType.Int;
            AllowedSources = ETriggerParamSource.Const;
        }

        /// <summary>
        /// 保存参数元数据；简单重载默认使用整型常量。
        /// </summary>
        public TriggerParamAttribute(int index, string name, ETriggerParamType type, ETriggerParamSource allowedSources)
        {
            Index = index;
            Name = name;
            Type = type;
            AllowedSources = allowedSources;
        }
    }

    /// <summary>
    /// 为字段或属性声明可发现的事件载荷成员。
    /// </summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
    public sealed class TriggerPayloadFieldAttribute : Attribute
    {
        /// <summary>
        /// 用于配置引用载荷字段的名称。
        /// </summary>
        public string Name { get; }
        /// <summary>
        /// 用于工具界面展示的名称，可与登记键不同。
        /// </summary>
        public string DisplayName { get; set; }

        /// <summary>
        /// 保存字段名并用它初始化展示名，不读取载荷实例。
        /// </summary>
        public TriggerPayloadFieldAttribute(string name)
        {
            Name = name;
            DisplayName = name;
        }
    }
}
