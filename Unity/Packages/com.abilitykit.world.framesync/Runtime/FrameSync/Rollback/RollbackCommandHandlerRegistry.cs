using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.FrameSync.Rollback
{
    /// <summary>
    /// 保存命令类型与逆操作处理器的映射；恢复前必须封存，避免执行期间映射改变。
    /// </summary>
    public sealed class RollbackCommandHandlerRegistry
    {
        private readonly Dictionary<int, IRollbackCommandHandler> _handlers =
            new Dictionary<int, IRollbackCommandHandler>(16);

        private bool _sealed;

        /// <summary>
        /// 获取当前映射是否已封存。
        /// </summary>
        public bool IsSealed => _sealed;

        /// <summary>
        /// 添加非空处理器；封存后不可登记，同类型只允许重复登记同一实例。
        /// </summary>
        public void Register(IRollbackCommandHandler handler)
        {
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            if (_sealed)
            {
                throw new InvalidOperationException(
                    $"Rollback command handler registry is sealed. commandType={handler.CommandType}");
            }

            if (_handlers.TryGetValue(handler.CommandType, out var existing))
            {
                if (ReferenceEquals(existing, handler)) return;

                throw new InvalidOperationException(
                    $"Rollback command handler type already registered: {handler.CommandType}");
            }

            _handlers.Add(handler.CommandType, handler);
        }

        /// <summary>
        /// 封存映射以允许恢复，可重复调用，不解除现有登记。
        /// </summary>
        public void Seal()
        {
            _sealed = true;
        }

        /// <summary>
        /// 查找类型对应的处理器；不检查封存状态或载荷版本。
        /// </summary>
        public bool TryGet(int commandType, out IRollbackCommandHandler handler)
        {
            return _handlers.TryGetValue(commandType, out handler);
        }

        internal IRollbackCommandHandler GetRequired(int commandType, int payloadVersion)
        {
            if (!_sealed)
            {
                throw new InvalidOperationException(
                    "Rollback command handler registry must be sealed before restoring.");
            }

            if (!_handlers.TryGetValue(commandType, out var handler) || handler == null)
            {
                throw new InvalidOperationException(
                    $"Rollback command handler not found. commandType={commandType}");
            }

            if (!handler.CanRollback(payloadVersion))
            {
                throw new InvalidOperationException(
                    $"Rollback command payload version is not supported. commandType={commandType} payloadVersion={payloadVersion}");
            }

            return handler;
        }
    }
}
