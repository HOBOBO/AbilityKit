using System;
using MemoryPack;
using System.Threading;
using AbilityKit.Ability.FrameSync;
using AbilityKit.Ability.FrameSync.Rollback;
using AbilityKit.Attributes.Core;
using AbilityKit.Demo.Moba.Attributes;
using AbilityKit.Demo.Moba.Services;

namespace AbilityKit.Demo.Moba.Rollback
{
    /// <summary>
    /// 仅恢复属性组 HP BaseValue；资源 Current 与组件存在性由生成组件快照唯一恢复。
    /// v3 拒绝旧载荷，不重放伤害或治疗事件，Modifier 仍由原生命周期所有者恢复。
    /// </summary>
    [MobaRollbackProvider(DefaultKey)]
    public sealed class MobaActorHpRollbackProvider : IRollbackStateProvider, IRollbackStatePreflightProvider
    {
        /// <summary>
        /// 属性 HP 基线在协调器中的稳定键。
        /// </summary>
        public const int DefaultKey = 10002;
        /// <summary>
        /// 仅包含 HP BaseValue 的载荷版本，拒绝旧资源混合布局。
        /// </summary>
        public const int CurrentPayloadVersion = 3;

        private readonly MobaActorRegistry _registry;
        private Scratch _available;

        /// <summary>
        /// 同步调用独占条目数组；目标引用只保留到本次导入结束，导出的字节独立持有。
        /// </summary>
        private sealed class Scratch
        {
            internal MobaActorHpRollbackEntry[] Entries = Array.Empty<MobaActorHpRollbackEntry>();
            internal AttributeGroup[] Targets = Array.Empty<AttributeGroup>();
        }

        private Scratch Rent() => Interlocked.Exchange(ref _available, null) ?? new Scratch();

        private void Release(Scratch scratch) => Interlocked.CompareExchange(ref _available, scratch, null);

        /// <summary>
        /// 使用世界内 Actor 注册表解析属性恢复目标。
        /// </summary>
        public MobaActorHpRollbackProvider(MobaActorRegistry registry)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        /// <summary>
        /// 获取稳定 Provider 键。
        /// </summary>
        public int Key => DefaultKey;

        /// <summary>
        /// 获取恢复诊断名称。
        /// </summary>
        public string Name => "ActorHp";

        /// <summary>
        /// 捕获当前属性 HP 基线。
        /// </summary>
        public byte[] Export(FrameIndex frame)
        {
            return ExportState(frame);
        }

        /// <summary>
        /// 验证并恢复属性 HP 基线，不写资源 Current。
        /// </summary>
        public void Import(FrameIndex frame, byte[] payload)
        {
            ImportState(frame, payload);
        }

        /// <summary>
        /// 按 ActorId 排序输出独立值载荷。
        /// </summary>
        public byte[] ExportState(FrameIndex frame)
        {
            var scratch = Rent();
            try
            {
                var ids = _registry.CopyActorIdsInOrder();
                var count = 0;
                foreach (var actorId in ids)
                {
                    if (!_registry.TryGetRegistered(actorId, out var entity) || !entity.hasAttributeGroup) continue;
                    var group = entity.attributeGroup.Group;
                    if (group == null) continue;
                    if (count == scratch.Entries.Length) Array.Resize(ref scratch.Entries, ids.Count);
                    scratch.Entries[count++] = new MobaActorHpRollbackEntry(actorId, group.GetOrCreate(MobaAttributeIds.HP).BaseValue);
                }
                if (count != scratch.Entries.Length) Array.Resize(ref scratch.Entries, count);
                return MemoryPackSerializer.Serialize(new MobaActorHpRollbackPayload(CurrentPayloadVersion, scratch.Entries));
            }
            finally
            {
                Release(scratch);
            }
        }

        /// <summary>
        /// 在结构回退前验证格式与字段；尚未由 Command 重建的 Actor 在导入时再解析。
        /// </summary>
        public void ValidateImport(FrameIndex frame, byte[] payload)
        {
            var scratch = Rent();
            try { Read(payload, scratch); }
            finally { Release(scratch); }
        }

