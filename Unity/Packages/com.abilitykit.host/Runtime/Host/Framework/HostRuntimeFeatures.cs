using System;
using System.Collections.Generic;

namespace AbilityKit.Ability.Host.Framework
{
    /// <summary>
    /// 以确切的契约类型为键保存每个宿主的功能实例；调用方负责串行访问和资源释放。
    /// </summary>
    public sealed class HostRuntimeFeatures : IHostRuntimeFeatures
    {
        private readonly Dictionary<Type, object> _map = new Dictionary<Type, object>();

        /// <summary>
        /// 仅按类型键读取已登记实例，不搜索基类或接口；未命中时输出空引用。
        /// </summary>
        public bool TryGetFeature(Type featureType, out object feature)
        {
            if (featureType == null)
            {
                feature = null;
                return false;
            }

            return _map.TryGetValue(featureType, out feature);
        }

        /// <summary>
        /// 登记可赋值给契约的非空实例；替换同键旧值但不释放它，非法参数返回假且保持原登记。
        /// </summary>
        public bool RegisterFeature(Type featureType, object feature)
        {
            if (featureType == null) return false;
            if (feature == null) return false;
            if (!featureType.IsAssignableFrom(feature.GetType())) return false;

            _map[featureType] = feature;
            return true;
        }

        /// <summary>
        /// 按确切键移除登记，不检查登记来源或释放被移除实例；空键返回假。
        /// </summary>
        public bool UnregisterFeature(Type featureType)
        {
            if (featureType == null) return false;
            return _map.Remove(featureType);
        }

        /// <summary>
        /// 按泛型契约查找可赋值结果，失败时输出该类型的默认值。
        /// </summary>
        public bool TryGetFeature<T>(out T feature)
        {
            if (TryGetFeature(typeof(T), out var obj) && obj is T t)
            {
                feature = t;
                return true;
            }

            feature = default;
            return false;
        }

        /// <summary>
        /// 将泛型契约用作登记键，而不是实例的运行时类型；同键登记被覆盖。
        /// </summary>
        public bool RegisterFeature<T>(T feature)
        {
            return RegisterFeature(typeof(T), feature);
        }

        /// <summary>
        /// 按泛型契约移除当前登记，返回是否有条目被移除。
        /// </summary>
        public bool UnregisterFeature<T>()
        {
            return UnregisterFeature(typeof(T));
        }
    }
}
