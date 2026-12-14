using System;

namespace AbilityKit.Ability.Host.Extensions.FrameSync
{
    /// <summary>
    /// 调整帧同步客户端的预测窗口，不修改权威已确认的帧号。
    /// </summary>
    public interface IClientPredictionTuningControl
    {
        /// <summary>
        /// 当前配置允许超前预测的最大帧数。
        /// </summary>
        int MaxPredictionAheadFrames { get; }

        /// <summary>
        /// 当前配置的预测窗口下限，实际窗口仍可能受其他界限约束。
        /// </summary>
        int MinPredictionWindow { get; }

        /// <summary>
        /// 用新输入积压样本更新平滑值的权重，通常在零到一之间。
        /// </summary>
        float BacklogEwmaAlpha { get; }

        /// <summary>
        /// 更新允许超前的帧数，取值和最小窗口的联动由实现处理。
        /// </summary>
        void SetMaxPredictionAheadFrames(int value);

        /// <summary>
        /// 更新窗口下限，单位为帧，实际窗口仍受最大值与理想帧限制。
        /// </summary>
        void SetMinPredictionWindow(int value);

        /// <summary>
        /// 更新输入积压指数平滑的样本权重。
        /// </summary>
        void SetBacklogEwmaAlpha(float value);

        /// <summary>
        /// 恢复初始调参值，不主动重置世界帧或历史。
        /// </summary>
        void ResetDefaults();
    }
}
