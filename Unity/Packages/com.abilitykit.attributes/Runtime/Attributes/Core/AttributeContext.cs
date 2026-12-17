using System;
using System.Collections.Generic;
using AbilityKit.Modifiers;

namespace AbilityKit.Attributes.Core
{
    /// <summary>
    /// 属性上下文。
    /// 实现 IModifierContext 接口，可以与 AbilityKit.Modifiers 配合使用。
    /// 
    /// 重构说明：
    /// - 支持依赖注入 IAttributeRegistry
    /// - 移除对 AttributeRegistry.Instance 的硬依赖
    /// - 提供 IAttributeRegistry 属性和 SetRegistry 方法
    /// </summary>
    public sealed class AttributeContext : IModifierContext
    {
        private readonly Dictionary<string, AttributeGroup> _groups = new Dictionary<string, AttributeGroup>(StringComparer.Ordinal);
        private int _nextSourceId = 1;
        private int _silentEvaluationDepth;

        internal bool IsEvaluatingSilently => _silentEvaluationDepth > 0;

        /// <summary>
        /// 注册表引用（可注入）
        /// </summary>
        private IAttributeRegistry _registry;

        /// <summary>
        /// 获取注册表
        /// </summary>
        public IAttributeRegistry Registry
        {
            get => _registry ?? AttributeRegistry.DefaultRegistry;
            set => _registry = value;
        }

        /// <summary>
        /// 返回已创建属性组的实时只读视图，不创建快照。
        /// </summary>
        public IReadOnlyDictionary<string, AttributeGroup> Groups => _groups;

        /// <summary>
        /// 当前等级（用于 ScalableFloat 曲线插值）
        /// </summary>
        public float Level { get; set; } = 1f;

        /// <summary>
        /// 在属性重算产生有效变化时同步转发组名、属性标识、旧值与新值；静默求值不发送本通知。
        /// </summary>
        public event Action<string, AttributeId, float, float> AttributeChanged;

        #region 时间属性

        /// <summary>
        /// 当前时间（秒）
        /// </summary>
        public float CurrentTime { get; set; }

        /// <summary>
        /// 增量时间（秒）
        /// </summary>
        public float DeltaTime { get; set; }

        /// <summary>
        /// 距离修改器生效的已过时间（秒）
        /// </summary>
        public float ElapsedTime { get; set; }

        #endregion

        #region 数据槽

        private readonly Dictionary<string, object> _dataSlots = new Dictionary<string, object>();

        /// <summary>
        /// 获取数据（泛型）
        /// </summary>
        public T GetData<T>(string key) where T : class
        {
            return _dataSlots.TryGetValue(key, out var obj) ? obj as T : null;
        }

        /// <summary>
        /// 尝试获取数据
        /// </summary>
        public bool TryGetData<T>(string key, out T value) where T : class
        {
            value = GetData<T>(key);
            return value != null;
        }

        /// <summary>
        /// 获取浮点数据
        /// </summary>
        public float GetFloat(string key)
        {
            if (_dataSlots.TryGetValue(key, out var obj))
            {
                return obj switch
                {
                    float f => f,
                    int i => i,
                    double d => (float)d,
                    _ => 0f
                };
            }
            return 0f;
        }

        /// <summary>
        /// 尝试获取浮点数据
        /// </summary>
        public bool TryGetFloat(string key, out float value)
        {
            value = GetFloat(key);
            return _dataSlots.ContainsKey(key);
        }

        /// <summary>
        /// 获取整型数据
        /// </summary>
        public int GetInt(string key)
        {
            if (_dataSlots.TryGetValue(key, out var obj))
            {
                return obj switch
                {
                    int i => i,
                    float f => (int)f,
                    double d => (int)d,
                    _ => 0
                };
            }
            return 0;
        }

        /// <summary>
        /// 尝试获取整型数据
        /// </summary>
        public bool TryGetInt(string key, out int value)
        {
            value = GetInt(key);
            return _dataSlots.ContainsKey(key);
        }

        /// <summary>
        /// 设置浮点数据
        /// </summary>
        public void SetFloat(string key, float value)
        {
            if (string.IsNullOrEmpty(key)) return;

            var changed = !_dataSlots.TryGetValue(key, out _) || Math.Abs(GetFloat(key) - value) > 0.00001f;
            _dataSlots[key] = value;
            if (changed)
            {
                MarkContextFloatDependentsDirty(key);
            }
        }

        /// <summary>
        /// 设置整型数据
        /// </summary>
        public void SetInt(string key, int value)
        {
            if (string.IsNullOrEmpty(key)) return;

            var changed = !_dataSlots.TryGetValue(key, out _) || Math.Abs(GetFloat(key) - value) > 0.00001f;
            _dataSlots[key] = value;
            if (changed)
            {
                MarkContextFloatDependentsDirty(key);
            }
        }

        /// <summary>
        /// 设置数据
        /// </summary>
        public void SetData<T>(string key, T value) where T : class
        {
            _dataSlots[key] = value;
        }

        #endregion

        #region 元数据

        /// <summary>
        /// 修改器元数据
        /// </summary>
        public ModifierMetadata Metadata { get; set; }

        #endregion

        #region IModifierContext

        /// <summary>
        /// 获取属性值（实现 IModifierContext）
        /// </summary>
        float IModifierContext.GetAttribute(ModifierKey key)
        {
            var attrId = FindAttributeIdByKey(key);
            if (!attrId.IsValid) return 0f;
            return GetValue(attrId);
        }

        float IModifierContext.Level => Level;
        float IModifierContext.CurrentTime => CurrentTime;
        float IModifierContext.DeltaTime => DeltaTime;
        float IModifierContext.ElapsedTime => ElapsedTime;
        ModifierMetadata IModifierContext.Metadata => Metadata;

