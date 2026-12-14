#nullable enable

using System;
using System.Threading.Tasks;

namespace AbilityKit.Ability.Host.Extensions.Client.StateSync
{
    /// <summary>
    /// 将状态同步链上已在本地受理的输入异步提交给远端，限制在途任务并保留一个可合并的待发槽。
    /// 队列操作须串行调用；本地受理、远端提交结果与权威状态中的输入确认是不同阶段。
    /// </summary>
    public sealed class RemoteClientInputSubmitQueue<TLocalSubmitResult, TRemoteSubmitResult>
    {
        private readonly Func<TLocalSubmitResult, TimeSpan, Task<TRemoteSubmitResult>> _submitAsync;
        private readonly Func<TRemoteSubmitResult, bool>? _shouldRequestResync;
        private readonly Func<TLocalSubmitResult, TLocalSubmitResult, TLocalSubmitResult>? _mergeQueued;
        private readonly TimeSpan _timeout;
        private readonly Task<TRemoteSubmitResult>?[] _pending;
        private readonly long[] _pendingSequences;
        private TLocalSubmitResult _queuedInput = default!;
        private bool _hasQueuedInput;
        private int _pendingCount;
        private long _nextSequence;
        private long _lastOutcomeSequence;
        private TRemoteSubmitResult _lastResult = default!;
        private Exception? _lastError;
        private long _submittedCount;
        private long _queuedCount;
        private long _replacedCount;
        private long _completedCount;
        private long _failedCount;
        private long _resyncRequestedCount;

        /// <summary>
        /// 创建受正数上限约束的并行提交窗口和一个待发槽；超时值转交给提交回调，由它实施。
        /// 可选合并回调同步执行；重同步判定只累加信号，不执行状态恢复。
        /// </summary>
        public RemoteClientInputSubmitQueue(
            Func<TLocalSubmitResult, TimeSpan, Task<TRemoteSubmitResult>> submitAsync,
            TimeSpan timeout,
            Func<TRemoteSubmitResult, bool>? shouldRequestResync = null,
            Func<TLocalSubmitResult, TLocalSubmitResult, TLocalSubmitResult>? mergeQueued = null,
            int maxInFlight = 1)
        {
            if (maxInFlight <= 0) throw new ArgumentOutOfRangeException(nameof(maxInFlight));
            _submitAsync = submitAsync ?? throw new ArgumentNullException(nameof(submitAsync));
            _timeout = timeout;
            _shouldRequestResync = shouldRequestResync;
            _mergeQueued = mergeQueued;
            _pending = new Task<TRemoteSubmitResult>?[maxInFlight];
            _pendingSequences = new long[maxInFlight];
        }

        /// <summary>
        /// 是否仍有尚未收割结果的提交任务，包含已完成但未处理的任务。
        /// </summary>
        public bool HasPending => _pendingCount > 0;
        /// <summary>
        /// 已登记且尚未收割的任务数量。
        /// </summary>
        public int PendingCount => _pendingCount;
        /// <summary>
        /// 允许同时登记的任务上限，不含唯一待发槽。
        /// </summary>
        public int MaxInFlight => _pending.Length;
        /// <summary>
        /// 唯一待发槽是否有尚未提交的本地结果。
        /// </summary>
        public bool HasQueued => _hasQueuedInput;
        /// <summary>
        /// 最近被采纳的成功结果；发生失败时可仍保留上次成功值。
        /// </summary>
        public TRemoteSubmitResult LastResult => _lastResult;
        /// <summary>
        /// 被采纳的异常；开始新提交或采纳新成功结果时可能清空。
        /// </summary>
        public Exception? LastError => _lastError;
        /// <summary>
        /// 提交回调正常返回并登记任务的次数。
        /// </summary>
        public long SubmittedCount => _submittedCount;
        /// <summary>
        /// 由空待发槽转为非空的累计次数，不含替换已有值。
        /// </summary>
        public long QueuedCount => _queuedCount;
        /// <summary>
        /// 待发槽已占用时尝试替换或合并的累计次数。
        /// </summary>
        public long ReplacedCount => _replacedCount;
        /// <summary>
        /// 已成功取回返回值的任务数，不代表远端接受输入。
        /// </summary>
        public long CompletedCount => _completedCount;
        /// <summary>
        /// 提交回调、任务取值或重同步判定报告异常的次数。
        /// </summary>
        public long FailedCount => _failedCount;
        /// <summary>
        /// 重同步判定累计返回真的次数，不表示已请求或完成恢复。
        /// </summary>
        public long ResyncRequestedCount => _resyncRequestedCount;

