namespace AbilityKit.Ability.Template
{
    /// <summary>
    /// 逻辑平面的世界坐标。坐标校验由世界入口统一执行。
    /// </summary>
    public readonly struct BattlePoint
    {
        /// <summary>
        /// 从两个平面坐标构造逻辑位置。
        /// </summary>
        public BattlePoint(float x, float y) => (X, Y) = (x, y);

        /// <summary>
        /// 平面横轴坐标，单位为世界单位。
        /// </summary>
        public float X { get; }

        /// <summary>
        /// 平面纵轴坐标，单位为世界单位。
        /// </summary>
        public float Y { get; }

        internal bool IsFinite => !float.IsNaN(X) && !float.IsInfinity(X) && !float.IsNaN(Y) && !float.IsInfinity(Y);
    }
}
