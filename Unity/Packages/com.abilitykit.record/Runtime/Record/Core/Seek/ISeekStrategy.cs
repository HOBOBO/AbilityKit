namespace AbilityKit.Core.Recording.Core
{
    /// <summary>
    /// 定义可替换的回放定位策略。
    /// </summary>
    public interface ISeekStrategy
    {
        /// <summary>
        /// 尝试处理绝对或相对帧定位请求，返回是否成功定位。
        /// </summary>
        bool TrySeek(in SeekRequest req);
    }
}
