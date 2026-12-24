using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Demo.Moba.Components;
using AbilityKit.Demo.Moba.Services.Passive;
using AbilityKit.Demo.Moba.Services.StateSync;
using AbilityKit.Demo.Moba.Services.Motion;
using AbilityKit.Demo.Moba.Services;
using MemoryPack;

namespace AbilityKit.Demo.Moba.Rollback
{
    [MobaRollbackProvider(DefaultKey)]
    public sealed class MobaEntitasComponentRollbackProvider : IRollbackStateProvider,
        IRollbackStatePreflightProvider, IMobaStateRecoveryProvider
    {
        public const int DefaultKey = 10018;
        public const int CurrentVersion = 4;
        private const int ComponentMetadataMagic = 0x4D434D31;
        private const byte FlyingProjectileFlag = 1;
        private const byte ProjectileLauncherFlag = 2;
        private const byte SummonMetaFlag = 4;
        private readonly global::ActorContext _context;
        private readonly bool _allowMissingActorsRestoredByCommands;
        private ExportScratch _availableScratch;
        internal MobaPassiveSkillLifecycleService PassiveRollbackRebind { get; set; }

        public MobaEntitasComponentRollbackProvider(
            global::ActorContext context,
            bool allowMissingActorsRestoredByCommands = false)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            _allowMissingActorsRestoredByCommands = allowMissingActorsRestoredByCommands;
        }

        public int Key => DefaultKey;

        public string Name => "EntitasComponents";

        public byte[] ExportState(FrameIndex frame) => Export(frame);

        public void ImportState(FrameIndex frame, byte[] payload) => Import(frame, payload);

        /// <summary>
        /// 按正式快照的字节顺序累加哈希，不分配独立的快照副本。
        /// </summary>
        public void AddStateHash(FrameIndex frame, ref MobaStateHashBuilder hash)
        {
            var scratch = Interlocked.Exchange(ref _availableScratch, null) ?? new ExportScratch();
            try
            {
                var payload = scratch.Capture(_context);
                hash.AddInt(Key);
                hash.AddInt(payload.Length);
                foreach (var value in payload) hash.AddByte(value);
            }
            finally
            {
                Release(scratch);
            }
        }

        /// <summary>
        /// 导出独立持有的快照，后续采集不会覆盖已交付的字节。
        /// </summary>
        public byte[] Export(FrameIndex frame)
        {
            var scratch = Interlocked.Exchange(ref _availableScratch, null) ?? new ExportScratch();
            try
            {
                return scratch.Capture(_context).ToArray();
            }
            finally
            {
                Release(scratch);
            }
        }

        private void Release(ExportScratch scratch)
        {
            scratch.Entities.Clear();
            Interlocked.CompareExchange(ref _availableScratch, scratch, null);
        }

        /// <summary>
        /// 单次同步采集独占的工作区。先按身份排序，使组件长度不同的实体也能复用对应槽位。
        /// </summary>
        private sealed class ExportScratch : IBufferWriter<byte>
        {
            internal readonly List<global::ActorEntity> Entities = new List<global::ActorEntity>();
            private readonly MemoryStream _stream = new MemoryStream();
            private readonly BinaryWriter _writer;
            private MobaEntitasComponentRollbackEntry[] _entries = Array.Empty<MobaEntitasComponentRollbackEntry>();
            private byte[] _buffer = Array.Empty<byte>();
            private int _written;

            internal ExportScratch() => _writer = new BinaryWriter(_stream);

            private static int ActorId(global::ActorEntity entity) => entity.hasActorId ? entity.actorId.Value : 0;
            private static long CastId(global::ActorEntity entity) => entity.hasSkillCastInstanceId ? entity.skillCastInstanceId.Value : 0;

