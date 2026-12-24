using System;
using System.Collections.Generic;
using System.Threading;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Demo.Moba.Services;
using AbilityKit.Demo.Moba.Services.EntityManager;
using MemoryPack;

namespace AbilityKit.Demo.Moba.Rollback
{
    // Restore before component and service providers: predicted spawns must not remain indexed.
    [MobaRollbackProvider(DefaultKey)]
    public sealed class MobaEntitasEntityRollbackProvider : IRollbackStructureRestoreProvider, IRollbackStatePreflightProvider
    {
        public const int DefaultKey = 10000;
        private readonly global::ActorContext _context;
        private readonly ActorIdAllocator _ids;
        private readonly MobaActorRegistry _actors;
        private readonly MobaEntityManager _entities;
        private readonly MobaSummonService _summons;
        private readonly MobaBrainService _brains;
        private readonly MobaActorRollbackCommandRuntime _commands;
        private readonly bool _allowMissingActorsRestoredByCommands;

        public MobaEntitasEntityRollbackProvider(global::ActorContext context, ActorIdAllocator ids,
            MobaActorRegistry actors, MobaEntityManager entities, MobaSummonService summons = null,
            bool allowMissingActorsRestoredByCommands = false, MobaBrainService brains = null)
            : this(context, ids, actors, entities, summons, allowMissingActorsRestoredByCommands, brains, null) { }

        internal MobaEntitasEntityRollbackProvider(global::ActorContext context, ActorIdAllocator ids,
            MobaActorRegistry actors, MobaEntityManager entities, MobaSummonService summons,
            bool allowMissingActorsRestoredByCommands, MobaBrainService brains, MobaActorRollbackCommandRuntime commands)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _ids = ids ?? throw new ArgumentNullException(nameof(ids));
            _actors = actors ?? throw new ArgumentNullException(nameof(actors));
            _entities = entities;
            _summons = summons;
            _brains = brains;
            _commands = commands;
            _allowMissingActorsRestoredByCommands = allowMissingActorsRestoredByCommands;
        }

        public int Key => DefaultKey;

        private Scratch _available;

        /// <summary>
        /// 同步调用独占的名单缓冲。数组长度与有效条目数一致，实体引用仅在清理期间持有。
        /// </summary>
        private sealed class Scratch
        {
            internal readonly RosterReader Reader = new RosterReader();
            internal readonly HashSet<int> Actors = new HashSet<int>();
            internal readonly HashSet<long> Casts = new HashSet<long>();
            internal readonly HashSet<int> SummonDiscards = new HashSet<int>();
            internal readonly Func<int, bool> ContainsActor;
            internal Scratch() => ContainsActor = Actors.Contains;
            internal readonly List<global::ActorEntity> Remove = new List<global::ActorEntity>();
            internal int[] ActorIds = Array.Empty<int>();
            internal long[] CastIds = Array.Empty<long>();
            internal int[] Versions = Array.Empty<int>();
        }

        private Scratch Rent() => Interlocked.Exchange(ref _available, null) ?? new Scratch();

        private void Release(Scratch scratch)
        {
            scratch.Remove.Clear();
            Interlocked.CompareExchange(ref _available, scratch, null);
        }

        /// <summary>
        /// 分别按身份升序捕获实体与施法名单，版本与排序后的实体逐项对应，返回独立快照。
        /// </summary>
        public byte[] Export(FrameIndex frame)
        {
            var scratch = Rent();
            try
            {
                var entities = _context.GetEntities();
                var actors = 0;
                var casts = 0;
                foreach (var entity in entities)
                {
                    if (entity.hasActorId) actors++;
                    if (entity.hasSkillCastInstanceId) casts++;
                }
                if (scratch.ActorIds.Length != actors) scratch.ActorIds = new int[actors];
                if (scratch.Versions.Length != actors) scratch.Versions = new int[actors];
                if (scratch.CastIds.Length != casts) scratch.CastIds = new long[casts];
                foreach (var entity in entities)
                {
                    if (entity.hasActorId) scratch.ActorIds[--actors] = entity.actorId.Value;
                    if (entity.hasSkillCastInstanceId) scratch.CastIds[--casts] = entity.skillCastInstanceId.Value;
                }
                Array.Sort(scratch.ActorIds);
                Array.Sort(scratch.CastIds);
                for (var index = 0; index < scratch.ActorIds.Length; index++)
                    scratch.Versions[index] = _actors.GetEntityVersion(scratch.ActorIds[index]);
                return MemoryPackSerializer.Serialize(new MobaEntitasEntityRollbackPayload(2, _ids.NextId,
                    scratch.ActorIds, scratch.CastIds, scratch.Versions));
            }
            finally { Release(scratch); }
        }

