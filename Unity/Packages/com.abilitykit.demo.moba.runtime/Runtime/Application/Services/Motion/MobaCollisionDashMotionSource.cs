using AbilityKit.Combat.MotionSystem.Core;
using AbilityKit.Combat.MotionSystem.Constraints;
using AbilityKit.Combat.MotionSystem.Generic;
using AbilityKit.Core.Mathematics;
using AbilityKit.Continuous;

namespace AbilityKit.Demo.Moba.Services.Motion
{
    /// <summary>A collision-ending dash. Callback and terminal latch belong to this exact source.</summary>
    public sealed class MobaCollisionDashMotionSource : IMotionSource, IMotionSnapshotSource,
        IMotionCollisionPolicySource, IMotionCompletionCollisionPolicySource
    {
        private readonly FixedDeltaMotionSource _inner;
        private MobaMotionContinuousRuntime _owner;
        private bool _hitClaimed;
        public MobaCollisionDashMotionSource(FixedDeltaMotionSource inner, MobaMotionHitTriggerRuntime callback)
        { _inner = inner; Callback = callback; }
        public MobaMotionHitTriggerRuntime Callback { get; }
        public long SourceContextId => _owner?.SourceContextId ?? 0;
        public bool HasEndpointPolicy => _inner.HasCompletionCollisionPolicy;
        public MotionCollisionConstraints EndpointPolicy => _inner.CompletionCollisionPolicy;
        public int GroupId => _inner.GroupId;
        public int Priority => _inner.Priority;
        public MotionStacking Stacking => _inner.Stacking;
        public bool IsActive => _inner.IsActive;
        public bool HasCollisionPolicy => true;
        public MotionCollisionConstraints CollisionPolicy => _inner.CollisionPolicy;
        // The last integration step must still sweep enemies, even when duration expires in Tick.
        public bool HasCompletionCollisionPolicy => true;
        public MotionCollisionConstraints CompletionCollisionPolicy => CollisionPolicy;
        internal void Bind(MobaMotionContinuousRuntime owner) { _owner = owner; }
        internal FixedDeltaMotionExactState CaptureExactMotion() => _inner.CaptureExactState();
        internal bool HitClaimed => _hitClaimed;
        internal void RestoreHitClaim(bool claimed) => _hitClaimed = claimed;
        /// <summary>
        /// 只读核对原持有者与冻结回调；不触发命中或结束。
        /// </summary>
        internal bool HasLocalOwner(MobaMotionContinuousRuntime owner, in MobaMotionHitTriggerRuntime callback) =>
            ReferenceEquals(_owner, owner) && Callback.Equals(callback) && !_hitClaimed;

        internal void ValidateExactMotion(in FixedDeltaMotionExactState state) => _inner.ValidateExactState(in state);

        /// <summary>
        /// 在同实例预检后恢复纯值并静默重绑持有者，不执行正常进入、命中或退出。
        /// </summary>
        internal void RestoreExactMotion(MobaMotionContinuousRuntime owner, in FixedDeltaMotionExactState state, bool claimed)
        {
            _inner.RestoreExactState(in state);
            _hitClaimed = claimed;
            Bind(owner);
        }
        public void Tick(int id, ref MotionState state, float dt, ref Vec3 desired) => _inner.Tick(id, ref state, dt, ref desired);
        public void Cancel() => _inner.Cancel();
        public bool TryClaimCollision()
        {
            if (_hitClaimed) return false;
            _hitClaimed = true;
            Cancel();
            _owner?.End(ContinuousEndReason.Completed);
            return true;
        }
        public bool ExportSnapshot(out MotionSourceSnapshot snapshot)
        {
            var result = _inner.ExportSnapshot(out snapshot);
            snapshot.Index = _hitClaimed ? 1 : 0;
            return result;
        }
        public bool ImportSnapshot(in MotionSourceSnapshot snapshot)
        {
            _hitClaimed = snapshot.Index != 0;
            return _inner.ImportSnapshot(in snapshot);
        }
    }
}
