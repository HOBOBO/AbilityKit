#nullable enable
#pragma warning disable CS1591

using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 描述分层配置中的一个动作状态或嵌套机器。
    /// </summary>
    public sealed class NodeSpec<TAction>
    {
        /// <summary>
        /// 创建嵌套机器配置并保留子状态及转换列表引用，未提供的列表视为空集合。
        /// </summary>
        public NodeSpec(
            string id,
            string startState,
            IReadOnlyList<NodeSpec<TAction>>? children,
            IReadOnlyList<TransitionSpec>? transitions,
            bool rememberLastState = false)
        {
            Id = id ?? string.Empty;
            Kind = NodeKind.StateMachine;
            StartState = startState ?? string.Empty;
            Children = children ?? Array.Empty<NodeSpec<TAction>>();
            Transitions = transitions ?? Array.Empty<TransitionSpec>();
            RememberLastState = rememberLastState;
        }

        /// <summary>
        /// 创建由指定根行为驱动的动作状态配置，不在此处实例化行为。
        /// </summary>
        public NodeSpec(
            string id,
            BehaviourSpec<TAction> behaviourRoot,
            ActionStateCompletionPolicy completionPolicy = ActionStateCompletionPolicy.Hold,
            bool needsExitTime = false)
        {
            Id = id ?? string.Empty;
            Kind = NodeKind.ActionState;
            BehaviourRoot = behaviourRoot ?? throw new ArgumentNullException(nameof(behaviourRoot));
            CompletionPolicy = completionPolicy;
            NeedsExitTime = needsExitTime;
            Children = Array.Empty<NodeSpec<TAction>>();
            Transitions = Array.Empty<TransitionSpec>();
            StartState = string.Empty;
        }

        /// <summary>
        /// 节点在其直接父机器中的状态标识。
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// 决定该节点构建为动作状态还是嵌套机器。
        /// </summary>
        public NodeKind Kind { get; }

        /// <summary>
        /// 嵌套机器启动时使用的子状态标识；动作状态不使用此字段。
        /// </summary>
        public string StartState { get; } = string.Empty;

        /// <summary>
        /// 动作状态的行为树配置根；机器节点不使用此字段。
        /// </summary>
        public BehaviourSpec<TAction>? BehaviourRoot { get; }

        /// <summary>
        /// 动作状态在行为完成后的处理策略。
        /// </summary>
        public ActionStateCompletionPolicy CompletionPolicy { get; }

        /// <summary>
        /// 指定动作状态是否等待退出许可；强制转换可以绕过等待。
        /// </summary>
        public bool NeedsExitTime { get; }

        /// <summary>
        /// 嵌套机器的直接子状态配置。
        /// </summary>
        public IReadOnlyList<NodeSpec<TAction>> Children { get; }

        /// <summary>
        /// 嵌套机器的局部转换，列表顺序用于同优先级决胜。
        /// </summary>
        public IReadOnlyList<TransitionSpec> Transitions { get; }

        /// <summary>
        /// 是否保留嵌套机器上次活动的状态作为重新进入时的起点。
        /// </summary>
        public bool RememberLastState { get; }
    }
}
