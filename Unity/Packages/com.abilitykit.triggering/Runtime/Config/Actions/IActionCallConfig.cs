using System.Collections.Generic;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime.Config.Cue;
using AbilityKit.Triggering.Runtime.Config.Values;

namespace AbilityKit.Triggering.Runtime.Config.Actions
{
    /// <summary>
    /// Action 调用配置（静态配置数据）
    /// </summary>
    public interface IActionCallConfig
    {
        /// <summary>
        /// 解析执行委托时使用的动作标识。
        /// </summary>
        ActionId ActionId { get; }
        /// <summary>
        /// 动作所需的位置参数个数；转换时据此确定委托签名。
        /// </summary>
        int Arity { get; }
        /// <summary>
        /// 按参数位置排列的值引用，执行时才求值。
        /// </summary>
        IReadOnlyList<IValueRefConfig> Args { get; }
        /// <summary>
        /// 动作级表现描述，可为空；不决定动作是否执行。
        /// </summary>
        ICueConfig Cue { get; }
    }
}