            internal ReadOnlySpan<byte> Capture(global::ActorContext context)
            {
                foreach (var entity in context.GetEntities())
                    if (entity.hasActorId || entity.hasSkillCastInstanceId) Entities.Add(entity);
                Entities.Sort((left, right) =>
                {
                    var order = ActorId(left).CompareTo(ActorId(right));
                    return order != 0 ? order : CastId(left).CompareTo(CastId(right));
                });
                if (_entries.Length != Entities.Count) Array.Resize(ref _entries, Entities.Count);
                for (var index = 0; index < Entities.Count; index++)
                {
                    var entity = Entities[index];
                    _stream.SetLength(0);
                    Write(entity, _writer);
                    var length = checked((int)_stream.Length);
                    var data = _entries[index].Data;
                    if (data == null || data.Length != length) data = new byte[length];
                    Buffer.BlockCopy(_stream.GetBuffer(), 0, data, 0, length);
                    _entries[index] = new MobaEntitasComponentRollbackEntry(ActorId(entity), CastId(entity), data);
                }
                _written = 0;
                MemoryPackSerializer.Serialize(this, new MobaEntitasComponentRollbackPayload(CurrentVersion, _entries));
                return _buffer.AsSpan(0, _written);
            }

            void IBufferWriter<byte>.Advance(int count)
            {
                if (count < 0 || count > _buffer.Length - _written) throw new ArgumentOutOfRangeException(nameof(count));
                _written += count;
            }

            Memory<byte> IBufferWriter<byte>.GetMemory(int sizeHint) => Reserve(sizeHint);
            Span<byte> IBufferWriter<byte>.GetSpan(int sizeHint) => Reserve(sizeHint).Span;

            private Memory<byte> Reserve(int sizeHint)
            {
                if (sizeHint < 0) throw new ArgumentOutOfRangeException(nameof(sizeHint));
                var required = checked(_written + Math.Max(1, sizeHint));
                if (required > _buffer.Length)
                    Array.Resize(ref _buffer, Math.Max(required, Math.Max(256, _buffer.Length * 2)));
                return _buffer.AsMemory(_written);
            }
        }

        private RecoveryScratch _availableRecovery;

        /// <summary>
        /// 校验全部组件和目标身份，不修改正式世界。
        /// </summary>
        public void ValidateImport(FrameIndex frame, byte[] payload) => Recover(frame, payload, false);

        /// <summary>
        /// 使用同一次解码的条目完成预检、目标解析和导入，不跨调用缓存快照。
        /// </summary>
        public void Import(FrameIndex frame, byte[] payload) => Recover(frame, payload, true);

        private void Recover(FrameIndex frame, byte[] payload, bool apply)
        {
            var scratch = Interlocked.Exchange(ref _availableRecovery, null) ?? new RecoveryScratch();
            try
            {
                var entries = scratch.Decode(payload);
                Inspect(entries, frame.Value, scratch, null);
                foreach (var entity in _context.GetEntities())
                {
                    if (entity.hasActorId) scratch.Actors.TryAdd(entity.actorId.Value, entity);
                    if (entity.hasSkillCastInstanceId) scratch.Casts.TryAdd(entity.skillCastInstanceId.Value, entity);
                }
                foreach (var entry in entries)
                {
                    global::ActorEntity target;
                    if (entry.ActorId > 0) scratch.Actors.TryGetValue(entry.ActorId, out target);
                    else scratch.Casts.TryGetValue(entry.CastId, out target);
                    if (target == null)
                    {
                        if (entry.ActorId == 0 || !_allowMissingActorsRestoredByCommands)
                            throw new InvalidOperationException($"Missing or invalid Entitas component snapshot for actor {entry.ActorId}, cast {entry.CastId}.");
                        if (apply) throw new InvalidOperationException($"Entitas actor {entry.ActorId}, cast {entry.CastId} is missing.");
                    }
                    if (apply) scratch.Targets.Add(target);
                }
                if (apply) ApplyEntries(entries, scratch);
            }
            finally
            {
                scratch.Clear();
                Interlocked.CompareExchange(ref _availableRecovery, scratch, null);
            }
        }

