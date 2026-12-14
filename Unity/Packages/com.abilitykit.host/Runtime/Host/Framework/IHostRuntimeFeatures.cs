using System;

namespace AbilityKit.Ability.Host.Framework
{
    /// <summary>
    /// 提供模块之间查询和替换宿主功能的类型键注册表，不参与世界服务解析。
    /// </summary>
    public interface IHostRuntimeFeatures
    {
        /// <summary>
        /// 尝试查找确切类型键的功能，不触发实例创建。
        /// </summary>
        bool TryGetFeature(Type featureType, out object feature);
        /// <summary>
        /// 在契约兼容时登记或替换实例，返回是否接受登记；不转移实例所有权。
        /// </summary>
        bool RegisterFeature(Type featureType, object feature);
        /// <summary>
        /// 移除指定类型键的当前登记，不根据实例或模块身份比对。
        /// </summary>
        bool UnregisterFeature(Type featureType);

        /// <summary>
        /// 以泛型类型为键取得已登记功能，失败时不得使用输出值。
        /// </summary>
        bool TryGetFeature<T>(out T feature);
        /// <summary>
        /// 以泛型类型为键登记功能，不以实例的具体类型替代键。
        /// </summary>
        bool RegisterFeature<T>(T feature);
        /// <summary>
        /// 按泛型类型移除当前登记，不调用生命周期方法。
        /// </summary>
        bool UnregisterFeature<T>();
    }
}
