using System.Collections.Generic;
using AbilityKit.Attributes.Core;

namespace AbilityKit.Attributes.Formula
{
    /// <summary>
    /// 由能提前声明属性引用的公式实现，供注册表构建依赖关系。
    /// </summary>
    public interface IAttributeDependencyProvider
    {
        /// <summary>
        /// 枚举公式直接引用的属性，不负责展开传递依赖。
        /// </summary>
        IEnumerable<AttributeId> GetDependencies();
    }
}
