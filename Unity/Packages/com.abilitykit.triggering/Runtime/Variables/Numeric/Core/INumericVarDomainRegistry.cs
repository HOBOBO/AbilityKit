namespace AbilityKit.Triggering.Variables.Numeric
{
    /// <summary>
    /// 根据域名称定位数值变量解析器，不保存变量值。
    /// </summary>
    public interface INumericVarDomainRegistry
    {
        /// <summary>
        /// 查询已注册的变量域；无匹配时返回 false。
        /// </summary>
        bool TryGetDomain(string domainId, out INumericVarDomain domain);
    }
}
