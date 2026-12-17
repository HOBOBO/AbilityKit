using System;
using AbilityKit.Deterministic;

namespace AbilityKit.Ability.FrameSync
{
    /// <summary>
    /// 帧时钟。累计时刻以 Q32.32 定点保存，各步将量化后的步长加到累计值。
    /// float 成员是表现/接口边界的单次换算视图。
    /// </summary>
    public sealed class FrameTime : IFrameTimeAligner
    {
        private Fixed64 _fixedDelta;
        private Fixed64 _time;

        /// <summary>
        /// 获取最后一次设置的帧号；步进、对齐与恢复均可更新它。
        /// </summary>
        public FrameIndex Frame { get; private set; }

        /// <summary>
        /// 获取上次设置的步长秒数；重置后为零。
        /// </summary>
        public float DeltaTime { get; private set; }

        /// <summary>
        /// 将累计定点时刻转换为浮点秒数，不能作为精确回滚数据。
        /// </summary>
        public float Time => _time.ToSingle();

        /// <summary>
        /// 累计时刻的 Q32.32 raw 值（回滚快照与位断言用）。
        /// </summary>
        internal long TimeRaw => _time.RawValue;

        /// <summary>
        /// 锁定固定步长的 Q32.32 raw 值。
        /// </summary>
        internal long FixedDeltaRaw => _fixedDelta.RawValue;

        /// <summary>
        /// 将帧号乘以锁定步长并返回秒数，不使用当前累计时刻；步长未锁定时返回零。
        /// </summary>
        public float FrameToTime(FrameIndex frame)
        {
            if (_fixedDelta <= Fixed64.Zero) return 0f;
            return (Fixed64.FromInt32(frame.Value) * _fixedDelta).ToSingle();
        }

        /// <summary>
        /// 用锁定步长对秒数换算后向下取整；步长未锁定或输入不是有限数时返回帧零。
        /// </summary>
        public FrameIndex TimeToFrame(float time)
        {
            if (_fixedDelta <= Fixed64.Zero) return new FrameIndex(0);
            if (!float.IsFinite(time)) return new FrameIndex(0);
            /*
             * Q32.32 原码算术右移 32 位即 floor(raw / 2^32)，正负输入都是下取整。
             */
            var v = (Fixed64.FromSingle(time) / _fixedDelta).RawValue >> 32;
            return new FrameIndex((int)v);
        }

        /// <summary>
        /// 将帧标签直接设为指定值，并累加一次传入步长，不根据帧差补步。
        /// 未锁定时尝试以正步长建立换算基准；后续传入步长仍单独参与累加。
        /// </summary>
        public void StepTo(FrameIndex frame, float deltaTime)
        {
            if (_fixedDelta <= Fixed64.Zero && deltaTime > 0f)
            {
                _fixedDelta = ToFixed(deltaTime);
            }

            Frame = frame;
            DeltaTime = deltaTime;
            _time += ToFixed(deltaTime);
        }

        /// <summary>
        /// 整数对齐到目标帧：时间按 帧号×固定步长 的整数乘重建，
        /// 当时钟从零按同一个固定步长推进时，与逐帧 StepTo 的累计结果位一致。
        /// 不要经 float（Time/FrameToTime）中转重建，否则与累加路径产生亚毫秒偏差。
        /// 步长未锁定时用 fallbackDeltaTime 锁定。返回是否成功对齐。
        /// </summary>
        public bool AlignTo(FrameIndex targetFrame, float fallbackDeltaTime)
        {
            if (_fixedDelta <= Fixed64.Zero)
            {
                if (fallbackDeltaTime <= 0f) return false;
                _fixedDelta = ToFixed(fallbackDeltaTime);
            }

            _time = Fixed64.FromInt32(targetFrame.Value) * _fixedDelta;
            Frame = targetFrame;
            DeltaTime = _fixedDelta.ToSingle();
            return true;
        }

        /// <summary>
        /// 用定点除法向下取整得到秒数对应的帧差，再加到当前帧；未锁定步长时返回当前帧。
        /// </summary>
        public FrameIndex FrameAfterSeconds(float seconds)
        {
            if (_fixedDelta <= Fixed64.Zero) return Frame;
            var frames = (ToFixed(seconds) / _fixedDelta).RawValue >> 32;
            return new FrameIndex(Frame.Value + (int)frames);
        }

        /// <summary>
        /// 从累计定点时刻换算整数毫秒，在乘积未溢出时向下取整。
        /// </summary>
        public long TimeMilliseconds => (_time.RawValue * 1000L) >> 32;

        /// <summary>
        /// 替换当前帧、累计秒数和固定步长，并把最近步长置零；精确恢复使用原始定点值。
        /// </summary>
        public void Reset(FrameIndex frame, float time, float fixedDelta)
        {
            Restore(frame, time, deltaTime: 0f, fixedDelta);
        }

        internal void Restore(FrameIndex frame, float time, float deltaTime, float fixedDelta)
        {
            RestoreRaw(frame, ToFixed(time).RawValue, deltaTime, ToFixed(fixedDelta).RawValue);
        }

        internal void RestoreRaw(FrameIndex frame, long timeRaw, float deltaTime, long fixedDeltaRaw)
        {
            Frame = frame;
            _time = Fixed64.FromRaw(timeRaw);
            DeltaTime = deltaTime;
            _fixedDelta = Fixed64.FromRaw(fixedDeltaRaw);
        }

        private static Fixed64 ToFixed(float value)
        {
            return Core.Mathematics.DeterministicMathBridge.ToFixed(value);
        }
    }
}
