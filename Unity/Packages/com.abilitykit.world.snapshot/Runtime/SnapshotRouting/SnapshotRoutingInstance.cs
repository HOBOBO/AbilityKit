using System;

namespace AbilityKit.Core.Snapshots.Routing
{
    /// <summary>
    /// 持有一次快照路由装配的处理管线、命令订阅和可选的自有派发器。
    /// </summary>
    public sealed class SnapshotRoutingInstance : IDisposable
    {
        /// <summary>
        /// 接管自有派发器及已装配的管线和命令订阅，在释放时依次处理它们。
        /// </summary>
        public SnapshotRoutingInstance(FrameSnapshotDispatcher snapshots, SnapshotPipeline pipeline, SnapshotCmdHandler cmdHandler)
        {
            Snapshots = snapshots;
            ExternalDispatcher = null;
            Pipeline = pipeline;
            CmdHandler = cmdHandler;
        }

        /// <summary>
        /// 借用非空外部派发器；仅接管管线及命令订阅的清理责任。
        /// </summary>
        public SnapshotRoutingInstance(ISnapshotDispatcher externalDispatcher, SnapshotPipeline pipeline, SnapshotCmdHandler cmdHandler)
        {
            Snapshots = null;
            ExternalDispatcher = externalDispatcher ?? throw new ArgumentNullException(nameof(externalDispatcher));
            Pipeline = pipeline;
            CmdHandler = cmdHandler;
        }

        /// <summary>
        /// 获取自有派发器，借用外部派发器时为空。
        /// </summary>
        public FrameSnapshotDispatcher? Snapshots { get; }

        /// <summary>
        /// 获取借用的派发器，自有派发器模式下为空。
        /// </summary>
        public ISnapshotDispatcher? ExternalDispatcher { get; }

        /// <summary>
        /// 获取接收原始快照事件的处理管线。
        /// </summary>
        public SnapshotPipeline Pipeline { get; }

        /// <summary>
        /// 获取持有类型化命令订阅的处理器。
        /// </summary>
        public SnapshotCmdHandler CmdHandler { get; }

        /// <summary>
        /// 撤销本实例持有的订阅并释放自有派发器，不释放借用的派发器。
        /// </summary>
        public void Dispose()
        {
            Pipeline?.Dispose();
            CmdHandler?.Dispose();
            Snapshots?.Dispose();
        }
    }
}
