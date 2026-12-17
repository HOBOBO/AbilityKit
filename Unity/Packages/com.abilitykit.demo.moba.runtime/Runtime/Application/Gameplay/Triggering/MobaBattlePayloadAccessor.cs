using System;
using System.Collections.Generic;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Events.Summon;
using AbilityKit.Demo.Moba.Events.Unit;
using AbilityKit.Demo.Moba.Minions;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Projectile;
using AbilityKit.Triggering.Eventing;
using AbilityKit.Triggering.Payload;

namespace AbilityKit.Demo.Moba.Gameplay.Triggering
{
    public static class MobaBattlePayloadFields
    {
        private static readonly HashSet<int> RegisteredSkillParameterFieldIds = new HashSet<int>();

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

        /// <summary>
        /// Registers level-table parameter names as ProjectileHit payload fields.
        /// The registration is deliberately driven by loaded config so gameplay
        /// trigger validation can accept only parameters that actually exist.
        /// </summary>
        public static void RegisterSkillParameterFields(MobaConfigDatabase configs)
        {
            if (configs == null) return;
            foreach (var skill in configs.GetAllSkills())
            {
                if (skill == null || skill.LevelTableId <= 0 ||
                    !configs.TryGetSkillLevelTable(skill.LevelTableId, out var table) ||
                    table?.ParamNames == null) continue;
                foreach (var name in table.ParamNames)
                {
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var fieldId = FieldId("skill_level_" + name);
                    lock (RegisteredSkillParameterFieldIds)
                        RegisteredSkillParameterFieldIds.Add(fieldId);
                }
            }
        }

        public static bool IsRegisteredSkillParameterField(int fieldId)
        {
            lock (RegisteredSkillParameterFieldIds)
                return RegisteredSkillParameterFieldIds.Contains(fieldId);
        }

        public static bool IsKnownFieldId(int fieldId)
        {
            return MobaBattlePayloadAccessor.SupportsAttackInfoField(fieldId)
                || MobaBattlePayloadAccessor.SupportsAttackCalcInfoField(fieldId)
                || MobaBattlePayloadAccessor.SupportsDamageResultField(fieldId)
                || MobaBattlePayloadAccessor.SupportsHealRequestField(fieldId)
                || MobaBattlePayloadAccessor.SupportsHealthChangeResultField(fieldId)
                || MobaBattlePayloadAccessor.SupportsUnitDieField(fieldId)
                || MobaBattlePayloadAccessor.SupportsUnitEventField(fieldId)
                || MobaBattlePayloadAccessor.SupportsProjectileHitField(fieldId)
                || MobaBattlePayloadAccessor.SupportsAreaField(fieldId)
                || MobaBattlePayloadAccessor.SupportsProjectileEventField(fieldId)
                || IsRegisteredSkillParameterField(fieldId)
                || MobaMinionBaseDamagePayloadAccessor.SupportsField(fieldId);
        }
    }

    public sealed class MobaMinionBaseDamagePayloadAccessor :
        IPayloadIntAccessor<MobaMinionBaseDamageEvent>, IPayloadDoubleAccessor<MobaMinionBaseDamageEvent>
    {
        private static readonly int ActorId = MobaBattlePayloadFields.FieldId("actor_id");
        private static readonly int SourceTeamId = MobaBattlePayloadFields.FieldId(MobaBattlePayloadFields.SourceTeamId);
        private static readonly int TargetTeamId = MobaBattlePayloadFields.FieldId(MobaBattlePayloadFields.TargetTeamId);
        private static readonly int Damage = MobaBattlePayloadFields.FieldId("damage");
        private static readonly int Frame = MobaBattlePayloadFields.FieldId(MobaBattlePayloadFields.Frame);
        private static readonly int WaveId = MobaBattlePayloadFields.FieldId(MobaBattlePayloadFields.WaveId);

        public static bool SupportsField(int fieldId) => fieldId == ActorId || fieldId == SourceTeamId ||
            fieldId == TargetTeamId || fieldId == Damage || fieldId == Frame || fieldId == WaveId;

        public bool TryGet(in MobaMinionBaseDamageEvent args, int fieldId, out int value)
        {
            if (fieldId == ActorId) value = args.ActorId;
            else if (fieldId == SourceTeamId) value = args.SourceTeamId;
            else if (fieldId == TargetTeamId) value = args.TargetTeamId;
            else if (fieldId == Damage) value = args.Damage;
            else if (fieldId == Frame) value = args.Frame;
            else if (fieldId == WaveId) value = (int)args.WaveId;
            else { value = default; return false; }
            return true;
        }

        public bool TryGet(in MobaMinionBaseDamageEvent args, int fieldId, out double value)
        {
            if (TryGet(in args, fieldId, out int integer)) value = integer;
            else { value = default; return false; }
            return true;
        }
    }

