using System;

namespace AbilityKit.Ability.World.Services
{
    /// <summary>
    /// 标记可释放的世界服务；实例归属取决于注册方式和缓存层级。
    /// </summary>
    public interface IService : IDisposable
    {
    }
}