        /// <summary>
        /// 预检名单和召唤物归属，不修改世界或身份分配器。
        /// </summary>
        public void ValidateImport(FrameIndex frame, byte[] payload) => Recover(frame, payload, false);

        private void ValidateRoster(MobaEntitasEntityRollbackPayload snapshot, Scratch scratch)
        {
            var actors = scratch.Actors;
            var casts = scratch.Casts;
            actors.Clear();
            casts.Clear();
            foreach (var entity in _context.GetEntities())
            {
                if (entity.hasActorId) actors.Add(entity.actorId.Value);
                if (entity.hasSkillCastInstanceId) casts.Add(entity.skillCastInstanceId.Value);
            }
            foreach (var id in snapshot.ActorIds ?? Array.Empty<int>())
                if (!_allowMissingActorsRestoredByCommands && !actors.Contains(id))
                    throw new InvalidOperationException($"Confirmed actor {id} was destroyed before rollback.");
            foreach (var id in snapshot.CastIds ?? Array.Empty<long>())
                if (!casts.Contains(id)) throw new InvalidOperationException($"Confirmed skill cast {id} was destroyed before rollback.");
        }

        private HashSet<int> ValidateSummonDiscards(FrameIndex frame, Scratch scratch)
        {
            if (_commands == null) return null;
            /*
             * 单份名单没有 checkpoint；至少重新验证本地 journal、出生帧和归属，
             * 不将类型或启用预测等同于静默销毁许可。完整快照另校验实际 checkpoint。
             */
            var candidates = _commands.FindLiveSummonDiscards(scratch.ContainsActor, scratch.SummonDiscards);
            _commands.ValidateLiveSummonBirths(frame, candidates, _summons);
            return candidates;
        }

        internal static HashSet<int> ReadSnapshotActorIds(ReadOnlySpan<byte> payload)
        {
            var snapshot = Read(payload);
            return FillActorIds(snapshot.ActorIds, new HashSet<int>());
        }

        private static HashSet<int> FillActorIds(int[] actorIds, HashSet<int> ids)
        {
            ids.Clear();
            foreach (var id in actorIds ?? Array.Empty<int>())
                if (id <= 0 || !ids.Add(id))
                    throw new InvalidOperationException("Entitas entity rollback payload contains a duplicate or invalid actor identity.");
            return ids;
        }

        /// <summary>
        /// 同步预检独占的实体名单读取器。结果仅在下一次读取前有效，旧布局仍由原格式化器处理。
        /// </summary>
        internal sealed class RosterReader
        {
            private readonly HashSet<int> _ids = new HashSet<int>();
            private int[] _actors;
            private long[] _casts;
            private int[] _versions;

            internal HashSet<int> ReadIds(ReadOnlySpan<byte> payload)
                => FillActorIds(Decode(payload).ActorIds, _ids);

            internal MobaEntitasEntityRollbackPayload Decode(ReadOnlySpan<byte> payload)
            {
                if (payload.IsEmpty) throw new InvalidOperationException("Missing Entitas entity rollback payload.");
                using var state = MemoryPackReaderOptionalStatePool.Rent(null);
                var reader = new MemoryPackReader(payload, state);
                try
                {
                    if (!reader.TryReadObjectHeader(out var members) || members != 5)
                        return Read(payload);
                    var version = reader.ReadUnmanaged<int>();
                    var nextActorId = reader.ReadUnmanaged<int>();
                    reader.ReadUnmanagedArray(ref _actors);
                    reader.ReadUnmanagedArray(ref _casts);
                    reader.ReadUnmanagedArray(ref _versions);
                    ValidateHeader(version, nextActorId);
                    return new MobaEntitasEntityRollbackPayload(version, nextActorId, _actors, _casts, _versions);
                }
                finally { reader.Dispose(); }
            }
        }

        /// <summary>
        /// 从同一份解码结果先校验 Actor 身份，再校验对应的实体代号。
        /// </summary>
        internal static HashSet<int> ReadVersionedRoster(ReadOnlySpan<byte> payload, out Dictionary<int, int> versions)
        {
            var snapshot = Read(payload);
            var ids = FillActorIds(snapshot.ActorIds, new HashSet<int>());
            versions = ReadVersions(snapshot);
            return ids;
        }

        internal static Dictionary<int, int> ReadSnapshotActorEntityVersions(byte[] payload) => ReadVersions(Read(payload));