    [GeneratePayloadFieldIds(
        typeof(MobaBattlePayloadFields),
        "SupportsAttackInfoField",
        false,
        nameof(MobaBattlePayloadFields.AttackerActorId),
        nameof(MobaBattlePayloadFields.TargetActorId),
        nameof(MobaBattlePayloadFields.DamageType),
        nameof(MobaBattlePayloadFields.CritType),
        nameof(MobaBattlePayloadFields.ReasonKind),
        nameof(MobaBattlePayloadFields.ReasonParam),
        nameof(MobaBattlePayloadFields.TargetHp),
        nameof(MobaBattlePayloadFields.TargetMaxHp),
        nameof(MobaBattlePayloadFields.BaseDamage),
        nameof(MobaBattlePayloadFields.DamageRate),
        nameof(MobaBattlePayloadFields.FlatBonus),
        nameof(MobaBattlePayloadFields.FinalDamage))]
    [GeneratePayloadFieldIds(
        typeof(MobaBattlePayloadFields),
        "SupportsAttackCalcInfoField",
        false,
        nameof(MobaBattlePayloadFields.AttackerActorId),
        nameof(MobaBattlePayloadFields.TargetActorId),
        nameof(MobaBattlePayloadFields.DamageType),
        nameof(MobaBattlePayloadFields.CritType),
        nameof(MobaBattlePayloadFields.ReasonKind),
        nameof(MobaBattlePayloadFields.ReasonParam),
        nameof(MobaBattlePayloadFields.BaseDamage),
        nameof(MobaBattlePayloadFields.DamageRate),
        nameof(MobaBattlePayloadFields.FlatBonus),
        nameof(MobaBattlePayloadFields.FinalDamage),
        nameof(MobaBattlePayloadFields.RawDamage),
        nameof(MobaBattlePayloadFields.MitigatedDamage),
        nameof(MobaBattlePayloadFields.ShieldAbsorb),
        nameof(MobaBattlePayloadFields.HpDamage))]
    [GeneratePayloadFieldIds(
        typeof(MobaBattlePayloadFields),
        "SupportsDamageResultField",
        false,
        nameof(MobaBattlePayloadFields.AttackerActorId),
        nameof(MobaBattlePayloadFields.TargetActorId),
        nameof(MobaBattlePayloadFields.DamageType),
        nameof(MobaBattlePayloadFields.CritType),
        nameof(MobaBattlePayloadFields.ReasonKind),
        nameof(MobaBattlePayloadFields.ReasonParam),
        nameof(MobaBattlePayloadFields.DamageValue),
        nameof(MobaBattlePayloadFields.ShieldAbsorb),
        nameof(MobaBattlePayloadFields.TargetHp),
        nameof(MobaBattlePayloadFields.TargetMaxHp))]
    [GeneratePayloadFieldIds(
        typeof(MobaBattlePayloadFields),
        "SupportsHealRequestField",
        false,
        nameof(MobaBattlePayloadFields.HealerActorId),
        nameof(MobaBattlePayloadFields.TargetActorId),
        nameof(MobaBattlePayloadFields.HealType),
        nameof(MobaBattlePayloadFields.RequestedValue),
        nameof(MobaBattlePayloadFields.ReasonKind),
        nameof(MobaBattlePayloadFields.ReasonParam),
        nameof(MobaBattlePayloadFields.AllowDeadTarget))]
    [GeneratePayloadFieldIds(
        typeof(MobaBattlePayloadFields),
        "SupportsHealthChangeResultField",
        false,
        nameof(MobaBattlePayloadFields.ChangeKind),
        nameof(MobaBattlePayloadFields.SourceActorId),
        nameof(MobaBattlePayloadFields.TargetActorId),
        nameof(MobaBattlePayloadFields.ValueType),
        nameof(MobaBattlePayloadFields.RequestedValue),
        nameof(MobaBattlePayloadFields.AppliedValue),
        nameof(MobaBattlePayloadFields.OverhealValue),
        nameof(MobaBattlePayloadFields.OldHp),
        nameof(MobaBattlePayloadFields.TargetHp),
        nameof(MobaBattlePayloadFields.TargetMaxHp),
        nameof(MobaBattlePayloadFields.ReasonKind),
        nameof(MobaBattlePayloadFields.ReasonParam))]
    [GeneratePayloadFieldIds(
        typeof(MobaBattlePayloadFields),
        "SupportsUnitDieField",
        false,
        nameof(MobaBattlePayloadFields.UnitActorId),
        nameof(MobaBattlePayloadFields.TargetActorId),
        nameof(MobaBattlePayloadFields.KillerActorId),
        nameof(MobaBattlePayloadFields.AttackerActorId),
        nameof(MobaBattlePayloadFields.DamageType),
        nameof(MobaBattlePayloadFields.ReasonKind),
        nameof(MobaBattlePayloadFields.ReasonParam),
        nameof(MobaBattlePayloadFields.DamageValue))]
    [GeneratePayloadFieldIds(
        typeof(MobaBattlePayloadFields),
        "SupportsUnitEventField",
        false,
        nameof(MobaBattlePayloadFields.UnitActorId))]
    [GeneratePayloadFieldIds(
        typeof(MobaBattlePayloadFields),
        "SupportsSummonField",
        false,
        nameof(MobaBattlePayloadFields.SummonActorId),
        nameof(MobaBattlePayloadFields.SummonId),
        nameof(MobaBattlePayloadFields.OwnerActorId),
        nameof(MobaBattlePayloadFields.RootOwnerActorId),
        nameof(MobaBattlePayloadFields.Reason))]
    [GeneratePayloadFieldIds(
        typeof(MobaBattlePayloadFields),
        "SupportsProjectileHitField",
        false,
        nameof(MobaBattlePayloadFields.ProjectileDistanceTravelled),
        nameof(MobaBattlePayloadFields.ProjectileElapsedSeconds),
        nameof(MobaBattlePayloadFields.ProjectileElapsedFrames),
        nameof(MobaBattlePayloadFields.ProjectileSpawnFrame),
        nameof(MobaBattlePayloadFields.ProjectileSpawnPositionX),
        nameof(MobaBattlePayloadFields.ProjectileSpawnPositionY),
        nameof(MobaBattlePayloadFields.ProjectileSpawnPositionZ),
        nameof(MobaBattlePayloadFields.ProjectileTargetHp),
        nameof(MobaBattlePayloadFields.ProjectileTargetMaxHp),
        nameof(MobaBattlePayloadFields.ProjectileTargetMissingHealthRatio),
        nameof(MobaBattlePayloadFields.ProjectileSkillLevel))]
    [GeneratePayloadFieldIds(typeof(MobaBattlePayloadFields), "SupportsAreaField", false,
        nameof(MobaBattlePayloadFields.AreaCrossingDirection),
        nameof(MobaBattlePayloadFields.AreaResidenceMs),
        nameof(MobaBattlePayloadFields.AreaResidenceRatio))]
    [GeneratePayloadFieldIds(typeof(MobaBattlePayloadFields), "SupportsProjectileEventField", false,
        nameof(MobaBattlePayloadFields.ProjectileExitReason))]
    public sealed partial class MobaBattlePayloadAccessor :
        IPayloadIntAccessor<ProjectileEventArgs>,
        IPayloadDoubleAccessor<ProjectileEventArgs>,
        IPayloadIntAccessor<AreaEventArgs>,
        IPayloadDoubleAccessor<AreaEventArgs>,
        IPayloadIntAccessor<AttackInfo>,
        IPayloadDoubleAccessor<AttackInfo>,
        IPayloadIntAccessor<AttackCalcInfo>,
        IPayloadDoubleAccessor<AttackCalcInfo>,
        IPayloadIntAccessor<DamageResult>,
        IPayloadDoubleAccessor<DamageResult>,
        IPayloadIntAccessor<MobaHealRequest>,
        IPayloadDoubleAccessor<MobaHealRequest>,
        IPayloadIntAccessor<MobaHealthChangeResult>,
        IPayloadDoubleAccessor<MobaHealthChangeResult>,
        IPayloadIntAccessor<UnitDieEventPayload>,
        IPayloadDoubleAccessor<UnitDieEventPayload>,
        IPayloadIntAccessor<UnitEventPayload>,
        IPayloadDoubleAccessor<UnitEventPayload>,
        IPayloadIntAccessor<SummonEventPayload>,
        IPayloadIntAccessor<ProjectileHitArgs>,
        IPayloadDoubleAccessor<ProjectileHitArgs>
    {
        public bool TryGet(in ProjectileEventArgs args, int fieldId, out int value)
        {
            value = 0;
            if (args == null || args.EventId != "projectile.exit" || fieldId != ProjectileExitReasonId) return false;
            value = (int)args.ExitReason;
            return true;
        }
        public bool TryGet(in ProjectileEventArgs args, int fieldId, out double value)
        { var found = TryGet(in args, fieldId, out int integer); value = integer; return found; }

        public bool TryGet(in AreaEventArgs args, int fieldId, out int value)
        {
            value = 0;
            if (args == null || fieldId != AreaCrossingDirectionId) return false;
            value = args.CrossingDirection;
            return true;
        }

        public bool TryGet(in AreaEventArgs args, int fieldId, out double value)
        {
            if (args != null && args.HasResidenceSample)
            {
                if (fieldId == AreaResidenceMsId) { value = args.ResidenceMs; return true; }
                if (fieldId == AreaResidenceRatioId) { value = args.ResidenceRatio; return true; }
            }
            var found = TryGet(in args, fieldId, out int integer);
            value = integer;
            return found;
        }

        public bool TryGet(in AttackInfo args, int fieldId, out int value)
        {
            value = 0;
            if (args == null) return false;

            if (fieldId == AttackerActorIdId)
            {
                value = args.AttackerActorId;
                return true;
            }

            if (fieldId == TargetActorIdId)
            {
                value = args.TargetActorId;
                return true;
            }

            if (fieldId == DamageTypeId)
            {
                value = (int)args.DamageType;
                return true;
            }

            if (fieldId == CritTypeId)
            {
                value = (int)args.CritType;
                return true;
            }

            if (fieldId == ReasonKindId)
            {
                value = (int)args.ReasonKind;
                return true;
            }

            if (fieldId == ReasonParamId)
            {
                value = args.ReasonParam;
                return true;
            }

            return false;
        }

        public bool TryGet(in AttackInfo args, int fieldId, out double value)
        {
            value = 0d;
            if (args == null) return false;

            if (fieldId == BaseDamageId) value = args.BaseDamage.Value;
            else if (fieldId == DamageRateId) value = args.DamageRate.Value;
            else if (fieldId == FlatBonusId) value = args.FlatBonus.Value;
            else if (fieldId == FinalDamageId) value = args.FinalDamage.Value;
            else if (fieldId == TargetHpId) value = args.TargetHp;
            else if (fieldId == TargetMaxHpId) value = args.TargetMaxHp;
            else if (TryGet(in args, fieldId, out int intValue)) value = intValue;
            else return false;

            return true;
        }

        public bool TryGet(in AttackCalcInfo args, int fieldId, out int value)
        {
            value = 0;
            return args != null && TryGet(in args.Attack, fieldId, out value);
        }

        public bool TryGet(in AttackCalcInfo args, int fieldId, out double value)
        {
            value = 0d;
            if (args == null) return false;

            if (fieldId == RawDamageId) value = args.RawDamage.Value;
            else if (fieldId == MitigatedDamageId) value = args.MitigatedDamage.Value;
            else if (fieldId == ShieldAbsorbId) value = args.ShieldAbsorb.Value;
            else if (fieldId == HpDamageId) value = args.HpDamage.Value;
            else return TryGet(in args.Attack, fieldId, out value);

            return true;
        }

        public bool TryGet(in DamageResult args, int fieldId, out int value)
        {
            value = 0;
            if (args == null) return false;

            if (fieldId == AttackerActorIdId)
            {
                value = args.AttackerActorId;
                return true;
            }

            if (fieldId == TargetActorIdId)
            {
                value = args.TargetActorId;
                return true;
            }

            if (fieldId == DamageTypeId)
            {
                value = (int)args.DamageType;
                return true;
            }

            if (fieldId == CritTypeId)
            {
                value = (int)args.CritType;
                return true;
            }

            if (fieldId == ReasonKindId)
            {
                value = (int)args.ReasonKind;
                return true;
            }

            if (fieldId == ReasonParamId)
            {
                value = args.ReasonParam;
                return true;
            }

            return false;
        }

        public bool TryGet(in DamageResult args, int fieldId, out double value)
        {
            value = 0d;
            if (args == null) return false;

            if (fieldId == DamageValueId)
            {
                value = args.Value;
                return true;
            }

            if (fieldId == ShieldAbsorbId)
            {
                value = args.ShieldAbsorb;
                return true;
            }

            if (fieldId == TargetHpId)
            {
                value = args.TargetHp;
                return true;
            }

            if (fieldId == TargetMaxHpId)
            {
                value = args.TargetMaxHp;
                return true;
            }

            if (TryGet(in args, fieldId, out int intValue))
            {
                value = intValue;
                return true;
            }

            return false;
        }

        public bool TryGet(in MobaHealRequest args, int fieldId, out int value)
        {
            if (fieldId == HealerActorIdId) value = args.HealerActorId;
            else if (fieldId == TargetActorIdId) value = args.TargetActorId;
            else if (fieldId == HealTypeId) value = args.HealType;
            else if (fieldId == ReasonKindId) value = args.ReasonKind;
            else if (fieldId == ReasonParamId) value = args.ReasonParam;
            else if (fieldId == AllowDeadTargetId) value = args.AllowDeadTarget ? 1 : 0;
            else
            {
                value = 0;
                return false;
            }

            return true;
        }

        public bool TryGet(in MobaHealRequest args, int fieldId, out double value)
        {
            if (fieldId == RequestedValueId)
            {
                value = args.Value;
                return true;
            }

            if (TryGet(in args, fieldId, out int intValue))
            {
                value = intValue;
                return true;
            }

            value = 0d;
            return false;
        }

        public bool TryGet(in MobaHealthChangeResult args, int fieldId, out int value)
        {
            if (fieldId == ChangeKindId) value = (int)args.Kind;
            else if (fieldId == SourceActorIdId) value = args.SourceActorId;
            else if (fieldId == TargetActorIdId) value = args.TargetActorId;
            else if (fieldId == ValueTypeId) value = args.ValueType;
            else if (fieldId == ReasonKindId) value = args.ReasonKind;
            else if (fieldId == ReasonParamId) value = args.ReasonParam;
            else
            {
                value = 0;
                return false;
            }

            return true;
        }

        public bool TryGet(in MobaHealthChangeResult args, int fieldId, out double value)
        {
            if (fieldId == RequestedValueId) value = args.RequestedValue;
            else if (fieldId == AppliedValueId) value = args.AppliedValue;
            else if (fieldId == OverhealValueId)
                value = args.Kind == MobaHealthChangeKind.Heal
                    ? Math.Max(0d, args.RequestedValue - args.AppliedValue)
                    : 0d;
            else if (fieldId == OldHpId) value = args.OldHp;
            else if (fieldId == TargetHpId) value = args.TargetHp;
            else if (fieldId == TargetMaxHpId) value = args.TargetMaxHp;
            else if (TryGet(in args, fieldId, out int intValue)) value = intValue;
            else
            {
                value = 0d;
                return false;
            }

            return true;
        }

        public bool TryGet(in UnitDieEventPayload args, int fieldId, out int value)
        {
            if (fieldId == UnitActorIdId || fieldId == TargetActorIdId)
            {
                value = args.ActorId;
                return true;
            }

            if (fieldId == KillerActorIdId || fieldId == AttackerActorIdId)
            {
                value = args.KillerActorId;
                return true;
            }

            if (fieldId == DamageTypeId)
            {
                value = args.DamageType;
                return true;
            }

            if (fieldId == ReasonKindId)
            {
                value = args.ReasonKind;
                return true;
            }

            if (fieldId == ReasonParamId)
            {
                value = args.ReasonParam;
                return true;
            }

            value = 0;
            return false;
        }

        public bool TryGet(in UnitDieEventPayload args, int fieldId, out double value)
        {
            if (fieldId == DamageValueId)
            {
                value = args.DamageValue;
                return true;
            }

            if (TryGet(in args, fieldId, out int intValue))
            {
                value = intValue;
                return true;
            }

            value = 0d;
            return false;
        }

        public bool TryGet(in UnitEventPayload args, int fieldId, out int value)
        {
            if (fieldId == UnitActorIdId)
            {
                value = args.ActorId;
                return true;
            }

            value = 0;
            return false;
        }

        public bool TryGet(in UnitEventPayload args, int fieldId, out double value)
        {
            if (TryGet(in args, fieldId, out int intValue))
            {
                value = intValue;
                return true;
            }

            value = 0d;
            return false;
        }

        /// <summary>
        /// 按现有字段 ID 读取召唤物事件中的原始整数；不推导所有者或重解释原因。
        /// </summary>
        public bool TryGet(in SummonEventPayload args, int fieldId, out int value)
        {
            value = 0;
            if (args == null) return false;

            if (fieldId == SummonActorIdId) value = args.SummonActorId;
            else if (fieldId == SummonIdId) value = args.SummonId;
            else if (fieldId == OwnerActorIdId) value = args.OwnerActorId;
            else if (fieldId == RootOwnerActorIdId) value = args.RootOwnerActorId;
            else if (fieldId == ReasonId) value = args.Reason;
            else return false;

            return true;
        }

        public bool TryGet(in ProjectileHitArgs args, int fieldId, out int value)
        {
            if (args == null)
            {
                value = 0;
                return false;
            }

            if (fieldId == ProjectileElapsedFramesId) value = args.ElapsedFrames;
            else if (fieldId == ProjectileSpawnFrameId) value = args.SpawnFrame;
            else
            {
                value = 0;
                return false;
            }

            return true;
        }

        public bool TryGet(in ProjectileHitArgs args, int fieldId, out double value)
        {
            if (args == null)
            {
                value = 0d;
                return false;
            }

            if (fieldId == ProjectileDistanceTravelledId) value = args.DistanceTravelled;
            else if (fieldId == ProjectileElapsedSecondsId) value = args.ElapsedSeconds;
            else if (fieldId == ProjectileElapsedFramesId) value = args.ElapsedFrames;
            else if (fieldId == ProjectileSpawnFrameId) value = args.SpawnFrame;
            else if (fieldId == ProjectileSpawnPositionXId) value = args.SpawnPosition.X;
            else if (fieldId == ProjectileSpawnPositionYId) value = args.SpawnPosition.Y;
            else if (fieldId == ProjectileSpawnPositionZId) value = args.SpawnPosition.Z;
            else if (fieldId == ProjectileTargetHpId) value = args.TargetHp;
            else if (fieldId == ProjectileTargetMaxHpId) value = args.TargetMaxHp;
            else if (fieldId == ProjectileTargetMissingHealthRatioId) value = args.TargetMissingHealthRatio;
            else if (fieldId == ProjectileSkillLevelId) value = args.SkillLevel;
            else if (args.TryGetSkillParameter(fieldId, out value)) return true;
            else
            {
                value = 0d;
                return false;
            }

            return true;
        }
    }
}
