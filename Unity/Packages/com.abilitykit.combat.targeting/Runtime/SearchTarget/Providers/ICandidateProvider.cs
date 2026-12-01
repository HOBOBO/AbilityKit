namespace AbilityKit.Battle.SearchTarget
{
    /// <summary>
    /// 按来源定义的遍历顺序同步推送候选句柄。
    /// </summary>
    public interface ICandidateProvider
    {
        /// <summary>
        /// 在返回前把候选传给传入的消费者；不要保存消费者或将回调延迟到查询结束之后。
        /// </summary>
        /// <remarks>
        /// 保持消费者的引用语义，避免复制可变消费者后丢失状态；结果上限不是遍历上限。
        /// </remarks>
        void ForEachCandidate<TConsumer>(in SearchQuery query, SearchContext context, ref TConsumer consumer)
            where TConsumer : struct, ICandidateConsumer;
    }

    /// <summary>
    /// 接收单次同步遍历中的候选，结构体实现可维护本次遍历状态。
    /// </summary>
    public interface ICandidateConsumer
    {
        /// <summary>
        /// 处理一个候选；提供者不应吞掉处理异常后继续遍历。
        /// </summary>
        void Consume(EntityId id);
    }
}