        /// <summary>
        /// 预检实体始终属于隔离上下文，正式实体引用仅在本次调用期间有效。
        /// </summary>
        private sealed class RecoveryScratch
        {
            private MobaEntitasComponentRollbackEntry[] _entries = Array.Empty<MobaEntitasComponentRollbackEntry>();
            internal readonly global::ActorContext Context = new global::ActorContext();
            internal readonly HashSet<int> ActorIds = new HashSet<int>();
            internal readonly HashSet<int> InspectionKeys = new HashSet<int>();
            internal readonly HashSet<long> CastIds = new HashSet<long>();
            internal readonly Dictionary<int, global::ActorEntity> Actors = new Dictionary<int, global::ActorEntity>();
            internal readonly Dictionary<long, global::ActorEntity> Casts = new Dictionary<long, global::ActorEntity>();
            internal readonly List<global::ActorEntity> Targets = new List<global::ActorEntity>();
            internal readonly MemoryStream Stream = new MemoryStream();
            internal readonly BinaryReader Reader;

            internal RecoveryScratch() => Reader = new BinaryReader(Stream);

            /// <summary>
            /// 在独占槽位内读取当前版本的完整布局。其他布局交回原格式化器，保留其兼容和报错行为。
            /// </summary>
            internal MobaEntitasComponentRollbackEntry[] Decode(ReadOnlySpan<byte> payload)
            {
                if (payload.IsEmpty) throw new InvalidOperationException("Missing Entitas component snapshot.");
                using var state = MemoryPackReaderOptionalStatePool.Rent(null);
                var reader = new MemoryPackReader(payload, state);
                try
                {
                    if (!reader.TryReadObjectHeader(out var members) || members != 2 ||
                        reader.ReadUnmanaged<int>() != CurrentVersion || !reader.TryReadCollectionHeader(out var count) ||
                        count < 0 || count > reader.Remaining / (sizeof(byte) + sizeof(int) + sizeof(long) + sizeof(int)))
                        return Read(payload).Entries ?? Array.Empty<MobaEntitasComponentRollbackEntry>();
                    if (_entries.Length != count) Array.Resize(ref _entries, count);
                    for (var index = 0; index < count; index++)
                    {
                        if (!reader.TryReadObjectHeader(out members) || members != 3)
                            return Read(payload).Entries ?? Array.Empty<MobaEntitasComponentRollbackEntry>();
                        var actor = reader.ReadUnmanaged<int>();
                        var cast = reader.ReadUnmanaged<long>();
                        if (!reader.TryReadCollectionHeader(out var length) || length <= 0 || length > reader.Remaining)
                            return Read(payload).Entries ?? Array.Empty<MobaEntitasComponentRollbackEntry>();
                        var data = _entries[index].Data;
                        if (data == null || data.Length != length) data = new byte[length];
                        reader.GetRemainingSource(out var source, out _);
                        source.Slice(0, length).CopyTo(data);
                        reader.Advance(length);
                        _entries[index] = new MobaEntitasComponentRollbackEntry(actor, cast, data);
                    }
                    return _entries;
                }
                finally { reader.Dispose(); }
            }

            internal void Clear()
            {
                ActorIds.Clear();
                CastIds.Clear();
                Actors.Clear();
                Casts.Clear();
                Targets.Clear();
                Stream.SetLength(0);
            }
        }

        /// <summary>
        /// 关系预检独占的组件读取器。每次重新解析并检查全部 Actor 和 Cast，索引仅在本次调用内有效。
        /// </summary>
        internal sealed class ActorSummaryReader
        {
            private readonly RecoveryScratch _scratch = new RecoveryScratch();
            private readonly Dictionary<int, MobaEntitasComponentSnapshotSummary> _actors = new Dictionary<int, MobaEntitasComponentSnapshotSummary>();

