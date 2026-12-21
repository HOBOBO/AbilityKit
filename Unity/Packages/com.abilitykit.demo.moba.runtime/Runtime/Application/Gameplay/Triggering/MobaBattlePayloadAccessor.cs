using AbilityKit.Demo.Moba.Events.Summon;
using AbilityKit.Demo.Moba.Events.Unit;
using AbilityKit.Demo.Moba.Minions;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Buffs;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Payload;

namespace AbilityKit.Demo.Moba.Gameplay.Triggering
{
    public static class MobaBattlePayloadFields
    {
        internal const string SkillParameterPathPrefix = "skill_level_";

        public const string AttackerActorId = "attacker_actor_id";
        public const string TargetActorId = "target_actor_id";
        internal const string SummonActorId = "summon_actor_id";
        internal const string SummonId = "summon_id";
        internal const string OwnerActorId = "owner_actor_id";
        internal const string RootOwnerActorId = "root_owner_actor_id";
        internal const string Reason = "reason";
        public const string DamageValue = "damage_value";
        public const string BaseDamage = "base_damage";
        public const string DamageRate = "damage_rate";
        public const string FlatBonus = "flat_bonus";
        public const string FinalDamage = "final_damage";
        public const string RawDamage = "raw_damage";
        public const string MitigatedDamage = "mitigated_damage";
        public const string ShieldAbsorb = "shield_absorb";
        public const string HpDamage = "hp_damage";
        public const string HealerActorId = "healer_actor_id";
        public const string HealType = "heal_type";
        public const string AllowDeadTarget = "allow_dead_target";
        public const string ChangeKind = "change_kind";
        public const string SourceActorId = "source_actor_id";
        public const string ValueType = "value_type";
        public const string RequestedValue = "requested_value";
        public const string AppliedValue = "applied_value";
        public const string OverhealValue = "overheal_value";
        public const string OldHp = "old_hp";
        public const string TargetHp = "target_hp";
        public const string TargetMaxHp = "target_max_hp";
        public const string DamageType = "damage_type";
        public const string CritType = "crit_type";
        public const string ReasonKind = "reason_kind";
        public const string ReasonParam = "reason_param";
        public const string UnitActorId = "unit_actor_id";
        public const string KillerActorId = "killer_actor_id";
        public const string ActorId = "actor_id";
        public const string Damage = "damage";
        public const string WaveId = "wave_id";
        public const string SourceTeamId = "source_team_id";
        public const string TargetTeamId = "target_team_id";
        public const string Frame = "frame";
        public const string AreaCrossingDirection = "crossing_direction";
        public const string AreaResidenceMs = "area_residence_ms";
        public const string AreaResidenceRatio = "area_residence_ratio";
        public const string ProjectileExitReason = "projectile_exit_reason";
        public const string ProjectileDistanceTravelled = "projectile_distance_travelled";
        public const string ProjectileElapsedSeconds = "projectile_elapsed_seconds";
        public const string ProjectileElapsedFrames = "projectile_elapsed_frames";
        public const string ProjectileSpawnFrame = "projectile_spawn_frame";
        public const string ProjectileSpawnPositionX = "projectile_spawn_position_x";
        public const string ProjectileSpawnPositionY = "projectile_spawn_position_y";
        public const string ProjectileSpawnPositionZ = "projectile_spawn_position_z";
        public const string ProjectileTargetHp = "projectile_target_hp";
        public const string ProjectileTargetMaxHp = "projectile_target_max_hp";
        public const string ProjectileTargetMissingHealthRatio = "projectile_target_missing_health_ratio";
        public const string ProjectileSkillLevel = "projectile_skill_level";

        public static int FieldId(string fieldName)
        {
            return StableStringId.Get("payload:" + fieldName);
        }

    }