        private static MobaActorHpRollbackEntry[] Read(byte[] payload, Scratch scratch)
        {
            if (payload == null || payload.Length == 0) throw new InvalidOperationException("Missing ActorHp payload.");
            using var state = MemoryPackReaderOptionalStatePool.Rent(null);
            var reader = new MemoryPackReader(payload, state);
            try
            {
                if (reader.TryReadObjectHeader(out var members) && members == 2 &&
                    reader.ReadUnmanaged<int>() == CurrentPayloadVersion)
                {
                    reader.ReadUnmanagedArray(ref scratch.Entries);
                }
                else
                {
                    var decoded = MemoryPackSerializer.Deserialize<MobaActorHpRollbackPayload>(payload);
                    if (decoded.Version != CurrentPayloadVersion)
                        throw new NotSupportedException(
                            $"Unsupported ActorHp rollback payload version: {decoded.Version}. Expected {CurrentPayloadVersion}.");
                    scratch.Entries = decoded.Entries;
                }
            }
            finally { reader.Dispose(); }

            if (scratch.Entries == null)
            {
                scratch.Entries = Array.Empty<MobaActorHpRollbackEntry>();
                throw new InvalidOperationException("Missing ActorHp entries.");
            }
            var previous = 0;
            foreach (var entry in scratch.Entries)
            {
                if (entry.ActorId <= previous || float.IsNaN(entry.BaseHp) || float.IsInfinity(entry.BaseHp))
                    throw new InvalidOperationException("Invalid ActorHp entry or ordering.");
                previous = entry.ActorId;
            }
            return scratch.Entries;
        }

        /// <summary>
        /// 先解析全部属性目标，再恢复 HP BaseValue，不触发伤害或治疗入口。
        /// </summary>
        public void ImportState(FrameIndex frame, byte[] payload)
        {
            var scratch = Rent();
            var resolved = 0;
            try
            {
                var entries = Read(payload, scratch);
                if (scratch.Targets.Length < entries.Length) scratch.Targets = new AttributeGroup[entries.Length];
                foreach (var entry in entries)
                {
                    if (!_registry.TryGet(entry.ActorId, out var entity) || entity == null ||
                        !entity.hasAttributeGroup || entity.attributeGroup.Group == null)
                        throw new InvalidOperationException("ActorHp target attribute group is missing.");
                    scratch.Targets[resolved++] = entity.attributeGroup.Group;
                }
                for (var index = 0; index < entries.Length; index++)
                    scratch.Targets[index].SetBase(MobaAttributeIds.HP, entries[index].BaseHp);
            }
            finally
            {
                Array.Clear(scratch.Targets, 0, resolved);
                Release(scratch);
            }
        }
    }

    /// <summary>
    /// HP 属性基线的版本化值载荷。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct MobaActorHpRollbackPayload
    {
        /// <summary>
        /// 载荷布局版本。
        /// </summary>
        [MemoryPackOrder(0)] public readonly int Version;
        /// <summary>
        /// 按 ActorId 升序排列的基线条目。
        /// </summary>
        [MemoryPackOrder(1)] public readonly MobaActorHpRollbackEntry[] Entries;

        /// <summary>
        /// 构造显式版本的 HP 属性载荷。
        /// </summary>
        [MemoryPackConstructor]
        public MobaActorHpRollbackPayload(int version, MobaActorHpRollbackEntry[] entries)
        {
            Version = version;
            Entries = entries;
        }
    }

    /// <summary>
    /// 一个 Actor 的 HP 属性基线，不包含资源当前值。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct MobaActorHpRollbackEntry
    {
        /// <summary>
        /// 稳定 Actor 身份。
        /// </summary>
        [MemoryPackOrder(0)] public readonly int ActorId;
        /// <summary>
        /// 属性组中的 HP BaseValue。
        /// </summary>
        [MemoryPackOrder(1)] public readonly float BaseHp;

        /// <summary>
        /// 构造 Actor 的 HP 属性基线条目。
        /// </summary>
        public MobaActorHpRollbackEntry(int actorId, float baseHp)
        {
            ActorId = actorId;
            BaseHp = baseHp;
        }
    }
}
