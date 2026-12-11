namespace AbilityKit.Triggering.Variables.Numeric
{
    /// <summary>
    /// 引用变量所需的域和局部键，不绑定当前值或存储对象。
    /// </summary>
    public readonly struct NumericVarRef
    {
        /// <summary>
        /// 定位用于解释键的宿主域。
        /// </summary>
        public readonly string DomainId;
        /// <summary>
        /// 交由该域解释的键；不要求在不同域间唯一。
        /// </summary>
        public readonly string Key;

        /// <summary>
        /// 保存域和键，暂不校验该变量能否在宿主中解析。
        /// </summary>
        public NumericVarRef(string domainId, string key)
        {
            DomainId = domainId;
            Key = key;
        }
    }
}
