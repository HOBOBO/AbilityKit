using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.Host.Extensions.FrameSync;
using AbilityKit.Ability.Host.Extensions.Time;
using AbilityKit.Ability.Host.Extensions.WorldStart;
using AbilityKit.Ability.Host.Framework;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 配置帧同步驱动与其预测历史，状态同步不使用此工厂。
    /// </summary>
    internal static class RemoteDrivenRuntimeModuleFactory
    {
        internal const int PredictionRollbackHistoryFrames = 600;
        private const int DefaultPredictionAheadMilliseconds = 1000;

        public static HostRuntimeModuleHost Create(RemoteDrivenWorldRuntimeFactoryOptions options)
        {
            return new HostRuntimeModuleHost()
                .Add(CreatePredictionModule(options))
                .Add(new ServerFrameTimeModule(
                    options.FixedDelta,
                    advanceOnHostTickFallback: false))
                .Add(new WorldAutoStartModule());
        }

        private static ClientPredictionDriverModule CreatePredictionModule(RemoteDrivenWorldRuntimeFactoryOptions options)
        {
            if (options.ResolveSettledFrames != null)
                return new ClientPredictionDriverModule(
                    resolveRemoteInputs: null,
                    resolveLocalInputs: options.EnableClientPrediction ? options.ResolveLocalInputs : _ => null,
                    resolveIdealFrameLimit: options.ResolveIdealFrameLimit,
                    inputDelayFrames: options.InputDelayFrames,
                    maxPredictionAheadFrames: options.EnableClientPrediction ? ResolveDefaultPredictionAheadFrames(options.Plan) : 0,
                    minPredictionWindow: options.EnableClientPrediction ? 4 : 0,
                    enableRollback: true,
                    rollbackHistoryFrames: PredictionRollbackHistoryFrames,
                    rollbackCaptureEveryNFrames: 1,
                    buildRollbackRegistry: options.BuildRollbackRegistry,
                    resolveSettledFrames: options.ResolveSettledFrames)
                {
                    ResolvePredictionWindowFloor = options.ResolvePredictionWindowFloor
                };

            return options.EnableClientPrediction
                ? CreateClientPredictionModule(options)
                : CreateRemoteOnlyModule(options);
        }

        private static ClientPredictionDriverModule CreateClientPredictionModule(RemoteDrivenWorldRuntimeFactoryOptions options)
        {
            return new ClientPredictionDriverModule(
                resolveRemoteInputs: options.ResolveRemoteInputs,
                resolveLocalInputs: options.ResolveLocalInputs,
                resolveIdealFrameLimit: options.ResolveIdealFrameLimit,
                inputDelayFrames: options.InputDelayFrames,
                maxPredictionAheadFrames: ResolveDefaultPredictionAheadFrames(options.Plan),
                minPredictionWindow: 1,
                backlogEwmaAlpha: 0.20f,
                enableRollback: true,
                rollbackHistoryFrames: PredictionRollbackHistoryFrames,
                rollbackCaptureEveryNFrames: 1,
                buildRollbackRegistry: options.BuildRollbackRegistry,
                buildComputeHash: options.BuildComputeHash,
                bufferOptions: options.PredictionBufferOptions);
        }

        private static int ResolveDefaultPredictionAheadFrames(BattleStartPlan plan) =>
            (int)((long)plan.World.TickRate * DefaultPredictionAheadMilliseconds / 1000);

        private static ClientPredictionDriverModule CreateRemoteOnlyModule(RemoteDrivenWorldRuntimeFactoryOptions options)
        {
            return new ClientPredictionDriverModule(
                resolveRemoteInputs: options.ResolveRemoteInputs,
                resolveLocalInputs: _ => null,
                resolveIdealFrameLimit: options.ResolveIdealFrameLimit,
                inputDelayFrames: 0,
                maxPredictionAheadFrames: 0,
                minPredictionWindow: 0,
                backlogEwmaAlpha: 0.20f,
                enableRollback: false,
                rollbackHistoryFrames: 0,
                rollbackCaptureEveryNFrames: 0,
                buildRollbackRegistry: _ => new RollbackRegistry(),
                buildComputeHash: _ => null,
                bufferOptions: options.PredictionBufferOptions);
        }
    }
}