            internal Dictionary<int, MobaEntitasComponentSnapshotSummary> ReadActors(ReadOnlySpan<byte> payload, int frame)
            {
                _actors.Clear();
                try
                {
                    Inspect(_scratch.Decode(payload), frame, _scratch, null, _actors);
                    return _actors;
                }
                finally { _scratch.Clear(); }
            }
        }

        internal static MobaEntitasComponentSnapshotSummary[] ReadSnapshotSummaries(ReadOnlySpan<byte> payload, int frame)
        {
            var entries = Read(payload).Entries ?? Array.Empty<MobaEntitasComponentRollbackEntry>();
            var summaries = new MobaEntitasComponentSnapshotSummary[entries.Length];
            Inspect(entries, frame, new RecoveryScratch(), summaries);
            return summaries;
        }

        private static void Inspect(MobaEntitasComponentRollbackEntry[] entries, int frame,
            RecoveryScratch scratch, MobaEntitasComponentSnapshotSummary[] summaries,
            Dictionary<int, MobaEntitasComponentSnapshotSummary> actors = null)
        {
            for (var i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (entry.ActorId < 0 || entry.CastId < 0 || (entry.ActorId > 0) == (entry.CastId > 0) || entry.Data == null || entry.Data.Length == 0 ||
                    entry.ActorId > 0 && !scratch.ActorIds.Add(entry.ActorId) ||
                    entry.ActorId == 0 && !scratch.CastIds.Add(entry.CastId))
                    throw new InvalidOperationException("Entitas component rollback payload contains a duplicate or invalid identity.");

                var temporary = scratch.Context.CreateEntity();
                try
                {
                    var metadata = Restore(temporary, entry.Data, scratch, inspect: true);
                    if (temporary.hasActorId || temporary.hasSkillCastInstanceId)
                        throw new InvalidOperationException("Entitas component data must not redefine rollback identity.");
                    ValidateRetention(temporary, entry.CastId, frame);
                    if (summaries == null && (actors == null || entry.ActorId == 0)) continue;
                    var summary = new MobaEntitasComponentSnapshotSummary(
                        entry.ActorId,
                        entry.CastId,
                        (metadata.Flags & FlyingProjectileFlag) != 0,
                        (metadata.Flags & ProjectileLauncherFlag) != 0,
                        metadata.LauncherProjectileId,
                        (metadata.Flags & SummonMetaFlag) != 0,
                        metadata.SummonId,
                        temporary.hasProjectileLauncher ? temporary.projectileLauncher.LauncherId : 0,
                        temporary.hasProjectileLauncher ? temporary.projectileLauncher.ScheduleId : 0,
                        temporary.hasProjectileLauncher ? temporary.projectileLauncher.RootActorId : 0,
                        temporary.hasProjectileLauncher ? temporary.projectileLauncher.IntervalFrames : 0,
                        temporary.hasProjectileLauncher ? temporary.projectileLauncher.TotalCount : 0,
                        temporary.hasProjectileLauncher ? temporary.projectileLauncher.EndTimeMs : 0,
                        temporary.hasProjectileLauncher ? temporary.projectileLauncher.ActiveBullets : 0);
                    if (summaries != null) summaries[i] = summary;
                    if (actors != null && entry.ActorId > 0) actors.Add(entry.ActorId, summary);
                }
                finally
                {
                    temporary.Destroy();
                }
            }
        }

        /// <summary>
        /// 为领域关系校验建立本次目标 Actor 组件索引；Cast 条目不占 Actor 键。
        /// 原 codec 仍唯一负责值解析与身份检查，不缓存或重排业务集合。
        /// </summary>
        internal static Dictionary<int, MobaEntitasComponentSnapshotSummary> IndexActorSummaries(
            MobaEntitasComponentSnapshotSummary[] summaries)
        {
            var result = new Dictionary<int, MobaEntitasComponentSnapshotSummary>();
            foreach (var summary in summaries)
                if (summary.ActorId > 0) result.Add(summary.ActorId, summary);
            return result;
        }