    /// <summary>
    /// 小兵基地伤害事件的完整数值读取契约。
    /// </summary>
    [GeneratePayloadAccessor(typeof(MobaMinionBaseDamageEvent), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ActorId), nameof(MobaMinionBaseDamageEvent.ActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaMinionBaseDamageEvent), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.SourceTeamId), nameof(MobaMinionBaseDamageEvent.SourceTeamId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaMinionBaseDamageEvent), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.TargetTeamId), nameof(MobaMinionBaseDamageEvent.TargetTeamId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaMinionBaseDamageEvent), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.Damage), nameof(MobaMinionBaseDamageEvent.Damage), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaMinionBaseDamageEvent), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.WaveId), nameof(MobaMinionBaseDamageEvent.WaveId), PayloadAccessorValueKind.NarrowInt64)]
    [GeneratePayloadAccessor(typeof(MobaMinionBaseDamageEvent), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.Frame), nameof(MobaMinionBaseDamageEvent.Frame), PayloadAccessorValueKind.Int)]
    public sealed partial class MobaMinionBaseDamagePayloadAccessor
    {
    }

    [GeneratePayloadAccessor(typeof(MobaHealRequest), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.HealerActorId), nameof(MobaHealRequest.HealerActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaHealRequest), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.TargetActorId), nameof(MobaHealRequest.TargetActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaHealRequest), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.HealType), nameof(MobaHealRequest.HealType), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaHealRequest), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.RequestedValue), nameof(MobaHealRequest.Value), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(MobaHealRequest), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ReasonKind), nameof(MobaHealRequest.ReasonKind), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaHealRequest), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ReasonParam), nameof(MobaHealRequest.ReasonParam), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaHealRequest), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.AllowDeadTarget), nameof(MobaHealRequest.AllowDeadTarget), PayloadAccessorValueKind.Bool)]
    public sealed partial class MobaHealRequestPayloadAccessor
    {
    }

    [GeneratePayloadAccessor(typeof(MobaHealthChangeResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ChangeKind), nameof(MobaHealthChangeResult.Kind), PayloadAccessorValueKind.Enum)]
    [GeneratePayloadAccessor(typeof(MobaHealthChangeResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.SourceActorId), nameof(MobaHealthChangeResult.SourceActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaHealthChangeResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.TargetActorId), nameof(MobaHealthChangeResult.TargetActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaHealthChangeResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ValueType), nameof(MobaHealthChangeResult.ValueType), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaHealthChangeResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.RequestedValue), nameof(MobaHealthChangeResult.RequestedValue), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(MobaHealthChangeResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.AppliedValue), nameof(MobaHealthChangeResult.AppliedValue), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(MobaHealthChangeResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.OverhealValue), nameof(MobaHealthChangeResult.OverhealValue), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(MobaHealthChangeResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.OldHp), nameof(MobaHealthChangeResult.OldHp), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(MobaHealthChangeResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.TargetHp), nameof(MobaHealthChangeResult.TargetHp), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(MobaHealthChangeResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.TargetMaxHp), nameof(MobaHealthChangeResult.TargetMaxHp), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(MobaHealthChangeResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ReasonKind), nameof(MobaHealthChangeResult.ReasonKind), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(MobaHealthChangeResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ReasonParam), nameof(MobaHealthChangeResult.ReasonParam), PayloadAccessorValueKind.Int)]
    public sealed partial class MobaHealthChangeResultPayloadAccessor
    {
    }

    [GeneratePayloadAccessor(typeof(UnitDieEventPayload), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.UnitActorId), nameof(UnitDieEventPayload.ActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(UnitDieEventPayload), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.TargetActorId), nameof(UnitDieEventPayload.ActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(UnitDieEventPayload), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.KillerActorId), nameof(UnitDieEventPayload.KillerActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(UnitDieEventPayload), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.AttackerActorId), nameof(UnitDieEventPayload.KillerActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(UnitDieEventPayload), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.DamageType), nameof(UnitDieEventPayload.DamageType), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(UnitDieEventPayload), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ReasonKind), nameof(UnitDieEventPayload.ReasonKind), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(UnitDieEventPayload), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ReasonParam), nameof(UnitDieEventPayload.ReasonParam), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(UnitDieEventPayload), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.DamageValue), nameof(UnitDieEventPayload.DamageValue), PayloadAccessorValueKind.DoubleOnly)]
    public sealed partial class MobaUnitDiePayloadAccessor
    {
    }

    [GeneratePayloadAccessor(typeof(UnitEventPayload), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.UnitActorId), nameof(UnitEventPayload.ActorId), PayloadAccessorValueKind.Int)]
    public sealed partial class MobaUnitEventPayloadAccessor
    {
    }

    [GeneratePayloadAccessor(typeof(AttackInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.AttackerActorId), nameof(AttackInfo.AttackerActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(AttackInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.TargetActorId), nameof(AttackInfo.TargetActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(AttackInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.DamageType), nameof(AttackInfo.DamageType), PayloadAccessorValueKind.Enum)]
    [GeneratePayloadAccessor(typeof(AttackInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.CritType), nameof(AttackInfo.CritType), PayloadAccessorValueKind.Enum)]
    [GeneratePayloadAccessor(typeof(AttackInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ReasonKind), nameof(AttackInfo.ReasonKind), PayloadAccessorValueKind.Enum)]
    [GeneratePayloadAccessor(typeof(AttackInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ReasonParam), nameof(AttackInfo.ReasonParam), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(AttackInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.BaseDamage), nameof(AttackInfo.BaseDamage) + "." + nameof(CombatNumberValue.Value), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(AttackInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.DamageRate), nameof(AttackInfo.DamageRate) + "." + nameof(CombatNumberValue.Value), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(AttackInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.FlatBonus), nameof(AttackInfo.FlatBonus) + "." + nameof(CombatNumberValue.Value), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(AttackInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.FinalDamage), nameof(AttackInfo.FinalDamage) + "." + nameof(CombatNumberValue.Value), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(AttackInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.TargetHp), nameof(AttackInfo.TargetHp), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(AttackInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.TargetMaxHp), nameof(AttackInfo.TargetMaxHp), PayloadAccessorValueKind.DoubleOnly)]
    public sealed partial class MobaAttackInfoPayloadAccessor
    {
    }

    [GeneratePayloadAccessor(typeof(DamageResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.AttackerActorId), nameof(DamageResult.AttackerActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(DamageResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.TargetActorId), nameof(DamageResult.TargetActorId), PayloadAccessorValueKind.Int, FieldIdLabel = "目标 Actor")]
    [GeneratePayloadAccessor(typeof(DamageResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.DamageType), nameof(DamageResult.DamageType), PayloadAccessorValueKind.Enum)]
    [GeneratePayloadAccessor(typeof(DamageResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.CritType), nameof(DamageResult.CritType), PayloadAccessorValueKind.Enum)]
    [GeneratePayloadAccessor(typeof(DamageResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ReasonKind), nameof(DamageResult.ReasonKind), PayloadAccessorValueKind.Enum)]
    [GeneratePayloadAccessor(typeof(DamageResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ReasonParam), nameof(DamageResult.ReasonParam), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(DamageResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.DamageValue), nameof(DamageResult.Value), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(DamageResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ShieldAbsorb), nameof(DamageResult.ShieldAbsorb), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(DamageResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.TargetHp), nameof(DamageResult.TargetHp), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(DamageResult), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.TargetMaxHp), nameof(DamageResult.TargetMaxHp), PayloadAccessorValueKind.DoubleOnly)]
    public sealed partial class MobaDamageResultPayloadAccessor
    {
    }

    [GeneratePayloadAccessor(typeof(AttackCalcInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.AttackerActorId), nameof(AttackCalcInfo.Attack) + "." + nameof(AttackInfo.AttackerActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(AttackCalcInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.TargetActorId), nameof(AttackCalcInfo.Attack) + "." + nameof(AttackInfo.TargetActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(AttackCalcInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.DamageType), nameof(AttackCalcInfo.Attack) + "." + nameof(AttackInfo.DamageType), PayloadAccessorValueKind.Enum)]
    [GeneratePayloadAccessor(typeof(AttackCalcInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.CritType), nameof(AttackCalcInfo.Attack) + "." + nameof(AttackInfo.CritType), PayloadAccessorValueKind.Enum)]
    [GeneratePayloadAccessor(typeof(AttackCalcInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ReasonKind), nameof(AttackCalcInfo.Attack) + "." + nameof(AttackInfo.ReasonKind), PayloadAccessorValueKind.Enum)]
    [GeneratePayloadAccessor(typeof(AttackCalcInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ReasonParam), nameof(AttackCalcInfo.Attack) + "." + nameof(AttackInfo.ReasonParam), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(AttackCalcInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.BaseDamage), nameof(AttackCalcInfo.Attack) + "." + nameof(AttackInfo.BaseDamage) + "." + nameof(CombatNumberValue.Value), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(AttackCalcInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.DamageRate), nameof(AttackCalcInfo.Attack) + "." + nameof(AttackInfo.DamageRate) + "." + nameof(CombatNumberValue.Value), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(AttackCalcInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.FlatBonus), nameof(AttackCalcInfo.Attack) + "." + nameof(AttackInfo.FlatBonus) + "." + nameof(CombatNumberValue.Value), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(AttackCalcInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.FinalDamage), nameof(AttackCalcInfo.Attack) + "." + nameof(AttackInfo.FinalDamage) + "." + nameof(CombatNumberValue.Value), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(AttackCalcInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.RawDamage), nameof(AttackCalcInfo.RawDamage) + "." + nameof(CombatNumberValue.Value), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(AttackCalcInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.MitigatedDamage), nameof(AttackCalcInfo.MitigatedDamage) + "." + nameof(CombatNumberValue.Value), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(AttackCalcInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ShieldAbsorb), nameof(AttackCalcInfo.ShieldAbsorb) + "." + nameof(CombatNumberValue.Value), PayloadAccessorValueKind.DoubleOnly)]
    [GeneratePayloadAccessor(typeof(AttackCalcInfo), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.HpDamage), nameof(AttackCalcInfo.HpDamage) + "." + nameof(CombatNumberValue.Value), PayloadAccessorValueKind.DoubleOnly)]
    public sealed partial class MobaAttackCalcInfoPayloadAccessor
    {
    }

    /// <summary>
    /// 召唤物事件的完整数值读取契约，保留生产者提供的原始整数值。
    /// </summary>
    [GeneratePayloadAccessor(typeof(SummonEventPayload), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.SummonActorId), nameof(SummonEventPayload.SummonActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(SummonEventPayload), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.SummonId), nameof(SummonEventPayload.SummonId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(SummonEventPayload), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.OwnerActorId), nameof(SummonEventPayload.OwnerActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(SummonEventPayload), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.RootOwnerActorId), nameof(SummonEventPayload.RootOwnerActorId), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(SummonEventPayload), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.Reason), nameof(SummonEventPayload.Reason), PayloadAccessorValueKind.Int)]
    public sealed partial class MobaSummonEventPayloadAccessor
    {
    }

    [GeneratePayloadAccessor(typeof(BuffTriggerContext), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.TargetActorId), nameof(BuffTriggerContext.TargetActorId), PayloadAccessorValueKind.Int, FieldIdLabel = "目标 Actor")]
    internal sealed partial class MobaBuffStagePayloadAccessor
    {
    }

    [GeneratePayloadAccessor(typeof(AreaEventArgs), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.AreaCrossingDirection), nameof(AreaEventArgs.CrossingDirection), PayloadAccessorValueKind.Int)]
    [GeneratePayloadAccessor(typeof(AreaEventArgs), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.AreaResidenceMs), nameof(AreaEventArgs.ResidenceMs), PayloadAccessorValueKind.DoubleOnly, AvailableWhen = nameof(AreaEventArgs.HasResidenceSample), AuthoringDirectOnly = true)]
    [GeneratePayloadAccessor(typeof(AreaEventArgs), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.AreaResidenceRatio), nameof(AreaEventArgs.ResidenceRatio), PayloadAccessorValueKind.DoubleOnly, AvailableWhen = nameof(AreaEventArgs.HasResidenceSample), AuthoringDirectOnly = true)]
    public sealed partial class MobaAreaPayloadAccessor
    {
    }

    [GeneratePayloadAccessorOptions(ObjectOnly = true)]
    [GeneratePayloadAccessor(typeof(ProjectileEventArgs), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ProjectileExitReason), nameof(ProjectileEventArgs.ExitReason), PayloadAccessorValueKind.Enum, AvailableWhen = nameof(ProjectileEventArgs.HasExitReason), AuthoringDirectOnly = true)]
    public sealed partial class MobaProjectileEventPayloadAccessor
    {
    }

    [GeneratePayloadAccessorOptions(DynamicDoubleFields = true, DynamicFieldPrefix = MobaBattlePayloadFields.SkillParameterPathPrefix,
        DynamicFieldNamesProvider = typeof(SkillParameterPayloadReader))]
    [GeneratePayloadAccessor(typeof(ProjectileHitArgs), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ProjectileDistanceTravelled), nameof(ProjectileHitArgs.DistanceTravelled), PayloadAccessorValueKind.DoubleOnly, AuthoringDirectOnly = true)]
    [GeneratePayloadAccessor(typeof(ProjectileHitArgs), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ProjectileElapsedSeconds), nameof(ProjectileHitArgs.ElapsedSeconds), PayloadAccessorValueKind.DoubleOnly, AuthoringDirectOnly = true)]
    [GeneratePayloadAccessor(typeof(ProjectileHitArgs), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ProjectileElapsedFrames), nameof(ProjectileHitArgs.ElapsedFrames), PayloadAccessorValueKind.Int, AuthoringDirectOnly = true)]
    [GeneratePayloadAccessor(typeof(ProjectileHitArgs), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ProjectileSpawnFrame), nameof(ProjectileHitArgs.SpawnFrame), PayloadAccessorValueKind.Int, AuthoringDirectOnly = true)]
    [GeneratePayloadAccessor(typeof(ProjectileHitArgs), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ProjectileSpawnPositionX), nameof(ProjectileHitArgs.SpawnPosition) + "." + nameof(AbilityKit.Core.Mathematics.Vec3.X), PayloadAccessorValueKind.DoubleOnly, AuthoringDirectOnly = true)]
    [GeneratePayloadAccessor(typeof(ProjectileHitArgs), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ProjectileSpawnPositionY), nameof(ProjectileHitArgs.SpawnPosition) + "." + nameof(AbilityKit.Core.Mathematics.Vec3.Y), PayloadAccessorValueKind.DoubleOnly, AuthoringDirectOnly = true)]
    [GeneratePayloadAccessor(typeof(ProjectileHitArgs), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ProjectileSpawnPositionZ), nameof(ProjectileHitArgs.SpawnPosition) + "." + nameof(AbilityKit.Core.Mathematics.Vec3.Z), PayloadAccessorValueKind.DoubleOnly, AuthoringDirectOnly = true)]
    [GeneratePayloadAccessor(typeof(ProjectileHitArgs), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ProjectileTargetHp), nameof(ProjectileHitArgs.TargetHp), PayloadAccessorValueKind.DoubleOnly, AuthoringDirectOnly = true)]
    [GeneratePayloadAccessor(typeof(ProjectileHitArgs), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ProjectileTargetMaxHp), nameof(ProjectileHitArgs.TargetMaxHp), PayloadAccessorValueKind.DoubleOnly, AuthoringDirectOnly = true)]
    [GeneratePayloadAccessor(typeof(ProjectileHitArgs), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ProjectileTargetMissingHealthRatio), nameof(ProjectileHitArgs.TargetMissingHealthRatio), PayloadAccessorValueKind.DoubleOnly, AuthoringDirectOnly = true)]
    [GeneratePayloadAccessor(typeof(ProjectileHitArgs), typeof(MobaBattlePayloadFields), nameof(MobaBattlePayloadFields.ProjectileSkillLevel), nameof(ProjectileHitArgs.SkillLevel), PayloadAccessorValueKind.DoubleOnly, AuthoringDirectOnly = true)]
    public sealed partial class MobaProjectileHitPayloadAccessor
    {
        private static partial bool TryReadDynamicDouble(in ProjectileHitArgs args, int fieldId, out double value) =>
            args.TryGetSkillParameter(fieldId, out value);
    }
}
