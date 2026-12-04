using AbilityKit.Network.Runtime.Conditioning;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 保留示例的既有预设入口；实际连接绑定与调理由网络模块维护。
    /// </summary>
    public sealed class NetworkConditionController : NetworkConditionBinding
    {
        /// <summary>
        /// 使用预设档案快捷切换网络环境。
        /// </summary>
        /// <param name="preset">预设网络环境。</param>
        public void ApplyPreset(NetworkConditionPreset preset)
        {
            ApplyProfile(ResolvePreset(preset));
        }

        /// <summary>
        /// 一次应用双向预设和种子，只切换一次中间件。
        /// </summary>
        public void ApplyPreset(NetworkConditionPreset preset, int seed)
        {
            ApplyProfile(ResolvePreset(preset), seed);
        }

        private static NetworkConditionProfile ResolvePreset(NetworkConditionPreset preset)
        {
            switch (preset)
            {
                case NetworkConditionPreset.Ideal:
                    return NetworkConditionProfile.Ideal;
                case NetworkConditionPreset.Lan:
                    return NetworkConditionProfile.Lan;
                case NetworkConditionPreset.Mobile4G:
                    return NetworkConditionProfile.Mobile4G;
                case NetworkConditionPreset.CrossRegion:
                    return NetworkConditionProfile.CrossRegion;
                case NetworkConditionPreset.PoorWifi:
                    return NetworkConditionProfile.PoorWifi;
                case NetworkConditionPreset.LimitedBandwidth:
                    return NetworkConditionProfile.LimitedBandwidth;
                default:
                    return NetworkConditionProfile.Ideal;
            }
        }
    }

    /// <summary>
    /// 预设网络环境枚举，对应 <see cref="NetworkConditionProfile"/> 的内置预设。
    /// </summary>
    public enum NetworkConditionPreset
    {
        /// <summary>理想链路：零延迟、无丢包。作为对比基线。</summary>
        Ideal = 0,

        /// <summary>局域网：几毫秒延迟、无丢包。</summary>
        Lan = 1,

        /// <summary>典型 4G 移动网络：中等延迟 + 明显抖动。</summary>
        Mobile4G = 2,

        /// <summary>跨区域链路：高基础延迟、轻微抖动。</summary>
        CrossRegion = 3,

        /// <summary>差 WiFi：高抖动 + 可观丢包，同步模型的压力测试场景。</summary>
        PoorWifi = 4,

        /// <summary>带宽受限链路。</summary>
        LimitedBandwidth = 5,
    }
}
