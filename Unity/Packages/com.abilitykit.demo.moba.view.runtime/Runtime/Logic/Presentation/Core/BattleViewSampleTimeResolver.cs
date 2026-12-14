namespace AbilityKit.Game.Flow
{
    /// <summary>
    /// 将视图采样帧换算为秒；缺少有效帧率时沿用示例的 30 帧每秒回退。
    /// </summary>
    public static class BattleViewSampleTimeResolver
    {
        public static double Resolve(double lastFrame, int tickRate)
        {
            if (tickRate <= 0) tickRate = 30;
            return lastFrame / tickRate;
        }
    }
}
