using System;
using AbilityKit.Core.Markers;

namespace AbilityKit.Triggering.Runtime.Extensions
{
    /// <summary>
    /// 标记 Payload 字段访问器的 Attribute
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
    public sealed class PayloadFieldAccessorAttribute : MarkerAttribute
    {
        /// <summary>
        /// 声明扫描所得访问器对应的载荷类型。
        /// </summary>
        public Type PayloadType { get; }

        /// <summary>
        /// 保存用于匹配访问器的载荷类型，不实例化载荷。
        /// </summary>
        public PayloadFieldAccessorAttribute(Type payloadType)
        {
            PayloadType = payloadType ?? throw new ArgumentNullException(nameof(payloadType));
        }
    }

    /// <summary>
    /// 标记 Blackboard 解析器的 Attribute
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
    public sealed class BlackboardResolverAttribute : MarkerAttribute
    {
        /// <summary>
        /// 提供扫描时登记解析器所需的域标识。
        /// </summary>
        public string Domain { get; }

        /// <summary>
        /// 为可发现的黑板解析器记录归属域。
        /// </summary>
        public BlackboardResolverAttribute(string domain)
        {
            Domain = domain ?? throw new ArgumentNullException(nameof(domain));
            if (string.IsNullOrWhiteSpace(domain))
            {
                throw new ArgumentException("Domain cannot be empty", nameof(domain));
            }
        }
    }

    /// <summary>
    /// 标记 变量域 解析器的 Attribute
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
    public sealed class VarDomainResolverAttribute : MarkerAttribute
    {
        /// <summary>
        /// 提供扫描时登记解析器所需的域标识。
        /// </summary>
        public string Domain { get; }

        /// <summary>
        /// 为可发现的变量域解析器记录归属域。
        /// </summary>
        public VarDomainResolverAttribute(string domain)
        {
            Domain = domain ?? throw new ArgumentNullException(nameof(domain));
            if (string.IsNullOrWhiteSpace(domain))
            {
                throw new ArgumentException("Domain cannot be empty", nameof(domain));
            }
        }
    }
}
