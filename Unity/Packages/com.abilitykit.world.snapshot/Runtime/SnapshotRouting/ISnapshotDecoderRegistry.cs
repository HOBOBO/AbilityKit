using AbilityKit.Ability.Host;

namespace AbilityKit.Core.Snapshots.Routing
{
    /// <summary>
    /// 为派发器或处理管线绑定操作码与类型化快照解码器。
    /// </summary>
    public interface ISnapshotDecoderRegistry
    {
        /// <summary>
        /// 尝试读取快照载荷；只有返回真时输出值才会交给下游。
        /// </summary>
        public delegate bool TryDecode<T>(in WorldStateSnapshot snap, out T value);

        /// <summary>
        /// 为指定操作码注册解码器，载荷类型应与后续订阅或管线阶段一致。
        /// </summary>
        void RegisterDecoder<T>(int opCode, TryDecode<T> decoder);
    }
}
