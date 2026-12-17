using MemoryPack;

namespace AbilityKit.Ability.Host
{
    /// <summary>
    /// 保存输入所属玩家的字符串标识，不执行认证或规范化。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct PlayerId
    {
        /// <summary>
        /// 保存构造时传入的玩家标识；默认值不含字符串。
        /// </summary>
        [MemoryPackOrder(0)] public readonly string Value;

        /// <summary>
        /// 保存指定玩家标识文本，不检查其是否存在于会话内。
        /// </summary>
        [MemoryPackConstructor]
        public PlayerId(string value)
        {
            Value = value;
        }

        /// <summary>
        /// 原样返回玩家标识文本，不附加格式。
        /// </summary>
        public override string ToString() => Value;
    }
}
