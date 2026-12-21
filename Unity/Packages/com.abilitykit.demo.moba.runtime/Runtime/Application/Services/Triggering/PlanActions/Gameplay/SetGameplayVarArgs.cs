using AbilityKit.Demo.Moba.Gameplay;

namespace AbilityKit.Demo.Moba.Services.Triggering.PlanActions
{
    [GenerateMobaPlanActionSchema(AbilityKit.Demo.Moba.Systems.TriggeringConstants.Actions.SetGameplayVar,
        AuthoringDisplayName = "设置玩法变量", AuthoringCategory = "Action/Gameplay")]
    public readonly struct SetGameplayVarArgs
    {
        public readonly int KeyId;
        public readonly double Value;
        public readonly int ScopePayloadFieldId;

        public SetGameplayVarArgs(
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, true, "key_id", "keyid", "id")] int keyId,
            [MobaPlanActionArg(MobaPlanActionArgKind.Float, 0d, false, "value", "amount")] double value,
            [MobaPlanActionArg(MobaPlanActionArgKind.Int, 0d, false, "scope_payload_field_id", "scopePayloadFieldId", "scope_field_id", "field_id", PayloadFieldReadKind = MobaPayloadFieldReadKind.Int, PayloadFieldAllowsZero = true)] int scopePayloadFieldId = 0)
        {
            KeyId = keyId;
            Value = value;
            ScopePayloadFieldId = scopePayloadFieldId;
        }

        public int ResolveKey(int scopeId)
        {
            return ScopePayloadFieldId == 0
                ? KeyId
                : MobaGameplayVariableKeys.ResolveScopedKey(KeyId, scopeId);
        }
    }
}
