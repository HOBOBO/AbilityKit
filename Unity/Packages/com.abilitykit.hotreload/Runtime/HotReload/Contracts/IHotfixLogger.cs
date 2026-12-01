namespace AbilityKit.Ability.HotReload
{
    /// <summary>
    /// 由宿主按需提供的热修复日志接口；运行时不会自动注册实现。
    /// </summary>
    public interface IHotfixLogger
    {
        /// <summary>
        /// 输出一条热修复诊断信息。
        /// </summary>
        void Log(string message);
    }
}