        private void ApplyEntries(MobaEntitasComponentRollbackEntry[] entries, RecoveryScratch scratch)
        {
            var targets = scratch.Targets;
            for (var i = 0; i < entries.Length; i++)
            {
                var metadata = Restore(targets[i], entries[i].Data, scratch, inspect: false);
                targets[i].isFlyingProjectileTag = (metadata.Flags & FlyingProjectileFlag) != 0;
                if (targets[i].hasTransform)
                    MobaMotionStateSync.SyncFromTransform(targets[i], targets[i].transform.Value);
                MobaResourceAttributeContextProjector.RefreshRestored(targets[i]);
                /*
                 * 只有注册表同时恢复联合生命周期所有者时才启用被动重绑。
                 */
                PassiveRollbackRebind?.MarkRollbackRebind(targets[i]);
            }
        }

        private static void ValidateRetention(global::ActorEntity e, long castId, int frame)
        {
            if (castId == 0)
            {
                if (e.hasSkillCastRetention || e.hasSkillCastDestroyRequest || e.isSkillCastRunningTag || e.hasSkillCastCancelRequest)
                    throw new InvalidOperationException("Actor snapshot contains Cast lifecycle state.");
                return;
            }
            if (!e.hasSkillCastRetention || e.skillCastRetention.LastObservedFrame < 0 ||
                e.skillCastRetention.LastObservedFrame > frame)
                throw new InvalidOperationException("Invalid Cast retention anchor.");
            if (!e.hasSkillCastDestroyRequest) return;
            var request = e.skillCastDestroyRequest;
            if (e.isSkillCastRunningTag || request.RequestFrame <= e.skillCastRetention.LastObservedFrame ||
                request.RequestFrame > frame || request.MinConfirmedFrame < request.RequestFrame ||
                (request.Reason != SkillDestroyReason.CompletedRetainExpired &&
                 request.Reason != SkillDestroyReason.CancelledRetainExpired &&
                 request.Reason != SkillDestroyReason.FailedRetainExpired))
                throw new InvalidOperationException("Invalid Cast retention destroy request.");
        }

        private static void Write(global::ActorEntity e, BinaryWriter w)
        {
            // 逐字段序列化由生成器产出，覆盖 pin 配置中标记 serialize:true 的组件。
            global::ActorComponentSerialization.Write(e, w);
            var flags = (byte)0;
            if (e.isFlyingProjectileTag) flags |= FlyingProjectileFlag;
            var launcherProjectileId = e.hasProjectileLauncher ? e.projectileLauncher.ProjectileId : 0;
            if (e.hasProjectileLauncher) flags |= ProjectileLauncherFlag;
            var summonId = e.hasSummonMeta ? e.summonMeta.SummonId : 0;
            if (e.hasSummonMeta) flags |= SummonMetaFlag;
            w.Write(ComponentMetadataMagic);
            w.Write(flags);
            w.Write(launcherProjectileId);
            w.Write(summonId);
        }

        private static ComponentMetadata Restore(global::ActorEntity entity, byte[] data, RecoveryScratch scratch, bool inspect)
        {
            var stream = scratch.Stream;
            stream.SetLength(0);
            stream.Write(data, 0, data.Length);
            stream.Position = 0;
            var reader = scratch.Reader;
            if (inspect)
                global::ActorComponentSerialization.RestoreForInspection(entity, reader, typeof(ResourceContainerComponent), scratch.InspectionKeys);
            else
                global::ActorComponentSerialization.Restore(entity, reader);
            var remaining = reader.BaseStream.Length - reader.BaseStream.Position;
            if (remaining != sizeof(int) + sizeof(byte) + sizeof(int) + sizeof(int))
                throw new InvalidOperationException("Unexpected Entitas component snapshot trailing data.");
            if (reader.ReadInt32() != ComponentMetadataMagic)
                throw new InvalidOperationException("Unsupported Entitas component metadata.");
            var flags = reader.ReadByte();
            if ((flags & ~(FlyingProjectileFlag | ProjectileLauncherFlag | SummonMetaFlag)) != 0)
                throw new InvalidOperationException("Invalid Entitas component metadata flags.");
            return new ComponentMetadata(flags, reader.ReadInt32(), reader.ReadInt32());
        }

