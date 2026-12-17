using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Ability.FrameSync.Rollback
{
    /// <summary>
    /// 在当前进程保存序列化的逆命令；检查点只记录日志位置，不复制命令载荷。
    /// 命令数据留存在日志中直至被逆执行、裁剪或清空。
    /// </summary>
    public sealed class CommandRollbackLog
    {
        private readonly List<RollbackCommandRecord> _entries;
        private long _nextOrder;
        private long _rollbackFloorOrder;
        private int _epoch = 1;
        private bool _isProcessingRollback;
        private bool _isFaulted;

        /// <summary>
        /// 创建空日志；非正初始容量按六十四处理，容量只是预分配大小。
        /// </summary>
        public CommandRollbackLog(int capacity = 64)
        {
            _entries = new List<RollbackCommandRecord>(capacity > 0 ? capacity : 64);
        }

        /// <summary>
        /// 获取当前保留的命令数量，不包含已撤销或裁剪的命令。
        /// </summary>
        public int Count => _entries.Count;

        /// <summary>
        /// 获取当前日志代次，用于拒绝清空前的检查点。
        /// </summary>
        public int Epoch => _epoch;

        /// <summary>
        /// 获取下一次记录将使用的序号；成功撤销后回到检查点的序号。
        /// </summary>
        public long NextOrder => _nextOrder;

        /// <summary>
        /// 逆执行开始后发生异常时为真；世界可能仅部分恢复。
        /// 应重建受影响世界，再清空日志开启新的代次。
        /// </summary>
        public bool IsFaulted => _isFaulted;

        /// <summary>
        /// 捕获当前代次及下一序号；日志处于故障状态时拒绝捕获。
        /// </summary>
        public CommandJournalCheckpoint CreateCheckpoint()
        {
            EnsureUsable();
            return new CommandJournalCheckpoint(
                CommandJournalCheckpoint.CurrentVersion,
                _epoch,
                _nextOrder);
        }

        /// <summary>
        /// 为已执行的命令记录逆操作，复制其载荷并分配本代次的下一序号。
        /// 预检或逆执行期间不能记录，且载荷版本不能为负。
        /// </summary>
        public void Record(
            FrameIndex frame,
            int commandType,
            int payloadVersion,
            byte[] payload)
        {
            EnsureUsable();
            if (_isProcessingRollback)
            {
                throw new InvalidOperationException(
                    "Cannot record a rollback command while rollback validation or execution is in progress.");
            }

            if (payload == null) throw new ArgumentNullException(nameof(payload));
            if (payloadVersion < 0) throw new ArgumentOutOfRangeException(nameof(payloadVersion));
            if (_nextOrder == long.MaxValue)
            {
                throw new InvalidOperationException(
                    "Rollback command order is exhausted. Clear the journal at a session boundary.");
            }

            var ownedPayload = payload.Length == 0 ? Array.Empty<byte>() : (byte[])payload.Clone();
            _entries.Add(new RollbackCommandRecord(
                frame,
                _nextOrder,
                commandType,
                payloadVersion,
                ownedPayload));
            _nextOrder++;
        }

        /// <summary>
        /// 按当前列表位置读取记录，不将索引解释为帧号或命令序号。
        /// </summary>
        public RollbackCommandRecord GetRecord(int index)
        {
            return _entries[index];
        }

        /// <summary>
        /// 预检检查点之后的全部逆命令并返回数量，不执行命令或移除日志条目。
        /// </summary>
        public int PrepareRollback(
            in CommandJournalCheckpoint checkpoint,
            RollbackCommandHandlerRegistry handlers,
            FrameIndex targetFrame,
            IServiceProvider services = null)
        {
            if (handlers == null) throw new ArgumentNullException(nameof(handlers));
            EnsureCanProcess(checkpoint);
            if (_isProcessingRollback)
            {
                throw new InvalidOperationException("Rollback command processing is already in progress.");
            }

            _isProcessingRollback = true;
            try
            {
                return ValidateSuffix(checkpoint.NextOrder, handlers, targetFrame, services);
            }
            finally
            {
                _isProcessingRollback = false;
            }
        }

        /// <summary>
        /// 先预检全部后缀，再按命令序号倒序撤销并移除条目；返回撤销数，成功后恢复序号游标。
        /// </summary>
        public int RollbackTo(
            in CommandJournalCheckpoint checkpoint,
            RollbackCommandHandlerRegistry handlers,
            FrameIndex targetFrame,
            IServiceProvider services = null)
        {
            if (handlers == null) throw new ArgumentNullException(nameof(handlers));
            EnsureCanProcess(checkpoint);
            if (_isProcessingRollback)
            {
                throw new InvalidOperationException("Rollback command processing is already in progress.");
            }

            _isProcessingRollback = true;
            var executionStarted = false;
            try
            {
                var count = ValidateSuffix(checkpoint.NextOrder, handlers, targetFrame, services);
                executionStarted = count > 0;

                for (var i = _entries.Count - 1; i >= 0; i--)
                {
                    var record = _entries[i];
                    if (record.Order < checkpoint.NextOrder) break;

                    var handler = handlers.GetRequired(record.CommandType, record.PayloadVersion);
                    var context = CreateContext(targetFrame, record, services);
                    handler.Rollback(in context, record.PayloadVersion, record.Payload);
                    _entries.RemoveAt(i);
                }

                _nextOrder = checkpoint.NextOrder;
                return count;
            }
            catch
            {
                if (executionStarted) _isFaulted = true;
                throw;
            }
            finally
            {
                _isProcessingRollback = false;
            }
        }

        /// <summary>
        /// 裁掉指定帧之前的记录并上移可恢复序号下界。
        /// 跨越裁剪边界的旧检查点会被拒绝，不允许静默进行部分恢复。
        /// </summary>
        public void TrimBefore(FrameIndex frame)
        {
            EnsureMutable();
            var newFloor = _rollbackFloorOrder;
            for (var i = _entries.Count - 1; i >= 0; i--)
            {
                var record = _entries[i];
                if (record.Frame.Value >= frame.Value) continue;

                var candidateFloor = record.Order + 1;
                if (candidateFloor > newFloor) newFloor = candidateFloor;
                _entries.RemoveAt(i);
            }

            _rollbackFloorOrder = newFloor;
        }

        /// <summary>
        /// 清空记录、故障状态和序号，开启新代次；回滚处理期间不允许清空。
        /// </summary>
        public void Clear()
        {
            if (_isProcessingRollback)
            {
                throw new InvalidOperationException(
                    "Cannot clear the rollback command journal while rollback is in progress.");
            }

            _entries.Clear();
            _nextOrder = 0;
            _rollbackFloorOrder = 0;
            _isFaulted = false;
            unchecked
            {
                _epoch++;
                if (_epoch == 0) _epoch = 1;
            }
        }

        private int ValidateSuffix(
            long nextOrder,
            RollbackCommandHandlerRegistry handlers,
            FrameIndex targetFrame,
            IServiceProvider services)
        {
            var count = 0;
            for (var i = _entries.Count - 1; i >= 0; i--)
            {
                var record = _entries[i];
                if (record.Order < nextOrder) break;

                var handler = handlers.GetRequired(record.CommandType, record.PayloadVersion);
                var context = CreateContext(targetFrame, record, services);
                handler.ValidateRollback(in context, record.PayloadVersion, record.Payload);
                count++;
            }

            return count;
        }

        private static RollbackCommandContext CreateContext(
            FrameIndex targetFrame,
            in RollbackCommandRecord record,
            IServiceProvider services)
        {
            return new RollbackCommandContext(
                targetFrame,
                record.Frame,
                record.Order,
                services);
        }

        private void EnsureCanProcess(in CommandJournalCheckpoint checkpoint)
        {
            EnsureUsable();
            if (checkpoint.Version != CommandJournalCheckpoint.CurrentVersion)
            {
                throw new NotSupportedException(
                    $"Unsupported command journal checkpoint version: {checkpoint.Version}");
            }

            if (checkpoint.Epoch != _epoch)
            {
                throw new InvalidOperationException(
                    $"Command journal checkpoint epoch mismatch. expected={_epoch} actual={checkpoint.Epoch}");
            }

            if (checkpoint.NextOrder < _rollbackFloorOrder || checkpoint.NextOrder > _nextOrder)
            {
                throw new InvalidOperationException(
                    $"Command journal checkpoint is outside the retained range. " +
                    $"retainedStart={_rollbackFloorOrder} nextOrder={_nextOrder} checkpoint={checkpoint.NextOrder}");
            }
        }

        private void EnsureMutable()
        {
            EnsureUsable();
            if (_isProcessingRollback)
            {
                throw new InvalidOperationException(
                    "Cannot mutate the rollback command journal while rollback is in progress.");
            }
        }

        private void EnsureUsable()
        {
            if (_isFaulted)
            {
                throw new InvalidOperationException(
                    "Rollback command journal is faulted after a partial restore. Rebuild the world and clear the journal before reuse.");
            }
        }
    }
}
