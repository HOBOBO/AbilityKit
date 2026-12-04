using System;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.Host;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Protocol.Moba;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    internal static class BattleInputCommandFactory
    {
        public static PlayerInputCommand CreateMove(int frame, PlayerId playerId, float dx, float dz)
        {
            return Create(frame, playerId, MobaOpCodes.Input.Move, MobaMoveCodec.Serialize(dx, dz));
        }

        /// <summary>
        /// 构建位置 GM 请求；实际准入与领域校验由执行宿主决定。
        /// </summary>
        public static PlayerInputCommand CreateDebugSetPosition(int frame, PlayerId player, Vec3 position) =>
            Create(frame, player, MobaOpCodes.Input.DebugSetPosition,
                MobaGmInputCodec.SerializePosition(position.X, position.Y, position.Z));

        /// <summary>
        /// 构建当前资源 GM 请求，数值为 Q32.32 原始值。
        /// </summary>
        public static PlayerInputCommand CreateDebugSetResource(int frame, PlayerId player, MobaGmResource resource, long raw) =>
            Create(frame, player, MobaOpCodes.Input.DebugSetResource, MobaGmInputCodec.SerializeResource(resource, raw));

        public static PlayerInputCommand CreateSkillSlot(
            int frame,
            PlayerId playerId,
            int slot,
            int predictionKey = 0,
            long inputSequence = 0L,
            int entityVersion = 0,
            int interruptEpoch = 0)
        {
            var evt = CreateSkillSlotPress(frame, slot, predictionKey, inputSequence, entityVersion, interruptEpoch);
            return Create(frame, playerId, MobaOpCodes.Input.SkillInput, SkillInputCodec.Serialize(in evt));
        }

        /// <summary>
        /// 在封包前构造普通槽位按键，供本地固定步和正常命令提交共用。
        /// </summary>
        internal static SkillInputEvent CreateSkillSlotPress(int frame, int slot, int predictionKey,
            long inputSequence, int entityVersion, int interruptEpoch) =>
            new SkillInputEvent(
                slot: slot,
                phase: SkillInputPhase.Press,
                predictionKey: predictionKey,
                targetFrame: frame,
                inputSequence: inputSequence,
                entityVersion: entityVersion,
                interruptEpoch: interruptEpoch);

        public static PlayerInputCommand CreateDebugSpawnUnit(
            int frame,
            PlayerId playerId,
            MobaDebugSpawnUnitRelation relation)
        {
            return Create(
                frame,
                playerId,
                MobaOpCodes.Input.DebugSpawnUnit,
                MobaDebugSpawnUnitCodec.Serialize(relation));
        }

        public static PlayerInputCommand CreateDebugReplaceHero(
            int frame,
            PlayerId playerId,
            int heroId)
        {
            return Create(
                frame,
                playerId,
                MobaOpCodes.Input.DebugReplaceHero,
                MobaDebugReplaceHeroCodec.Serialize(heroId));
        }

        public static PlayerInputCommand CreateSkillAimRelease(
            int frame,
            PlayerId playerId,
            int slot,
            float aimPosX,
            float aimPosY,
            float aimPosZ,
            float aimDirX,
            float aimDirY,
            float aimDirZ,
            int predictionKey = 0,
            long inputSequence = 0L,
            int entityVersion = 0,
            int interruptEpoch = 0)
        {
            var aimPos = new Vec3(aimPosX, aimPosY, aimPosZ);
            var aimDir = new Vec3(aimDirX, aimDirY, aimDirZ);
            var evt = new SkillInputEvent(
                slot: slot,
                phase: SkillInputPhase.Release,
                aimPos: in aimPos,
                aimDir: in aimDir,
                predictionKey: predictionKey,
                targetFrame: frame,
                inputSequence: inputSequence,
                entityVersion: entityVersion,
                interruptEpoch: interruptEpoch);
            return Create(frame, playerId, MobaOpCodes.Input.SkillInput, SkillInputCodec.Serialize(in evt));
        }

        private static PlayerInputCommand Create(int frame, PlayerId playerId, int opCode, byte[] payload)
        {
            return new PlayerInputCommand(new FrameIndex(frame), playerId, opCode, payload);
        }

    }
}
