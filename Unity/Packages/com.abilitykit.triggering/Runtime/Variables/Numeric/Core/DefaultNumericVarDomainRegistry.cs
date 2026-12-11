namespace AbilityKit.Triggering.Variables.Numeric
{
    /// <summary>
    /// 进程内可复用的默认变量域入口，委托给实例注册表管理映射。
    /// </summary>
    public sealed class DefaultNumericVarDomainRegistry : INumericVarDomainRegistry
    {
        /// <summary>
        /// 默认共享入口；需要独立装配的宿主应持有独立注册表。
        /// </summary>
        public static readonly DefaultNumericVarDomainRegistry Instance = new DefaultNumericVarDomainRegistry();

        private readonly NumericVarDomainRegistry _inner;

        private DefaultNumericVarDomainRegistry()
        {
            _inner = new NumericVarDomainRegistry();
        }

        /// <summary>
        /// 查询已注册的变量域；无匹配时返回 false。
        /// </summary>
        public bool TryGetDomain(string domainId, out INumericVarDomain domain)
        {
            return _inner.TryGetDomain(domainId, out domain);
        }

        /// <summary>
        /// 以域自身的标识添加或替换映射，不迁移旧域中的数据。
        /// </summary>
        public void Register(INumericVarDomain domain)
        {
            _inner.Register(domain);
        }
    }
}
