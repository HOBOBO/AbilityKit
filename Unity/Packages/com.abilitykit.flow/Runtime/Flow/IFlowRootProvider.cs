using System;

namespace AbilityKit.Ability.Flow
{
    /// <summary>
    /// 按宿主传入的运行参数提供本次流程的根节点。
    /// </summary>
    public interface IFlowRootProvider<in TArgs>
    {
        /// <summary>
        /// 使用参数组装根节点；应保证有运行状态的节点不会与其他活动运行共享。
        /// </summary>
        IFlowNode CreateRoot(TArgs args);
    }
}
