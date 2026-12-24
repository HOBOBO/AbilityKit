using System;
using System.Collections.Generic;
using System.IO;
using System.Buffers.Binary;
using System.Threading;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Demo.Moba.Services;

namespace AbilityKit.Demo.Moba.Rollback
{
    [MobaRollbackProvider(DefaultKey)]
    public sealed class MobaSummonRollbackProvider : IRollbackStateProvider, IRollbackStatePreflightProvider, IRollbackSnapshotPreflightProvider
    {
        public const int DefaultKey = 12003;
        private const int Version = 2;
        private readonly MobaSummonService _summons;
        private readonly MobaActorRegistry _actors;
        private readonly MobaSkillCastRuntimeService _skills;

        private const int HeaderBytes = 4 * sizeof(int);
        private const int RuntimeBytes = 2 * sizeof(long) + sizeof(int);
        private const int OriginBytes = 3 * sizeof(int) + sizeof(byte) + 4 * sizeof(long) + RuntimeBytes;
        private const int SourceBytes = 3 * sizeof(int) + 3 * sizeof(long) + RuntimeBytes + OriginBytes;
        private const int RetainBytes = 3 * sizeof(long) + RuntimeBytes + 2 * sizeof(int);
        private const int EntryBytes = 3 * sizeof(int) + SourceBytes + RetainBytes;
        private const int OrdinalBytes = 4 * sizeof(int) + sizeof(long);
        private const int RequestBytes = OrdinalBytes + sizeof(byte) + 2 * sizeof(int);
        private Scratch _available;

        /// <summary>
        /// 每次调用独占一份读写缓冲。校验或恢复失败时也归还，下一次读取先清空数据。
        /// </summary>
        private sealed class Scratch
        {
            internal readonly List<MobaSummonRollbackEntry> Entries = new List<MobaSummonRollbackEntry>();
            internal readonly List<MobaSummonRequestResult> Requests = new List<MobaSummonRequestResult>();
            internal readonly List<KeyValuePair<MobaSummonInputIdentity, int>> NextOrdinals = new List<KeyValuePair<MobaSummonInputIdentity, int>>();
            internal readonly HashSet<int> Actors = new HashSet<int>();
            internal readonly HashSet<MobaSummonRequestKey> RequestKeys = new HashSet<MobaSummonRequestKey>();
            internal readonly Dictionary<MobaSummonInputIdentity, int> Ordinals = new Dictionary<MobaSummonInputIdentity, int>();
            internal readonly MobaEntitasEntityRollbackProvider.RosterReader Roster = new MobaEntitasEntityRollbackProvider.RosterReader();
            internal MobaEntitasComponentRollbackProvider.ActorSummaryReader Components;
        }

        private Scratch Rent() => Interlocked.Exchange(ref _available, null) ?? new Scratch();
        private void Release(Scratch scratch) => Interlocked.CompareExchange(ref _available, scratch, null);

        /// <summary>
        /// 直接写入独立持有的 v2 小端定长快照。
        /// </summary>
        private ref struct SnapshotWriter
        {
            private Span<byte> _remaining;
            internal SnapshotWriter(Span<byte> bytes) => _remaining = bytes;
            internal bool Complete => _remaining.IsEmpty;
            internal void Write(int value)
            {
                BinaryPrimitives.WriteInt32LittleEndian(_remaining, value);
                _remaining = _remaining.Slice(sizeof(int));
            }
            internal void Write(long value)
            {
                BinaryPrimitives.WriteInt64LittleEndian(_remaining, value);
                _remaining = _remaining.Slice(sizeof(long));
            }
            internal void Write(byte value)
            {
                _remaining[0] = value;
                _remaining = _remaining.Slice(1);
            }
            internal void Write(bool value) => Write((byte)(value ? 1 : 0));
        }

        /// <summary>
        /// 同步读取借用的字节切片，保留原二进制读取器的截断异常和非零布尔语义。
        /// </summary>
        private ref struct SnapshotReader
        {
            private ReadOnlySpan<byte> _remaining;
            internal SnapshotReader(ReadOnlySpan<byte> bytes) => _remaining = bytes;
            internal bool Complete => _remaining.IsEmpty;
            private ReadOnlySpan<byte> Take(int size)
            {
                if (_remaining.Length < size) throw new EndOfStreamException();
                var result = _remaining.Slice(0, size);
                _remaining = _remaining.Slice(size);
                return result;
            }
            internal int ReadInt32() => BinaryPrimitives.ReadInt32LittleEndian(Take(sizeof(int)));
            internal long ReadInt64() => BinaryPrimitives.ReadInt64LittleEndian(Take(sizeof(long)));
            internal byte ReadByte() => Take(1)[0];
            internal bool ReadBoolean() => ReadByte() != 0;
        }

