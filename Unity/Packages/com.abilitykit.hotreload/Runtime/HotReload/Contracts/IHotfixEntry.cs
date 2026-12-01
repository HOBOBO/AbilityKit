using AbilityKit.Ability.World.DI;

namespace AbilityKit.Ability.HotReload
{
    /// <summary>
    /// 定义由宿主选择的热修复安装与卸载入口。
    /// </summary>
    public interface IHotfixEntry
    {
        /// <summary>
        /// 获取供调用方识别热修复入口的名称。
        /// </summary>
        string Name { get; }

        /// <summary>
        /// 向候选系统集合登记系统；传入的服务解析器属于本候选。
        /// </summary>
        /// <remarks>
        /// 候选未提交时不会调用其卸载入口；候选系统和宿主应负责补偿各自的外部副作用。
        /// </remarks>
        void Install(global::Entitas.IContexts contexts, global::Entitas.Systems systems, IWorldResolver services);

        /// <summary>
        /// 清理已提交入口的业务资源；系统参数是世界主系统集合，服务参数是该入口原有的覆盖解析器。
        /// </summary>
        void Uninstall(global::Entitas.IContexts contexts, global::Entitas.Systems systems, IWorldResolver services);
    }
}
