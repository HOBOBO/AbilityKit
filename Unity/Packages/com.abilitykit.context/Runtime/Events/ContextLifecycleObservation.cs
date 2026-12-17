using System;
using System.Collections.Generic;

namespace AbilityKit.Context
{
    /// <summary>
    /// 向可选观察者报告上下文生命周期的变化类型。
    /// </summary>
    public enum ContextLifecycleEventKind : byte
    {
        /// <summary>
        /// 观察到新节点创建。
        /// </summary>
        Created = 1,
        /// <summary>
        /// 观察到已登记节点结束。
        /// </summary>
        Ended = 2,
        /// <summary>
        /// 观察到此前的预测节点被撤回。
        /// </summary>
        PredictionRetracted = 3,
        /// <summary>
        /// 观察到节点已按权威结果完成校正。
        /// </summary>
        Reconciled = 4,
        /// <summary>
        /// 观察到生命周期源被清空。
        /// </summary>
        Cleared = 5,
    }

    /// <summary>
    /// 生命周期变更提交后的只读通知；节点载荷由发布方提供。
    /// </summary>
    public readonly struct ContextLifecycleEvent<TNode>
    {
        /// <summary>
        /// 保存生命周期变化、节点和修订信息；预测边界和重放标记可由发布方补充。
        /// </summary>
        public ContextLifecycleEvent(
            ContextLifecycleEventKind kind,
            in TNode node,
            long revision,
            long predictionBoundary = 0L,
            bool isReplay = false)
        {
            Kind = kind;
            Node = node;
            Revision = revision;
            PredictionBoundary = predictionBoundary;
            IsReplay = isReplay;
        }

        /// <summary>
        /// 返回本条通知所描述的生命周期变化种类。
        /// </summary>
        public ContextLifecycleEventKind Kind { get; }
        /// <summary>
        /// 返回本次变化涉及的节点载荷。
        /// </summary>
        public TNode Node { get; }
        /// <summary>
        /// 返回生命周期源为该通知提供的修订号。
        /// </summary>
        public long Revision { get; }
        /// <summary>
        /// 返回发布方提供的预测边界；未提供时默认为零，不是通用同步确认游标。
        /// </summary>
        public long PredictionBoundary { get; }
        /// <summary>
        /// 指示发布方是否将本通知标为重放。
        /// </summary>
        public bool IsReplay { get; }
    }

    /// <summary>
    /// 以只读引用接收生命周期通知的回调。
    /// </summary>
    public delegate void ContextLifecycleEventHandler<TNode>(
        in ContextLifecycleEvent<TNode> contextEvent);

    /// <summary>
    /// 为跟踪和诊断等可选观察者提供只读生命周期视图。
    /// 观察者不能通过该接口否决或修改已提交的上下文操作。
    /// </summary>
    public interface IContextLifecycleSource<TNode>
    {
        /// <summary>
        /// 返回生命周期源当前的修订号。
        /// </summary>
        long LifecycleRevision { get; }

        /// <summary>
        /// 捕获供观察者读取的现有生命周期节点列表。
        /// </summary>
        IReadOnlyList<TNode> CaptureLifecycleSnapshot();

        /// <summary>
        /// 注册观察者，可请求重放已有节点；释放返回的句柄以取消订阅。
        /// </summary>
        IDisposable Observe(
            ContextLifecycleEventHandler<TNode> observer,
            bool replayExisting = true);
    }
}
