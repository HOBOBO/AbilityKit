namespace AbilityKit.Ability.Host
{
    /// <summary>
    /// 携带世界启动时由消费者解释的操作码及字节负载，不执行解析或初始化。
    /// </summary>
    public readonly struct WorldInitData
    {
        /// <summary>
        /// 标识负载含义的启动操作码，由消费方约定。
        /// </summary>
        public readonly int OpCode;
        /// <summary>
        /// 原始负载引用，值类型的复制不会复制底层数组。
        /// </summary>
        public readonly byte[] Payload;

        /// <summary>
        /// 原样保存操作码与负载；调用方应避免在数据被消费期间改写数组。
        /// </summary>
        public WorldInitData(int opCode, byte[] payload)
        {
            OpCode = opCode;
            Payload = payload;
        }
    }
}
