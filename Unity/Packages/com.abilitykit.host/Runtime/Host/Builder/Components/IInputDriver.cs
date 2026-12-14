using System;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host.Framework;
using AbilityKit.Ability.Host.Transport;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Builder.Components
{
    /// <summary>
    /// 将玩家命令交给宿主输入分发链，不承诺输入已获权威确认或执行。
    /// </summary>
    public interface IInputDriver
    {
        /// <summary>
        /// 绑定宿主和实际生效的回调选项，由实现决定在哪个阶段分发输入。
        /// </summary>
        void Attach(HostRuntime runtime, HostRuntimeOptions options);

        /// <summary>
        /// 解除宿主绑定；如何处理未分发输入和订阅由实现定义。
        /// </summary>
        void Detach();

        /// <summary>
        /// 向指定世界提交一条输入；返回真只表示驱动器受理。
        /// </summary>
        bool SubmitInput(ServerClientId clientId, WorldId worldId, PlayerInputCommand input);

        /// <summary>
        /// 登记输入批次分发回调；执行线程、帧号和批次引用约定由实现定义。
        /// </summary>
        void AddInputsFlushed(Action<WorldId, FrameIndex, PlayerInputCommand[]> handler);
        /// <summary>
        /// 移除先前注册的输入分发回调；应在没有分发回调的阶段调用。
        /// </summary>
        void RemoveInputsFlushed(Action<WorldId, FrameIndex, PlayerInputCommand[]> handler);
    }
}
