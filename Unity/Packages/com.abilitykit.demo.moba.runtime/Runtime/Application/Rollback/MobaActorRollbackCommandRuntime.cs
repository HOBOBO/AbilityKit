using System;
using System.Collections.Generic;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Ability.Host;
using AbilityKit.Core.Mathematics;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.EntityConstruction;
using AbilityKit.Demo.Moba.Services.EntityManager;
using MemoryPack;

namespace AbilityKit.Demo.Moba.Rollback
{
    /// <summary>
    /// 持有 Actor 创建与销毁的类型化逆命令日志，并提供只读结构投影预检。
    /// 结构恢复后，字段仍由各自 Provider 负责还原。
    /// </summary>
    public sealed partial class MobaActorRollbackCommandRuntime
    {
        public const int DestroyCreatedActorCommand = 0x4D4F0101;
        public const int RestoreDestroyedActorCommand = 0x4D4F0102;
        public const int PayloadVersion = 2;
        public const int RollbackProviderKey = 10009;

        private readonly global::ActorContext _context;
        private readonly MobaActorRegistry _actors;
        private readonly MobaEntityManager _entities;
        private readonly IFrameTime _frameTime;
        private MobaBrainService _expiryBrains;
        private readonly Dictionary<int, MobaEntityKind> _actorKinds =
            new Dictionary<int, MobaEntityKind>();

        public MobaActorRollbackCommandRuntime(
            global::ActorContext context,
            MobaActorRegistry actors,
            MobaEntityManager entities,
            IFrameTime frameTime)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _actors = actors ?? throw new ArgumentNullException(nameof(actors));
            _entities = entities ?? throw new ArgumentNullException(nameof(entities));
            _frameTime = frameTime ?? throw new ArgumentNullException(nameof(frameTime));

            Log = new CommandRollbackLog();
            var handlers = new RollbackCommandHandlerRegistry();
            handlers.Register(new DestroyCreatedActorHandler(this));
            handlers.Register(new RestoreDestroyedActorHandler(this));
            handlers.Seal();
            StateProvider = new CommandRollbackStateProvider(Log, handlers, key: RollbackProviderKey);

            foreach (var entry in actors.Entries)
            {
                if (entry.Key > 0 && entry.Value != null)
                    _actorKinds[entry.Key] = ResolveKind(entry.Value);
            }
        }

        public CommandRollbackLog Log { get; }

        public CommandRollbackStateProvider StateProvider { get; }

        internal bool RetainsNaturalExpiry => _expiryBrains != null;

        internal void EnableNaturalExpiryRetention(MobaBrainService brains) =>
            _expiryBrains = brains ?? throw new ArgumentNullException(nameof(brains));

        internal bool Matches(
            global::ActorContext context,
            MobaActorRegistry actors,
            IFrameTime frameTime)
        {
            return ReferenceEquals(_context, context) &&
                   ReferenceEquals(_actors, actors) &&
                   ReferenceEquals(_frameTime, frameTime);
        }

        internal void RecordCreated(global::ActorEntity entity, MobaEntityKind kind)
        {
            if (entity == null) throw new ArgumentNullException(nameof(entity));
            if (!entity.hasActorId || entity.actorId.Value <= 0)
                throw new InvalidOperationException("A rollback-tracked actor must have a valid ActorId.");
            if (kind == MobaEntityKind.Unknown)
                throw new InvalidOperationException("A rollback-tracked actor must have a concrete entity kind.");

            var actorId = entity.actorId.Value;
            var payload = MemoryPackSerializer.Serialize(new MobaActorRollbackIdPayload(actorId));
            var birthOrder = Log.NextOrder;
            Log.Record(_frameTime.Frame, DestroyCreatedActorCommand, PayloadVersion, payload);
            if (kind == MobaEntityKind.Summon || kind == MobaEntityKind.Projectile ||
                kind == MobaEntityKind.ProjectileLauncher)
                _actors.RecordActorBirth(actorId, entity, Log.Epoch, birthOrder);
            _actorKinds[actorId] = kind;
        }

