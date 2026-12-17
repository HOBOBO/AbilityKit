using System;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.Host;
using AbilityKit.Core.Recording.Adapters.EventCodecs;
using AbilityKit.Core.Recording.Core;

namespace AbilityKit.Core.Recording.Adapters.Replay
{
    /// <summary>
    /// 根据录制事件类型解码负载，并在调用线程分派给相应的可选回调。
    /// </summary>
    public sealed class TypedReplayEventHandler : IReplayEventHandler
    {
        /// <summary>
        /// 接收已解码的玩家输入命令。
        /// </summary>
        public Action<PlayerInputCommand> OnInputCommand;
        /// <summary>
        /// 接收已解码的采样版本和状态哈希。
        /// </summary>
        public Action<int, WorldStateHash> OnStateHash;
        /// <summary>
        /// 接收已解码的完整世界快照。
        /// </summary>
        public Action<WorldStateSnapshot> OnSnapshot;
        /// <summary>
        /// 接收已解码的世界增量；与完整快照回调分开。
        /// </summary>
        public Action<WorldStateSnapshot> OnDelta;

        /// <summary>
        /// 未知类型被忽略；已知事件即使未设置回调也会解码，解码或回调异常向外传播。
        /// </summary>
        public void Handle(in RecordEvent e)
        {
            if (InputCommandEventCodec.TryRead(in e, out var cmd))
            {
                OnInputCommand?.Invoke(cmd);
                return;
            }

            if (StateHashEventCodec.TryRead(in e, out var version, out var hash))
            {
                OnStateHash?.Invoke(version, hash);
                return;
            }

            if (WorldSnapshotEventCodec.TryRead(in e, out var snap))
            {
                OnSnapshot?.Invoke(snap);
                return;
            }

            if (WorldDeltaEventCodec.TryRead(in e, out var delta))
            {
                OnDelta?.Invoke(delta);
            }
        }
    }
}
