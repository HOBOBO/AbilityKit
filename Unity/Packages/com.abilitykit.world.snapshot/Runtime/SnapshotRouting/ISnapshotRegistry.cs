using System;

namespace AbilityKit.Core.Snapshots.Routing
{
    /// <summary>
    /// 描述一组可装配的快照解码器、处理阶段和命令处理器。
    /// </summary>
    public interface ISnapshotRegistry
    {
        /// <summary>
        /// 向当前路由实例写入注册项；先注册解码器，再注册依赖它的阶段或处理器。
        /// </summary>
        /// <param name="dispatcherDecoders">派发到命令订阅的解码器注册入口。</param>
        /// <param name="pipelineDecoders">管线独立使用的解码器注册入口。</param>
        /// <param name="pipeline">有序处理阶段的注册入口。</param>
        /// <param name="cmd">快照命令处理器的注册入口。</param>
        void RegisterAll(
            ISnapshotDecoderRegistry dispatcherDecoders,
            ISnapshotDecoderRegistry pipelineDecoders,
            ISnapshotPipelineStageRegistry pipeline,
            ISnapshotCmdHandlerRegistry cmd);
    }

    /// <summary>
    /// 可按标识加入目录，并由装配方决定是否启用的注册项。
    /// </summary>
    public interface IIdentifiedSnapshotRegistry : ISnapshotRegistry
    {
        /// <summary>
        /// 用于目录查找和装配筛选的标识；加入目录后应保持不变。
        /// </summary>
        string RegistryId { get; }
    }

    /// <summary>
    /// 将一组注册操作封装为委托，不参与按标识启用的筛选。
    /// </summary>
    public sealed class DelegateSnapshotRegistry : ISnapshotRegistry
    {
        private readonly Action<ISnapshotDecoderRegistry, ISnapshotDecoderRegistry, ISnapshotPipelineStageRegistry, ISnapshotCmdHandlerRegistry> _register;

        /// <summary>
        /// 保存非空注册委托；此时尚不执行注册。
        /// </summary>
        public DelegateSnapshotRegistry(Action<ISnapshotDecoderRegistry, ISnapshotDecoderRegistry, ISnapshotPipelineStageRegistry, ISnapshotCmdHandlerRegistry> register)
        {
            _register = register ?? throw new ArgumentNullException(nameof(register));
        }

        /// <summary>
        /// 将当前实例的注册入口传给委托，同步执行并向调用方传播异常。
        /// </summary>
        public void RegisterAll(
            ISnapshotDecoderRegistry dispatcherDecoders,
            ISnapshotDecoderRegistry pipelineDecoders,
            ISnapshotPipelineStageRegistry pipeline,
            ISnapshotCmdHandlerRegistry cmd)
        {
            _register(dispatcherDecoders, pipelineDecoders, pipeline, cmd);
        }
    }

    /// <summary>
    /// 将一组注册操作和供目录使用的固定标识一起封装。
    /// </summary>
    public sealed class IdentifiedDelegateSnapshotRegistry : IIdentifiedSnapshotRegistry
    {
        private readonly Action<ISnapshotDecoderRegistry, ISnapshotDecoderRegistry, ISnapshotPipelineStageRegistry, ISnapshotCmdHandlerRegistry> _register;

        /// <summary>
        /// 保存非空标识和委托，实际注册推迟到装配阶段。
        /// </summary>
        public IdentifiedDelegateSnapshotRegistry(
            string registryId,
            Action<ISnapshotDecoderRegistry, ISnapshotDecoderRegistry, ISnapshotPipelineStageRegistry, ISnapshotCmdHandlerRegistry> register)
        {
            RegistryId = registryId ?? throw new ArgumentNullException(nameof(registryId));
            _register = register ?? throw new ArgumentNullException(nameof(register));
        }

        /// <summary>
        /// 获取构造时指定的注册项标识。
        /// </summary>
        public string RegistryId { get; }

        /// <summary>
        /// 使用当前实例提供的入口执行委托；此方法自身不检查标识是否启用。
        /// </summary>
        public void RegisterAll(
            ISnapshotDecoderRegistry dispatcherDecoders,
            ISnapshotDecoderRegistry pipelineDecoders,
            ISnapshotPipelineStageRegistry pipeline,
            ISnapshotCmdHandlerRegistry cmd)
        {
            _register(dispatcherDecoders, pipelineDecoders, pipeline, cmd);
        }
    }
}
