using System;
using System.Collections.Generic;
using AbilityKit.Modifiers;

namespace AbilityKit.Attributes.Core
{
    /// <summary>
    /// 属性组。
    /// 管理和组织一组相关的属性实例。
    /// 
    /// 重构说明：
    /// - 简化修改器管理方法，使用 ModifierData 和 SourceId
    /// - 移除对 AttributeModifierHandle 的依赖
    /// </summary>
    public sealed class AttributeGroup
    {
        /// <summary>
        /// 按属性编号保存基础值、最近求值结果和待重算标记。
        /// </summary>
        internal struct AttributeSlot
        {
            public float BaseValue;
            public float Cached;
            public bool Dirty;
        }

        private readonly string _name;
        private readonly AttributeContext _ctx;
        private readonly Dictionary<int, AttributeInstance> _attrs = new Dictionary<int, AttributeInstance>(64);
        private AttributeInstance[] _byId = new AttributeInstance[64];
        private AttributeSlot[] _slots = new AttributeSlot[64];

        /// <summary>
        /// 创建绑定到指定上下文的空组，由上下文为按需创建的属性提供注册定义。
        /// </summary>
        public AttributeGroup(string name, AttributeContext ctx)
        {
            _name = name;
            _ctx = ctx;
        }

        /// <summary>
        /// 返回构造时指定的组名，不从注册表推断。
        /// </summary>
        public string Name => _name;

        /// <summary>
        /// 返回按注册编号索引的已创建属性实例的实时只读视图。
        /// </summary>
        public IReadOnlyDictionary<int, AttributeInstance> Attributes => _attrs;

        /// <summary>
        /// 同步转发组内实例的属性标识、旧值和新值；静默重算不会触发此通知。
        /// </summary>
        public event Action<AttributeId, float, float> AttributeChanged;

        #region 属性获取

        /// <summary>
        /// 重用本组已存在的实例，否则使用上下文注册表中的默认基础值创建；无效标识抛出参数异常。
        /// </summary>
        public AttributeInstance GetOrCreate(AttributeId id)
        {
            if (!id.IsValid) throw new ArgumentException("Invalid AttributeId", nameof(id));

            EnsureCapacity(id.Id);
            var inst = _byId[id.Id];
            if (inst != null)
            {
                return inst;
            }

            if (_attrs.TryGetValue(id.Id, out inst) && inst != null)
            {
                _byId[id.Id] = inst;
                return inst;
            }

            var baseValue = _ctx.Registry.GetDefaultBaseValue(id);
            ref var slot = ref _slots[id.Id];
            slot.BaseValue = baseValue;
            slot.Cached = 0f;
            slot.Dirty = true;

            inst = new AttributeInstance(this, id, _ctx);
            inst.Changed += (a, oldV, newV) => AttributeChanged?.Invoke(a, oldV, newV);
            _attrs[id.Id] = inst;
            _byId[id.Id] = inst;
            return inst;
        }

        /// <summary>
        /// 仅查询本组已创建的实例，不隐式创建；无效标识返回假。
        /// </summary>
        public bool TryGet(AttributeId id, out AttributeInstance inst)
        {
            inst = null;
            if (!id.IsValid) return false;

            if (id.Id >= 0 && id.Id < _byId.Length)
            {
                inst = _byId[id.Id];
                if (inst != null) return true;
            }

            return _attrs.TryGetValue(id.Id, out inst) && inst != null;
        }

        /// <summary>
        /// 取得或创建本组属性，再读取实时值；缓存已失效时会同步重算。
        /// </summary>
        public float GetValue(AttributeId id)
        {
            return GetOrCreate(id).Value;
        }

        /// <summary>
        /// 静默求取本组的实时值；不按注册表重新选择组。
        /// 保留公式、修改器和缓存更新，抑制本次同步求值内所属上下文的通知。
        /// </summary>
        public float GetValueSilently(AttributeId id) => _ctx.GetValueSilently(this, id);

        /// <summary>
        /// 取得或创建本组属性并写入基础值；派生结果在后续读取时按需重算。
        /// </summary>
        public void SetBase(AttributeId id, float baseValue)
        {
            GetOrCreate(id).BaseValue = baseValue;
        }

        #endregion

        #region 修改器操作

        /// <summary>
        /// 添加修改器
        /// </summary>
        /// <returns>修改器句柄</returns>
        public int AddModifier(AttributeId id, ModifierData modifierData)
        {
            return GetOrCreate(id).AddModifier(modifierData);
        }

        /// <summary>
        /// 添加修改器（便捷方法）
        /// </summary>
        public int AddModifier(AttributeId id, ModifierOp op, float value, int sourceId = 0)
        {
            return GetOrCreate(id).AddModifier(op, value, sourceId);
        }

        /// <summary>
        /// 移除修改器
        /// </summary>
        public bool RemoveModifier(AttributeId id, int handle)
        {
            if (!TryGet(id, out var inst) || inst == null) return false;
            return inst.RemoveModifier(handle);
        }

        /// <summary>
        /// 清除指定来源的所有修改器
        /// </summary>
        /// <param name="sourceId">来源 ID，0 表示清除所有</param>
        public void ClearModifiers(int sourceId)
        {
            foreach (var inst in _attrs.Values)
            {
                inst.ClearModifiers(sourceId);
            }
        }

        /// <summary>
        /// 清除所有修改器
        /// </summary>
        public void ClearAllModifiers()
        {
            ClearModifiers(sourceId: 0);
        }

        #endregion

        #region 内部方法

        internal void MarkDirty(AttributeId id)
        {
            if (!id.IsValid) return;

            AttributeInstance inst = null;
            if (id.Id >= 0 && id.Id < _byId.Length)
            {
                inst = _byId[id.Id];
            }
            if (inst == null)
            {
                _attrs.TryGetValue(id.Id, out inst);
                if (inst != null)
                {
                    EnsureCapacity(id.Id);
                    _byId[id.Id] = inst;
                }
            }

            inst?.MarkDirtyByDependency();
        }

        internal void MarkContextFloatDependentsDirty(string key)
        {
            foreach (var inst in _attrs.Values)
            {
                inst.MarkDirtyIfContextFloatDependent(key);
            }
        }

        internal ref AttributeSlot GetSlotRef(int rawId)
        {
            return ref _slots[rawId];
        }

        private void EnsureCapacity(int rawId)
        {
            if (rawId < 0) return;
            if (rawId < _byId.Length && rawId < _slots.Length) return;

            var newSize = _byId.Length;
            if (newSize <= 0) newSize = 4;
            while (rawId >= newSize)
            {
                newSize *= 2;
            }
            Array.Resize(ref _byId, newSize);
            Array.Resize(ref _slots, newSize);
        }

        #endregion
    }
}
