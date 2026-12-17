#nullable enable
using System;
using System.Collections.Generic;
using AbilityKit.Deterministic;

using AbilityKit.HFSM.Definition;


namespace AbilityKit.HFSM.Runtime
{
    /// <summary>
    /// 保存一次状态机执行使用的逻辑帧、固定时间和时间增量，不推进时钟。
    /// </summary>
    public readonly struct TickContext
    {
        /// <summary>
        /// 将调用方给定的帧和两个定点时间保存为原始值；构造时不校验时钟顺序。
        /// </summary>
        public TickContext(int frame, Fixed64 time, Fixed64 deltaTime)
        {
            Frame = frame;
            TimeRaw = time.RawValue;
            DeltaTimeRaw = deltaTime.RawValue;
        }

        /// <summary>
        /// 本次执行使用的逻辑帧号。
        /// </summary>
        public int Frame { get; }

        /// <summary>
        /// 本次执行的固定时间，采用 Q32.32 原始值。
        /// </summary>
        public long TimeRaw { get; }

        /// <summary>
        /// 相对上一次时刻的增量，采用 Q32.32 原始值；同帧重新求值使用零。
        /// </summary>
        public long DeltaTimeRaw { get; }

        /// <summary>
        /// 将当前固定时间原始值还原为定点表示。
        /// </summary>
        public Fixed64 Time => Fixed64.FromRaw(TimeRaw);

        /// <summary>
        /// 将当前固定时间增量的原始值还原为定点表示。
        /// </summary>
        public Fixed64 DeltaTime => Fixed64.FromRaw(DeltaTimeRaw);
    }
}
