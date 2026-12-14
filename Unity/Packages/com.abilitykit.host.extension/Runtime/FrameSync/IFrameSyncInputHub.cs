using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Extensions.FrameSync
{
    /// <summary>
    /// 将客户端输入路由到帧同步世界的待处理队列，不执行命令。
    /// </summary>
    public interface IFrameSyncInputHub
    {
        /// <summary>
        /// 尝试入队；成功只表示入口受理，不等同于权威执行或确认。
        /// </summary>
        bool SubmitInput(ServerClientId clientId, WorldId worldId, PlayerInputCommand input);
    }
}
