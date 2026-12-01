#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.DI;

namespace AbilityKit.Ability.HotReload
{
    /// <summary>
    /// 优先按精确类型解析热修复覆盖，未命中时委托给世界解析器。
    /// </summary>
    /// <remarks>
    /// 不负责释放实例，也不提供并发修改同步。
    /// </remarks>
    public sealed class HotfixServiceOverlay : IWorldResolver
    {
        private readonly IWorldResolver _inner;
        private readonly Dictionary<Type, object> _overrides = new Dictionary<Type, object>();

        /// <summary>
        /// 使用非空世界解析器创建独立覆盖层。
        /// </summary>
        public HotfixServiceOverlay(IWorldResolver inner)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        /// <summary>
        /// 为精确服务类型设置或替换非空实例；调用方应确保实例与服务类型匹配。
        /// </summary>
        public void Set(Type serviceType, object instance)
        {
            if (serviceType == null) throw new ArgumentNullException(nameof(serviceType));
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            _overrides[serviceType] = instance;
        }

        /// <summary>
        /// 移除该类型的覆盖，恢复向世界解析器查询；不释放被移除的实例。
        /// </summary>
        public bool Remove(Type serviceType)
        {
            if (serviceType == null) throw new ArgumentNullException(nameof(serviceType));
            return _overrides.Remove(serviceType);
        }

        /// <summary>
        /// 清除全部覆盖，不释放实例或关闭底层解析器。
        /// </summary>
        public void Clear()
        {
            _overrides.Clear();
        }

        /// <summary>
        /// 查询指定类型的覆盖；不存在覆盖时使用底层解析器的解析结果。
        /// </summary>
        public object Resolve(Type serviceType)
        {
            if (serviceType == null) throw new ArgumentNullException(nameof(serviceType));

            if (_overrides.TryGetValue(serviceType, out var obj))
            {
                return obj;
            }

            return _inner.Resolve(serviceType);
        }

        /// <summary>
        /// 查询并转换为指定类型；实例类型不兼容时转换失败。
        /// </summary>
        public T Resolve<T>()
        {
            return (T)Resolve(typeof(T));
        }

        /// <summary>
        /// 尝试按类型查询覆盖或底层解析结果；类型参数为空时返回假。
        /// </summary>
        public bool TryResolve(Type serviceType, out object instance)
        {
            if (serviceType == null)
            {
                instance = null!;
                return false;
            }

            if (_overrides.TryGetValue(serviceType, out var obj))
            {
                instance = obj;
                return true;
            }

            return _inner.TryResolve(serviceType, out instance);
        }

        /// <summary>
        /// 尝试获得类型匹配的实例；已有覆盖类型不兼容时不再查询底层解析器。
        /// </summary>
        public bool TryResolve<T>(out T instance)
        {
            if (TryResolve(typeof(T), out var obj) && obj is T t)
            {
                instance = t;
                return true;
            }

            instance = default!;
            return false;
        }
    }
}
