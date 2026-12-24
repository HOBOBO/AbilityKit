using System;
using System.Collections.Generic;
using AbilityKit.Ability.World.Services;
using AbilityKit.Core.Logging;
using AbilityKit.Core.Mathematics;

namespace AbilityKit.Demo.Moba.Services
{
    public sealed partial class SkillRunnerRegistry
    {
        private readonly Dictionary<int, SkillPipelineRunner> _runners = new();
        private readonly IWorldClock _clock;
        private readonly IMobaBattleDiagnosticsService _diagnostics;
        private readonly IMobaBattleExceptionPolicy _exceptions;
        private readonly ISkillLogger _skillLogger;

        public SkillRunnerRegistry(
            IWorldClock clock,
            IMobaBattleDiagnosticsService diagnostics,
            IMobaBattleExceptionPolicy exceptions,
            ISkillLogger skillLogger)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _diagnostics = diagnostics;
            _exceptions = exceptions;
            _skillLogger = skillLogger;
        }

        public SkillPipelineRunner GetOrCreate(int actorId)
        {
            if (!_runners.TryGetValue(actorId, out var runner) || runner == null)
            {
                runner = new SkillPipelineRunner(actorId, _diagnostics, _exceptions, _skillLogger);
                _runners[actorId] = runner;
            }

            return runner;
        }

        internal bool TryGetRunner(int actorId, out SkillPipelineRunner runner)
            => _runners.TryGetValue(actorId, out runner) && runner != null;

        public bool FinishRecoveryForMovement(int actorId)
            => _runners.TryGetValue(actorId, out var runner) && runner.FinishRecoveryForMovement();

        public bool TryGetLatestRunningBySlot(int actorId, int slot, out SkillPipelineRunner.RunningSnapshot snapshot)
        {
            snapshot = default;
            if (actorId <= 0 || slot <= 0)
            {
                return false;
            }

            return _runners.TryGetValue(actorId, out var runner) && runner != null && runner.TryGetLatestRunningBySlot(slot, out snapshot);
        }

        public bool TryGetLatestRunning(int actorId, out SkillPipelineRunner.RunningSnapshot snapshot)
        {
            snapshot = default;
            if (actorId <= 0) return false;
            return _runners.TryGetValue(actorId, out var runner) && runner != null &&
                   runner.TryGetLatestRunning(out snapshot);
        }

        public bool TryGetRunningByInstanceId(int actorId, long instanceId, out SkillPipelineRunner.RunningSnapshot snapshot)
        {
            snapshot = default;
            if (actorId <= 0 || instanceId == 0L)
            {
                return false;
            }

            return _runners.TryGetValue(actorId, out var runner) && runner != null && runner.TryGetRunningByInstanceId(instanceId, out snapshot);
        }

        public bool TryUpdateRunningInput(int actorId, int slot, in Vec3 aimPos, in Vec3 aimDir, long targetActorId)
        {
            if (actorId <= 0 || slot <= 0)
            {
                return false;
            }

            return _runners.TryGetValue(actorId, out var runner) && runner != null && runner.UpdateInputBySlot(slot, in aimPos, in aimDir, ToActorId(targetActorId));
        }

        public bool TryUpdateRunningInput(int actorId, int slot, in Vec3 aimPos, in Vec3 aimDir,
            int targetActorId, bool hasAimPos, bool hasAimDir, bool hasTarget)
        {
            if (actorId <= 0 || slot <= 0 || targetActorId < 0) return false;
            return _runners.TryGetValue(actorId, out var runner) && runner != null &&
                runner.UpdateInputBySlot(slot, in aimPos, in aimDir, targetActorId, hasAimPos, hasAimDir, hasTarget);
        }

        public bool TrySignalRecast(int actorId, int slot)
        {
            if (actorId <= 0 || slot <= 0) return false;
            return _runners.TryGetValue(actorId, out var runner) && runner != null && runner.SignalRecastBySlot(slot);
        }

        public bool TryUpdateRunningInputAndRelease(int actorId, int slot, in Vec3 aimPos, in Vec3 aimDir, long targetActorId)
        {
            if (!TryUpdateRunningInput(actorId, slot, in aimPos, in aimDir, targetActorId))
            {
                return false;
            }

            return _runners.TryGetValue(actorId, out var runner) && runner != null && runner.MarkReleaseBySlot(slot);
        }

        public bool TryCancelBySlot(int actorId, int slot)
        {
            if (actorId <= 0 || slot <= 0)
            {
                return false;
            }

            return _runners.TryGetValue(actorId, out var runner) && runner != null && runner.CancelBySlot(slot);
        }

        public void CancelBySkillId(int actorId, int skillId)
        {
            if (actorId <= 0 || skillId <= 0)
            {
                return;
            }

            if (_runners.TryGetValue(actorId, out var runner) && runner != null)
            {
                runner.CancelBySkillId(skillId);
            }
        }

        public bool CancelAll(int actorId)
        {
            if (actorId <= 0) return false;
            if (!_runners.TryGetValue(actorId, out var runner) || runner == null || !runner.HasRunning)
                return false;

            runner.CancelAll();
            return true;
        }

        public bool CancelAndRemove(int actorId, MobaSkillRuntimeEndReason reason)
        {
            if (actorId <= 0) return false;
            if (!_runners.TryGetValue(actorId, out var runner)) return false;

            runner?.CancelAll(reason);
            return _runners.Remove(actorId);
        }

        /// <summary>
        /// 按世界时钟推进已注册的执行器，只有时间步无效时才构造告警回调。
        /// </summary>
        public void Step(int actorId)
        {
            if (actorId <= 0)
            {
                return;
            }

            if (!_runners.TryGetValue(actorId, out var runner) || runner == null)
            {
                return;
            }

            var dt = _clock.DeltaTime;
            if (dt <= 0f)
            {
                WarnInvalidStep(actorId, runner, dt);
                return;
            }

            runner.Step(dt);
        }

        private void WarnInvalidStep(int actorId, SkillPipelineRunner runner, float dt)
        {
            string Message() => $"[SkillRunnerRegistry] Step skipped: deltaTime={dt:0.####}, actor={actorId}, hasRunning={runner.HasRunning}";
            if (_diagnostics != null)
                _diagnostics.Warning("skill.runner.invalidDeltaTime", Message);
            else
                Log.Warning(Message());
        }

        public void FillRunningSnapshots(int actorId, List<SkillPipelineRunner.RunningSnapshot> buffer)
        {
            if (actorId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(actorId));
            }

            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            if (!_runners.TryGetValue(actorId, out var runner) || runner == null)
            {
                buffer.Clear();
                return;
            }

            runner.FillRunningSnapshots(buffer);
        }

        public void FillEndedSnapshots(int actorId, List<SkillPipelineRunner.RunningSnapshot> buffer)
        {
            if (actorId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(actorId));
            }

            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            if (!_runners.TryGetValue(actorId, out var runner) || runner == null)
            {
                buffer.Clear();
                return;
            }

            runner.FillEndedSnapshots(buffer);
        }

        private static int ToActorId(long actorId)
        {
            return actorId > 0 && actorId <= int.MaxValue ? (int)actorId : 0;
        }

        public void Clear()
        {
            _runners.Clear();
        }

        public void Dispose()
        {
            foreach (var kv in _runners)
            {
                kv.Value?.CancelAll();
            }

            _runners.Clear();
        }
    }
}
