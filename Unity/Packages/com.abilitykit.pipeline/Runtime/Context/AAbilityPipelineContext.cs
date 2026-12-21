using System;
using System.Collections.Generic;

namespace AbilityKit.Pipeline
{
    /// <summary>
    /// 管理一次管线运行的上下文状态与阶段间共享数据；复用前可通过重置清除上次运行的数据。
    /// </summary>
    public abstract class AAbilityPipelineContext : IAbilityPipelineContext
    {
        /// <summary>
        /// 当前绑定的能力实例；重置时解除绑定。
        /// </summary>
        public object? AbilityInstance { get; protected set; }
        
        /// <summary>
        /// 运行记录的阶段标识，不单独表示当前是否仍有活动阶段。
        /// </summary>
        public AbilityPipelinePhaseId CurrentPhaseId { get; set; }
        
        /// <summary>
        /// 运行写入上下文的生命周期状态；修改此属性不会直接改变运行句柄的状态。
        /// </summary>
        public EAbilityPipelineState PipelineState { get; set; }
        
        /// <summary>
        /// 中止标记；执行链检查到该标记后进入失败流程。
        /// </summary>
        public bool IsAborted { get; set; }
        
        /// <summary>
        /// 运行同步到上下文的暂停标记；暂停或恢复应操作运行句柄。
        /// </summary>
        public bool IsPaused { get; set; }
        
        /// <summary>
        /// 起始时间，使用与当前时间提供者一致的秒数基准。
        /// </summary>
        public float StartTime { get; set; }
        
        /// <summary>
        /// 当前时间提供者的秒数减去起始时间；不单独扣除管线暂停时间。
        /// </summary>
        public float ElapsedTime => TimeProvider.Instance.RealtimeSinceStartup - StartTime;
        
        /// <summary>
        /// 阶段间共享的可变字典，不是状态快照；重置时清空。
        /// </summary>
        public Dictionary<string, object?> SharedData { get; } = new Dictionary<string, object?>();
        
        /// <summary>
        /// 读取与请求类型匹配的非空共享值；键缺失、值为空或类型不匹配时返回默认值。
        /// </summary>
        /// <param name="key">共享数据键。</param>
        /// <param name="defaultValue">未读到匹配值时返回的值。</param>
        public T GetData<T>(string key, T defaultValue = default!)
        {
            if (SharedData.TryGetValue(key, out var value) && value is T typedValue)
                return typedValue;
            return defaultValue;
        }
        
        /// <summary>
        /// 写入共享数据字典，替换同一键的原值，不校验值的所有权或可恢复性。
        /// </summary>
        public void SetData<T>(string key, T value)
        {
            SharedData[key] = value;
        }

        /// <summary>
        /// 尝试读取与请求类型匹配的非空共享值，不进行类型转换。
        /// </summary>
        /// <param name="key">共享数据键。</param>
        /// <param name="value">成功时输出匹配值，失败时输出该类型的默认值。</param>
        /// <returns>存在与请求类型匹配的非空值时返回真。</returns>
        public bool TryGetData<T>(string key, out T value)
        {
            if (SharedData.TryGetValue(key, out var obj) && obj is T typedValue)
            {
                value = typedValue;
                return true;
            }
            value = default!;
            return false;
        }
        
        /// <summary>
        /// 移除指定键，实际存在该键且已移除时返回真。
        /// </summary>
        public bool RemoveData(string key)
        {
            return SharedData.Remove(key);
        }
        
        /// <summary>
        /// 清空共享数据字典，不改变能力绑定或运行标记。
        /// </summary>
        public void ClearData()
        {
            SharedData.Clear();
        }
        
        /// <summary>
        /// 解除能力绑定并清空共享数据，清除阶段标识、开始时间和运行标记，将状态置为就绪。
        /// </summary>
        public virtual void Reset()
        {
            AbilityInstance = null;
            CurrentPhaseId = default;
            PipelineState = EAbilityPipelineState.Ready;
            IsAborted = false;
            IsPaused = false;
            StartTime = 0;
            SharedData.Clear();
        }
        
        /// <summary>
        /// 绑定能力实例并以当前时间初始化开始时间，清除中止和暂停标记，将状态置为就绪。
        /// </summary>
        /// <param name="abilityInstance">本次运行绑定的能力对象。</param>
        /// <remarks>此方法不清除阶段标识或共享数据；复用上下文且需要清除旧状态时应先重置。</remarks>
        public virtual void Initialize(object abilityInstance)
        {
            AbilityInstance = abilityInstance;
            PipelineState = EAbilityPipelineState.Ready;
            IsAborted = false;
            IsPaused = false;
            StartTime = TimeProvider.Instance.RealtimeSinceStartup;
        }
    }
}
