using System;
using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Ability.FrameSync.Rollback
{
    /// <summary>
    /// 将进程内逆命令日志接入结构恢复；快照条目仅保存精确的日志检查点。
    /// 实际命令仍留在日志里，不能只凭此条目在另一进程重演。
    /// </summary>
    public sealed class CommandRollbackStateProvider :
        IRollbackStructureRestoreProvider,
        IRollbackStatePreflightProvider
    {
        /// <summary>
        /// 逆命令日志提供器默认使用的注册键。
        /// </summary>
        public const int DefaultKey = 900001;

        private readonly CommandRollbackLog _log;
        private readonly RollbackCommandHandlerRegistry _handlers;
        private readonly IServiceProvider _services;

        /// <summary>
        /// 绑定日志、已封存的处理器表和可选服务解析器；注册表未封存时拒绝构造。
        /// </summary>
        public CommandRollbackStateProvider(
            CommandRollbackLog log,
            RollbackCommandHandlerRegistry handlers,
            IServiceProvider services = null,
            int key = DefaultKey)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _handlers = handlers ?? throw new ArgumentNullException(nameof(handlers));
            if (!handlers.IsSealed)
            {
                throw new InvalidOperationException(
                    "Rollback command handler registry must be sealed before creating the state provider.");
            }

            _services = services;
            Key = key;
        }

        /// <summary>
        /// 获取此日志提供器在检查点中的条目键。
        /// </summary>
        public int Key { get; }

        /// <summary>
        /// 导出当前日志检查点，不根据参数帧号筛选或复制命令。
        /// </summary>
        public byte[] Export(FrameIndex frame)
        {
            var checkpoint = _log.CreateCheckpoint();
            return CommandJournalCheckpointCodec.Encode(in checkpoint);
        }

        /// <summary>
        /// 解码检查点并预检待撤销命令，不执行逆操作。
        /// </summary>
        public void ValidateImport(FrameIndex frame, byte[] payload)
        {
            var checkpoint = CommandJournalCheckpointCodec.Decode(payload);
            _log.PrepareRollback(in checkpoint, _handlers, frame, _services);
        }

        /// <summary>
        /// 解码检查点并重新预检，再执行逆操作以恢复日志边界。
        /// </summary>
        public void Import(FrameIndex frame, byte[] payload)
        {
            var checkpoint = CommandJournalCheckpointCodec.Decode(payload);
            _log.RollbackTo(in checkpoint, _handlers, frame, _services);
        }
    }
}
