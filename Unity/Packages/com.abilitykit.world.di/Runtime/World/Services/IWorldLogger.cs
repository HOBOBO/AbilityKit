namespace AbilityKit.Ability.World.Services
{
    /// <summary>
    /// 提供世界服务可依赖的三种日志级别，不指定输出端。
    /// </summary>
    public interface IWorldLogger
    {
        /// <summary>
        /// 把普通诊断消息交给日志实现。
        /// </summary>
        void Info(string message);
        /// <summary>
        /// 把需要关注的警告消息交给日志实现。
        /// </summary>
        void Warning(string message);
        /// <summary>
        /// 把错误消息交给日志实现；不定义失败处理行为。
        /// </summary>
        void Error(string message);
    }
}
