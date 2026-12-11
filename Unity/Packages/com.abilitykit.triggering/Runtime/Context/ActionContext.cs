using System;
using System.Collections.Generic;
using AbilityKit.Triggering.Runtime.Abstractions;

namespace AbilityKit.Triggering.Runtime.Context
{
    /// <summary>
    /// Action 执行上下文
    /// 职责：
    /// 1. 承载 Action 的输入参数（来自配置）
    /// 2. 提供运行时服务（黑板、变量、事件等）
    /// 3. 存储运行时状态（用于快照/回滚）
    /// 4. 跟踪执行进度
    /// </summary>
    [Serializable]
    public sealed class ActionContext
    {
        /*
         * ========== 元数据 ==========
         */
        /// <summary>
        /// 由装配方指定的执行实例标识，不等同于动作类型。
        /// </summary>
        public int InstanceId { get; set; }
        /// <summary>
        /// 当前动作所属的触发规则标识。
        /// </summary>
        public int TriggerId { get; set; }
        /// <summary>
        /// 当前动作的注册标识。
        /// </summary>
        public int ActionId { get; set; }
        /// <summary>
        /// 用于日志和诊断的动作名称。
        /// </summary>
        public string ActionName { get; set; }

        /*
         * ========== 参数（配置阶段注入，执行期间不变）==========
         */
        /// <summary>
        /// 动作参数槽，可按数值或引用形式读写。
        /// </summary>
        public ParameterBag Parameters { get; } = new();
        /// <summary>
        /// 动作调用携带的具名实参映射，可由调用方填充。
        /// </summary>
        public Dictionary<string, object> NamedArguments { get; } = new();

        /*
         * ========== 运行时状态（每帧变化，需要快照）==========
         */
        /// <summary>
        /// 供动作在多次调用之间存放自身状态的容器。
        /// </summary>
        public StateBag State { get; } = new();
        /// <summary>
        /// 本实例累计记录的执行次数，不是已登记调度任务数。
        /// </summary>
        public int ExecutionCount { get; internal set; }
        /// <summary>
        /// 本实例累计推进的毫秒数。
        /// </summary>
        public float ElapsedTimeMs { get; internal set; }
        /// <summary>
        /// 最近一次标记执行时的累计毫秒数。
        /// </summary>
        public float LastExecuteTimeMs { get; internal set; }
        /// <summary>
        /// 由运行方记录的中断标记，不会自行中止委托。
        /// </summary>
        public bool IsInterrupted { get; set; }
        /// <summary>
        /// 由运行方记录的取消标记，不会自行释放上下文。
        /// </summary>
        public bool IsCancelled { get; set; }

        /*
         * ========== 服务（外部注入，不序列化）==========
         */
        [NonSerialized] private IServiceProvider _serviceProvider;

        /// <summary>
        /// 替换动作后续查找服务的提供者，不释放旧提供者。
        /// </summary>
        public void SetServiceProvider(IServiceProvider serviceProvider) => _serviceProvider = serviceProvider;
        /// <summary>
        /// 按类型请求可选服务；未装配时返回空引用。
        /// </summary>
        public T GetService<T>() where T : class => _serviceProvider?.GetService(typeof(T)) as T;
        /// <summary>
        /// 按类型请求必需服务；不可用时抛出异常。
        /// </summary>
        public T GetRequiredService<T>() where T : class
            => GetService<T>() ?? throw new InvalidOperationException($"Service {typeof(T).Name} not registered");

        /*
         * ========== 常用服务（便捷属性，不序列化）==========
         */
        [NonSerialized] private IBlackboardResolver _blackboard;
        [NonSerialized] private IPayloadAccessor _payloads;
        [NonSerialized] private IVariableRepository _variables;
        [NonSerialized] private ITimeService _time;
        [NonSerialized] private IEventBus _events;

        /// <summary>
        /// 供动作查询板和键的黑板服务。
        /// </summary>
        public IBlackboardResolver Blackboard
        {
            get => _blackboard ?? GetService<IBlackboardResolver>();
            set => _blackboard = value;
        }

        /// <summary>
        /// 供动作读取事件载荷字段的访问服务。
        /// </summary>
        public IPayloadAccessor Payloads
        {
            get => _payloads ?? GetService<IPayloadAccessor>();
            set => _payloads = value;
        }

        /// <summary>
        /// 供动作按域读写数值变量的服务。
        /// </summary>
        public IVariableRepository Variables
        {
            get => _variables ?? GetService<IVariableRepository>();
            set => _variables = value;
        }

        /// <summary>
        /// 供动作读取毫秒时间的服务。
        /// </summary>
        public ITimeService Time
        {
            get => _time ?? GetService<ITimeService>();
            set => _time = value;
        }

        /// <summary>
        /// 供动作发布或监听兼容事件的服务。
        /// </summary>
        public IEventBus Events
        {
            get => _events ?? GetService<IEventBus>();
            set => _events = value;
        }

