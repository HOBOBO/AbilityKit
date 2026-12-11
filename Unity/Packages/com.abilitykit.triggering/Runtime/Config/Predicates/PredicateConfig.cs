using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime.Config.Values;

namespace AbilityKit.Triggering.Runtime.Config.Predicates
{
    /// <summary>
    /// 函数条件配置（静态配置数据）
    /// </summary>
    [Serializable]
    public class FunctionPredicateConfig : IPredicateConfig
    {
        /// <summary>
        /// 标识通过函数委托求值的条件。
        /// </summary>
        public EPredicateKind Kind => EPredicateKind.Function;
        /// <summary>
        /// 函数条件始终需要处理，即使函数尚未注册。
        /// </summary>
        public bool IsEmpty => false;

        /// <summary>
        /// 求值前查找函数委托所用的标识。
        /// </summary>
        public FunctionId FunctionId { get; set; }
        /// <summary>
        /// 传给函数的数值参数个数。
        /// </summary>
        public byte Arity { get; set; }
        /// <summary>
        /// 使用至少一个参数时求值的第一项。
        /// </summary>
        public ValueRefConfig Arg0 { get; set; }
        /// <summary>
        /// 使用两个参数时求值的第二项。
        /// </summary>
        public ValueRefConfig Arg1 { get; set; }
    }

    /// <summary>
    /// 表达式条件配置（静态配置数据）
    /// </summary>
    [Serializable]
    public class ExpressionPredicateConfig : IPredicateConfig
    {
        /// <summary>
        /// 标识由节点序列描述的条件。
        /// </summary>
        public EPredicateKind Kind => EPredicateKind.Expression;
        /// <summary>
        /// 没有节点时为缺省条件。
        /// </summary>
        public bool IsEmpty => Nodes == null || Nodes.Count == 0;

        /// <summary>
        /// 按表达式求值次序保存节点；不是运行时值栈。
        /// </summary>
        public List<BoolExprNodeConfig> Nodes { get; set; }
    }

    /// <summary>
    /// 布尔表达式节点配置（静态配置数据）
    /// </summary>
    [Serializable]
    public struct BoolExprNodeConfig
    {
        /// <summary>
        /// 决定当前节点解释为操作数、比较还是逻辑操作。
        /// </summary>
        public EBoolExprNodeKind Kind { get; set; }
        /// <summary>
        /// 仅在布尔常量节点中作为求值结果。
        /// </summary>
        public bool ConstValue { get; set; }
        /// <summary>
        /// 数值比较节点采用的比较运算。
        /// </summary>
        public ECompareOp CompareOp { get; set; }
        /// <summary>
        /// 数值比较的左侧引用。
        /// </summary>
        public ValueRefConfig Left { get; set; }
        /// <summary>
        /// 数值比较的右侧引用。
        /// </summary>
        public ValueRefConfig Right { get; set; }
    }

    /*
     * 内建条件配置
     */

    /// <summary>
    /// 距离检查条件配置（静态配置数据）
    /// 
    /// 使用方式：
    /// 1. SourceKey 和 TargetKey 指定位置来源（"position", "target", "caster"）
    /// 2. 通过 MaxDistance/MinDistance 指定距离范围
    /// 3. 通过 Op 指定比较操作
    /// </summary>
    [Serializable]
    public class DistanceCheckPredicateConfig : IPredicateConfig
    {
        /// <summary>
        /// 标识距离检查配置，由转换器选择对应路径。
        /// </summary>
        public EPredicateKind Kind => EPredicateKind.DistanceCheck;
        /// <summary>
        /// 距离检查配置不是缺省条件。
        /// </summary>
        public bool IsEmpty => false;

        /// <summary>
        /// 源位置键（默认为 "position" 或 "caster"）
        /// </summary>
        public string SourceKey { get; set; } = "position";

        /// <summary>
        /// 目标位置键（默认为 "target" 或从 Target 获取）
        /// </summary>
        public string TargetKey { get; set; } = "target";

        /// <summary>
        /// 最小距离（包含）
        /// </summary>
        public float MinDistance { get; set; } = 0;

        /// <summary>
        /// 最大距离（包含）
        /// </summary>
        public float MaxDistance { get; set; } = float.MaxValue;

        /// <summary>
        /// 比较操作符
        /// </summary>
        public EDistanceCompareOp Op { get; set; } = EDistanceCompareOp.InRange;
    }

    /// <summary>
    /// 距离比较操作符
    /// </summary>
    public enum EDistanceCompareOp : byte
    {
        /// <summary>
        /// 在范围内（MinDistance &lt;= d &lt;= MaxDistance）
        /// </summary>
        InRange = 0,
        /// <summary>
        /// 在范围外（d &lt; MinDistance 或 d &gt; MaxDistance）
        /// </summary>
        OutOfRange = 1,
        /// <summary>
        /// 小于（d &lt; MaxDistance）
        /// </summary>
        LessThan = 2,
        /// <summary>
        /// 大于（d &gt; MinDistance）
        /// </summary>
        GreaterThan = 3,
        /// <summary>
        /// 等于（近似）
        /// </summary>
        Equal = 4,
    }

    /// <summary>
    /// 生命值检查条件配置（静态配置数据）
    /// 
    /// 使用方式：
    /// 1. TargetKey 指定目标（"target", "self", "caster"）
    /// 2. 通过 MaxHealth/MinHealth 指定生命值范围
    /// 3. 通过 Op 指定比较操作
    /// </summary>
    [Serializable]
    public class HealthCheckPredicateConfig : IPredicateConfig
    {
        /// <summary>
        /// 标识生命值检查配置，由转换器选择对应路径。
        /// </summary>
        public EPredicateKind Kind => EPredicateKind.HealthCheck;
        /// <summary>
        /// 生命值检查配置不是缺省条件。
        /// </summary>
        public bool IsEmpty => false;

        /// <summary>
        /// 目标键（默认为 "target"）
        /// </summary>
        public string TargetKey { get; set; } = "target";

        /// <summary>
        /// 最小生命值（包含）
        /// </summary>
        public float MinHealth { get; set; } = 0;

        /// <summary>
        /// 最大生命值（包含）
        /// </summary>
        public float MaxHealth { get; set; } = float.MaxValue;

        /// <summary>
        /// 比较操作符
        /// </summary>
        public EHealthCompareOp Op { get; set; } = EHealthCompareOp.InRange;
    }

    /// <summary>
    /// 生命值比较操作符
    /// </summary>
    public enum EHealthCompareOp : byte
    {
        /// <summary>
        /// 在范围内（MinHealth &lt;= hp &lt;= MaxHealth）
        /// </summary>
        InRange = 0,
        /// <summary>
        /// 在范围外（hp &lt; MinHealth 或 hp &gt; MaxHealth）
        /// </summary>
        OutOfRange = 1,
        /// <summary>
        /// 小于（hp &lt; MaxHealth）
        /// </summary>
        LessThan = 2,
        /// <summary>
        /// 大于（hp &gt; MinHealth）
        /// </summary>
        GreaterThan = 3,
        /// <summary>
        /// 等于（近似）
        /// </summary>
        Equal = 4,
        /// <summary>
        /// 存活（hp &gt; 0）
        /// </summary>
        Alive = 10,
        /// <summary>
        /// 死亡（hp &lt;= 0）
        /// </summary>
        Dead = 11,
        /// <summary>
        /// 满血（hp == MaxHealth）
        /// </summary>
        Full = 12,
    }
}
