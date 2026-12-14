using System;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host.Framework;
using AbilityKit.Ability.World.Abstractions;

namespace AbilityKit.Ability.Host.Extensions.FrameSync.CatchUp
{
    /// <summary>
    /// 提供帧同步追赶的请求判定和宿主步进辅助方法。
    /// 当前不接入重连流程，不提交载荷中的输入，也不处理全量快照回退。
    /// </summary>
    public sealed class FrameSyncCatchUpClientModule : IHostRuntimeModule
    {
        private HostRuntime? _runtime;

        /// <summary>
        /// 计算追帧区间时使用的帧差上限、单批容量与安全余量。
        /// </summary>
        public FrameSyncCatchUpPolicyOptions PolicyOptions { get; set; } = FrameSyncCatchUpPolicyOptions.Default;

        /// <summary>
        /// 由上层注入的同步请求回调；返回空值表示没有拿到追帧载荷。
        /// </summary>
        public Func<FrameSyncCatchUpRequest, FrameSyncCatchUpPayload?>? SendCatchUpRequest { get; set; }

        void IHostRuntimeModule.Install(HostRuntime runtime, HostRuntimeOptions options)
        {
            _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        }

        void IHostRuntimeModule.Uninstall(HostRuntime runtime, HostRuntimeOptions options)
        {
            _runtime = null;
        }

        /// <summary>
        /// 只在策略选择请求输入时返回帧区间；无需追帧与应选择快照都返回空值。
        /// </summary>
        public FrameSyncCatchUpRequest? DecideCatchUp(
            WorldId worldId,
            FrameIndex authorityFrame,
            FrameIndex clientLastConfirmedFrame)
        {
            var decision = FrameSyncCatchUpPolicy.Decide(
                worldId,
                authorityFrame,
                clientLastConfirmedFrame,
                PolicyOptions);

            return decision.Kind switch
            {
                FrameSyncCatchUpDecisionKind.None => null,
                FrameSyncCatchUpDecisionKind.SendSnapshot => null,
                FrameSyncCatchUpDecisionKind.SendInputs => decision.CatchUpRequest,
                _ => null
            };
        }

        /// <summary>
        /// 仅用载荷的起始帧和批次数量按每秒三十步驱动宿主，不把批次写入输入链。
        /// 找不到世界、步进未达目标或发生异常时返回假，不撤回已完成的步进。
        /// </summary>
        public bool ApplyCatchUpPayload(in FrameSyncCatchUpPayload payload)
        {
            if (_runtime is null || payload.Inputs is null || payload.Inputs.Length == 0)
                return false;
            if (!_runtime.TryGetWorld(payload.WorldId, out var world))
                return false;

            try
            {
                var targetFrame = payload.StartFrame.Value + payload.Inputs.Length - 1;
                var finalFrame = WorldCatchUpDriver.CatchUpAndFeedSnapshots(
                    _runtime,
                    world,
                    lastTickedFrame: payload.StartFrame.Value - 1,
                    driveTargetFrame: targetFrame,
                    fixedDelta: 1.0f / 30f,
                    stepsBudget: payload.Inputs.Length,
                    provider: null!,
                    maxSnapshotsPerStep: 0,
                    feed: _ => { });

                return finalFrame >= targetFrame;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 有请求回调时按策略尝试取得载荷并步进；回调抛出的异常直接传播。
        /// 不产生输入请求时返回真，包含策略要求另走快照的情况；返回真不能作为已重连的凭据。
        /// </summary>
        public bool TryCatchUp(WorldId worldId, FrameIndex authorityFrame, FrameIndex clientLastConfirmedFrame)
        {
            if (SendCatchUpRequest is null)
                return false;

            var request = DecideCatchUp(worldId, authorityFrame, clientLastConfirmedFrame);
            if (request is null)
                return true;

            var payload = SendCatchUpRequest(request.Value);
            if (payload is null)
                return false;

            return ApplyCatchUpPayload(payload.Value);
        }
    }
}
