using AbilityKit.Triggering.Runtime;

namespace AbilityKit.Triggering.Variables.Numeric
{
    /// <summary>
    /// 定义一类数值变量的读取与写入，由宿主解释具体键。
    /// </summary>
    public interface INumericVarDomain
    {
        /// <summary>
        /// 在变量注册表内定位此解析器的字符串标识。
        /// </summary>
        string DomainId { get; }

        /// <summary>
        /// 按域内键读取数字，无法求值时返回 false。
        /// </summary>
        bool TryGet<TCtx>(in ExecCtx<TCtx> ctx, string key, out double value);

        /// <summary>
        /// 按域内键尝试写入数字；域可拒绝不存在或不可写的目标。
        /// </summary>
        bool TrySet<TCtx>(in ExecCtx<TCtx> ctx, string key, double value);
    }
}
