using AbilityKit.Game.Flow.Battle.ViewEvents;
using AbilityKit.Game.Flow.Battle.ViewEvents.Snapshot;
using AbilityKit.Game.Flow.Battle.ViewEvents.Triggering;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 按视图当前来源刷新 Trigger 与快照订阅，两个入口各自保留原接线策略。
    /// </summary>
    internal sealed class ViewEventAdapterLifecycle
    {
        private readonly ViewEventSourceModePolicy _modePolicy = new ViewEventSourceModePolicy();
        private IBattleTriggerViewEventSource _triggerSource;
        private IBattleViewEventSink _triggerSink;
        private BattleSnapshotBinding _snapshotBinding;
        private IBattleViewEventSink _snapshotSink;

        public void Attach(IViewFeatureRuntime runtime)
        {
            if (runtime == null) return;

            Detach(runtime);

            Refresh(runtime);
        }

        public void Detach(IViewFeatureRuntime runtime)
        {
            if (runtime == null) return;

            var snapshotAdapter = runtime.SnapshotAdapter;
            var triggerAdapter = runtime.TriggerAdapter;
            runtime.SnapshotAdapter = null;
            runtime.TriggerAdapter = null;
            _triggerSource = null;
            _triggerSink = null;
            ClearSnapshotBinding();
            try { snapshotAdapter?.Dispose(); }
            finally { triggerAdapter?.Dispose(); }
        }

        private void ClearSnapshotBinding()
        {
            _snapshotBinding = default;
            _snapshotSink = null;
        }

        /// <summary>
        /// 刷新来源或消费者已改变的订阅；成功装配的相同绑定继续复用。
        /// </summary>
        public void Refresh(IViewFeatureRuntime runtime)
        {
            if (runtime == null) return;
            var mode = _modePolicy.Resolve(runtime.Context?.Plan.Sync.ViewEventSourceMode);
            var sink = runtime.EventSink;
            RefreshTrigger(runtime, mode, sink);
            RefreshSnapshot(runtime, mode, sink);
        }

        private void RefreshTrigger(IViewFeatureRuntime runtime, BattleViewEventSourceMode mode, IBattleViewEventSink sink)
        {
            var source = _modePolicy.ShouldUseTriggerAdapter(mode)
                ? runtime.Context?.TriggerViewEventSource
                : null;
            if (!ReferenceEquals(_triggerSource, source) ||
                !ReferenceEquals(_triggerSink, sink) ||
                (source != null && sink != null && runtime.TriggerAdapter == null))
            {
                runtime.TriggerAdapter?.Dispose();
                runtime.TriggerAdapter = null;
                _triggerSource = source;
                _triggerSink = sink;
                if (source != null && sink != null)
                {
                    var subscription = source.Subscribe(sink);
                    if (subscription != null)
                        runtime.TriggerAdapter = new BattleTriggerEventViewAdapter(subscription);
                }
            }
        }

        private void RefreshSnapshot(IViewFeatureRuntime runtime, BattleViewEventSourceMode mode, IBattleViewEventSink sink)
        {
            var context = runtime.Context;
            var snapshots = _modePolicy.ShouldUseSnapshotAdapter(mode) &&
                context != null && context.TryGetFrameSnapshots(out var current)
                ? current
                : null;
            var previous = runtime.SnapshotAdapter;
            if (previous != null && ReferenceEquals(_snapshotBinding.Snapshots, snapshots) &&
                ReferenceEquals(_snapshotSink, sink) && _snapshotBinding.IsFor(context)) return;

            runtime.SnapshotAdapter = null;
            ClearSnapshotBinding();
            previous?.Dispose();
            if (snapshots == null || sink == null) return;

            var binding = new BattleSnapshotBinding(context, snapshots);
            runtime.SnapshotAdapter = new BattleSnapshotViewAdapter(snapshots, sink,
                () => ReferenceEquals(runtime.EventSink, sink) && binding.IsFor(runtime.Context));
            /*
             * 适配器构造成功后才提交身份；失败时下一次 Refresh 仍可重试。
             */
            _snapshotBinding = binding;
            _snapshotSink = sink;
        }
    }
}