        private static Dictionary<int, int> ReadVersions(MobaEntitasEntityRollbackPayload snapshot)
        {
            var versions = new Dictionary<int, int>();
            var actorIds = snapshot.ActorIds ?? Array.Empty<int>();
            var actorVersions = snapshot.ActorEntityVersions;
            if (actorVersions == null || actorVersions.Length != actorIds.Length)
                throw new InvalidOperationException("Entitas entity rollback payload omits actor entity versions.");
            for (var i = 0; i < actorIds.Length; i++)
            {
                if (actorVersions[i] <= 0 || !versions.TryAdd(actorIds[i], actorVersions[i]))
                    throw new InvalidOperationException("Entitas entity rollback payload contains invalid actor entity versions.");
            }
            return versions;
        }

        /// <summary>
        /// 通过全部结构预检后移除预测实体，再恢复身份分配器。
        /// </summary>
        public void Import(FrameIndex frame, byte[] payload) => Recover(frame, payload, true);

        private void Recover(FrameIndex frame, byte[] payload, bool apply)
        {
            var scratch = Rent();
            try
            {
                var snapshot = scratch.Reader.Decode(payload);
                ValidateRoster(snapshot, scratch);
                scratch.Actors.Clear();
                foreach (var id in snapshot.ActorIds ?? Array.Empty<int>()) scratch.Actors.Add(id);
                var summonDiscards = ValidateSummonDiscards(frame, scratch);
                if (!apply) return;
                scratch.Casts.Clear();
                foreach (var id in snapshot.CastIds ?? Array.Empty<long>()) scratch.Casts.Add(id);
                Apply(snapshot.NextActorId, scratch, summonDiscards);
            }
            finally { Release(scratch); }
        }

        private void Apply(int nextActorId, Scratch scratch, HashSet<int> summonDiscards)
        {
            var actorIds = scratch.Actors;
            var castIds = scratch.Casts;
            var remove = scratch.Remove;
            foreach (var entity in _context.GetEntities())
            {
                if (entity.hasActorId && !actorIds.Contains(entity.actorId.Value) ||
                    entity.hasSkillCastInstanceId && !castIds.Contains(entity.skillCastInstanceId.Value))
                    remove.Add(entity);
            }
            foreach (var entity in remove)
            {
                if (entity.hasActorId)
                {
                    var id = entity.actorId.Value;
                    /*
                     * 已验证的预测出生不走正常停用，避免回滚触发 Brain 结束回调。
                     */
                    if (summonDiscards != null && summonDiscards.Contains(id))
                        _brains?.DiscardCreatedActorBrain(entity);
                    else
                        _brains?.DeactivateBrain(entity);
                    if (_entities != null && _entities.TryGetActorEntity(id, out var indexed) && ReferenceEquals(indexed, entity))
                        _entities.UnregisterSilently(id, out _, publishObjectLifecycle: false);
                    if (_actors.TryGetRegistered(id, out var registered) && ReferenceEquals(registered, entity))
                        _actors.Unregister(id);
                    _actors.ForgetEntityIdentity(id);
                }
                if (entity.isEnabled) entity.Destroy();
            }
            _summons?.PruneRollbackActors(actorIds);
            _ids.Reset(nextActorId);
        }

        private static MobaEntitasEntityRollbackPayload Read(ReadOnlySpan<byte> payload)
        {
            if (payload.IsEmpty) throw new InvalidOperationException("Missing Entitas entity rollback payload.");
            var snapshot = MemoryPackSerializer.Deserialize<MobaEntitasEntityRollbackPayload>(payload);
            ValidateHeader(snapshot.Version, snapshot.NextActorId);
            return snapshot;
        }

        private static void ValidateHeader(int version, int nextActorId)
        {
            if ((version != 1 && version != 2) || nextActorId < 1)
                throw new InvalidOperationException("Unsupported Entitas entity rollback payload.");
        }
    }

    [MemoryPackable]
    public readonly partial struct MobaEntitasEntityRollbackPayload
    {
        [MemoryPackOrder(0)] public readonly int Version;
        [MemoryPackOrder(1)] public readonly int NextActorId;
        [MemoryPackOrder(2)] public readonly int[] ActorIds;
        [MemoryPackOrder(3)] public readonly long[] CastIds;
        [MemoryPackOrder(4)] public readonly int[] ActorEntityVersions;

        [MemoryPackConstructor]
        public MobaEntitasEntityRollbackPayload(int version, int nextActorId, int[] actorIds, long[] castIds,
            int[] actorEntityVersions)
        {
            Version = version;
            NextActorId = nextActorId;
            ActorIds = actorIds;
            CastIds = castIds;
            ActorEntityVersions = actorEntityVersions;
        }

        public MobaEntitasEntityRollbackPayload(int version, int nextActorId, int[] actorIds, long[] castIds)
            : this(version, nextActorId, actorIds, castIds, null) { }
    }
}
