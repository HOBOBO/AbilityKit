using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Host.Extensions.Server.BattleHost
{
    /// <summary>
    /// 为给定帧和全量标志生成可向多个观察者发送的快照。
    /// </summary>
    public delegate TSnapshot BattleSnapshotFactory<out TSnapshot>(int frame, bool isFullSnapshot);

    /// <summary>
    /// 按观察者及其帧需求分别生成快照。
    /// </summary>
    public delegate TSnapshot BattleObserverSnapshotFactory<in TObserver, out TSnapshot>(TObserver observer, int frame, bool isFullSnapshot);

    /// <summary>
    /// 向单个观察者同步提交快照；正常返回即由发布器计为发送成功。
    /// </summary>
    public delegate void BattleSnapshotSender<in TObserver, in TSnapshot>(TObserver observer, TSnapshot snapshot);

    /// <summary>
    /// 同步处理发送异常；此回调抛出的异常会中断发布。
    /// </summary>
    public delegate void BattleSnapshotPublishErrorHandler<in TObserver>(TObserver observer, Exception exception);

    /// <summary>
    /// 按输入列表顺序同步生成并发送快照；仅发送异常交由错误回调处理，工厂异常直接传播。
    /// </summary>
    public sealed class BattleSnapshotPublisher<TObserver, TSnapshot>
    {
        private readonly BattleSnapshotFactory<TSnapshot> _factory;
        private readonly BattleSnapshotSender<TObserver, TSnapshot> _sender;
        private readonly BattleSnapshotPublishErrorHandler<TObserver> _errorHandler;

        /// <summary>
        /// 绑定非空的共享快照工厂、发送回调和发送失败回调。
        /// </summary>
        public BattleSnapshotPublisher(
            BattleSnapshotFactory<TSnapshot> factory,
            BattleSnapshotSender<TObserver, TSnapshot> sender,
            BattleSnapshotPublishErrorHandler<TObserver> errorHandler)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _sender = sender ?? throw new ArgumentNullException(nameof(sender));
            _errorHandler = errorHandler ?? throw new ArgumentNullException(nameof(errorHandler));
        }

        /// <summary>
        /// 为非空列表创建一次快照，逐个发送同一快照值并返回正常完成的次数。
        /// 列表不复制，回调期间不得修改正在遍历的列表，发送器不应修改共享快照内容。
        /// </summary>
        public int Publish(IReadOnlyList<TObserver> observers, int frame, bool isFullSnapshot)
        {
            if (observers == null || observers.Count == 0)
            {
                return 0;
            }

            var snapshot = _factory(frame, isFullSnapshot);
            var sentCount = 0;
            for (int i = 0; i < observers.Count; i++)
            {
                if (Send(observers[i], snapshot))
                {
                    sentCount++;
                }
            }

            return sentCount;
        }

        /// <summary>
        /// 为列表内每个观察者单独创建快照，返回正常完成的发送次数；无观察者时不调用工厂。
        /// </summary>
        public int PublishPerObserver(IReadOnlyList<TObserver> observers, int frame, bool isFullSnapshot, BattleObserverSnapshotFactory<TObserver, TSnapshot> factory)
        {
            if (observers == null || observers.Count == 0)
            {
                return 0;
            }

            if (factory == null)
            {
                throw new ArgumentNullException(nameof(factory));
            }

            var sentCount = 0;
            for (int i = 0; i < observers.Count; i++)
            {
                var observer = observers[i];
                var snapshot = factory(observer, frame, isFullSnapshot);
                if (Send(observer, snapshot))
                {
                    sentCount++;
                }
            }

            return sentCount;
        }

        /// <summary>
        /// 通过共享工厂为单个观察者创建快照；观察者为空或发送失败时返回零。
        /// </summary>
        public int PublishTo(TObserver observer, int frame, bool isFullSnapshot)
        {
            if (observer == null)
            {
                return 0;
            }

            var snapshot = _factory(frame, isFullSnapshot);
            return Send(observer, snapshot) ? 1 : 0;
        }

        /// <summary>
        /// 用指定工厂为单个观察者创建并发送快照；观察者非空时要求工厂非空。
        /// </summary>
        public int PublishTo(TObserver observer, int frame, bool isFullSnapshot, BattleObserverSnapshotFactory<TObserver, TSnapshot> factory)
        {
            if (observer == null)
            {
                return 0;
            }

            if (factory == null)
            {
                throw new ArgumentNullException(nameof(factory));
            }

            var snapshot = factory(observer, frame, isFullSnapshot);
            return Send(observer, snapshot) ? 1 : 0;
        }

        private bool Send(TObserver observer, TSnapshot snapshot)
        {
            try
            {
                _sender(observer, snapshot);
                return true;
            }
            catch (Exception ex)
            {
                _errorHandler(observer, ex);
                return false;
            }
        }
    }
}
