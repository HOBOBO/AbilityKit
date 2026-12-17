using System;
using AbilityKit.Ability.FrameSync;

namespace AbilityKit.Ability.FrameSync.Rollback
{
    /// <summary>
    /// 描述一条记录在日志中的逆命令，包含原执行帧、排序序号、类型及只读载荷。
    /// </summary>
    public readonly struct RollbackCommandRecord
    {
        private readonly byte[] _payload;

        internal RollbackCommandRecord(
            FrameIndex frame,
            long order,
            int commandType,
            int payloadVersion,
            byte[] payload)
        {
            Frame = frame;
            Order = order;
            CommandType = commandType;
            PayloadVersion = payloadVersion;
            _payload = payload ?? Array.Empty<byte>();
        }

        /// <summary>
        /// 获取原命令记录所属的模拟帧。
        /// </summary>
        public FrameIndex Frame { get; }

        /// <summary>
        /// 获取本代日志内分配的排序序号，用于确定逆执行顺序。
        /// </summary>
        public long Order { get; }

        /// <summary>
        /// 获取匹配逆命令处理器的类型编号。
        /// </summary>
        public int CommandType { get; }

        /// <summary>
        /// 获取描述该命令载荷格式的版本。
        /// </summary>
        public int PayloadVersion { get; }

        /// <summary>
        /// 获取日志载荷的只读视图；默认记录返回空视图。
        /// </summary>
        public ReadOnlyMemory<byte> Payload => _payload ?? Array.Empty<byte>();
    }

    /// <summary>
    /// 逆命令处理时由框架构造的上下文，携带目标帧、命令来源和当前服务入口。
    /// 处理器应按稳定标识解析所需对象，不捕获旧分支的运行时实例。
    /// </summary>
    public readonly struct RollbackCommandContext
    {
        internal RollbackCommandContext(
            FrameIndex targetFrame,
            FrameIndex commandFrame,
            long commandOrder,
            IServiceProvider services)
        {
            TargetFrame = targetFrame;
            CommandFrame = commandFrame;
            CommandOrder = commandOrder;
            Services = services;
        }

        /// <summary>
        /// 获取本次恢复要回到的目标帧。
        /// </summary>
        public FrameIndex TargetFrame { get; }

        /// <summary>
        /// 获取当前逆命令原来记录的模拟帧。
        /// </summary>
        public FrameIndex CommandFrame { get; }

        /// <summary>
        /// 获取该命令在日志中的序号。
        /// </summary>
        public long CommandOrder { get; }

        /// <summary>
        /// 获取可选的当前服务解析入口。
        /// </summary>
        public IServiceProvider Services { get; }

        /// <summary>
        /// 表示此上下文用于恢复路径，而非新的正向命令执行；始终为真。
        /// </summary>
        public bool IsRestoring => true;

        /// <summary>
        /// 从当前解析入口取指定服务；未配置、未登记或类型不符时抛出 InvalidOperationException。
        /// </summary>
        public T GetRequiredService<T>() where T : class
        {
            var service = Services?.GetService(typeof(T)) as T;
            if (service != null) return service;

            throw new InvalidOperationException(
                $"Rollback command service is not registered: {typeof(T).FullName}");
        }
    }

    /// <summary>
    /// 按稳定类型编号注册的逆命令处理器，负责校验和撤销对应版本的命令。
    /// </summary>
    public interface IRollbackCommandHandler
    {
        /// <summary>
        /// 获取处理器负责的唯一命令类型编号。
        /// </summary>
        int CommandType { get; }

        /// <summary>
        /// 判断该处理器是否接受指定载荷版本，不执行逆操作。
        /// </summary>
        bool CanRollback(int payloadVersion);

        /// <summary>
        /// 只读校验载荷及其稳定引用；发现不能撤销时抛出异常，不改变运行状态。
        /// </summary>
        void ValidateRollback(
            in RollbackCommandContext context,
            int payloadVersion,
            ReadOnlyMemory<byte> payload);

        /// <summary>
        /// 执行通过预检的逆操作；应恢复记录描述的状态，不作为新的正向命令再次入日志。
        /// </summary>
        void Rollback(
            in RollbackCommandContext context,
            int payloadVersion,
            ReadOnlyMemory<byte> payload);
    }
}