        public MobaSummonRollbackProvider(MobaSummonService summons, MobaActorRegistry actors, MobaSkillCastRuntimeService skills)
        { _summons = summons ?? throw new ArgumentNullException(nameof(summons)); _actors = actors ?? throw new ArgumentNullException(nameof(actors)); _skills = skills ?? throw new ArgumentNullException(nameof(skills)); }

        public int Key => DefaultKey;

        /// <summary>
        /// 直接生成调用方持有的完整 v2 快照，不向外暴露可复用缓冲。
        /// </summary>
        public byte[] Export(FrameIndex frame)
        {
            var state = Rent();
            try
            {
                _summons.CaptureRollbackState(state.Entries, state.Requests, state.NextOrdinals);
                var payload = new byte[checked(HeaderBytes + state.Entries.Count * EntryBytes +
                    state.Requests.Count * RequestBytes + state.NextOrdinals.Count * OrdinalBytes)];
                var writer = new SnapshotWriter(payload);
                writer.Write(Version); writer.Write(state.Entries.Count);
                foreach (var entry in state.Entries)
                {
                    var source = entry.Source;
                    var retain = entry.Retain;
                    writer.Write(entry.RootOwnerActorId); writer.Write(entry.OwnerActorId); writer.Write(entry.ActorId);
                    WriteSource(ref writer, in source); WriteRetain(ref writer, in retain);
                }
                writer.Write(state.Requests.Count);
                foreach (var request in state.Requests)
                {
                    writer.Write(request.Key.ActorId);
                    writer.Write(request.Key.EntityVersion);
                    writer.Write(request.Key.InputSequence);
                    writer.Write(request.Key.Frame);
                    writer.Write(request.Key.Ordinal);
                    writer.Write(request.Accepted);
                    writer.Write(request.SummonActorId);
                    writer.Write(request.Frame);
                }
                writer.Write(state.NextOrdinals.Count);
                foreach (var ordinal in state.NextOrdinals)
                {
                    writer.Write(ordinal.Key.ActorId);
                    writer.Write(ordinal.Key.EntityVersion);
                    writer.Write(ordinal.Key.InputSequence);
                    writer.Write(ordinal.Key.Frame);
                    writer.Write(ordinal.Value);
                }
                if (!writer.Complete) throw new InvalidOperationException("Unexpected Summon rollback payload size.");
                return payload;
            }
            finally { Release(state); }
        }

        /// <summary>
        /// 验证快照结构、身份唯一性及请求序号，不写入运行时。
        /// </summary>
        public void ValidateImport(FrameIndex frame, byte[] payload)
        {
            var scratch = Rent();
            try { Read(payload, scratch); }
            finally { Release(scratch); }
        }

        /// <summary>
        /// 使用目标帧的实体、组件及技能生命周期检查召唤物关系。
        /// </summary>
        public void ValidateSnapshot(RollbackSnapshotPreflightContext context)
        {
            var scratch = Rent();
            try { ValidateSnapshot(context, scratch); }
            finally { Release(scratch); }
        }