        private readonly struct ComponentMetadata
        {
            public ComponentMetadata(byte flags, int launcherProjectileId, int summonId)
            { Flags = flags; LauncherProjectileId = launcherProjectileId; SummonId = summonId; }
            public byte Flags { get; }
            public int LauncherProjectileId { get; }
            public int SummonId { get; }
        }

        private static MobaEntitasComponentRollbackPayload Read(ReadOnlySpan<byte> payload)
        {
            if (payload.IsEmpty) throw new InvalidOperationException("Missing Entitas component snapshot.");
            var snapshot = MemoryPackSerializer.Deserialize<MobaEntitasComponentRollbackPayload>(payload);
            if (snapshot.Version != CurrentVersion) throw new InvalidOperationException("Unsupported Entitas component snapshot version.");
            return snapshot;
        }
    }

    internal readonly struct MobaEntitasComponentSnapshotSummary
    {
        internal MobaEntitasComponentSnapshotSummary(int actorId, long castId, bool flyingProjectile,
            bool projectileLauncher, int launcherProjectileId, bool summonMeta, int summonId, int launcherId,
            int scheduleId = 0, int launcherRootActorId = 0, int launcherIntervalFrames = 0, int launcherTotalCount = 0,
            long launcherEndTimeMs = 0, int launcherActiveBullets = 0)
        {
            ActorId = actorId;
            CastId = castId;
            HasFlyingProjectile = flyingProjectile;
            HasProjectileLauncher = projectileLauncher;
            LauncherProjectileId = launcherProjectileId;
            HasSummonMeta = summonMeta;
            SummonId = summonId;
            LauncherId = launcherId;
            ScheduleId = scheduleId;
            LauncherRootActorId = launcherRootActorId;
            LauncherIntervalFrames = launcherIntervalFrames;
            LauncherTotalCount = launcherTotalCount;
            LauncherEndTimeMs = launcherEndTimeMs;
            LauncherActiveBullets = launcherActiveBullets;
        }

        internal int ActorId { get; }
        internal long CastId { get; }
        internal bool HasFlyingProjectile { get; }
        internal bool HasProjectileLauncher { get; }
        internal int LauncherProjectileId { get; }
        internal int LauncherId { get; }
        internal int ScheduleId { get; }
        internal int LauncherRootActorId { get; }
        internal int LauncherIntervalFrames { get; }
        internal int LauncherTotalCount { get; }
        internal long LauncherEndTimeMs { get; }
        internal int LauncherActiveBullets { get; }
        internal bool HasSummonMeta { get; }
        internal int SummonId { get; }
    }

    [MemoryPackable]
    public readonly partial struct MobaEntitasComponentRollbackPayload
    {
        [MemoryPackOrder(0)] public readonly int Version;
        [MemoryPackOrder(1)] public readonly MobaEntitasComponentRollbackEntry[] Entries;
        [MemoryPackConstructor]
        public MobaEntitasComponentRollbackPayload(int version, MobaEntitasComponentRollbackEntry[] entries)
        { Version = version; Entries = entries; }
    }

    [MemoryPackable]
    public readonly partial struct MobaEntitasComponentRollbackEntry
    {
        [MemoryPackOrder(0)] public readonly int ActorId;
        [MemoryPackOrder(1)] public readonly long CastId;
        [MemoryPackOrder(2)] public readonly byte[] Data;
        [MemoryPackConstructor]
        public MobaEntitasComponentRollbackEntry(int actorId, long castId, byte[] data)
        { ActorId = actorId; CastId = castId; Data = data; }
    }
}
