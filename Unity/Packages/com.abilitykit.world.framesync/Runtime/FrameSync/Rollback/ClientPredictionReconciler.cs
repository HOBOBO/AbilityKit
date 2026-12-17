using System;

namespace AbilityKit.Ability.FrameSync.Rollback
{
    /// <summary>
    /// 比较同一帧的预测摘要与权威摘要，在发现差异时请求回滚。
    /// 本类型只报告差异，不判断目标帧是否仍可恢复，也不推进世界。
    /// </summary>
    public sealed class ClientPredictionReconciler
    {
        /// <summary>
        /// 预测摘要与同帧权威摘要不同时同步调用；回调异常传回提交摘要的调用方。
        /// </summary>
        public Action<FrameIndex> OnRollbackRequested;

        private readonly WorldStateHashRingBuffer _predicted;

        /// <summary>
        /// 使用给定的非空摘要历史，不复制已有记录。
        /// </summary>
        public ClientPredictionReconciler(WorldStateHashRingBuffer predicted)
        {
            _predicted = predicted ?? throw new ArgumentNullException(nameof(predicted));
        }

        /// <summary>
        /// 将预测摘要写入历史，以便在权威摘要到达时按帧对比。
        /// </summary>
        public void RecordPredictedHash(FrameIndex frame, WorldStateHash hash)
        {
            _predicted.Store(frame, hash);
        }

        /// <summary>
        /// 仅在找到同帧预测摘要且两者不同时返回真并请求回滚；不表示恢复已成功。
        /// </summary>
        public bool OnAuthoritativeHash(FrameIndex frame, WorldStateHash authoritative)
        {
            if (!_predicted.TryGet(frame, out var predicted))
            {
                return false;
            }

            if (predicted.Value == authoritative.Value)
            {
                return false;
            }

            OnRollbackRequested?.Invoke(frame);
            return true;
        }

        /// <summary>
        /// 清空预测摘要历史，保留已配置的回调。
        /// </summary>
        public void Clear()
        {
            _predicted.Clear();
        }
    }
}
