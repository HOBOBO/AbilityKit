using System;
using System.Linq;
using MemoryPack;

namespace AbilityKit.Protocol.Moba.StateSync
{
    /// <summary>
    /// 完整移动值的独立 v4 合同。复用既有执行域的预算与验证，
    /// 旧版运动只作为公共标量的内存投影，绝不用于承载或发送移动方向。
    /// </summary>
    public static class MobaSkillRecoveryMovementCodec
    {
        /// <summary>
        /// 独立目录身份及业务版本。
        /// </summary>
        public const int OpCode = 4026, Version = 4;

        /// <summary>
        /// 编码后执行与接收侧相同的有界检查。
        /// </summary>
        public static byte[] Encode(in MobaSkillRecoveryPayloadV4 value)
        {
            var bytes = MemoryPackSerializer.Serialize(value);
            Decode(bytes);
            return bytes;
        }

        /// <summary>
        /// 在分配集合前逐项预检，所有嵌套版本必须为 v4。
        /// </summary>
        public static MobaSkillRecoveryPayloadV4 Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 5 || bytes.Length > MobaSkillRecoveryCodec.MaxBytes)
                throw new ArgumentException("Invalid movement recovery length.");
            using var state = MemoryPackReaderOptionalStatePool.Rent(null);
            var reader = new MemoryPackReader(bytes, state);
            try
            {
                MobaSkillRecoveryExecutionCodec.InspectPayloadV3(ref reader, true);
                if (reader.Remaining != 0) throw new ArgumentException("Trailing movement recovery data.");
            }
            finally { reader.Dispose(); }
            var value = MemoryPackSerializer.Deserialize<MobaSkillRecoveryPayloadV4>(bytes);
            if (value.Version != Version || value.Motion.Version != Version || value.Motion.Baseline.Version != Version)
                throw new ArgumentException("Unsupported movement recovery version.");
            var common = ProjectExecution(in value);
            MobaSkillRecoveryExecutionCodec.ValidateValues(in common);
            foreach (var role in value.Motion.Baseline.Roles) ValidateMovement(in role.Motion);
            return value;
        }

        private static void ValidateMovement(in MobaSkillRecoveryMotionV4 value)
        {
            if (!(Math.Abs(value.MoveInputX) <= 1 && Math.Abs(value.MoveInputZ) <= 1) ||
                !value.HasMoveInput && (value.MoveInputX != 0 || value.MoveInputZ != 0) ||
                value.LocomotionInputY != 0 || value.LocomotionSpeed < 0 ||
                new[] { value.LocomotionInputX, value.LocomotionInputZ, value.LocomotionSpeed }
                    .Any(number => float.IsNaN(number) || float.IsInfinity(number)) ||
                value.LocomotionInputSpace < 0 || value.LocomotionInputSpace > 1 ||
                !value.HasLocomotion && (value.LocomotionInputX != 0 || value.LocomotionInputZ != 0 || value.LocomotionSpeed != 0 ||
                    value.LocomotionPriority != 0 || value.LocomotionInputSpace != 0))
                throw new ArgumentException("Invalid complete movement values.");
        }

        /// <summary>
        /// 抽取公共经济、上下文及执行域，供原验证和恢复算法使用；方向仍由 v4 唯一拥有。
        /// </summary>
        public static MobaSkillRecoveryPayloadV3 ProjectExecution(in MobaSkillRecoveryPayloadV4 value)
        {
            var motion = value.Motion; var baseline = motion.Baseline;
            return new MobaSkillRecoveryPayloadV3 {
                Version = 3, Motion = new MobaSkillRecoveryPayloadV2 {
                    Version = 2, Baseline = new MobaSkillRecoveryPayload {
                        Version = 1,
                        Tick = baseline.Tick,
                        Mask = baseline.Mask,
                        NextActorId = baseline.NextActorId,
                        NextGeneration = baseline.NextGeneration,
                        NextSourceId = baseline.NextSourceId,
                        NextProjectileId = baseline.NextProjectileId,
                        NextFilterKey = baseline.NextFilterKey,
                        OwnerColliderId = baseline.OwnerColliderId,
                        NextContextId = baseline.NextContextId,
                        NextRuntimeId = baseline.NextRuntimeId,
                        NextRetainId = baseline.NextRetainId,
                        Fingerprint = baseline.Fingerprint,
                        ColliderActorOrder = baseline.ColliderActorOrder,
                        Roles = baseline.Roles.Select(role => new MobaSkillRecoveryRole {
                            ActorId = role.ActorId, EntityVersion = role.EntityVersion, HpRaw = role.HpRaw, ManaRaw = role.ManaRaw,
                            Pose = role.Pose, Motion = Common(in role.Motion), Slots = role.Slots }).ToArray(),
                        Contexts = baseline.Contexts,
                        Casts = baseline.Casts,
                        Projectiles = baseline.Projectiles,
                        RetiredLinks = baseline.RetiredLinks
                    }, Sources = motion.Sources, Bindings = motion.Bindings, BroadphaseType = motion.BroadphaseType,
                    GridCellSize = motion.GridCellSize, Colliders = motion.Colliders
                }, Runtimes = value.Runtimes,
                Retains = value.Retains,
                Transactions = value.Transactions,
                Sequences = value.Sequences,
                Runners = value.Runners,
                Buffs = value.Buffs,
                BuffContextIds = value.BuffContextIds,
                NextBuffContextId = value.NextBuffContextId,
                Hud = value.Hud,
                Continuous = value.Continuous,
                Receipts = value.Receipts
            };
        }

        private static MobaSkillRecoveryMotion Common(in MobaSkillRecoveryMotionV4 value) => new MobaSkillRecoveryMotion {
                PositionX = value.PositionX,
                PositionY = value.PositionY,
                PositionZ = value.PositionZ,
                VelocityX = value.VelocityX,
                VelocityY = value.VelocityY,
                VelocityZ = value.VelocityZ,
                ForwardX = value.ForwardX,
                ForwardY = value.ForwardY,
                ForwardZ = value.ForwardZ,
                Time = value.Time,
                DesiredX = value.DesiredX,
                DesiredY = value.DesiredY,
                DesiredZ = value.DesiredZ,
                AppliedX = value.AppliedX,
                AppliedY = value.AppliedY,
                AppliedZ = value.AppliedZ,
                NewVelocityX = value.NewVelocityX,
                NewVelocityY = value.NewVelocityY,
                NewVelocityZ = value.NewVelocityZ,
                NewForwardX = value.NewForwardX,
                NewForwardY = value.NewForwardY,
                NewForwardZ = value.NewForwardZ,
                Policy = value.Policy,
                HasIdleLocomotion = value.HasLocomotion, IdleSpeed = value.LocomotionSpeed,
                IdlePriority = value.LocomotionPriority, IdleInputSpace = value.LocomotionInputSpace,
                HasZeroMoveInput = value.HasMoveInput
        };

        /// <summary>
        /// 组合公共执行值及唯一的完整运动值，生成独立 v4 外壳。
        /// </summary>
        public static MobaSkillRecoveryPayloadV4 Create(in MobaSkillRecoveryPayloadV3 common, MobaSkillRecoveryMotionV4[] movements)
        {
            var motion = common.Motion; var baseline = motion.Baseline;
            if (movements == null || movements.Length != baseline.Roles.Length) throw new ArgumentException("Incomplete movement roster.");
            return new MobaSkillRecoveryPayloadV4 {
                Version = Version, Motion = new MobaSkillRecoveryMotionDomainV4 {
                    Version = Version, Baseline = new MobaSkillRecoveryBaselineV4 {
                        Version = Version,
                        Tick = baseline.Tick,
                        Mask = baseline.Mask,
                        NextActorId = baseline.NextActorId,
                        NextGeneration = baseline.NextGeneration,
                        NextSourceId = baseline.NextSourceId,
                        NextProjectileId = baseline.NextProjectileId,
                        NextFilterKey = baseline.NextFilterKey,
                        OwnerColliderId = baseline.OwnerColliderId,
                        NextContextId = baseline.NextContextId,
                        NextRuntimeId = baseline.NextRuntimeId,
                        NextRetainId = baseline.NextRetainId,
                        Fingerprint = baseline.Fingerprint,
                        ColliderActorOrder = baseline.ColliderActorOrder,
                        Roles = baseline.Roles.Select((role, index) => new MobaSkillRecoveryRoleV4 {
                            ActorId = role.ActorId, EntityVersion = role.EntityVersion, HpRaw = role.HpRaw, ManaRaw = role.ManaRaw,
                            Pose = role.Pose, Motion = movements[index], Slots = role.Slots }).ToArray(),
                        Contexts = baseline.Contexts,
                        Casts = baseline.Casts,
                        Projectiles = baseline.Projectiles,
                        RetiredLinks = baseline.RetiredLinks
                    }, Sources = motion.Sources, Bindings = motion.Bindings, BroadphaseType = motion.BroadphaseType,
                    GridCellSize = motion.GridCellSize, Colliders = motion.Colliders
                }, Runtimes = common.Runtimes,
                Retains = common.Retains,
                Transactions = common.Transactions,
                Sequences = common.Sequences,
                Runners = common.Runners,
                Buffs = common.Buffs,
                BuffContextIds = common.BuffContextIds,
                NextBuffContextId = common.NextBuffContextId,
                Hud = common.Hud,
                Continuous = common.Continuous,
                Receipts = common.Receipts
            };
        }

        /// <summary>
        /// 复制同步模式无关的运动标量，方向与存在性由调用方从原状态独立填充。
        /// </summary>
        public static MobaSkillRecoveryMotionV4 CommonMovement(in MobaSkillRecoveryMotion value) => new MobaSkillRecoveryMotionV4 {
                PositionX = value.PositionX,
                PositionY = value.PositionY,
                PositionZ = value.PositionZ,
                VelocityX = value.VelocityX,
                VelocityY = value.VelocityY,
                VelocityZ = value.VelocityZ,
                ForwardX = value.ForwardX,
                ForwardY = value.ForwardY,
                ForwardZ = value.ForwardZ,
                Time = value.Time,
                DesiredX = value.DesiredX,
                DesiredY = value.DesiredY,
                DesiredZ = value.DesiredZ,
                AppliedX = value.AppliedX,
                AppliedY = value.AppliedY,
                AppliedZ = value.AppliedZ,
                NewVelocityX = value.NewVelocityX,
                NewVelocityY = value.NewVelocityY,
                NewVelocityZ = value.NewVelocityZ,
                NewForwardX = value.NewForwardX,
                NewForwardY = value.NewForwardY,
                NewForwardZ = value.NewForwardZ,
                Policy = value.Policy
        };
    }
}
