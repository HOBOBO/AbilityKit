#nullable enable

namespace AbilityKit.Scenario
{
    /// <summary>
    /// 载体中立的三维向量；坐标单位由场景与载体约定。
    /// </summary>
    public readonly struct TestVector3
    {
        /// <summary>
        /// 按三个分量构造向量，不做归一化。
        /// </summary>
        public TestVector3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>
        /// 获取 X 轴分量。
        /// </summary>
        public float X { get; }

        /// <summary>
        /// 获取 Y 轴分量。
        /// </summary>
        public float Y { get; }

        /// <summary>
        /// 获取 Z 轴分量。
        /// </summary>
        public float Z { get; }
    }
}
