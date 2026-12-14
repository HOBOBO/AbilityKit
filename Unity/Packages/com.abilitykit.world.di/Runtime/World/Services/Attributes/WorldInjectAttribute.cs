using System;
using AbilityKit.Core.Markers;

namespace AbilityKit.Ability.World.Services.Attributes
{
    /// <summary>
    /// 标记反射激活时按类型解析并赋值的字段或属性。
    /// </summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
    public sealed class WorldInjectAttribute : MarkerAttribute
    {
        /// <summary>
        /// 显式解析类型；为空时由激活器使用成员声明类型。
        /// </summary>
        public Type ServiceType { get; }
        /// <summary>
        /// 缺少依赖时是否令注入失败；未解析到可选依赖时保留成员原值。
        /// </summary>
        public bool Required { get; }

        /// <summary>
        /// 以成员的声明类型作为解析键，默认要求解析成功。
        /// </summary>
        public WorldInjectAttribute(bool required = true)
        {
            Required = required;
        }

        /// <summary>
        /// 指定成员注入使用的解析键及必需性；不在构造特性时校验类型兼容性。
        /// </summary>
        public WorldInjectAttribute(Type serviceType, bool required = true)
        {
            ServiceType = serviceType;
            Required = required;
        }
    }
}
