#nullable enable
#pragma warning disable CS1591

using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 描述旧版分层配置中的一条本级状态转换及候选顺序。
    /// </summary>
    public readonly struct TransitionSpec
    {
        /// <summary>
        /// 转换来源的同级状态标识。
        /// </summary>
        public readonly string From;
        /// <summary>
        /// 转换目标的同级状态标识。
        /// </summary>
        public readonly string To;
        /// <summary>
        /// 交由宿主求值的条件键；空白时没有额外条件约束。
        /// </summary>
        public readonly string Condition;
        /// <summary>
        /// 指定是否还要匹配来源动作状态的完成结果。
        /// </summary>
        public readonly TransitionMode Mode;
        /// <summary>
        /// 转换排序优先级，数值越大越先注册；同值保留声明顺序。
        /// </summary>
        public readonly int Priority;
        /// <summary>
        /// 是否将该转换注册为可绕过退出等待的强制转换。
        /// </summary>
        public readonly bool ForceInstantly;

        /// <summary>
        /// 保存来源、目标、条件、结果模式和优先级；状态引用有效性由构建器检查。
        /// </summary>
        public TransitionSpec(
            string from,
            string to,
            string condition,
            TransitionMode mode = TransitionMode.Condition,
            int priority = 0,
            bool forceInstantly = false)
        {
            From = from ?? string.Empty;
            To = to ?? string.Empty;
            Condition = condition ?? string.Empty;
            Mode = mode;
            Priority = priority;
            ForceInstantly = forceInstantly;
        }
    }
}
