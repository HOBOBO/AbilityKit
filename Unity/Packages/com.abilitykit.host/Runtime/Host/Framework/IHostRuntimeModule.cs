using System;

namespace AbilityKit.Ability.Host.Framework
{
    /// <summary>
    /// 允许模块绑定宿主级回调、功能及资源；宿主装配方决定安装和卸载次序。
    /// </summary>
    public interface IHostRuntimeModule
    {
        /// <summary>
        /// 连接到指定宿主及其实际使用的配置；安装异常由装配方处理。
        /// </summary>
        void Install(HostRuntime runtime, HostRuntimeOptions options);
        /// <summary>
        /// 拆除模块登记的回调及功能，清理模块持有的运行资源；是否可重复调用由实现决定。
        /// </summary>
        void Uninstall(HostRuntime runtime, HostRuntimeOptions options);
    }

    /// <summary>
    /// 给宿主提供可选的世界步进门禁，不替代逐世界的帧提交检查。
    /// </summary>
    public interface IHostRuntimeTickGate
    {
        /// <summary>
        /// 宿主在前置回调后读取；为假时本次不执行统一世界步进及后置回调。
        /// </summary>
        bool ShouldRunWorldTick { get; }
    }
}
