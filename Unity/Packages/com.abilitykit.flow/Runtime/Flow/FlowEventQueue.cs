using System.Collections.Generic;

namespace AbilityKit.Ability.Flow
{
    /// <summary>
    /// 按先进先出保存待派发的事件，由宿主串行访问，不提供跨线程同步。
    /// </summary>
    public sealed class FlowEventQueue<TEvent>
    {
        private readonly Queue<TEvent> _queue = new Queue<TEvent>();

        /// <summary>
        /// 获取当前待派发的事件数。
        /// </summary>
        public int Count => _queue.Count;

        /// <summary>
        /// 将事件加入队尾，不触发流程推进。
        /// </summary>
        public void Enqueue(TEvent e)
        {
            _queue.Enqueue(e);
        }

        /// <summary>
        /// 取出最早入队的事件；队列为空时返回失败并输出默认值。
        /// </summary>
        public bool TryDequeue(out TEvent e)
        {
            if (_queue.Count > 0)
            {
                e = _queue.Dequeue();
                return true;
            }

            e = default;
            return false;
        }

        /// <summary>
        /// 丢弃所有待派发事件，不执行任何事件回调。
        /// </summary>
        public void Clear()
        {
            _queue.Clear();
        }
    }
}