        private static void ValidateSnapshot(RollbackSnapshotPreflightContext context, Scratch payload)
        {
            Read(context.RequirePayload(DefaultKey).Span, payload);
            var actorIds = payload.Roster.ReadIds(context.RequirePayload(MobaEntitasEntityRollbackProvider.DefaultKey).Span);
            payload.Components ??= new MobaEntitasComponentRollbackProvider.ActorSummaryReader();
            var components = payload.Components.ReadActors(
                context.RequirePayload(MobaEntitasComponentRollbackProvider.DefaultKey).Span, context.Frame.Value);
            var lifecycle = MobaSkillLifecycleSnapshotIndex.Read(context.Frame,
                context.RequirePayload(MobaSkillLifecycleRollbackProvider.DefaultKey).Span);

            foreach (var entry in payload.Entries)
            {
                Require(actorIds.Contains(entry.ActorId), "Summon relation actor is missing from the target actor roster.");
                Require(components.TryGetValue(entry.ActorId, out var component) && component.HasSummonMeta &&
                    (!entry.Source.IsValid || component.SummonId == entry.Source.SummonConfigId),
                    "Summon relation actor is missing matching SummonMeta in the target frame.");
                Require(entry.Source.IsValid, "Summon relation is missing its target-frame source context.");
                lifecycle.RequireSource(MobaExecutionKind.SummonSpawn, entry.Source.SourceActorId,
                    entry.Source.SummonConfigId, entry.Source.SourceContextId, entry.Source.RootContextId);
                var retain = entry.Retain;
                lifecycle.RequireRetain(in retain);
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        /// <summary>
        /// 校验整份快照并解析实际保留句柄后，再恢复召唤物关系及请求记录。
        /// </summary>
        public void Import(FrameIndex frame, byte[] payload)
        {
            var scratch = Rent();
            try
            {
                Read(payload, scratch);
                Restore(scratch);
            }
            finally { Release(scratch); }
        }

        private void Restore(Scratch decoded)
        {
            var entries = decoded.Entries;
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (!_actors.TryGetRegistered(entry.ActorId, out var entity) || entity == null ||
                    !entity.hasSummonMeta || entity.summonMeta == null || entity.summonMeta.SummonId != entry.Source.SummonConfigId && entry.Source.IsValid ||
                    entry.OwnerActorId <= 0 || entry.RootOwnerActorId <= 0)
                    throw new InvalidOperationException("Summon relation does not match the restored actor roster.");
                if (entry.Source.IsValid && _skills.ExecutionContextRegistry != null &&
                    (!_skills.ExecutionContextRegistry.TryGet(entry.Source.SourceContextId, out _) ||
                     entry.Source.RootContextId != 0 && !_skills.ExecutionContextRegistry.TryGet(entry.Source.RootContextId, out _)))
                    throw new InvalidOperationException("Summon source context is missing from the restored execution-context registry.");
                var retain = ResolveRetain(entry);
                var source = entry.Source;
                entries[i] = new MobaSummonRollbackEntry(entry.RootOwnerActorId, entry.OwnerActorId,
                    entry.ActorId, in source, in retain);
            }
            _summons.RestoreRollbackState(entries, decoded.Requests, decoded.NextOrdinals);
        }

        private MobaSkillRuntimeRetainHandle ResolveRetain(MobaSummonRollbackEntry entry)
        {
            var expected = entry.Retain;
            if (!expected.IsValid) return default;
            if (!entry.Source.IsValid || expected.Child.Kind != MobaSkillRuntimeChildKind.Summon ||
                expected.Child.ChildId != entry.ActorId || expected.Child.ContextId != entry.Source.SourceContextId ||
                expected.Child.ConfigId != entry.Source.SummonConfigId ||
                !_skills.TryFindRetain(expected.Runtime, expected.Child, out var actual) || !actual.Equals(expected))
                throw new InvalidOperationException("Summon relation retain does not match the restored SkillRuntime child.");
            return actual;
        }

        private static void Read(ReadOnlySpan<byte> payload, Scratch scratch)
        {
            if (payload.IsEmpty) throw new InvalidOperationException("Missing Summon rollback payload.");
            var reader = new SnapshotReader(payload);
            if (reader.ReadInt32() != Version) throw new InvalidOperationException("Unsupported Summon rollback payload.");
            var count = reader.ReadInt32();
            if (count < 0 || count > 100000) throw new InvalidOperationException("Invalid Summon rollback count.");
            var entries = scratch.Entries;
            entries.Clear();
            scratch.Actors.Clear();
            for (var i = 0; i < count; i++)
            {
                var rootOwner = reader.ReadInt32(); var owner = reader.ReadInt32(); var actor = reader.ReadInt32();
                if (rootOwner <= 0 || owner <= 0 || actor <= 0 || !scratch.Actors.Add(actor))
                    throw new InvalidOperationException("Duplicate or invalid Summon relation identity.");
                var source = ReadSource(ref reader); var retain = ReadRetain(ref reader);
                if (source.IsValid && (source.SummonActorId != actor || source.SummonConfigId <= 0))
                    throw new InvalidOperationException("Summon source does not match its actor relation.");
                if (retain.IsValid && (!source.IsValid || retain.Child.Kind != MobaSkillRuntimeChildKind.Summon ||
                    retain.Child.ChildId != actor || retain.Child.ContextId != source.SourceContextId ||
                    retain.Child.ConfigId != source.SummonConfigId))
                    throw new InvalidOperationException("Summon retain does not match its target relation.");
                entries.Add(new MobaSummonRollbackEntry(rootOwner, owner, actor, in source, in retain));
            }
            var requestCount = reader.ReadInt32();
            if (requestCount < 0 || requestCount > 100000) throw new InvalidOperationException("Invalid Summon request result count.");
            var requests = scratch.Requests;
            requests.Clear();
            scratch.RequestKeys.Clear();
            for (var i = 0; i < requestCount; i++)
            {
                var identity = new MobaSummonInputIdentity(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt64(), reader.ReadInt32());
                var key = new MobaSummonRequestKey(identity, reader.ReadInt32());
                var accepted = reader.ReadBoolean();
                var summonActorId = reader.ReadInt32();
                var requestFrame = reader.ReadInt32();
                if (!identity.IsValid || key.Ordinal <= 0 || requestFrame != identity.Frame ||
                    accepted && summonActorId <= 0 || !accepted && summonActorId != 0 ||
                    !scratch.RequestKeys.Add(key))
                    throw new InvalidOperationException("Duplicate or invalid Summon request result identity.");
                requests.Add(new MobaSummonRequestResult(key, accepted, summonActorId));
            }
            var ordinalCount = reader.ReadInt32();
            if (ordinalCount < 0 || ordinalCount > 100000) throw new InvalidOperationException("Invalid Summon request ordinal count.");
            scratch.NextOrdinals.Clear();
            scratch.Ordinals.Clear();
            for (var i = 0; i < ordinalCount; i++)
            {
                var identity = new MobaSummonInputIdentity(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt64(), reader.ReadInt32());
                var nextOrdinal = reader.ReadInt32();
                if (!identity.IsValid || nextOrdinal <= 0 || !scratch.Ordinals.TryAdd(identity, nextOrdinal))
                    throw new InvalidOperationException("Duplicate or invalid Summon request ordinal state.");
                scratch.NextOrdinals.Add(new KeyValuePair<MobaSummonInputIdentity, int>(identity, nextOrdinal));
            }
            foreach (var request in requests)
            {
                if (!scratch.Ordinals.TryGetValue(request.Key.Identity, out var ordinal))
                    throw new InvalidOperationException("Summon request result has no ordinal allocator state.");
                if (ordinal < request.Key.Ordinal)
                    throw new InvalidOperationException("Summon request ordinal state precedes a recorded request result.");
            }
            if (!reader.Complete) throw new InvalidOperationException("Unexpected Summon rollback payload data.");
        }

        private static void WriteSource(ref SnapshotWriter writer, in SummonSourceContext s)
        {
            writer.Write(s.SourceActorId); writer.Write(s.SummonActorId); writer.Write(s.SummonConfigId);
            writer.Write(s.SourceContextId); writer.Write(s.RootContextId); writer.Write(s.OwnerContextId);
            WriteRuntime(ref writer, s.SkillRuntimeHandle); WriteOrigin(ref writer, s.Origin);
        }
        private static SummonSourceContext ReadSource(ref SnapshotReader reader)
        {
            var source = reader.ReadInt32(); var actor = reader.ReadInt32(); var config = reader.ReadInt32();
            var context = reader.ReadInt64(); var root = reader.ReadInt64(); var owner = reader.ReadInt64();
            var runtime = ReadRuntime(ref reader); var origin = ReadOrigin(ref reader);
            return new SummonSourceContext(source, actor, config, context, root, owner, in runtime, in origin);
        }
        private static void WriteOrigin(ref SnapshotWriter writer, MobaGameplayOrigin o)
        {
            writer.Write(o.SourceActorId); writer.Write(o.TargetActorId); writer.Write((byte)o.ImmediateKind); writer.Write(o.ImmediateConfigId);
            writer.Write(o.ImmediateContextId); writer.Write(o.ParentContextId); writer.Write(o.RootContextId); writer.Write(o.OwnerContextId);
            WriteRuntime(ref writer, o.SkillRuntimeHandle);
        }
        private static MobaGameplayOrigin ReadOrigin(ref SnapshotReader reader)
        {
            var source = reader.ReadInt32(); var target = reader.ReadInt32(); var kind = (MobaExecutionKind)reader.ReadByte(); var config = reader.ReadInt32();
            var context = reader.ReadInt64(); var parent = reader.ReadInt64(); var root = reader.ReadInt64(); var owner = reader.ReadInt64();
            var runtime = ReadRuntime(ref reader);
            return new MobaGameplayOrigin(source, target, kind, config, context, parent, root, owner, runtime);
        }
        private static void WriteRuntime(ref SnapshotWriter writer, MobaSkillCastRuntimeHandle h)
        { writer.Write(h.RuntimeId); writer.Write(h.Generation); writer.Write(h.RootContextId); }
        private static MobaSkillCastRuntimeHandle ReadRuntime(ref SnapshotReader reader) => new MobaSkillCastRuntimeHandle(reader.ReadInt64(), reader.ReadInt32(), reader.ReadInt64());
        private static void WriteRetain(ref SnapshotWriter writer, in MobaSkillRuntimeRetainHandle h)
        {
            writer.Write(h.RetainId); WriteRuntime(ref writer, h.Runtime); writer.Write((int)h.Child.Kind); writer.Write(h.Child.ChildId);
            writer.Write(h.Child.ContextId); writer.Write(h.Child.ConfigId);
        }
        private static MobaSkillRuntimeRetainHandle ReadRetain(ref SnapshotReader reader)
        {
            var id = reader.ReadInt64(); var runtime = ReadRuntime(ref reader);
            var child = new MobaSkillRuntimeChildRef((MobaSkillRuntimeChildKind)reader.ReadInt32(), reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt32());
            return new MobaSkillRuntimeRetainHandle(id, in runtime, in child);
        }
    }
}
