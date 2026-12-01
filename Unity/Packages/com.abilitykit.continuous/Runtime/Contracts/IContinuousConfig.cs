namespace AbilityKit.Continuous
{
    /// <summary>
    /// 提供持续对象的配置标识、所有者和中断许可。
    /// </summary>
    /// <remarks>
    /// 标签、互斥、时长、层级和层数接口仅提供可选数据，不会自动启用对应规则。
    /// </remarks>
    public interface IContinuousConfig
    {
        /// <summary>
        /// 由调用方定义的配置标识；默认管理器不以此字段去重或索引实例。
        /// </summary>
        string Id { get; }

        /// <summary>
        /// 所有者索引键；使用默认管理器时须在登记期间保持不变。
        /// </summary>
        long OwnerId { get; }

        /// <summary>
        /// 是否允许管理器的中断入口调用实例的中止方法。
        /// </summary>
        bool CanBeInterrupted { get; }
    }

    /// <summary>
    /// 标签配置扩展接口
    /// 实现此接口可支持标签匹配、暂停/阻止规则
    /// </summary>
    public interface ITagConfig
    {
        /// <summary>
        /// 获取标签
        /// </summary>
        ITagContainer Tags { get; }

        /// <summary>
        /// 被哪些标签暂停
        /// </summary>
        ITagContainer PauseByTags { get; }

        /// <summary>
        /// 被哪些标签阻止
        /// </summary>
        ITagContainer BlockByTags { get; }
    }

    /// <summary>
    /// 标签容器接口（核心抽象，业务层实现具体容器）
    /// </summary>
    public interface ITagContainer
    {
        /// <summary>
        /// 判断是否包含指定标签；匹配方式由容器实现决定。
        /// </summary>
        bool HasTag(string tag);

        /// <summary>
        /// 判断与另一个容器是否至少有一个标签匹配。
        /// </summary>
        bool HasAny(ITagContainer other);

        /// <summary>
        /// 返回容器中的标签数量。
        /// </summary>
        int Count { get; }
    }

    /// <summary>
    /// 互斥配置扩展接口
    /// 实现此接口可支持互斥组管理
    /// </summary>
    public interface IMutexConfig
    {
        /// <summary>
        /// 互斥组名称
        /// </summary>
        string MutexGroup { get; }

        /// <summary>
        /// 优先级（数值越大优先级越高）
        /// </summary>
        int Priority { get; }
    }

    /// <summary>
    /// 时长配置扩展接口
    /// 实现此接口可支持定时过期
    /// </summary>
    public interface IDurationConfig
    {
        /// <summary>
        /// 持续时长（秒），null 表示无限期
        /// </summary>
        float? DurationSeconds { get; }
    }

    /// <summary>
    /// 层级配置扩展接口
    /// 实现此接口可支持嵌套持续体（如Buff/DEBUFF层级）
    /// </summary>
    public interface IHierarchyConfig
    {
        /// <summary>
        /// 父级持续体ID
        /// </summary>
        string ParentId { get; }

        /// <summary>
        /// 父级过期时是否级联过期
        /// </summary>
        bool CascadeOnExpire { get; }
    }

    /// <summary>
    /// 层数配置扩展接口
    /// 实现此接口可支持堆叠
    /// </summary>
    public interface IStackConfig
    {
        /// <summary>
        /// 当前层数
        /// </summary>
        int Stack { get; set; }

        /// <summary>
        /// 最大层数
        /// </summary>
        int MaxStack { get; }
    }
}
