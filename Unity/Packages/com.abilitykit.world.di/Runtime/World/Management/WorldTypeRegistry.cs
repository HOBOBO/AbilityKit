using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.World.Management
{
    /// <summary>
    /// 保存按区分大小写的序号字符串索引的世界构造委托；并发读写需由调用方协调。
    /// </summary>
    public sealed class WorldTypeRegistry
    {
        private readonly Dictionary<string, Func<WorldCreateOptions, IWorld>> _factories = new Dictionary<string, Func<WorldCreateOptions, IWorld>>(StringComparer.Ordinal);

        /// <summary>
        /// 为非空类型键设置构造委托；覆盖同键旧委托并返回当前注册表。
        /// </summary>
        public WorldTypeRegistry Register(string worldType, Func<WorldCreateOptions, IWorld> factory)
        {
            if (string.IsNullOrEmpty(worldType)) throw new ArgumentException(nameof(worldType));
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            _factories[worldType] = factory;
            return this;
        }

        /// <summary>
        /// 同步调用指定类型的构造委托，未注册时抛出异常；不初始化或校验返回实例。
        /// </summary>
        public IWorld Create(WorldCreateOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (!_factories.TryGetValue(options.WorldType, out var f))
            {
                throw new InvalidOperationException($"No world factory registered for type: {options.WorldType}");
            }
            return f(options);
        }
    }
}
