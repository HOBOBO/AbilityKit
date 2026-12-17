using System;
using System.Collections.Generic;

namespace AbilityKit.BehaviorTree.Execution
{
    /// <summary>
    /// 按注册时指定的泛型类型查找服务，不按继承关系或实现类型做回退。
    /// </summary>
    public sealed class DefaultServiceResolver : ServiceResolver
    {
        private readonly Dictionary<Type, object> _services = new();

        /// <summary>
        /// 注册或替换指定类型的服务，并返回当前解析器以便链式配置。
        /// </summary>
        public DefaultServiceResolver Add<T>(T service) where T : class
        {
            _services[typeof(T)] = service!;
            return this;
        }

        /// <summary>
        /// 获取指定类型的服务；未注册可用服务时抛出 <see cref="InvalidOperationException"/>。
        /// </summary>
        public T Resolve<T>() where T : class
        {
            if (!TryResolve<T>(out var service))
                throw new InvalidOperationException($"BT service '{typeof(T).Name}' is not registered.");
            return service;
        }

        /// <summary>
        /// 尝试获取指定类型的服务；未找到可用服务时返回 <see langword="false"/>，并输出空引用。
        /// </summary>
        public bool TryResolve<T>(out T service) where T : class
        {
            if (_services.TryGetValue(typeof(T), out var obj) && obj is T typed)
            {
                service = typed;
                return true;
            }

            service = null!;
            return false;
        }
    }
}
