using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Transport
{
    /// <summary>
    /// 宿主向连接发送的消息基类，不指定序列化、送达确认或重传协议。
    /// </summary>
    public abstract class ServerMessage
    {
    }

    /// <summary>
    /// 告知消费者宿主创建了指定类型的世界，不携带世界实例或状态基线。
    /// </summary>
    public sealed class WorldCreatedMessage : ServerMessage
    {
        /// <summary>
        /// 新创建世界的身份。
        /// </summary>
        public readonly WorldId WorldId;
        /// <summary>
        /// 新创建世界的类型标识。
        /// </summary>
        public readonly string WorldType;

        /// <summary>
        /// 记录世界身份及类型，不在构造消息时创建或查找世界。
        /// </summary>
        public WorldCreatedMessage(WorldId worldId, string worldType)
        {
            WorldId = worldId;
            WorldType = worldType;
        }
    }

    /// <summary>
    /// 告知消费者宿主已经销毁指定世界，不携带实例或结束快照。
    /// </summary>
    public sealed class WorldDestroyedMessage : ServerMessage
    {
        /// <summary>
        /// 已销毁世界的身份。
        /// </summary>
        public readonly WorldId WorldId;

        /// <summary>
        /// 保存销毁通知的世界身份，不执行销毁。
        /// </summary>
        public WorldDestroyedMessage(WorldId worldId)
        {
            WorldId = worldId;
        }
    }
}
