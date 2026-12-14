using AbilityKit.Ability.Host;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Extensions.FrameSync.CatchUp
{
    /// <summary>
    /// 区分追帧请求与返回载荷，不指定传输编码。
    /// </summary>
    public enum FrameSyncCatchUpMessageKind
    {
        /// <summary>
        /// 未指定或未识别的消息种类。
        /// </summary>
        Unknown = 0,
        /// <summary>
        /// 客户端按帧区间请求输入历史。
        /// </summary>
        CatchUpRequest = 1,
        /// <summary>
        /// 返回追帧区间的逐帧输入批次。
        /// </summary>
        CatchUpPayload = 2,
    }

    /// <summary>
    /// 将客户端标识与帧输入补齐请求关联，不验证客户端身份。
    /// </summary>
    public readonly struct FrameSyncCatchUpRequestMessage
    {
        /// <summary>
        /// 请求来源的客户端标识。
        /// </summary>
        public readonly string ClientId;
        /// <summary>
        /// 请求补齐的世界和帧区间。
        /// </summary>
        public readonly FrameSyncCatchUpRequest Request;

        /// <summary>
        /// 包装给定客户端与请求，不校验区间是否可满足。
        /// </summary>
        public FrameSyncCatchUpRequestMessage(string clientId, in FrameSyncCatchUpRequest request)
        {
            ClientId = clientId;
            Request = request;
        }

        /// <summary>
        /// 按左开右闭区间包装整数帧号，不检查历史是否连续。
        /// </summary>
        public static FrameSyncCatchUpRequestMessage FromFrames(string clientId, WorldId worldId, int fromFrameExclusive, int toFrameInclusive)
        {
            return new FrameSyncCatchUpRequestMessage(clientId, new FrameSyncCatchUpRequest(worldId, new AbilityKit.Ability.FrameSync.FrameIndex(fromFrameExclusive), new AbilityKit.Ability.FrameSync.FrameIndex(toFrameInclusive)));
        }
    }

    /// <summary>
    /// 将追帧载荷关联到目标客户端，不负责发送或确认接收。
    /// </summary>
    public readonly struct FrameSyncCatchUpPayloadMessage
    {
        /// <summary>
        /// 载荷的目标客户端标识。
        /// </summary>
        public readonly string ClientId;
        /// <summary>
        /// 返回的逐帧输入批次及起始帧。
        /// </summary>
        public readonly FrameSyncCatchUpPayload Payload;

        /// <summary>
        /// 保存目标客户端与载荷；不复制底层输入数组。
        /// </summary>
        public FrameSyncCatchUpPayloadMessage(string clientId, in FrameSyncCatchUpPayload payload)
        {
            ClientId = clientId;
            Payload = payload;
        }
    }
}
