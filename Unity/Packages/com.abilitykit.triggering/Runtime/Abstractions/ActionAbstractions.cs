using System;

namespace AbilityKit.Triggering.Runtime.Abstractions
{
    /// <summary>
    /// 供动作参数使用的三分量值，不依赖 Unity 向量类型。
    /// </summary>
    public struct Vector3
    {
        /// <summary>
        /// 可读写的横轴分量。
        /// </summary>
        public float x;
        /// <summary>
        /// 可读写的纵轴分量。
        /// </summary>
        public float y;
        /// <summary>
        /// 可读写的第三轴分量。
        /// </summary>
        public float z;

        /// <summary>
        /// 按坐标轴顺序保存三个分量，不自动归一化。
        /// </summary>
        public Vector3(float x, float y, float z)
        {
            this.x = x;
            this.y = y;
            this.z = z;
        }

        /// <summary>
        /// 读取当前横轴分量。
        /// </summary>
        public float X => x;
        /// <summary>
        /// 读取当前纵轴分量。
        /// </summary>
        public float Y => y;
        /// <summary>
        /// 读取当前第三轴分量。
        /// </summary>
        public float Z => z;
    }

    /// <summary>
    /// 动作上下文用于定位数值黑板的服务抽象。
    /// </summary>
    public interface IBlackboardResolver
    {
        /// <summary>
        /// 尝试取得板标识对应的现有实例。
        /// </summary>
        bool TryResolve(int boardId, out IBlackboard board);
        /// <summary>
        /// 取得指定板；未找到时请求实现创建，是否支持创建由实现决定。
        /// </summary>
        IBlackboard GetOrCreate(int boardId);
        /// <summary>
        /// 按板和键读取数值；任一层未命中时返回 false。
        /// </summary>
        bool TryGetDouble(int boardId, int keyId, out double value);
    }

    /// <summary>
    /// 供动作读取与写入数值的最小黑板契约。
    /// </summary>
    public interface IBlackboard
    {
        /// <summary>
        /// 读取键的数值，并用返回值区分缺失与零值。
        /// </summary>
        bool TryGetDouble(int keyId, out double value);
        /// <summary>
        /// 为键写入双精度数值。
        /// </summary>
        void Set(int keyId, double value);
        /// <summary>
        /// 按键读取或覆盖数值；未命中语义由实现定义。
        /// </summary>
        double this[int keyId] { get; set; }
        /// <summary>
        /// 检查是否存在指定数值键。
        /// </summary>
        bool Contains(int keyId);
    }

    /// <summary>
    /// 供动作上下文读取显式事件或当前绑定载荷的字段。
    /// </summary>
    public interface IPayloadAccessor
    {
        /// <summary>
        /// 从给定事件载荷读取字段为双精度数值。
        /// </summary>
        bool TryGetPayloadDouble(in object args, int fieldId, out double value);
        /// <summary>
        /// 从给定事件载荷读取字段为对象。
        /// </summary>
        bool TryGetPayloadObject(in object args, int fieldId, out object value);
        /// <summary>
        /// 从当前绑定载荷读取指定数值字段。
        /// </summary>
        bool TryGetDouble(int fieldId, out double value);
        /// <summary>
        /// 当前绑定的载荷对象，可由适配器提供。
        /// </summary>
        object Target { get; }
    }

    /// <summary>
    /// 按域与局部键读写动作可访问的数值变量。
    /// </summary>
    public interface IVariableRepository
    {
        /// <summary>
        /// 获取指定域和键的数值；缺失行为由实现决定。
        /// </summary>
        double GetNumeric(string domainId, string key);
        /// <summary>
        /// 提交变量写入，请求对应域处理。
        /// </summary>
        void SetNumeric(string domainId, string key, double value);
        /// <summary>
        /// 检查指定变量是否可由当前环境解析。
        /// </summary>
        bool Has(string domainId, string key);
        /// <summary>
        /// 尝试读取变量；返回值区分不可解析与零值。
        /// </summary>
        bool TryGet(string domainId, string key, out double value);
    }

    /// <summary>
    /// 供表达式或适配器解析数值变量的只读入口。
    /// </summary>
    public interface IVarResolvable
    {
        /// <summary>
        /// 将域与键映射到当前数值，不写入变量。
        /// </summary>
        bool TryResolveVarValue(string domainId, string key, out double value);
    }

    /// <summary>
    /// 向动作暴露宿主时间；所有属性以毫秒表示。
    /// </summary>
    public interface ITimeService
    {
        /// <summary>
        /// 当前推进步骤的时间增量。
        /// </summary>
        float DeltaTimeMs { get; }
        /// <summary>
        /// 宿主累计的推进时间，不要求是日历时间。
        /// </summary>
        float TotalTimeMs { get; }
        /// <summary>
        /// 宿主给出的当前毫秒时间戳。
        /// </summary>
        long CurrentTimestampMs { get; }
    }

    /// <summary>
    /// 动作可用的按事件类型发布与绑定接口，与按键派发的总线契约分离。
    /// </summary>
    public interface IEventBus
    {
        /// <summary>
        /// 发布指定类型的事件对象。
        /// </summary>
        void Publish<T>(T evt);
        /// <summary>
        /// 登记事件类型对应的处理委托。
        /// </summary>
        void Subscribe<T>(Action<T> handler);
        /// <summary>
        /// 用原委托解除对应类型的订阅。
        /// </summary>
        void Unsubscribe<T>(Action<T> handler);
    }

    /// <summary>
    /// 动作可以请求的日志服务，不绑定日志后端。
    /// </summary>
    public interface ILogger
    {
        /// <summary>
        /// 记录一般诊断消息。
        /// </summary>
        void Log(string message);
        /// <summary>
        /// 记录非致命警告。
        /// </summary>
        void Warn(string message);
        /// <summary>
        /// 记录错误诊断消息。
        /// </summary>
        void Error(string message);
    }

}
