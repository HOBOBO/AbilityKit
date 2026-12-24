using System;
using System.Collections.Generic;
using System.Linq;
using AbilityKit.Combat.Projectile;
using AbilityKit.Deterministic;
using AbilityKit.Game.Battle.Agent;
using AbilityKit.Demo.Moba;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Config.Core;
using AbilityKit.Demo.Moba.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.Passive;
using AbilityKit.Protocol.Moba.StateSync;

namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 显式装配的技能恢复配置；配置指纹由宿主在两端依据实际配方计算。
    /// 此声明不取代每次截面的完整性与依赖检查。
    /// </summary>
    internal sealed class LocalStateSyncSkillRecoverySettings
    {
        internal readonly int Mask;
        internal readonly string Fingerprint;
        internal readonly int Version;
        internal LocalStateSyncSkillRecoverySettings(int mask, string fingerprint, int version = 1)
        {
            if (mask == 0 || (mask & (mask - 1)) != 0 || string.IsNullOrWhiteSpace(fingerprint) || fingerprint.Length > 128)
                throw new ArgumentException("技能恢复需要独立碰撞层和明确配置指纹。");
            if (version < 1 || version > 4) throw new ArgumentOutOfRangeException(nameof(version));
            Mask = mask; Fingerprint = fingerprint; Version = version;
        }
    }

    internal sealed partial class LocalStateSyncBattleRosterCut
    {
        /// <summary>
        /// 宿主完成权威提交后调用。信封、玩家装载和领域状态分别核验，
        /// 只产出原恢复计划的输入，不在解码阶段写世界或消费输入确认。
        /// </summary>
        internal static (LocalStateSyncCastStamp Stamp, LocalStateSyncBattleCastCut Cut,
            LocalStateSyncCastTerminalProof Terminal) ReadCommittedNetwork(
            in GatewayStateSyncSnapshot delivery, in GatewayStateSyncSnapshot committed,
            in LocalStateSyncCastScope scope, MobaConfigDatabase configs, string fingerprint, int mask,
            int firstSlot, int secondSlot, bool requireMovement = false)
        {
            if (firstSlot == secondSlot) throw new InvalidOperationException("技能恢复需要两个不同槽位。");
            var baseline = new LocalStateSyncCommittedBaseline(in delivery, in committed, in scope, configs);
            var proof = baseline.Proof;
            if (MobaSkillRecoveryMotionCodec.ReadVersion(proof.CopySection()) != MobaSkillRecoveryCharacterCodec.Version)
                throw new InvalidOperationException("网络预测需要同次 Character HFSM 域；旧版基线不授予技能预测资格。");
            var stamp = new LocalStateSyncCastStamp(in scope, committed.Frame, delivery.SnapshotId);
            var roster = ReadNetwork(proof.CopySection(), fingerprint, in stamp, baseline.Rows, networkProjection: true);
            /* v5 只封装领域基线；移动资格必须按已解码的同次内层覆盖检查。 */
            if (requireMovement && !roster._localMovementCovered)
                throw new InvalidOperationException("移动候选需要同次完整 v4 恢复截面。");
            if (roster.Flight.NetworkMask != mask) throw new InvalidOperationException("技能恢复碰撞范围与显式装配不匹配。");
            baseline.ValidateCoverage(roster._rows.Length, in scope);
            for (var index = 0; index < roster._rows.Length; index++)
            {
                var economy = roster._economies[index];
                baseline.ValidateRole(roster._rows[index].ActorId, economy.Version, economy.Slots);
            }
            if (requireMovement && roster.SupportsLocalMovementInput)
            {
                roster._movementBaseline = baseline;
                roster._movementFingerprint = fingerprint;
            }
            var ownerIndex = Array.FindIndex(roster._rows, row => row.ActorId == proof.ActorId);
            var owner = roster._rows[ownerIndex]; var values = roster._economies[ownerIndex];
            var economyCut = new LocalStateSyncCastEconomy(values.Mana, values.Slots.Single(slot => slot.Slot == firstSlot),
                values.Slots.Single(slot => slot.Slot == secondSlot));
            var actor = new AbilityKit.Demo.Moba.Services.StateImport.MobaActorStateImport(owner.ActorId, owner.X,
                owner.Y, owner.Z, owner.Rotation, owner.Hp, owner.HpMax, owner.TeamId, owner.Kind, owner.Code, owner.OwnerNetId);
            return (stamp, new LocalStateSyncBattleCastCut(stamp.Tick, actor, economyCut,
                projectile: roster.Flight, roster: roster), new LocalStateSyncCastTerminalProof(in stamp, proof.TerminalThrough));
        }

        internal byte[] WriteNetwork(string fingerprint)
            => MobaSkillRecoveryCodec.Encode(CreateNetworkBaseline(fingerprint, finiteMotion: false));

        /// <summary>
        /// 同次角色域封装既有领域基线，保持其独立版本；总预算由 v5 编解码器统一检查。
        /// </summary>
        internal byte[] WriteCharacterNetwork(string fingerprint, int baselineVersion, bool forRecipient = false)
        {
            if (_characterHfsm == null) throw new InvalidOperationException("Character HFSM domain is not ready.");
            var baseline = baselineVersion switch {
                1 => WriteNetwork(fingerprint), 2 => WriteMotionNetwork(fingerprint),
                3 => WriteExecutionNetwork(fingerprint, forRecipient), 4 => WriteMovementNetwork(fingerprint, forRecipient),
                _ => throw new ArgumentException("Unsupported character baseline version.") };
            var value = new MobaSkillRecoveryPayloadV5 { Version = MobaSkillRecoveryCharacterCodec.Version,
                Baseline = baseline, Characters = _characterHfsm.CopyValues() };
            return MobaSkillRecoveryCharacterCodec.Encode(in value);
        }

        private MobaSkillRecoveryPayload CreateNetworkBaseline(string fingerprint, bool finiteMotion, bool finiteSkill = false, bool movement = false)
        {
            if (Flight == null || !finiteSkill && _activeRunner != null || _assembly != null || _areaMetadata.Areas.Length != 0 ||
                _areaMetadata.DelayedAreaIds.Length != 0 || _passives.Any(entries => entries.Length != 0) ||
                !finiteSkill && (_economy.Transactions.Length != 0 || _economy.KillRefunds.Length != 0))
                throw new InvalidOperationException($"网络截面不覆盖当前依赖：flight={Flight != null}, finiteSkill={finiteSkill}, " +
                    $"runner={_activeRunner != null}, assembly={_assembly != null}, areas={_areaMetadata.Areas.Length}, " +
                    $"delayed={_areaMetadata.DelayedAreaIds.Length}, passives={_passives.Sum(entries => entries.Length)}, " +
                    $"transactions={_economy.Transactions.Length}, receipts={_economy.KillRefunds.Length}。");
            var motions = movement ? _motion.WriteMovementCommonValues() : finiteMotion ? _motion.WriteFiniteValues(finiteSkill) : null;
            var payload = new MobaSkillRecoveryPayload
            {
                Version = MobaSkillRecoveryCodec.Version, Tick = _stamp.Tick, Mask = Flight.NetworkMask,
                Fingerprint = fingerprint, NextActorId = _nextActor, NextContextId = _nextContext,
                NextRuntimeId = _casts.NextRuntimeId, NextRetainId = _casts.NextRetainId, NextGeneration = _casts.NextGeneration,
                NextSourceId = _motion.NetworkNextSourceId,
                ColliderActorOrder = _colliderActorOrder.ToArray(),
                Roles = _rows.Select((row, index) => new MobaSkillRecoveryRole
                {
                    ActorId = row.ActorId, EntityVersion = _economies[index].Version, HpRaw = _economies[index].Hp,
                    ManaRaw = _economies[index].Mana, Pose = _motion.NetworkPose(index),
                    Motion = motions == null ? _motion.WriteNetwork(index) : motions[index],
                    Slots = LocalStateSyncSkillValues.WriteSlots(_economies[index].Slots, _economies[index].Initialized)
                }).ToArray(),
                Contexts = LocalStateSyncSkillValues.WriteContexts(_contexts),
                Casts = finiteSkill ? Array.Empty<MobaSkillRecoveryCast>() : _casts.Runtimes.Select((cast, index) => LocalStateSyncSkillValues.Cast(in cast, in _casts.Retains[index])).ToArray()
            };
            Flight.WriteNetwork(ref payload);
            if (!finiteSkill) ValidateNetworkRelations(in payload, in _stamp, finiteMotion);
            return payload;
        }

        internal static LocalStateSyncBattleRosterCut ReadNetwork(byte[] bytes, string fingerprint,
            in LocalStateSyncCastStamp stamp, GatewayStateSyncActorSnapshot[] committedRows, bool networkProjection = false)
        {
            var version = MobaSkillRecoveryMotionCodec.ReadVersion(bytes);
            var characters = version == 5 ? MobaSkillRecoveryCharacterCodec.Decode(bytes) : (MobaSkillRecoveryPayloadV5?)null;
            if (characters is { } characterDomain)
            {
                bytes = characterDomain.Baseline;
                version = MobaSkillRecoveryMotionCodec.ReadVersion(bytes);
            }
            var movement = version == 4 ? MobaSkillRecoveryMovementCodec.Decode(bytes) : (MobaSkillRecoveryPayloadV4?)null;
            var execution = movement is { } completeMovement ? MobaSkillRecoveryMovementCodec.ProjectExecution(in completeMovement) : version == 3 ? MobaSkillRecoveryExecutionCodec.Decode(bytes) : (MobaSkillRecoveryPayloadV3?)null;
            var finite = execution?.Motion ?? (version == 2 ? MobaSkillRecoveryMotionCodec.Decode(bytes) : (MobaSkillRecoveryPayloadV2?)null);
            var payload = finite?.Baseline ?? MobaSkillRecoveryCodec.Decode(bytes);
            if (payload.Fingerprint != fingerprint || payload.Tick != stamp.Tick)
                throw new InvalidOperationException($"技能恢复配置或权威刻不匹配：fingerprint={payload.Fingerprint}/{fingerprint}, tick={payload.Tick}/{stamp.Tick}。");
            if (execution.HasValue) ValidateExecutionNetwork(execution.Value, in stamp);
            else ValidateNetworkRelations(in payload, in stamp, finite.HasValue);
            if (finite.HasValue) ValidateFiniteMotion(finite.Value, in stamp);
            if (networkProjection)
            {
                var projectiles = payload.Projectiles;
                var sourceActorId = stamp.Scope.ActorId;
                committedRows = committedRows.Select(row =>
                {
                    if (row.Kind != (int)SpawnEntityKind.Projectile) return row;
                    var flight = projectiles.SingleOrDefault(item => item.Link.ActorId == row.ActorId);
                    if (flight.Link.ActorId != row.ActorId || row.Code != Math.Max(0, flight.Link.ModelId) || row.OwnerNetId != 0)
                        throw new InvalidOperationException("网络弹体模型与同次恢复身份不匹配。");
                    return new GatewayStateSyncActorSnapshot(row.ActorId, row.X, row.Y, row.Z, row.Rotation,
                        row.VelocityX, row.VelocityZ, row.Hp, row.HpMax, row.TeamId, row.Kind, flight.Physics.TemplateId, sourceActorId);
                }).ToArray();
            }
            var cut = new LocalStateSyncBattleRosterCut(in payload, in stamp, committedRows, finite, execution, movement?.Motion.Baseline.Roles);
            if (characters is { } characterValues)
                cut._characterHfsm = new LocalStateSyncCharacterHfsmCut(stamp.Tick, characterValues.Characters);
            return cut;
        }

        private LocalStateSyncBattleRosterCut(in MobaSkillRecoveryPayload payload, in LocalStateSyncCastStamp stamp,
            GatewayStateSyncActorSnapshot[] rows, MobaSkillRecoveryPayloadV2? finite = null, MobaSkillRecoveryPayloadV3? execution = null, MobaSkillRecoveryRoleV4[] movements = null)
        {
            _stamp = stamp;
            _rows = rows.Where(row => row.Kind != (int)SpawnEntityKind.Projectile).OrderBy(row => row.ActorId).ToArray();
            if (!_rows.Select(row => row.ActorId).SequenceEqual(payload.Roles.Select(role => role.ActorId)))
                throw new InvalidOperationException("技能恢复角色名单与已提交基线不匹配。");
            for (var index = 0; index < _rows.Length; index++)
            {
                var row = _rows[index]; var role = payload.Roles[index];
                if (row.Kind != (int)SpawnEntityKind.Character || row.OwnerNetId <= 0 ||
                    row.X != role.Pose.X || row.Y != role.Pose.Y || row.Z != role.Pose.Z ||
                    row.Hp != Fixed64.FromRaw(role.HpRaw).ToSingle() ||
                    Math.Abs(row.Rotation - Math.Atan2(LocalStateSyncSkillValues.Pose(in role.Pose).Forward.X,
                        LocalStateSyncSkillValues.Pose(in role.Pose).Forward.Z)) > .0001)
                    throw new InvalidOperationException("技能恢复姿态或资源与同次已提交投影不匹配。");
            }
            _economies = payload.Roles.Select(role => (role.EntityVersion, role.HpRaw, role.ManaRaw,
                role.Slots.Select(slot => new LocalStateSyncCastSlot(slot.Slot, slot.SkillId, slot.Level, slot.EndMs, slot.DurationMs)).ToArray(),
                role.Slots.Select(slot => slot.Initialized).ToArray())).ToArray();
            _contexts = payload.Contexts.Select(LocalStateSyncSkillValues.Context).ToArray();
            _nextContext = payload.NextContextId;
            var casts = payload.Casts.Select(cast => LocalStateSyncSkillValues.Cast(in cast)).ToArray();
            _casts = new MobaSkillCastRuntimeServiceSnapshot(payload.NextRuntimeId, payload.NextRetainId, payload.NextGeneration,
                casts.Select(entry => entry.Cast).ToArray(), casts.Select(entry => entry.Retain).ToArray());
            _economy = new MobaSkillEconomyServiceSnapshot(null, null, null);
            if (execution is { } active)
            {
                var retains = active.Retains.Select(LocalStateSyncExecutionValues.Retain).ToArray();
                _casts = new MobaSkillCastRuntimeServiceSnapshot(payload.NextRuntimeId, payload.NextRetainId, payload.NextGeneration,
                    active.Runtimes.Select(runtime => LocalStateSyncExecutionValues.Runtime(runtime, retains)).ToArray(), retains);
                _economy = new MobaSkillEconomyServiceSnapshot(active.Transactions.Select(LocalStateSyncExecutionValues.Transaction).ToArray(), null, null,
                    active.Receipts.Select(receipt => new MobaSkillEconomyKillRefundSnapshot(
                        new MobaSkillCastRuntimeHandle(receipt.RuntimeId, receipt.Generation, receipt.RootContextId),
                        receipt.ActorId, receipt.SkillId, receipt.ResourceType, receipt.AmountRaw)).ToArray());
                _activeRunner = new SkillRunnerRollbackSnapshot { Entries = active.Runners.Select(LocalStateSyncExecutionValues.Runner).ToArray(),
                    Sequences = active.Sequences.Select(item => new KeyValuePair<int, int>(item.ActorId, item.Sequence)).ToArray() };
                _finiteExecution = true;
            }
            _nextActor = payload.NextActorId;
            _passives = payload.Roles.Select(_ => Array.Empty<MobaPassiveSkillLifecycleService.LocalPassiveBinding>()).ToArray();
            _areaMetadata = new MobaAreaRuntimeRollbackCheckpoint { Version = 1, Areas = Array.Empty<MobaAreaRuntimeRollbackEntry>(),
                DelayedAreaIds = Array.Empty<int>() };
            _motion = execution is { } complete ? LocalStateSyncMotionRosterCut.ReadExecution(in stamp, in complete) :
                LocalStateSyncMotionRosterCut.ReadNetwork(in stamp, in payload, finite);
            if (movements != null)
            {
                _motion = _motion.WithMovementValues(movements);
                _localMovementCovered = true;
            }
            if (finite is { } values) _motionCollision = new LocalStateSyncMotionCollisionCut(values.BroadphaseType, values.GridCellSize, values.Colliders);
            _colliderActorOrder = payload.ColliderActorOrder.ToArray();
            Flight = LocalStateSyncProjectileCut.ReadNetwork(in stamp, in payload, _casts, _contexts);
            if (!MatchesDelivery(rows, payload.Mask))
                throw new InvalidOperationException("技能恢复名单与同次权威投影不匹配。");
        }

        private static void ValidateNetworkRelations(in MobaSkillRecoveryPayload payload, in LocalStateSyncCastStamp stamp, bool finiteMotion = false)
        {
            var actor = stamp.Scope.ActorId;
            var role = payload.Roles.SingleOrDefault(role => role.ActorId == actor);
            if (role.ActorId != actor || role.EntityVersion != stamp.Scope.EntityVersion || payload.Tick != stamp.Tick ||
                !payload.Roles.Select(role => role.ActorId).SequenceEqual(payload.Roles.Select(role => role.ActorId).OrderBy(id => id)) ||
                payload.Casts.Length != payload.Projectiles.Length || payload.OwnerColliderId <= 0 ||
                payload.ColliderActorOrder == null || payload.ColliderActorOrder.Length != payload.Roles.Length ||
                !payload.ColliderActorOrder.OrderBy(id => id).SequenceEqual(payload.Roles.Select(role => role.ActorId)))
                throw new InvalidOperationException("技能恢复缺少同生命周期施法者或完整单弹体关系。");
            var nodes = payload.Contexts.ToDictionary(node => node.ContextId);
            foreach (var member in payload.Roles)
            {
                LocalStateSyncSkillValues.Pose(in member.Pose);
                LocalStateSyncSkillValues.ValidateMotionValues(in member.Motion, idleOnly: !finiteMotion);
                if (member.Motion.PositionX != member.Pose.X || member.Motion.PositionY != member.Pose.Y ||
                    member.Motion.PositionZ != member.Pose.Z)
                    throw new InvalidOperationException("运动状态与角色姿态不一致。");
            }
            var retiredProjectiles = new HashSet<int>(); var retiredActors = new HashSet<int>();
            foreach (var retired in payload.RetiredLinks)
                if (retired.ProjectileId <= 0 || retired.ProjectileId >= payload.NextProjectileId ||
                    retired.ActorId <= 0 || retired.ActorId >= payload.NextActorId ||
                    !retiredProjectiles.Add(retired.ProjectileId) || !retiredActors.Add(retired.ActorId) ||
                    payload.Roles.Any(member => member.ActorId == retired.ActorId) ||
                    payload.Projectiles.Any(item => item.Physics.Id == retired.ProjectileId || item.Link.ActorId == retired.ActorId))
                    throw new InvalidOperationException("退场弹体身份重复、越界或仍在活动名单中。");
            foreach (var node in payload.Contexts)
            {
                if (node.Kind < 0 || node.Kind > byte.MaxValue || node.OriginKind < 0 || node.OriginKind > byte.MaxValue ||
                    !Enum.IsDefined(typeof(MobaExecutionKind), (MobaExecutionKind)node.Kind) ||
                    !Enum.IsDefined(typeof(MobaExecutionKind), (MobaExecutionKind)node.OriginKind) ||
                    (node.ParentContextId != 0 && !nodes.ContainsKey(node.ParentContextId)) ||
                    (node.RootContextId != 0 && !nodes.ContainsKey(node.RootContextId)) ||
                    (node.OwnerContextId != 0 && !nodes.ContainsKey(node.OwnerContextId)) ||
                    (!node.IsEnded && node.Kind != (int)MobaExecutionKind.SkillCast && node.Kind != (int)MobaExecutionKind.ProjectileLaunch))
                    throw new InvalidOperationException("N1 上下文依赖不完整或存在未覆盖的存活状态域。");
                var visited = new HashSet<long>(); var parent = node;
                while (parent.ParentContextId != 0)
                {
                    if (!visited.Add(parent.ContextId)) throw new InvalidOperationException("上下文因果关系成环。");
                    parent = nodes[parent.ParentContextId];
                }
            }
            if (payload.Projectiles.Length == 0)
            {
                if (payload.Contexts.Any(node => !node.IsEnded)) throw new InvalidOperationException("空弹体名单存在未结束的来源。");
                return;
            }
            var flight = payload.Projectiles[0]; var physics = flight.Physics; var link = flight.Link; var cast = payload.Casts[0];
            var origin = link.Origin;
            var aim = new[] { cast.AimX, cast.AimY, cast.AimZ, cast.DirectionX, cast.DirectionY, cast.DirectionZ };
            if (aim.Any(value => float.IsNaN(value) || float.IsInfinity(value)) ||
                !Enum.IsDefined(typeof(SkillCastStage), cast.Stage) || !Enum.IsDefined(typeof(MobaSkillRuntimeEndReason), cast.EndReason) ||
                cast.SkillId <= 0 || cast.BaseSkillId <= 0 || cast.SkillLevel <= 0 || cast.ChampionLevel <= 0 ||
                !role.Slots.Any(slot => slot.Slot == cast.SkillSlot && slot.SkillId == cast.SkillId && slot.Level == cast.SkillLevel) ||
                origin.TargetActorId != cast.TargetActorId || origin.ImmediateKind != (int)MobaExecutionKind.ProjectileLaunch ||
                origin.ImmediateConfigId != physics.TemplateId || origin.ImmediateContextId != link.SourceContextId ||
                origin.RootContextId != link.SourceRootContextId || origin.OwnerContextId != link.SourceOwnerContextId ||
                (origin.ParentContextId != 0 && !nodes.ContainsKey(origin.ParentContextId)) ||
                link.OwnerCollider != payload.OwnerColliderId)
                throw new InvalidOperationException("弹体来源值、施法槽位或瞄准值不一致。");
            if (cast.RuntimeId <= 0 || cast.RuntimeId >= payload.NextRuntimeId || cast.Generation <= 0 || cast.Generation >= payload.NextGeneration ||
                cast.RetainId <= 0 || cast.RetainId >= payload.NextRetainId || cast.CasterActorId != actor || cast.TargetActorId != 0 ||
                !cast.PipelineEnded || cast.IsEnding || cast.IsEnded || cast.ChildKind != (int)MobaSkillRuntimeChildKind.Projectile ||
                cast.ChildId != physics.Id || cast.ChildConfigId != physics.TemplateId || cast.ChildContextId != link.SourceContextId ||
                physics.OwnerId != actor || physics.RootActorId != actor || link.SourceRootContextId != cast.RootContextId ||
                !nodes.TryGetValue(cast.RootContextId, out var root) || root.Kind != (int)MobaExecutionKind.SkillCast || root.SourceActorId != actor ||
                !nodes.TryGetValue(link.SourceContextId, out var source) || source.Kind != (int)MobaExecutionKind.ProjectileLaunch || source.IsEnded ||
                source.ConfigId != physics.TemplateId || source.SourceActorId != actor || source.RootContextId != cast.RootContextId ||
                link.Origin.RuntimeId != cast.RuntimeId || link.Origin.RuntimeGeneration != cast.Generation ||
                link.Origin.RuntimeRootContextId != cast.RootContextId || link.Origin.SourceActorId != actor ||
                link.SourceOwnerContextId == 0 || !nodes.ContainsKey(link.SourceOwnerContextId) ||
                link.OwnerCollider <= 0 || link.ProjectileCollider <= link.OwnerCollider)
                throw new InvalidOperationException("技能恢复的来源、施法、子对象或保留身份不一致。");
        }
    }
}
