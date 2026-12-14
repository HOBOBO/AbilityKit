using System;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Extensions.FrameSync
{
    /// <summary>
    /// 提供驱动器的同步通知；输入冲刷早于世界执行，帧后通知不是逐世界提交凭据。
    /// </summary>
    public interface IFrameSyncDriverEvents
    {
        /// <summary>
        /// 订阅指定世界与帧的输入冲刷通知；回调不得修改或复用共享输入数组，也不得修改正在遍历的订阅。
        /// </summary>
        void AddInputsFlushed(Action<WorldId, FrameIndex, PlayerInputCommand[]> handler);
        /// <summary>
        /// 移除已登记的输入冲刷通知；应在回调迭代之外调用。
        /// </summary>
        void RemoveInputsFlushed(Action<WorldId, FrameIndex, PlayerInputCommand[]> handler);

        /// <summary>
        /// 订阅宿主级帧后通知，参数为帧号及本次推进的秒数；不包含世界身份。
        /// </summary>
        void AddPostStep(Action<FrameIndex, float> handler);
        /// <summary>
        /// 移除已登记的宿主帧后通知；应在回调迭代之外调用。
        /// </summary>
        void RemovePostStep(Action<FrameIndex, float> handler);
    }
}
