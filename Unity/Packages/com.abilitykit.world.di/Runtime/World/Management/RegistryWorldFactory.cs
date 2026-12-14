using System;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.World.Management
{
    /// <summary>
    /// 通过世界类型注册表选择构造委托，不额外初始化世界。
    /// </summary>
    public sealed class RegistryWorldFactory : IWorldFactory
    {
        private readonly WorldTypeRegistry _registry;

        /// <summary>
        /// 绑定用于后续创建请求的注册表；不接受空引用。
        /// </summary>
        public RegistryWorldFactory(WorldTypeRegistry registry)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        /// <summary>
        /// 将选项传给注册表并原样返回构造委托的结果；构造异常向调用方传播。
        /// </summary>
        public IWorld Create(WorldCreateOptions options)
        {
            return _registry.Create(options);
        }
    }
}
