using System;
using AbilityKit.Core.Markers;

namespace AbilityKit.Core.Snapshots.Routing
{
    /// <summary>
    /// 标记承载生成注册代码的类，并指定其快照注册项标识。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class SnapshotRegistryAttribute : MarkerAttribute
    {
        /// <summary>
        /// 获取与解码器、阶段和命令处理器声明关联的标识。
        /// </summary>
        public string RegistryId { get; }

        /// <summary>
        /// 记录注册类标识；创建特性本身不会执行注册。
        /// </summary>
        public SnapshotRegistryAttribute(string registryId)
        {
            RegistryId = registryId;
        }
    }

    /// <summary>
    /// 将方法声明为某个注册项下指定快照路由的有序处理阶段。
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
    public sealed class SnapshotPipelineStageAttribute : MarkerAttribute
    {
        /// <summary>
        /// 获取负责装配此阶段的注册项标识。
        /// </summary>
        public string RegistryId { get; }

        /// <summary>
        /// 获取此阶段处理的快照操作码。
        /// </summary>
        public int OpCode { get; }

        /// <summary>
        /// 获取阶段排序值，较小的值先执行。
        /// </summary>
        public int Order { get; }

        /// <summary>
        /// 获取阶段接收的解码载荷类型。
        /// </summary>
        public Type PayloadType { get; }

        /// <summary>
        /// 保存阶段的路由、顺序和载荷元数据，供快照注册代码生成使用。
        /// </summary>
        public SnapshotPipelineStageAttribute(string registryId, int opCode, int order, Type payloadType)
        {
            RegistryId = registryId;
            OpCode = opCode;
            Order = order;
            PayloadType = payloadType;
        }
    }

    /// <summary>
    /// 将方法声明为某个注册项下指定操作码的快照解码器。
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
    public sealed class SnapshotDecoderAttribute : MarkerAttribute
    {
        /// <summary>
        /// 获取负责装配此解码器的注册项标识。
        /// </summary>
        public string RegistryId { get; }

        /// <summary>
        /// 获取解码器读取的原始快照操作码。
        /// </summary>
        public int OpCode { get; }

        /// <summary>
        /// 获取解码器成功时输出的载荷类型。
        /// </summary>
        public Type PayloadType { get; }

        /// <summary>
        /// 保存解码方法的归属、操作码和载荷类型，不执行解码。
        /// </summary>
        public SnapshotDecoderAttribute(string registryId, int opCode, Type payloadType)
        {
            RegistryId = registryId;
            OpCode = opCode;
            PayloadType = payloadType;
        }
    }

    /// <summary>
    /// 将方法声明为某个注册项下处理已解码快照的命令处理器。
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
    public sealed class SnapshotCmdHandlerAttribute : MarkerAttribute
    {
        /// <summary>
        /// 获取负责装配此处理器的注册项标识。
        /// </summary>
        public string RegistryId { get; }

        /// <summary>
        /// 获取触发该处理器的快照操作码。
        /// </summary>
        public int OpCode { get; }

        /// <summary>
        /// 获取处理器接收的载荷类型，应与同一路由的解码器匹配。
        /// </summary>
        public Type PayloadType { get; }

        /// <summary>
        /// 保存命令处理器的路由与载荷元数据，供快照注册代码生成使用。
        /// </summary>
        public SnapshotCmdHandlerAttribute(string registryId, int opCode, Type payloadType)
        {
            RegistryId = registryId;
            OpCode = opCode;
            PayloadType = payloadType;
        }
    }
}
