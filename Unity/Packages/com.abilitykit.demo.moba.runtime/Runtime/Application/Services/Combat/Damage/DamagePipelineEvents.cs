namespace AbilityKit.Demo.Moba.Services
{
    using AbilityKit.Demo.Moba.Systems;

    [MobaTriggerEvent(DamagePipelineEvents.AttackCreated, typeof(AttackInfo), BindingMember = nameof(DamagePipelineEvents.AttackCreated))]
    [MobaTriggerEvent(DamagePipelineEvents.BeforeCalc, typeof(AttackInfo), BindingMember = nameof(DamagePipelineEvents.BeforeCalc))]
    [MobaTriggerEvent(DamagePipelineEvents.CalcBegin, typeof(AttackCalcInfo), BindingMember = nameof(DamagePipelineEvents.CalcBegin))]
    [MobaTriggerEvent(DamagePipelineEvents.AfterBase, typeof(AttackCalcInfo), BindingMember = nameof(DamagePipelineEvents.AfterBase))]
    [MobaTriggerEvent(DamagePipelineEvents.AfterMitigate, typeof(AttackCalcInfo), BindingMember = nameof(DamagePipelineEvents.AfterMitigate))]
    [MobaTriggerEvent(DamagePipelineEvents.AfterShield, typeof(AttackCalcInfo), BindingMember = nameof(DamagePipelineEvents.AfterShield))]
    [MobaTriggerEvent(DamagePipelineEvents.CalcFinal, typeof(AttackCalcInfo), BindingMember = nameof(DamagePipelineEvents.CalcFinal))]
    [MobaTriggerEvent(DamagePipelineEvents.BeforeApply, typeof(AttackCalcInfo), BindingMember = nameof(DamagePipelineEvents.BeforeApply))]
    [MobaTriggerEvent(DamagePipelineEvents.AfterApply, typeof(DamageResult), BindingMember = nameof(DamagePipelineEvents.AfterApply), Publication = MobaTriggerPublication.IncludesObject)]
    [MobaTriggerEvent(DamagePipelineEvents.HealthCommitted, typeof(MobaHealthChangeResult), GlobalObjectChannel = true, BindingMember = nameof(DamagePipelineEvents.HealthCommitted))]
    public static partial class DamagePipelineEvents
    {
        public const string AttackCreated = "damage.attack.created";
        public const string BeforeCalc = "damage.attack.before_calc";

        public const string CalcBegin = "damage.calc.begin";
        public const string AfterBase = "damage.calc.after_base";
        public const string AfterMitigate = "damage.calc.after_mitigate";
        public const string AfterShield = "damage.calc.after_shield";
        public const string CalcFinal = "damage.calc.final";

        public const string BeforeApply = "damage.apply.before";
        public const string AfterApply = "damage.apply.after";
        public const string HealthCommitted = "health.change.committed";

    }
}
