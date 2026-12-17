#nullable enable
#pragma warning disable CS1591

using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 描述旧版分层状态机的根状态集合、起点和转换，不构建运行实例。
    /// </summary>
    public sealed class HierarchicalProfile<TAction>
    {
        /// <summary>
        /// 保存标识和起点及列表引用；空引用文本和集合分别替换为空字符串和空集合。
        /// </summary>
        public HierarchicalProfile(
            string id,
            string startState,
            IReadOnlyList<NodeSpec<TAction>>? states,
            IReadOnlyList<TransitionSpec>? transitions)
        {
            Id = id ?? string.Empty;
            StartState = startState ?? string.Empty;
            States = states ?? Array.Empty<NodeSpec<TAction>>();
            Transitions = transitions ?? Array.Empty<TransitionSpec>();
        }

        /// <summary>
        /// 配置标识，用于构建诊断中定位根机器。
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// 根状态机的显式初始子状态标识。
        /// </summary>
        public string StartState { get; }

        /// <summary>
        /// 根层级的状态配置集合。
        /// </summary>
        public IReadOnlyList<NodeSpec<TAction>> States { get; }

        /// <summary>
        /// 根层级的转换配置集合；其顺序用于打破同优先级竞争。
        /// </summary>
        public IReadOnlyList<TransitionSpec> Transitions { get; }
    }
}