        #endregion

        #region 组管理

        /// <summary>
        /// 查找指定名称的组，缺失时创建并接入变更传播；空引用与空字符串共用同一组。
        /// </summary>
        public AttributeGroup GetOrCreateGroup(string group)
        {
            group ??= string.Empty;
            if (_groups.TryGetValue(group, out var g) && g != null) return g;
            return CreateGroup(group);
        }

        private AttributeGroup CreateGroup(string group)
        {
            var value = new AttributeGroup(group, this);
            value.AttributeChanged += (id, oldV, newV) =>
            {
                AttributeChanged?.Invoke(group, id, oldV, newV);
                OnAttributeValueChanged(id);
            };
            _groups[group] = value;
            return value;
        }

        internal void OnAttributeValueChanged(AttributeId id)
        {
            var reg = Registry;
            if (reg == null) return;

            var dependents = reg.GetDependents(id);
            if (dependents == null || dependents.Count == 0) return;

            for (int i = 0; i < dependents.Count; i++)
            {
                var dep = dependents[i];
                if (!dep.IsValid) continue;
                var g = GetGroupFor(dep);
                g?.MarkDirty(dep);
            }
        }

        private void MarkContextFloatDependentsDirty(string key)
        {
            foreach (var group in _groups.Values)
            {
                group.MarkContextFloatDependentsDirty(key);
            }
        }

        /// <summary>
        /// 获取属性所属的组
        /// </summary>
        public AttributeGroup GetGroupFor(AttributeId id)
        {
            var group = Registry.GetGroup(id) ?? string.Empty;
            return GetOrCreateGroup(group);
        }

        #endregion

        #region 属性值操作

        /// <summary>
        /// 获取属性值
        /// </summary>
        public float GetValue(AttributeId id)
        {
            return GetGroupFor(id).GetValue(id);
        }

        /// <summary>
        /// 求取实时属性值并更新缓存，抑制此次同步调用内本上下文的属性变化通知。
        /// 同上下文的嵌套求值同样静默，依赖属性仍会标脏；退出后不补发历史通知。
        /// </summary>
        /// <remarks>
        /// 与正常求值共用公式、修改器和约束。异常向调用方传播并恢复求值模式，
        /// 已完成的缓存更新不撤销。上下文不支持并发访问；静默范围不传播到其他上下文，
        /// 也不屏蔽自定义公式内部的外部副作用。
        /// </remarks>
        public float GetValueSilently(AttributeId id)
            => GetValueSilently(GetGroupFor(id), id);

        /*
         * 精确组读取保留调用者已解析的业务归属；不得再次按注册表路由到其它组。
         */
        internal float GetValueSilently(AttributeGroup group, AttributeId id)
        {
            _silentEvaluationDepth++;
            try
            {
                return group.GetValue(id);
            }
            finally
            {
                _silentEvaluationDepth--;
            }
        }

        /// <summary>
        /// 设置基础值
        /// </summary>
        public void SetBase(AttributeId id, float baseValue)
        {
            GetGroupFor(id).SetBase(id, baseValue);
        }

        #endregion

        #region 修改器操作

        /// <summary>
        /// 添加修改器
        /// </summary>
        /// <param name="id">属性 ID</param>
        /// <param name="modifierData">修改器数据</param>
        /// <returns>修改器句柄</returns>
        public int AddModifier(AttributeId id, ModifierData modifierData)
        {
            return GetGroupFor(id).AddModifier(id, modifierData);
        }

        /// <summary>
        /// 添加修改器（便捷方法）
        /// </summary>
        public int AddModifier(AttributeId id, ModifierOp op, float value, int sourceId = 0)
        {
            return GetGroupFor(id).AddModifier(id, op, value, sourceId);
        }

        /// <summary>
        /// 移除修改器
        /// </summary>
        public bool RemoveModifier(AttributeId id, int handle)
        {
            return GetGroupFor(id).RemoveModifier(id, handle);
        }

        /// <summary>
        /// 清除指定来源的所有修改器
        /// </summary>
        /// <param name="sourceId">来源 ID</param>
        public void ClearModifiers(int sourceId)
        {
            foreach (var group in _groups.Values)
            {
                group.ClearModifiers(sourceId);
            }
        }

        #endregion

        #region 效果操作

        /// <summary>
        /// 应用属性效果
        /// </summary>
        /// <param name="effect">属性效果</param>
        /// <returns>效果对应的 SourceId，用于后续移除</returns>
        public int ApplyEffect(AttributeEffect effect)
        {
            if (effect == null || effect.Entries == null || effect.Entries.Length == 0) return 0;

            var sourceId = _nextSourceId++;

            for (int i = 0; i < effect.Entries.Length; i++)
            {
                var e = effect.Entries[i];
                if (!e.Attribute.IsValid) continue;

                var modifierData = e.ModifierData;
                modifierData.SourceId = sourceId;
                AddModifier(e.Attribute, modifierData);
            }

            return sourceId;
        }

        /// <summary>
        /// 移除指定效果
        /// </summary>
        /// <param name="sourceId">效果对应的 SourceId</param>
        public void RemoveEffect(int sourceId)
        {
            ClearModifiers(sourceId);
        }

        #endregion

        #region 内部方法

        /// <summary>
        /// 通过 ModifierKey 查找 AttributeId
        /// 默认实现：ModifierKey.Packed 与 AttributeId.Id 相同
        /// 可被子类覆盖此行为
        /// </summary>
        public AttributeId FindAttributeIdByKey(ModifierKey key)
        {
            if (key.IsEmpty) return default;
            return new AttributeId((int)key.Packed, null);
        }

        #endregion
    }
}
