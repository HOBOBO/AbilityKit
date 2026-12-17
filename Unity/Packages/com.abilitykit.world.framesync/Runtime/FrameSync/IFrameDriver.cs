namespace AbilityKit.Ability.FrameSync
{
    /// <summary>
    /// 定义由上层调用的单步模拟驱动入口，不自行选择同步时钟。
    /// </summary>
    public interface IFrameDriver
    {
        /// <summary>
        /// 获取驱动已推进到的模拟帧号。
        /// </summary>
        FrameIndex Frame { get; }
        /// <summary>
        /// 使用给定秒数作为步长推进一次模拟。
        /// </summary>
        void Step(float deltaTime);
    }
}