        internal byte[] CaptureDestroyed(global::ActorEntity entity)
        {
            if (entity == null) throw new ArgumentNullException(nameof(entity));
            if (!entity.hasActorId || entity.actorId.Value <= 0 ||
                !entity.hasTransform || !entity.hasTeam || !entity.hasEntityMainType ||
                !entity.hasUnitSubType || !entity.hasOwnerPlayerId)
            {
                throw new InvalidOperationException(
                    "A rollback-tracked actor is missing identity or transform components.");
            }

            var actorId = entity.actorId.Value;
            if (!_actorKinds.TryGetValue(actorId, out var kind)) kind = ResolveKind(entity);
            if (kind == MobaEntityKind.Unknown)
                throw new InvalidOperationException($"Cannot resolve rollback entity kind for actor {actorId}.");

            var tombstone = new MobaActorRollbackTombstone(
                actorId,
                kind,
                entity.transform.Value,
                entity.team.Value,
                entity.entityMainType.Value,
                entity.unitSubType.Value,
                entity.ownerPlayerId.Value.Value,
                entity.hasModelId ? entity.modelId.Value : 0,
                entity.hasOwnerLink,
                entity.hasOwnerLink ? entity.ownerLink.OwnerActorId : 0,
                entity.hasOwnerLink ? entity.ownerLink.RootOwnerActorId : 0,
                _actors.GetEntityVersion(actorId));
            return MemoryPackSerializer.Serialize(tombstone);
        }

        internal void RecordDestroyed(int actorId, byte[] payload)
        {
            Log.Record(_frameTime.Frame, RestoreDestroyedActorCommand, PayloadVersion, payload);
            /*
             * 已确认销毁的弹体不再具有“当前存活、目标缺席”的撤下资格。
             * 释放其本地出生锚点，避免随累计发射量增长；召唤物保留原恢复窗口。
             */
            if (_actorKinds.TryGetValue(actorId, out var kind) &&
                (kind == MobaEntityKind.Projectile || kind == MobaEntityKind.ProjectileLauncher))
                _actors.ForgetActorBirth(actorId);
            _actorKinds.Remove(actorId);
        }

        internal void Clear()
        {
            Log.Clear();
            _actorKinds.Clear();
        }

        private static MobaEntityKind ResolveKind(global::ActorEntity entity)
        {
            if (entity == null) return MobaEntityKind.Unknown;
            if (entity.hasProjectileLauncher) return MobaEntityKind.ProjectileLauncher;
            if (entity.isFlyingProjectileTag ||
                entity.hasEntityMainType && entity.entityMainType.Value == EntityMainType.Projectile)
                return MobaEntityKind.Projectile;
            if (entity.hasSummonMeta ||
                entity.hasEntityMainType && entity.entityMainType.Value == EntityMainType.Summon)
                return MobaEntityKind.Summon;
            if (entity.hasEntityMainType &&
                (entity.entityMainType.Value == EntityMainType.SceneObject ||
                 entity.entityMainType.Value == EntityMainType.Effect))
                return MobaEntityKind.Area;
            if (!entity.hasEntityMainType || !entity.hasUnitSubType) return MobaEntityKind.Unknown;
            return ActorArchetypeFactory.CreateKindFromType(
                entity.entityMainType.Value,
                entity.unitSubType.Value);
        }

        private static MobaActorRollbackIdPayload ReadId(int payloadVersion, ReadOnlyMemory<byte> payload)
        {
            EnsureVersion(payloadVersion);
            var value = MemoryPackSerializer.Deserialize<MobaActorRollbackIdPayload>(payload.ToArray());
            if (value.ActorId <= 0) throw new InvalidOperationException("Invalid actor rollback id payload.");
            return value;
        }

        private static MobaActorRollbackTombstone ReadTombstone(
            int payloadVersion,
            ReadOnlyMemory<byte> payload)
        {
            EnsureVersion(payloadVersion);
            var value = MemoryPackSerializer.Deserialize<MobaActorRollbackTombstone>(payload.ToArray());
            if (value.ActorId <= 0 || value.EntityVersion <= 0 || value.Kind == MobaEntityKind.Unknown ||
                !Enum.IsDefined(typeof(MobaEntityKind), value.Kind))
            {
                throw new InvalidOperationException("Invalid actor rollback tombstone payload.");
            }
            return value;
        }

        private static void EnsureVersion(int payloadVersion)
        {
            if (payloadVersion != PayloadVersion)
                throw new InvalidOperationException($"Unsupported MOBA actor rollback payload version: {payloadVersion}");
        }

        private void ValidateRegistrationConsistency(int actorId)
        {
            var actorRegistered = _actors.TryGetRegistered(actorId, out var actor);
            var entityRegistered = _entities.TryGetActorEntity(actorId, out var indexed);
            if (actorRegistered != entityRegistered ||
                actorRegistered && !ReferenceEquals(actor, indexed))
            {
                throw new InvalidOperationException(
                    $"Actor {actorId} rollback registration indexes are inconsistent.");
            }
        }

