namespace AbilityKit.Triggering.Variables.Numeric.Expression
{
    /// <summary>
    /// 提供逆波兰表达式可调用的数值函数；由求值器负责组织实参。
    /// </summary>
    public interface INumericRpnFunction
    {
        /// <summary>
        /// 表达式查找该函数时使用的名称。
        /// </summary>
        string Name { get; }
        /// <summary>
        /// 一次调用须提供的参数个数。
        /// </summary>
        int ArgCount { get; }
        /// <summary>
        /// 尝试产生数值结果；由实现判断输入域并以返回值指示失败。
        /// </summary>
        bool TryInvoke(double[] args, out double result);
    }
}
