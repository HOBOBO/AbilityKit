#nullable enable
#pragma warning disable CS1591

using System;
using System.Collections.Generic;


namespace AbilityKit.HFSM.Extension
{

    /// <summary>
    /// 描述可构建为动作行为的配置节点；构造配置不会实例化或运行行为。
    /// </summary>
    public sealed class BehaviourSpec<TAction>
    {
        /// <summary>
        /// 保存节点配置和子项列表引用；空列表按空集合处理，负时长归零，节点形状由构建器检查。
        /// </summary>
        public BehaviourSpec(
            BehaviourKind kind,
            TAction action = default!,
            IReadOnlyList<BehaviourSpec<TAction>>? children = null,
            int repeatCount = -1,
            float durationSeconds = 0f,
            bool useUnscaledTime = false,
            ParallelSuccessPolicy parallelSuccessPolicy = ParallelSuccessPolicy.All,
            ParallelFailurePolicy parallelFailurePolicy = ParallelFailurePolicy.Any,
            string? condition = null)
        {
            Kind = kind;
            Action = action;
            Children = children ?? Array.Empty<BehaviourSpec<TAction>>();
            RepeatCount = repeatCount;
            DurationSeconds = Math.Max(0f, durationSeconds);
            UseUnscaledTime = useUnscaledTime;
            ParallelSuccessPolicy = parallelSuccessPolicy;
            ParallelFailurePolicy = parallelFailurePolicy;
            Condition = condition ?? string.Empty;
        }

        /// <summary>
        /// 指定构建器应该创建的行为种类。
        /// </summary>
        public BehaviourKind Kind { get; }
        /// <summary>
        /// 交给宿主动作工厂的动作描述，仅动作节点使用。
        /// </summary>
        public TAction Action { get; }
        /// <summary>
        /// 组合或装饰节点的子项配置，顺序参与构建和执行。
        /// </summary>
        public IReadOnlyList<BehaviourSpec<TAction>> Children { get; }
        /// <summary>
        /// 重复节点成功所需的次数，负值表示无次数上限，零表示不推进子节点。
        /// </summary>
        public int RepeatCount { get; }
        /// <summary>
        /// 延迟或超时节点使用的时长，单位为秒。
        /// </summary>
        public float DurationSeconds { get; }
        /// <summary>
        /// 是否选用非缩放时间增量；节点仍应用局部缩放和速度。
        /// </summary>
        public bool UseUnscaledTime { get; }
        /// <summary>
        /// 并行节点判定成功所需的子项结果条件。
        /// </summary>
        public ParallelSuccessPolicy ParallelSuccessPolicy { get; }
        /// <summary>
        /// 并行节点判定失败所需的子项结果条件。
        /// </summary>
        public ParallelFailurePolicy ParallelFailurePolicy { get; }
        /// <summary>
        /// 传给宿主条件求值器的键；空引用已归一为空字符串。
        /// </summary>
        public string Condition { get; }

        /// <summary>
        /// 创建动作叶子的配置，保留动作描述供工厂使用。
        /// </summary>
        public static BehaviourSpec<TAction> Task(TAction action)
        {
            return new BehaviourSpec<TAction>(BehaviourKind.Action, action);
        }

        /// <summary>
        /// 创建顺序节点配置，保留传入的子项顺序。
        /// </summary>
        public static BehaviourSpec<TAction> Sequence(
            params BehaviourSpec<TAction>[] children)
        {
            return new BehaviourSpec<TAction>(BehaviourKind.Sequence, children: children);
        }

        /// <summary>
        /// 创建选择节点配置，保留传入的候选顺序。
        /// </summary>
        public static BehaviourSpec<TAction> Selector(
            params BehaviourSpec<TAction>[] children)
        {
            return new BehaviourSpec<TAction>(BehaviourKind.Selector, children: children);
        }

        /// <summary>
        /// 创建并行节点配置，默认所有子项成功才成功、任一子项失败即失败。
        /// </summary>
        public static BehaviourSpec<TAction> Parallel(
            IReadOnlyList<BehaviourSpec<TAction>> children,
            ParallelSuccessPolicy successPolicy = ParallelSuccessPolicy.All,
            ParallelFailurePolicy failurePolicy = ParallelFailurePolicy.Any)
        {
            return new BehaviourSpec<TAction>(
                BehaviourKind.Parallel,
                children: children,
                parallelSuccessPolicy: successPolicy,
                parallelFailurePolicy: failurePolicy);
        }

        /// <summary>
        /// 创建按给定条件键求值的叶子配置。
        /// </summary>
        public static BehaviourSpec<TAction> ConditionNode(string condition)
        {
            return new BehaviourSpec<TAction>(
                BehaviourKind.Condition,
                condition: condition);
        }

        /// <summary>
        /// 创建按所选时间源计时的延迟叶子配置，负时长归零。
        /// </summary>
        public static BehaviourSpec<TAction> Delay(
            float durationSeconds,
            bool useUnscaledTime = false)
        {
            return new BehaviourSpec<TAction>(
                BehaviourKind.Delay,
                durationSeconds: durationSeconds,
                useUnscaledTime: useUnscaledTime);
        }

        /// <summary>
        /// 用指定种类和单个子项创建配置；不在此入口验证种类是否是装饰器。
        /// </summary>
        public static BehaviourSpec<TAction> Decorate(
            BehaviourKind kind,
            BehaviourSpec<TAction> child,
            int repeatCount = -1,
            float durationSeconds = 0f,
            bool useUnscaledTime = false)
        {
            return new BehaviourSpec<TAction>(
                kind,
                children: new[] { child },
                repeatCount: repeatCount,
                durationSeconds: durationSeconds,
                useUnscaledTime: useUnscaledTime);
        }
    }
}