        private void DestroyCreatedActor(int actorId)
        {
            ValidateRegistrationConsistency(actorId);
            if (!_actors.TryGetRegistered(actorId, out var entity))
            {
                _actorKinds.Remove(actorId);
                return;
            }

            _expiryBrains?.DiscardCreatedActorBrain(entity);
            _entities.UnregisterSilently(actorId, out _, publishObjectLifecycle: false);
            _actors.Unregister(actorId);
            _actors.ForgetEntityIdentity(actorId);
            _actorKinds.Remove(actorId);
            if (entity.isEnabled) entity.Destroy();
        }

        private void ValidateDestroyCreatedActor(int actorId, in RollbackCommandContext context)
        {
            ValidateRegistrationConsistency(actorId);
            if (_expiryBrains == null) return;
            if (_actors.TryGetRegistered(actorId, out var actor))
            {
                _expiryBrains.ValidateCreatedActorBrainRollback(actor, retained: false);
                return;
            }

            if (!_actors.TryGetRetainedForRecovery(actorId, context.TargetFrame.Value, out var retained)) return;
            if (context.CommandFrame.Value <= context.TargetFrame.Value)
                throw new InvalidOperationException($"Retained Actor {actorId} was not created after the rollback target frame.");

            for (var index = Log.Count - 1; index >= 0; index--)
            {
                var record = Log.GetRecord(index);
                if (record.Order <= context.CommandOrder) break;
                if (record.CommandType != RestoreDestroyedActorCommand) continue;
                var tombstone = ReadTombstone(record.PayloadVersion, record.Payload);
                if (tombstone.ActorId != actorId) continue;
                if (tombstone.Kind != MobaEntityKind.Summon || !_actors.MatchesEntityVersion(actorId, tombstone.EntityVersion))
                    throw new InvalidOperationException($"Retained Actor {actorId} does not match its rollback tombstone.");
                _expiryBrains.ValidateCreatedActorBrainRollback(retained, retained: true);
                return;
            }
            throw new InvalidOperationException($"Retained Actor {actorId} would not be reattached before its creation is undone.");
        }

        private void RestoreDestroyedActor(in MobaActorRollbackTombstone tombstone, FrameIndex targetFrame)
        {
            ValidateRegistrationConsistency(tombstone.ActorId);
            if (_actors.TryGetRegistered(tombstone.ActorId, out _))
                throw new InvalidOperationException($"Actor {tombstone.ActorId} already exists during rollback restore.");

            if (tombstone.Kind == MobaEntityKind.Summon && RetainsNaturalExpiry &&
                _actors.TryGetRetainedForRecovery(tombstone.ActorId, targetFrame.Value, out _))
            {
                var retained = _actors.ReattachExpiredActor(tombstone.ActorId, targetFrame.Value, tombstone.EntityVersion);
                if (!_entities.RegisterSilently(tombstone.ActorId, retained, tombstone.Team, tombstone.MainType,
                        tombstone.UnitSubType, new PlayerId(tombstone.OwnerPlayerId), publishObjectLifecycle: false))
                    throw new InvalidOperationException($"Retained Actor {tombstone.ActorId} was not reindexed.");
                _expiryBrains.ReattachExpiredBrain(retained);
                _actorKinds[tombstone.ActorId] = tombstone.Kind;
                return;
            }

            var transform = tombstone.Transform;
            var info = new MobaEntityInfo(
                tombstone.ActorId,
                tombstone.Kind,
                in transform,
                tombstone.Team,
                tombstone.MainType,
                tombstone.UnitSubType,
                new PlayerId(tombstone.OwnerPlayerId),
                tombstone.ModelId);
            var entity = ActorArchetypeFactory.Create(_context, in info);
            var actorRegistered = false;
            var entityRegistered = false;
            try
            {
                if (tombstone.ModelId != 0) entity.AddModelId(tombstone.ModelId);
                if (tombstone.HasOwnerLink)
                    entity.AddOwnerLink(tombstone.OwnerActorId, tombstone.RootOwnerActorId);

                _actors.RegisterRestored(tombstone.ActorId, entity, tombstone.EntityVersion);
                actorRegistered = true;
                entityRegistered = _entities.RegisterSilently(
                    tombstone.ActorId,
                    entity,
                    tombstone.Team,
                    tombstone.MainType,
                    tombstone.UnitSubType,
                    new PlayerId(tombstone.OwnerPlayerId),
                    publishObjectLifecycle: false);
                if (!entityRegistered)
                    throw new InvalidOperationException($"Actor {tombstone.ActorId} was not newly indexed during rollback restore.");
                _actorKinds[tombstone.ActorId] = tombstone.Kind;
            }
            catch
            {
                if (entityRegistered)
                    _entities.UnregisterSilently(
                        tombstone.ActorId,
                        out _,
                        publishObjectLifecycle: false);
                if (actorRegistered) _actors.Unregister(tombstone.ActorId);
                if (entity.isEnabled) entity.Destroy();
                throw;
            }
        }

