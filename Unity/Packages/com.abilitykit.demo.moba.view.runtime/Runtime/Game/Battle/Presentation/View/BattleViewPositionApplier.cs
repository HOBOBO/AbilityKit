using UnityEngine;

namespace AbilityKit.Game.Flow
{
    internal sealed class BattleViewPositionApplier
    {
        private const float SettledCorrectionSeconds = 0.10f;
        private readonly BattleViewHandleStore _handles;
        private readonly BattleViewAttachedVfxController _attachedVfx;

        /// <summary>
        /// Frame-rate independent smoothing frequency in Hz. Effective blend
        /// factor per frame is 1 - exp(-deltaTime * SmoothingHz). Set to 0
        /// or negative to disable smoothing and write the target directly.
        /// </summary>
        public float SmoothingHz = 12f;

        /// <summary>
        /// Maximum visual turn rate in degrees per second. The simulation owns the
        /// authoritative facing; the view turns toward it progressively for a
        /// readable MOBA-style locomotion pose.
        /// </summary>
        public float TurnSpeedDegreesPerSecond = 540f;

        public BattleViewPositionApplier(BattleViewHandleStore handles, BattleViewAttachedVfxController attachedVfx)
        {
            _handles = handles;
            _attachedVfx = attachedVfx;
        }

        public void ApplyPendingPositions(float deltaTime = 0f)
        {
            _handles.ForEach((_, handle) =>
            {
                if (handle == null || handle.Destroyed) return;
                if (handle.GameObject == null) return;
                if (!handle.HasPendingPos) return;

                var pos = handle.PendingPos;
                ApplyPosition(handle, in pos, deltaTime);
            });
        }

        /// <summary>
        /// Test-only entry point that applies a single position to a single handle
        /// with an explicit deltaTime. Used by NUnit tests in this assembly to
        /// exercise smoothing and extrapolation paths without an ECS world.
        /// </summary>
        internal void ApplyPendingPositionsForTest(BattleViewHandle handle, Vector3 pos, float deltaTime)
        {
            if (handle == null || handle.GameObject == null) return;
            ApplyPosition(handle, in pos, deltaTime);
        }

        internal void ApplyPendingPositionsForTest(
            BattleViewHandle handle,
            Vector3 pos,
            Vector3 forward,
            float deltaTime)
        {
            if (handle == null || handle.GameObject == null) return;

            var horizontalForward = new Vector3(forward.x, 0f, forward.z);
            if (horizontalForward.sqrMagnitude > 0.0001f)
            {
                handle.PendingForward = horizontalForward.normalized;
                handle.HasPendingForward = true;
            }

            ApplyPosition(handle, in pos, deltaTime);
        }

        /// <summary>
        /// 应用表现时钟的插值结果。已追平的帧同步位姿不再叠加常态阻尼，
        /// 但已显示对象被回滚纠正时仍沿用原有的短时校正。
        /// </summary>
        public void ApplyInterpolatedPositions(double renderTime, float deltaTime, double? settledSampleTime = null)
        {
            _handles.ForEach((_, handle) =>
            {
                if (handle == null || handle.Destroyed) return;
                if (handle.GameObject == null) return;

                Vector3 pos;
                if (settledSampleTime.HasValue && !handle.HasLastDisplayed && handle.HasPendingPos)
                {
                    /* 首次显示从追平后的最新位姿开始，旧样本不能在下一次刷新时把模型拉回。 */
                    pos = handle.PendingPos;
                    handle.Pos.Clear();
                    handle.Pos.Add(settledSampleTime.Value, in pos);
                }
                else if (!handle.Pos.TryEvaluate(renderTime, out pos))
                {
                    if (handle.HasPendingPos) pos = handle.PendingPos;
                    else return;
                }

                ApplyPosition(handle, in pos, deltaTime, smoothUncorrected: !settledSampleTime.HasValue);
            });
        }

        private void ApplyPosition(BattleViewHandle handle, in Vector3 pos, float deltaTime, bool smoothUncorrected = true)
        {
            var go = handle.GameObject;
            var next = ResolvePosition(handle, in pos, deltaTime, smoothUncorrected);

            go.transform.position = next;
            if (handle.HasPendingForward)
            {
                var targetRotation = Quaternion.LookRotation(handle.PendingForward, Vector3.up);
                var turnStep = TurnSpeedDegreesPerSecond > 0f && deltaTime > 0f
                    ? TurnSpeedDegreesPerSecond * deltaTime
                    : float.PositiveInfinity;
                go.transform.rotation = Quaternion.RotateTowards(go.transform.rotation, targetRotation, turnStep);
            }
            handle.LastDisplayedPos = next;
            handle.HasLastDisplayed = true;
            BattleViewActorTransformRegistry.Set(handle.ActorId, go.transform);

            _attachedVfx?.SyncPosition(handle, in next);
        }

        private Vector3 ResolvePosition(BattleViewHandle handle, in Vector3 target, float deltaTime, bool smoothUncorrected)
        {
            /*
             * 新出现的对象没有可用于插值的已显示位置，池对象的位置不是它的历史。
             * 首个有效采样直接定位，已在画面中的对象才平滑移动或纠正。
             */
            if (!handle.HasLastDisplayed)
            {
                handle.SettledCorrectionPending = false;
                handle.SettledCorrectionOffset = Vector3.zero;
                handle.SettledCorrectionSecondsLeft = 0f;
                return target;
            }

            var current = handle.LastDisplayedPos;
            if (handle.SettledCorrectionPending)
            {
                handle.SettledCorrectionPending = false;
                handle.SettledCorrectionOffset = current - target;
                handle.SettledCorrectionSecondsLeft = SmoothingHz > 0f
                    ? SettledCorrectionSeconds : 0f;
                if (handle.SettledCorrectionSecondsLeft == 0f) return target;
            }

            if (handle.SettledCorrectionSecondsLeft > 0f)
            {
                handle.SettledCorrectionSecondsLeft = Mathf.Max(0f,
                    handle.SettledCorrectionSecondsLeft - Mathf.Max(0f, deltaTime));
                return target + handle.SettledCorrectionOffset *
                    (handle.SettledCorrectionSecondsLeft / SettledCorrectionSeconds);
            }

            return smoothUncorrected ? Smooth(current, target, deltaTime) : target;
        }

        private Vector3 Smooth(in Vector3 current, in Vector3 target, float deltaTime)
        {
            if (SmoothingHz <= 0f || deltaTime <= 0f)
            {
                return target;
            }

            // Frame-rate independent exponential smoothing.
            var alpha = 1f - Mathf.Exp(-deltaTime * SmoothingHz);
            if (alpha > 1f) alpha = 1f;
            return Vector3.LerpUnclamped(current, target, alpha);
        }
    }
}
