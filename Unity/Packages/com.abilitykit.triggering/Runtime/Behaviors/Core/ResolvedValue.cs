using System;
using AbilityKit.Triggering.Runtime.Config.Values;

namespace AbilityKit.Triggering.Runtime.Behavior
{
    /// <summary>
    /// 运行时解析后的数值
    /// 与 ValueRefConfig 区分：Config 是"引用描述"，ResolvedValue 是"实际数值"
    /// </summary>
    [System.Serializable]
    public struct ResolvedValue
    {
        /// <summary>
        /// 解析成功时提供的数值；应先判断有效性。
        /// </summary>
        public readonly double Value;
        /// <summary>
        /// 指示解析是否产出可用值。
        /// </summary>
        public readonly bool IsValid;
        /// <summary>
        /// 无效结果中的诊断说明。
        /// </summary>
        public readonly string Error;

        /// <summary>
        /// 用明确的数值构造有效结果。
        /// </summary>
        public static ResolvedValue Valid(double value) => new ResolvedValue(value, true, null);
        /// <summary>
        /// 创建包含错误说明的无效解析结果。
        /// </summary>
        public static ResolvedValue Invalid(string error) => new ResolvedValue(0, false, error);
        /// <summary>
        /// 表示没有可用值的缺省结果。
        /// </summary>
        public static ResolvedValue None => new ResolvedValue(0, true, null);

        private ResolvedValue(double value, bool isValid, string error)
        {
            Value = value;
            IsValid = isValid;
            Error = error;
        }
    }

    /// <summary>
    /// 数值引用转换器
    /// 将 IValueRefConfig 转换为 ResolvedValue
    /// </summary>
    public interface IValueRefConverter
    {
        /// <summary>
        /// 按传入的配置引用与上下文生成带有效性状态的解析结果。
        /// </summary>
        ResolvedValue Convert(IValueRefConfig config, IBehaviorContext context);
    }

    /// <summary>
    /// 默认数值引用转换器实现
    /// </summary>
    public class DefaultValueRefConverter : IValueRefConverter
    {
        private readonly IValueResolver _resolver;

        /// <summary>
        /// 保存默认值引用转换所依赖的解析服务。
        /// </summary>
        public DefaultValueRefConverter(IValueResolver resolver)
        {
            _resolver = resolver;
        }

        /// <summary>
        /// 按传入的配置引用与上下文生成带有效性状态的解析结果。
        /// </summary>
        public ResolvedValue Convert(IValueRefConfig config, IBehaviorContext context)
        {
            if (config == null)
                return ResolvedValue.None;

            try
            {
                var value = _resolver.Resolve(config, context);
                return ResolvedValue.Valid(value);
            }
            catch (Exception ex)
            {
                return ResolvedValue.Invalid(ex.Message);
            }
        }
    }
}
