using AbilityKit.Core.Mathematics;

namespace AbilityKit.Combat.MotionSystem.Core
{
    /// <summary>
    /// 固定步长累加器：Q32.32 raw 整数累减（无 float 累计精度损耗），
    /// 步数判定为整数除法截断（正数域与旧 float (int) 截断语义一致）。
    /// </summary>
    public struct FixedStepRunner
    {
        private long _accumulatorRaw;
        private readonly long _stepRaw;

        /// <summary>
        /// 根据秒数创建零余量的累加器；非正步长回退为 0.02 秒，内部使用定点编码。
        /// 调用方应使用经定点转换后仍为正的步长。
        /// </summary>
        public FixedStepRunner(float step)
        {
            _stepRaw = DeterministicMathBridge.ToFixed(step <= 0f ? 0.02f : step).RawValue;
            _accumulatorRaw = 0L;
        }

        /// <summary>
        /// 配置步长经定点转换后对应的浮点秒数。
        /// </summary>
        public float Step => Deterministic.Fixed64.FromRaw(_stepRaw).ToSingle();

        /// <summary>
        /// 累积正的时间增量，返回本次可推进的完整步数，并从余量中扣除这些完整步。
        /// 非正增量返回零，不改变已有余量。
        /// </summary>
        public int Accumulate(float dt)
        {
            if (dt <= 0f) return 0;
            _accumulatorRaw += DeterministicMathBridge.ToFixed(dt).RawValue;
            if (_accumulatorRaw < _stepRaw) return 0;

            var count = (int)(_accumulatorRaw / _stepRaw);
            if (count > 0) _accumulatorRaw -= count * _stepRaw;
            return count;
        }

        /// <summary>
        /// 返回供一次推进使用的固定步长秒数；完整步已由累积方法扣除，此调用不改变余量。
        /// </summary>
        public float ConsumeOneStep()
        {
            return Deterministic.Fixed64.FromRaw(_stepRaw).ToSingle();
        }

        /// <summary>
        /// 清空未满一步的累积时间，保留步长配置。
        /// </summary>
        public void Reset()
        {
            _accumulatorRaw = 0L;
        }
    }
}
