using System;
using System.Collections.Generic;

namespace AbilityKit.Triggering.Variables.Numeric
{
    /// <summary>
    /// 提供宿主可独立持有的数值变量域注册表，不复制域实例。
    /// </summary>
    public sealed class NumericVarDomainRegistry : INumericVarDomainRegistry
    {
        private readonly Dictionary<string, INumericVarDomain> _domains;

        /// <summary>
        /// 创建空注册表，调用方随后显式登记所需变量域。
        /// </summary>
        public NumericVarDomainRegistry()
        {
            _domains = new Dictionary<string, INumericVarDomain>(StringComparer.Ordinal);
        }

        /// <summary>
        /// 查询已注册的变量域；无匹配时返回 false。
        /// </summary>
        public bool TryGetDomain(string domainId, out INumericVarDomain domain)
        {
            if (domainId == null)
            {
                domain = null;
                return false;
            }

            return _domains.TryGetValue(domainId, out domain);
        }

        /// <summary>
        /// 以域自身的标识添加或替换映射，不迁移旧域中的数据。
        /// </summary>
        public void Register(INumericVarDomain domain)
        {
            if (domain == null) throw new ArgumentNullException(nameof(domain));
            if (string.IsNullOrEmpty(domain.DomainId)) throw new ArgumentException("domain.DomainId is null or empty", nameof(domain));

            _domains[domain.DomainId] = domain;
        }
    }
}
