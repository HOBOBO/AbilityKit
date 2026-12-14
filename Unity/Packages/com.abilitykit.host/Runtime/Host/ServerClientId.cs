namespace AbilityKit.Ability.Host
{
    /// <summary>
    /// 包装宿主连接的字符串标识；默认值可能不含标识，不验证唯一性。
    /// </summary>
    public readonly struct ServerClientId
    {
        /// <summary>
        /// 原样保存的客户端标识，构造及访问均不规范化。
        /// </summary>
        public readonly string Value;

        /// <summary>
        /// 保存给定字符串，不校验其是否非空或已登记。
        /// </summary>
        public ServerClientId(string value)
        {
            Value = value;
        }

        /// <summary>
        /// 原样返回标识；底层值为空引用时也返回空引用。
        /// </summary>
        public override string ToString() => Value;
    }
}
