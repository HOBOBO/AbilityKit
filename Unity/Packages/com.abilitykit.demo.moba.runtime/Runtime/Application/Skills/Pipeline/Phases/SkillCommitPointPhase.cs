using AbilityKit.Demo.Moba.Share.Config;
using AbilityKit.Pipeline;

namespace AbilityKit.Demo.Moba.Services
{
    internal sealed class SkillCommitPointPhase : AbilityInstantPhaseBase<SkillPipelineContext>,
        IAbilityPipelinePhaseInstanceFactory<SkillPipelineContext>
    {
        private readonly SkillCommitPointPhaseDTO _specification;

        public SkillCommitPointPhase(AbilityPipelinePhaseId phaseId, SkillCommitPointPhaseDTO specification)
            : base(phaseId)
        {
            _specification = specification;
        }

        public IAbilityPipelinePhase<SkillPipelineContext> CreateRunPhase()
            => new SkillCommitPointPhase(PhaseId, _specification);

        protected override void OnInstantExecute(SkillPipelineContext context)
        {
#if NET10_0_OR_GREATER
            using var commitStage = AbilityKit.Diagnostics.ThreadStage.Begin("moba.skill.commitPoint");
#endif
            if (context?.WorldServices == null || !context.TryGetSkillRuntimeHandle(out var handle))
            {
                FailRequiredCommit(context);
                return;
            }
            if (!context.CanCommitPreparedParameters())
            {
                context.FailReason = "Cast parameter snapshot validation failed.";
                context.IsAborted = true;
                return;
            }
            var economyCommitted = false;
            if (context.WorldServices.TryResolve<MobaSkillEconomyService>(out var economy) && economy != null)
            {
                economyCommitted = economy.Commit(in handle, _specification?.CommitId);
            }
            if (_specification?.RequireEconomyReservation == true && !economyCommitted)
            {
                FailRequiredCommit(context);
                return;
            }
            if (!context.CommitPreparedParameters())
            {
                context.FailReason = "Cast parameter snapshot commit failed.";
                context.IsAborted = true;
                return;
            }
            if (context.WorldServices.TryResolve<MobaSkillWindowRuntimeService>(out var windows) && windows != null)
            {
                windows.Commit(in handle, _specification?.CommitId);
            }
        }

        private void FailRequiredCommit(SkillPipelineContext context)
        {
            if (context == null || _specification?.RequireEconomyReservation != true) return;
            context.FailReason = "Skill commit requires an active economy reservation.";
            context.IsAborted = true;
        }
    }
}