        /*
         * ========== 便捷访问器 ==========
         */
        /// <summary>
        /// 按非托管类型读取具名参数槽。
        /// </summary>
        public T GetNumericParam<T>(string key) where T : unmanaged => Parameters.Get<T>(key);
        /// <summary>
        /// 向具名参数槽写入非托管值。
        /// </summary>
        public void SetNumericParam<T>(string key, T value) where T : unmanaged => Parameters.Set(key, value);
        /// <summary>
        /// 读取匹配请求类型的对象参数，不匹配时返回空引用。
        /// </summary>
        public T GetObjectParam<T>(string key) where T : class => Parameters.GetObject(key) is T t ? t : null;
        /// <summary>
        /// 向参数容器保存对象引用，不复制对象内容。
        /// </summary>
        public void SetObjectParam<T>(string key, T value) where T : class => Parameters.SetObject(key, value);
        /// <summary>
        /// 从参数容器读取指定键的字符串值。
        /// </summary>
        public string GetStringParam(string key) => Parameters.GetString(key);
        /// <summary>
        /// 向参数容器写入字符串值。
        /// </summary>
        public void SetStringParam(string key, string value) => Parameters.SetString(key, value);
        /// <summary>
        /// 读取具名实参并转换为请求类型；缺少键时返回该类型的默认值。
        /// </summary>
        public T GetNamedArgument<T>(string key) => NamedArguments.TryGetValue(key, out var value) ? (T)value : default;
        /// <summary>
        /// 写入或覆盖一个具名实参，不修改数值参数槽。
        /// </summary>
        public void SetNamedArgument<T>(string key, T value) => NamedArguments[key] = value;
        /// <summary>
        /// 读取动作持有的指定类型状态。
        /// </summary>
        public T GetState<T>(string key) where T : class => State.Get<T>(key);
        /// <summary>
        /// 写入或覆盖动作状态；对象值按引用保存。
        /// </summary>
        public void SetState<T>(string key, T value) where T : class => State.Set(key, value);
        /// <summary>
        /// 尝试取出符合指定引用类型的状态值。
        /// </summary>
        public bool TryGetState<T>(string key, out T value) where T : class => State.TryGet(key, out value);
        /// <summary>
        /// 移除指定键的动作状态。
        /// </summary>
        public void RemoveState(string key) => State.Remove(key);
        /// <summary>
        /// 检查动作状态容器存在指定键。
        /// </summary>
        public bool HasState(string key) => State.Has(key);

        /*
         * ========== 数值辅助方法 ==========
         */
        /// <summary>
        /// 以双精度读取参数；未保存数值时返回提供的默认值。
        /// </summary>
        public double GetNumeric(string key, double defaultValue = 0) => Parameters.HasNumeric(key) ? Parameters.GetDouble(key) : defaultValue;
        /// <summary>
        /// 以双精度值写入具名数值参数槽。
        /// </summary>
        public void SetNumeric(string key, double value) => Parameters.SetDouble(key, value);
        /// <summary>
        /// 从同一参数前缀对应的三个分量槽读取向量。
        /// </summary>
        public Abstractions.Vector3 GetVector3(string key)
        {
            var x = GetNumeric($"{key}.x");
            var y = GetNumeric($"{key}.y");
            var z = GetNumeric($"{key}.z");
            return new Abstractions.Vector3((float)x, (float)y, (float)z);
        }
        /// <summary>
        /// 把向量拆分为同一参数前缀对应的三个分量槽。
        /// </summary>
        public void SetVector3(string key, Abstractions.Vector3 value)
        {
            SetNumeric($"{key}.x", value.X);
            SetNumeric($"{key}.y", value.Y);
            SetNumeric($"{key}.z", value.Z);
        }

        /*
         * ========== 快照支持 ==========
         */
        /// <summary>
        /// 捕获动作上下文可恢复的进度和参数状态，不捕获宿主服务。
        /// </summary>
        public ActionSnapshot CaptureSnapshot()
        {
            return new ActionSnapshot
            {
                InstanceId = InstanceId,
                TriggerId = TriggerId,
                ActionId = ActionId,
                ActionName = ActionName,
                Parameters = Parameters.Clone(),
                State = State.Clone(),
                ExecutionCount = ExecutionCount,
                ElapsedTimeMs = ElapsedTimeMs,
                LastExecuteTimeMs = LastExecuteTimeMs,
                IsInterrupted = IsInterrupted,
                IsCancelled = IsCancelled
            };
        }

        /// <summary>
        /// 以已有快照覆盖动作的可恢复数据，不重新执行动作。
        /// </summary>
        public void RestoreSnapshot(in ActionSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            InstanceId = snapshot.InstanceId;
            TriggerId = snapshot.TriggerId;
            ActionId = snapshot.ActionId;
            ActionName = snapshot.ActionName;
            Parameters.CopyFrom(snapshot.Parameters);
            State.CopyFrom(snapshot.State);
            ExecutionCount = snapshot.ExecutionCount;
            ElapsedTimeMs = snapshot.ElapsedTimeMs;
            LastExecuteTimeMs = snapshot.LastExecuteTimeMs;
            IsInterrupted = snapshot.IsInterrupted;
            IsCancelled = snapshot.IsCancelled;
        }

        /*
         * ========== 生命周期 ==========
         */
        /// <summary>
        /// 清除动作状态、时间、计数与中断标志；保留参数、动作标识及服务装配。
        /// </summary>
        public void Reset()
        {
            State.Clear();
            ExecutionCount = 0;
            ElapsedTimeMs = 0;
            LastExecuteTimeMs = 0;
            IsInterrupted = false;
            IsCancelled = false;
        }

        /// <summary>
        /// 增加执行次数，并以当前累计时间记下执行时刻。
        /// </summary>
        public void MarkExecuted()
        {
            ExecutionCount++;
            LastExecuteTimeMs = Time?.DeltaTimeMs ?? 0;
        }

        /// <summary>
        /// 将传入的毫秒增量累加到该动作的已过时间。
        /// </summary>
        public void UpdateTime(float deltaTimeMs)
        {
            ElapsedTimeMs += deltaTimeMs;
        }

        /// <summary>
        /// 返回动作标识和进度的诊断文本，不用作序列化格式。
        /// </summary>
        public override string ToString()
        {
            return $"ActionContext[Id={InstanceId}, Action={ActionName}, ExecCount={ExecutionCount}, Elapsed={ElapsedTimeMs:F2}ms]";
        }
    }
}
