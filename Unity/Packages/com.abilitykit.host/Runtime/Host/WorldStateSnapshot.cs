namespace AbilityKit.Ability.Host
{
    /// <summary>
    /// 封装一种待输出的世界快照负载；本身不包含帧号、确认游标或恢复语义。
    /// </summary>
    public readonly struct WorldStateSnapshot
    {
        /// <summary>
        /// 消费者用于识别负载编码或用途的操作码。
        /// </summary>
        public readonly int OpCode;
        /// <summary>
        /// 快照字节数组的原引用，构造值或复制值时不会复制数组。
        /// </summary>
        public readonly byte[] Payload;

        /// <summary>
        /// 保存操作码及负载引用，不解析、校验或接管负载资源。
        /// </summary>
        public WorldStateSnapshot(int opCode, byte[] payload)
        {
            OpCode = opCode;
            Payload = payload;
        }
    }
}