        /// <summary>
        /// 先收割已完成的任务，再尝试启动提交；窗口满时保留最新输入或合并后覆盖待发值。
        /// 返回真表示进入了立即提交分支，不保证回调成功；合并回调抛出的异常向调用方传播。
        /// </summary>
        public bool SubmitOrQueue(TLocalSubmitResult local)
        {
            CompleteIfFinished();
            if (_pendingCount < _pending.Length)
            {
                Start(local);
                return true;
            }

            if (_hasQueuedInput)
            {
                _replacedCount++;
                local = _mergeQueued == null
                    ? local
                    : _mergeQueued(_queuedInput, local);
            }
            else
            {
                _queuedCount++;
            }

            _queuedInput = local;
            _hasQueuedInput = true;
            return false;
        }

        /// <summary>
        /// 在调用线程处理已完成的任务，并在窗口空出时送出待发值，不等待未完成任务。
        /// 乱序完成时以较新的发起顺序更新结果，不以远端确认游标排序。
        /// </summary>
        public void CompleteIfFinished()
        {
            var madeProgress = true;
            while (madeProgress)
            {
                madeProgress = false;
                for (var i = 0; i < _pending.Length; i++)
                {
                    var pending = _pending[i];
                    if (pending == null || !pending.IsCompleted)
                    {
                        continue;
                    }

                    var sequence = _pendingSequences[i];
                    _pending[i] = null;
                    _pendingSequences[i] = 0L;
                    _pendingCount--;
                    madeProgress = true;
                    try
                    {
                        var result = pending.GetAwaiter().GetResult();
                        _completedCount++;
                        if (sequence >= _lastOutcomeSequence)
                        {
                            _lastResult = result;
                            _lastError = null;
                            _lastOutcomeSequence = sequence;
                        }

                        if (_shouldRequestResync != null && _shouldRequestResync(result))
                        {
                            _resyncRequestedCount++;
                        }
                    }
                    catch (Exception ex)
                    {
                        _failedCount++;
                        if (sequence >= _lastOutcomeSequence)
                        {
                            _lastError = ex;
                            _lastOutcomeSequence = sequence;
                        }
                    }
                }

                if (_hasQueuedInput && _pendingCount < _pending.Length)
                {
                    var next = _queuedInput;
                    _queuedInput = default!;
                    _hasQueuedInput = false;
                    Start(next);
                    madeProgress = true;
                }
            }
        }

        /// <summary>
        /// 清空槽位、错误、结果和统计；不取消已启动的任务，也不会再收割它们的结果。
        /// </summary>
        public void Reset()
        {
            Array.Clear(_pending, 0, _pending.Length);
            Array.Clear(_pendingSequences, 0, _pendingSequences.Length);
            _queuedInput = default!;
            _hasQueuedInput = false;
            _pendingCount = 0;
            _nextSequence = 0L;
            _lastOutcomeSequence = 0L;
            _lastResult = default!;
            _lastError = null;
            _submittedCount = 0;
            _queuedCount = 0;
            _replacedCount = 0;
            _completedCount = 0;
            _failedCount = 0;
            _resyncRequestedCount = 0;
        }

        private void Start(TLocalSubmitResult local)
        {
            var slot = FindAvailableSlot();
            if (slot < 0)
            {
                throw new InvalidOperationException("Remote input submit window is full.");
            }

            _lastError = null;
            var sequence = ++_nextSequence;
            try
            {
                _pending[slot] = _submitAsync(local, _timeout);
                _pendingSequences[slot] = sequence;
                _pendingCount++;
                _submittedCount++;
            }
            catch (Exception ex)
            {
                _pending[slot] = null;
                _pendingSequences[slot] = 0L;
                if (sequence >= _lastOutcomeSequence)
                {
                    _lastError = ex;
                    _lastOutcomeSequence = sequence;
                }
                _failedCount++;
            }
        }

        private int FindAvailableSlot()
        {
            for (var i = 0; i < _pending.Length; i++)
            {
                if (_pending[i] == null)
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