        private sealed class DestroyCreatedActorHandler : IRollbackCommandHandler
        {
            private readonly MobaActorRollbackCommandRuntime _runtime;

            public DestroyCreatedActorHandler(MobaActorRollbackCommandRuntime runtime) => _runtime = runtime;

            public int CommandType => DestroyCreatedActorCommand;

            public bool CanRollback(int payloadVersion) => payloadVersion == PayloadVersion;

            public void ValidateRollback(
                in RollbackCommandContext context,
                int payloadVersion,
                ReadOnlyMemory<byte> payload)
            {
                var value = ReadId(payloadVersion, payload);
                _runtime.ValidateDestroyCreatedActor(value.ActorId, in context);
            }

            public void Rollback(
                in RollbackCommandContext context,
                int payloadVersion,
                ReadOnlyMemory<byte> payload)
            {
                var value = ReadId(payloadVersion, payload);
                _runtime.DestroyCreatedActor(value.ActorId);
            }
        }

        private sealed class RestoreDestroyedActorHandler : IRollbackCommandHandler
        {
            private readonly MobaActorRollbackCommandRuntime _runtime;

            public RestoreDestroyedActorHandler(MobaActorRollbackCommandRuntime runtime) => _runtime = runtime;

            public int CommandType => RestoreDestroyedActorCommand;

            public bool CanRollback(int payloadVersion) => payloadVersion == PayloadVersion;

            public void ValidateRollback(
                in RollbackCommandContext context,
                int payloadVersion,
                ReadOnlyMemory<byte> payload)
            {
                var value = ReadTombstone(payloadVersion, payload);
                _runtime.ValidateRegistrationConsistency(value.ActorId);
            }

            public void Rollback(
                in RollbackCommandContext context,
                int payloadVersion,
                ReadOnlyMemory<byte> payload)
            {
                var value = ReadTombstone(payloadVersion, payload);
                _runtime.RestoreDestroyedActor(in value, context.TargetFrame);
            }
        }
    }

    [MemoryPackable]
    public readonly partial struct MobaActorRollbackIdPayload
    {
        [MemoryPackOrder(0)] public readonly int ActorId;

        public MobaActorRollbackIdPayload(int actorId) => ActorId = actorId;
    }

    [MemoryPackable]
    public readonly partial struct MobaActorRollbackTombstone
    {
        [MemoryPackOrder(0)] public readonly int ActorId;
        [MemoryPackOrder(1)] public readonly MobaEntityKind Kind;
        [MemoryPackOrder(2)] public readonly Transform3 Transform;
        [MemoryPackOrder(3)] public readonly Team Team;
        [MemoryPackOrder(4)] public readonly EntityMainType MainType;
        [MemoryPackOrder(5)] public readonly UnitSubType UnitSubType;
        [MemoryPackOrder(6)] public readonly string OwnerPlayerId;
        [MemoryPackOrder(7)] public readonly int ModelId;
        [MemoryPackOrder(8)] public readonly bool HasOwnerLink;
        [MemoryPackOrder(9)] public readonly int OwnerActorId;
        [MemoryPackOrder(10)] public readonly int RootOwnerActorId;
        [MemoryPackOrder(11)] public readonly int EntityVersion;

        [MemoryPackConstructor]
        public MobaActorRollbackTombstone(
            int actorId,
            MobaEntityKind kind,
            Transform3 transform,
            Team team,
            EntityMainType mainType,
            UnitSubType unitSubType,
            string ownerPlayerId,
            int modelId,
            bool hasOwnerLink,
            int ownerActorId,
            int rootOwnerActorId,
            int entityVersion)
        {
            ActorId = actorId;
            Kind = kind;
            Transform = transform;
            Team = team;
            MainType = mainType;
            UnitSubType = unitSubType;
            OwnerPlayerId = ownerPlayerId;
            ModelId = modelId;
            HasOwnerLink = hasOwnerLink;
            OwnerActorId = ownerActorId;
            RootOwnerActorId = rootOwnerActorId;
            EntityVersion = entityVersion;
        }
    }
}
