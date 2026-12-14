using AbilityKit.Ability.World.DI;

namespace AbilityKit.Ability.World.Services
{
    /// <summary>
    /// 声明服务可由负责该次解析的入口初始化，不等同于世界整体初始化。
    /// </summary>
    public interface IWorldInitializable : IService
    {
        /// <summary>
        /// 解析入口同步执行的初始化回调，可使用传入的解析器取得该层允许的依赖。
        /// </summary>
        void OnInit(IWorldResolver services);
    }
}
