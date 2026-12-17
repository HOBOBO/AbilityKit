using System;
using MemoryPack;

namespace AbilityKit.Ability.FrameSync.Rollback
{
    /// <summary>
    /// 捕获和恢复帧时钟的标签与定点原始值，避免通过浮点秒数重建定点状态。
    /// </summary>
    public sealed class FrameTimeRollbackStateProvider : IRollbackStateProvider
    {
        /// <summary>
        /// 帧时钟在回滚注册表中默认使用的提供器键。
        /// </summary>
        public const int DefaultKey = 900002;

        /*
         * v2 (2026-08-15): FrameTime 累计时刻定点化（Q32.32），快照以 raw long 存储 Time/FixedDelta。
         */
        private const int PayloadVersion = 2;
        private readonly FrameTime _frameTime;

        /// <summary>
        /// 绑定非空帧时钟和注册键；提供器直接恢复该时钟实例。
        /// </summary>
        public FrameTimeRollbackStateProvider(FrameTime frameTime, int key = DefaultKey)
        {
            _frameTime = frameTime ?? throw new ArgumentNullException(nameof(frameTime));
            Key = key;
        }

        /// <summary>
        /// 获取此提供器写入和读取检查点条目时使用的键。
        /// </summary>
        public int Key { get; }

        /// <summary>
        /// 序列化当前时钟的帧号、累计值、最近步长和固定步长，不按参数重新对齐时钟。
        /// </summary>
        public byte[] Export(FrameIndex frame)
        {
            return MemoryPackSerializer.Serialize(new FrameTimeRollbackStatePayload(
                PayloadVersion,
                _frameTime.Frame.Value,
                _frameTime.TimeRaw,
                _frameTime.DeltaTime,
                _frameTime.FixedDeltaRaw));
        }

        /// <summary>
        /// 校验载荷非空且版本匹配，再按载荷中的帧号和原始值覆盖时钟；不使用参数帧号重算。
        /// </summary>
        public void Import(FrameIndex frame, byte[] payload)
        {
            if (payload == null || payload.Length == 0)
            {
                throw new InvalidOperationException(
                    $"Frame-time rollback payload is empty. frame={frame.Value}");
            }

            var state = MemoryPackSerializer.Deserialize<FrameTimeRollbackStatePayload>(payload);
            if (state.Version != PayloadVersion)
            {
                throw new InvalidOperationException(
                    $"Unsupported frame-time rollback payload version: {state.Version}");
            }

            _frameTime.RestoreRaw(
                new FrameIndex(state.Frame),
                state.TimeRaw,
                state.DeltaTime,
                state.FixedDeltaRaw);
        }
    }

    /// <summary>
    /// 帧时钟回滚条目的序列化数据，不包含世界其他状态。
    /// </summary>
    [MemoryPackable]
    public readonly partial struct FrameTimeRollbackStatePayload
    {
        /// <summary>
        /// 标识载荷布局版本，恢复时要求与提供器支持的版本匹配。
        /// </summary>
        [MemoryPackOrder(0)] public readonly int Version;
        /// <summary>
        /// 捕获时帧时钟的模拟帧号。
        /// </summary>
        [MemoryPackOrder(1)] public readonly int Frame;
        /// <summary>
        /// 捕获时累计模拟时刻的 Q32.32 原始值。
        /// </summary>
        [MemoryPackOrder(2)] public readonly long TimeRaw;
        /// <summary>
        /// 捕获时最近步长的秒数视图。
        /// </summary>
        [MemoryPackOrder(3)] public readonly float DeltaTime;
        /// <summary>
        /// 捕获时固定步长的 Q32.32 原始值。
        /// </summary>
        [MemoryPackOrder(4)] public readonly long FixedDeltaRaw;

        /// <summary>
        /// 保存帧时钟原始数据，不在构造时换算或验证时间。
        /// </summary>
        public FrameTimeRollbackStatePayload(int version, int frame, long timeRaw, float deltaTime, long fixedDeltaRaw)
        {
            Version = version;
            Frame = frame;
            TimeRaw = timeRaw;
            DeltaTime = deltaTime;
            FixedDeltaRaw = fixedDeltaRaw;
        }
    }
}
