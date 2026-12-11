using AbilityKit.Triggering.Runtime.Config.Values;

namespace AbilityKit.Triggering.Runtime.Behavior
{
    /// <summary>
    /// 行为上下文接口
    /// 提供运行时执行所需的数据访问
    /// </summary>
    public interface IBehaviorContext
    {
        /// <summary>
        /// 事件载荷参数
        /// </summary>
        object Args { get; }

        /// <summary>
        /// 黑板数据访问器
        /// </summary>
        IBlackboardResolver Blackboards { get; }

        /// <summary>
        /// Action 注册表
        /// </summary>
        IActionRegistry Actions { get; }

        /// <summary>
        /// 数值解析器
        /// </summary>
        IValueResolver Values { get; }
    }

    /// <summary>
    /// 黑板数据访问器接口
    /// 运行时动态数据存储
    /// </summary>
    public interface IBlackboardResolver
    {
        /// <summary>
        /// 按板和键尝试读取当前黑板的数值。
        /// </summary>
        bool TryGetValue<T>(int boardId, string key, out T value);
        /// <summary>
        /// 向板和键写入数值，具体存储由行为上下文装配。
        /// </summary>
        void SetValue<T>(int boardId, string key, T value);
    }

    /// <summary>
    /// Action 注册表接口
    /// </summary>
    public interface IActionRegistry
    {
        /// <summary>
        /// 按名称或标识查询已登记委托；未找到时返回 false。
        /// </summary>
        bool TryGet<T>(object actionId, out T action, out string error);
        /// <summary>
        /// 按名称或标识查询已登记委托；未找到时返回 false。
        /// </summary>
        bool TryGet(object actionId, System.Type type, out object action, out string error);
    }

    /// <summary>
    /// 数值解析器接口
    /// 将 ValueRefConfig 解析为运行时数值
    /// </summary>
    public interface IValueResolver
    {
        /// <summary>
        /// 依据当前行为上下文解析配置引用，并返回给调用方。
        /// </summary>
        double Resolve(IValueRefConfig valueRef, IBehaviorContext context);
    }
}
