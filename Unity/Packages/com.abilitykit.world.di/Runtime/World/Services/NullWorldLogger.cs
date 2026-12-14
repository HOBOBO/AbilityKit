namespace AbilityKit.Ability.World.Services
{
    /// <summary>
    /// 丢弃所有日志的实现，可用于没有日志输出端的装配。
    /// </summary>
    public sealed class NullWorldLogger : IWorldLogger
    {
        /// <summary>
        /// 忽略普通诊断消息。
        /// </summary>
        public void Info(string message) { }
        /// <summary>
        /// 忽略警告诊断消息。
        /// </summary>
        public void Warning(string message) { }
        /// <summary>
        /// 忽略错误诊断消息。
        /// </summary>
        public void Error(string message) { }
    }
}
