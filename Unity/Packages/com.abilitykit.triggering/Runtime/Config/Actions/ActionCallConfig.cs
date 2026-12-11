using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Registry;
using AbilityKit.Triggering.Runtime.Config.Cue;
using AbilityKit.Triggering.Runtime.Config.Values;

namespace AbilityKit.Triggering.Runtime.Config.Actions
{
    /// <summary>
    /// Action 调用配置实现（静态配置数据）
    /// </summary>
    [Serializable]
    public struct ActionCallConfig : IActionCallConfig
    {
        /// <summary>
        /// 解析执行委托时使用的动作标识。
        /// </summary>
        public ActionId ActionId { get; set; }
        /// <summary>
        /// 动作所需的位置参数个数；转换时据此确定委托签名。
        /// </summary>
        public int Arity { get; set; }
        /// <summary>
        /// 按参数位置排列的值引用，执行时才求值。
        /// </summary>
        public List<ValueRefConfig> Args { get; set; }
        /// <summary>
        /// 动作级表现描述，可为空；不决定动作是否执行。
        /// </summary>
        public CueConfig Cue { get; set; }

        IReadOnlyList<IValueRefConfig> IActionCallConfig.Args =>
            Args?.ConvertAll<IValueRefConfig>(v => v);

        ICueConfig IActionCallConfig.Cue => Cue;

        /// <summary>
        /// 构造带指定动作和参数的配置，按传入顺序建立位置参数，不调用动作。
        /// </summary>
        public static ActionCallConfig Create(ActionId actionId) => new ActionCallConfig
        {
            ActionId = actionId,
            Arity = 0,
            Args = null
        };

        /// <summary>
        /// 构造带指定动作和参数的配置，按传入顺序建立位置参数，不调用动作。
        /// </summary>
        public static ActionCallConfig Create(ActionId actionId, double arg0) => new ActionCallConfig
        {
            ActionId = actionId,
            Arity = 1,
            Args = new List<ValueRefConfig> { ValueRefConfig.Const(arg0) }
        };

        /// <summary>
        /// 构造带指定动作和参数的配置，按传入顺序建立位置参数，不调用动作。
        /// </summary>
        public static ActionCallConfig Create(ActionId actionId, double arg0, double arg1) => new ActionCallConfig
        {
            ActionId = actionId,
            Arity = 2,
            Args = new List<ValueRefConfig> { ValueRefConfig.Const(arg0), ValueRefConfig.Const(arg1) }
        };

        /// <summary>
        /// 构造带指定动作和参数的配置，按传入顺序建立位置参数，不调用动作。
        /// </summary>
        public static ActionCallConfig Create(ActionId actionId, params ValueRefConfig[] args) => new ActionCallConfig
        {
            ActionId = actionId,
            Arity = args.Length,
            Args = new List<ValueRefConfig>(args)
        };
    }
}
