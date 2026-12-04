using AbilityKit.Ability.FrameSync;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.HFSM.Definition;
using AbilityKit.Demo.Moba.Services.StateMachine;

namespace AbilityKit.Game.Battle.Agent
{
    internal static class CharacterHfsmGatewayStateImporter
    {
        public static bool TryApply(in GatewayStateSyncSnapshot snapshot,
            MobaActorRegistry registry, StateMachineDefinition definition,
            MobaCharacterHfsmProfileCatalog profiles = null,
            System.Func<int, StateMachineDefinition> validateDefinition = null)
        {
            if (snapshot.SchemaVersion < 2 && snapshot.PayloadOpCode == 0) return true;
            if (registry == null || snapshot.Payload == null || snapshot.Payload.Length == 0 ||
                (snapshot.PayloadOpCode != MobaCharacterHfsmRollbackProvider.DefaultKey &&
                 snapshot.PayloadOpCode != MobaCharacterHfsmWireCodec.CompressedOpCode) ||
                (snapshot.SchemaVersion >= MobaCharacterHfsmWireCodec.CompressedSchemaVersion) !=
                (snapshot.PayloadOpCode == MobaCharacterHfsmWireCodec.CompressedOpCode))
                return false;

            var provider = new MobaCharacterHfsmRollbackProvider(registry, definition, profiles: profiles);
            var bytes = MobaCharacterHfsmWireCodec.Decode(snapshot.PayloadOpCode, snapshot.Payload);
            if (validateDefinition != null)
                provider.ValidateImport(new FrameIndex(snapshot.Frame), bytes, validateDefinition);
            else provider.Import(new FrameIndex(snapshot.Frame), bytes);
            return true;
        }
    }
}
