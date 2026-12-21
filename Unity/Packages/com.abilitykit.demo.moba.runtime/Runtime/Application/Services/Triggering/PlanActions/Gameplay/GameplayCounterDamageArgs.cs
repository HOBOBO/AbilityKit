namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    /// <summary>
    /// 消费玩法计数器的强类型参数及作者化声明。
    /// </summary>
    [GenerateMobaPlanActionSchema(Systems.TriggeringConstants.Actions.ConsumeGameplayCounter,
        AuthoringDisplayName = "Consume gameplay counter", AuthoringCategory = "Action/Gameplay")]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.RequiredAll, new[] { "key_id", "scope_payload_field_id", "threshold" },
        "consume_gameplay_counter requires key_id, scope_payload_field_id and threshold.", UseLiteralDiagnostic = true)]
    public readonly struct ConsumeGameplayCounterArgs
    {
        public readonly int KeyId;
        public readonly int ScopePayloadFieldId;
        public readonly double Threshold;
        public readonly double ResetValue;
        public readonly DamageReasonKind ReasonKind;
        public readonly int ReasonParam;
        public readonly int TriggerId;
        public readonly bool PerSkillCast;

        public ConsumeGameplayCounterArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "key_id", "keyid", "id", AuthoringRequired = true)] int keyId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "scope_payload_field_id", "scope_field_id", "field_id", AuthoringRequired = true, PayloadFieldReadKind = MobaPayloadFieldReadKind.Int, PayloadFieldReadOn = typeof(DamageResult))] int scopePayloadFieldId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1, false, "threshold", "limit", AuthoringRequired = true)] double threshold,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0, false, "reset_value", "reset")] double resetValue,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)DamageReasonKind.BasicAttack, false, "reason_kind", "reasonkind", ValidateEnum = false, AuthoringNumericEnum = true)] DamageReasonKind reasonKind,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "reason_param", "reasonparam")] int reasonParam,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "trigger_id", "triggerId", "on_consume_trigger_id")] int triggerId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Bool, 0, false, "per_skill_cast", "perSkillCast", "cast_scoped")] bool perSkillCast = false)
        {
            KeyId = keyId;
            ScopePayloadFieldId = scopePayloadFieldId;
            Threshold = threshold;
            ResetValue = resetValue;
            ReasonKind = reasonKind;
            ReasonParam = reasonParam;
            TriggerId = triggerId;
            PerSkillCast = perSkillCast;
        }

        public int ResolveScopedKey(int scopeValue)
        {
            unchecked { return (KeyId * 100000) + scopeValue; }
        }
    }

    /// <summary>
    /// 按玩法计数器修饰伤害的强类型参数及作者化声明。
    /// </summary>
    [GenerateMobaPlanActionSchema(Systems.TriggeringConstants.Actions.AdjustDamageFromGameplayCounter,
        AuthoringDisplayName = "Set attack critical", AuthoringCategory = "Action/Gameplay")]
    [MobaPlanActionPresenceRule(MobaPlanActionPresenceRuleKind.RequiredAll, new[] { "key_id", "scope_payload_field_id", "threshold" },
        "adjust_damage_from_gameplay_counter requires key_id, scope_payload_field_id and threshold.", UseLiteralDiagnostic = true)]
    public readonly struct GameplayCounterDamageArgs
    {
        public readonly int KeyId;
        public readonly int ScopePayloadFieldId;
        public readonly double Threshold;
        public readonly double Value;
        public readonly int SourceId;
        public readonly DamageReasonKind ReasonKind;
        public readonly int ReasonParam;
        public readonly DamageNumberSlot NumberSlot;
        public readonly CombatNumberModifierOp Op;

        public GameplayCounterDamageArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "key_id", "keyid", "id", AuthoringRequired = true)] int keyId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "scope_payload_field_id", "scope_field_id", "field_id", AuthoringRequired = true, PayloadFieldReadKind = MobaPayloadFieldReadKind.Int)] int scopePayloadFieldId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1, false, "threshold", "limit", AuthoringRequired = true)] double threshold,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 1, false, "value", "modifier_value")] double value,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "source_id", "sourceid")] int sourceId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)DamageReasonKind.None, false, "reason_kind", "reasonkind", ValidateEnum = false, AuthoringNumericEnum = true)] DamageReasonKind reasonKind,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0, false, "reason_param", "reasonparam")] int reasonParam,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)DamageNumberSlot.BaseDamage, false, "number_slot", "slot", ValidateEnum = false, AuthoringNumericEnum = true)] DamageNumberSlot numberSlot,
            [MobaPlanActionArg(MobaPlanActionArgKind.Enum, (int)CombatNumberModifierOp.Mul, false, "op", "modifier_op", ValidateEnum = false, AuthoringNumericEnum = true)] CombatNumberModifierOp op)
        {
            KeyId = keyId; ScopePayloadFieldId = scopePayloadFieldId; Threshold = threshold;
            Value = value; SourceId = sourceId; ReasonKind = reasonKind; ReasonParam = reasonParam;
            NumberSlot = numberSlot; Op = op;
        }

        public int ResolveScopedKey(int scopeValue)
        {
            unchecked { return (KeyId * 100000) + scopeValue; }
        }
    }
}
